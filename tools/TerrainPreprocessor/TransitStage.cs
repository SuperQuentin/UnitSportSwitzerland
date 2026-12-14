using System.Diagnostics;
using System.Globalization;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// <c>--transit</c> (#2064): town bus lines (<c>--transit-line agency:number</c>, repeatable, or a <c>--transit-lines</c> file, MapSetup's
/// <c>docs/data/transit_lines.txt</c>: the lines whose stops lie in the region) into <c>&lt;chunks&gt;/transit_lines.json</c> (<see cref="TransitLineFile"/>),
/// what the game's timetabled buses run on and RoadGen's bus stop signs stand at.
/// <list type="number">
/// <item>GTFS (<see cref="Gtfs"/>): the line's trips on one weekday, the hour from <c>--gtfs-hour</c>, one pattern per direction.</item>
/// <item>OSM (<see cref="PbfReader"/>, two passes): the <c>route=bus</c> relations with the line's <c>ref</c>, their ways chained
/// (<see cref="BusRoute.Chain"/>); each GTFS pattern takes the relation that passes nearest its stops in their order.</item>
/// <item>swissTLM3D: the road lines along the path, the path moved onto them (<see cref="BusRoute.OntoRoads"/>), the stops placed
/// along it and the route cut from the first stop to the last.</item>
/// </list>
/// Positions are written as Earth positions (LV95 with its LHN95 height through <see cref="SwissGeodesy.ToEcef"/>), so the LV95
/// and the cube builds share the file (<c>--cube-out REGION</c> instead of <c>--out</c>: the heights off a cube region's leaves,
/// the file into it, where its network stage reads it). Other lines in the file are kept; one of the same id is replaced.
/// <c>--transit-check</c> is the self-check (synthetic feed and roads, the file's round trip).
/// </summary>
public static partial class TransitStage
{
    public static bool Wants(IReadOnlyList<string> args) => args.Contains("--transit") || args.Contains("--transit-check");

    public static int Run(IReadOnlyList<string> args)
    {
        if (args.Contains("--transit-check"))
        {
            // with --out: the region's file too (or --transit-file's), its train stops against the region's stations (#76)
            int at = args.ToList().IndexOf("--out");
            int ft = args.ToList().IndexOf("--transit-file");
            int self = SelfCheck();
            if (at < 0 || at + 1 >= args.Count) return self;
            string checkedFile = ft >= 0 && ft + 1 < args.Count ? args[ft + 1] : Path.Combine(args[at + 1], TransitLineFile.FileName);
            return Math.Max(self, Math.Max(CheckFile(checkedFile), CheckTrainStops(checkedFile, args[at + 1])));
        }
        string? outDir = null, gtfs = null, osm = null, tlm = null, listFile = null, file = null, temp = null;
        var named = new List<string>();
        string osmOperator = "";
        bool cube = false;
        int date = 0, hour = 10, jobs = Math.Max(1, Environment.ProcessorCount / 2);
        for (int i = 0; i < args.Count; i++)
            switch (args[i])
            {
                case "--out" when i + 1 < args.Count: outDir = args[++i]; break;
                // a cube region (#1507): the heights from its leaves, the file into it
                case "--cube-out" when i + 1 < args.Count: outDir = args[++i]; cube = true; break;
                case "--gtfs" when i + 1 < args.Count: gtfs = args[++i]; break;
                case "--osm" when i + 1 < args.Count: osm = args[++i]; break;
                case "--tlm" when i + 1 < args.Count: tlm = args[++i]; break;
                case "--transit-line" when i + 1 < args.Count: named.Add(args[++i]); break;
                case "--transit-lines" when i + 1 < args.Count: listFile = args[++i]; break;
                case "--transit-file" when i + 1 < args.Count: file = args[++i]; break;
                // where --osm-overlay and --tram-stops wrote the tram stops (#2070); default <out>_temp
                case "--temp" when i + 1 < args.Count: temp = args[++i]; break;
                case "--osm-operator" when i + 1 < args.Count: osmOperator = args[++i]; break;
                case "--gtfs-date" when i + 1 < args.Count: date = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--gtfs-hour" when i + 1 < args.Count: hour = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--jobs" when i + 1 < args.Count: jobs = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--transit": break;
                default:
                    Console.Error.WriteLine($"--transit: unknown argument {args[i]}");
                    return 2;
            }
        if (outDir == null || gtfs == null || osm == null || tlm == null || (named.Count == 0 && listFile == null))
        {
            Console.Error.WriteLine("--transit requires --out <chunks> (or --cube-out <region>) --gtfs <gtfs zip> --osm <switzerland .osm.pbf> --tlm <swisstlm3d .gpkg> "
                + "and --transit-line <agency id or name>:<line> (repeatable) or --transit-lines <file> "
                + "[--gtfs-date yyyymmdd] [--gtfs-hour H] [--osm-operator text] [--transit-file F]");
            return 2;
        }
        try
        {
            var keys = named.Select(Gtfs.LineKey.Parse).ToList();
            if (listFile != null) keys.AddRange(Gtfs.ReadList(listFile));
            keys = keys.Distinct().ToList();
            // a listed line outside the region is skipped; a line named on the command line must build
            bool strict = listFile == null;
            HashSet<TileId> region;
            GeoInput geo;
            if (cube)
            {
                var leaves = new BuiltLeaves(outDir);
                (geo, region) = (leaves.Geo, leaves.Tiles.ToHashSet());
            }
            else
            {
                var manifest = Path.Combine(outDir, "manifest.json");
                region = File.Exists(manifest) ? TerrainManifest.FromJson(File.ReadAllText(manifest)).Tiles.Select(t => t.Id).ToHashSet() : [];
                geo = GeoInput.Over(outDir);
            }
            var tramStops = ReadTramStopPoints(temp ?? outDir.TrimEnd('/', '\\') + "_temp");
            // boats (#379): the region's water and landings
            var shore = new Lazy<(IShoreSampler, List<Landing>)>(() => (cube ? new BuiltLeaves(outDir) : new LandingStage.TileSampler(outDir, region),
                File.Exists(Path.Combine(outDir, LandingIndex.FileName)) ? LandingIndex.FromJson(File.ReadAllText(Path.Combine(outDir, LandingIndex.FileName))).Landings : []));
            var (built, failed) = Build(geo, region, gtfs, osm, tlm, keys, date, hour, osmOperator, jobs, strict, tramStops, shore);
            if (failed) return 1;
            string path = file ?? Path.Combine(outDir, TransitLineFile.FileName);
            var existing = File.Exists(path) ? TransitLineFile.FromJson(File.ReadAllText(path)) : new TransitLineFile();
            foreach (var line in built)
            {
                existing.Lines.RemoveAll(l => l.Id == line.Id);
                existing.Lines.Add(line);
            }
            existing.Lines.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            // the stops' lines and busyness across the whole file
            TransitLineFile.Link(existing.Lines);
            existing.Version = TransitLineFile.CurrentVersion;
            if (built.Count > 0 || File.Exists(path)) existing.Write(path);
            Console.WriteLine($"[transit] {built.Count} of {keys.Count} lines built ({string.Join(", ", built.Select(l => $"{l.Id}: {l.Patterns.Count} patterns, {l.Trips.Count} trips every {l.PeriodS / 60} min"))}) -> {path}");
            return 0;
        }
        catch (Exception ex) when (ex is InvalidDataException or FormatException)
        {
            Console.Error.WriteLine($"--transit: {ex.Message}");
            return 1;
        }
    }

    private static readonly HashSet<string> RelationTags = ["type", "route", "ref", "network", "operator", "from", "to", "name", "colour"];

    /// <summary>A line is built when at least this share of its stops lie in the region's tiles; a listed line with fewer is skipped.</summary>
    private const double InRegionShare = 0.8;

    /// <summary>
    /// The lines <paramref name="keys"/>: one GTFS pass, one OSM relation pass and one ways pass for all of them, the TLM road
    /// lines along every path. A line whose stops lie mostly off <paramref name="region"/>, or that cannot be built, is skipped
    /// with its reason (or, <paramref name="strict"/>, fails the run).
    /// </summary>
    private static (List<TransitLine> Lines, bool Failed) Build(GeoInput geo, HashSet<TileId> region, string gtfsZip, string pbf, string tlmGpkg,
        List<Gtfs.LineKey> keys, int date, int hour, string osmOperator, int jobs, bool strict, List<(double E, double N)> tramStops,
        Lazy<(IShoreSampler Shore, List<Landing> Landings)> shore)
    {
        var clock = Stopwatch.StartNew();
        void Log(string s) => Console.WriteLine($"[transit {clock.Elapsed.TotalSeconds,5:F0} s] {s}");
        var built = new List<TransitLine>();
        bool failed = false;
        void Skip(Gtfs.LineKey k, string why)
        {
            Log($"{k}: {(strict ? "FAILED" : "skipped")}, {why}");
            if (strict) failed = true;
        }

        // 1. the GTFS hour of every line
        var feeds = Gtfs.ReadMany(gtfsZip, keys, Log);
        int boatDate = date != 0 ? date : BoatDate;
        if (date == 0) date = Gtfs.TypicalDate(feeds.OfType<Gtfs.LineFeed>().Select(f => f.FeedStart).FirstOrDefault());
        var todo = new List<(Gtfs.LineKey Key, Gtfs.LineFeed Feed, Gtfs.HourResult Hour, List<List<(double E, double N)>> Stops, TransitMode Mode, string OsmRoute)>();
        var trains = new List<(Gtfs.LineKey Key, Gtfs.LineFeed Feed, Gtfs.HourResult Hour)>();
        for (int k = 0; k < keys.Count; k++)
        {
            if (feeds[k] is not { } feed) { Skip(keys[k], "not in the feed"); continue; }
            if (Gtfs.ModeOf(feed.RouteType) is not var (mode, osmRoute)) { Skip(keys[k], $"GTFS route_type {feed.RouteType} is not a mode this step builds"); continue; }
            if (mode == TransitMode.Boat)
            {
                // a boat line's whole day (#379): CGN runs a few boats a day, not a clockface hour
                var day = Gtfs.Window(feed, boatDate, 0, 86400);
                Log($"{keys[k]} on {boatDate}, the whole day: {day.TripsRunning} trips run, {day.TripsOtherPattern} on another pattern left out; {day.Patterns.Count} patterns");
                if (day.Patterns.Count == 0) { Skip(keys[k], "no boats that day"); continue; }
                var boatStops = day.Patterns.Select(p => p.Stops.Select(s => geo.ToLv95(s.Lat, s.Lon)).ToList()).ToList();
                if (BuildBoatLine(keys[k], feed, day, boatStops, shore.Value.Shore, shore.Value.Landings, $"GTFS {Path.GetFileName(gtfsZip)} {boatDate}, whole day", Log, out string? whyBoat)
                    is not { } boat) { Skip(keys[k], whyBoat ?? "not built"); continue; }
                if (TransitLineFile.Validate(boat) is { Count: > 0 } wrongBoat) { Skip(keys[k], string.Join("; ", wrongBoat)); continue; }
                built.Add(boat);
                continue;
            }
            // a train (#76): only the route rows stopping in the region (short names repeat across the country)
            if (mode == TransitMode.Train) feeds[k] = feed = InRegionRows(geo, region, keys[k], feed, Log);
            var hr = Gtfs.Hour(feed, date, hour);
            Log($"{keys[k]} on {date} {hour:00}:00-{hour + 1:00}:00: {hr.TripsRunning} trips run that day, {hr.TripsInHour} leave in the hour, "
                + $"{hr.TripsOtherPattern} on another pattern left out; {hr.Patterns.Count} patterns");
            if (hr.Patterns.Count == 0) { Skip(keys[k], "no trips in that hour"); continue; }
            // a train (#76): its stops in the region, its route on the TLM rail axes, no OSM
            if (mode == TransitMode.Train) { trains.Add((keys[k], feed, hr)); continue; }
            var stops = hr.Patterns.Select(p => p.Stops.Select(s => geo.ToLv95(s.Lat, s.Lon)).ToList()).ToList();
            var all = stops.SelectMany(s => s).ToList();
            double inside = all.Count(p => region.Contains(TileId.FromLv95(p.E, p.N))) / (double)all.Count;
            if (inside < InRegionShare) { Skip(keys[k], $"{inside:P0} of its stops in the region"); continue; }
            todo.Add((keys[k], feed, hr, stops, mode, osmRoute));
        }
        if (trains.Count > 0)
            foreach (var (k, line, why) in BuildTrains(geo, region, tlmGpkg, trains, $"GTFS {Path.GetFileName(gtfsZip)} {date} {hour:00}:00", Log))
            {
                if (line is null) { Skip(k, why ?? "not built"); continue; }
                if (TransitLineFile.Validate(line) is { Count: > 0 } wrongTrain) { Skip(k, string.Join("; ", wrongTrain)); continue; }
                built.Add(line);
            }
        if (todo.Count == 0) return (built, failed);   // boats and trains only: no OSM relations to read

        // 2. the OSM relations of the lines, then their ways and nodes, near their stops
        var wanted = todo.Select(t => (t.OsmRoute, t.Key.ShortName)).ToHashSet();
        // a trolleybus line (#1107) is a bus line in GTFS and a route=trolleybus relation in OSM
        foreach (var t in todo.Where(t => t.OsmRoute == "bus").ToList()) wanted.Add(("trolleybus", t.Key.ShortName));
        var rels = PbfReader.Read(pbf, jobs, new PbfReader.Filter
        {
            KeepNode = (_, _) => false, KeepWay = _ => false, WayTags = new HashSet<string>(),
            KeepRelation = t => t.GetValueOrDefault("type") == "route" && wanted.Contains((t.GetValueOrDefault("route", ""), t.GetValueOrDefault("ref", "")))
                && (osmOperator.Length == 0 || (t.GetValueOrDefault("operator", "") + " " + t.GetValueOrDefault("network", "")).Contains(osmOperator, StringComparison.OrdinalIgnoreCase)),
            RelationTags = RelationTags,
        }).Relations;
        var allStops = todo.SelectMany(t => t.Stops.SelectMany(s => s)).ToList();
        double minE = allStops.Min(p => p.E) - 2000, maxE = allStops.Max(p => p.E) + 2000, minN = allStops.Min(p => p.N) - 2000, maxN = allStops.Max(p => p.N) + 2000;
        var wayIds = rels.SelectMany(r => r.Members).Where(m => m.Type == PbfReader.MemberType.Way).Select(m => m.Ref).ToHashSet();
        Log($"OSM: {rels.Count} route relations for {wanted.Count} lines; reading their {wayIds.Count:N0} ways...");
        var (la0, lo0) = GeoInput.ToLatLon(minE, minN);
        var (la1, lo1) = GeoInput.ToLatLon(maxE, maxN);
        var data = PbfReader.Read(pbf, jobs, new PbfReader.Filter
        {
            KeepNode = (lat, lon) => lat >= la0 - 0.01 && lat <= la1 + 0.01 && lon >= lo0 - 0.01 && lon <= lo1 + 0.01,
            KeepWay = _ => false, KeepWayId = wayIds.Contains, WayTags = new HashSet<string> { "highway" },
            // the stops' platform nodes, for their shelter and bench (the stop furniture, #2071)
            KeepTaggedNode = t => t.GetValueOrDefault("highway") == "bus_stop" || t.GetValueOrDefault("public_transport") == "platform",
            NodeTags = new HashSet<string> { "highway", "public_transport", "shelter", "bench" },
        });
        var platforms = data.TaggedNodes.Select(t => (Pos: geo.ToLv95(t.Lat, t.Lon), t.Tags)).ToList();
        var wayRefs = data.Ways.ToDictionary(w => w.Id, w => w.Refs);
        var nodeCache = new Dictionary<long, (double E, double N)>();
        (double E, double N)? Position(long id)
        {
            if (nodeCache.TryGetValue(id, out var p)) return p;
            if (!data.Nodes.TryGetValue(id, out var ll)) return null;
            return nodeCache[id] = geo.ToLv95(ll.Lat, ll.Lon);
        }
        var paths = new List<(PbfReader.Relation Rel, double[] E, double[] N, bool[] Bridged)>();
        foreach (var r in rels)
        {
            var ways = r.Members.Where(m => m.Type == PbfReader.MemberType.Way && m.Role is "" or "forward" or "backward" && wayRefs.ContainsKey(m.Ref))
                .Select(m => wayRefs[m.Ref]).ToList();
            var gaps = new HashSet<long>();
            var ids = BusRoute.Chain(ways, Position, gaps);
            // a node missing from the extract is a gap too: the jump past it is a guess
            var nodes = new List<(double E, double N)>();
            var bridged = new List<bool>();
            bool missed = false;
            foreach (long id in ids)
            {
                if (Position(id) is not { } q) { missed = true; continue; }
                if (nodes.Count > 0) bridged.Add(missed);
                missed = gaps.Contains(id);
                nodes.Add(q);
            }
            if (nodes.Count < 2 || nodes.All(p => p.E < minE || p.E > maxE || p.N < minN || p.N > maxN)) continue;
            paths.Add((r, nodes.Select(p => p.E).ToArray(), nodes.Select(p => p.N).ToArray(), bridged.ToArray()));
        }

        // 3. the TLM roads (buses) and tram tracks (trams, #2070) along the paths
        var near = new HashSet<TileId>();
        foreach (var (_, e, n, _) in paths)
            for (int i = 0; i < e.Length; i++) near.Add(TileId.FromLv95(e[i], n[i]));
        bool buses = todo.Any(t => t.Mode == TransitMode.Bus), trams = todo.Any(t => t.Mode == TransitMode.Tram);
        var roads = near.Count == 0 || !buses ? [] : OsmOverlay.LoadTlm(tlmGpkg, new TileRegion(near, 200))
            .Where(l => l.Z is not null).Select(l => new BusRoute.RoadLine(l.E, l.N, l.Z!, l.HalfWidth)).ToList();
        var tracks = near.Count == 0 || !trams ? [] : LoadTramTracks(tlmGpkg, new TileRegion(near, 200));
        Log($"TLM: {roads.Count:N0} road lines, {tracks.Count:N0} tram tracks over {near.Count} tiles; {tramStops.Count:N0} tram stop points");

        foreach (var t in todo)
        {
            var mine = paths.Where(p => p.Rel.Tags.GetValueOrDefault("ref") == t.Key.ShortName
                && (p.Rel.Tags.GetValueOrDefault("route") == t.OsmRoute || t.OsmRoute == "bus" && p.Rel.Tags.GetValueOrDefault("route") == "trolleybus")).ToList();
            if (mine.Count == 0) { Skip(t.Key, $"no OSM route={t.OsmRoute} relation ref={t.Key.ShortName} near its stops"); continue; }
            var line = BuildLine(geo, t.Key, t.Feed, t.Hour, t.Stops, t.Mode, mine, t.Mode == TransitMode.Tram ? tracks : roads, platforms,
                t.Mode == TransitMode.Tram ? tramStops : null, $"GTFS {Path.GetFileName(gtfsZip)} {date} {hour:00}:00", Log, out string? why);
            if (line is null) { Skip(t.Key, why ?? "not built"); continue; }
            if (TransitLineFile.Validate(line) is { Count: > 0 } wrong) { Skip(t.Key, string.Join("; ", wrong)); continue; }
            built.Add(line);
        }
        return (built, failed);
    }

    /// <summary>One line from its GTFS hour and its OSM paths along <paramref name="roads"/>; null (and why) when a stop is off every route.</summary>
    private static TransitLine? BuildLine(GeoInput geo, Gtfs.LineKey key, Gtfs.LineFeed feed, Gtfs.HourResult hourResult, List<List<(double E, double N)>> stopsLv95,
        TransitMode mode, List<(PbfReader.Relation Rel, double[] E, double[] N, bool[] Bridged)> paths, List<BusRoute.RoadLine> roads,
        List<((double E, double N) Pos, Dictionary<string, string> Tags)> platforms, List<(double E, double N)>? stopPoints, string source,
        Action<string> Log, out string? why)
    {
        why = null;
        var result = new TransitLine
        {
            Id = $"{Gtfs.Slug(feed.Agency)}-{key.ShortName}", Number = key.ShortName, Operator = feed.Agency, Mode = mode,
            Colour = feed.Colour, TextColour = feed.TextColour,
            // a bus line whose OSM route is a trolleybus's: its buses run under wire (#1107)
            Trolleybus = mode == TransitMode.Bus && paths.Any(p => p.Rel.Tags.GetValueOrDefault("route") == "trolleybus"),
            Source = $"{source}; route (c) OpenStreetMap contributors, ODbL; {(mode == TransitMode.Tram ? "tram tracks" : "roads")} swissTLM3D",
        };
        for (int pi = 0; pi < hourResult.Patterns.Count; pi++)
        {
            var hp = hourResult.Patterns[pi];
            var stops = stopsLv95[pi];
            var (rel, pe, pn, pb) = paths.OrderBy(p => BusRoute.Fit(p.E, p.N, stops)).First();
            double fit = BusRoute.Fit(pe, pn, stops);
            if (result.Colour.Length == 0) result.Colour = TransitColours.Normalise(rel.Tags.GetValueOrDefault("colour"));
            var mapped = BusRoute.OntoRoads(pe, pn, roads, pb);
            int onRoad = mapped.Count(p => p.OnRoad);
            var me = mapped.Select(p => p.E).ToList();
            var mn = mapped.Select(p => p.N).ToList();
            // a tram stops where RoadGen stood its tram stop sign (#1057): at the tram stop point nearest the GTFS platform
            var at = stopPoints is null ? stops : stops.Select(s => NearestWithin(stopPoints, s, TramStopMatch) ?? s).ToList();
            int matched = stopPoints is null ? 0 : at.Where((p, i) => p != stops[i]).Count();
            var placed = BusRoute.PlaceStops(me, mn, at);
            // the side is the platform's, wherever the stop point is
            var sides = stopPoints is null ? placed : BusRoute.PlaceStops(me, mn, stops);
            if (stopPoints is not null) Log($"  {matched} of {stops.Count} stops at a tram stop point within {TramStopMatch} m");
            int missing = placed.Count(p => p is null);
            Log($"{key} pattern {pi} to {hp.Headsign}: relation {rel.Id} \"{rel.Tags.GetValueOrDefault("name", "")}\" (stops {fit:F1} m off it on average), "
                + $"{mapped.Count} points, {100.0 * onRoad / Math.Max(1, mapped.Count):F1}% on TLM lines; {hp.Stops.Count} stops, {missing} not on it; {hp.Trips.Count} trips");
            for (int s = 0; s < placed.Count; s++) if (placed[s] is null) Log($"  stop {s} {hp.Stops[s].Name} ({stops[s].E:F0}, {stops[s].N:F0}) not on the route: left out");
            if (placed.Count - missing < Math.Max(2, Math.Ceiling(placed.Count * InRegionShare)))
            {
                why = $"pattern {pi}: {missing} of {placed.Count} stops off the OSM route (check relation {rel.Id})";
                return null;
            }
            // a stop the route does not pass (a detour that day, a relation out of date) is left out, its times with it
            if (missing > 0)
            {
                var kept = Enumerable.Range(0, placed.Count).Where(i => placed[i] is not null).ToList();
                sides = kept.Select(i => sides[i]).ToList();
                (hp, stops, placed) = Gtfs.KeepStops(hp, stops, placed);
            }
            double first = placed[0]!.Value.DistanceM, last = placed[^1]!.Value.DistanceM;
            var cut = BusRoute.Cut(mapped, first, last);
            var pattern = new TransitPattern { Headsign = hp.Headsign };
            double d = 0;
            var cum = new double[cut.Count];
            for (int i = 0; i < cut.Count; i++)
            {
                var p = cut[i];
                if (i > 0) d += Math.Sqrt((p.E - cut[i - 1].E) * (p.E - cut[i - 1].E) + (p.N - cut[i - 1].N) * (p.N - cut[i - 1].N));
                cum[i] = Math.Round(d, 2);
                double z = double.IsNaN(p.Z) ? geo.Ground(p.E, p.N) : p.Z;
                if (double.IsNaN(z)) z = SwissGeodesy.GroundH - 50;
                pattern.Route.Add(new TransitRoutePoint(SwissGeodesy.ToEcef(p.E, p.N, z), Math.Round(d, 2)));
            }
            pattern.Spans = BusRoute.Spans(cut, cum);
            var bad = pattern.Spans.Where(s => s.Match != TransitMatch.Matched).ToList();
            Log($"  spans: {pattern.Spans.Count}, {bad.Where(s => s.Match == TransitMatch.Bridged).Sum(s => s.ToM - s.FromM):F0} m bridged, "
                + $"{bad.Where(s => s.Match == TransitMatch.OffRoad).Sum(s => s.ToM - s.FromM):F0} m off road");
            double maxOff = 0;
            for (int s = 0; s < hp.Stops.Count; s++)
            {
                var q = placed[s]!.Value;
                maxOff = Math.Max(maxOff, q.OffsetM);
                if (q.OffsetM > 20 || q.Side < 0) Log($"  stop {s} {hp.Stops[s].Name}: platform {q.OffsetM:F1} m {(q.Side < 0 ? "left" : "right")} of the route");
                var (se, sn) = stops[s];
                double g = geo.Ground(se, sn);
                // OSM's platform node for it: the nearest within PlatformReach of the GTFS platform
                var osmPlatform = platforms.Where(x => Math.Sqrt((x.Pos.E - se) * (x.Pos.E - se) + (x.Pos.N - sn) * (x.Pos.N - sn)) < PlatformReach)
                    .OrderBy(x => (x.Pos.E - se) * (x.Pos.E - se) + (x.Pos.N - sn) * (x.Pos.N - sn)).Select(x => new { x.Tags }).FirstOrDefault();
                pattern.Stops.Add(new TransitStop
                {
                    Id = hp.Stops[s].Place, Name = hp.Stops[s].Name, DistanceM = Math.Round(q.DistanceM - first, 2), Side = sides[s]?.Side ?? 1,
                    Platform = hp.Stops[s].Platform, PlatformId = hp.Stops[s].Id,
                    Shelter = OsmYesNo(osmPlatform?.Tags, "shelter"), Bench = OsmYesNo(osmPlatform?.Tags, "bench"),
                    Pos = SwissGeodesy.ToEcef(se, sn, double.IsNaN(g) ? SwissGeodesy.GroundH - 50 : g),
                });
            }
            Log($"  OSM platforms: {pattern.Stops.Count(x => x.Shelter == "yes")} with a shelter, {pattern.Stops.Count(x => x.Shelter == "no")} without, "
                + $"{pattern.Stops.Count(x => x.Shelter.Length == 0)} unknown; benches {pattern.Stops.Count(x => x.Bench == "yes")} yes, {pattern.Stops.Count(x => x.Bench == "no")} no");
            Log($"  route {d:F0} m from {hp.Stops[0].Name} to {hp.Stops[^1].Name}; platforms at most {maxOff:F1} m off it, "
                + $"{pattern.Stops.Count(s => s.Side < 0)} on the left");
            result.Patterns.Add(pattern);
            foreach (var t in hp.Trips)
                result.Trips.Add(new TransitTrip { Pattern = pi, StartS = t.StartS, ArriveS = t.ArriveS, DepartS = t.DepartS, GtfsTripId = t.Id, Headsign = t.Headsign });
        }
        result.Name = string.Join(" - ", result.Patterns.Select(p => p.Headsign).Reverse());
        result.Trips.Sort((a, b) => a.Pattern != b.Pattern ? a.Pattern.CompareTo(b.Pattern) : a.StartS.CompareTo(b.StartS));
        return result;
    }

    /// <summary>A tram stop point (<c>osm_tram_stops.tsv</c>, <c>tram_stops.tsv</c>) this close to a GTFS platform is that stop's (m).</summary>
    private const double TramStopMatch = 40;

    private static (double E, double N)? NearestWithin(List<(double E, double N)> points, (double E, double N) at, double reach)
    {
        (double E, double N)? best = null;
        double bestD = reach;
        foreach (var p in points)
        {
            double d = Math.Sqrt((p.E - at.E) * (p.E - at.E) + (p.N - at.N) * (p.N - at.N));
            if (d < bestD) (bestD, best) = (d, p);
        }
        return best;
    }

    /// <summary>
    /// The tram stop points RoadGen stands its tram stop signs at (#1057): OSM's (<c>osm_tram_stops.tsv</c>, <c>--osm-overlay</c>) and
    /// swissTLM3D's (<c>tram_stops.tsv</c>, <c>--tram-stops</c>) in <paramref name="temp"/>, LV95; none when neither is there.
    /// </summary>
    public static List<(double E, double N)> ReadTramStopPoints(string temp)
    {
        var points = new List<(double E, double N)>();
        foreach (var name in new[] { TramStopStage.OsmFileName, TramStopStage.FileName })
        {
            string path = Path.Combine(temp, name);
            if (!File.Exists(path)) continue;
            foreach (var line in File.ReadLines(path))
            {
                if (line.StartsWith('#') || line.StartsWith("name\t", StringComparison.Ordinal)) continue;
                var f = line.Split('\t');
                if (f.Length >= 3 && double.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double e)
                    && double.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double n))
                    points.Add((e, n));
            }
        }
        return points;
    }

    private static readonly string[] TrackColumns = ["objektart", "anzahl_spuren", "verkehrsmittel", "ausser_betrieb"];

    /// <summary>
    /// swissTLM3D's tram tracks (#2070, <c>tlm_oev_eisenbahn</c> Tram or Metro, in service) round <paramref name="region"/>, each the
    /// way its trams run: a single track by its partner (<see cref="TramTracks.Directions"/>, the game's and RoadGen's rule; both
    /// ways without one), a double track as its two tracks <see cref="RoadFormat.TrackOffset"/> right of its line, one each way.
    /// </summary>
    public static List<BusRoute.RoadLine> LoadTramTracks(string gpkg, TileRegion region)
    {
        var raw = new List<(double[] E, double[] N, double[] Z, RoadFlags Flags)>();
        using var conn = GeoPackageReader.Open(gpkg);
        foreach (var r in GeoPackageReader.TileRows(conn, "tlm_oev_eisenbahn", "geom", TrackColumns, region))
        {
            if (r.IsDBNull(2) || r.GetString(2) is not ("Tram" or "Metro") || r.IsDBNull(4)) continue;
            if (!r.IsDBNull(3) && r.GetString(3) is "Wahr" or "true" or "1") continue;
            var flags = RoadFlags.Tramway;
            if (!r.IsDBNull(0) && r.GetString(0).StartsWith("Schmalspur", StringComparison.Ordinal)) flags |= RoadFlags.NarrowGauge;
            if (!r.IsDBNull(1) && Convert.ToInt32(r.GetValue(1), CultureInfo.InvariantCulture) >= 2) flags |= RoadFlags.DoubleTrack;
            foreach (var part in GeoPackageReader.ParseLines((byte[])r.GetValue(4)))
                if (part.Count >= 2) raw.Add((part.E, part.N, part.Z, flags));
        }
        var ways = TramTracks.Directions(raw.Select(t => t.E.Zip(t.N).ToArray()).ToList(), raw.Select(t => (t.Flags & RoadFlags.DoubleTrack) != 0).ToList());
        const double half = 1.2;   // a tram's half width: the route stays on its own track
        var tracks = new List<BusRoute.RoadLine>();
        for (int i = 0; i < raw.Count; i++)
        {
            var (e, n, z, flags) = raw[i];
            if ((flags & RoadFlags.DoubleTrack) != 0)
            {
                double off = RoadFormat.TrackOffset(flags);
                var (re, rn) = BusRoute.Shift(e, n, off);
                var (le, ln) = BusRoute.Shift(e, n, -off);
                tracks.Add(new BusRoute.RoadLine(re, rn, z, half, +1));
                tracks.Add(new BusRoute.RoadLine(le, ln, z, half, -1));
            }
            else tracks.Add(new BusRoute.RoadLine(e, n, z, half, ways[i]));
        }
        return tracks;
    }

    /// <summary>An OSM platform node is a GTFS stop's when it lies this close to its platform (m).</summary>
    private const double PlatformReach = 25;

    /// <summary>An OSM yes/no tag as <c>yes</c>, <c>no</c> or empty (absent or another value).</summary>
    public static string OsmYesNo(Dictionary<string, string>? tags, string key) =>
        tags?.GetValueOrDefault(key) is { } v && v is "yes" or "no" ? v : "";

    // ---- self-check ----------------------------------------------------------------------------

    /// <summary>A region's <c>transit_lines.json</c>: it reads, and every line passes <see cref="TransitLineFile.Validate"/>.</summary>
    public static int CheckFile(string path)
    {
        if (!File.Exists(path)) { Console.Error.WriteLine($"transit check: no {path}"); return 1; }
        var file = TransitLineFile.FromJson(File.ReadAllText(path));
        int bad = 0;
        foreach (var l in file.Lines)
        {
            var problems = TransitLineFile.Validate(l);
            bad += problems.Count;
            foreach (var p in problems) Console.WriteLine($"  FAIL {l.Id}: {p}");
            Console.WriteLine($"  {(problems.Count == 0 ? "ok  " : "FAIL")} {l.Id} \"{l.Name}\": {l.Patterns.Count} patterns "
                + $"({string.Join(", ", l.Patterns.Select(p => $"{p.LengthM / 1000:F1} km, {p.Stops.Count} stops"))}), {l.Trips.Count} trips every {l.PeriodS / 60} min");
        }
        Console.WriteLine(bad == 0 ? $"{path}: {file.Lines.Count} lines passed" : $"{path}: {bad} problems");
        return bad == 0 ? 0 : 1;
    }

    /// <summary>A synthetic line end to end (the hour, the chain, the roads, the stops, the file): exit 1 on any failure.</summary>
    public static int SelfCheck()
    {
        int failures = 0;
        void Check(bool ok, string what)
        {
            Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) failures++;
        }
        Console.WriteLine("transit self-check (#2064)");

        // the hour: two directions, a short turn left out, a trip outside the hour and one on a day it does not run
        var feed = new Gtfs.LineFeed { Agency = "Test Bus Company", ShortName = "8" };
        feed.Services["W"] = new Gtfs.Service("W", [true, true, true, true, true, false, false], 20260101, 20261231);
        feed.Exceptions[("W", 20260311)] = false;
        foreach (var (s, name) in new[] { ("a", "A"), ("b", "B"), ("c", "C") }) feed.Stops[s] = new Gtfs.Stop(s, name, 46.2, 6.1, "");
        void Trip(string id, string dir, int start, params string[] stops)
        {
            feed.Trips.Add(new Gtfs.Trip(id, "r", "W", stops[^1], dir));
            feed.Times[id] = stops.Select((s, i) => new Gtfs.StopTime(i + 1, start + i * 120, start + i * 120 + (i == 0 || i == stops.Length - 1 ? 0 : 30), s)).ToList();
        }
        for (int m = 2; m < 60; m += 10) Trip($"out{m}", "0", 10 * 3600 + m * 60, "a", "b", "c");
        Trip("short", "0", 10 * 3600 + 7 * 60, "a", "b");
        Trip("late", "0", 11 * 3600 + 2 * 60, "a", "b", "c");
        Trip("back", "1", 10 * 3600 + 30 * 60, "c", "b", "a");
        var hr = Gtfs.Hour(feed, 20260310, 10);
        Check(hr.Patterns.Count == 2 && hr.Patterns[0].Trips.Count == 6 && hr.TripsOtherPattern == 1, "hour: one pattern per direction, the short turn left out");
        Check(hr.Patterns[0].Trips[0].StartS == 120 && hr.Patterns[0].Trips[0].ArriveS[2] == 240 && hr.Patterns[0].Trips[0].DepartS[1] == 150, "hour: start and offsets");
        Check(Gtfs.Hour(feed, 20260311, 10).Patterns.Count == 0, "hour: a removed day runs nothing");
        Check(Gtfs.Split("\"a,b\",\"c\"\"d\",e").SequenceEqual(new[] { "a,b", "c\"d", "e" }), "csv: quotes and commas");

        // the chain: the second way drawn backwards, a ring entered and left
        var pos = new Dictionary<long, (double E, double N)> { [1] = (0, 0), [2] = (10, 0), [3] = (20, 0), [4] = (25, 5), [5] = (30, 0), [6] = (25, -5), [7] = (40, 0) };
        var chain = BusRoute.Chain([[1, 2], [3, 2], [3, 4, 5, 6, 3], [5, 7]], id => pos.TryGetValue(id, out var p) ? p : null);
        Check(chain.SequenceEqual(new long[] { 1, 2, 3, 4, 5, 7 }), $"chain: ways turned, ring taken to its exit ({string.Join(",", chain)})");

        // onto the roads: a path 3 m off a road line comes onto it; stops right and left
        var road = new BusRoute.RoadLine([0, 200], [0, 0], [400, 402], 3);
        var mapped = BusRoute.OntoRoads([0, 200], [3, 3], [road]);
        Check(mapped.All(p => p.OnRoad && Math.Abs(p.N) < 1e-9) && Math.Abs(mapped[^1].Z - 402) < 1e-9, "roads: the path moved onto the line, at its height");
        var placed = BusRoute.PlaceStops(mapped.Select(p => p.E).ToList(), mapped.Select(p => p.N).ToList(), [(50, -6), (120, 7), (500, 0)]);
        Check(placed[0] is { Side: 1 } a && Math.Abs(a.DistanceM - 50) < 1e-6 && placed[1] is { Side: -1 } && placed[2] is null, "stops: along, side, off the route");

        // the file round trip
        var line = new TransitLineBuilder("t-8", "8", "A - C").Pattern("C", new Geodetic(46.2, 6.1, 400), (0, 0), (300, 0), (300, 400))
            .Stop("A", 0).Stop("B", 300).Stop("C", 700).Every(0, 60, 600, 90).Build();
        var back = TransitLineFile.FromJson(new TransitLineFile { Lines = { line } }.ToJson()).Lines[0];
        Check(back.Trips.Count == 6 && back.Patterns[0].Route.Count == 3 && Math.Abs(back.Patterns[0].LengthM - 700) < 0.01
              && back.Patterns[0].Route[2].Pos.DistanceTo(line.Patterns[0].Route[2].Pos) < 0.001, "file: round trip to the millimetre");
        double at = TransitSchedule.ScheduledDistance(back.Patterns[0], back.Trips[0], 90 + 20 + 45);
        Check(Math.Abs(at - 500) < 1e-6, $"schedule: halfway between B and C ({at:F1} m)");
        Check(TransitLineFile.Validate(back).Count == 0, "validate: a good line passes");
        Check(back.Colour.Length == 7 && back.Patterns[0].Stops[1].Lines.Count == 1 && back.Patterns[0].Stops[0].DeparturesPerHour == 6
              && back.Trips[0].Headsign == "C" && back.Patterns[0].Spans.Count == 1, "link: colours, the stops' lines, departures an hour, headsigns, spans");
        back.Trips[0].DepartS[1] = back.Trips[0].ArriveS[1] - 1;
        back.Patterns[0].Stops[2].DistanceM = 9999;
        Check(TransitLineFile.Validate(back).Count == 2, "validate: a departure before its arrival, a stop off the route");
        TrainSelfCheck(Check);   // counts through Check
        Console.WriteLine(failures == 0 ? "transit self-check passed" : $"transit self-check: {failures} failed");
        return failures == 0 ? 0 : 1;
    }
}
