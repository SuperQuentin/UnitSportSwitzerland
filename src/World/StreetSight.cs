using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.World;

/// <summary>
/// What a player in a town can see of the streets (#2717, street life S42): the cells within a cell of a road or a walkway are
/// street space, open to the eye; any other cell is a block of houses. A line that leaves the street space is blocked, so a
/// car round a corner is out of sight and one down the street the player stands on is not. Squares and parks with no path
/// across count as houses (a car may show up across one). Pure, so the plain tests run it.
/// </summary>
public sealed class StreetSight
{
    /// <summary>The grid's cell (m): with its neighbours, about a street's width either side of a lane or a walkway.</summary>
    public const float Cell = 6f;

    /// <summary>The line's first metres (the player's own street corner) and last (the spot's own street) are not looked at.</summary>
    public const float SkipFrom = 12f, SkipTo = 6f;

    private const float Step = 3f;

    private readonly HashSet<long> _open = new();

    /// <summary>Whether anything was marked: an empty grid hides nothing.</summary>
    public bool Any => _open.Count > 0;

    public void Clear() => _open.Clear();

    private static long Key(float x, float z) => ((long)MathF.Floor(x / Cell) << 32) ^ (uint)(int)MathF.Floor(z / Cell);

    /// <summary>Marks the cells along a polyline and their neighbours as street space.</summary>
    public void Mark(ReadOnlySpan<Vector3> line)
    {
        for (int i = 0; i + 1 < line.Length; i++)
        {
            var a = line[i]; var b = line[i + 1];
            float len = new Vector2(b.X - a.X, b.Z - a.Z).Length();
            int steps = Math.Max(1, (int)(len / (Cell * 0.5f)));
            for (int s = 0; s <= steps; s++)
            {
                var p = a.Lerp(b, (float)s / steps);
                for (int dx = -1; dx <= 1; dx++)
                    for (int dz = -1; dz <= 1; dz++)
                        _open.Add(Key(p.X + dx * Cell, p.Z + dz * Cell));
            }
        }
    }

    /// <summary>Whether the line from <paramref name="from"/> to <paramref name="to"/> leaves the street space (houses between).</summary>
    public bool Blocked(Vector3 from, Vector3 to)
    {
        float d = new Vector2(to.X - from.X, to.Z - from.Z).Length();
        for (float s = SkipFrom; s < d - SkipTo; s += Step)
        {
            var p = from.Lerp(to, s / d);
            if (!_open.Contains(Key(p.X, p.Z))) return true;
        }
        return false;
    }
}
