namespace SummerCivilization.Core;

public static class StateFingerprint
{
    // Diagnostic identity for same-runtime replay, not a cross-platform or cryptographic guarantee.
    public static ulong Compute(Simulation simulation)
    {
        ulong hash = 14695981039346656037;
        void Add(long value) { unchecked { hash = (hash ^ (ulong)value) * 1099511628211; } }
        void Number(double value) => Add(BitConverter.DoubleToInt64Bits(value));
        Add(simulation.Tick);
        Number(simulation.Destination.X); Number(simulation.Destination.Y);
        Number(simulation.Weights.Separation); Number(simulation.Weights.Alignment); Number(simulation.Weights.Cohesion);
        foreach (var ship in simulation.Ships)
        {
            Add(ship.Id); Number(ship.Position.X); Number(ship.Position.Y);
            Number(ship.Velocity.X); Number(ship.Velocity.Y); Number(ship.Heading); Number(ship.AngularVelocity);
        }
        return hash;
    }
}
