namespace UnitSport.Tools.RoadGen.Design.Osm;

using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Rewrite;

/// <summary>How an OSM area is imported (#2090).</summary>
public sealed record OsmImportOptions
{
    /// <summary>The box to import, WGS84 degrees; null = the data's own bounds, else everything the roads cover (nothing clipped).</summary>
    public (double South, double West, double North, double East)? Box { get; init; }
    /// <summary>Footways, paths, cycleways, tracks and pedestrian streets as <c>1m Weg</c> / <c>2m Weg</c>; off: skipped with a count.</summary>
    public bool Paths { get; init; }
    /// <summary><c>building=*</c> outlines as box buildings.</summary>
    public bool Buildings { get; init; } = true;
    /// <summary>Tram and rail tracks.</summary>
    public bool Tracks { get; init; } = true;
    public string Name { get; init; } = "osm";
    /// <summary>The fake LV95 area's south-west corner (outside Switzerland, on a km corner).</summary>
    public DesignPoint FakeOrigin { get; init; } = new(2910000, 1320000);
    /// <summary>Metres of area kept round the box.</summary>
    public double Margin { get; init; } = 40;
}

/// <summary>An import's design and its report: what was mapped, skipped or guessed (warnings), then the validator's own findings.</summary>
public sealed class OsmImportResult
{
    public required RoadDesign Design { get; init; }
    public required List<DesignError> Warnings { get; init; }
    /// <summary>The report's numbers by key (<c>roads</c>, <c>skip.highway=footway</c>, <c>guess.sidewalk=separate</c>, ...).</summary>
    public required SortedDictionary<string, int> Counts { get; init; }
    public bool Ok => Warnings.All(w => w.Severity == DesignSeverity.Warning);
}

/// <summary>
/// An OpenStreetMap area into a <see cref="RoadDesign"/> (#2090, phase 5 of #2066): the roads with their TLM class
/// (<see cref="OsmClasses"/>) and OSM profile, cut to the box, joined end to end where their road-level tags agree (tag changes
/// along a road become stretches) and split at the junction nodes they share; dual carriageways, roundabout rings, trams in the
/// street; signal nodes snapped to their junction, crossings, tram stops, box buildings, the canton zones inside Switzerland; and
/// the ODbL attribution in <see cref="RoadDesign.Source"/>. Latitude and longitude become metres in LV95 inside Switzerland (the
/// real km lattice kept) and on a local tangent plane elsewhere; the design lies in its fake area on flat ground. Pure: no files,
/// no reflection, the same in WebAssembly. docs/notes/tools/osm-design-import.md.
/// </summary>
public static class OsmImporter
{
    /// <summary>A signal node this far along its road from a junction node is that junction's (as the OSM overlay snaps them).</summary>
    public const double SignalSnap = 30;
    /// <summary>Lit junction nodes this close along a road are one junction (a divided road's two carriageways).</summary>
    public const double SignalCluster = 40;
    /// <summary>Junction nodes closer than this along a road are one node.</summary>
    public const double NodeMerge = 1.0;

    public static OsmImportResult Import(string osmText, OsmImportOptions? options = null) => Import(OsmData.Parse(osmText), options);

    public static OsmImportResult Import(OsmData data, OsmImportOptions? options = null) => new Run(data, options ?? new()).Go();

    // ---- the pieces of roads and tracks

    /// <summary>A point of a piece: its WGS84 position, node id (0 for a cut at the box edge), local metres, and the part its next segment belongs to.</summary>
    private sealed class Pt
    {
        public double Lat, Lon, X, Y;
        public long Id;
        public int Part;
        public Pt Copy() => (Pt)MemberwiseClone();
    }

    /// <summary>A way's stretch of a piece: the way, and whether the piece runs against its (traffic-oriented) drawing.</summary>
    private sealed record Part(Line Line, bool Reversed);

    /// <summary>A way taken: its class or track kind, its nodes in traffic direction for a one-way, its one-way value.</summary>
    private sealed record Line(OsmWay Way, long[] Nodes, TlmClass? Class, DesignRoadKind Kind, string? OneWay, bool OsmReversed, bool Ring)
    {
        public bool IsRoad => Kind == DesignRoadKind.Road;
        public bool IsOneWay => OneWay == "yes";
        public string Highway => Way.Tag("highway") ?? "";
        /// <summary>
        /// What two ways must share to be one design road (the rest goes in stretches): the highway (which gives importance and
        /// owner), one-way and ring; not the class, which lanes and width size per way: a widening for a pocket stays one road.
        /// </summary>
        public string Key => IsRoad ? $"{Highway}|{Way.Tag("motorroad") == "yes"}|{Class!.Value.Importance}|{OneWay}|{Ring}" : $"{Kind}|{Way.Tag("railway")}|{Way.Tag("gauge")}";
    }

    private sealed class Piece
    {
        public List<Pt> Pts = [];
        public List<Part> Parts = [];
        public bool Gone;
        public string Id = "";
        public Line First => Parts[0].Line;
        public bool IsRoad => First.IsRoad;
        public long Start => Pts[0].Id;
        public long End => Pts[^1].Id;
        public double Length;
        public string? ClassOverride;
        public bool Divided, OnStreet;
        /// <summary>A divided carriageway's centre-line distance to the carriageway beside it (the median of the samples that found it), 0 when unknown.</summary>
        public double PartnerGap;
        public double[] Along = [];
        public bool[] TramOn = [];
    }

    private sealed class Run(OsmData data, OsmImportOptions o)
    {
        private readonly SortedDictionary<string, int> _counts = new(StringComparer.Ordinal);
        private readonly List<DesignError> _warnings = [];
        private (double S, double W, double N, double E) _box;
        private Func<double, double, (double X, double Y)> _world = null!;
        private (double X, double Y) _offset;
        private bool _lv95;
        private int _tilesE, _tilesN;
        private readonly List<Piece> _roads = [], _tracks = [];

        private void Count(string key, int n = 1) => _counts[key] = _counts.GetValueOrDefault(key) + n;
        private void Warn(string id, string path, string message) => _warnings.Add(new DesignError(DesignSeverity.Warning, id, path, message));

        public OsmImportResult Go()
        {
            Frame();
            var lines = Select();
            foreach (var group in new[] { lines.Where(l => l.IsRoad).ToList(), lines.Where(l => !l.IsRoad).ToList() })
            {
                var pieces = Cut(group);
                Join(pieces);
                foreach (var p in pieces.Where(p => !p.Gone)) Project(p);
                Contract(pieces);
                (group.FirstOrDefault()?.IsRoad ?? true ? _roads : _tracks).AddRange(pieces.Where(p => !p.Gone));
            }
            var grid = new Grid(_roads);
            Ramps();
            Dual(grid);
            Trams();
            Ids();
            var design = new RoadDesign
            {
                Name = o.Name,
                Label = "OSM",
                Ids = new DesignIds { UuidPrefix = "osm" },
                Area = new DesignArea { Origin = o.FakeOrigin, TilesE = _tilesE, TilesN = _tilesN, Ground = 500 },
            };
            design.Roads.AddRange(_roads.Select(Road));
            design.Roads.AddRange(_tracks.Select(Track));
            Signals(design);
            Crossings(design);
            TramStops(design);
            if (o.Buildings) Buildings(design, grid);
            Zones(design);
            Levels(grid);
            design.Source = Source();
            Report(design);
            var all = new List<DesignError>(_warnings);
            all.AddRange(DesignValidator.Validate(design));
            return new OsmImportResult { Design = design, Warnings = all, Counts = _counts };
        }

        // ---- the frame: the box, the projection, the area

        private void Frame()
        {
            if (o.Box is { } b) _box = b;
            else if (data.Bounds is { } db) _box = db;
            else
            {
                var used = data.Ways.Where(w => w.Tags.ContainsKey("highway") || w.Tags.ContainsKey("railway"))
                    .SelectMany(w => w.Nodes).Where(data.Nodes.ContainsKey).Select(id => data.Nodes[id]).ToList();
                if (used.Count == 0) throw new DesignException([new DesignError(DesignSeverity.Error, "", "import", "no roads in the OSM data")]);
                _box = (used.Min(n => n.Lat), used.Min(n => n.Lon), used.Max(n => n.Lat), used.Max(n => n.Lon));
            }
            if (!(_box.S < _box.N && _box.W < _box.E))
                throw new DesignException([new DesignError(DesignSeverity.Error, "", "import.box", "the box needs south < north and west < east")]);
            double cLat = (_box.S + _box.N) / 2, cLon = (_box.W + _box.E) / 2;
            var (ce, cn) = SwissGeodesy.ToLv95(cLat, cLon);
            _lv95 = ce >= DesignValidator.SwissMinE * 1000.0 && ce <= DesignValidator.SwissMaxE * 1000.0
                && cn >= DesignValidator.SwissMinN * 1000.0 && cn <= DesignValidator.SwissMaxN * 1000.0;
            if (_lv95) _world = (lat, lon) => SwissGeodesy.ToLv95(lat, lon);
            else
            {
                var enu = new EnuFrame(new Geodetic(cLat, cLon, 0));
                _world = (lat, lon) =>
                {
                    var (x, _, z) = enu.ToLocal(Ellipsoid.Wgs84.ToEcef(lat * Math.PI / 180, lon * Math.PI / 180, 0));
                    return (x, -z);
                };
            }
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            for (int i = 0; i <= 4; i++)
                foreach (var (lat, lon) in new[] { (_box.S + (_box.N - _box.S) * i / 4, _box.W), (_box.S + (_box.N - _box.S) * i / 4, _box.E), (_box.S, _box.W + (_box.E - _box.W) * i / 4), (_box.N, _box.W + (_box.E - _box.W) * i / 4) })
                {
                    var (x, y) = _world(lat, lon);
                    (minX, minY, maxX, maxY) = (Math.Min(minX, x), Math.Min(minY, y), Math.Max(maxX, x), Math.Max(maxY, y));
                }
            double m = o.Margin;
            if (_lv95)
            {
                // the real km lattice: the design's tiles are the real ones, their seams where the game's are
                int e0 = (int)Math.Floor((minX - m) / 1000), e1 = (int)Math.Floor((maxX + m) / 1000);
                int n0 = (int)Math.Floor((minY - m) / 1000), n1 = (int)Math.Floor((maxY + m) / 1000);
                (_tilesE, _tilesN) = (e1 - e0 + 1, n1 - n0 + 1);
                _offset = (e0 * 1000.0, n0 * 1000.0);
            }
            else
            {
                _tilesE = Math.Max(1, (int)Math.Ceiling((maxX - minX + 2 * m) / 1000));
                _tilesN = Math.Max(1, (int)Math.Ceiling((maxY - minY + 2 * m) / 1000));
                _offset = ((minX + maxX) / 2 - _tilesE * 500.0, (minY + maxY) / 2 - _tilesN * 500.0);
            }
            if (_tilesE > 16 || _tilesN > 16)
                throw new DesignException([new DesignError(DesignSeverity.Error, "", "import.box", $"the box is {_tilesE} x {_tilesN} km tiles: import at most 16 km a side")]);
        }

        private (double X, double Y) Local(double lat, double lon)
        {
            var (x, y) = _world(lat, lon);
            return (Math.Round(x - _offset.X, 2), Math.Round(y - _offset.Y, 2));
        }

        private bool InBox(OsmNode n) => n.Lat >= _box.S && n.Lat <= _box.N && n.Lon >= _box.W && n.Lon <= _box.E;

        private bool Touches(OsmWay w) => w.Nodes.Any(id => data.Nodes.TryGetValue(id, out var n) && InBox(n));

        // ---- which ways

        private List<Line> Select()
        {
            var lines = new List<Line>();
            foreach (var w in data.Ways)
            {
                if (w.Tags.ContainsKey("highway"))
                {
                    if (!Touches(w)) continue;
                    if (OsmClasses.SkipReason(w, o.Paths) is { } reason) { Count("skip." + reason); continue; }
                    var cls = OsmClasses.Of(w)!.Value;
                    string? h = w.Tag("highway");
                    bool ring = w.Tag("junction") is "roundabout" or "circular";
                    string? tag = w.Tag("oneway");
                    bool reversed = tag == "-1";
                    string? oneWay = tag switch
                    {
                        "yes" or "true" or "1" or "-1" => "yes",
                        "no" or "false" or "0" => "no",
                        "reversible" or "alternating" => "reversible",
                        _ => ring || h is "motorway" ? "yes" : null,
                    };
                    if (oneWay == "yes" && tag is null) Count("implied.oneway");
                    var nodes = reversed ? w.Nodes.Reverse().ToArray() : w.Nodes;
                    lines.Add(new Line(w, nodes, cls, DesignRoadKind.Road, oneWay, reversed, ring));
                    Count("roads.ways");
                }
                else if (o.Tracks && w.Tag("railway") is "tram" or "rail" or "light_rail" or "narrow_gauge")
                {
                    if (!Touches(w)) continue;
                    if (w.Tag("tunnel") is { } t && t != "no") { Count("skip.a track in a tunnel"); continue; }
                    if (w.Tag("railway") != "tram" && w.Tag("service") is { } s) { Count($"skip.railway service={s}"); continue; }
                    var kind = w.Tag("railway") is "tram" ? DesignRoadKind.Tram : DesignRoadKind.Rail;
                    lines.Add(new Line(w, w.Nodes, null, kind, null, false, false));
                    Count(kind == DesignRoadKind.Tram ? "tracks.tram ways" : "tracks.rail ways");
                }
            }
            return lines;
        }

        // ---- cut at shared nodes and at the box

        private List<Piece> Cut(List<Line> lines)
        {
            var usage = new Dictionary<long, int>();
            var runs = new List<(Line Line, List<long> Ids)>();
            foreach (var l in lines)
            {
                // the nodes the data has, consecutive repeats dropped; a missing node breaks the way
                var run = new List<long>();
                foreach (long id in l.Nodes)
                {
                    if (!data.Nodes.ContainsKey(id)) { Flush(); continue; }
                    if (run.Count > 0 && run[^1] == id) continue;
                    run.Add(id);
                }
                Flush();

                void Flush()
                {
                    if (run.Count >= 2) runs.Add((l, run));
                    run = [];
                }
            }
            foreach (var (_, ids) in runs)
                foreach (long id in ids) usage[id] = usage.GetValueOrDefault(id) + 1;

            var pieces = new List<Piece>();
            int splits = 0, clipped = 0;
            foreach (var (line, ids) in runs)
            {
                int from = 0;
                for (int i = 1; i < ids.Count; i++)
                {
                    if (i < ids.Count - 1 && usage[ids[i]] < 2) continue;
                    if (i < ids.Count - 1) splits++;
                    var sub = ids.GetRange(from, i - from + 1);
                    var clippedRuns = Clip(sub);
                    if (clippedRuns.Count != 1 || clippedRuns[0].Count != sub.Count || clippedRuns[0].Any(x => x.Id == 0)) clipped++;
                    foreach (var pts in clippedRuns)
                    {
                        var p = new Piece();
                        p.Parts.Add(new Part(line, false));
                        p.Pts = pts;
                        pieces.Add(p);
                    }
                    from = i;
                }
            }
            Count(lines.FirstOrDefault()?.IsRoad ?? true ? "roads.split at junctions" : "tracks.split", splits);
            Count(lines.FirstOrDefault()?.IsRoad ?? true ? "roads.cut at the box" : "tracks.cut at the box", clipped);
            return pieces;
        }

        /// <summary>A run of nodes cut to the box (Liang-Barsky in latitude and longitude): the runs inside it, a cut point where it crosses the edge.</summary>
        private List<List<Pt>> Clip(List<long> ids)
        {
            var result = new List<List<Pt>>();
            List<Pt>? cur = null;
            for (int i = 1; i < ids.Count; i++)
            {
                var a = data.Nodes[ids[i - 1]];
                var b = data.Nodes[ids[i]];
                if (Inside(a.Lon, a.Lat, b.Lon, b.Lat) is not { } t) { Close(); continue; }
                if (cur is null)
                {
                    cur = [];
                    result.Add(cur);
                    cur.Add(t.T0 <= 0 ? P(a) : Lerp(a, b, t.T0));
                }
                if (t.T1 >= 1) cur.Add(P(b));
                else { cur.Add(Lerp(a, b, t.T1)); Close(); }
            }
            result.RemoveAll(r => r.Count < 2);
            return result;

            void Close() => cur = null;
            static Pt P(OsmNode n) => new() { Lat = n.Lat, Lon = n.Lon, Id = n.Id };
            static Pt Lerp(OsmNode a, OsmNode b, double t) => new() { Lat = a.Lat + (b.Lat - a.Lat) * t, Lon = a.Lon + (b.Lon - a.Lon) * t };
        }

        private (double T0, double T1)? Inside(double x0, double y0, double x1, double y1)
        {
            double t0 = 0, t1 = 1, dx = x1 - x0, dy = y1 - y0;
            foreach (var (p, q) in new[] { (-dx, x0 - _box.W), (dx, _box.E - x0), (-dy, y0 - _box.S), (dy, _box.N - y0) })
            {
                if (p == 0) { if (q < 0) return null; continue; }
                double r = q / p;
                if (p < 0) { if (r > t1) return null; if (r > t0) t0 = r; }
                else { if (r < t0) return null; if (r < t1) t1 = r; }
            }
            return t1 - t0 > 1e-12 ? (t0, t1) : null;
        }

        // ---- join end to end

        private void Join(List<Piece> pieces)
        {
            int joins = 0;
            bool again = true;
            while (again)
            {
                again = false;
                var ends = new Dictionary<long, List<(Piece P, bool AtStart)>>();
                foreach (var p in pieces.Where(p => !p.Gone))
                {
                    if (p.Start != 0) Add(p.Start, (p, true));
                    if (p.End != 0) Add(p.End, (p, false));
                }
                foreach (var (node, list) in ends)
                {
                    if (list.Count != 2 || list[0].P == list[1].P || list[0].P.Gone || list[1].P.Gone) continue;
                    var (a, b) = (list[0], list[1]);
                    if (a.P.First.Key != b.P.First.Key) continue;
                    bool oneWay = a.P.First.IsOneWay;
                    // a's end meets b's start, turning one round if a two-way road allows it
                    if (!a.AtStart && b.AtStart) { }
                    else if (a.AtStart && !b.AtStart) (a, b) = (b, a);
                    else if (oneWay) continue;   // two one-ways head to head: not one road
                    else if (!a.AtStart && !b.AtStart) Reverse(b.P);
                    else Reverse(a.P);
                    Append(a.P, b.P);
                    b.P.Gone = true;
                    joins++;
                    again = true;
                    break;
                }

                void Add(long id, (Piece, bool) e)
                {
                    if (!ends.TryGetValue(id, out var l)) ends[id] = l = [];
                    l.Add(e);
                }
            }
            // a loop on one node: split in the middle, so every road has two ends
            foreach (var p in pieces.Where(p => !p.Gone && p.Start != 0 && p.Start == p.End).ToList())
            {
                if (p.Pts.Count < 3) { p.Gone = true; continue; }
                int mid = p.Pts.Count / 2;
                var q = new Piece { Parts = [.. p.Parts], Pts = p.Pts.Skip(mid).Select(x => x.Copy()).ToList() };
                p.Pts = p.Pts.Take(mid + 1).ToList();
                pieces.Add(q);
                Count("roads.loops split");
            }
            Count(pieces.FirstOrDefault()?.IsRoad ?? true ? "roads.joined end to end" : "tracks.joined", joins);
        }

        private static void Reverse(Piece p)
        {
            int n = p.Pts.Count;
            var parts = p.Pts.Select(x => x.Part).ToArray();
            p.Pts.Reverse();
            for (int i = 0; i < n - 1; i++) p.Pts[i].Part = parts[n - 2 - i];
            p.Parts = p.Parts.Select(x => x with { Reversed = !x.Reversed }).ToList();
        }

        private static void Append(Piece a, Piece b)
        {
            int shift = a.Parts.Count;
            a.Parts.AddRange(b.Parts);
            a.Pts[^1].Part = b.Pts[0].Part + shift;
            for (int i = 1; i < b.Pts.Count; i++)
            {
                var q = b.Pts[i].Copy();
                q.Part += shift;
                a.Pts.Add(q);
            }
        }

        // ---- metres

        private void Project(Piece p)
        {
            foreach (var q in p.Pts) (q.X, q.Y) = Local(q.Lat, q.Lon);
            Dedupe(p);
        }

        /// <summary>No two points in a row within 5 cm (the validator's rule): an inner point goes, the ends stay.</summary>
        private static void Dedupe(Piece p)
        {
            var kept = new List<Pt> { p.Pts[0] };
            for (int i = 1; i < p.Pts.Count - 1; i++)
                if (D(kept[^1], p.Pts[i]) >= 0.05) kept.Add(p.Pts[i]);
            var end = p.Pts[^1];
            while (kept.Count > 1 && D(kept[^1], end) < 0.05) kept.RemoveAt(kept.Count - 1);   // the end wins over inner points by it
            kept.Add(end);   // (a whole piece within 5 cm keeps its two ends: Contract drops it)
            p.Pts = kept;
            p.Length = 0;
            for (int i = 1; i < p.Pts.Count; i++) p.Length += D(p.Pts[i - 1], p.Pts[i]);
        }

        /// <summary>Junction nodes a road under <see cref="NodeMerge"/> apart become one: the short road goes, its ends meet at the first node.</summary>
        private readonly Dictionary<long, long> _merged = [];
        private readonly Dictionary<long, (double X, double Y)> _nodePos = [];

        private long Root(long id)
        {
            while (_merged.TryGetValue(id, out long up)) id = up;
            return id;
        }

        private void Contract(List<Piece> pieces)
        {
            foreach (var p in pieces.Where(p => !p.Gone))
            {
                if (p.Length >= NodeMerge && p.Pts.Count >= 2) continue;
                if (p.Start != 0 && p.End != 0 && Root(p.Start) != Root(p.End)) _merged[Root(p.End)] = Root(p.Start);
                p.Gone = true;
                Count(p.IsRoad ? "roads.shorter than 1 m dropped" : "tracks.shorter than 1 m dropped");
            }
            foreach (var p in pieces.Where(p => !p.Gone))
                foreach (var q in new[] { p.Pts[0], p.Pts[^1] })
                {
                    if (q.Id == 0) continue;
                    q.Id = Root(q.Id);
                    if (_nodePos.TryGetValue(q.Id, out var at)) (q.X, q.Y) = at;
                    else _nodePos[q.Id] = (q.X, q.Y);
                }
            foreach (var p in pieces.Where(p => !p.Gone))
            {
                Dedupe(p);
                if (p.Pts.Count < 2 || p.Length < 0.05 || p.Start != 0 && p.Start == p.End && p.Pts.Count < 3) p.Gone = true;
            }
        }

        private Dictionary<long, int>? _degrees;
        private int RoadDegree(long id)
        {
            _degrees ??= _roads.SelectMany(p => new[] { p.Start, p.End }).Where(x => x != 0).GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
            return _degrees.GetValueOrDefault(Root(id));
        }

        // ---- the classes the network decides

        /// <summary>A motorway link is an <c>Einfahrt</c> where its end meets the motorway (or a link that does), else an <c>Ausfahrt</c>.</summary>
        private void Ramps()
        {
            bool IsRamp(Piece p) => p.First.Class?.Class == "Ausfahrt";
            var motorwayNodes = _roads.Where(p => p.First.Class?.Class is "Autobahn" or "Autostrasse").SelectMany(p => new[] { p.Start, p.End }).Where(x => x != 0).ToHashSet();
            var onto = new HashSet<long>(motorwayNodes);
            var ramps = _roads.Where(IsRamp).ToList();
            for (int round = 0; round < 6; round++)
                foreach (var p in ramps.Where(p => p.ClassOverride is null && onto.Contains(p.End) && !motorwayNodes.Contains(p.Start)))
                {
                    p.ClassOverride = "Einfahrt";
                    if (p.Start != 0) onto.Add(p.Start);
                }
            Count("roads.motorway links as Einfahrt", ramps.Count(p => p.ClassOverride == "Einfahrt"));
            Count("roads.motorway links as Ausfahrt", ramps.Count(p => p.ClassOverride is null));
        }

        /// <summary>
        /// Dual carriageways (TLM <c>richtungsgetrennt</c>): a one-way road (no ring, no link) with another one-way of its kind running
        /// the other way 2 to 40 m beside it over half its length. A motorway carriageway always is one.
        /// </summary>
        private void Dual(Grid grid)
        {
            foreach (var p in _roads)
            {
                var l = p.First;
                if (!l.IsOneWay || l.Ring || l.Highway.EndsWith("_link", StringComparison.Ordinal)) continue;
                if (l.Highway == "motorway") { p.Divided = true; continue; }
                int samples = 0;
                var gaps = new List<double>();
                foreach (var (x, y, hx, hy) in Samples(p, 10))
                {
                    samples++;
                    double gap = double.MaxValue;
                    foreach (var s in grid.Near(x, y, 40))
                        if (s.P != p && s.P.First.IsOneWay && !s.P.First.Ring && Family(s.P.First.Highway) == Family(l.Highway)
                            && s.Dist(x, y) is >= 2 and <= 40 and var d && s.Dot(hx, hy) < -0.8)
                            gap = Math.Min(gap, d);
                    if (gap < double.MaxValue) gaps.Add(gap);
                }
                if (samples > 0 && gaps.Count * 2 >= samples && p.Length >= 15)
                {
                    p.Divided = true;
                    gaps.Sort();
                    p.PartnerGap = gaps[gaps.Count / 2];
                }
            }
            Count("roads.divided carriageways", _roads.Count(p => p.Divided));

            static string Family(string h) => h.Replace("_link", "", StringComparison.Ordinal);
        }

        /// <summary>
        /// Trams in the street: a road stretch with a tram track along it (within half its width + 1.5 m, parallel) over half its
        /// length carries <c>tram</c>; a track lying in roads over half its length is <c>onStreet</c> (or <c>embedded=yes</c>).
        /// </summary>
        private void Trams()
        {
            var trams = _tracks.Where(t => t.First.Kind == DesignRoadKind.Tram).ToList();
            if (trams.Count == 0) return;
            var tramGrid = new Grid(trams);
            var roadGrid = new Grid(_roads);
            foreach (var p in _roads)
            {
                double half = HalfWidth(p) + 1.5;
                var on = new List<(double Along, bool On)>();
                foreach (var (x, y, hx, hy, along) in SamplesAlong(p, 5))
                    on.Add((along, tramGrid.Near(x, y, half).Any(s => s.Dist(x, y) <= half && Math.Abs(s.Dot(hx, hy)) > 0.85)));
                p.Along = on.Select(s => s.Along).ToArray();
                p.TramOn = on.Select(s => s.On).ToArray();
            }
            foreach (var t in trams)
            {
                if (t.Parts.Any(x => x.Line.Way.Tag("embedded") is "yes" or "partial")) { t.OnStreet = true; continue; }
                int samples = 0, hits = 0;
                foreach (var (x, y, hx, hy) in Samples(t, 5))
                {
                    samples++;
                    if (roadGrid.Near(x, y, 8).Any(s => s.Dist(x, y) <= HalfWidth(s.P) + 1.5 && Math.Abs(s.Dot(hx, hy)) > 0.85)) hits++;
                }
                t.OnStreet = samples > 0 && hits * 2 >= samples;
            }
            Count("tracks.trams in the street", trams.Count(t => t.OnStreet));
        }

        private static double HalfWidth(Piece p)
        {
            string cls = p.ClassOverride ?? p.First.Class?.Class ?? "";
            double nominal = RoadFormat.NominalWidthCm(cls) / 100.0;
            if (nominal <= 0) nominal = cls is "Autobahn" or "Autostrasse" ? 10.5 : cls is "Einfahrt" or "Ausfahrt" ? 5.75 : 4;
            return (p.Divided ? nominal * 0.55 : nominal) / 2;
        }

        private static IEnumerable<(double X, double Y, double Hx, double Hy)> Samples(Piece p, double step) =>
            SamplesAlong(p, step).Select(s => (s.X, s.Y, s.Hx, s.Hy));

        /// <summary>Points every <paramref name="step"/> metres along a piece (mid-steps), with the unit heading there and the metres along.</summary>
        private static IEnumerable<(double X, double Y, double Hx, double Hy, double Along)> SamplesAlong(Piece p, double step)
        {
            double along = 0, next = step / 2;
            for (int i = 1; i < p.Pts.Count; i++)
            {
                var (a, b) = (p.Pts[i - 1], p.Pts[i]);
                double d = D(a, b);
                if (d < 1e-9) continue;
                double hx = (b.X - a.X) / d, hy = (b.Y - a.Y) / d;
                while (next <= along + d)
                {
                    double t = (next - along) / d;
                    yield return (a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, hx, hy, next);
                    next += step;
                }
                along += d;
            }
        }

        // ---- ids and the design's roads

        private void Ids()
        {
            var taken = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in _roads.Concat(_tracks).OrderBy(p => p.First.Way.Id).ThenBy(p => p.Pts[0].Lat).ThenBy(p => p.Pts[0].Lon))
            {
                string id = "w" + p.First.Way.Id.ToString(CultureInfo.InvariantCulture);
                for (int k = 2; !taken.Add(id); k++) id = "w" + p.First.Way.Id.ToString(CultureInfo.InvariantCulture) + "-" + k.ToString(CultureInfo.InvariantCulture);
                p.Id = id;
            }
        }

        private DesignRoad Road(Piece p)
        {
            var l = p.First;
            var c = l.Class!.Value;
            var road = new DesignRoad
            {
                Id = p.Id,
                Points = p.Pts.Select(q => new DesignPoint(q.X, q.Y)).ToList(),
                Class = p.ClassOverride ?? c.Class,
                Importance = c.Importance,
                Owner = c.Owner,
                Highway = l.Highway,
                OneWay = l.OneWay,
                Divided = p.Divided,
                Ring = l.Ring,
            };
            if (p.Divided && road.OneWay is null) road.OneWay = "yes";
            // the stretches: a row per run of one way's segments, equal neighbours as one
            var rows = new List<(DesignStretch Row, string Key)>();
            var partLength = new double[p.Parts.Count];
            for (int i = 1; i < p.Pts.Count; i++) partLength[p.Pts[i - 1].Part] += D(p.Pts[i - 1], p.Pts[i]);
            // the class of the way covering most of the road (the first on a tie)
            int main = 0;
            for (int k = 1; k < partLength.Length; k++) if (partLength[k] > partLength[main] + 1e-9) main = k;
            if (p.ClassOverride is null) road.Class = p.Parts[main].Line.Class!.Value.Class;
            double along = 0;
            int start = 0;
            for (int i = 1; i <= p.Pts.Count - 1; i++)
            {
                along += D(p.Pts[i - 1], p.Pts[i]);
                if (i < p.Pts.Count - 1 && p.Pts[i].Part == p.Pts[start].Part) continue;
                double from = rows.Count == 0 ? 0 : rows[^1].Row.To;
                var part = p.Parts[p.Pts[start].Part];
                var row = Stretch(part, from, i == p.Pts.Count - 1 ? p.Length : along, p);
                string key = StretchKey(row);
                if (rows.Count > 0 && rows[^1].Key == key) rows[^1].Row.To = row.To;
                else rows.Add((row, key));
                start = i;
            }
            road.Stretches = rows.Select(r => r.Row).ToList();
            foreach (var s in road.Stretches) { s.From = Math.Round(s.From, 2); s.To = Math.Round(s.To, 2); }
            // what every stretch shares goes on the road; an empty single stretch is none
            if (road.Stretches.Select(s => s.Sidewalk).Distinct().Count() == 1 && road.Stretches.All(s => s.SidewalkLeft is null && s.SidewalkRight is null))
            {
                road.Sidewalk = road.Stretches[0].Sidewalk;
                foreach (var s in road.Stretches) s.Sidewalk = null;
            }
            if (road.Stretches.Select(s => s.Cycleway).Distinct().Count() == 1 && road.Stretches.All(s => s.CyclewayLeft is null && s.CyclewayRight is null))
            {
                road.Cycleway = road.Stretches[0].Cycleway;
                foreach (var s in road.Stretches) s.Cycleway = null;
            }
            if (p.Divided) CarriagewayWidths(p, road);
            if (road.Stretches.Count == 1 && StretchKey(road.Stretches[0]) == StretchKey(new DesignStretch())) road.Stretches = null;
            return road;
        }

        /// <summary>
        /// A divided carriageway as wide as its lanes (#2153). The network stage gives a divided ordinary road 0.55 x its class
        /// width and no more, because TLM draws the pair a few metres apart (#700, lane-data-intersections): lanes-wide halves
        /// would overlap there. OSM draws each carriageway where it is, so an import knows the room: each stretch gets
        /// <c>lanes x 3 m</c> (its OSM lanes, else the class's one), at least what the class gives and at most the distance to the
        /// carriageway beside it. An OSM <c>width</c> stays, held to that distance too (a whole road's width tagged on one
        /// carriageway). The compiler builds a divided road at its stretch's width. Motorways, expressways and ramps are sized
        /// from their lanes by the network stage already.
        /// </summary>
        private void CarriagewayWidths(Piece p, DesignRoad road)
        {
            var cls = RoadFormat.ParseClass(road.Class);
            if (RoadCrossSection.IsHighSpeed(cls) || !Network.CrossSectionPlanner.IsCarRoad(new RoadSegment { Class = cls, Points = [] })) return;
            double classWidth = RoadFormat.WidthFor(cls, RoadFlags.Divided);
            double room = p.PartnerGap > 0 ? p.PartnerGap : double.MaxValue;
            var rows = road.Stretches is { Count: > 0 } s ? s : (road.Stretches = [new DesignStretch { From = 0, To = Math.Round(p.Length, 2) }]);
            bool widened = false, held = false;
            var widths = new double[rows.Count];
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row.Width is { } given)
                {
                    widths[i] = Math.Min(given, room);
                    held |= given > room + 0.01;
                    continue;
                }
                int lanes = row.Lanes ?? Math.Max(row.LanesForward ?? 0, row.LanesBackward ?? 0);
                if (lanes <= 0) lanes = RoadCrossSection.DefaultLanes(cls, true);
                double w = Math.Min(lanes * (double)RoadCrossSection.LaneWidth(cls), room);
                held |= lanes * RoadCrossSection.LaneWidth(cls) > room + 0.01;
                widths[i] = Math.Max(w, classWidth);
                widened |= widths[i] > classWidth + 0.01;
            }
            if (!widened && !held) return;
            for (int i = 0; i < rows.Count; i++) rows[i].Width = Math.Round(widths[i], 2);
            if (widened) Count("roads.divided carriageways as wide as their lanes");
            if (held) Count("guess.divided carriageway width held to the distance to the other carriageway");
        }

        private DesignRoad Track(Piece p) => new()
        {
            Id = p.Id,
            Kind = p.First.Kind,
            Points = p.Pts.Select(q => new DesignPoint(q.X, q.Y)).ToList(),
            NarrowGauge = p.First.Kind == DesignRoadKind.Rail && (p.First.Way.Tag("railway") == "narrow_gauge" || p.First.Way.Tag("gauge") is "1000" or "750" or "800"),
            OnStreet = p.OnStreet,
        };

        private static readonly HashSet<string> Turns =
            ["left", "slight_left", "sharp_left", "through", "right", "slight_right", "sharp_right", "reverse", "merge_to_left", "merge_to_right", "none"];

        /// <summary>A way's profile tags as a stretch in the piece's drawing direction (forward/backward and left/right swapped when the piece runs against the way).</summary>
        private DesignStretch Stretch(Part part, double from, double to, Piece piece)
        {
            var w = part.Line.Way;
            bool oneWay = part.Line.IsOneWay, osmRev = part.Line.OsmReversed;
            // OSM's own forward and backward (a one-way's plain lane tags run with its traffic: backward on oneway=-1)
            string? Plain(string key) => oneWay ? w.Tag(key) : null;
            string? Fwd(string key) => w.Tag(key + ":forward") ?? (osmRev ? null : Plain(key));
            string? Bwd(string key) => w.Tag(key + ":backward") ?? (osmRev ? Plain(key) : null);
            int? lanesF = OsmClasses.Int(w.Tag("lanes:forward")), lanesB = OsmClasses.Int(w.Tag("lanes:backward"));
            // OSM's lanes is the total (#2153): a two-way way with lanes and one direction's count has the rest the other way. The
            // network stage reads one direction alone as lanes that way only, and sized the road for those (2 lanes in a 3-lane road)
            if (!oneWay && OsmClasses.Int(w.Tag("lanes")) is int total and >= 2 and <= 12 && (lanesF is null) != (lanesB is null))
            {
                int other = total - (lanesF ?? lanesB)!.Value;
                if (other >= 1)
                {
                    if (lanesF is null) lanesF = other; else lanesB = other;
                    Count("roads.lanes one way taken as lanes minus the other way's");
                }
            }
            var turnF = TurnList(Fwd("turn:lanes")); var turnB = TurnList(Bwd("turn:lanes"));
            if (!oneWay && w.Tag("turn:lanes") is not null) Count("skip.turn:lanes on a two-way way (no direction)");
            var bikeF = Values(Fwd("bicycle:lanes"), '|'); var bikeB = Values(Bwd("bicycle:lanes"), '|');
            var destF = Values(w.Tag("destination:forward") ?? (osmRev ? null : w.Tag("destination")), ';');
            var destB = Values(w.Tag("destination:backward") ?? (osmRev ? w.Tag("destination") : null), ';');
            var destLF = Nested(Fwd("destination:lanes")); var destLB = Nested(Bwd("destination:lanes"));
            var (swL, swR) = Sidewalks(w);
            var (cwL, cwR) = Cycleways(w);
            // the way's drawing to the piece's: OSM-reversed one-ways were turned to their traffic, then the piece may run against that
            bool flip = osmRev ^ part.Reversed;
            if (flip)
            {
                (lanesF, lanesB) = (lanesB, lanesF);
                (turnF, turnB) = (turnB, turnF);
                (bikeF, bikeB) = (bikeB, bikeF);
                (destF, destB) = (destB, destF);
                (destLF, destLB) = (destLB, destLF);
                (swL, swR) = (swR, swL);
                (cwL, cwR) = (cwR, cwL);
            }
            var s = new DesignStretch
            {
                From = from, To = to,
                Lanes = OsmClasses.Int(w.Tag("lanes")) is int n and >= 1 and <= 12 ? n : null,
                LanesForward = lanesF is >= 0 and <= 8 ? lanesF : null,
                LanesBackward = lanesB is >= 0 and <= 8 ? lanesB : null,
                TurnForward = turnF, TurnBackward = turnB,
                BikeForward = bikeF, BikeBackward = bikeB,
                DestinationForward = destF, DestinationBackward = destB,
                DestinationLanesForward = destLF, DestinationLanesBackward = destLB,
                Width = part.Line.Class?.Class is { } c && RoadFormat.ParseClass(c) is not (RoadClass.Track or RoadClass.Path) && OsmClasses.Width(w) is double m and >= 1 and <= 40 ? m : null,
                Tram = w.Tag("embedded_rails") is { } er && er.Contains("tram", StringComparison.Ordinal) || TramShare(piece, from, to),
            };
            if (swL == swR) s.Sidewalk = swL; else (s.SidewalkLeft, s.SidewalkRight) = (swL ?? "no", swR ?? "no");
            if (cwL == cwR) s.Cycleway = cwL; else (s.CyclewayLeft, s.CyclewayRight) = (cwL ?? "no", cwR ?? "no");
            return s;
        }

        private static bool TramShare(Piece p, double from, double to)
        {
            int n = 0, on = 0;
            for (int i = 0; i < p.Along.Length; i++)
                if (p.Along[i] >= from && p.Along[i] < to) { n++; if (p.TramOn[i]) on++; }
            return n > 0 && on * 2 >= n;
        }

        private (string? Left, string? Right) Sidewalks(OsmWay w)
        {
            (string?, string?) both = w.Tag("sidewalk:both") is { } sb ? (sb, sb) : w.Tag("sidewalk") switch
            {
                "both" or "yes" => ("yes", "yes"),
                "left" => ("yes", "no"),
                "right" => ("no", "yes"),
                "no" or "none" => ("no", "no"),
                "separate" => ("separate", "separate"),
                _ => (null, null),
            };
            static string? Side(string? v) => v switch
            {
                "yes" or "both" => "yes",
                "no" or "none" => "no",
                // a sidewalk mapped as its own footway: the footway is not imported, so the road draws its own
                "separate" => "yes",
                _ => null,
            };
            string? left = w.Tag("sidewalk:left") ?? both.Item1, right = w.Tag("sidewalk:right") ?? both.Item2;
            if (left == "separate" || right == "separate") Count("guess.sidewalk=separate drawn as the road's own sidewalk");
            return (Side(left), Side(right));
        }

        private (string? Left, string? Right) Cycleways(OsmWay w)
        {
            string? both = w.Tag("cycleway:both") ?? w.Tag("cycleway");
            string? Side(string? v) => v switch
            {
                null => null,
                "lane" or "track" or "shared_lane" or "share_busway" or "no" or "opposite" or "opposite_lane" or "opposite_track" or "shoulder" => v,
                "none" => "no",
                "buffered_lane" => "lane",
                "shared" => "shared_lane",
                "separate" => o.Paths ? "separate" : Guess("cycleway=separate drawn as a track (separate cycleways are not imported)", "track"),
                _ => Skip($"cycleway={v}"),
            };
            return (Side(w.Tag("cycleway:left") ?? both), Side(w.Tag("cycleway:right") ?? both));
        }

        private string Guess(string what, string value) { Count("guess." + what); return value; }
        private string? Skip(string what) { Count("skip.value " + what); return null; }

        private List<List<string>>? TurnList(string? v)
        {
            if (string.IsNullOrEmpty(v)) return null;
            var lanes = new List<List<string>>();
            foreach (string lane in v.Split('|'))
            {
                var arrows = new List<string>();
                foreach (string a in lane.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                    if (Turns.Contains(a)) arrows.Add(a); else Count($"skip.value turn={a}");
                lanes.Add(arrows);
            }
            return lanes;
        }

        private static List<string>? Values(string? v, char by)
        {
            if (string.IsNullOrEmpty(v)) return null;
            return v.Split(by).Select(Clean).ToList();
        }

        private static List<List<string>>? Nested(string? v) =>
            string.IsNullOrEmpty(v) ? null : v.Split('|').Select(l => l.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(Clean).ToList()).ToList();

        private static string Clean(string s) => new(s.Trim().Select(c => c is '|' or ';' or '\t' or '\n' or '\r' ? ',' : c).ToArray());

        private static string StretchKey(DesignStretch s)
        {
            var c = new DesignStretch
            {
                Lanes = s.Lanes, LanesForward = s.LanesForward, LanesBackward = s.LanesBackward, TurnForward = s.TurnForward, TurnBackward = s.TurnBackward,
                BikeForward = s.BikeForward, BikeBackward = s.BikeBackward, Tram = s.Tram, Sidewalk = s.Sidewalk, SidewalkLeft = s.SidewalkLeft,
                SidewalkRight = s.SidewalkRight, Cycleway = s.Cycleway, CyclewayLeft = s.CyclewayLeft, CyclewayRight = s.CyclewayRight, Width = s.Width,
                DestinationForward = s.DestinationForward, DestinationBackward = s.DestinationBackward,
                DestinationLanesForward = s.DestinationLanesForward, DestinationLanesBackward = s.DestinationLanesBackward,
                BusLeft = s.BusLeft, BusRight = s.BusRight,
            };
            return System.Text.Json.JsonSerializer.Serialize(c, OsmJsonContext.Default.DesignStretch);
        }

        // ---- nodes: signals, crossings, tram stops

        private readonly HashSet<long> _litJunctionNodes = [];

        private IEnumerable<(Piece P, int Index, double Along)> OnRoads(long id)
        {
            foreach (var p in _roads)
            {
                double along = 0;
                for (int i = 0; i < p.Pts.Count; i++)
                {
                    if (i > 0) along += D(p.Pts[i - 1], p.Pts[i]);
                    if (p.Pts[i].Id == id || (i == 0 || i == p.Pts.Count - 1) && p.Pts[i].Id != 0 && p.Pts[i].Id == Root(id)) yield return (p, i, along);
                }
            }
        }

        private void Signals(RoadDesign design)
        {
            var junctions = new HashSet<long>();
            foreach (var n in data.Nodes.Values.Where(n => n.Tags.GetValueOrDefault("highway") == "traffic_signals" && InBox(n)).OrderBy(n => n.Id))
            {
                Count("signals.nodes");
                long root = Root(n.Id);
                if (RoadDegree(root) >= 3) { junctions.Add(root); Count("signals.at the junction node"); continue; }
                var on = OnRoads(n.Id).ToList();
                if (on.Count == 0) { Count("signals.skipped: on no imported road"); continue; }
                string? dir = n.Tags.GetValueOrDefault("traffic_signals:direction") ?? n.Tags.GetValueOrDefault("direction");
                (long Node, double Dist)? best = null;
                foreach (var (p, i, along) in on)
                {
                    var part = p.Parts[p.Pts[Math.Min(i, p.Pts.Count - 2)].Part];
                    // forward on the OSM way: toward the piece's end, unless the piece runs against the way
                    bool wayForwardIsEnd = !(part.Reversed ^ part.Line.OsmReversed);
                    bool toEnd = dir is "forward" ? wayForwardIsEnd : dir is "backward" ? !wayForwardIsEnd : true;
                    bool toStart = dir is "forward" ? !wayForwardIsEnd : dir is "backward" ? wayForwardIsEnd : true;
                    if (toEnd && RoadDegree(p.End) >= 3 && p.Length - along <= SignalSnap && (best is null || p.Length - along < best.Value.Dist)) best = (p.End, p.Length - along);
                    if (toStart && RoadDegree(p.Start) >= 3 && along <= SignalSnap && (best is null || along < best.Value.Dist)) best = (p.Start, along);
                }
                if (best is { } b) { junctions.Add(b.Node); Count("signals.snapped to a junction up to 30 m"); }
                else if (n.Tags.GetValueOrDefault("crossing") is "traffic_signals") Count("signals.a lit crossing, not a junction");
                else Count("signals.skipped: no junction within 30 m");
            }
            foreach (long j in junctions) _litJunctionNodes.Add(j);
            // one junction per cluster of lit nodes a short road apart (a divided road's two carriageways)
            var parent = junctions.ToDictionary(j => j, j => j);
            long Find(long x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
            foreach (var p in _roads.Where(p => p.Length <= SignalCluster && junctions.Contains(p.Start) && junctions.Contains(p.End)))
            {
                long a = Find(p.Start), b = Find(p.End);
                if (a != b) parent[Math.Max(a, b)] = Math.Min(a, b);
            }
            foreach (var g in junctions.GroupBy(Find).OrderBy(g => g.Key))
            {
                var nodes = g.OrderBy(x => x).Select(x => new DesignPoint(_nodePos[x].X, _nodePos[x].Y)).ToList();
                design.Signals.Add(new DesignSignal
                {
                    Id = "n" + g.Key.ToString(CultureInfo.InvariantCulture),
                    At = nodes[0],
                    Nodes = nodes.Count > 1 ? nodes : null,
                });
            }
            Count("signals.lit junctions", design.Signals.Count);
        }

        private void Crossings(RoadDesign design)
        {
            foreach (var n in data.Nodes.Values.Where(n => InBox(n) && (n.Tags.GetValueOrDefault("highway") == "crossing"
                || n.Tags.GetValueOrDefault("highway") == "traffic_signals" && n.Tags.GetValueOrDefault("crossing") is "traffic_signals")).OrderBy(n => n.Id))
            {
                Count("crossings.nodes");
                if (_litJunctionNodes.Contains(Root(n.Id))) { Count("crossings.skipped: on a lit junction's node (it plans its own)"); continue; }
                var on = OnRoads(n.Id).FirstOrDefault(x => x.Index > 0 && x.Index < x.P.Pts.Count - 1);
                if (on.P is null)
                {
                    Count(OnRoads(n.Id).Any() ? "crossings.skipped: at a road's end (a junction's own)" : "crossings.skipped: on no imported road");
                    continue;
                }
                string? tag = n.Tags.GetValueOrDefault("crossing");
                string kind = tag switch
                {
                    "zebra" or "marked" or "unmarked" or "traffic_signals" or "uncontrolled" or "no" or "informal" => tag,
                    _ when n.Tags.GetValueOrDefault("crossing:markings") is "zebra" || n.Tags.GetValueOrDefault("crossing_ref") == "zebra" => "zebra",
                    _ when n.Tags.GetValueOrDefault("crossing:signals") == "yes" => "traffic_signals",
                    _ => Guess("crossing kind unmapped: marked", "marked"),
                };
                design.Crossings.Add(new DesignCrossing { Id = "n" + n.Id.ToString(CultureInfo.InvariantCulture), Road = on.P.Id, Along = Math.Round(on.Along, 2), Kind = kind });
            }
            Count("crossings.imported", design.Crossings.Count);
        }

        private void TramStops(RoadDesign design)
        {
            if (!_tracks.Any(t => t.First.Kind == DesignRoadKind.Tram)) return;
            var stops = data.Nodes.Values.Where(n => InBox(n) && (n.Tags.GetValueOrDefault("railway") == "tram_stop"
                || n.Tags.GetValueOrDefault("public_transport") == "stop_position" && n.Tags.GetValueOrDefault("tram") == "yes")).OrderBy(n => n.Id).ToList();
            // one point per stop, as swissTLM3D gives a stop: the same name within 150 m is one
            var groups = new List<List<(OsmNode N, double X, double Y)>>();
            foreach (var s in stops)
            {
                var (x, y) = Local(s.Lat, s.Lon);
                string? name = s.Tags.GetValueOrDefault("name");
                var g = name is null ? null : groups.FirstOrDefault(g => g[0].N.Tags.GetValueOrDefault("name") == name && Math.Sqrt((g[0].X - x) * (g[0].X - x) + (g[0].Y - y) * (g[0].Y - y)) < 150);
                if (g is null) groups.Add([(s, x, y)]); else g.Add((s, x, y));
            }
            foreach (var g in groups)
                design.TramStops.Add(new DesignTramStop
                {
                    Id = "n" + g.Min(x => x.N.Id).ToString(CultureInfo.InvariantCulture),
                    Name = g[0].N.Tags.GetValueOrDefault("name") is { } nm ? Clean(nm) : null,
                    At = new DesignPoint(Math.Round(g.Average(x => x.X), 2), Math.Round(g.Average(x => x.Y), 2)),
                });
            Count("tramStops.nodes", stops.Count);
            Count("tramStops.stops", groups.Count);
        }

        // ---- buildings

        /// <summary>
        /// <c>building=*</c> outlines as boxes: the outline's area and centre, its sides along the nearer axis of its longest wall; a box
        /// that would stand on a road (half its width + 1 m) or is under 12 m² is left out. Height from <c>height</c>, else
        /// <c>building:levels</c> x 3 m + 1, else 9 m (a house 7, a garage 3).
        /// </summary>
        private void Buildings(RoadDesign design, Grid grid)
        {
            double width = _tilesE * 1000.0, height = _tilesN * 1000.0;
            foreach (var w in data.Ways.Where(w => w.Tags.TryGetValue("building", out var b) && b is not ("no" or "roof" or "construction") && w.Closed))
            {
                if (!w.Nodes.All(data.Nodes.ContainsKey)) continue;
                var ll = w.Nodes.Take(w.Nodes.Length - 1).Select(id => data.Nodes[id]).ToList();
                if (!ll.Any(InBox)) continue;
                Count("buildings.outlines");
                var pts = ll.Select(n => Local(n.Lat, n.Lon)).ToList();
                double area = 0, cx = 0, cy = 0;
                for (int i = 0; i < pts.Count; i++)
                {
                    var (a, b) = (pts[i], pts[(i + 1) % pts.Count]);
                    double cross = a.X * b.Y - b.X * a.Y;
                    area += cross; cx += (a.X + b.X) * cross; cy += (a.Y + b.Y) * cross;
                }
                if (Math.Abs(area) < 1e-6) continue;
                (cx, cy) = (cx / (3 * area), cy / (3 * area));
                area = Math.Abs(area) / 2;
                double clat = ll.Average(n => n.Lat), clon = ll.Average(n => n.Lon);
                if (clat < _box.S || clat > _box.N || clon < _box.W || clon > _box.E) { Count("buildings.skipped: centre outside the box"); continue; }
                if (area < 12) { Count("buildings.skipped: under 12 m²"); continue; }
                // the longest wall's direction, and the outline's extents along it and across
                int k = Enumerable.Range(0, pts.Count).MaxBy(i => Dist(pts[i], pts[(i + 1) % pts.Count]));
                double ang = Math.Atan2(pts[(k + 1) % pts.Count].Y - pts[k].Y, pts[(k + 1) % pts.Count].X - pts[k].X);
                double ux = Math.Cos(ang), uy = Math.Sin(ang);
                double l0 = double.MaxValue, l1 = double.MinValue, w0 = double.MaxValue, w1 = double.MinValue;
                foreach (var (x, y) in pts)
                {
                    double u = (x - cx) * ux + (y - cy) * uy, v = -(x - cx) * uy + (y - cy) * ux;
                    (l0, l1, w0, w1) = (Math.Min(l0, u), Math.Max(l1, u), Math.Min(w0, v), Math.Max(w1, v));
                }
                double scale = Math.Sqrt(area / ((l1 - l0) * (w1 - w0)));
                double along = (l1 - l0) * scale, across = (w1 - w0) * scale;
                bool eastish = Math.Abs(ux) >= Math.Abs(uy);
                double hw = (eastish ? along : across) / 2, hh = (eastish ? across : along) / 2;
                var min = new DesignPoint(Math.Round(cx - hw, 2), Math.Round(cy - hh, 2));
                var max = new DesignPoint(Math.Round(cx + hw, 2), Math.Round(cy + hh, 2));
                if (min.E < 0 || min.N < 0 || max.E > width || max.N > height) { Count("buildings.skipped: past the area"); continue; }
                if (grid.Near(cx, cy, Math.Max(hw, hh) + 12).Any(s => s.BoxDist(min, max) < HalfWidth(s.P) + 1))
                { Count("buildings.skipped: its box would stand on a road"); continue; }
                double? h = OsmClasses.Metres(w.Tag("height"));
                if (h is null && OsmClasses.Int(w.Tag("building:levels")) is int lv and > 0) h = lv * 3 + 1;
                if (h is null) Count("buildings.default height");
                h ??= w.Tag("building") switch { "house" or "detached" or "semidetached_house" => 7, "garage" or "garages" or "shed" or "carport" => 3, _ => 9 };
                design.Buildings.Add(new DesignBuilding { Id = "w" + w.Id.ToString(CultureInfo.InvariantCulture), Min = min, Max = max, Height = Math.Clamp(h.Value, 2.5, 300) });
            }
            Count("buildings.boxes", design.Buildings.Count);
        }

        // ---- zones, levels, source, report

        /// <summary>
        /// Inside Switzerland every tile takes the canton it really lies in (signal heads, plates and pole colours, #1038), from
        /// <see cref="OsmCantons"/> (3 KB, in the browser's build too, where <c>switzerland.bin</c> is left out, #2088).
        /// </summary>
        private void Zones(RoadDesign design)
        {
            if (!_lv95 || OsmCantons.BuiltIn() is not { } cantons) return;
            for (int e = 0; e < _tilesE; e++)
                for (int n = 0; n < _tilesN; n++)
                    if (cantons.CodeAt(_offset.X + e * 1000 + 500, _offset.Y + n * 1000 + 500) is { Length: 2 } code && code.All(char.IsAsciiLetterUpper))
                        design.Zones.Add(new DesignZone { TileE = e, TileN = n, Canton = code });
        }

        /// <summary>Roads crossing with no node between them (a bridge over another): on flat ground they meet at one level.</summary>
        private void Levels(Grid grid)
        {
            var pairs = new HashSet<(Piece, Piece)>();
            foreach (var s in grid.All)
                foreach (var t in grid.Near((s.Ax + s.Bx) / 2, (s.Ay + s.By) / 2, s.Len / 2 + 1))
                {
                    if (t.P == s.P || s.P.GetHashCode() > t.P.GetHashCode() || pairs.Contains((s.P, t.P))) continue;
                    if (Grid.Cross(s, t)) pairs.Add((s.P, t.P));
                }
            Count("roads.crossing without a junction", pairs.Count);
            foreach (var (a, b) in pairs.OrderBy(x => x.Item1.Id, StringComparer.Ordinal).Take(10))
            {
                var upper = b.Parts.Any(x => x.Line.Way.Tag("bridge") is { } br && br != "no") ? b : a;
                var other = upper == a ? b : a;
                Warn(upper.Id, $"roads[{upper.Id}]", $"crosses {other.Id} with no junction (a bridge?): the design is flat, so both lie at one level");
            }
        }

        private DesignSource Source()
        {
            double cLat = (_box.S + _box.N) / 2, cLon = (_box.W + _box.E) / 2;
            var (ax, ay) = Local(cLat, cLon);
            return new DesignSource
            {
                Bbox = [R7(_box.S), R7(_box.W), R7(_box.N), R7(_box.E)],
                Centre = [R7(cLat), R7(cLon)],
                Projection = _lv95 ? "lv95" : "enu",
                Anchor = new DesignPoint(ax, ay),
                Lv95Offset = _lv95 ? new DesignPoint(_offset.X, _offset.Y) : null,
                Timestamp = data.Timestamp,
            };

            static double R7(double v) => Math.Round(v, 7);
        }

        /// <summary>The counts as warnings an editor shows: a line per group, and one per reason something was skipped or guessed.</summary>
        private void Report(RoadDesign design)
        {
            int Get(string k) => _counts.GetValueOrDefault(k);
            Warn("", "import.roads", $"{Get("roads.ways")} OSM road ways became {_roads.Count} roads: split at {Get("roads.split at junctions")} shared nodes, "
                + $"{Get("roads.joined end to end")} joins end to end, {Get("roads.cut at the box")} cut at the box edge, {Get("roads.divided carriageways")} divided carriageways");
            if (_tracks.Count > 0)
                Warn("", "import.tracks", $"{Get("tracks.tram ways")} tram and {Get("tracks.rail ways")} rail ways became {_tracks.Count} tracks, {Get("tracks.trams in the street")} in the street");
            Warn("", "import.signals", $"{Get("signals.nodes")} signal nodes: {design.Signals.Count} lit junctions ({Get("signals.at the junction node")} at the node, "
                + $"{Get("signals.snapped to a junction up to 30 m")} snapped up to {SignalSnap:0} m along the road), "
                + $"{Get("signals.skipped: no junction within 30 m") + Get("signals.skipped: on no imported road") + Get("signals.a lit crossing, not a junction")} not at a junction");
            Warn("", "import.crossings", $"{Get("crossings.nodes")} crossing nodes: {design.Crossings.Count} crossings");
            if (o.Buildings) Warn("", "import.buildings", $"{Get("buildings.outlines")} building outlines: {design.Buildings.Count} boxes ({Get("buildings.default height")} with no height or levels: 9 m)");
            foreach (var (k, n) in _counts.Where(kv => kv.Value > 0))
            {
                if (k.StartsWith("skip.", StringComparison.Ordinal)) Warn("", "import.skipped", $"{n} skipped: {k[5..]}");
                else if (k.StartsWith("guess.", StringComparison.Ordinal)) Warn("", "import.guessed", $"{n} guessed: {k[6..]}");
                else if (k.Contains("skipped", StringComparison.Ordinal)) Warn("", "import." + k[..k.IndexOf('.')], $"{n} {k[(k.IndexOf('.') + 1)..]}");
            }
        }

        private static double D(Pt a, Pt b) => Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
        private static double Dist((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));

        /// <summary>The road segments in 25 m cells, for the questions asked near a point.</summary>
        private sealed class Grid
        {
            public sealed record Seg(Piece P, double Ax, double Ay, double Bx, double By)
            {
                public double Len => Math.Sqrt((Bx - Ax) * (Bx - Ax) + (By - Ay) * (By - Ay));
                public double Dist(double x, double y)
                {
                    double dx = Bx - Ax, dy = By - Ay, l2 = dx * dx + dy * dy;
                    double t = l2 < 1e-12 ? 0 : Math.Clamp(((x - Ax) * dx + (y - Ay) * dy) / l2, 0, 1);
                    double px = Ax + dx * t - x, py = Ay + dy * t - y;
                    return Math.Sqrt(px * px + py * py);
                }
                public double Dot(double hx, double hy) => Len < 1e-9 ? 0 : ((Bx - Ax) * hx + (By - Ay) * hy) / Len;
                /// <summary>The distance from this segment to an axis-aligned box (0 when it enters it).</summary>
                public double BoxDist(DesignPoint min, DesignPoint max)
                {
                    bool In(double x, double y) => x >= min.E && x <= max.E && y >= min.N && y <= max.N;
                    if (In(Ax, Ay) || In(Bx, By)) return 0;
                    var corners = new[] { (min.E, min.N), (max.E, min.N), (max.E, max.N), (min.E, max.N) };
                    double best = double.MaxValue;
                    for (int i = 0; i < 4; i++)
                    {
                        var edge = new Seg(P, corners[i].Item1, corners[i].Item2, corners[(i + 1) % 4].Item1, corners[(i + 1) % 4].Item2);
                        if (Cross(this, edge)) return 0;
                        best = Math.Min(best, Math.Min(Dist(corners[i].Item1, corners[i].Item2), Math.Min(edge.Dist(Ax, Ay), edge.Dist(Bx, By))));
                    }
                    return best;
                }
            }

            private const double Cell = 25;
            private readonly Dictionary<(int, int), List<Seg>> _cells = [];
            public List<Seg> All { get; } = [];

            public Grid(IEnumerable<Piece> pieces)
            {
                foreach (var p in pieces)
                    for (int i = 1; i < p.Pts.Count; i++)
                    {
                        var s = new Seg(p, p.Pts[i - 1].X, p.Pts[i - 1].Y, p.Pts[i].X, p.Pts[i].Y);
                        All.Add(s);
                        for (int cx = Key(Math.Min(s.Ax, s.Bx)); cx <= Key(Math.Max(s.Ax, s.Bx)); cx++)
                            for (int cy = Key(Math.Min(s.Ay, s.By)); cy <= Key(Math.Max(s.Ay, s.By)); cy++)
                            {
                                if (!_cells.TryGetValue((cx, cy), out var l)) _cells[(cx, cy)] = l = [];
                                l.Add(s);
                            }
                    }
            }

            private static int Key(double v) => (int)Math.Floor(v / Cell);

            public IEnumerable<Seg> Near(double x, double y, double r)
            {
                var seen = new HashSet<Seg>(ReferenceEqualityComparer.Instance);
                for (int cx = Key(x - r); cx <= Key(x + r); cx++)
                    for (int cy = Key(y - r); cy <= Key(y + r); cy++)
                        if (_cells.TryGetValue((cx, cy), out var l))
                            foreach (var s in l)
                                if (seen.Add(s)) yield return s;
            }

            /// <summary>Two segments crossing inside both (not at an end they share or touch).</summary>
            public static bool Cross(Seg s, Seg t)
            {
                double d = (s.Bx - s.Ax) * (t.By - t.Ay) - (s.By - s.Ay) * (t.Bx - t.Ax);
                if (Math.Abs(d) < 1e-9) return false;
                double u = ((t.Ax - s.Ax) * (t.By - t.Ay) - (t.Ay - s.Ay) * (t.Bx - t.Ax)) / d;
                double v = ((t.Ax - s.Ax) * (s.By - s.Ay) - (t.Ay - s.Ay) * (s.Bx - s.Ax)) / d;
                return u > 0.01 && u < 0.99 && v > 0.01 && v < 0.99;
            }
        }
    }
}

/// <summary>The importer's JSON (#2090): source-generated, no reflection (WebAssembly trims).</summary>
[System.Text.Json.Serialization.JsonSourceGenerationOptions(PropertyNamingPolicy = System.Text.Json.Serialization.JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
[System.Text.Json.Serialization.JsonSerializable(typeof(DesignStretch))]
internal sealed partial class OsmJsonContext : System.Text.Json.Serialization.JsonSerializerContext;
