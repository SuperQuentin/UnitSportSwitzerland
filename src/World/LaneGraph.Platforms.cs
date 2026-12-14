using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

public sealed partial class LaneGraph
{
    /// <summary>A railway station (#2063 phase 5, <c>RSTN</c>) in world space, moved with the graph.</summary>
    public sealed class StationSite(string name, int number, ulong id)
    {
        public string Name { get; } = name;
        public int Number { get; } = number;
        public ulong Id { get; } = id;
        public Vector3 At { get; set; }
    }

    /// <summary>
    /// A railway platform (#2063 phase 5, <c>RPLT</c>) in world space, moved with the graph: its outline (a closed ring on the track
    /// lines' height), each edge's line drawn from its track (the segment's centre line at the edge's offset, From to To) with the
    /// track's number, its station's name and the platform's ref, for the debug view and later the trains' stops.
    /// </summary>
    public sealed class PlatformSite(ulong stationId, string stationName, string? @ref, PlatformFlags flags, float height)
    {
        public ulong StationId { get; } = stationId;
        public string StationName { get; } = stationName;
        public string? Ref { get; } = @ref;
        public PlatformFlags Flags { get; } = flags;
        public float Height { get; } = height;
        public Vector3[] Outline { get; set; } = [];
        public List<(Vector3[] Line, string? TrackRef)> Edges { get; } = new();
        public Vector3 Middle { get; set; }

        public void Shift(OriginShift shift)
        {
            for (int i = 0; i < Outline.Length; i++) Outline[i] = shift.Point(Outline[i]);
            foreach (var (line, _) in Edges)
                for (int i = 0; i < line.Length; i++) line[i] = shift.Point(line[i]);
            Middle = shift.Point(Middle);
        }
    }

    /// <summary>The loaded tiles' railway stations (#2063 phase 5); empty on an older tile.</summary>
    public List<StationSite> Stations { get; } = new();

    /// <summary>The loaded tiles' railway platforms (#2063 phase 5); empty on an older tile.</summary>
    public List<PlatformSite> Platforms { get; } = new();

    private const float EdgeStepM = 5f;

    private static void CollectPlatforms(LaneGraph g, IEnumerable<RoadTile> tiles, OriginFrame origin)
    {
        foreach (var tile in tiles)
        {
            if (tile.Stations.Count == 0 && tile.Platforms.Count == 0) continue;
            var place = TilePlace.Of(origin, tile);
            foreach (var s in tile.Stations)
                g.Stations.Add(new StationSite(s.Name, s.Number, s.StationId) { At = place.World(s.X, s.Y, s.Z) });
            foreach (var p in tile.Platforms)
            {
                var site = new PlatformSite(p.StationId, p.StationName, p.Ref, p.Flags, p.Height);
                var ring = new Vector3[p.Outline.Length / 3];
                var middle = Vector3.Zero;
                for (int i = 0; i < ring.Length; i++)
                {
                    ring[i] = place.World(p.Outline[i * 3], p.Outline[i * 3 + 1], p.Outline[i * 3 + 2]);
                    middle += ring[i];
                }
                site.Outline = ring;
                site.Middle = ring.Length > 0 ? middle / ring.Length : Vector3.Zero;
                foreach (var e in p.Edges)
                    if (e.Segment >= 0 && EdgeLine(tile.Segments[e.Segment], e) is { Length: >= 2 } local)
                        site.Edges.Add((local.Select(place.World).ToArray(), e.Ref));
                g.Platforms.Add(site);
            }
        }
    }

    /// <summary>An edge's line tile-local: the segment's centre line from From to To (within its ends), at the edge's offset on its side.</summary>
    private static Vector3[] EdgeLine(RoadSegment seg, PlatformEdge e)
    {
        var p = seg.Points;
        int n = seg.PointCount;
        if (n < 2) return [];
        var arc = new float[n];
        for (int i = 1; i < n; i++)
            arc[i] = arc[i - 1] + new Vector2(p[i * 3] - p[(i - 1) * 3], p[i * 3 + 2] - p[(i - 1) * 3 + 2]).Length();
        float from = Math.Max(0, e.From), to = Math.Min(arc[^1], e.To);
        if (to - from < 0.5f) return [];
        int steps = Math.Max(1, (int)MathF.Ceiling((to - from) / EdgeStepM));
        var result = new Vector3[steps + 1];
        int k = 1;
        for (int j = 0; j <= steps; j++)
        {
            float s = from + (to - from) * j / steps;
            while (k < n - 1 && arc[k] < s) k++;
            float l = Math.Max(1e-5f, arc[k] - arc[k - 1]), t = Math.Clamp((s - arc[k - 1]) / l, 0, 1);
            var a = new Vector3(p[(k - 1) * 3], p[(k - 1) * 3 + 1], p[(k - 1) * 3 + 2]);
            var b = new Vector3(p[k * 3], p[k * 3 + 1], p[k * 3 + 2]);
            var d = new Vector2(b.X - a.X, b.Z - a.Z) / l;
            // left of the drawing, tile-local (x east, z south): (dz, -dx)
            float sign = e.Side == PlatformSide.Left ? 1 : -1;
            result[j] = a.Lerp(b, t) + new Vector3(d.Y, 0, -d.X) * sign * e.Offset;
        }
        return result;
    }
}
