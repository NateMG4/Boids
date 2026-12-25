namespace SummerCivilization.Core;

// Linked indices avoid per-ship lists and per-tick neighbor allocations. Dense cells remain quadratic: measure them explicitly.
internal sealed class SpatialGrid(int capacity, double cellSize)
{
    private readonly Dictionary<(long X, long Y), int> heads = new(capacity);
    private readonly int[] next = new int[capacity];
    public (long X, long Y) Cell(Vec2 position) => ((long)Math.Floor(position.X / cellSize), (long)Math.Floor(position.Y / cellSize));
    public int Head(long x, long y) => heads.GetValueOrDefault((x, y), -1);
    public int Next(int index) => next[index];
    public void Build(ReadOnlySpan<ShipState> ships)
    {
        heads.Clear();
        for (int i = ships.Length - 1; i >= 0; i--)
        {
            var cell = Cell(ships[i].Position);
            next[i] = heads.GetValueOrDefault(cell, -1);
            heads[cell] = i;
        }
    }
}
