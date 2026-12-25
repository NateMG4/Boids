using SummerCivilization.Core;

int failed = 0;
Run("Inertial coasting has no drag or speed clamp", () =>
{
    var ship = new ShipState(1, new(2, 3), new(100, -7), 0.3, 0);
    for (int i = 0; i < 600; i++) ship = FlightController.Integrate(ship, default, default, 1.0 / 60);
    Near(ship.Position.X, 1002, 1e-8); Near(ship.Position.Y, -67, 1e-8);
    Equal(ship.Velocity, new Vec2(100, -7));
});
Run("Constant thrust follows semi-implicit Euler and respects mass", () =>
{
    var parameters = new ShipParameters { Mass = 2 };
    var actuator = new NewtonianActuators();
    var ship = new ShipState(0, default, default, 0, 0);
    for (int i = 0; i < 60; i++) ship = FlightController.Integrate(ship, actuator.Apply(ship, new(12, 0), parameters), default, 1.0 / 60);
    Near(ship.Velocity.X, 6, 1e-10); Near(ship.Position.X, 6 * 61.0 / 120, 1e-10);
});
Run("Thrust and torque are physically bounded", () =>
{
    var p = new ShipParameters { Mass = 2, Inertia = 4 };
    var model = new NewtonianActuators();
    var state = new ShipState(0, default, default, 0, 0);
    var forces = model.Apply(state, new(1000, -1000), p);
    Near(forces.Acceleration.X, 6, 1e-10); Near(forces.AngularAcceleration, -4, 1e-10);
    Near(model.Apply(state, new(-2, 0), p).Acceleration.Length, 0, 1e-10);
});
Run("Arrives from eight headings, with transverse and approaching initial velocities", () =>
{
    var policy = new LocalFlockingPolicy();
    var p = new ShipParameters();
    var actuator = new NewtonianActuators();
    foreach (var velocity in new[] { default(Vec2), new Vec2(0, 15), new Vec2(24, 0), new Vec2(-15, 0) })
    for (int heading = 0; heading < 8; heading++)
    {
        var ship = new ShipState(0, new(-100, 0), velocity, heading * Math.PI / 4, 0);
        for (int tick = 0; tick < 7200; tick++)
        {
            var desired = policy.DesiredVelocity(ship, default, default, p, BehaviorWeights.GuidanceOnly);
            var command = FlightController.Compute(ship, desired, default, p);
            ship = FlightController.Integrate(ship, actuator.Apply(ship, command, p), default, 1.0 / 60);
        }
        Check(ship.Position.Length <= p.ArrivalRadius && ship.Velocity.Length < 0.2,
            $"heading {heading}, initial {velocity}, position {ship.Position.Length:F3}, speed {ship.Velocity.Length:F3}");
    }
});
Run("Braking actually flips the ship", () =>
{
    var ship = new ShipState(0, default, new(20, 0), 0, 0);
    var p = new ShipParameters();
    var actuator = new NewtonianActuators();
    bool reversed = false;
    for (int tick = 0; tick < 2400; tick++)
    {
        var command = FlightController.Compute(ship, default, default, p);
        if (Vec2.FromAngle(ship.Heading).X < -0.9 && command.Thrust > 0) reversed = true;
        ship = FlightController.Integrate(ship, actuator.Apply(ship, command, p), default, 1.0 / 60);
    }
    Check(reversed && ship.Velocity.Length < 0.2, "Ship did not flip and stop.");
});
Run("Gravity is finite at its source and continuous across sectors", () =>
{
    var gravity = new SoftenedGravity(new(new(0, 0)));
    var ship = new ShipState(0, default, default, 0, 0);
    Equal(gravity.Acceleration(ship, 0), default(Vec2));
    var left = gravity.Acceleration(ship with { Position = new(-1e-6, 30) }, 0);
    var right = gravity.Acceleration(ship with { Position = new(1e-6, 30) }, 0);
    Check(left.IsFinite && (left - right).Length < 1e-5, "Discontinuous gravity.");
    var simulation = new Simulation(Scenario.Vacuum);
    Equal(simulation.SectorAt(new(-0.1, 5)), new SectorId(-1, 0));
    Equal(simulation.SectorAt(new(0.1, 5)), new SectorId(0, 0));
    var crossed = FlightController.Integrate(ship with { Position = new(-0.1, 5), Velocity = new(12, 0) }, default, default, 1.0 / 60);
    Near(crossed.Position.X, 0.1, 1e-12); Equal(crossed.Velocity, new Vec2(12, 0));
});
Run("Grid sensing and overlap metrics agree with brute force across negative coordinates", () =>
{
    var s = new Simulation(Scenario.Vacuum with { AgentCount = 81, SpawnCenter = new(0, 0), SpawnSpacing = 1.5 });
    var before = s.Snapshot();
    s.Advance();
    for (int i = 0; i < s.Count; i++)
    {
        int expected = before.Ships.Count(ship => ship.Id != i && (ship.Position - before.Ships[i].Position).Length <= s.Parameters.SensorRadius);
        Equal(s.Decisions[i].Neighbors, expected);
    }
    var after = s.Snapshot();
    long pairs = 0, overlaps = 0;
    for (int i = 0; i < s.Count; i++)
    for (int j = i + 1; j < s.Count; j++)
    {
        double distance = (after.Ships[i].Position - after.Ships[j].Position).Length;
        if (distance < s.Parameters.Radius * 2) overlaps++;
        if (distance <= s.Parameters.SensorRadius) pairs++;
    }
    Equal(s.Measure().OverlapPairs, overlaps); Equal(s.Measure().NeighborPairs, pairs);
});
Run("Replay matches irregular viewer tick batches and snapshot reads", () =>
{
    var viewer = new Simulation(Scenario.Gravity with { AgentCount = 32 });
    viewer.Enqueue(new(12, CommandKind.Destination, new(30, -20)));
    viewer.Enqueue(new(12, CommandKind.Destination, new(80, 100)));
    viewer.Enqueue(new(103, CommandKind.Weights, Weights: new(2, 0.5, 0.1)));
    for (int i = 0; i < 60; i++) { viewer.Advance(i % 7 + 1); _ = viewer.Snapshot(); _ = viewer.Measure(); }
    string json = System.Text.Json.JsonSerializer.Serialize(viewer.Recording(), ExperimentJson.Options);
    var recording = System.Text.Json.JsonSerializer.Deserialize<ExperimentRecording>(json, ExperimentJson.Options)!;
    var replay = Simulation.Replay(recording);
    while (replay.Tick < recording.EndTick) replay.Advance();
    Equal(StateFingerprint.Compute(viewer), StateFingerprint.Compute(replay));
    Check(viewer.Ships.SequenceEqual(replay.Ships), "Replay state differs.");
});
Run("Workspace placements share a tick and replay with live gravity", () =>
{
    var lab = new Simulation(Scenario.Vacuum with { AgentCount = 1 });
    lab.Enqueue(new(0, CommandKind.AddShip, Position: new(10, 20)));
    lab.Enqueue(new(0, CommandKind.AddShip, Position: new(20, 20)));
    lab.Enqueue(new(0, CommandKind.AddWell, Well: new GravitySource(new(50, 20))));
    Equal(lab.Count, 1);
    Equal(lab.Wells.Count, 0);
    lab.Advance();
    Equal(lab.Count, 3);
    Equal(lab.Ships[2].Id, 2);
    Equal(lab.Wells.Count, 1);
    Check(lab.Decisions[1].Gravity.X > 0, "New well must affect new ships immediately.");
    Check(lab.Decisions[1].Neighbors == 1, "New ships must sense one another.");
    lab.Advance(60);
    var replay = Simulation.Replay(lab.Recording());
    replay.Advance(61);
    Equal(StateFingerprint.Compute(lab), StateFingerprint.Compute(replay));
    Throws(() => lab.Enqueue(new(lab.Tick, CommandKind.AddWell)));
    Throws(() => lab.Enqueue(new(lab.Tick, CommandKind.AddShip, Position: new(double.NaN, 0))));
});
Run("Commands apply only at tick boundaries and reject malformed input", () =>
{
    var s = new Simulation(Scenario.Vacuum);
    var target = new Vec2(1, 2);
    s.Enqueue(new(1, CommandKind.Destination, target));
    s.Advance(); Check(s.Destination != target, "Applied too early.");
    s.Advance(); Equal(s.Destination, target);
    Throws(() => s.Enqueue(new(0, CommandKind.Destination, target)));
    Throws(() => s.Enqueue(new(2, CommandKind.Weights)));
    Throws(() => new Simulation(Scenario.Vacuum with { TimeStep = double.NaN }));
    Throws(() => new Simulation(Scenario.Gravity with { GravitySources = [new(default, Softening: 0)] }));
});
Run("Scenario copies and snapshots cannot mutate live simulation", () =>
{
    var scenario = Scenario.Gravity;
    var s = new Simulation(scenario);
    scenario.GravitySources[0] = new(default, 0);
    var snapshot = s.Snapshot(); snapshot.Ships[0] = default;
    Check(s.InitialScenario.GravitySources[0].Strength > 0 && s.Ships[0].Position != default, "Mutable state leaked.");
});
Run("A long gravity run remains finite", () =>
{
    var s = new Simulation(Scenario.Gravity with { AgentCount = 32 }); s.Advance(7200);
    Check(s.Ships.ToArray().All(ship => ship.Position.IsFinite && ship.Velocity.IsFinite), "Non-finite state.");
});
Console.WriteLine(failed == 0 ? "All checks passed." : $"{failed} checks failed.");
return failed == 0 ? 0 : 1;

void Run(string name, Action test)
{
    try { test(); Console.WriteLine($"PASS {name}"); }
    catch (Exception ex) { failed++; Console.Error.WriteLine($"FAIL {name}: {ex.Message}"); }
}
static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
static void Near(double actual, double expected, double tolerance) => Check(Math.Abs(actual - expected) <= tolerance, $"Expected {expected}, got {actual}.");
static void Equal<T>(T actual, T expected) => Check(EqualityComparer<T>.Default.Equals(actual, expected), $"Expected {expected}, got {actual}.");
static void Throws(Action action) { try { action(); } catch (ArgumentException) { return; } throw new Exception("Expected rejection."); }
