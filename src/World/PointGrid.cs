using Godot;

namespace UnitSport.World;

/// <summary>
/// Numbered points in a flat grid of square cells (#2844): the ones that can be within a cell's width of a place, without looking
/// at them all. The numbers come in no useful order, and points further away come too: the caller measures.
/// </summary>
/// <param name="cell">The cell's width (m): at least the reach the caller looks for.</param>
public sealed class PointGrid(float cell)
{
    private readonly Dictionary<(int, int), List<int>> _cells = new();
    private readonly List<int> _near = new();

    private (int X, int Z) CellOf(Vector3 p) => (Mathf.FloorToInt(p.X / cell), Mathf.FloorToInt(p.Z / cell));

    public void Add(Vector3 at, int number)
    {
        var key = CellOf(at);
        if (!_cells.TryGetValue(key, out var held)) _cells[key] = held = new();
        held.Add(number);
    }

    /// <summary>The numbers of the points in the cell of <paramref name="at"/> and the eight round it. The list is reused: read it before the next call.</summary>
    public List<int> Near(Vector3 at)
    {
        _near.Clear();
        var (x, z) = CellOf(at);
        for (int i = x - 1; i <= x + 1; i++)
            for (int j = z - 1; j <= z + 1; j++)
                if (_cells.TryGetValue((i, j), out var held)) _near.AddRange(held);
        return _near;
    }
}
