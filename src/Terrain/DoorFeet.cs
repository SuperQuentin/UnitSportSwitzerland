using Godot;

namespace UnitSport.Terrain;

/// <summary>A door as the bank rule sees it (#3166): where it is and which way it faces, in plan (the tile's frame, x and z).</summary>
public readonly record struct DoorFoot(Vector2 At, Vector2 Out);

/// <summary>
/// The ground kept paved before the doors on a bank (#3166): a square <see cref="PavingGrade.FootM"/> to each side of a door,
/// set square to its wall, and a strip as deep along the wall between two doors of one facade line less than
/// <see cref="GapM"/> apart. Its edge is a line along the facade, not a ring of single points round each door, which on a
/// street of doors read as a checkerboard of paving and grass. Built once a leaf; <see cref="Contains"/> looks at the strips of
/// one square only.
/// </summary>
public sealed class DoorFeet
{
    /// <summary>Two doors of one facade line this near (m) share one strip of paving along the wall.</summary>
    public const float GapM = 12f;

    /// <summary>Doors face the same way when their outward directions agree this well (cosine), and stand in one line when
    /// one is at most <see cref="LineM"/> in front of the other's wall.</summary>
    private const float SameWay = 0.98f, LineM = 0.6f;

    /// <summary>How far behind its wall a strip between doors reaches (m): the wall's thickness, no further into another facade.</summary>
    private const float BehindM = 0.5f;

    private const float CellM = 8f;

    private readonly record struct Strip(Vector2 O, Vector2 T, Vector2 N, float U0, float U1, float S0, float S1);

    private readonly Dictionary<(int, int), List<Strip>> _cells = [];
    private readonly Dictionary<(int, int), List<Vector2>> _doorCells = [];

    public DoorFeet(IReadOnlyList<DoorFoot> doors)
    {
        const float foot = PavingGrade.FootM;
        var normals = new Vector2[doors.Count];
        for (int a = 0; a < doors.Count; a++)
        {
            var n = doors[a].Out;
            normals[a] = n.LengthSquared() > 0.25f ? n.Normalized() : new Vector2(0, 1);
        }
        // the doors in squares of GapM, so a door's partners are looked for in nine squares only
        var byCell = new Dictionary<(int, int), List<int>>();
        for (int a = 0; a < doors.Count; a++)
        {
            var cell = ((int)MathF.Floor(doors[a].At.X / GapM), (int)MathF.Floor(doors[a].At.Y / GapM));
            if (!byCell.TryGetValue(cell, out var list)) byCell[cell] = list = [];
            list.Add(a);
        }
        for (int a = 0; a < doors.Count; a++)
        {
            var o = doors[a].At;
            var n = normals[a];
            if (!_doorCells.TryGetValue(CellOf(o), out var at)) _doorCells[CellOf(o)] = at = [];
            at.Add(o);
            var t = new Vector2(-n.Y, n.X);
            Add(new Strip(o, t, n, -foot, foot, -foot, foot));
            int ce = (int)MathF.Floor(o.X / GapM), cn = (int)MathF.Floor(o.Y / GapM);
            for (int de = -1; de <= 1; de++)
                for (int dn = -1; dn <= 1; dn++)
                    if (byCell.TryGetValue((ce + de, cn + dn), out var near))
                        foreach (int b in near)
                            Pair(b);

            void Pair(int b)
            {
                if (b <= a || n.Dot(normals[b]) < SameWay) return;
                var d = doors[b].At - o;
                float u = d.Dot(t);
                if (MathF.Abs(d.Dot(n)) > LineM || MathF.Abs(u) > GapM) return;
                Add(new Strip(o, t, n, MathF.Min(0, u), MathF.Max(0, u), -BehindM, foot));
            }
        }
    }

    /// <summary>Whether the point (the tile's frame) lies in a door's foot.</summary>
    public bool Contains(Vector2 p)
    {
        if (!_cells.TryGetValue(CellOf(p), out var near)) return false;
        foreach (var s in near)
        {
            var d = p - s.O;
            float u = d.Dot(s.T), w = d.Dot(s.N);
            if (u >= s.U0 && u <= s.U1 && w >= s.S0 && w <= s.S1) return true;
        }
        return false;
    }

    /// <summary>Whether a door stands within <paramref name="m"/> (at most <see cref="CellM"/>) of the point.</summary>
    public bool Near(Vector2 p, float m)
    {
        var (x, y) = CellOf(p);
        for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
                if (_doorCells.TryGetValue((x + dx, y + dy), out var list))
                    foreach (var d in list)
                        if (d.DistanceSquaredTo(p) < m * m) return true;
        return false;
    }

    private static (int, int) CellOf(Vector2 p) => ((int)MathF.Floor(p.X / CellM), (int)MathF.Floor(p.Y / CellM));

    private void Add(Strip s)
    {
        // the strip's corners bound the squares it is filed in
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        foreach (float u in (ReadOnlySpan<float>)[s.U0, s.U1])
            foreach (float w in (ReadOnlySpan<float>)[s.S0, s.S1])
            {
                var c = s.O + s.T * u + s.N * w;
                minX = MathF.Min(minX, c.X); maxX = MathF.Max(maxX, c.X);
                minY = MathF.Min(minY, c.Y); maxY = MathF.Max(maxY, c.Y);
            }
        var (x0, y0) = CellOf(new Vector2(minX, minY));
        var (x1, y1) = CellOf(new Vector2(maxX, maxY));
        for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
            {
                if (!_cells.TryGetValue((x, y), out var list)) _cells[(x, y)] = list = [];
                list.Add(s);
            }
    }
}
