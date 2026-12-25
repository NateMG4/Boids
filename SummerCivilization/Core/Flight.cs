namespace SummerCivilization.Core;

// Policies see observations, not mutable world state. Future executable modules implement this boundary through an isolated host.
public interface IBehaviorPolicy
{
    Vec2 DesiredVelocity(in ShipState ship, in NeighborSummary neighbors, Vec2 destination, ShipParameters parameters, BehaviorWeights weights);
}

public interface IActuatorModel
{
    AppliedForces Apply(in ShipState state, in ActuatorCommand command, ShipParameters parameters);
}

public interface IEnvironmentalForce
{
    Vec2 Acceleration(in ShipState state, double simulationTime);
}

public sealed class NewtonianActuators : IActuatorModel
{
    public AppliedForces Apply(in ShipState state, in ActuatorCommand command, ShipParameters parameters) => new(
        Vec2.FromAngle(state.Heading) * (Math.Clamp(command.Thrust, 0, parameters.MaxThrust) / parameters.Mass),
        Math.Clamp(command.Torque, -parameters.MaxTorque, parameters.MaxTorque) / parameters.Inertia);
}

public sealed class SoftenedGravity(GravitySource source) : IEnvironmentalForce
{
    public Vec2 Acceleration(in ShipState state, double simulationTime)
    {
        var displacement = source.Position - state.Position;
        double softenedSquare = displacement.LengthSquared + source.Softening * source.Softening;
        return displacement * (source.Strength / (softenedSquare * Math.Sqrt(softenedSquare)));
    }
}

public sealed class LocalFlockingPolicy : IBehaviorPolicy
{
    public Vec2 DesiredVelocity(in ShipState ship, in NeighborSummary neighbors, Vec2 destination, ShipParameters parameters, BehaviorWeights weights)
    {
        var offset = destination - ship.Position;
        double distance = offset.Length;
        double acceleration = parameters.MaxThrust / parameters.Mass;
        // A full rest-to-rest half turn at maximum torque, plus time to settle the current yaw rate.
        double turnTime = 2 * Math.Sqrt(Math.PI * parameters.Inertia / parameters.MaxTorque)
            + Math.Abs(ship.AngularVelocity) * parameters.Inertia / parameters.MaxTorque;
        // Solve d = v * turnTime + v² / (2a); use a conservative braking acceleration.
        double braking = acceleration * 0.65;
        double usableDistance = Math.Max(0, distance - parameters.ArrivalRadius * 0.5);
        double safeSpeed = 2 * braking * usableDistance /
            (Math.Sqrt(braking * braking * turnTime * turnTime + 2 * braking * usableDistance) + braking * turnTime);
        var guidance = offset.Normalized() * Math.Min(parameters.CruiseSpeed, safeSpeed);
        if (neighbors.Count == 0) return guidance;
        var alignment = (neighbors.AverageVelocity - ship.Velocity) * weights.Alignment;
        var cohesion = (neighbors.Center - ship.Position) * (weights.Cohesion * 0.2);
        var separation = neighbors.Separation * (weights.Separation * parameters.CruiseSpeed);
        return (guidance + alignment + cohesion + separation).Limited(parameters.CruiseSpeed);
    }
}

public static class FlightController
{
    public static ActuatorCommand Compute(in ShipState state, Vec2 desiredVelocity, Vec2 environment, ShipParameters parameters)
    {
        // Counter external acceleration as well as velocity error. Angular control never sets heading directly.
        var requestedAcceleration = (desiredVelocity - state.Velocity) * 1.5 - environment;
        if (requestedAcceleration.LengthSquared < 1e-8)
            return new(0, Math.Clamp(-state.AngularVelocity * 8 * parameters.Inertia, -parameters.MaxTorque, parameters.MaxTorque));
        double headingError = WrapAngle(Math.Atan2(requestedAcceleration.Y, requestedAcceleration.X) - state.Heading);
        double angularAcceleration = parameters.MaxTorque / parameters.Inertia;
        double targetYawRate = Math.Sign(headingError) * Math.Min(4, Math.Sqrt(2 * angularAcceleration * Math.Abs(headingError)));
        targetYawRate = Math.Clamp(headingError * 5, -Math.Abs(targetYawRate), Math.Abs(targetYawRate));
        double torque = Math.Clamp((targetYawRate - state.AngularVelocity) * 8 * parameters.Inertia, -parameters.MaxTorque, parameters.MaxTorque);
        double alignment = Math.Max(0, Vec2.Dot(Vec2.FromAngle(state.Heading), requestedAcceleration.Normalized()));
        // A narrow gate avoids accelerating sideways while flipping to brake.
        double gate = alignment > 0.95 ? (alignment - 0.95) / 0.05 : 0;
        double thrust = Math.Min(parameters.MaxThrust, requestedAcceleration.Length * parameters.Mass) * gate;
        return new(thrust, torque);
    }

    public static ShipState Integrate(in ShipState state, AppliedForces forces, Vec2 environment, double dt)
    {
        var velocity = state.Velocity + (forces.Acceleration + environment) * dt;
        double angularVelocity = state.AngularVelocity + forces.AngularAcceleration * dt;
        return state with
        {
            Velocity = velocity,
            Position = state.Position + velocity * dt,
            AngularVelocity = angularVelocity,
            Heading = WrapAngle(state.Heading + angularVelocity * dt)
        };
    }

    public static double WrapAngle(double angle) => Math.IEEERemainder(angle, 2 * Math.PI);
}
