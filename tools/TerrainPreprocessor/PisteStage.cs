using System.Diagnostics;
using System.Globalization;
using System.Text;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Ski slopes from OpenStreetMap (#887): ways and relations tagged <c>piste:type</c> downhill,
/// connection, snow_park, nordic or sled (skitour and hike are routes over unprepared snow and are
/// left out). Line slopes are widened to <see cref="DefaultWidth"/> (an OSM width tag wins), areas
/// are taken as drawn, and both are rasterised on each manifest tile's 1 m grid into
/// <c>pistes_E_N.pst</c> (<see cref="PisteFormat"/>), plus <c>pistes_report.txt</c>. Only those files
/// are written. OSM is ODbL (<c>tools/osm-odbl-licence</c>). See docs/notes/tools/ski-pistes.md.
/// </summary>
public static class PisteStage
{
    /// <summary>A slope in LV95: a centreline, or outline rings (first outer) for an area.</summary>
    public sealed record Slope(ulong Id, PisteType Type, PisteDifficulty Difficulty, PisteGrooming Grooming,
        float WidthM, string Name, string Ref, double[]? Line, List<double[]>? Rings)
    {
        public bool IsArea => Rings != null;
    }

    private static readonly HashSet<string> Keys =
        ["piste:type", "piste:difficulty", "piste:grooming", "piste:name", "piste:ref", "name", "ref", "piste:width", "width", "area", "type"];

    // ---- tags --------------------------------------------------------------------------------

    public static PisteType? TypeOf(string? value)
    {
        if (value == null) return null;
        foreach (var v in value.Split(';'))
            switch (v.Trim())
            {
                case "downhill": return PisteType.Downhill;
                case "connection": return PisteType.Connection;
                case "snow_park": return PisteType.SnowPark;
                case "nordic": return PisteType.Nordic;
                case "sled": return PisteType.Sled;
            }
        return null;
    }

    public static PisteDifficulty DifficultyOf(string? v) => v switch
    {
        "novice" => PisteDifficulty.Novice, "easy" => PisteDifficulty.Easy, "intermediate" => PisteDifficulty.Intermediate,
        "advanced" => PisteDifficulty.Advanced, "expert" => PisteDifficulty.Expert, "freeride" => PisteDifficulty.Freeride,
        "extreme" => PisteDifficulty.Extreme, _ => PisteDifficulty.Unknown,
    };

    public static PisteGrooming GroomingOf(string? v)
    {
        if (v == null) return PisteGrooming.Unknown;
        if (v.Contains("backcountry")) return PisteGrooming.Backcountry;
        if (v.Contains("mogul")) return PisteGrooming.Mogul;
        if (v.Contains("skating")) return PisteGrooming.Skating;
        return v.Contains("classic") ? PisteGrooming.Classic : PisteGrooming.Unknown;
    }

    /// <summary>The width of a line slope with no width tag, by type and difficulty (OSM tags one in 250).</summary>
    public static float DefaultWidth(PisteType type, PisteDifficulty diff) => type switch
    {
        PisteType.Connection => 8f,
        PisteType.Nordic => 6f,
        PisteType.Sled => 4f,
        PisteType.SnowPark => 40f,
        _ => diff switch
        {
            PisteDifficulty.Novice or PisteDifficulty.Easy => 40f,
            PisteDifficulty.Intermediate or PisteDifficulty.Unknown => 30f,
            PisteDifficulty.Advanced => 25f,
            _ => 20f,
        },
    };

    public static float? ParseWidth(string? v)
    {
        if (v == null) return null;
        var s = v.Replace("m", "").Trim();
        return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float w) && w is >= 2 and <= 200 ? w : null;
    }

    private static Slope? FromTags(ulong id, Dictionary<string, string> t, double[]? line, List<double[]>? rings)
    {
        var type = TypeOf(t.GetValueOrDefault("piste:type"));
        if (type == null) return null;
        var diff = DifficultyOf(t.GetValueOrDefault("piste:difficulty"));
        float width = ParseWidth(t.GetValueOrDefault("piste:width")) ?? ParseWidth(t.GetValueOrDefault("width")) ?? DefaultWidth(type.Value, diff);
        return new Slope(id, type.Value, diff, GroomingOf(t.GetValueOrDefault("piste:grooming")), width,
            t.GetValueOrDefault("piste:name") ?? t.GetValueOrDefault("name") ?? "",
            t.GetValueOrDefault("piste:ref") ?? t.GetValueOrDefault("ref") ?? "", line, rings);
    }

    // ---- OSM ---------------------------------------------------------------------------------

    /// <summary>
    /// Every slope whose nodes lie in the lat/lon box. Closed ways with <c>area=yes</c> and
    /// multipolygon relations are areas; other ways are lines; a <c>route=piste</c> relation lends
    /// its tags to member ways that carry no <c>piste:type</c> of their own.
    /// </summary>
    public static List<Slope> Load(string pbf, int jobs, (double Lat0, double Lat1, double Lon0, double Lon1) box, GeoInput geo) =>
        Load(pbf, jobs, box, (lat, lon) => geo.ToLv95(lat, lon));

    /// <summary>The slopes with every node's latitude and longitude through <paramref name="project"/> (#1507: LV95 on the
    /// built ground for the LV95 build, as they are for a work frame, which moves them onto each frame's plane).</summary>
    public static List<Slope> Load(string pbf, int jobs, (double Lat0, double Lat1, double Lon0, double Lon1) box, Func<double, double, (double, double)> project)
    {
        var rels = PbfReader.Read(pbf, jobs, new PbfReader.Filter
        {
            KeepNode = (_, _) => false, KeepWay = _ => false, WayTags = new HashSet<string>(),
            KeepRelation = t => TypeOf(t.GetValueOrDefault("piste:type")) != null && t.GetValueOrDefault("type") is "multipolygon" or "route",
            RelationTags = Keys,
        }).Relations;
        var memberWays = new HashSet<long>();
        foreach (var r in rels)
            foreach (var m in r.Members) if (m.Type == PbfReader.MemberType.Way) memberWays.Add(m.Ref);

        var data = PbfReader.Read(pbf, jobs, new PbfReader.Filter
        {
            KeepNode = (lat, lon) => lat >= box.Lat0 && lat <= box.Lat1 && lon >= box.Lon0 && lon <= box.Lon1,
            KeepWay = t => TypeOf(t.GetValueOrDefault("piste:type")) != null, WayTags = Keys, KeepWayId = memberWays.Contains,
        });
        var nodes = data.Nodes;
        var byId = new Dictionary<long, PbfReader.Way>(data.Ways.Count);
        foreach (var w in data.Ways) byId[w.Id] = w;

        double[]? Points(long[] ids, bool closed)
        {
            int count = closed ? ids.Length - 1 : ids.Length;
            var pts = new double[count * 2];
            for (int i = 0; i < count; i++)
            {
                if (!nodes.TryGetValue(ids[i], out var ll)) return null;
                var (e, n) = project(ll.Lat, ll.Lon);
                pts[i * 2] = e; pts[i * 2 + 1] = n;
            }
            return pts;
        }

        var result = new List<Slope>();
        foreach (var w in data.Ways)
        {
            if (TypeOf(w.Tags.GetValueOrDefault("piste:type")) == null || w.Refs.Length < 2) continue;
            bool closed = w.Refs[0] == w.Refs[^1] && w.Refs.Length >= 4;
            bool area = closed && w.Tags.GetValueOrDefault("area") == "yes";
            var pts = Points(w.Refs, area);
            if (pts == null) continue;
            var s = FromTags((ulong)w.Id, w.Tags, area ? null : pts, area ? [pts] : null);
            if (s != null) result.Add(s);
        }
        foreach (var rel in rels)
        {
            ulong id = (ulong)rel.Id | 1UL << 63;
            if (rel.Tags.GetValueOrDefault("type") == "route")
            {
                foreach (var m in rel.Members)
                {
                    if (m.Type != PbfReader.MemberType.Way || !byId.TryGetValue(m.Ref, out var way)) continue;
                    if (TypeOf(way.Tags.GetValueOrDefault("piste:type")) != null) continue; // the way stands on its own
                    var pts = Points(way.Refs, false);
                    if (pts == null) continue;
                    // one id per relation: the route is one slope, its member ways share its state
                    var s = FromTags(id, rel.Tags, pts, null);
                    if (s != null) result.Add(s);
                }
                continue;
            }
            var outers = new List<long[]>();
            var inners = new List<long[]>();
            foreach (var m in rel.Members)
                if (m.Type == PbfReader.MemberType.Way && byId.TryGetValue(m.Ref, out var way))
                    (m.Role == "inner" ? inners : outers).Add(way.Refs);
            var outerRings = OsmFields.JoinRings(outers).Select(r => Points(r, true)).Where(r => r != null).Select(r => r!).ToList();
            var innerRings = OsmFields.JoinRings(inners).Select(r => Points(r, true)).Where(r => r != null).Select(r => r!).ToList();
            foreach (var rings in OsmFields.Assemble(outerRings, innerRings))
            {
                var s = FromTags(id, rel.Tags, null, rings);
                if (s != null) result.Add(s);
            }
        }
        return result;
    }

    // ---- aerialways (#915) ----------------------------------------------------------------------

    private static readonly HashSet<string> LiftTypes =
        ["cable_car", "gondola", "mixed_lift", "chair_lift", "drag_lift", "t-bar", "j-bar", "platter", "rope_tow", "magic_carpet"];

    /// <summary>OSM <c>aerialway:duration</c> in minutes: "6", "6 min", "6.5", or "hh:mm"; 0 when it does not parse.</summary>
    public static float ParseMinutes(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return 0;
        v = v.Trim();
        if (v.Contains(':'))
        {
            var parts = v.Split(':');
            return parts.Length >= 2 && int.TryParse(parts[0], out int h) && int.TryParse(parts[1], out int m) ? h * 60 + m : 0;
        }
        var digits = new string(v.TakeWhile(c => char.IsDigit(c) || c == '.').ToArray());
        return float.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out float min) && min is > 0 and < 120 ? min : 0;
    }

    /// <summary>The region's OSM aerialways, their two ends in LV95 and their tags, with the pylons and mid-stations mapped on them.</summary>
    public static List<RopewayInfo> LoadAerialways(string pbf, int jobs, (double Lat0, double Lat1, double Lon0, double Lon1) box, GeoInput geo)
    {
        var data = PbfReader.Read(pbf, jobs, new PbfReader.Filter
        {
            KeepNode = (lat, lon) => lat >= box.Lat0 && lat <= box.Lat1 && lon >= box.Lon0 && lon <= box.Lon1,
            KeepWay = t => t.TryGetValue("aerialway", out var a) && LiftTypes.Contains(a),
            WayTags = new HashSet<string>
            {
                "aerialway", "aerialway:duration", "aerialway:occupancy", "aerialway:detachable", "aerialway:capacity", "aerialway:bubble",
                "aerialway:heating", "access", "foot", "name",
            },
            KeepTaggedNode = t => t.GetValueOrDefault("aerialway") is "pylon" or "station",
            NodeTags = new HashSet<string> { "aerialway" },
        });
        var marks = data.TaggedNodes.ToDictionary(n => n.Id, n => n.Tags["aerialway"]);
        var result = new List<RopewayInfo>();
        foreach (var w in data.Ways)
            if (Aerialway(w, data.Nodes, marks, (lat, lon) => geo.ToLv95(lat, lon)) is { } lift) result.Add(lift);
        return result;
    }

    /// <summary>One OSM aerialway, or null when an end is outside what was read. <paramref name="marks"/>: which nodes are a <c>pylon</c> or a <c>station</c>.</summary>
    public static RopewayInfo? Aerialway(PbfReader.Way w, IReadOnlyDictionary<long, (double Lat, double Lon)> nodes,
        IReadOnlyDictionary<long, string> marks, Func<double, double, (double E, double N)> toLv95)
    {
        if (w.Refs.Length < 2 || !nodes.ContainsKey(w.Refs[0]) || !nodes.ContainsKey(w.Refs[^1])) return null;
        var pylons = new List<float>();
        var stations = new List<float>();
        double along = 0;
        (double E, double N) first = default, last = default;
        for (int i = 0; i < w.Refs.Length; i++)
        {
            if (!nodes.TryGetValue(w.Refs[i], out var at)) continue;
            var p = toLv95(at.Lat, at.Lon);
            if (i == 0) first = p;
            else along += Math.Sqrt((p.E - last.E) * (p.E - last.E) + (p.N - last.N) * (p.N - last.N));
            last = p;
            // a station mapped at an end is the end's own
            if (i > 0 && i < w.Refs.Length - 1 && marks.TryGetValue(w.Refs[i], out var mark))
                (mark == "pylon" ? pylons : stations).Add((float)Math.Round(along, 1));
        }
        stations.RemoveAll(s => s < 30 || s > along - 30);
        string? Tag(string key) => w.Tags.GetValueOrDefault(key);
        bool? Yes(string key) => Tag(key) switch { null => null, "no" => false, _ => true };
        return new RopewayInfo(Math.Round(first.E, 1), Math.Round(first.N, 1), Math.Round(last.E, 1), Math.Round(last.N, 1), w.Tags["aerialway"],
            ParseMinutes(Tag("aerialway:duration")), int.TryParse(Tag("aerialway:occupancy"), out int seats) ? seats : 0,
            Tag("aerialway:detachable") switch { "yes" => true, "no" => false, _ => null }, Tag("name") ?? "")
        {
            Capacity = int.TryParse(Tag("aerialway:capacity"), out int hour) && hour > 0 ? hour : null,
            Bubble = Yes("aerialway:bubble"), Heating = Yes("aerialway:heating"),
            Access = Tag("access") is "private" or "no" && Tag("foot") is not ("yes" or "designated") ? "private" : null,
            Stations = stations.Count > 0 ? [.. stations] : null, Pylons = pylons.Count > 0 ? [.. pylons] : null,
        };
    }

    // ---- rasterising -------------------------------------------------------------------------

    /// <summary>The best slope found so far at each grid vertex of one tile or leaf.</summary>
    private sealed class TileBuf(int size)
    {
        public readonly int Size = size;
        public readonly int[] Slope = new int[size * size]; // index into the slope list + 1
        public readonly float[] Inside = new float[size * size]; // metres inside the edge
        public readonly float[] Offset = new float[size * size]; // across the run, m
        public readonly bool[] FromLine = new bool[size * size];
    }

    /// <summary>
    /// The grid a slope is rasterised on (#1507): an LV95 tile's 1 m vertices (<see cref="Lv95PisteGrid"/>, the
    /// arithmetic as it was) or a leaf's lattice (<see cref="LeafPisteGrid"/>). Vertex (row, col) is index
    /// row × <see cref="Size"/> + col; positions are on the slopes' plane (LV95, or a work frame's).
    /// </summary>
    public interface IPisteGrid
    {
        int Size { get; }

        /// <summary>A vertex's plane position.</summary>
        (double X, double Y) At(int row, int col);

        /// <summary>The rows and columns that may hold a plane box's vertices, clamped to the grid (empty when r0 &gt; r1).</summary>
        (int R0, int R1, int C0, int C1) Range(double x0, double y0, double x1, double y1);

        /// <summary>Every vertex inside the rings (on the plane), as row × size + col.</summary>
        void Fill(List<double[]> rings, List<int> inside);

        /// <summary>The point an area's offset across its long axis is measured from (fixed to the ground, so tiles agree).</summary>
        (double X, double Y) Origin(Slope s);

        /// <summary>A slope's path as its record holds it.</summary>
        float[] RecordPath(double[] path);
    }

    /// <summary>An LV95 tile's 1 m grid, row 0 north: what the stage computed before #1507, to the bit.</summary>
    public sealed class Lv95PisteGrid(TileId tile) : IPisteGrid
    {
        public int Size => PisteFormat.Size;

        public (double X, double Y) At(int row, int col) => (tile.MinE + col, tile.MaxN - row);

        public (int R0, int R1, int C0, int C1) Range(double x0, double y0, double x1, double y1) =>
            (Math.Max(0, (int)Math.Floor(tile.MaxN - y1)), Math.Min(Size - 1, (int)Math.Ceiling(tile.MaxN - y0)),
             Math.Max(0, (int)Math.Floor(x0 - tile.MinE)), Math.Min(Size - 1, (int)Math.Ceiling(x1 - tile.MinE)));

        public void Fill(List<double[]> rings, List<int> inside)
        {
            double minN = double.MaxValue, maxN = double.MinValue;
            foreach (var ring in rings)
                for (int k = 1; k < ring.Length; k += 2) { minN = Math.Min(minN, ring[k]); maxN = Math.Max(maxN, ring[k]); }
            int r0 = Math.Max(0, (int)Math.Floor(tile.MaxN - maxN)), r1 = Math.Min(Size - 1, (int)Math.Ceiling(tile.MaxN - minN));
            Scanline(rings, r0, r1, row => tile.MaxN - row, x => (int)Math.Ceiling(x - tile.MinE), x => (int)Math.Floor(x - tile.MinE), Size, inside);
        }

        public (double X, double Y) Origin(Slope s) => (2_500_000, 1_100_000);

        public float[] RecordPath(double[] path)
        {
            var rel = new float[path.Length];
            for (int i = 0; i < path.Length; i += 2) { rel[i] = (float)(path[i] - tile.MinE); rel[i + 1] = (float)(path[i + 1] - tile.MinN); }
            return rel;
        }
    }

    /// <summary>
    /// Rows <paramref name="r0"/>..<paramref name="r1"/> crossed by the rings (given in the grid's own coordinates): each
    /// row's crossings sorted, the vertices between pairs taken. The LV95 tile's scanline, shared with the leaf lattice's.
    /// </summary>
    public static void Scanline(List<double[]> rings, int r0, int r1, Func<int, double> rowY, Func<double, int> colFrom, Func<double, int> colTo,
        int size, List<int> inside)
    {
        var xs = new List<double>();
        for (int row = r0; row <= r1; row++)
        {
            double y = rowY(row);
            xs.Clear();
            foreach (var ring in rings)
            {
                int n = ring.Length / 2;
                for (int i = 0, j = n - 1; i < n; j = i++)
                {
                    double yi = ring[i * 2 + 1], yj = ring[j * 2 + 1];
                    if ((yi > y) == (yj > y)) continue;
                    xs.Add(ring[i * 2] + (y - yi) / (yj - yi) * (ring[j * 2] - ring[i * 2]));
                }
            }
            xs.Sort();
            for (int k = 0; k + 1 < xs.Count; k += 2)
            {
                int c0 = Math.Max(0, colFrom(xs[k])), c1 = Math.Min(size - 1, colTo(xs[k + 1]));
                for (int col = c0; col <= c1; col++) inside.Add(row * size + col);
            }
        }
    }

    public static (double MinE, double MinN, double MaxE, double MaxN) Bounds(Slope s)
    {
        double minE = double.MaxValue, minN = double.MaxValue, maxE = double.MinValue, maxN = double.MinValue;
        void Add(double[] pts)
        {
            for (int i = 0; i < pts.Length; i += 2)
            {
                minE = Math.Min(minE, pts[i]); maxE = Math.Max(maxE, pts[i]);
                minN = Math.Min(minN, pts[i + 1]); maxN = Math.Max(maxN, pts[i + 1]);
            }
        }
        if (s.Line != null) Add(s.Line);
        if (s.Rings != null) foreach (var r in s.Rings) Add(r);
        double pad = s.IsArea ? 0 : s.WidthM / 2;
        return (minE - pad, minN - pad, maxE + pad, maxN + pad);
    }

    /// <summary>
    /// Keeps a candidate at vertex <paramref name="i"/> when it beats what is there: deeper inside
    /// (up to the edge ramp, beyond which all are equal), then a line over an area (lines carry the
    /// run's name and difficulty), then the first one.
    /// </summary>
    private static void Offer(TileBuf b, int i, int slope, float inside, float offset, bool line)
    {
        float ramp = PisteFormat.EdgeRampM;
        float have = Math.Min(b.Inside[i], ramp), want = Math.Min(inside, ramp);
        bool better = b.Slope[i] == 0 || want > have + 1e-3f || (Math.Abs(want - have) <= 1e-3f && line && !b.FromLine[i]);
        if (b.Slope[i] != 0 && b.Slope[i] == slope + 1) better = inside > b.Inside[i];
        if (!better) return;
        b.Slope[i] = slope + 1; b.Inside[i] = inside; b.Offset[i] = offset; b.FromLine[i] = line;
    }

    private static void RasteriseLine(IPisteGrid grid, TileBuf b, int index, Slope s)
    {
        var pts = s.Line!;
        double half = s.WidthM / 2;
        int size = b.Size;
        for (int k = 0; k + 3 < pts.Length; k += 2)
        {
            double ax = pts[k], ay = pts[k + 1], bx = pts[k + 2], by = pts[k + 3];
            double dx = bx - ax, dy = by - ay, len2 = dx * dx + dy * dy;
            double len = Math.Sqrt(len2);
            var (r0, r1, c0, c1) = grid.Range(Math.Min(ax, bx) - half, Math.Min(ay, by) - half, Math.Max(ax, bx) + half, Math.Max(ay, by) + half);
            for (int row = r0; row <= r1; row++)
            {
                for (int col = c0; col <= c1; col++)
                {
                    var (x, y) = grid.At(row, col);
                    double t = len2 > 0 ? Math.Clamp(((x - ax) * dx + (y - ay) * dy) / len2, 0, 1) : 0;
                    double ex = x - (ax + t * dx), ey = y - (ay + t * dy);
                    double d = Math.Sqrt(ex * ex + ey * ey);
                    if (d > half) continue;
                    // signed distance from the centreline's own line: the corduroy follows the run
                    double across = len > 0 ? ((x - ax) * -dy + (y - ay) * dx) / len : 0;
                    Offer(b, row * size + col, index, (float)(half - d), (float)across, true);
                }
            }
        }
    }

    private static void RasteriseArea(IPisteGrid grid, TileBuf b, int index, Slope s, float angle)
    {
        // the offset across the long axis, from a point fixed to the ground so tiles agree
        double nx = -Math.Sin(angle), ny = Math.Cos(angle);
        var (ox, oy) = grid.Origin(s);
        RasteriseArea(grid, b, index, s, (x, y) => (float)((x - ox) * nx + (y - oy) * ny));
    }

    private static void RasteriseArea(IPisteGrid grid, TileBuf b, int index, Slope s, Func<double, double, float> offsetAt)
    {
        int size = b.Size;
        var rings = s.Rings!;
        var inside = new List<int>();
        grid.Fill(rings, inside);
        if (inside.Count == 0) return;
        // distance to the outline, only within the edge ramp: everything deeper is "far inside"
        float ramp = PisteFormat.EdgeRampM;
        var depth = new Dictionary<int, float>(inside.Count);
        foreach (int i in inside) depth[i] = ramp * 4;
        foreach (var ring in rings)
        {
            int n = ring.Length / 2;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                double ax = ring[j * 2], ay = ring[j * 2 + 1], bx = ring[i * 2], by = ring[i * 2 + 1];
                double dx = bx - ax, dy = by - ay, len2 = dx * dx + dy * dy;
                var (rr0, rr1, c0, c1) = grid.Range(Math.Min(ax, bx) - ramp, Math.Min(ay, by) - ramp, Math.Max(ax, bx) + ramp, Math.Max(ay, by) + ramp);
                for (int row = rr0; row <= rr1; row++)
                    for (int col = c0; col <= c1; col++)
                    {
                        int idx = row * size + col;
                        if (!depth.TryGetValue(idx, out float have)) continue;
                        var (x, y) = grid.At(row, col);
                        double t = len2 > 0 ? Math.Clamp(((x - ax) * dx + (y - ay) * dy) / len2, 0, 1) : 0;
                        double ex = x - (ax + t * dx), ey = y - (ay + t * dy);
                        float d = (float)Math.Sqrt(ex * ex + ey * ey);
                        if (d < have) depth[idx] = d;
                    }
            }
        }
        foreach (var (i, d) in depth)
        {
            var (x, y) = grid.At(i / size, i % size);
            Offer(b, i, index, d, offsetAt(x, y), false);
        }
    }

    /// <summary>An area's groom direction: its long axis (principal axis of the outline's points).</summary>
    public static float AxisAngle(double[] ring)
    {
        int n = ring.Length / 2;
        double mx = 0, my = 0;
        for (int i = 0; i < n; i++) { mx += ring[i * 2]; my += ring[i * 2 + 1]; }
        mx /= n; my /= n;
        double sxx = 0, syy = 0, sxy = 0;
        for (int i = 0; i < n; i++)
        {
            double x = ring[i * 2] - mx, y = ring[i * 2 + 1] - my;
            sxx += x * x; syy += y * y; sxy += x * y;
        }
        return (float)(0.5 * Math.Atan2(2 * sxy, sxx - syy));
    }

    /// <summary>
    /// Rasterises every slope touching <paramref name="tile"/>; null when none covers a vertex of it.
    /// With the tile's heights, each record gets its altitude range, sun exposure and steepness.
    /// </summary>
    public static PisteTile? BuildTile(TileId tile, IReadOnlyList<Slope> slopes, IReadOnlyList<int> touching, out int dropped,
        ChunkGrid? heights = null) =>
        BuildTile(tile, new Lv95PisteGrid(tile), slopes, touching, out dropped,
            heights != null && heights.Stride == 1 ? owner => Terrain(owner, heights) : null);

    /// <summary>
    /// Rasterises every slope touching a grid (an LV95 tile's, a leaf's); null when none covers a vertex of it.
    /// <paramref name="terrain"/>: per slope (by index) its altitude range, sun exposure and steepness, from the vertices
    /// each one won (the owner per vertex: slope index + 1, 0 none).
    /// </summary>
    public static PisteTile? BuildTile(TileId id, IPisteGrid grid, IReadOnlyList<Slope> slopes, IReadOnlyList<int> touching, out int dropped,
        Func<int[], Dictionary<int, (float, float, float, float)>>? terrain)
    {
        dropped = 0;
        var b = new TileBuf(grid.Size);
        foreach (int s in touching)
        {
            var slope = slopes[s];
            if (slope.IsArea) RasteriseArea(grid, b, s, slope, AxisAngle(slope.Rings![0]));
            else RasteriseLine(grid, b, s, slope);
        }
        // the slopes that won at least one vertex, in a stable order (by id), at most 255
        var used = new Dictionary<int, int>();
        for (int i = 0; i < b.Slope.Length; i++)
            if (b.Slope[i] != 0) used[b.Slope[i] - 1] = used.GetValueOrDefault(b.Slope[i] - 1) + 1;
        if (used.Count == 0) return null;
        var order = used.Keys.OrderByDescending(k => used[k]).Take(PisteFormat.MaxRecords).OrderBy(k => slopes[k].Id).ThenBy(k => k).ToList();
        dropped = used.Count - order.Count;
        var stats = terrain?.Invoke(b.Slope);
        var local = new Dictionary<int, byte>();
        var records = new List<PisteRecord>(order.Count);
        foreach (int k in order)
        {
            var s = slopes[k];
            var path = s.IsArea ? s.Rings![0] : s.Line!;
            local[k] = (byte)(records.Count + 1);
            var t = stats != null && stats.TryGetValue(k, out var tv) ? tv : (2000f, 2000f, 0.5f, 15f);
            records.Add(new PisteRecord(s.Id, s.Type, s.Difficulty, s.Grooming, s.IsArea, s.WidthM, s.Name, s.Ref, grid.RecordPath(path),
                t.Item1, t.Item2, t.Item3, t.Item4));
        }
        var slot = new byte[b.Slope.Length];
        var aux = new ushort[b.Slope.Length];
        for (int i = 0; i < slot.Length; i++)
        {
            if (b.Slope[i] == 0 || !local.TryGetValue(b.Slope[i] - 1, out byte l)) continue;
            slot[i] = l;
            aux[i] = PisteFormat.PackAux(Math.Min(1f, b.Inside[i] / PisteFormat.EdgeRampM), b.Offset[i]);
        }
        return new PisteTile(id, records, slot, aux);
    }

    /// <summary>Per slope: altitude 10th and 90th percentiles, sun exposure and mean steepness, from every 4th vertex it owns.</summary>
    private static Dictionary<int, (float, float, float, float)> Terrain(int[] owner, ChunkGrid g)
    {
        int size = PisteFormat.Size;
        var alts = new Dictionary<int, List<float>>();
        var sums = new Dictionary<int, (double Sun, double Steep, int N)>();
        for (int row = 1; row < size - 1; row += 4)
            for (int col = 1; col < size - 1; col += 4)
            {
                int s = owner[row * size + col] - 1;
                if (s < 0) continue;
                if (!alts.TryGetValue(s, out var list)) alts[s] = list = new List<float>();
                list.Add((float)g.HeightMetersAt(col, row));
                // gradient: east is +col, north is -row; 1 m spacing
                double ge = (g.HeightMetersAt(col + 1, row) - g.HeightMetersAt(col - 1, row)) / 2;
                double gn = (g.HeightMetersAt(col, row - 1) - g.HeightMetersAt(col, row + 1)) / 2;
                double norm = Math.Sqrt(1 + ge * ge + gn * gn);
                // higher to the north = the ground faces south, toward the sun
                var have = sums.GetValueOrDefault(s);
                sums[s] = (have.Sun + gn / norm, have.Steep + Math.Atan(Math.Sqrt(ge * ge + gn * gn)) * 180 / Math.PI, have.N + 1);
            }
        return Summarise(alts, sums);
    }

    /// <summary>The terrain numbers per slope from its sampled altitudes and gradients (sun: the north component of the slope's normal).</summary>
    public static Dictionary<int, (float, float, float, float)> Summarise(Dictionary<int, List<float>> alts, Dictionary<int, (double Sun, double Steep, int N)> sums)
    {
        var result = new Dictionary<int, (float, float, float, float)>();
        foreach (var (s, list) in alts)
        {
            list.Sort();
            var (sun, steep, n) = sums[s];
            result[s] = (list[(int)(list.Count * 0.1)], list[Math.Min(list.Count - 1, (int)(list.Count * 0.9))],
                (float)Math.Clamp(0.5 + sun / n, 0, 1), (float)(steep / n));
        }
        return result;
    }

    // ---- the stage ---------------------------------------------------------------------------

    /// <summary>A latitude and longitude box round the region's LV95 km cells, 3 km wider, so slopes and lifts crossing its edge come whole.</summary>
    public static (double Lat0, double Lat1, double Lon0, double Lon1) LatLonBox(IReadOnlySet<TileId> region)
    {
        double minE = region.Min(t => t.MinE) - 3000, maxE = region.Max(t => t.MinE) + 4000;
        double minN = region.Min(t => t.MinN) - 3000, maxN = region.Max(t => t.MaxN) + 3000;
        var (la0, lo0) = GeoInput.ToLatLon(minE, minN);
        var (la1, lo1) = GeoInput.ToLatLon(maxE, maxN);
        var (la2, lo2) = GeoInput.ToLatLon(minE, maxN);
        var (la3, lo3) = GeoInput.ToLatLon(maxE, minN);
        return (Math.Min(Math.Min(la0, la1), Math.Min(la2, la3)), Math.Max(Math.Max(la0, la1), Math.Max(la2, la3)),
                Math.Min(Math.Min(lo0, lo1), Math.Min(lo2, lo3)), Math.Max(Math.Max(lo0, lo1), Math.Max(lo2, lo3)));
    }

    public static int Run(string osmPbf, string outDir, IReadOnlySet<TileId> region, int jobs)
    {
        var clock = Stopwatch.StartNew();
        if (region.Count == 0) { Console.Error.WriteLine("pistes: no manifest tiles (--tiles-file or <out>/manifest.json)"); return 2; }
        var box = LatLonBox(region);
        var geo = GeoInput.Over(outDir);
        var slopes = Load(osmPbf, jobs, box, geo);
        Console.WriteLine($"Pistes: {slopes.Count} slopes read from {Path.GetFileName(osmPbf)} in {clock.Elapsed.TotalSeconds:F1}s");

        // the lifts' OSM details beside them (#915): the game matches them to the TLM lines
        var lifts = LoadAerialways(osmPbf, jobs, box, geo);
        File.WriteAllText(Path.Combine(outDir, RopewayInfoIndex.FileName), new RopewayInfoIndex { Ropeways = lifts }.ToJson());
        Console.WriteLine($"Pistes: {lifts.Count} aerialways written to {RopewayInfoIndex.FileName}");

        var byTile = new Dictionary<TileId, List<int>>();
        for (int s = 0; s < slopes.Count; s++)
        {
            var (e0, n0, e1, n1) = Bounds(slopes[s]);
            for (int te = (int)Math.Floor(e0 / 1000); te <= (int)Math.Floor(e1 / 1000); te++)
                for (int tn = (int)Math.Floor(n0 / 1000); tn <= (int)Math.Floor(n1 / 1000); tn++)
                {
                    var id = new TileId(te, tn);
                    if (!region.Contains(id)) continue;
                    if (!byTile.TryGetValue(id, out var list)) byTile[id] = list = new List<int>();
                    list.Add(s);
                }
        }

        Directory.CreateDirectory(outDir);
        var written = new HashSet<TileId>();
        long bytes = 0, vertices = 0;
        int dropped = 0;
        var areaByDiff = new Dictionary<PisteDifficulty, long>();
        Parallel.ForEach(byTile, new ParallelOptions { MaxDegreeOfParallelism = jobs }, kv =>
        {
            ChunkGrid? heights = null;
            string terr = Path.Combine(outDir, ChunkFormat.ChunkFileName(kv.Key));
            if (File.Exists(terr)) { using var fs = File.OpenRead(terr); heights = ChunkCodec.Decode(fs); }
            var tile = BuildTile(kv.Key, slopes, kv.Value, out int drop, heights);
            if (tile == null) return;
            using var ms = new MemoryStream();
            PisteFormat.Encode(tile, ms);
            File.WriteAllBytes(Path.Combine(outDir, PisteFormat.FileName(kv.Key)), ms.ToArray());
            var count = new long[8];
            foreach (byte s in tile.Slot) if (s != 0) count[(int)tile.Records[s - 1].Difficulty]++;
            lock (written)
            {
                written.Add(kv.Key);
                bytes += ms.Length;
                dropped += drop;
                for (int d = 0; d < 8; d++) { vertices += count[d]; areaByDiff[(PisteDifficulty)d] = areaByDiff.GetValueOrDefault((PisteDifficulty)d) + count[d]; }
            }
        });
        int stale = 0;
        foreach (var tile in region)
        {
            if (written.Contains(tile)) continue;
            string path = Path.Combine(outDir, PisteFormat.FileName(tile));
            if (File.Exists(path)) { File.Delete(path); stale++; }
        }

        var report = new StringBuilder();
        report.AppendLine($"# pistes report: {region.Count} manifest tiles, osm={osmPbf}");
        report.AppendLine($"slopes read (lat/lon box round the region): {slopes.Count}");
        foreach (var g in slopes.GroupBy(s => s.Type).OrderBy(g => g.Key))
            report.AppendLine($"  {g.Key,-12} {g.Count(),6} ({g.Count(s => s.IsArea)} areas)");
        report.AppendLine("slope ground in the region by difficulty (ha):");
        foreach (var (d, v) in areaByDiff.Where(p => p.Value > 0).OrderBy(p => p.Key))
            report.AppendLine($"  {d,-12} {v / 10000.0,8:F1}");
        if (dropped > 0) report.AppendLine($"WARNING: {dropped} slopes dropped over the {PisteFormat.MaxRecords} per tile limit");
        string summary = $"{written.Count} of {region.Count} tiles with slopes, {vertices / 10000.0:F0} ha, {bytes / 1048576.0:F1} MB, {stale} stale files removed, {clock.Elapsed.TotalSeconds:F0}s";
        report.AppendLine(summary);
        File.WriteAllText(Path.Combine(outDir, "pistes_report.txt"), report.ToString());
        Console.WriteLine("Pistes: " + summary);
        return 0;
    }

    // ---- self-check --------------------------------------------------------------------------

    /// <summary>--pistes-check: tags, widths, a line and an area rasterised, overlaps, codec round trip; 1 on failure.</summary>
    public static int SelfCheck()
    {
        var fails = new List<string>();
        void Check(bool ok, string what) { if (!ok) fails.Add(what); }

        Check(TypeOf("downhill") == PisteType.Downhill && TypeOf("hike;nordic") == PisteType.Nordic && TypeOf("skitour") == null && TypeOf(null) == null, "tags: piste:type");
        Check(DifficultyOf("advanced") == PisteDifficulty.Advanced && DifficultyOf("x") == PisteDifficulty.Unknown, "tags: difficulty");
        Check(GroomingOf("classic;skating") == PisteGrooming.Skating && GroomingOf("mogul") == PisteGrooming.Mogul && GroomingOf("classic") == PisteGrooming.Classic, "tags: grooming");
        Check(ParseWidth("35") == 35 && ParseWidth("12 m") == 12 && ParseWidth("wide") == null && ParseWidth("0.5") == null, "tags: width");
        Check(DefaultWidth(PisteType.Downhill, PisteDifficulty.Easy) == 40 && DefaultWidth(PisteType.Downhill, PisteDifficulty.Advanced) == 25 && DefaultWidth(PisteType.Sled, PisteDifficulty.Easy) == 4, "widths");

        var tile = new TileId(2580, 1100);
        double e0 = tile.MinE, n0 = tile.MinN;
        // a 30 m red line running east along N 500 from E 100 to E 900, a black one crossing it north-south at E 500,
        // and a blue area square E 600..800, N 100..300
        var slopes = new List<Slope>
        {
            new(1, PisteType.Downhill, PisteDifficulty.Intermediate, PisteGrooming.Classic, 30, "Mont-Fort", "12", [e0 + 100, n0 + 500, e0 + 900, n0 + 500], null),
            new(2, PisteType.Downhill, PisteDifficulty.Advanced, PisteGrooming.Mogul, 20, "", "", [e0 + 500, n0 + 900, e0 + 500, n0 + 100], null),
            new(3UL | 1UL << 63, PisteType.Downhill, PisteDifficulty.Easy, PisteGrooming.Unknown, 40, "", "", null,
                [[e0 + 600, n0 + 100, e0 + 800, n0 + 100, e0 + 800, n0 + 300, e0 + 600, n0 + 300]]),
        };
        var built = BuildTile(tile, slopes, [0, 1, 2], out int dropped);
        Check(built != null && built.Records.Count == 3 && dropped == 0, "raster: three slopes kept");
        if (built != null)
        {
            var red = built.At(e0 + 300, n0 + 505);
            Check(red?.Id == 1 && red.Name == "Mont-Fort", "raster: inside the red line");
            Check(built.At(e0 + 300, n0 + 520) == null, "raster: outside the red line (20 m off a 30 m slope)");
            Check(built.At(e0 + 50, n0 + 500) == null, "raster: past the line's end");
            int mid = built.IndexAt(e0 + 300, n0 + 500), edge = built.IndexAt(e0 + 300, n0 + 514);
            Check(PisteFormat.MaskOf(built.Aux[mid]) > 0.99f && PisteFormat.MaskOf(built.Aux[edge]) is > 0.2f and < 0.5f, "raster: edge mask ramps");
            // the east-going line: north of it is +across; 2 m further north is 2 m further on in phase
            float p0 = PisteFormat.PhaseOf(built.Aux[mid]), p1 = PisteFormat.PhaseOf(built.Aux[built.IndexAt(e0 + 300, n0 + 502)]);
            float pe = PisteFormat.PhaseOf(built.Aux[built.IndexAt(e0 + 360, n0 + 500)]);
            Check((p0 < 0.2f || p0 > 39.8f) && Math.Abs(p1 - 2f) < 0.2f && (pe < 0.2f || pe > 39.8f), $"raster: groom phase across the run ({p0}, {p1}, along it {pe})");
            int black = built.IndexAt(e0 + 500, n0 + 300);
            // the south-going line: east of it is +across (x·-dy with dy < 0)
            Check(Math.Abs(PisteFormat.PhaseOf(built.Aux[built.IndexAt(e0 + 502, n0 + 300)]) - 2f) < 0.2f, "raster: groom phase on the north-south line");
            Check(built.At(e0 + 500, n0 + 300)?.Id == 2, "raster: the black line");
            Check(built.At(e0 + 700, n0 + 200)?.Id == (3UL | 1UL << 63), "raster: inside the area");
            Check(built.At(e0 + 700, n0 + 310) == null, "raster: outside the area");
            int areaEdge = built.IndexAt(e0 + 700, n0 + 101);
            Check(PisteFormat.MaskOf(built.Aux[areaEdge]) is > 0.2f and < 0.5f, "raster: area edge mask");
            Check(built.Records[0].Groomed && !built.Records[1].Groomed && built.Records[2].Groomed, "records: groomed");

            using var ms = new MemoryStream();
            PisteFormat.Encode(built, ms);
            ms.Position = 0;
            var back = PisteFormat.Decode(ms);
            Check(back.Id == tile && back.Records.Count == 3 && back.Records[0].Name == "Mont-Fort" && back.Records[0].Ref == "12"
                  && back.Records[2].IsArea && back.Records[2].Path.Length == 8 && back.Slot.AsSpan().SequenceEqual(built.Slot)
                  && back.Aux.AsSpan().SequenceEqual(built.Aux), "codec: round trip");
            Check(ms.Length < 100_000, $"codec: {ms.Length} bytes for three slopes");
        }
        Check(BuildTile(new TileId(2590, 1100), slopes, [0], out _) == null, "raster: a tile the slope does not reach");
        // a face falling 1 m per metre southward (45 degrees, facing south): 2500 m at the north edge
        var hs = new ushort[PisteFormat.Size * PisteFormat.Size];
        for (int row = 0; row < PisteFormat.Size; row++)
            for (int col = 0; col < PisteFormat.Size; col++)
                hs[row * PisteFormat.Size + col] = (ushort)Math.Round((2500 - row) / ChunkFormat.HeightScale);
        var face = BuildTile(tile, slopes, [0], out _, new ChunkGrid(tile, hs, 1500, 2500));
        var fr = face?.Records[0];
        Check(fr != null && fr.AltLow < fr.AltHigh && Math.Abs(fr.AltLow - 2000) < 20 && Math.Abs(fr.AltHigh - 2000) < 20 && fr.Sun > 0.95f && Math.Abs(fr.SteepDeg - 45) < 1,
            $"terrain: alt {fr?.AltLow}-{fr?.AltHigh}, sun {fr?.Sun}, steep {fr?.SteepDeg}");
        Check(Math.Abs(AxisAngle([0, 0, 100, 0, 100, 10, 0, 10])) < 0.01f, "area axis");
        Check(ParseMinutes("6") == 6 && ParseMinutes("6.5 min") == 6.5f && ParseMinutes("00:12") == 12 && ParseMinutes("fast") == 0, "aerialway duration");
        var lifts = new RopewayInfoIndex { Ropeways = [new RopewayInfo(100, 100, 900, 600, "chair_lift", 7, 4, true, "Mont-Fort")] };
        var liftsBack = RopewayInfoIndex.FromJson(lifts.ToJson());
        Check(!lifts.ToJson().Contains("pylons") && RopewayInfoIndex.FromJson("{\"ropeways\":[{\"e0\":1,\"n0\":2,\"e1\":3,\"n1\":4,\"type\":\"gondola\",\"minutes\":0,\"seats\":8,\"name\":\"\"}]}").Ropeways[0] is { Capacity: null, Closed0: null, Seats: 8 },
            "a ropeways.json from before #3383 is read, and nothing new is written when nothing is known");
        var nodes = new Dictionary<long, (double Lat, double Lon)> { [1] = (0, 0), [2] = (0, 100), [3] = (0, 500), [4] = (0, 1000) };
        var way = new PbfReader.Way(9, [1, 2, 3, 4], new() { ["aerialway"] = "chair_lift", ["aerialway:bubble"] = "yes", ["aerialway:capacity"] = "2400", ["access"] = "no" });
        var tagged = Aerialway(way, nodes, new Dictionary<long, string> { [1] = "station", [2] = "pylon", [3] = "station", [4] = "station" }, (lat, lon) => (lon, lat));
        Check(tagged is { Bubble: true, Heating: null, Capacity: 2400, Access: "private", Pylons: [100f], Stations: [500f] }, "aerialway tags, pylons and mid-stations");
        Check(liftsBack.Match(905, 590, 110, 95)?.Name == "Mont-Fort" && liftsBack.Match(100, 100, 500, 500) == null, "aerialway match, either way round");

        foreach (var f in fails) Console.Error.WriteLine("FAIL " + f);
        Console.WriteLine(fails.Count == 0 ? "pistes-check: OK" : $"pistes-check: {fails.Count} failures");
        return fails.Count == 0 ? 0 : 1;
    }
}
