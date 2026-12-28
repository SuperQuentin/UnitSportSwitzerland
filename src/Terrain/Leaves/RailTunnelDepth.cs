using System.Collections.Concurrent;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Rewrite;

namespace UnitSport.Terrain.Leaves;

/// <summary>
/// A railway's tunnel runs deep enough for its tube (#3090): a survey's track lies as little as 3 m under the ground, and the tube drawn
/// round it stood out as a long mound. Done as a leaf's roads are read, so rails, trains, stations, signals and masts all have it, on the
/// server and on every client.
/// <para>
/// How much lower a point lies depends on what is within <see cref="Reach"/> of it alone, by the distance in the open: the most that any
/// place needs less <see cref="Grade"/> a metre away from it, and never more than that grade from the nearest mouth. So every leaf comes to
/// the same height where a track crosses its edge, and tracks beside each other go down together. A platform goes down with its track as
/// a whole, never by a slope of its own.
/// </para>
/// Any thread.
/// </summary>
public sealed class RailTunnelDepth(Func<CubeKey, RoadTile?> roads, Func<CubeKey, CubeTile?> heights)
{
    /// <summary>What is added to a track's own slope at most.</summary>
    public const double Grade = 0.02;
    /// <summary>The ground over a tube's top at least, m.</summary>
    public const double Cover = 0.5;
    /// <summary>No place needs more than this, m: ground that lies lower still is a cutting or a hole in the data.</summary>
    public const double Most = 7;
    /// <summary>How far a place's need is felt, m.</summary>
    public const double Reach = Most / Grade;
    private const double Step = 4, Beside = 5, Under = 1, Over = 1.5, Touch = 0.6;

    private readonly record struct Need(EcefPos At, double Down);
    private readonly record struct Track(EcefPos A, EcefPos B);

    /// <summary>What one leaf has of it: the tracks in its tunnels every few metres, their ends, the ends of the tracks outside, and its platforms.</summary>
    private sealed class Part
    {
        public readonly List<Need> Needs = [];
        public readonly List<Track> Tracks = [];
        public readonly List<EcefPos> Ends = [], Outside = [];
        public readonly List<List<EcefPos>> Platforms = [];
        public bool Any => Tracks.Count > 0;
    }

    private readonly ConcurrentDictionary<CubeKey, Part> _parts = new();

    /// <summary>A leaf's roads with its railway tunnels laid deep enough, a copy; the same tile where nothing changes.</summary>
    public RoadTile Lay(CubeKey leaf, RoadTile tile)
    {
        if (!tile.Segments.Exists(InTunnel) && tile.Platforms.Count == 0) return tile;
        var anchor = leaf.Anchor;
        var near = Around(leaf).Select(PartOf).Where(p => p.Any).ToList();
        if (near.Count == 0) return tile;
        var field = new Field(anchor, near);
        if (!field.Any) return tile;
        var copy = LeafRoads.Decode(LeafRoads.Encode(tile));
        copy.Profile = tile.Profile;
        LeafRecords.Map(copy, field);
        return copy;
    }

    private static bool InTunnel(RoadSegment s) => s.Class == RoadClass.Railway && (s.Flags & RoadFlags.Tunnel) != 0 && s.PointCount > 1;

    /// <summary>The leaves with a point within reach of a leaf's own.</summary>
    private static HashSet<CubeKey> Around(CubeKey leaf)
    {
        var (anchor, keys) = (leaf.Anchor, new HashSet<CubeKey> { leaf });
        const double span = 460 + Reach;   // (a leaf's corner lies this far from its anchor)
        for (int j = -3; j <= 3; j++)
            for (int i = -3; i <= 3; i++) keys.Add(CubeKey.FromEcef(anchor.ToEcef(i * span / 3, 0, j * span / 3), leaf.Level));
        return keys;
    }

    private Part PartOf(CubeKey key)
    {
        if (_parts.TryGetValue(key, out var known)) return known;
        var part = new Part();
        if (roads(key) is { } tile)
        {
            var anchor = key.Anchor;
            EcefPos P(float[] p, int i) => anchor.ToEcef(p[i * 3], p[i * 3 + 1], p[i * 3 + 2]);
            Ground? ground = null;
            foreach (var s in tile.Segments)
            {
                if (s.Class != RoadClass.Railway || s.PointCount < 2) continue;
                if (!InTunnel(s)) { part.Outside.Add(P(s.Points, 0)); part.Outside.Add(P(s.Points, s.PointCount - 1)); continue; }
                part.Ends.Add(P(s.Points, 0));
                part.Ends.Add(P(s.Points, s.PointCount - 1));
                ground ??= heights(key) is { } h ? new Ground(h) : null;
                double half = RoadTunnels.HalfWidth(s), top = RoadFormat.TunnelHeight(s.Class) + Cover;
                for (int i = 0; i + 1 < s.PointCount; i++)
                {
                    var (ax, ay, az) = (s.Points[i * 3], s.Points[i * 3 + 1], s.Points[i * 3 + 2]);
                    var (dx, dy, dz) = (s.Points[i * 3 + 3] - ax, s.Points[i * 3 + 4] - ay, s.Points[i * 3 + 5] - az);
                    double length = Math.Sqrt(dx * dx + dz * dz);
                    if (length < 1e-3) continue;
                    part.Tracks.Add(new(P(s.Points, i), P(s.Points, i + 1)));
                    int n = Math.Max(1, (int)(length / Step));
                    for (int k = 0; k <= n && ground != null; k++)
                    {
                        double t = (double)k / n, x = ax + dx * t, y = ay + dy * t, z = az + dz * t, low = double.PositiveInfinity;
                        foreach (double side in new[] { -half, 0, half })
                            if (ground.At(anchor.ToEcef(x - dz / length * side, y, z + dx / length * side)) is { } g) low = Math.Min(low, g);
                        double down = y + top - low;
                        if (down is > 0 and < Most) part.Needs.Add(new(anchor.ToEcef(x, y, z), down));
                    }
                }
            }
            foreach (var p in tile.Platforms)
                part.Platforms.Add([.. Enumerable.Range(0, p.Outline.Length / 3).Select(i => P(p.Outline, i))]);
        }
        return _parts.GetOrAdd(key, part);
    }

    /// <summary>A leaf's ground under a point: the lowest corner of its cell.</summary>
    private sealed class Ground(CubeTile tile)
    {
        public double? At(EcefPos p)
        {
            var cell = CubeKey.FromEcef(p, tile.Key.Level + tile.Bits);
            int i = (int)((long)cell.X - ((long)tile.Key.X << tile.Bits)), j = (int)((long)cell.Y - ((long)tile.Key.Y << tile.Bits));
            if (cell.Face != tile.Key.Face || i < 0 || j < 0 || i + 1 >= tile.Side || j + 1 >= tile.Side) return null;
            var v = _vertices ??= CubeGeometry.Vertices(tile.Key, tile.Bits, tile.Heights);
            double low = double.PositiveInfinity;
            foreach (int k in new[] { j * tile.Side + i, j * tile.Side + i + 1, (j + 1) * tile.Side + i, (j + 1) * tile.Side + i + 1 })
                if (!float.IsNaN(tile.Heights[k])) low = Math.Min(low, v[k * 3 + 1]);
            return double.IsInfinity(low) ? null : low;
        }

        private float[]? _vertices;
    }

    /// <summary>How much lower things lie round one leaf.</summary>
    private sealed class Field : LeafRecords.IMap
    {
        private readonly EnuFrame _leaf;
        private readonly List<(double X, double Z, double Down)> _needs = [];
        private readonly List<(double X, double Z)> _mouths = [];
        private readonly List<(double Ax, double Ay, double Az, double Bx, double By, double Bz)> _tracks = [];
        private readonly List<(List<(double X, double Y, double Z)> Ring, double Down)> _platforms = [];

        public bool Any => _needs.Count > 0;

        public Field(EnuFrame leaf, List<Part> parts)
        {
            _leaf = leaf;
            foreach (var n in parts.SelectMany(p => p.Needs)) { var (x, _, z) = leaf.ToLocal(n.At); _needs.Add((x, z, n.Down)); }
            if (_needs.Count == 0) return;
            foreach (var t in parts.SelectMany(p => p.Tracks))
            {
                var (a, b) = (leaf.ToLocal(t.A), leaf.ToLocal(t.B));
                _tracks.Add((a.X, a.Y, a.Z, b.X, b.Y, b.Z));
            }
            var outside = parts.SelectMany(p => p.Outside).Select(leaf.ToLocal).ToList();
            foreach (var e in parts.SelectMany(p => p.Ends).Select(leaf.ToLocal))
                if (outside.Exists(o => Math.Abs(o.X - e.X) < Touch && Math.Abs(o.Y - e.Y) < Touch && Math.Abs(o.Z - e.Z) < Touch)) _mouths.Add((e.X, e.Z));
            // a platform as deep as the deepest place along it, and the track beside it all along too
            foreach (var ring in parts.SelectMany(p => p.Platforms))
            {
                var at = ring.Select(leaf.ToLocal).ToList();
                if (!at.Exists(q => OnTrack(q.X, q.Y, q.Z))) continue;
                double down = Math.Min(at.Max(q => Slope(q.X, q.Z)), at.Min(q => Mouth(q.X, q.Z)));
                if (down > 0) _platforms.Add((at, down));
            }
        }

        private double Slope(double x, double z)
        {
            double most = 0;
            foreach (var (nx, nz, down) in _needs)
                if (down > most) most = Math.Max(most, down - Grade * Math.Sqrt((nx - x) * (nx - x) + (nz - z) * (nz - z)));
            foreach (var (ring, down) in _platforms)
                if (down > most) most = Math.Max(most, down - Grade * Math.Max(0, To(ring, x, z) - Beside));
            return most;
        }

        private double Mouth(double x, double z)
        {
            double least = double.PositiveInfinity;
            foreach (var (mx, mz) in _mouths) least = Math.Min(least, Grade * Math.Sqrt((mx - x) * (mx - x) + (mz - z) * (mz - z)));
            return least;
        }

        private static double To(List<(double X, double Y, double Z)> ring, double x, double z)
        {
            double best = double.PositiveInfinity;
            for (int i = 0; i + 1 < ring.Count; i++) best = Math.Min(best, Foot(ring[i].X, ring[i].Z, ring[i + 1].X, ring[i + 1].Z, x, z).Far);
            return best;
        }

        private static (double Far, double T) Foot(double ax, double az, double bx, double bz, double x, double z)
        {
            double dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz, t = l2 < 1e-9 ? 0 : Math.Clamp(((x - ax) * dx + (z - az) * dz) / l2, 0, 1);
            double ex = ax + dx * t - x, ez = az + dz * t - z;
            return (Math.Sqrt(ex * ex + ez * ez), t);
        }

        /// <summary>Whether a point lies on or beside a track in a tunnel, at its height.</summary>
        private bool OnTrack(double x, double y, double z)
        {
            foreach (var (ax, ay, az, bx, by, bz) in _tracks)
                if (Foot(ax, az, bx, bz, x, z) is var (far, t) && far < Beside && y - (ay + (by - ay) * t) is > -Under and < Over) return true;
            return false;
        }

        public (float X, float Y, float Z) Point(float x, float y, float z) =>
            OnTrack(x, y, z) ? (x, (float)(y - Math.Min(Slope(x, z), Mouth(x, z))), z) : (x, y, z);

        public float Godot(float heading, float x, float y, float z) => heading;
        float LeafRecords.IMap.Math(float angle, float x, float y, float z) => angle;
    }
}
