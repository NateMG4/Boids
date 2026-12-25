using System.Text.Json;
using System.Text.Json.Serialization;

namespace SummerCivilization.Core;

public readonly record struct Vec2(double X, double Y)
{
    [JsonIgnore] public double LengthSquared => X * X + Y * Y;
    [JsonIgnore] public double Length => Math.Sqrt(LengthSquared);
    [JsonIgnore] public bool IsFinite => double.IsFinite(X) && double.IsFinite(Y);
    public Vec2 Normalized() => Length > 1e-12 ? this / Length : default;
    public static Vec2 FromAngle(double angle) => new(Math.Cos(angle), Math.Sin(angle));
    public static double Dot(Vec2 a, Vec2 b) => a.X * b.X + a.Y * b.Y;
    public static Vec2 operator +(Vec2 a, Vec2 b) => new(a.X + b.X, a.Y + b.Y);
    public static Vec2 operator -(Vec2 a, Vec2 b) => new(a.X - b.X, a.Y - b.Y);
    public static Vec2 operator *(Vec2 a, double b) => new(a.X * b, a.Y * b);
    public static Vec2 operator /(Vec2 a, double b) => new(a.X / b, a.Y / b);
    public Vec2 Limited(double maximum) => LengthSquared > maximum * maximum ? Normalized() * maximum : this;
}

public readonly record struct ShipState(int Id, Vec2 Position, Vec2 Velocity, double Heading, double AngularVelocity);
public readonly record struct ActuatorCommand(double Thrust, double Torque);
public readonly record struct AppliedForces(Vec2 Acceleration, double AngularAcceleration);
public readonly record struct SectorId(long X, long Y);
public readonly record struct NeighborSummary(int Count, Vec2 Center, Vec2 AverageVelocity, Vec2 Separation);
public readonly record struct Decision(Vec2 DesiredVelocity, Vec2 Gravity, ActuatorCommand Actuators, int Neighbors);
public sealed record ShipParameters
{
    public double Mass { get; init; } = 1;
    public double Inertia { get; init; } = 1;
    public double MaxThrust { get; init; } = 12;
    public double MaxTorque { get; init; } = 16;
    public double Radius { get; init; } = 1;
    public double CruiseSpeed { get; init; } = 24;
    public double ArrivalRadius { get; init; } = 1;
    public double SensorRadius { get; init; } = 24;
    public double SeparationRadius { get; init; } = 6;
    internal void Validate()
    {
        foreach (var value in new[] { Mass, Inertia, MaxThrust, MaxTorque, Radius, CruiseSpeed, ArrivalRadius, SensorRadius, SeparationRadius })
            if (!double.IsFinite(value) || value <= 0) throw new ArgumentException("Ship parameters must be positive and finite.");
        if (SeparationRadius > SensorRadius) throw new ArgumentException("Separation radius must not exceed sensor radius.");
    }
}

public sealed record BehaviorWeights(double Separation = 1.4, double Alignment = 0.3, double Cohesion = 0.15)
{
    public static BehaviorWeights GuidanceOnly => new(0, 0, 0);
    public void Validate()
    {
        foreach (double value in new[] { Separation, Alignment, Cohesion })
            if (!double.IsFinite(value) || value < 0 || value > 10) throw new ArgumentException("Behavior weights must be between 0 and 10.");
    }
}

public sealed record GravitySource(Vec2 Position, double Strength = 2500, double Softening = 15)
{
    internal void Validate()
    {
        if (!Position.IsFinite || !double.IsFinite(Strength) || Strength < 0 || !double.IsFinite(Softening) || Softening <= 0)
            throw new ArgumentException("Gravity sources need finite positions, nonnegative strength, and positive softening.");
    }
}

public sealed record Scenario
{
    public string Name { get; init; } = "Vacuum crossing";
    public int Seed { get; init; } = 42;
    public int AgentCount { get; init; } = 100;
    public double TimeStep { get; init; } = 1.0 / 60;
    public double SectorSize { get; init; } = 240;
    public Vec2 SpawnCenter { get; init; } = new(-120, 120);
    public double SpawnSpacing { get; init; } = 9;
    public Vec2 Destination { get; init; } = new(150, 120);
    public ShipParameters Ship { get; init; } = new();
    public BehaviorWeights Weights { get; init; } = new();
    public GravitySource[] GravitySources { get; init; } = [];
    public static Scenario Vacuum => new();
    public static Scenario Gravity => new()
    {
        Name = "Gravity crossing",
        GravitySources = [new(new(90, 165))]
    };
    public void Validate()
    {
        if (AgentCount is < 1 or > 1_000_000) throw new ArgumentException("Agent count must be 1..1,000,000.");
        if (!double.IsFinite(TimeStep) || TimeStep <= 0 || TimeStep > 0.1) throw new ArgumentException("Time step must be in (0, 0.1].");
        if (!double.IsFinite(SectorSize) || SectorSize <= 0 || !double.IsFinite(SpawnSpacing) || SpawnSpacing <= 0)
            throw new ArgumentException("Sector size and spawn spacing must be positive and finite.");
        if (!SpawnCenter.IsFinite || !Destination.IsFinite) throw new ArgumentException("Scenario positions must be finite.");
        ArgumentNullException.ThrowIfNull(Ship);
        ArgumentNullException.ThrowIfNull(Weights);
        ArgumentNullException.ThrowIfNull(GravitySources);
        Ship.Validate(); Weights.Validate();
        foreach (var source in GravitySources) { ArgumentNullException.ThrowIfNull(source); source.Validate(); }
    }
}

public enum CommandKind { Destination, Weights, AddShip, AddWell }
public sealed record SimulationCommand(long Tick, CommandKind Kind, Vec2 Destination = default, BehaviorWeights? Weights = null,
    Vec2 Position = default, GravitySource? Well = null);
public sealed record ExperimentRecording(Scenario Scenario, SimulationCommand[] Commands, long EndTick);
public sealed record ObservationSnapshot(long Tick, Vec2 Destination, BehaviorWeights Weights, ShipState[] Ships, Decision[] Decisions);

public static class ExperimentJson
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter() }
    };
    public static T Read<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options)
        ?? throw new ArgumentException($"Empty JSON in {path}.");
    public static void Write<T>(string path, T data) => File.WriteAllText(path, JsonSerializer.Serialize(data, Options));
}
