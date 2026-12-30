using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

// the streets' edges over a drop (#3527): the mouths' rule (a wall under the edge and a railing on it) on every street edge in a
// settlement, planned as the mouths' are, from the leaf's own stand-in roads and walked ground, so the server and every client stand
// the same. Notes: docs/notes/terrain/street-walls.md.
public sealed partial class MouthWorks
{
    /// <summary><c>--no-street-walls</c>: no walls or railings along the streets' drops (for pictures before and after).</summary>
    public static readonly bool NoStreetWalls = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "--no-street-walls") >= 0;

    /// <summary>A street's run is at least this long, m.</summary>
    public const float StreetLeastM = 3f;

    /// <summary>A surface this far under or over an edge's height within <see cref="DeepOut"/> is another level: a road over or under, no wall's.</summary>
    private const float OtherLevel = 1.5f;

    /// <summary>
    /// What became of a street edge point (the check's): walled; or no wall, because something holds it already, the drop is another
    /// level, the strip is taken, its run is too short, it does not drop by the rule, a surface carries on past it, it lies outside a
    /// settlement, or it is a track's or a footpath's.
    /// </summary>
    public enum StreetWhy : byte { Walled, Held, OtherLevel, Blocked, Short, Gentle, Covered, Outside, NotStreet }

    /// <summary>A street edge point that drops past the mouths' rule, and what became of it (the check's).</summary>
    public readonly record struct StreetSample(Vector3 At, Vector2 Out, float Drop, StreetWhy Why);

    /// <summary>What a street's edge needs from the leaf: whether a point is in a settlement, and whether the strip out from it is taken.</summary>
    /// <param name="InSettlement">Whether a point (the stand-in's plan) is in a village or a town.</param>
    /// <param name="Taken">Whether the strip out from an edge point (its place and the way out) holds a door, a building or a site's pit.</param>
    public sealed record StreetContext(Func<Vector2, bool> InSettlement, Func<Vector2, Vector2, bool> Taken);

    /// <summary>The streets' walls and railings of a stand-in tile, on its walked ground; null where there are none.</summary>
    /// <param name="mouths">The tile's mouths' works: an edge they guard already is left to them.</param>
    public static MouthWorks? PlanStreets(RoadTile tile, ChunkGrid grid, StreetContext context, MouthWorks? mouths, List<StreetSample>? samples = null)
    {
        if (NoStreetWalls) return null;
        float Ground(float x, float z)
        {
            var (e, n) = tile.Id.Global(x, z);
            return (float)grid.SampleHeight(e, n);
        }
        return PlanStreets(tile, Ground, context, mouths, samples);
    }

    /// <summary>The streets' works on any ground (the unit tests').</summary>
    public static MouthWorks? PlanStreets(RoadTile tile, Func<float, float, float> ground, StreetContext context, MouthWorks? mouths,
        List<StreetSample>? samples = null)
    {
        var works = new MouthWorks();
        var surfaces = new Surfaces(tile, null);
        // what guards an edge already: the map's railings and retaining walls, and the mouths' works
        var held = new HashSet<(int, int)>();
        void Hold(Vector2 a, Vector2 b)
        {
            int n = Math.Max(1, (int)MathF.Ceiling(a.DistanceTo(b) / 0.5f));
            for (int k = 0; k <= n; k++)
            {
                var p = a.Lerp(b, k / (float)n);
                held.Add(((int)MathF.Floor(p.X / Guarded), (int)MathF.Floor(p.Y / Guarded)));
            }
        }
        bool Held(Vector2 p)
        {
            int x = (int)MathF.Floor(p.X / Guarded), z = (int)MathF.Floor(p.Y / Guarded);
            for (int dx = -1; dx <= 1; dx++) for (int dz = -1; dz <= 1; dz++) if (held.Contains((x + dx, z + dz))) return true;
            return false;
        }
        void HoldLine(RoadLinearProp r) { for (int i = 0; i + 1 < r.PointCount; i++) Hold(new(r.Points[i * 4], r.Points[i * 4 + 2]), new(r.Points[i * 4 + 4], r.Points[i * 4 + 6])); }
        foreach (var r in tile.LinearProps) if (RoadRailing.IsRailing(r) || RoadWallBuilder.IsWall(r)) HoldLine(r);
        if (mouths != null)
        {
            foreach (var r in mouths.Rails) HoldLine(r);
            foreach (var w in mouths.Walls) for (int i = 0; i + 1 < w.Length; i++) Hold(w[i].Inner, w[i + 1].Inner);
        }
        int least = (int)MathF.Ceiling(StreetLeastM / Step) + 1;
        foreach (var (line, cls) in surfaces.Edges)
        {
            // the streets and their pavements and squares: not tracks or footpaths, which a slope's railing would line for kilometres
            bool street = !(cls is RoadClass.Track or RoadClass.Path || cls > RoadClass.Square);
            if (!street && samples == null) continue;
            var points = Resample(line);
            int n = points.Count;
            if (n < 2) continue;
            if (!street)
            {
                foreach (var p in points) samples!.Add(new StreetSample(p, Vector2.Zero, 0f, StreetWhy.NotStreet));
                continue;
            }
            var outs = new Vector2[n];
            var covered = new bool[n];
            var need = new bool[n];
            var why = new StreetWhy[n];
            var drops = new float[n];
            bool Carries(int i) => surfaces.CarriesOn(Flat(points[i]) + outs[i] * 0.15f, points[i].Y) || surfaces.CarriesOn(Flat(points[i]) + outs[i] * 0.6f, points[i].Y);
            for (int i = 0; i < n; i++)
            {
                var dir = (Flat(points[Math.Min(n - 1, i + 1)]) - Flat(points[Math.Max(0, i - 1)])).Normalized();
                var o = outs[i] = new Vector2(dir.Y, -dir.X);   // left of the order: over the drop
                var at = points[i];
                // the cheap tests first: most of a town's edges are in it and flat beside it
                if (!context.InSettlement(Flat(at))) { covered[i] = true; why[i] = StreetWhy.Outside; continue; }
                float steep = 0, deep = 0;
                for (float d = 0.5f; d <= DeepOut + 0.01f; d += 0.5f)
                {
                    var q = Flat(at) + o * d;
                    float drop = at.Y - ground(q.X, q.Y);
                    if (float.IsNaN(drop)) continue;
                    deep = Math.Max(deep, drop);
                    if (d <= SteepOut) steep = Math.Max(steep, drop);
                    else if (steep > SteepDrop) break;
                }
                drops[i] = deep;
                if (!(steep > SteepDrop || deep > DeepDrop)) { why[i] = StreetWhy.Gentle; continue; }
                covered[i] = Carries(i);
                if (covered[i]) { why[i] = StreetWhy.Covered; continue; }
                bool other = false;
                for (float d = 0.5f; d <= DeepOut + 0.01f && !other; d += 0.5f)
                    if (surfaces.HeightOver(Flat(at) + o * d, at.Y - 1000f) is { } h && Math.Abs(h - at.Y) > OtherLevel) other = true;
                why[i] = Held(Flat(at)) ? StreetWhy.Held : other ? StreetWhy.OtherLevel : context.Taken(Flat(at), o) ? StreetWhy.Blocked : StreetWhy.Walled;
                need[i] = why[i] == StreetWhy.Walled;
            }
            // a gentle point near one that drops: whether a surface carries on there, so a run's gap is never closed across a path or a pavement
            for (int i = 0; i < n; i++)
                if (why[i] == StreetWhy.Gentle)
                    for (int k = Math.Max(0, i - CloseGap - 1); k <= Math.Min(n - 1, i + CloseGap + 1); k++)
                        if (need[k]) { if (covered[i] = Carries(i)) why[i] = StreetWhy.Covered; break; }
            var walled = new bool[n];
            foreach (var (from, to) in Runs(need, covered, least))
            {
                works.Guard(points, outs, from, to, cls, [], ground);
                for (int i = from; i <= to; i++) walled[i] = true;
                // an edge further on that runs along this one (a pavement's and its street's) is guarded by it
                for (int i = from; i < to; i++) Hold(Flat(points[i]), Flat(points[i + 1]));
            }
            if (samples == null) continue;
            for (int i = 0; i < n; i++)
                    samples.Add(new StreetSample(points[i], outs[i], drops[i], walled[i] ? StreetWhy.Walled : why[i] == StreetWhy.Walled ? StreetWhy.Short : why[i]));
        }
        return works.Walls.Count > 0 ? works : null;
    }

    /// <summary>The mouths' works with the streets' added (either may be null).</summary>
    public static MouthWorks? With(MouthWorks? mouths, MouthWorks? streets)
    {
        if (streets == null) return mouths;
        if (mouths == null) return streets;
        mouths.Walls.AddRange(streets.Walls);
        mouths.Rails.AddRange(streets.Rails);
        return mouths;
    }
}
