using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// What closes a tunnel's or an underpass's mouth on an Earth leaf (#3343): the concrete face round the bore (the flat tiles draw it with
/// their terrain, <see cref="TerrainMeshBuilder.AppendPortalFace"/>), and along every road's, footway's or junction's edge that drops into the
/// trench beside it a railing on a wall down to the ground, open where the bore goes through. Planned from the leaf's own stand-in roads and
/// walked ground as the leaf is prepared, so the server and every client stand the same: nothing is stored, nothing is sent. Notes:
/// <c>docs/notes/terrain/underpass-mouths.md</c>.
/// </summary>
public sealed class MouthWorks
{
    /// <summary>Edges are looked at this far (plan) round a mouth, where they run at least <see cref="Over"/> over its floor, m.</summary>
    public const float Reach = 15f, Over = 1.5f;

    /// <summary>
    /// An edge is guarded where the ground falls more than <see cref="SteepDrop"/> within <see cref="SteepOut"/> of it, or more than
    /// <see cref="DeepDrop"/> within <see cref="DeepOut"/>: past a fill bank's own 2:3 slope at first, a person's height soon after, m.
    /// </summary>
    public const float SteepDrop = 1.1f, SteepOut = 1.5f, DeepDrop = 1.8f, DeepOut = 3f;

    /// <summary>The spacing of the samples along an edge; gaps up to this many are closed, runs of fewer points dropped.</summary>
    private const float Step = 1f;
    private const int CloseGap = 2, LeastPoints = 3;

    /// <summary>A surface this near an edge's height carries on past it: a path joining, a sidewalk, the next road, m.</summary>
    private const float SameLevel = 1f;

    /// <summary>The wall under the edge: its thickness, its kerb over the road, how far it goes into the ground, and the railing's line on it, m.</summary>
    private const float Thick = 0.25f, Kerb = 0.08f, Sink = 0.4f, RailAt = 0.12f;

    /// <summary>A face under a road ends this far under it, m.</summary>
    private const float UnderRoad = 0.06f;

    /// <summary>An existing railing, or another edge's, this near guards a point already, m.</summary>
    private const float Guarded = 1.2f;

    private static readonly Color WallColor = new(0.55f, 0.53f, 0.50f), KerbColor = new(0.62f, 0.61f, 0.58f);   // as the retaining walls

    /// <summary>One point of the wall under an edge: its road side and its trench side in plan, its foot and its top.</summary>
    public readonly record struct WallPoint(Vector2 Inner, Vector2 Outer, float Bottom, float Top);

    /// <summary>A point of an edge near a mouth: its place, the way out over the trench, and what was found there.</summary>
    /// <param name="Open">It drops and nothing guards it. <paramref name="CutIn"/>: the ground is already gone under the road's own surface.</param>
    public readonly record struct Sample(Vector3 At, Vector2 Out, float Drop, bool Covered, bool Open, bool CutIn, RoadClass Class);

    public List<(RoadMeshBuilder.TunnelPortal Portal, float Top)> Faces { get; } = new();
    public List<RoadLinearProp> Rails { get; } = new();
    public List<WallPoint[]> Walls { get; } = new();

    /// <summary>The mouths' works of a stand-in tile, or null where it has no mouth.</summary>
    /// <param name="grid">The ground as walked on, roads blended in.</param>
    /// <param name="samples">For the check: every edge point looked at.</param>
    public static MouthWorks? Plan(RoadTile tile, ChunkGrid grid, List<Sample>? samples = null)
    {
        var portals = RoadMeshBuilder.ComputeTunnelPortals(tile, grid).FindAll(p => RoadGoesOn(tile, p.Inward));
        if (portals.Count == 0) return null;
        float Ground(float x, float z)
        {
            var (e, n) = tile.Id.Global(x, z);
            return (float)grid.SampleHeight(e, n);
        }
        return Plan(tile, portals, Ground, (p, r) => TerrainMeshBuilder.HighestNear(grid, p, r), samples);
    }

    /// <summary>
    /// Whether a line comes to a bore's end in the open: a bore cut at the leaf's edge ends there too, and a face there would stand across it.
    /// </summary>
    private static bool RoadGoesOn(RoadTile tile, Vector3 end)
    {
        foreach (var s in tile.Segments)
        {
            if ((s.Flags & RoadFlags.Tunnel) != 0 || s.Class > RoadClass.Railway || s.PointCount < 2) continue;
            foreach (int i in new[] { 0, s.PointCount - 1 })
                if (new Vector3(s.Points[i * 3], s.Points[i * 3 + 1], s.Points[i * 3 + 2]).DistanceTo(end) < 1.5f) return true;
        }
        foreach (var j in tile.Junctions)
            for (int k = 0; k + 2 < j.Vertices.Length; k += 3)
                if (new Vector3(j.Vertices[k], j.Vertices[k + 1], j.Vertices[k + 2]).DistanceTo(end) < 3f) return true;
        return false;
    }

    /// <summary>As <see cref="Plan(RoadTile, ChunkGrid, List{Sample})"/>, on any ground (the unit tests').</summary>
    public static MouthWorks Plan(RoadTile tile, IReadOnlyList<RoadMeshBuilder.TunnelPortal> portals, Func<float, float, float> ground,
        Func<Vector3, float, float> highest, List<Sample>? samples = null)
    {
        var works = new MouthWorks();
        var near = new Surfaces(tile, portals);
        foreach (var p in portals) works.Faces.Add((p, TopOf(p, near, highest)));

        var rails = new List<Vector2>();
        foreach (var r in tile.LinearProps)
            if (RoadRailing.IsRailing(r))
                for (int i = 0; i + 1 < r.PointCount; i++)
                {
                    Vector2 a = new(r.Points[i * 4], r.Points[i * 4 + 2]), b = new(r.Points[i * 4 + 4], r.Points[i * 4 + 6]);
                    if (!portals.Any(p => Geometry2D.GetClosestPointToSegment(Flat(p.Mouth), a, b).DistanceTo(Flat(p.Mouth)) < Reach + 2)) continue;
                    int n = Math.Max(1, (int)MathF.Ceiling(a.DistanceTo(b)));
                    for (int k = 0; k <= n; k++) rails.Add(a.Lerp(b, k / (float)n));
                }
        foreach (var (line, cls) in near.Edges)
        {
            var points = Resample(line);
            int n = points.Count;
            if (n < 2) continue;
            var outs = new Vector2[n];
            var covered = new bool[n];
            var need = new bool[n];
            for (int i = 0; i < n; i++)
            {
                var dir = (Flat(points[Math.Min(n - 1, i + 1)]) - Flat(points[Math.Max(0, i - 1)])).Normalized();
                var o = outs[i] = new Vector2(dir.Y, -dir.X);   // left of the order: over the trench
                var at = points[i];
                if (!portals.Any(p => Flat(p.Mouth).DistanceTo(Flat(at)) < Reach && at.Y > p.Mouth.Y + Over)) { covered[i] = true; continue; }
                covered[i] = near.CarriesOn(Flat(at) + o * 0.15f, at.Y) || near.CarriesOn(Flat(at) + o * 0.6f, at.Y);
                float steep = 0, deep = 0;
                for (float d = 0.5f; d <= DeepOut + 0.01f; d += 0.5f)
                {
                    var q = Flat(at) + o * d;
                    float drop = at.Y - ground(q.X, q.Y);
                    if (float.IsNaN(drop)) continue;
                    deep = Math.Max(deep, drop);
                    if (d <= SteepOut) steep = Math.Max(steep, drop);
                }
                bool guarded = rails.Any(r => r.DistanceTo(Flat(at)) < Guarded);
                need[i] = !covered[i] && !guarded && (steep > SteepDrop || deep > DeepDrop);
                if (samples == null) continue;
                var inside = Flat(at) - o * 0.7f;
                samples.Add(new Sample(at, o, deep, covered[i], need[i], !covered[i] && at.Y - ground(inside.X, inside.Y) > 0.5f, cls));
            }
            var own = new List<Vector2>();
            foreach (var (from, to) in Runs(need, covered))
            {
                works.Guard(points, outs, from, to, cls, portals, ground);
                for (int i = from; i <= to; i++) own.Add(Flat(points[i]));
            }
            rails.AddRange(own);
        }
        return works;
    }

    /// <summary>The runs of points to guard: short gaps closed, a point more at each end, none over a surface that carries on, short ones dropped.</summary>
    internal static List<(int From, int To)> Runs(bool[] need, bool[] covered)
    {
        int n = need.Length;
        var on = (bool[])need.Clone();
        for (int i = 0, last = -1; i < n; i++)
        {
            if (!need[i]) continue;
            if (last >= 0 && i - last - 1 <= CloseGap && !Enumerable.Range(last + 1, i - last - 1).Any(k => covered[k]))
                for (int k = last + 1; k < i; k++) on[k] = true;
            last = i;
        }
        var runs = new List<(int, int)>();
        for (int i = 0; i < n; i++)
        {
            if (!on[i]) continue;
            int from = i, to = i;
            while (to + 1 < n && on[to + 1]) to++;
            i = to;
            if (from > 0 && !covered[from - 1]) from--;
            if (to + 1 < n && !covered[to + 1]) to++;
            if (runs.Count > 0 && runs[^1].Item2 >= from) from = runs[^1].Item2;   // the point between two runs is both ends
            if (to - from + 1 >= LeastPoints) runs.Add((from, to));
        }
        return runs;
    }

    private void Guard(List<Vector3> points, Vector2[] outs, int from, int to, RoadClass cls,
        IReadOnlyList<RoadMeshBuilder.TunnelPortal> portals, Func<float, float, float> ground)
    {
        int n = to - from + 1;
        var wall = new WallPoint[n];
        var face = new Vector3[n];
        for (int k = 0; k < n; k++)
        {
            var at = points[from + k];
            var o = outs[from + k];
            float top = at.Y + Kerb, foot = top;
            for (float d = 0.2f; d < 0.9f; d += 0.3f)
                if (Flat(at) + o * d is var q && ground(q.X, q.Y) is var g && !float.IsNaN(g)) foot = Math.Min(foot, g);
            foot -= Sink;
            // open where a bore goes through: its crown carries the wall
            foreach (var p in portals)
            {
                var inward = (Flat(p.Inward) - Flat(p.Mouth)).Normalized();
                var rel = Flat(at) - Flat(p.Mouth);
                float across = Math.Abs(rel.X * inward.Y - rel.Y * inward.X), along = rel.Dot(inward);
                if (across < p.HalfWidth + 0.5f && along > -4f && along < 6f && at.Y > p.Mouth.Y + Over) foot = Math.Max(foot, p.Mouth.Y + p.Height);
            }
            foot = Math.Min(foot, at.Y - 0.1f);
            wall[k] = new WallPoint(Flat(at) - o * 0.02f, Flat(at) + o * Thick, foot, top);
            var r = Flat(at) + o * RailAt;
            face[k] = new Vector3(r.X, top, r.Y);
        }
        Walls.Add(wall);
        if (cls <= RoadClass.Ramp) { Rails.Add(RailingBuilder.Rail(face)); return; }
        var line = new float[n * 4];
        for (int k = 0; k < n; k++) (line[k * 4], line[k * 4 + 1], line[k * 4 + 2], line[k * 4 + 3]) = (face[k].X, face[k].Y, face[k].Z, RoadRailing.FenceTop);
        Rails.Add(new RoadLinearProp
        {
            Type = LinearPropType.Fence, Flags = PropFlags.Solid, Points = line, Thickness = RoadRailing.PostSetback, Param = RoadRailing.FencePostSpacing,
        });
    }

    /// <summary>The top of a mouth's face: a kerb over the ground behind it, or just under the road that runs over it.</summary>
    private static float TopOf(RoadMeshBuilder.TunnelPortal p, Surfaces near, Func<Vector3, float, float> highest)
    {
        float crown = p.Mouth.Y + p.Height * 1.02f;
        var inward = (Flat(p.Inward) - Flat(p.Mouth)).Normalized();
        var side = new Vector2(-inward.Y, inward.X);
        float road = float.MaxValue;
        for (float a = -0.3f; a <= TerrainMeshBuilder.PortalDepth; a += 0.6f)
            for (int s = -1; s <= 1; s++)
                if (near.HeightOver(Flat(p.Mouth) + inward * a + side * (s * (p.HalfWidth + TerrainMeshBuilder.PortalSideMargin)), p.Mouth.Y + Over) is { } y) road = Math.Min(road, y);
        return road < float.MaxValue ? Math.Max(crown, road - UnderRoad) : Math.Max(crown, highest(p.Mouth, p.HalfWidth + TerrainMeshBuilder.PortalSideMargin) + 0.4f);
    }

    // ---- drawn and solid -----------------------------------------------------------------------

    /// <summary>The faces, the walls and the railings into a road mesh under construction.</summary>
    public void Append(ChunkGrid? grid, List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<Vector2> uv2s, List<int> indices)
    {
        foreach (var r in Rails) RailingBuilder.AppendRail(r, vertices, colors, uvs, uv2s, indices);
        Color wall = WallColor.SrgbToLinear(), kerb = KerbColor.SrgbToLinear();
        Solid((a, b, c, d, top) =>
        {
            int i0 = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            for (int k = 0; k < 4; k++) colors.Add(top ? kerb : wall);
            indices.AddRange([i0, i0 + 1, i0 + 2, i0, i0 + 2, i0 + 3]);
        });
        if (grid != null)
            foreach (var (p, top) in Faces) TerrainMeshBuilder.AppendPortalFace(p, grid, top, vertices, colors, indices);
        while (uvs.Count < vertices.Count) uvs.Add(Vector2.Zero);
        while (uv2s.Count < vertices.Count) uv2s.Add(Vector2.Zero);
    }

    /// <summary>What stops a body, a face each way round left to the caller: the railings, the walls, and the faces with their tops.</summary>
    public List<Vector3> Collision(ChunkGrid grid)
    {
        var faces = new List<Vector3>();
        foreach (var r in Rails) RailingBuilder.AppendRailCollision(r, faces);
        Solid((a, b, c, d, _) => faces.AddRange([a, b, c, a, c, d]));
        var v = new List<Vector3>();
        var ix = new List<int>();
        foreach (var (p, top) in Faces) TerrainMeshBuilder.AppendPortalFace(p, grid, top, v, new List<Color>(), ix);
        foreach (int i in ix) faces.Add(v[i]);
        return faces;
    }

    private void Solid(Action<Vector3, Vector3, Vector3, Vector3, bool> quad)
    {
        static Vector3 At(Vector2 p, float y) => new(p.X, y, p.Y);
        foreach (var w in Walls)
        {
            for (int i = 0; i + 1 < w.Length; i++)
            {
                WallPoint a = w[i], b = w[i + 1];
                quad(At(a.Outer, a.Bottom), At(b.Outer, b.Bottom), At(b.Outer, b.Top), At(a.Outer, a.Top), false);
                quad(At(a.Inner, a.Bottom), At(b.Inner, b.Bottom), At(b.Inner, b.Top), At(a.Inner, a.Top), false);
                quad(At(a.Inner, a.Top), At(b.Inner, b.Top), At(b.Outer, b.Top), At(a.Outer, a.Top), true);
                quad(At(a.Inner, a.Bottom), At(b.Inner, b.Bottom), At(b.Outer, b.Bottom), At(a.Outer, a.Bottom), false);   // over a bore's mouth
            }
            foreach (var e in new[] { w[0], w[^1] })
                quad(At(e.Inner, e.Bottom), At(e.Outer, e.Bottom), At(e.Outer, e.Top), At(e.Inner, e.Top), false);
        }
    }

    private static Vector2 Flat(Vector3 p) => new(p.X, p.Z);

    /// <summary>A line at <see cref="Step"/>, its ends kept.</summary>
    private static List<Vector3> Resample(List<Vector3> line)
    {
        var points = new List<Vector3> { line[0] };
        float left = Step;
        for (int i = 0; i + 1 < line.Count; i++)
        {
            Vector3 a = line[i], b = line[i + 1];
            float len = Flat(a).DistanceTo(Flat(b)), at = left;
            while (at < len) { points.Add(a.Lerp(b, at / len)); at += Step; }
            left = at - len;
        }
        if (Flat(points[^1]).DistanceTo(Flat(line[^1])) > 0.3f) points.Add(line[^1]);
        return points;
    }

    /// <summary>The walked surfaces near the mouths: the lines at grade and on bridges, the junction caps, the sidewalk patches; and their edges.</summary>
    private sealed class Surfaces
    {
        private readonly List<RoadSegment> _lines = new();
        private readonly List<Vector3[]> _patches = new();   // triangles

        /// <summary>Every edge near a mouth, the trench on the left of its order.</summary>
        public readonly List<(List<Vector3> Line, RoadClass Class)> Edges = new();

        public Surfaces(RoadTile tile, IReadOnlyList<RoadMeshBuilder.TunnelPortal> portals)
        {
            bool Near(float[] p, int stride, float reach)
            {
                foreach (var m in portals)
                    for (int i = 0; i < p.Length; i += stride)
                    {
                        Vector2 a = new(p[i], p[i + 2]), c = Flat(m.Mouth);
                        if (a.DistanceTo(c) < reach || i + stride < p.Length && Geometry2D.GetClosestPointToSegment(c, a, new Vector2(p[i + stride], p[i + stride + 2])).DistanceTo(c) < reach) return true;
                    }
                return false;
            }
            foreach (var s in tile.Segments)
            {
                if (s.Class > RoadClass.Square || s.PointCount < 2 || (s.Flags & RoadFlags.Tunnel) != 0 || !Near(s.Points, 3, Reach + s.Width + 5f)) continue;
                _lines.Add(s);
                if (!RoadEmbankment.IsAtGrade(s)) continue;
                Edges.Add((Side(s, right: false), s.Class));
                Edges.Add((Side(s, right: true), s.Class));
            }
            foreach (var j in tile.Junctions)
                if (j.Layer == 0 && Near(j.Vertices, 3, Reach + 25f)) Patch(j.Vertices, j.Indices, 0, j.Class);
            foreach (var a in tile.AreaProps)
                if ((StreetAreas.Is(a.Type) || a.Type == AreaPropType.Pavement) && Near(a.Vertices, 3, Reach + 25f)) Patch(a.Vertices, a.Indices, a.Height, RoadClass.Lane);
        }

        private static List<Vector3> Side(RoadSegment s, bool right)
        {
            float off = (float)RoadEmbankment.EdgeOffset(s, right);
            int n = s.PointCount;
            Vector3 P(int i) => new(s.Points[i * 3], s.Points[i * 3 + 1], s.Points[i * 3 + 2]);
            var line = new List<Vector3>(n);
            for (int i = 0; i < n; i++)
            {
                var dir = (Flat(P(Math.Min(n - 1, i + 1))) - Flat(P(Math.Max(0, i - 1)))).Normalized();
                var left = new Vector2(dir.Y, -dir.X) * (right ? -off : off);
                line.Add(P(i) + new Vector3(left.X, 0, left.Y));
            }
            if (right) line.Reverse();
            return line;
        }

        /// <summary>A triangulated patch: its triangles, and its outline as edges.</summary>
        private void Patch(float[] v, ushort[] ix, float lift, RoadClass cls)
        {
            Vector3 P(int i) => new(v[i * 3], v[i * 3 + 1] + lift, v[i * 3 + 2]);
            (int, int) Key(Vector3 p) => ((int)MathF.Round(p.X * 50), (int)MathF.Round(p.Z * 50));
            var count = new Dictionary<((int, int), (int, int)), int>();
            var sides = new List<(Vector3 A, Vector3 B)>();
            for (int t = 0; t + 2 < ix.Length; t += 3)
            {
                Vector3 a = P(ix[t]), b = P(ix[t + 1]), c = P(ix[t + 2]);
                float turn = (b.X - a.X) * (c.Z - a.Z) - (b.Z - a.Z) * (c.X - a.X);
                if (Math.Abs(turn) < 1e-6f) continue;
                if (turn < 0) (b, c) = (c, b);   // the patch on the right of each side, X east and Z south
                _patches.Add([a, b, c]);
                foreach (var (p, q) in new[] { (a, b), (b, c), (c, a) })
                {
                    count[(Key(p), Key(q))] = count.GetValueOrDefault((Key(p), Key(q))) + 1;
                    sides.Add((p, q));
                }
            }
            // the outline: sides no other triangle shares, chained
            var next = new Dictionary<(int, int), (Vector3 A, Vector3 B)>();
            foreach (var s in sides)
                if (!count.ContainsKey((Key(s.B), Key(s.A)))) next[Key(s.A)] = s;
            while (next.Count > 0)
            {
                var ends = next.Values.Select(s => Key(s.B)).ToHashSet();
                var start = next.Keys.OrderBy(k => ends.Contains(k)).ThenBy(k => k).First();
                var line = new List<Vector3>();
                for (var k = start; next.Remove(k, out var s); k = Key(s.B))
                {
                    if (line.Count == 0) line.Add(s.A);
                    line.Add(s.B);
                }
                Edges.Add((line, cls));
            }
        }

        /// <summary>Whether a surface at about this height is under a point.</summary>
        public bool CarriesOn(Vector2 at, float y) => Heights(at).Any(h => Math.Abs(h - y) < SameLevel);

        /// <summary>The lowest surface over <paramref name="floor"/> at a point, or null.</summary>
        public float? HeightOver(Vector2 at, float floor)
        {
            float best = float.MaxValue;
            foreach (float h in Heights(at)) if (h > floor) best = Math.Min(best, h);
            return best < float.MaxValue ? best : null;
        }

        private IEnumerable<float> Heights(Vector2 at)
        {
            foreach (var s in _lines)
            {
                float best = float.MaxValue, y = 0;
                bool right = false;
                for (int i = 0; i + 1 < s.PointCount; i++)
                {
                    Vector2 a = new(s.Points[i * 3], s.Points[i * 3 + 2]), b = new(s.Points[i * 3 + 3], s.Points[i * 3 + 5]), ab = b - a;
                    float l2 = ab.LengthSquared(), t = l2 < 1e-8f ? 0 : Math.Clamp((at - a).Dot(ab) / l2, 0, 1), d = (a + ab * t).DistanceTo(at);
                    if (d >= best) continue;
                    best = d;
                    y = Mathf.Lerp(s.Points[i * 3 + 1], s.Points[i * 3 + 4], t);
                    right = ab.X * (at.Y - a.Y) - ab.Y * (at.X - a.X) > 0;   // Z south: a positive turn is to the right
                }
                if (best < (float)RoadEmbankment.EdgeOffset(s, right) - 0.01f) yield return y;
            }
            foreach (var t in _patches)
            {
                Vector2 a = Flat(t[0]), b = Flat(t[1]), c = Flat(t[2]);
                float area = (b - a).Cross(c - a), u = (at - a).Cross(c - a) / area, w = (b - a).Cross(at - a) / area;
                if (u >= 0 && w >= 0 && u + w <= 1) yield return t[0].Y + (t[1].Y - t[0].Y) * u + (t[2].Y - t[0].Y) * w;
            }
        }
    }
}
