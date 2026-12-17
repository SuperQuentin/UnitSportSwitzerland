using System.Numerics;

namespace UnitSport.Interiors;

/// <summary>Whether a person can walk through a room among its pieces: the rules' own grid, 0.1 m cells and a walker 0.24 m wide.</summary>
public static class HarmonyWalk
{
    private const float Cell = 0.1f, Radius = 0.24f;

    /// <summary>
    /// Whether from the first door a person reaches every other door and a spot at every main piece (a bed's sides and foot, a
    /// desk's chair, a sofa's front, a stove's cook, a toilet's front).
    /// </summary>
    public static bool Reaches(HRoom r, IReadOnlyList<HPiece> pieces)
    {
        var doors = r.Doors.ToList();
        var poly = r.Poly.Length >= 3 ? r.Poly : HGeo.RectPoly(r.Core);
        float x0 = poly.Min(c => c.X), z0 = poly.Min(c => c.Y), x1 = poly.Max(c => c.X), z1 = poly.Max(c => c.Y);
        int nx = (int)((x1 - x0) / Cell) + 1, nz = (int)((z1 - z0) / Cell) + 1;
        var solid = pieces.Where(p => p.OnFloor).Select(p => p.Rect.Grow(Radius - 0.02f)).ToList();
        bool Open(int i, int j)
        {
            var q = new Vector2(x0 + i * Cell, z0 + j * Cell);
            return r.Contains(q) && r.EdgeDistance(q) >= 0.06f && !solid.Any(s => s.Contains(q));
        }
        int Idx(Vector2 q) => Math.Clamp((int)MathF.Round((q.Y - z0) / Cell), 0, nz - 1) * nx + Math.Clamp((int)MathF.Round((q.X - x0) / Cell), 0, nx - 1);
        var open = new bool[nx * nz];
        for (int j = 0; j < nz; j++)
            for (int i = 0; i < nx; i++) open[j * nx + i] = Open(i, j);
        var reached = new bool[open.Length];
        // seeds: a step inside every door, which may stand on a cell the grid shuts (a piece at the wall): such a door is shut
        var seeds = doors.Select(d => Idx(d.Inside(0.35f))).ToList();
        if (seeds.Count == 0) return true;
        if (!open[seeds[0]]) return false;
        var stack = new Stack<int>();
        stack.Push(seeds[0]);
        reached[seeds[0]] = true;
        while (stack.Count > 0)
        {
            int c = stack.Pop(), i = c % nx, j = c / nx;
            foreach (int n in new[] { i > 0 ? c - 1 : -1, i < nx - 1 ? c + 1 : -1, j > 0 ? c - nx : -1, j < nz - 1 ? c + nx : -1 })
                if (n >= 0 && open[n] && !reached[n]) { reached[n] = true; stack.Push(n); }
        }
        if (seeds.Any(s => !reached[s])) return false;
        bool Near(Vector2 q, float reach)
        {
            int ri = (int)(reach / Cell);
            int ci = Math.Clamp((int)MathF.Round((q.X - x0) / Cell), 0, nx - 1), cj = Math.Clamp((int)MathF.Round((q.Y - z0) / Cell), 0, nz - 1);
            for (int j = Math.Max(0, cj - ri); j <= Math.Min(nz - 1, cj + ri); j++)
                for (int i = Math.Max(0, ci - ri); i <= Math.Min(nx - 1, ci + ri); i++)
                    if (reached[j * nx + i] && new Vector2(x0 + i * Cell, z0 + j * Cell).DistanceTo(q) <= reach) return true;
            return false;
        }
        foreach (var p in pieces.Where(p => p.Role is HRole.Bed or HRole.Desk or HRole.Sofa or HRole.Stove or HRole.Toilet))
        {
            var f = p.Front;
            var side = new Vector2(-f.Y, f.X);
            bool ok = p.Role == HRole.Bed
                ? Near(p.Centre + side * (p.W / 2 + 0.45f), 0.6f) || Near(p.Centre - side * (p.W / 2 + 0.45f), 0.6f) || Near(p.Centre + f * (p.D / 2 + 0.45f), 0.6f)
                : Near(p.Centre + f * (p.D / 2 + 0.45f), p.Role is HRole.Desk or HRole.Sofa ? 1.1f : 0.7f);
            if (!ok) return false;
        }
        return true;
    }
}

/// <summary>Which positions a piece may be tried at.</summary>
[Flags]
public enum HFamily
{
    /// <summary>Back to a wall, at the gaps given.</summary>
    Wall = 1,
    /// <summary>Front toward a wall, at the gaps given: a desk with the sitter's back to the room's wall behind them.</summary>
    Facing = 2,
    /// <summary>Anywhere on a 0.25 m grid, all four turns.</summary>
    Grid = 4,
}

/// <summary>
/// Candidate positions of a piece in a room and their order: every position and turn the family allows, those that break a hard
/// constraint dropped, the rest by what the rules give them, ties by tidiness (a piece centred on its wall) and then by the order tried,
/// so a room always comes out the same.
/// </summary>
public static class HarmonyPlacer
{
    /// <summary>How far a piece stands from the wall plane: the wall's half thickness and a margin (<c>InteriorGenerator.WallInset</c> + 0.02).</summary>
    public const float Inset = 0.08f;

    public sealed record Candidate(HPiece Piece, float Score);

    /// <param name="placed">Pieces already in the room (floor pieces keep clear of each other by <paramref name="gap"/>).</param>
    /// <param name="blocked">Floor kept clear: doorways' lanes, stairs, holes.</param>
    /// <param name="gaps">Distances from the wall to try (0: hugging it).</param>
    public static List<Candidate> Rank(HRoom r, IReadOnlyList<HPiece> placed, IReadOnlyList<HRect> blocked, HPiece proto, HFamily family,
        float[] gaps, float gap, int maxTurns = 4, Func<HPiece, float>? bonus = null, Func<HPiece, bool>? accept = null)
    {
        // a piece that makes a room's look sits in the middle of its wall; the rest keep to the corners
        bool centred = proto.Role is HRole.Bed or HRole.Sofa or HRole.Desk or HRole.Table or HRole.Tv or HRole.Mirror or HRole.Painting or HRole.Clock or HRole.Curtain;
        var list = new List<(HPiece P, float Tidy, int Order)>();
        int order = 0;
        void Try(HPiece c, float tidy)
        {
            order++;
            if (Valid(r, placed, blocked, c, gap) && (accept == null || accept(c))) list.Add((c, tidy, order));
        }
        foreach (int turns in Enumerable.Range(0, maxTurns))
        {
            var p = proto with { Turns = turns };
            float hx = p.HalfX, hz = p.HalfZ;
            if ((family & (HFamily.Wall | HFamily.Facing)) != 0)
            {
                // the wall a piece's back (Wall) or front (Facing) is to: turns 0 -> -Z, 1 -> -X, 2 -> +Z, 3 -> +X for the back
                foreach (bool facing in new[] { false, true })
                {
                    if (facing ? (family & HFamily.Facing) == 0 : (family & HFamily.Wall) == 0) continue;
                    int wall = facing ? (turns + 2) & 3 : turns;
                    foreach (float g in facing ? gaps : gaps.Length > 0 ? gaps : new[] { 0f })
                    {
                        bool across = wall is 0 or 2;       // the wall runs along X
                        float lo = across ? r.X0 + Inset + hx : r.Z0 + Inset + hz, hi = across ? r.X1 - Inset - hx : r.Z1 - Inset - hz;
                        if (hi < lo - 1e-3f) continue;
                        float mid = (lo + hi) / 2;
                        for (float t = lo; t <= hi + 1e-3f; t += 0.15f)
                        {
                            float x, z;
                            switch (wall)
                            {
                                case 0: x = t; z = r.Z0 + Inset + g + hz; break;
                                case 1: x = r.X0 + Inset + g + hx; z = t; break;
                                case 2: x = t; z = r.Z1 - Inset - g - hz; break;
                                default: x = r.X1 - Inset - g - hx; z = t; break;
                            }
                            Try(p with { X = x, Z = z }, (centred ? -0.02f * MathF.Abs(t - mid) : -0.02f * MathF.Min(t - lo, hi - t)) - 0.01f * g);
                        }
                    }
                }
            }
            if ((family & HFamily.Grid) != 0)
                for (float x = r.X0 + Inset + hx; x <= r.X1 - Inset - hx + 1e-3f; x += 0.25f)
                    for (float z = r.Z0 + Inset + hz; z <= r.Z1 - Inset - hz + 1e-3f; z += 0.25f)
                        Try(p with { X = x, Z = z }, -0.01f * p.Centre.DistanceTo(new Vector2(x, z)) - 0.02f * new Vector2(x, z).DistanceTo(r.FreeCentre()));
        }
        return list.Select(c => (c.P, Score: HarmonyRules.Earn(r, placed, c.P) + c.Tidy + (bonus?.Invoke(c.P) ?? 0f), c.Order))
            .OrderByDescending(c => c.Score).ThenBy(c => c.Order).Select(c => new Candidate(c.P, c.Score)).ToList();
    }

    /// <summary>The hard constraints: inside the room's core and polygon, off the walls, clear of the others and of what is kept free, out of a window's way.</summary>
    public static bool Valid(HRoom r, IReadOnlyList<HPiece> placed, IReadOnlyList<HRect> blocked, HPiece c, float gap)
    {
        var rect = c.Rect;
        if (rect.X0 < r.X0 + Inset - 1e-3f || rect.X1 > r.X1 - Inset + 1e-3f || rect.Z0 < r.Z0 + Inset - 1e-3f || rect.Z1 > r.Z1 - Inset + 1e-3f) return false;
        foreach (var q in new[] { new Vector2(rect.X0, rect.Z0), new Vector2(rect.X1, rect.Z0), new Vector2(rect.X1, rect.Z1), new Vector2(rect.X0, rect.Z1), rect.Centre })
            if (!r.Contains(q) || r.EdgeDistance(q) < Inset - 1e-3f) return false;
        // a corner of the room's polygon poking in between the piece's corners
        foreach (var v in r.Poly)
            if (v.X > rect.X0 + 1e-3f && v.X < rect.X1 - 1e-3f && v.Y > rect.Z0 + 1e-3f && v.Y < rect.Z1 - 1e-3f) return false;
        var grown = rect.Grow(gap);
        if (placed.Any(q => q.OnFloor && q.Rect.Overlaps(grown)) || blocked.Any(b => b.Overlaps(rect))) return false;
        // nothing taller than a window's sill stands in front of it
        if (c.OnFloor && r.Windows.Any(w => c.H > w.Sill - 0.02f && WindowFront(w).Overlaps(rect))) return false;
        return true;
    }

    private static HRect WindowFront(HOpening w)
    {
        var p0 = w.At - w.Along * (w.Width / 2);
        var p1 = w.At + w.Along * (w.Width / 2) + w.In * 0.35f;
        return new HRect(MathF.Min(p0.X, p1.X), MathF.Min(p0.Y, p1.Y), MathF.Max(p0.X, p1.X), MathF.Max(p0.Y, p1.Y));
    }
}
