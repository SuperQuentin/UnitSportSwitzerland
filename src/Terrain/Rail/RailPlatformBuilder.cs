using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Rail;

/// <summary>
/// A road tile's railway platforms (#2087), from #2063 phase 5's <c>RPLT</c> records (<see cref="RoadTile.Platforms"/>), in the
/// tile's mesh and its collision, tile-local (x east, y up, z south), built once with the tile.
/// <list type="bullet">
/// <item><b>The slab</b>: the outline at its track line + 0.18 m (the rail top) + <see cref="RoadPlatform.Height"/>, flat across;
/// where it runs past its edges' ends it slopes down to the track line over its last <see cref="Ramp"/> m (the record's rule).
/// Its sides run down into the ballast. Walked on: the top and the sides are collision.</item>
/// <item><b>Along each edge</b> (the track's centreline at <see cref="PlatformEdge.Offset"/>, not OSM's raw outline, which can lie
/// inside a train): a light coping stone 0.4 m wide and the white safety line <see cref="RailStation.LineBack"/> back (SBB).
/// An edge's From/To past its segment (the platform running on into the next tile) is cut to the segment.</item>
/// <item><b>Furniture</b>: the SBB name board (<see cref="RoadPlatform.StationName"/>) every <see cref="BoardEvery"/> m and a bench
/// between them, the track number at each end (the edge's <c>Ref</c>), and over a <see cref="PlatformFlags.Covered"/> platform a
/// canopy on a row of columns.</item>
/// </list>
/// The station clock is a node (its hands turn): one a platform (<see cref="Clocks"/>), placed with the stops' totems
/// (<c>StopBuilder.Spots</c>, <c>ChunkNode.SetStops</c>); on an open platform its post is in the mesh here.
/// </summary>
public static class RailPlatformBuilder
{
    /// <summary>The sloped end's length (m), the name boards' spacing (m), the canopy's clearance over the top (m).</summary>
    public const float Ramp = 6f, BoardEvery = 60f, CanopyClear = 3.3f;

    private static readonly Color Top = new(0.50f, 0.50f, 0.51f), Side = RailGeometry.ConcreteDark, Coping = new(0.80f, 0.79f, 0.76f);

    public static void Append(RoadTile tile, List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<Vector2> uv2s, List<int> indices)
    {
        foreach (var p in tile.Platforms)
        {
            if (Slab(p, tile) is not { } slab) continue;
            void Tri(Vector3 a, Vector3 b, Vector3 c, Color col)
            {
                int s = vertices.Count;
                var lin = col.SrgbToLinear();
                foreach (var v in (ReadOnlySpan<Vector3>)[a, b, c]) { vertices.Add(v); colors.Add(lin); uvs.Add(Vector2.Zero); uv2s.Add(Vector2.Zero); }
                indices.Add(s); indices.Add(s + 1); indices.Add(s + 2);
            }
            foreach (var (a, b, c) in slab.TopTris) Tri(a, b, c, Top);
            foreach (var (a, b, c) in slab.SideTris) Tri(a, b, c, Side);
            var parts = new RailParts();
            Dress(p, tile, slab, parts);
            parts.AppendTo(Transform3D.Identity, vertices, colors, uvs, uv2s, indices);
        }
    }

    /// <summary>The platforms' collision: their tops and sides (triangles, three points each).</summary>
    public static Vector3[] BuildCollisionFaces(RoadTile tile)
    {
        var faces = new List<Vector3>();
        foreach (var p in tile.Platforms)
            if (Slab(p, tile) is { } slab)
                foreach (var (a, b, c) in slab.TopTris.Concat(slab.SideTris)) { faces.Add(a); faces.Add(b); faces.Add(c); }
        return faces.ToArray();
    }

    /// <summary>A platform's top (each outline point raised, sloped at the ends) and its sides, as triangles facing out.</summary>
    public sealed record SlabMesh(List<(Vector3, Vector3, Vector3)> TopTris, List<(Vector3, Vector3, Vector3)> SideTris, Vector3[] TopRing);

    public static SlabMesh? Slab(RoadPlatform p, RoadTile tile)
    {
        int n = p.Outline.Length / 3;
        if (n < 4) return null;
        // the ring without its closing point
        var ring = new List<Vector3>();
        for (int i = 0; i < n; i++) ring.Add(new Vector3(p.Outline[i * 3], p.Outline[i * 3 + 1], p.Outline[i * 3 + 2]));
        if (ring[0].DistanceTo(ring[^1]) < 0.01f) ring.RemoveAt(ring.Count - 1);
        if (ring.Count < 3) return null;
        float rise = RoadPlatform.RailTop + p.Height;
        var top = new Vector3[ring.Count];
        for (int i = 0; i < ring.Count; i++)
        {
            // past the edges' ends: down to the track line over the last Ramp metres
            float past = Past(p, tile, ring[i]);
            float k = past <= 0 ? 1f : Mathf.Clamp(1f - past / Ramp, 0f, 1f);
            top[i] = ring[i] + Vector3.Up * (rise * k);
        }
        var flat = top.Select(v => new Vector2(v.X, v.Z)).ToArray();
        var idx = Geometry2D.TriangulatePolygon(flat);
        if (idx.Length < 3) return null;
        var topTris = new List<(Vector3, Vector3, Vector3)>();
        for (int i = 0; i + 2 < idx.Length; i += 3)
        {
            Vector3 a = top[idx[i]], b = top[idx[i + 1]], c = top[idx[i + 2]];
            // clockwise seen from above (Godot's front face): the right-hand normal points down
            if ((b - a).Cross(c - a).Y > 0) (b, c) = (c, b);
            topTris.Add((a, b, c));
        }
        // the sides, from the top down into the ballast, facing out of the ring
        bool ccw = Area(flat) > 0;
        var sideTris = new List<(Vector3, Vector3, Vector3)>();
        for (int i = 0; i < top.Length; i++)
        {
            var a = top[i];
            var b = top[(i + 1) % top.Length];
            var a0 = ring[i] + Vector3.Down * 0.3f;
            var b0 = ring[(i + 1) % ring.Count] + Vector3.Down * 0.3f;
            var outward = new Vector3(b.Z - a.Z, 0, a.X - b.X) * (ccw ? -1f : 1f);
            Add(sideTris, a, b, b0, outward);
            Add(sideTris, a, b0, a0, outward);
        }
        return new SlabMesh(topTris, sideTris, top);
    }

    private static void Add(List<(Vector3, Vector3, Vector3)> list, Vector3 a, Vector3 b, Vector3 c, Vector3 outward)
    {
        if ((b - a).Cross(c - a).Dot(outward) > 0) (b, c) = (c, b);
        list.Add((a, b, c));
    }

    private static float Area(Vector2[] ring)
    {
        float s = 0;
        for (int i = 0; i < ring.Length; i++)
        {
            var a = ring[i];
            var b = ring[(i + 1) % ring.Length];
            s += a.X * b.Y - b.X * a.Y;
        }
        return s * 0.5f;
    }

    /// <summary>How far (m) a point lies past the ends of the nearest edge's stretch along its track; 0 or less within it.</summary>
    private static float Past(RoadPlatform p, RoadTile tile, Vector3 at)
    {
        float best = float.MaxValue, past = 0;
        foreach (var e in p.Edges)
        {
            if (e.Segment < 0 || e.Segment >= tile.Segments.Count) continue;
            var (along, across) = Project(tile.Segments[e.Segment], at);
            if (across >= best) continue;
            best = across;
            past = along < e.From ? e.From - along : along > e.To ? along - e.To : 0;
        }
        return past;
    }

    /// <summary>A point's distance along a segment from its first point, and its distance from it, in plan.</summary>
    private static (float Along, float Across) Project(RoadSegment s, Vector3 at)
    {
        float bestD = float.MaxValue, bestAlong = 0, along = 0;
        for (int i = 0; i + 1 < s.PointCount; i++)
        {
            var a = Pt(s, i);
            var b = Pt(s, i + 1);
            var ab = new Vector2(b.X - a.X, b.Z - a.Z);
            float len = ab.Length();
            if (len < 1e-4f) continue;
            var ap = new Vector2(at.X - a.X, at.Z - a.Z);
            float t = Mathf.Clamp(ap.Dot(ab) / (len * len), 0f, 1f);
            float d = (ap - ab * t).Length();
            if (d < bestD) (bestD, bestAlong) = (d, along + t * len);
            along += len;
        }
        return (bestAlong, bestD);
    }

    private static Vector3 Pt(RoadSegment s, int i) => new(s.Points[i * 3], s.Points[i * 3 + 1], s.Points[i * 3 + 2]);

    /// <summary>The point <paramref name="d"/> m along a segment, its direction there, its length.</summary>
    private static (Vector3 At, Vector3 Dir) Along(RoadSegment s, float d)
    {
        float along = 0;
        for (int i = 0; i + 1 < s.PointCount; i++)
        {
            var a = Pt(s, i);
            var b = Pt(s, i + 1);
            float len = new Vector2(b.X - a.X, b.Z - a.Z).Length();
            if (len < 1e-4f) continue;
            if (d <= along + len || i + 2 == s.PointCount)
            {
                var dir = (b - a) with { Y = 0 };
                return (a.Lerp(b, Mathf.Clamp((d - along) / len, 0f, 1f)), dir.Normalized());
            }
            along += len;
        }
        return (Pt(s, 0), Vector3.Back);
    }

    private static float Length(RoadSegment s)
    {
        float l = 0;
        for (int i = 0; i + 1 < s.PointCount; i++)
        {
            var a = Pt(s, i);
            var b = Pt(s, i + 1);
            l += new Vector2(b.X - a.X, b.Z - a.Z).Length();
        }
        return l;
    }

    /// <summary>The edges' coping and white line, the furniture, the canopy.</summary>
    private static void Dress(RoadPlatform p, RoadTile tile, SlabMesh slab, RailParts parts)
    {
        float rise = RoadPlatform.RailTop + p.Height;
        bool first = true;
        foreach (var e in p.Edges)
        {
            if (e.Segment < 0 || e.Segment >= tile.Segments.Count) continue;
            var seg = tile.Segments[e.Segment];
            float len = Length(seg);
            float from = Mathf.Max(0f, e.From), to = Mathf.Min(len, e.To);
            if (to - from < 2f) continue;
            // the platform side of the track: left of the drawing is up × direction
            float side = e.Side == PlatformSide.Left ? 1f : -1f;
            Vector3 Edge(float d, float back, float lift)
            {
                var (at, dir) = Along(seg, d);
                var left = Vector3.Up.Cross(dir);
                return at + left * side * (e.Offset + back) + Vector3.Up * (rise + lift);
            }
            for (float d = from; d < to - 0.01f; d += 2f)
            {
                float d1 = Mathf.Min(to, d + 2f);
                parts.Beam(Edge(d, 0.2f, 0.004f), Edge(d1, 0.2f, 0.004f), 0.4f, 0.012f, Coping);
                parts.Beam(Edge(d, RailStation.LineBack + RailStation.LineWidth * 0.5f, 0.006f),
                    Edge(d1, RailStation.LineBack + RailStation.LineWidth * 0.5f, 0.006f), RailStation.LineWidth, 0.012f, RailGeometry.White);
            }
            if (!first) continue;
            first = false;
            // furniture along the first edge, 2.5 m back: name boards, benches between them, the track number at each end
            float width = Width(p, e, seg, side);
            float back = Mathf.Min(2.5f, width * 0.5f);
            for (float d = from + BoardEvery * 0.5f; d < to - 10f; d += BoardEvery)
            {
                var (at, dir) = Along(seg, d);
                var left = Vector3.Up.Cross(dir) * side;
                var foot = at + left * (e.Offset + back) + Vector3.Up * rise;
                parts.AddRange(RailStation.NameBoard(Vector3.Zero, Math.Clamp(p.StationName.Length, 4, 14)).Moved(new Transform3D(new Basis(left, Vector3.Up, left.Cross(Vector3.Up)), foot)));
                var (bat, bdir) = Along(seg, Mathf.Min(to - 5f, d + BoardEvery * 0.5f));
                var bleft = Vector3.Up.Cross(bdir) * side;
                StopBenchInto(parts, bat + bleft * (e.Offset + back) + Vector3.Up * rise, -bleft);
            }
            string? number = e.Ref ?? p.Ref;
            if (number != null && int.TryParse(number.Split('/')[0], out int track))
                foreach (float d in (ReadOnlySpan<float>)[from + 3f, to - 3f])
                {
                    var (at, dir) = Along(seg, d);
                    var left = Vector3.Up.Cross(dir) * side;
                    var foot = at + left * (e.Offset + back + 0.6f) + Vector3.Up * rise;
                    parts.AddRange(RailStation.TrackBoard(Vector3.Zero, track).Moved(new Transform3D(new Basis(left, Vector3.Up, left.Cross(Vector3.Up)), foot)));
                }
            if (p.Has(PlatformFlags.Covered)) Canopy(parts, seg, from, to, e.Offset, width, side, rise);
        }
        // an open platform's clock stands on a post (a covered one's hangs from the canopy)
        if (ClockOf(p, tile) is { Stem: 0f } clock)
            parts.Post(clock.Centre - Vector3.Up * (ClockPost + RailClock.Diameter * 0.5f), ClockPost, 0.12f, RailGeometry.Mast, 8);
    }

    /// <summary>
    /// A platform's station clock: its centre, the track's direction there (its faces look along the platform, as SBB hangs
    /// them) and the stem it hangs from (0: on a post).
    /// </summary>
    public readonly record struct ClockSpot(Vector3 Centre, Vector3 Along, float Stem);

    /// <summary>The post of an open platform's clock, up to the clock's lower edge (m), and the stem down from a canopy (m).</summary>
    public const float ClockPost = 2.9f, ClockStem = 0.9f;

    /// <summary>The tile's station clocks, one a platform long enough for one (<see cref="ClockOf"/>).</summary>
    public static List<ClockSpot> Clocks(RoadTile tile)
    {
        var clocks = new List<ClockSpot>();
        foreach (var p in tile.Platforms)
            if (ClockOf(p, tile) is { } c) clocks.Add(c);
        return clocks;
    }

    /// <summary>
    /// A platform's clock: on its middle line over the first edge (the edge the furniture follows), 19 m past a multiple of
    /// <see cref="BoardEvery"/> from the edge's start nearest its middle, clear of the name boards (30 m past), the benches
    /// (60 m) and the canopy's columns (4 m past each 10 m); under a canopy hung from it, else on a post. Null on a platform
    /// with no edge 40 m long in this tile.
    /// </summary>
    public static ClockSpot? ClockOf(RoadPlatform p, RoadTile tile)
    {
        foreach (var e in p.Edges)
        {
            if (e.Segment < 0 || e.Segment >= tile.Segments.Count) continue;
            var seg = tile.Segments[e.Segment];
            float from = Mathf.Max(0f, e.From), to = Mathf.Min(Length(seg), e.To);
            if (to - from < 2f) continue;   // the first edge Dress dresses
            if (to - from < 40f) return null;
            float side = e.Side == PlatformSide.Left ? 1f : -1f;
            float middle = (from + to) * 0.5f;
            float k = Mathf.Max(0f, Mathf.Round((middle - from - 19f) / BoardEvery));
            float d = from + 19f + k * BoardEvery;
            while (d > to - 10f && d - BoardEvery >= from + 19f) d -= BoardEvery;
            var (at, dir) = Along(seg, d);
            float rise = RoadPlatform.RailTop + p.Height;
            var centre = at + Vector3.Up.Cross(dir) * side * (e.Offset + Width(p, e, seg, side) * 0.5f);
            bool covered = p.Has(PlatformFlags.Covered);
            // under the canopy's roof (its underside CanopyClear + 0.24 m up), else on top of its post
            float y = covered ? CanopyClear + 0.24f - ClockStem : ClockPost + RailClock.Diameter * 0.5f;
            return new ClockSpot(centre + Vector3.Up * (rise + y), dir, covered ? ClockStem : 0f);
        }
        return null;
    }

    /// <summary>A bench (#2071's) at <paramref name="foot"/>, its seat facing <paramref name="front"/> (the track).</summary>
    private static void StopBenchInto(RailParts parts, Vector3 foot, Vector3 front)
    {
        foreach (var part in StopFurniture.Parts(StopPiece.Bench))
        {
            var right = front.Cross(Vector3.Up) * -1f;
            var basis = new Basis(right, Vector3.Up, front);
            parts.Add(new RailPart(foot + basis * part.Centre, part.Size, part.Colour, basis * part.Turn));
        }
    }

    /// <summary>The platform's width from its first edge: the outline's farthest point across from the edge line, at most 12 m.</summary>
    private static float Width(RoadPlatform p, PlatformEdge e, RoadSegment seg, float side)
    {
        float far = 3f;
        for (int i = 0; i + 2 < p.Outline.Length; i += 3)
        {
            var (_, across) = Project(seg, new Vector3(p.Outline[i], 0, p.Outline[i + 2]));
            far = Mathf.Max(far, across - e.Offset);
        }
        return Mathf.Min(far, 12f);
    }

    /// <summary>A canopy over a covered platform: columns down its middle every 10 m, a roof slab over all but 0.4 m at the edge.</summary>
    private static void Canopy(RailParts parts, RoadSegment seg, float from, float to, float offset, float width, float side, float rise)
    {
        float mid = offset + width * 0.5f, half = width * 0.5f - 0.3f;
        Vector3 At(float d, float back, float y)
        {
            var (at, dir) = Along(seg, d);
            return at + Vector3.Up.Cross(dir) * side * back + Vector3.Up * (rise + y);
        }
        for (float d = from + 4f; d <= to - 4f; d += 10f)
            parts.Post(At(d, mid, 0f), CanopyClear + 0.2f, 0.22f, RailGeometry.SteelDark, 8);
        for (float d = from + 2f; d < to - 2f; d += 4f)
        {
            float d1 = Mathf.Min(to - 2f, d + 4f);
            parts.Beam(At(d, mid, CanopyClear + 0.35f), At(d1, mid, CanopyClear + 0.35f), half * 2f, 0.22f, RailGeometry.Mast.Darkened(0.25f));
        }
    }
}
