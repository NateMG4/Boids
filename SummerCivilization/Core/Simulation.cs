namespace SummerCivilization.Core;

public sealed class Simulation
{
    private ShipState[] ships;
    private ShipState[] next;
    private Decision[] decisions;
    private SpatialGrid grid;
    private readonly IBehaviorPolicy policy;
    private readonly IActuatorModel actuators;
    private readonly List<IEnvironmentalForce> fields;
    private readonly List<GravitySource> wells;
    public IReadOnlyList<GravitySource> Wells { get; }
    private int scheduledShips;
    private readonly SortedDictionary<long, List<SimulationCommand>> pending = new();
    private readonly List<SimulationCommand> appliedCommands = [];
    private readonly Scenario initial;
    public Scenario InitialScenario => initial with { GravitySources = (GravitySource[])initial.GravitySources.Clone() };
    public long Tick { get; private set; }
    public double Time => Tick * initial.TimeStep;
    public double TimeStep => initial.TimeStep;
    public int Count => ships.Length;
    public Vec2 Destination { get; private set; }
    public BehaviorWeights Weights { get; private set; }
    public ShipParameters Parameters => initial.Ship;
    public ReadOnlySpan<ShipState> Ships => ships;
    public ReadOnlySpan<Decision> Decisions => decisions;

    public Simulation(Scenario scenario, IBehaviorPolicy? policy = null, IActuatorModel? actuators = null,
        IEnumerable<IEnvironmentalForce>? additionalFields = null)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        scenario.Validate();
        initial = scenario with { GravitySources = (GravitySource[])scenario.GravitySources.Clone() };
        this.policy = policy ?? new LocalFlockingPolicy();
        this.actuators = actuators ?? new NewtonianActuators();
        scheduledShips = scenario.AgentCount;
        wells = new(initial.GravitySources);
        Wells = wells.AsReadOnly();
        fields = wells.Select(s => (IEnvironmentalForce)new SoftenedGravity(s))
            .Concat(additionalFields ?? []).ToList();
        ships = new ShipState[scenario.AgentCount];
        next = new ShipState[ships.Length];
        decisions = new Decision[ships.Length];
        grid = new(ships.Length, Math.Max(scenario.Ship.SensorRadius, scenario.Ship.Radius * 2));
        Destination = scenario.Destination;
        Weights = scenario.Weights;
        var random = new Random(scenario.Seed);
        int width = (int)Math.Ceiling(Math.Sqrt(ships.Length));
        for (int i = 0; i < ships.Length; i++)
        {
            var offset = new Vec2(i % width - (width - 1) * 0.5, i / width - (width - 1) * 0.5) * scenario.SpawnSpacing;
            var jitter = new Vec2(random.NextDouble() - 0.5, random.NextDouble() - 0.5) * (scenario.SpawnSpacing * 0.15);
            ships[i] = new(i, scenario.SpawnCenter + offset + jitter, default, random.NextDouble() * Math.Tau - Math.PI, 0);
        }
    }

    public SectorId SectorAt(Vec2 position) => new((long)Math.Floor(position.X / initial.SectorSize), (long)Math.Floor(position.Y / initial.SectorSize));

    public void Enqueue(SimulationCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.Tick < Tick) throw new ArgumentException("Commands cannot be scheduled in the past.");
        switch (command.Kind)
        {
            case CommandKind.Destination when command.Destination.IsFinite: break;
            case CommandKind.Weights when command.Weights is not null: command.Weights.Validate(); break;
            case CommandKind.AddShip when command.Position.IsFinite && scheduledShips < 1_000_000:
                scheduledShips++;
                break;
            case CommandKind.AddWell when command.Well is not null:
                command.Well.Validate();
                break;
            default: throw new ArgumentException("Invalid simulation command.");
        }
        if (!pending.TryGetValue(command.Tick, out var commands)) pending[command.Tick] = commands = [];
        commands.Add(command);
    }

    private void ApplyCommands(List<SimulationCommand> commands)
    {
        int index = Count;
        int additions = commands.Count(command => command.Kind == CommandKind.AddShip);
        if (additions > 0)
        {
            // Grow once per tick, even when placing a whole formation while paused.
            Array.Resize(ref ships, Count + additions);
            next = new ShipState[Count];
            Array.Resize(ref decisions, Count);
            grid = new(Count, Math.Max(Parameters.SensorRadius, Parameters.Radius * 2));
        }
        foreach (var command in commands)
        {
            switch (command.Kind)
            {
                case CommandKind.Destination:
                    Destination = command.Destination;
                    break;
                case CommandKind.Weights:
                    Weights = command.Weights!;
                    break;
                case CommandKind.AddShip:
                    ships[index] = new(index, command.Position, default, 0, 0);
                    index++;
                    break;
                case CommandKind.AddWell:
                    wells.Add(command.Well!);
                    fields.Add(new SoftenedGravity(command.Well!));
                    break;
            }
            appliedCommands.Add(command);
        }
    }

    public void Advance(int ticks = 1)
    {
        if (ticks < 0) throw new ArgumentOutOfRangeException(nameof(ticks));
        for (int step = 0; step < ticks; step++)
        {
            if (pending.Remove(Tick, out var commands))
                ApplyCommands(commands);
            grid.Build(ships);
            for (int i = 0; i < ships.Length; i++)
            {
                var state = ships[i];
                var neighbors = Sense(i);
                var desired = policy.DesiredVelocity(state, neighbors, Destination, Parameters, Weights);
                Vec2 gravity = default;
                foreach (var field in fields) gravity += field.Acceleration(state, Time);
                var command = FlightController.Compute(state, desired, gravity, Parameters);
                var forces = actuators.Apply(state, command, Parameters);
                next[i] = FlightController.Integrate(state, forces, gravity, TimeStep);
                if (!next[i].Position.IsFinite || !next[i].Velocity.IsFinite || !double.IsFinite(next[i].Heading) || !double.IsFinite(next[i].AngularVelocity))
                    throw new InvalidOperationException($"Non-finite state for ship {state.Id} at tick {Tick}.");
                decisions[i] = new(desired, gravity, command, neighbors.Count);
            }
            (ships, next) = (next, ships);
            Tick++;
        }
    }

    private NeighborSummary Sense(int index)
    {
        var state = ships[index];
        var cell = grid.Cell(state.Position);
        int count = 0;
        Vec2 center = default, velocity = default, separation = default;
        double sensorSquare = Parameters.SensorRadius * Parameters.SensorRadius;
        double separationRadius = Parameters.SeparationRadius;
        for (long x = cell.X - 1; x <= cell.X + 1; x++)
        for (long y = cell.Y - 1; y <= cell.Y + 1; y++)
        for (int j = grid.Head(x, y); j != -1; j = grid.Next(j))
        {
            if (j == index) continue;
            var other = ships[j];
            var delta = state.Position - other.Position;
            double square = delta.LengthSquared;
            if (square > sensorSquare) continue;
            count++;
            center += other.Position;
            velocity += other.Velocity;
            if (square < separationRadius * separationRadius)
            {
                double distance = Math.Sqrt(square);
                // Opposite deterministic directions for exact coincidences.
                var direction = distance > 1e-9 ? delta / distance : new Vec2(index < j ? -1 : 1, 0);
                separation += direction * (1 - distance / separationRadius);
            }
        }
        return count == 0 ? default : new(count, center / count, velocity / count, separation.Limited(1));
    }

    public ObservationSnapshot Snapshot() => new(Tick, Destination, Weights, (ShipState[])ships.Clone(), (Decision[])decisions.Clone());
    public ExperimentRecording Recording() => new(InitialScenario, appliedCommands.ToArray(), Tick);

    public static Simulation Replay(ExperimentRecording recording)
    {
        ArgumentNullException.ThrowIfNull(recording);
        ArgumentNullException.ThrowIfNull(recording.Commands);
        if (recording.EndTick < 0) throw new ArgumentException("Recording end tick cannot be negative.");
        var simulation = new Simulation(recording.Scenario);
        foreach (var command in recording.Commands)
        {
            ArgumentNullException.ThrowIfNull(command);
            if (command.Tick >= recording.EndTick) throw new ArgumentException("Recorded commands must precede the end tick.");
            simulation.Enqueue(command);
        }
        return simulation;
    }

    public SimulationMetrics Measure()
    {
        grid.Build(ships);
        double error = 0, speed = 0, neighborDistances = 0;
        Vec2 headings = default;
        long overlaps = 0, pairs = 0;
        int arrivals = 0, moving = 0;
        double sensorSquare = Parameters.SensorRadius * Parameters.SensorRadius;
        double overlapSquare = Math.Pow(Parameters.Radius * 2, 2);
        for (int i = 0; i < ships.Length; i++)
        {
            var ship = ships[i];
            double distance = (Destination - ship.Position).Length;
            error += distance;
            speed += ship.Velocity.Length;
            if (distance <= Parameters.ArrivalRadius && ship.Velocity.Length < 0.2) arrivals++;
            if (ship.Velocity.Length > 0.05) { headings += ship.Velocity.Normalized(); moving++; }
            var cell = grid.Cell(ship.Position);
            for (long x = cell.X - 1; x <= cell.X + 1; x++)
            for (long y = cell.Y - 1; y <= cell.Y + 1; y++)
            for (int j = grid.Head(x, y); j != -1; j = grid.Next(j))
            {
                if (j <= i) continue;
                double square = (ship.Position - ships[j].Position).LengthSquared;
                if (square < overlapSquare) overlaps++;
                if (square <= sensorSquare) { neighborDistances += Math.Sqrt(square); pairs++; }
            }
        }
        return new(Tick, Time, Count, error / Count, speed / Count, moving == 0 ? 0 : headings.Length / moving,
            pairs == 0 ? 0 : neighborDistances / pairs, pairs, overlaps, arrivals);
    }
}

public sealed record SimulationMetrics(long Tick, double SimulationSeconds, int Agents, double MeanArrivalError,
    double MeanSpeed, double VelocityAlignment, double MeanNeighborDistance, long NeighborPairs, long OverlapPairs, int Arrived);
