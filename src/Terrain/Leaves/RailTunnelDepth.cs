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
    private const double Step = 4, Beside = 5, Under = 1, Over = 1.5, WireOver = 9, Touch = 0.6;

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
        // the wires hang higher over the track than what is known to be its own by its height
        for (int i = 0; i < copy.CatenarySupports.Count; i++)
        {
            var (was, c) = (tile.CatenarySupports[i], copy.CatenarySupports[i]);
            c.WireY = was.WireY - (float)field.Wire(was.AX, was.WireY, was.AZ);
        }
        for (int i = 0; i < copy.CatenaryWires.Count; i++)
        {
            var (was, now) = (tile.CatenaryWires[i].Points, copy.CatenaryWires[i].Points);
            for (int k = 0; k + 2 < was.Length; k += 3) now[k + 1] = was[k + 1] - (float)field.Wire(was[k], was[k + 1], was[k + 2]);
        }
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
            double low = double.PositiveInfinity;
            for (int k = 0; k < 4; k++)
                if (tile.HeightAt(i + k % 2, j + k / 2) is var h && !float.IsNaN(h)) low = Math.Min(low, h);
            return double.IsInfinity(low) ? null : CubeGeometry.Exact(tile.Key, tile.Bits, i, j, low).Y;
        }
    }

    /// <summary>How much lower things lie round one leaf.</summary>
    private sealed class Field : LeafRecords.IMap
    {
        private readonly EnuFrame _leaf;
        private readonly List<(double X, double Z, double Down)> _needs = [];
        private readonly List<(double X, double Z)> _mouths = [];
        /// <summary>The tracks beside each cell of the plan.</summary>
        private readonly Dictionary<(int, int), List<(double Ax, double Ay, double Az, double Bx, double By, double Bz)>> _tracks = [];
        private readonly List<(List<(double X, double Y, double Z)> Ring, double Down)> _platforms = [];

        public bool Any => _needs.Count > 0;

        public Field(EnuFrame leaf, List<Part> parts)
        {
            _leaf = leaf;
            // the deepest first: a place another one's slope already covers adds nothing
            foreach (var n in parts.SelectMany(p => p.Needs).OrderByDescending(n => n.Down))
            {
                var (x, _, z) = leaf.ToLocal(n.At);
                if (n.Down > Slope(x, z)) _needs.Add((x, z, n.Down));
            }
            if (_needs.Count == 0) return;
            foreach (var t in parts.SelectMany(p => p.Tracks))
            {
                var (a, b) = (leaf.ToLocal(t.A), leaf.ToLocal(t.B));
                for (int i = Cell(Math.Min(a.X, b.X) - Beside); i <= Cell(Math.Max(a.X, b.X) + Beside); i++)
                    for (int j = Cell(Math.Min(a.Z, b.Z) - Beside); j <= Cell(Math.Max(a.Z, b.Z) + Beside); j++)
                    {
                        if (!_tracks.TryGetValue((i, j), out var here)) _tracks[(i, j)] = here = [];
                        here.Add((a.X, a.Y, a.Z, b.X, b.Y, b.Z));
                    }
            }
            var outside = parts.SelectMany(p => p.Outside).Select(leaf.ToLocal).ToList();
            foreach (var e in parts.SelectMany(p => p.Ends).Select(leaf.ToLocal))
                if (outside.Exists(o => Math.Abs(o.X - e.X) < Touch && Math.Abs(o.Y - e.Y) < Touch && Math.Abs(o.Z - e.Z) < Touch)) _mouths.Add((e.X, e.Z));
            // a platform as deep as the deepest place along it, with the track beside it; two that share a track agree
            var rings = parts.SelectMany(p => p.Platforms).Select(r => Dense(r.Select(leaf.ToLocal).ToList())).Where(r => r.Exists(q => OnTrack(q.X, q.Y, q.Z))).ToList();
            for (int pass = 0; pass < 6; pass++)
            {
                var next = rings.Select(r => (r, Math.Min(r.Max(q => Slope(q.X, q.Z)) + (pass == 0 ? Grade * Beside : 0), r.Min(q => Mouth(q.X, q.Z))))).ToList();
                bool same = _platforms.Count == next.Count && next.Zip(_platforms).All(n => Math.Abs(n.First.Item2 - n.Second.Down) < 1e-3);
                _platforms.Clear();
                _platforms.AddRange(next);
                if (same) break;
            }
        }

        /// <summary>A ring with a point every 2 m at least.</summary>
        private static List<(double X, double Y, double Z)> Dense(List<(double X, double Y, double Z)> ring)
        {
            var all = new List<(double X, double Y, double Z)>();
            for (int i = 0; i + 1 < ring.Count; i++)
            {
                var (a, b) = (ring[i], ring[i + 1]);
                int n = Math.Max(1, (int)Math.Ceiling(Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z)) / 2));
                for (int k = 0; k < n; k++) all.Add((a.X + (b.X - a.X) * k / n, a.Y + (b.Y - a.Y) * k / n, a.Z + (b.Z - a.Z) * k / n));
            }
            all.Add(ring[^1]);
            return all;
        }

        /// <summary>How much lower a point on or beside a track lies.</summary>
        private double Down(double x, double z)
        {
            double down = Math.Min(Slope(x, z), Mouth(x, z));
            foreach (var (ring, most) in _platforms) down = Math.Min(down, most + Grade * Math.Max(0, To(ring, x, z) - Beside));
            return Math.Max(0, down);
        }

        private static int Cell(double v) => (int)Math.Floor(v / 16);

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
        private bool OnTrack(double x, double y, double z, double over = Over)
        {
            if (!_tracks.TryGetValue((Cell(x), Cell(z)), out var here)) return false;
            foreach (var (ax, ay, az, bx, by, bz) in here)
                if (Foot(ax, az, bx, bz, x, z) is var (far, t) && far < Beside && y - (ay + (by - ay) * t) is var up && up > -Under && up < over) return true;
            return false;
        }

        /// <summary>How much lower a wire over a tunnel's track hangs.</summary>
        public double Wire(double x, double y, double z) => OnTrack(x, y, z, WireOver) ? Down(x, z) : 0;

        public (float X, float Y, float Z) Point(float x, float y, float z) =>
            OnTrack(x, y, z) ? (x, (float)(y - Down(x, z)), z) : (x, y, z);

        public float Godot(float heading, float x, float y, float z) => heading;
        float LeafRecords.IMap.Math(float angle, float x, float y, float z) => angle;
    }
}
