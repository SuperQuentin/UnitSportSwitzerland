namespace UnitSport.Tools.RoadGen.Export;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using UnitSport.Terrain.Format;

/// <summary>
/// A region's built road network as one JSON document (#2061, phase 1 of #2066's road-drawing web app): what a traffic simulation
/// in TypeScript needs (the records the game's <c>LaneGraph.Build</c> and its rider, walker and tram graphs read, per mover kind),
/// the signal plans with the lanes and paths each group controls, and the paint, kerb and carriageway geometry for a plan view.
///
/// <para>
/// Plan coordinates: metres east (x) and north (y) of the region's origin (<see cref="TerrainManifest.SuggestedOriginLv95"/>,
/// else the south-west corner of its tiles), rounded to the centimetre; headings in radians, east 0, north π/2 (LV95's plan
/// sense). Heights are left out (a plan view; the test region is flat). Enums are written as their names (camelCase), flags as
/// integers whose bits the document's <c>enums</c> table lists. The schema: <c>docs/notes/tools/roadgen-json-export.md</c>.
/// </para>
///
/// <para>
/// Deterministic and trim-safe (no reflection: <see cref="Utf8JsonWriter"/> only, enum names from generic
/// <see cref="Enum.GetValues{TEnum}"/>): a native build and the WebAssembly one write the same bytes (<see cref="Sha256"/>).
/// </para>
/// </summary>
public static partial class JsonWriter
{
    /// <summary>The document's schema version: bumped on any change a reader must know.</summary>
    public const int Version = 3;

    public const string FileName = "region.json";

    /// <summary>The check file (<see cref="SignalStates"/>): every group's aspect at a few times, as .NET's <see cref="SignalPlan.State(int, double)"/> has it.</summary>
    public const string StatesFileName = "signal_states.json";

    /// <summary>The times (s) <see cref="SignalStates"/> samples every group at (besides a few per plan: half its cycle, just before its end).</summary>
    public static readonly double[] CheckTimes = [0, 1.5, 7.25, 19.9, 33.3, 61.7, 100, 1234.56];

    /// <summary>Writes <see cref="FileName"/> and <see cref="StatesFileName"/> for the region in <paramref name="chunkDir"/> into <paramref name="outDir"/>.</summary>
    public static int Run(string chunkDir, string outDir, Action<string> log)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var region = Region.Read(chunkDir);
        if (region.Tiles.Count == 0)
        {
            log($"no .road tiles in {chunkDir}");
            return 1;
        }
        Directory.CreateDirectory(outDir);
        byte[] json = Write(region);
        File.WriteAllBytes(Path.Combine(outDir, FileName), json);
        byte[] states = SignalStates(region);
        File.WriteAllBytes(Path.Combine(outDir, StatesFileName), states);
        log($"[export-json] {region.Tiles.Count} tiles, {region.Signals.Count} signals -> {Path.Combine(outDir, FileName)} "
            + $"({json.Length / 1024.0:F0} KB, sha256 {Sha256(json)}), {StatesFileName} ({states.Length / 1024.0:F0} KB) in {clock.Elapsed.TotalSeconds:F2} s");
        return 0;
    }

    public static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    // ---- the region as read ----------------------------------------------------------------------

    /// <summary>A region's tiles and side files, in a stable order (tiles by E then N), with every record's global index.</summary>
    public sealed class Region
    {
        public double OriginE, OriginN;
        public List<RoadTile> Tiles { get; } = new();
        public List<Place> Places { get; } = new();
        public List<RegionEndpoint> Endpoints { get; } = new();

        /// <summary>Every tile's signals, in tile order: their global index is a junction path's or approach's signal plus its tile's base.</summary>
        public List<(RoadTile Tile, RoadSignal Signal)> Signals { get; } = new();
        public Dictionary<RoadTile, int> SignalBase { get; } = new(ReferenceEqualityComparer.Instance);

        public static Region Read(string chunkDir)
        {
            var r = new Region();
            var files = Directory.EnumerateFiles(chunkDir, "roads_*.road").ToList();
            var tiles = new List<RoadTile>();
            foreach (string f in files)
                using (var fs = File.OpenRead(f)) tiles.Add(RoadCodec.Decode(fs));
            r.AddTiles(tiles);
            string manifest = Path.Combine(chunkDir, "manifest.json");
            if (File.Exists(manifest))
            {
                // read without the reflection serializer (trim-safe)
                using var doc = JsonDocument.Parse(File.ReadAllBytes(manifest));
                if (doc.RootElement.TryGetProperty("suggestedOriginLv95", out var o) && o.TryGetProperty("e", out var e) && o.TryGetProperty("n", out var n))
                    (r.OriginE, r.OriginN) = (e.GetDouble(), n.GetDouble());
            }
            string places = Path.Combine(chunkDir, PlaceIndex.FileName);
            if (File.Exists(places))
            {
                using var doc = JsonDocument.Parse(File.ReadAllBytes(places));
                if (doc.RootElement.TryGetProperty("places", out var list))
                    foreach (var p in list.EnumerateArray())
                        r.Places.Add(new Place
                        {
                            Name = p.GetProperty("name").GetString() ?? "", Canton = p.TryGetProperty("canton", out var c) ? c.GetString() ?? "" : "",
                            E = p.GetProperty("e").GetDouble(), N = p.GetProperty("n").GetDouble(),
                        });
            }
            r.Endpoints.AddRange(TrafficEndpointsFile.Read(Path.Combine(chunkDir, TrafficEndpointsFile.FileName)));
            return r;
        }

        /// <summary>
        /// A region built in memory (#2069's <c>DesignBuild</c>: <c>RoadTiles</c>, the compiled design's origin and places), with
        /// the endpoints if any; the same document as from the files the build would write.
        /// </summary>
        public static Region FromTiles(IEnumerable<RoadTile> tiles, double originE, double originN, IEnumerable<Place>? places = null,
            IEnumerable<RegionEndpoint>? endpoints = null)
        {
            var r = new Region();
            r.AddTiles(tiles);
            (r.OriginE, r.OriginN) = (originE, originN);
            if (places is not null) r.Places.AddRange(places);
            if (endpoints is not null) r.Endpoints.AddRange(endpoints);
            return r;
        }

        /// <summary>
        /// A design built in memory (#2069's <see cref="Design.DesignBuild"/>) with its traffic endpoints (#2085: the generators and
        /// destinations the file build writes beside its tiles, <see cref="TestRegion.SignalTestRegion.Endpoints(Design.DesignBuild, Action{string}?)"/>).
        /// A design whose endpoints cannot be worked out (an odd drawing mid-edit) is exported without them rather than not at all.
        /// </summary>
        public static Region FromBuild(Design.DesignBuild built)
        {
            var c = built.Compiled;
            List<RegionEndpoint> endpoints;
            try { endpoints = TestRegion.SignalTestRegion.Endpoints(built); }
            catch (Exception) { endpoints = []; }
            var region = FromTiles(built.RoadTiles, c.OriginE, c.OriginN, c.Places.Places, endpoints);
            // the design's rules (#2216) where its tiles were built without them
            if (region.Profile == RulesProfileId.Switzerland) region.Profile = c.Design.RulesId;
            return region;
        }

        /// <summary>
        /// Whose rules the region's traffic follows (#2216): the profile most of its tiles carry (<see cref="RoadTile.Profile"/>), or
        /// its design's. Written as <c>rules</c> only when it is not Switzerland's, so a Swiss region's document is unchanged.
        /// </summary>
        public RulesProfileId Profile { get; set; }

        private void AddTiles(IEnumerable<RoadTile> tiles)
        {
            Tiles.AddRange(tiles.OrderBy(t => t.Id.E).ThenBy(t => t.Id.N));
            if (Tiles.Count > 0)
                Profile = Tiles.GroupBy(t => t.Profile).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
            foreach (var t in Tiles)
            {
                SignalBase[t] = Signals.Count;
                foreach (var s in t.Signals) Signals.Add((t, s));
            }
            (OriginE, OriginN) = Tiles.Count == 0 ? (0, 0) : (Tiles.Min(t => t.Id.MinE), Tiles.Min(t => t.Id.MaxN - 1000.0));
        }

        /// <summary>A tile-local point (x east, z south of its north-west corner) in plan coordinates.</summary>
        public (double X, double Y) Plan(RoadTile tile, double x, double z) => (tile.Id.MinE + x - OriginE, tile.Id.MaxN - z - OriginN);

        /// <summary>The junction name nearest a signal's centre (within 150 m), else "".</summary>
        public string NameOf(RoadTile tile, RoadSignal s)
        {
            var (e, n) = (tile.Id.MinE + s.X, tile.Id.MaxN - s.Z);
            string best = "";
            double bestD = 150 * 150;
            foreach (var p in Places)
            {
                double d = (p.E - e) * (p.E - e) + (p.N - n) * (p.N - n);
                if (d < bestD) (bestD, best) = (d, p.Name);
            }
            return best;
        }
    }

    // ---- the document ---------------------------------------------------------------------------

    public static byte[] Write(Region region)
    {
        var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = false }))
        {
            new Doc(region, w).Write();
        }
        return buffer.ToArray();
    }

    /// <summary>Every group's aspect at <see cref="CheckTimes"/> and two times of its own plan, for the page's check (#2061).</summary>
    public static byte[] SignalStates(Region region)
    {
        var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteNumber("version", Version);
            w.WriteStartArray("states");
            for (int k = 0; k < region.Signals.Count; k++)
            {
                var plan = region.Signals[k].Signal.Plan;
                var times = CheckTimes.Concat([plan.Cycle * 0.5, plan.Cycle - 0.05, -3.5]).ToArray();
                for (int g = 0; g < plan.Groups.Count; g++)
                    foreach (double t in times)
                    {
                        w.WriteStartArray();
                        w.WriteNumberValue(k);
                        w.WriteNumberValue(g);
                        w.WriteNumberValue(t);
                        w.WriteStringValue(Name(plan.State(g, t)));
                        w.WriteEndArray();
                    }
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return buffer.ToArray();
    }

    /// <summary>An enum value's name, camelCase (Car -> car, LeftArrow -> leftArrow).</summary>
    public static string Name<T>(T value) where T : struct, Enum
    {
        string s = value.ToString();
        return s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..];
    }

    private sealed partial class Doc(Region r, Utf8JsonWriter w)
    {
        private readonly Dictionary<RoadSegment, int> _segment = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<RoadJunction, int> _cap = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<RoadTransition, int> _transition = new(ReferenceEqualityComparer.Instance);
        private readonly List<(RoadTile Tile, RoadSegment Seg)> _segments = new();
        private readonly List<(RoadTile Tile, RoadJunctionPath Path)> _paths = new();
        private readonly List<(RoadTile Tile, RoadApproach Approach)> _approaches = new();

        public void Write()
        {
            foreach (var t in r.Tiles)
            {
                foreach (var s in t.Segments) { _segment[s] = _segments.Count; _segments.Add((t, s)); }
                foreach (var j in t.Junctions) _cap[j] = _cap.Count;
                foreach (var tr in t.Transitions) _transition[tr] = _transition.Count;
                foreach (var p in t.JunctionPaths) _paths.Add((t, p));
                foreach (var a in t.Approaches) _approaches.Add((t, a));
            }
            BuildProgress.Enter(BuildProgress.Stage.Export);
            BuildCarGraph();

            w.WriteStartObject();
            w.WriteString("schema", "roadgen-json");
            w.WriteNumber("version", Version);
            w.WriteStartObject("origin");
            w.WriteNumber("e", r.OriginE);
            w.WriteNumber("n", r.OriginN);
            w.WriteEndObject();
            w.WriteStartArray("tiles");
            foreach (var t in r.Tiles) { w.WriteStartArray(); w.WriteNumberValue(t.Id.E); w.WriteNumberValue(t.Id.N); w.WriteEndArray(); }
            w.WriteEndArray();
            if (r.Profile != RulesProfileId.Switzerland) Rules(RulesProfile.Of(r.Profile));
            Enums();
            Junctions();
            Segments();
            Movers();
            Transitions();
            Caps();
            JunctionPaths();
            Approaches();
            Signals();
            Pxos();
            Plan();
            BuildProgress.Within(1, 2);
            Endpoints();
            LaneGraph();
            w.WriteEndObject();
        }

        // ---- helpers ----

        private void Num(string name, double v, int decimals = 2)
        {
            if (double.IsFinite(v)) w.WriteNumber(name, Math.Round(v, decimals));
            else w.WriteNull(name);
        }

        private void Num(double v, int decimals = 2)
        {
            if (double.IsFinite(v)) w.WriteNumberValue(Math.Round(v, decimals));
            else w.WriteNullValue();
        }

        /// <summary>
        /// A float as its shortest round-trip text: a reader turning it back into a float (JS <c>Math.fround</c>) has the very value,
        /// so the plan's clock (cycle, offset, interval bounds) gives the same aspects as <see cref="SignalPlan.State(int, double)"/>.
        /// </summary>
        private void Exact(string name, float v)
        {
            w.WritePropertyName(name);
            Exact(v);
        }

        private void Exact(float v)
        {
            if (float.IsFinite(v)) w.WriteRawValue(v.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            else w.WriteNullValue();
        }

        private void Xy(string name, RoadTile tile, double x, double z)
        {
            var (px, py) = r.Plan(tile, x, z);
            w.WriteStartArray(name);
            Num(px);
            Num(py);
            w.WriteEndArray();
        }

        /// <summary>An xyz array (tile-local) as a flat plan [x, y, x, y, ...] array.</summary>
        private void Points(string name, RoadTile tile, float[] xyz)
        {
            w.WriteStartArray(name);
            for (int i = 0; i + 2 < xyz.Length; i += 3)
            {
                var (px, py) = r.Plan(tile, xyz[i], xyz[i + 2]);
                Num(px);
                Num(py);
            }
            w.WriteEndArray();
        }

        private void PlanPoints(string name, List<(double X, double Y)> pts)
        {
            w.WriteStartArray(name);
            foreach (var (x, y) in pts) { Num(x); Num(y); }
            w.WriteEndArray();
        }

        private void Indices(string name, ushort[] idx)
        {
            w.WriteStartArray(name);
            foreach (ushort i in idx) w.WriteNumberValue(i);
            w.WriteEndArray();
        }

        private int SignalIndex(RoadTile tile, int local) => local < 0 || local >= tile.Signals.Count ? -1 : r.SignalBase[tile] + local;

        private void EnumTable<T>(string name) where T : struct, Enum
        {
            w.WriteStartObject(name);
            foreach (var v in Enum.GetValues<T>()) w.WriteNumber(Name(v), Convert.ToInt64(v, System.Globalization.CultureInfo.InvariantCulture));
            w.WriteEndObject();
        }

        // the rules profile's columns the sim reads (#2216; P5 of #2183 drives right on red and the minor four-way from them)
        private void Rules(RulesProfile p)
        {
            w.WriteStartObject("rules");
            w.WriteString("profile", p.Name);
            w.WriteString("signalHeads", Name(p.SignalHeads));
            w.WriteBoolean("rightTurnOnRed", p.RightTurnOnRed);
            w.WriteString("minorFourWay", Name(p.MinorFourWay));
            w.WriteString("centreLine", Name(p.CentreLine));
            w.WriteString("signs", Name(p.Signs));
            w.WriteStartObject("speeds");
            w.WriteNumber("urban", p.Speeds.Urban);
            w.WriteNumber("rural", p.Speeds.Rural);
            w.WriteNumber("trunk", p.Speeds.Trunk);
            w.WriteNumber("motorway", p.Speeds.Motorway);
            w.WriteEndObject();
            w.WriteString("zone", p.Zone.Iana);
            w.WriteEndObject();
        }

        private void Enums()
        {
            w.WriteStartObject("enums");
            EnumTable<RoadClass>("roadClass");
            EnumTable<RoadFlags>("roadFlags");
            EnumTable<RoadAttrFlags>("attrFlags");
            EnumTable<BikeKind>("bikeKind");
            EnumTable<SignalMoves>("moves");
            EnumTable<SignalAspect>("aspect");
            EnumTable<SignalGroupKind>("groupKind");
            EnumTable<CrossingHalf>("crossingHalf");
            EnumTable<ApproachLaneKind>("approachLaneKind");
            EnumTable<JunctionPathKind>("junctionPathKind");
            EnumTable<ConflictMover>("conflictMover");
            EnumTable<StripKind>("stripKind");
            EnumTable<PaintType>("paintType");
            EnumTable<PaintArrow>("paintArrow");
            EnumTable<AreaPropType>("areaType");
            EnumTable<SignalPoleFlags>("poleFlags");
            EnumTable<EndpointMode>("endpointMode");
            w.WriteEndObject();
        }

        // ---- junctions: the designed ones by name ----

        private void Junctions()
        {
            w.WriteStartArray("junctions");
            foreach (var p in r.Places)
            {
                w.WriteStartObject();
                w.WriteString("name", p.Name);
                w.WriteStartArray("at");
                Num(p.E - r.OriginE);
                Num(p.N - r.OriginN);
                w.WriteEndArray();
                // its lights: the signal nearest it within 150 m (the reverse of NameOf), -1 for an unlit one
                int best = -1;
                double bestD = 150 * 150;
                for (int k = 0; k < r.Signals.Count; k++)
                {
                    var (t, s) = r.Signals[k];
                    double de = t.Id.MinE + s.X - p.E, dn = t.Id.MaxN - s.Z - p.N;
                    if (de * de + dn * dn < bestD) (bestD, best) = (de * de + dn * dn, k);
                }
                w.WriteNumber("signal", best);
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }

        // ---- segments: every road and rail piece, with the lane offsets LaneGraph.Build works out for cars ----

        private static bool IsCarRoad(RoadSegment s) =>
            s.Class is RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp or RoadClass.Major or RoadClass.Road or RoadClass.Minor or RoadClass.Lane
            && (s.Flags & RoadFlags.Stairs) == 0;

        private static bool IsTramTrack(RoadSegment s) =>
            s.Class == RoadClass.Railway && (s.Flags & RoadFlags.Tramway) != 0 && (s.Flags & (RoadFlags.Disused | RoadFlags.Funicular)) == 0;

        private static bool IsRail(RoadSegment s) =>
            s.Class == RoadClass.Railway && (s.Flags & (RoadFlags.Disused | RoadFlags.Tramway)) == 0;

        /// <summary>A street riders use (LaneGraph.BuildRides): a car road, or a path or track.</summary>
        private static bool IsRide(RoadSegment s) => IsCarRoad(s) || s.Class is RoadClass.Path or RoadClass.Track;

        /// <summary>Where walkers go (LaneGraph.BuildWalks): a path or track, or a car road's sidewalk or separated path.</summary>
        private static bool IsWalk(RoadSegment s)
        {
            bool car = s.Class is RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp or RoadClass.Major or RoadClass.Road or RoadClass.Minor or RoadClass.Lane;
            if (s.Class is RoadClass.Path or RoadClass.Track) return true;
            var a = s.Attributes;
            return car && (a.Left.SidewalkDm > 0 || a.Right.SidewalkDm > 0 || a.Left.HasTrack || a.Right.HasTrack);
        }

        private void Side(string name, RoadSide s)
        {
            w.WriteStartObject(name);
            Num("sidewalk", s.SidewalkDm / 10.0);
            w.WriteString("bike", Name(s.Bike));
            Num("bikeWidth", s.BikeDm / 10.0);
            Num("kerb", s.KerbCm / 100.0);
            Num("verge", s.VergeDm / 10.0);
            Num("buffer", s.BufferDm / 10.0);
            Num("shiftStart", s.ShiftStartCm / 100.0);
            Num("shiftEnd", s.ShiftEndCm / 100.0);
            // (#2292) its bus lane: width and way in the drawing's frame (+1 along, -1 against)
            if (s.HasBusLane)
            {
                Num("busWidth", s.BusDm / 10.0);
                w.WriteNumber("busTravel", s.BusTravel);
            }
            w.WriteEndObject();
        }

        private void Segments()
        {
            w.WriteStartArray("segments");
            var transitionOf = new Dictionary<RoadSegment, RoadTransition>(ReferenceEqualityComparer.Instance);
            foreach (var t in r.Tiles) foreach (var tr in t.Transitions) transitionOf[tr.Segment] = tr;
            foreach (var (tile, seg) in _segments)
            {
                var at = seg.Attributes;
                w.WriteStartObject();
                w.WriteString("class", Name(seg.Class));
                w.WriteNumber("flags", (int)seg.Flags);
                w.WriteNumber("attrFlags", (int)at.Flags);
                Num("width", seg.Width);
                w.WriteNumber("oneWay", at.OneWay);
                w.WriteNumber("layer", at.Layer);
                w.WriteNumber("lanesFwd", at.LanesForward);
                w.WriteNumber("lanesBwd", at.LanesBackward);
                w.WriteNumber("priority", at.Priority);
                Side("left", at.Left);
                Side("right", at.Right);
                w.WriteNumber("transition", transitionOf.TryGetValue(seg, out var tr) ? _transition[tr] : -1);
                if (IsCarRoad(seg))
                {
                    // as LaneGraph.Build: each direction keeps to its rightmost lane, clear of a painted bike lane (#700); under 4.5 m
                    // the two share the road and keep 0.3 m right of the centreline
                    int back = Math.Max(1, (int)at.LanesBackward), fwd = Math.Max(1, (int)at.LanesForward);
                    bool shared = seg.Width < 4.5f;
                    // (#2292, as LaneGraph.Build since #1107: clear of the edges' bike and bus lanes; a one-way's car lanes beside its bus lane)
                    float leftBike = at.Left.EdgeLanes, rightBike = at.Right.EdgeLanes;
                    int oneWayLanes = Math.Max(1, (int)Math.Max(at.LanesForward, at.LanesBackward));
                    var (oneWayRight, oneWayLane) = (RoadCrossSection.RightLaneOffset(seg.Class, seg.Width, oneWayLanes), RoadCrossSection.LaneWidth(seg.Class));
                    if (at.OneWay != 0 && (at.Left.HasBusLane || at.Right.HasBusLane)) (oneWayRight, oneWayLane) = RoadCrossSection.OneWayBesideBus(at, seg.Width, oneWayLanes);
                    w.WriteStartObject("carLanes");
                    Num("rightLaneFwd", shared ? 0.3f : RoadCrossSection.TwoWayLaneOffset(seg.Width, rightBike, leftBike, fwd, back), 3);
                    Num("rightLaneBwd", shared ? 0.3f : RoadCrossSection.TwoWayLaneOffset(seg.Width, leftBike, rightBike, back, fwd), 3);
                    w.WriteNumber("lanesFwd", shared ? 1 : fwd);
                    w.WriteNumber("lanesBwd", shared ? 1 : back);
                    Num("laneWidth", at.OneWay != 0 ? oneWayLane
                        : shared ? 0f : RoadCrossSection.TwoWayLaneWidth(seg.Width, leftBike, rightBike, back, fwd), 3);
                    Num("rightLaneOneWay", oneWayRight, 3);
                    Num("speedKmh", LimitKmh(seg), 0);
                    w.WriteEndObject();
                }
                Points("points", tile, seg.Points);
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }

        // ---- movers: which records each kind's graph is built from ----

        private void Movers()
        {
            w.WriteStartObject("movers");
            foreach (var (kind, keep, pathKinds) in new (string, Func<RoadSegment, bool>, JunctionPathKind[])[]
            {
                ("car", IsCarRoad, [JunctionPathKind.Car]),
                ("rider", IsRide, [JunctionPathKind.Bike, JunctionPathKind.Path]),
                ("walker", IsWalk, []),
                ("tram", IsTramTrack, [JunctionPathKind.Tram]),
                ("train", IsRail, []),
            })
            {
                w.WriteStartObject(kind);
                w.WriteStartArray("segments");
                for (int i = 0; i < _segments.Count; i++)
                    if (_segments[i].Seg.PointCount >= 2 && keep(_segments[i].Seg)) w.WriteNumberValue(i);
                w.WriteEndArray();
                w.WriteStartArray("junctionPaths");
                for (int i = 0; i < _paths.Count; i++)
                    if (pathKinds.Contains(_paths[i].Path.Kind)) w.WriteNumberValue(i);
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndObject();
        }

        // ---- transitions (#818): the strips of a street changing cross-section ----

        private void Transitions()
        {
            w.WriteStartArray("transitions");
            foreach (var t in r.Tiles)
                foreach (var tr in t.Transitions)
                {
                    w.WriteStartObject();
                    w.WriteNumber("segment", _segment.TryGetValue(tr.Segment, out int s) ? s : -1);
                    w.WriteStartArray("stations");
                    foreach (float v in tr.Stations) Num(v);
                    w.WriteEndArray();
                    w.WriteStartArray("centre");
                    foreach (float v in tr.Centre) Num(v, 3);
                    w.WriteEndArray();
                    w.WriteNumber("anchor", tr.Anchor);
                    w.WriteStartArray("strips");
                    foreach (var strip in tr.Strips)
                    {
                        w.WriteStartObject();
                        w.WriteString("kind", Name(strip.Kind));
                        w.WriteNumber("id", strip.Id);
                        w.WriteNumber("travel", strip.Travel);
                        w.WriteNumber("moves", (int)strip.Moves);
                        w.WriteNumber("flags", (int)strip.Flags);
                        w.WriteStartArray("widths");
                        foreach (float v in strip.Widths) Num(v, 3);
                        w.WriteEndArray();
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
            w.WriteEndArray();
        }

        // ---- junction caps: the paved cores ----

        private void Caps()
        {
            w.WriteStartArray("caps");
            foreach (var t in r.Tiles)
                foreach (var j in t.Junctions)
                {
                    w.WriteStartObject();
                    w.WriteString("class", Name(j.Class));
                    w.WriteNumber("layer", j.Layer);
                    Points("points", t, j.Vertices);
                    Indices("triangles", j.Indices);
                    w.WriteEndObject();
                }
            w.WriteEndArray();
        }

        // ---- junction paths (#818 phase 5): lane to lane through a core ----

        private void End(string name, RoadTile tile, JunctionPathEnd e, (int Seg, bool AtEnd, int Path) joined)
        {
            w.WriteStartObject(name);
            Xy("at", tile, e.X, e.Z);
            Num("offset", e.Offset, 3);
            Joined(joined.Seg, joined.AtEnd, joined.Path);
            w.WriteEndObject();
        }

        private void JunctionPaths()
        {
            w.WriteStartArray("junctionPaths");
            for (int pi = 0; pi < _paths.Count; pi++)
            {
                var (tile, p) = _paths[pi];
                w.WriteStartObject();
                w.WriteString("kind", Name(p.Kind));
                w.WriteNumber("cap", _cap.TryGetValue(p.Junction, out int c) ? c : -1);
                w.WriteNumber("move", (int)p.Move);
                w.WriteNumber("signal", SignalIndex(tile, p.Signal));
                w.WriteNumber("group", p.Signal >= 0 ? p.Group : -1);
                Num("width", p.Width);
                Num("toWidth", p.ToWidth);
                End("from", tile, p.From, _pathFrom[pi]);
                End("to", tile, p.To, _pathTo[pi]);
                Points("points", tile, p.Points);
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }

        // ---- approaches (#353): the lanes before each stop line, with the group each move goes on ----

        /// <summary>The group a car turn goes on (the game's <c>Traffic.GroupFor</c>): its pocket's arrow, else the main head carrying it.</summary>
        private static int CarGroup(SignalPlan plan, int arm, SignalMoves turn)
        {
            int any = -1;
            for (int g = 0; g < plan.Groups.Count; g++)
            {
                var group = plan.Groups[g];
                if (group.Arm != arm || (group.Moves & turn) == 0) continue;
                if (group.Kind is SignalGroupKind.LeftArrow or SignalGroupKind.RightArrow) return g;
                if (group.Kind == SignalGroupKind.Car && any < 0) any = g;
            }
            return any;
        }

        /// <summary>The group a lane's move goes on: riders the arm's bike group with it (else the cars'), trams and buses their transit group (#1107; an Ontario kerb-side bus lane the cars', #2246).</summary>
        private static int LaneGroup(SignalPlan plan, int arm, ApproachLaneKind kind, SignalMoves turn)
        {
            var want = kind switch { ApproachLaneKind.Bike => SignalGroupKind.Bike, ApproachLaneKind.Tram or ApproachLaneKind.Bus => SignalGroupKind.Transit, _ => SignalGroupKind.Car };
            if (want != SignalGroupKind.Car)
            {
                for (int g = 0; g < plan.Groups.Count; g++)
                    if (plan.Groups[g].Arm == arm && plan.Groups[g].Kind == want && (want != SignalGroupKind.Transit || plan.Groups[g].Bus == (kind == ApproachLaneKind.Bus))
                        && (plan.Groups[g].Moves & turn) != 0) return g;
                // (a bus lane whose arm has no bus transit group at all, an Ontario kerb-side one: its buses go on the cars' groups, as
                // its junction paths do, #2246)
                if (want == SignalGroupKind.Transit && !(kind == ApproachLaneKind.Bus
                    && !plan.Groups.Any(x => x.Arm == arm && x is { Kind: SignalGroupKind.Transit, Bus: true }))) return -1;
            }
            return CarGroup(plan, arm, turn);
        }

        private void Approaches()
        {
            w.WriteStartArray("approaches");
            for (int ai = 0; ai < _approaches.Count; ai++)
            {
                var (tile, a) = _approaches[ai];
                int signal = SignalIndex(tile, a.Signal);
                var plan = signal >= 0 ? r.Signals[signal].Signal.Plan : null;
                w.WriteStartObject();
                Xy("stop", tile, a.X, a.Z);
                Num("heading", a.Heading, 4);
                w.WriteNumber("signal", signal);
                w.WriteNumber("arm", a.SignalArm);
                w.WriteNumber("banned", (int)a.Banned);
                w.WriteBoolean("allowBlock", a.AllowBlock);
                Num("laneCentre", a.LaneCentre, 3);
                // the road end it stops (#2085, LaneGraph.Attach): segment, end, and how far before that end its line lies
                Joined(_approachAt[ai].Seg, _approachAt[ai].AtEnd, -1);
                Num("stopBack", _approachAt[ai].Back);
                w.WriteStartArray("lanes");
                foreach (var l in a.Lanes)
                {
                    w.WriteStartObject();
                    w.WriteString("kind", Name(l.Kind));
                    Num("offset", l.Offset, 3);
                    Num("fullFrom", l.FullFrom);
                    Num("taperFrom", l.TaperFrom);
                    Num("stopBehind", l.StopBehind);
                    w.WriteNumber("moves", (int)l.Moves);
                    // per move bit: the group it goes on
                    w.WriteStartObject("groups");
                    foreach (var m in (ReadOnlySpan<SignalMoves>)[SignalMoves.Left, SignalMoves.Through, SignalMoves.Right])
                        if ((l.Moves & m) != 0) w.WriteNumber(Name(m), plan is null ? -1 : LaneGroup(plan, a.SignalArm, l.Kind, m));
                    w.WriteEndObject();
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }

        // ---- pedestrian crossovers (#2231): written only where a region has one ----

        private void Pxos()
        {
            if (!r.Tiles.Any(t => t.PointProps.Any(p => p.Type == PointPropType.Pxo))) return;
            w.WriteStartArray("pxos");
            foreach (var tile in r.Tiles)
                foreach (var p in tile.PointProps)
                {
                    if (p.Type != PointPropType.Pxo) continue;
                    w.WriteStartObject();
                    Xy("at", tile, p.X, p.Z);
                    // the walk line's direction in the plan (x east, y north) and its length kerb to kerb
                    Num("heading", Math.Atan2(Math.Cos(p.Heading), -Math.Sin(p.Heading)), 4);   // (Godot heading h faces (-sin h, cos h))
                    Num("length", p.Height);
                    w.WriteString("type", ((char)('A' + PxoVariant.Type(p.Variant) - 1)).ToString());
                    w.WriteBoolean("beacons", PxoVariant.HasBeacons(p.Variant));
                    Num("yieldLine", PxoRules.YieldLineM);
                    w.WriteEndObject();
                }
            w.WriteEndArray();
        }

        // ---- signals: plans, phases, conflicts, poles, and what each group controls ----

        private void Signals()
        {
            w.WriteStartArray("signals");
            for (int k = 0; k < r.Signals.Count; k++)
            {
                var (tile, s) = r.Signals[k];
                var plan = s.Plan;
                w.WriteStartObject();
                w.WriteString("name", r.NameOf(tile, s));
                Xy("at", tile, s.X, s.Z);
                Exact("cycle", plan.Cycle);
                Exact("offset", plan.Offset);
                w.WriteBoolean("pedestrianAmber", plan.PedestrianAmber);
                w.WriteBoolean("arrowPlates", plan.ArrowPlates);
                w.WriteBoolean("tramTHead", plan.TramTHead);
                w.WriteBoolean("conflictTimed", plan.ConflictTimed);
                w.WriteStartArray("arms");
                for (int a = 0; a < plan.Arms.Count; a++)
                {
                    var arm = plan.Arms[a];
                    w.WriteStartObject();
                    Num("heading", arm.Heading, 4);
                    w.WriteBoolean("in", arm.In);
                    w.WriteBoolean("out", arm.Out);
                    w.WriteNumber("rank", arm.Rank);
                    Num("speedKmh", arm.SpeedKmh, 1);
                    Num("crossing", arm.CrossingM);
                    w.WriteBoolean("pedestrians", arm.Pedestrians);
                    w.WriteBoolean("bikeRightOnRed", arm.BikeRightOnRed);
                    if (a * 3 + 2 < s.Stops.Length && !float.IsNaN(s.Stops[a * 3])) Xy("stop", tile, s.Stops[a * 3], s.Stops[a * 3 + 2]);
                    else w.WriteNull("stop");
                    w.WriteEndObject();
                }
                w.WriteEndArray();

                // which approach lanes (approach index, lane index) and junction paths each group controls
                var lanes = plan.Groups.Select(_ => new List<(int, int)>()).ToArray();
                for (int i = 0; i < _approaches.Count; i++)
                {
                    var (at, a) = _approaches[i];
                    if (SignalIndex(at, a.Signal) != k) continue;
                    for (int l = 0; l < a.Lanes.Count; l++)
                        foreach (var m in (ReadOnlySpan<SignalMoves>)[SignalMoves.Left, SignalMoves.Through, SignalMoves.Right])
                            if ((a.Lanes[l].Moves & m) != 0 && LaneGroup(plan, a.SignalArm, a.Lanes[l].Kind, m) is var g and >= 0 && !lanes[g].Contains((i, l)))
                                lanes[g].Add((i, l));
                }
                var paths = plan.Groups.Select(_ => new List<int>()).ToArray();
                for (int i = 0; i < _paths.Count; i++)
                    if (SignalIndex(_paths[i].Tile, _paths[i].Path.Signal) == k && _paths[i].Path.Group < paths.Length) paths[_paths[i].Path.Group].Add(i);
                var lines = plan.Groups.Select(_ => new List<int>()).ToArray();
                for (int i = 0; i < s.ConflictLines.Count; i++)
                    if (s.ConflictLines[i].Group < lines.Length) lines[s.ConflictLines[i].Group].Add(i);

                w.WriteStartArray("groups");
                for (int g = 0; g < plan.Groups.Count; g++)
                {
                    var group = plan.Groups[g];
                    w.WriteStartObject();
                    // (a transit group by its mode, #1107: "tram" as before the rename, "bus")
                    w.WriteString("kind", group.Kind == SignalGroupKind.Transit ? group.Bus ? "bus" : "tram" : Name(group.Kind));
                    w.WriteNumber("arm", group.Arm);
                    w.WriteNumber("moves", (int)group.Moves);
                    w.WriteString("half", Name(group.Half));
                    w.WriteNumber("qualifies", group.Qualifies);
                    w.WriteNumber("tramSide", group.TransitSide);
                    // (an Ontario BRT road's left on its own full arrow head, protected only: never "off", #2246; written only where set)
                    if (group.OwnHead) w.WriteBoolean("ownHead", true);
                    w.WriteStartArray("intervals");
                    foreach (var iv in group.Intervals)
                    {
                        w.WriteStartArray();
                        w.WriteStringValue(Name(iv.Aspect));
                        Exact(iv.From);
                        Exact(iv.To);
                        w.WriteEndArray();
                    }
                    w.WriteEndArray();
                    w.WriteStartArray("lanes");
                    foreach (var (ai, li) in lanes[g]) { w.WriteStartArray(); w.WriteNumberValue(ai); w.WriteNumberValue(li); w.WriteEndArray(); }
                    w.WriteEndArray();
                    w.WriteStartArray("junctionPaths");
                    foreach (int p in paths[g]) w.WriteNumberValue(p);
                    w.WriteEndArray();
                    w.WriteStartArray("conflictLines");
                    foreach (int l in lines[g]) w.WriteNumberValue(l);
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                w.WriteEndArray();

                Phases(plan);

                var lineIndex = new Dictionary<float[], int>(ReferenceEqualityComparer.Instance);
                w.WriteStartArray("conflictLines");
                for (int i = 0; i < s.ConflictLines.Count; i++)
                {
                    var l = s.ConflictLines[i];
                    lineIndex[l.Points] = i;
                    w.WriteStartObject();
                    w.WriteNumber("group", l.Group == RoadConflictLine.NoGroup ? -1 : l.Group);
                    w.WriteString("mover", Name(l.Mover));
                    Num("clearSpeed", l.ClearSpeed, 3);
                    Num("enterSpeed", l.EnterSpeed, 3);
                    Num("amber", l.Amber, 3);
                    Num("length", l.Length, 3);
                    Points("points", tile, l.Points);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteStartArray("conflictPairs");
                foreach (var p in s.ConflictPairs)
                {
                    w.WriteStartObject();
                    w.WriteNumber("ending", p.Ending);
                    w.WriteNumber("starting", p.Starting);
                    w.WriteString("endingMover", Name(p.EndingMover));
                    w.WriteString("startingMover", Name(p.StartingMover));
                    w.WriteNumber("endingLine", lineIndex.TryGetValue(p.EndingLine, out int el) ? el : -1);
                    w.WriteNumber("startingLine", lineIndex.TryGetValue(p.StartingLine, out int sl) ? sl : -1);
                    Num("clear", p.Clear, 3);
                    Num("enter", p.Enter, 3);
                    Num("clearSpeed", p.ClearSpeed, 3);
                    Num("enterSpeed", p.EnterSpeed, 3);
                    Num("length", p.Length, 3);
                    Num("amber", p.Amber, 3);
                    Num("time", p.Time, 3);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteStartArray("poles");
                foreach (var pole in s.Poles)
                {
                    w.WriteStartObject();
                    Xy("at", tile, pole.X, pole.Z);
                    w.WriteNumber("arm", pole.Arm);
                    w.WriteNumber("flags", (int)pole.Flags);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }

        /// <summary>
        /// The phase table: the cycle cut at every interval boundary of every group, each slice with the groups green in it (a plan
        /// read from a tile keeps no phases of its own, <see cref="SignalPlan.PhaseCount"/>: its groups' intervals carry them).
        /// </summary>
        private void Phases(SignalPlan plan)
        {
            var cuts = new SortedSet<double>();
            foreach (var g in plan.Groups)
                foreach (var iv in g.Intervals) { cuts.Add(Math.Round(iv.From, 3)); cuts.Add(Math.Round(iv.To, 3)); }
            cuts.Add(0);
            cuts.Add(Math.Round(plan.Cycle, 3));
            var list = cuts.Where(c => c >= 0 && c <= Math.Round(plan.Cycle, 3)).ToList();
            w.WriteStartArray("phases");
            for (int i = 0; i + 1 < list.Count; i++)
            {
                double mid = (list[i] + list[i + 1]) * 0.5;
                w.WriteStartObject();
                Num("from", list[i], 3);
                Num("to", list[i + 1], 3);
                w.WriteStartArray("green");
                for (int g = 0; g < plan.Groups.Count; g++)
                {
                    // the aspect at cycle time `mid`, the clock's offset taken out
                    var a = plan.State(g, mid - plan.Offset);
                    if (a is SignalAspect.Green or SignalAspect.FlashingAmber) w.WriteNumberValue(g);
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }

        // ---- the plan view: carriageway and side bands per segment, paint, area props ----

        private static List<(double X, double Y)> Normals(List<(double X, double Y)> line)
        {
            int n = line.Count;
            var normals = new List<(double, double)>(n);
            for (int i = 0; i < n; i++)
            {
                var a = line[Math.Max(0, i - 1)];
                var b = line[Math.Min(n - 1, i + 1)];
                double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
                normals.Add(len < 1e-9 ? (0, 0) : (dy / len, -dx / len));   // right of the drawing
            }
            return normals;
        }

        private void Band(string kind, int seg, List<(double X, double Y)> line, List<(double X, double Y)> normals, Func<int, (double From, double To)> span)
        {
            var left = new List<(double, double)>();
            var right = new List<(double, double)>();
            bool any = false;
            for (int i = 0; i < line.Count; i++)
            {
                var (from, to) = span(i);
                if (to - from > 0.01) any = true;
                left.Add((line[i].X + normals[i].X * from, line[i].Y + normals[i].Y * from));
                right.Add((line[i].X + normals[i].X * to, line[i].Y + normals[i].Y * to));
            }
            if (!any) return;
            right.Reverse();
            left.AddRange(right);
            w.WriteStartObject();
            w.WriteString("kind", kind);
            w.WriteNumber("segment", seg);
            PlanPoints("polygon", left);
            w.WriteEndObject();
        }

        private void Plan()
        {
            var transitionOf = new Dictionary<RoadSegment, RoadTransition>(ReferenceEqualityComparer.Instance);
            foreach (var t in r.Tiles) foreach (var tr in t.Transitions) transitionOf[tr.Segment] = tr;
            w.WriteStartObject("plan");

            // bands: polygons (left edge along the drawing, then the right edge back), offsets right of the drawing
            w.WriteStartArray("bands");
            for (int si = 0; si < _segments.Count; si++)
            {
                var (tile, seg) = _segments[si];
                if (seg.PointCount < 2 || seg.Class is RoadClass.Railway || seg.Class > RoadClass.Unknown) continue;
                var line = new List<(double X, double Y)>(seg.PointCount);
                for (int i = 0; i < seg.PointCount; i++) line.Add(r.Plan(tile, seg.Points[i * 3], seg.Points[i * 3 + 2]));
                var normals = Normals(line);
                var cum = new double[line.Count];
                for (int i = 1; i < line.Count; i++)
                    cum[i] = cum[i - 1] + Math.Sqrt((line[i].X - line[i - 1].X) * (line[i].X - line[i - 1].X) + (line[i].Y - line[i - 1].Y) * (line[i].Y - line[i - 1].Y));
                double total = Math.Max(1e-6, cum[^1]);
                if (transitionOf.TryGetValue(seg, out var tr))
                {
                    for (int k = 0; k < tr.Strips.Count; k++)
                    {
                        int kk = k;
                        Band(Name(tr.Strips[k].Kind), si, line, normals, i => tr.SpanAt(kk, cum[i]));
                    }
                    continue;
                }
                double half = seg.Width * 0.5;
                Band("carriageway", si, line, normals, _ => (-half, half));
                var at = seg.Attributes;
                foreach (var (side, sign) in new (RoadSide, double)[] { (at.Right, 1), (at.Left, -1) })
                {
                    // outward from the kerb: verge, separated path, buffer, sidewalk (as LaneGraph.BuildWalks steps over them)
                    double Off(int i, double extra) => sign * (half + side.ShiftAt(cum[i] / total) + extra);
                    double o = 0;
                    var bands = new List<(string Kind, double From, double To)>();
                    if (side.HasTrack)
                    {
                        bands.Add(("verge", o, o += side.VergeDm / 10.0));
                        bands.Add(("path", o, o += side.BikeDm / 10.0));
                        bands.Add(("buffer", o, o += side.BufferDm / 10.0));
                    }
                    else if (side.VergeDm > 0 && side.SidewalkDm > 0) bands.Add(("verge", o, o += side.VergeDm / 10.0));
                    if (side.SidewalkDm > 0) bands.Add(("sidewalk", o, o += side.SidewalkDm / 10.0));
                    foreach (var (kind, from, to) in bands)
                        if (to - from > 0.01)
                            Band(kind, si, line, normals, i => sign > 0 ? (Off(i, from), Off(i, to)) : (Off(i, to), Off(i, from)));
                }
            }
            w.WriteEndArray();

            // kerbs: the carriageway's edges on a side with a kerb (a street's raised sidewalk or path)
            w.WriteStartArray("kerbs");
            for (int si = 0; si < _segments.Count; si++)
            {
                var (tile, seg) = _segments[si];
                if (seg.PointCount < 2 || seg.Class is RoadClass.Railway || seg.Class > RoadClass.Unknown) continue;
                var line = new List<(double X, double Y)>(seg.PointCount);
                for (int i = 0; i < seg.PointCount; i++) line.Add(r.Plan(tile, seg.Points[i * 3], seg.Points[i * 3 + 2]));
                var normals = Normals(line);
                var cum = new double[line.Count];
                for (int i = 1; i < line.Count; i++)
                    cum[i] = cum[i - 1] + Math.Sqrt((line[i].X - line[i - 1].X) * (line[i].X - line[i - 1].X) + (line[i].Y - line[i - 1].Y) * (line[i].Y - line[i - 1].Y));
                var at = seg.Attributes;
                transitionOf.TryGetValue(seg, out var tr);
                foreach (var (side, right) in new (RoadSide, bool)[] { (at.Right, true), (at.Left, false) })
                {
                    if (side.KerbCm == 0) continue;
                    var pts = new List<(double, double)>(line.Count);
                    for (int i = 0; i < line.Count; i++)
                    {
                        double off = tr is not null ? (right ? tr.CarriagewayAt(cum[i]).Right : tr.CarriagewayAt(cum[i]).Left)
                            : (right ? 1 : -1) * seg.Width * 0.5;
                        pts.Add((line[i].X + normals[i].X * off, line[i].Y + normals[i].Y * off));
                    }
                    w.WriteStartObject();
                    w.WriteNumber("segment", si);
                    w.WriteString("side", right ? "right" : "left");
                    Num("height", side.KerbCm / 100.0);
                    PlanPoints("points", pts);
                    w.WriteEndObject();
                }
            }
            w.WriteEndArray();

            w.WriteStartArray("paint");
            foreach (var t in r.Tiles)
                foreach (var p in t.Paint)
                {
                    w.WriteStartObject();
                    w.WriteString("type", Name(p.Type));
                    w.WriteString("shape", p.Shape == PaintShape.Triangles ? "triangles" : "polyline");
                    w.WriteNumber("variant", p.Variant);
                    w.WriteString("rgba", p.Rgba.ToString("x8", System.Globalization.CultureInfo.InvariantCulture));
                    Num("width", p.Width, 3);
                    Num("dash", p.Dash, 3);
                    Num("gap", p.Gap, 3);
                    Points("points", t, p.Vertices);
                    if (p.Shape == PaintShape.Triangles) Indices("triangles", p.Indices);
                    w.WriteEndObject();
                }
            w.WriteEndArray();

            w.WriteStartArray("areas");
            foreach (var t in r.Tiles)
                foreach (var a in t.AreaProps)
                {
                    w.WriteStartObject();
                    w.WriteString("type", Name(a.Type));
                    w.WriteNumber("variant", a.Variant);
                    Num("height", a.Height, 3);
                    Points("points", t, a.Vertices);
                    Indices("triangles", a.Indices);
                    w.WriteEndObject();
                }
            w.WriteEndArray();
            w.WriteEndObject();
        }

        // ---- traffic endpoints (#1134) ----

        private void Endpoints()
        {
            w.WriteStartArray("endpoints");
            foreach (var e in r.Endpoints)
            {
                w.WriteStartObject();
                w.WriteNumber("id", e.Id);
                w.WriteString("mode", Name(e.Mode));
                w.WriteStartArray("at");
                Num(e.E - r.OriginE);
                Num(e.N - r.OriginN);
                w.WriteEndArray();
                Num("heading", e.Heading, 4);
                w.WriteBoolean("generates", e.Generates);
                w.WriteBoolean("destination", e.Destination);
                Num("perMinute", e.PerMinute, 3);
                w.WriteStartArray("shares");
                foreach (var (to, weight) in e.Shares) { w.WriteStartArray(); w.WriteNumberValue(to); Num(weight, 3); w.WriteEndArray(); }
                w.WriteEndArray();
                w.WriteString("junction", e.Junction);
                w.WriteString("arm", e.Arm);
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }
    }
}
