using System.Diagnostics;
using System.Globalization;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// <c>--transit</c> (#2064): one town bus line into <c>&lt;chunks&gt;/transit_lines.json</c> (<see cref="TransitLineFile"/>),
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
public static class TransitStage
{
    public static bool Wants(IReadOnlyList<string> args) => args.Contains("--transit") || args.Contains("--transit-check");

    public static int Run(IReadOnlyList<string> args)
    {
        if (args.Contains("--transit-check"))
        {
            // with --out: the region's file too
            int at = args.ToList().IndexOf("--out");
            int self = SelfCheck();
            return at >= 0 && at + 1 < args.Count ? Math.Max(self, CheckFile(Path.Combine(args[at + 1], TransitLineFile.FileName))) : self;
        }
        string? outDir = null, gtfs = null, osm = null, tlm = null, line = null, file = null;
        string osmOperator = "";
        bool cube = false;
        int date = 20260310, hour = 10, jobs = Math.Max(1, Environment.ProcessorCount / 2);
        for (int i = 0; i < args.Count; i++)
            switch (args[i])
            {
                case "--out" when i + 1 < args.Count: outDir = args[++i]; break;
                // a cube region (#1507): the heights from its leaves, the file into it
                case "--cube-out" when i + 1 < args.Count: outDir = args[++i]; cube = true; break;
                case "--gtfs" when i + 1 < args.Count: gtfs = args[++i]; break;
                case "--osm" when i + 1 < args.Count: osm = args[++i]; break;
                case "--tlm" when i + 1 < args.Count: tlm = args[++i]; break;
                case "--transit-line" when i + 1 < args.Count: line = args[++i]; break;
                case "--transit-file" when i + 1 < args.Count: file = args[++i]; break;
                case "--osm-operator" when i + 1 < args.Count: osmOperator = args[++i]; break;
                case "--gtfs-date" when i + 1 < args.Count: date = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--gtfs-hour" when i + 1 < args.Count: hour = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--jobs" when i + 1 < args.Count: jobs = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--transit": break;
                default:
                    Console.Error.WriteLine($"--transit: unknown argument {args[i]}");
                    return 2;
            }
        if (outDir == null || gtfs == null || osm == null || tlm == null || line == null || !line.Contains(':'))
        {
            Console.Error.WriteLine("--transit requires --out <chunks> (or --cube-out <region>) --gtfs <gtfs zip> --osm <switzerland .osm.pbf> --tlm <swisstlm3d .gpkg> "
                + "--transit-line <agency id or name>:<line> [--gtfs-date yyyymmdd] [--gtfs-hour H] [--osm-operator text] [--transit-file F]");
            return 2;
        }
        int colon = line.LastIndexOf(':');
        string agency = line[..colon], number = line[(colon + 1)..];
        try
        {
            var built = Build(cube ? new BuiltLeaves(outDir).Geo : GeoInput.Over(outDir), gtfs, osm, tlm, agency, number, date, hour, osmOperator, jobs);
            if (built is null) return 1;
            if (TransitLineFile.Validate(built) is { Count: > 0 } wrong)
            {
                foreach (var w in wrong) Console.Error.WriteLine($"--transit: {built.Id}: {w}");
                return 1;
            }
            string path = file ?? Path.Combine(outDir, TransitLineFile.FileName);
            var existing = File.Exists(path) ? TransitLineFile.FromJson(File.ReadAllText(path)) : new TransitLineFile();
            existing.Lines.RemoveAll(l => l.Id == built.Id);
            existing.Lines.Add(built);
            existing.Lines.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            // the stops' lines and busyness across the whole file
            TransitLineFile.Link(existing.Lines);
            existing.Version = TransitLineFile.CurrentVersion;
            existing.Write(path);
            Console.WriteLine($"[transit] {built.Id}: {built.Patterns.Count} patterns, {built.Trips.Count} trips an hour -> {path}");
            return 0;
        }
        catch (InvalidDataException ex)
        {
            Console.Error.WriteLine($"--transit: {ex.Message}");
            return 1;
        }
    }

    private static readonly HashSet<string> RelationTags = ["type", "route", "ref", "network", "operator", "from", "to", "name", "colour"];

    private static TransitLine? Build(GeoInput geo, string gtfsZip, string pbf, string tlmGpkg, string agency, string number,
        int date, int hour, string osmOperator, int jobs)
    {
        var clock = Stopwatch.StartNew();
        void Log(string s) => Console.WriteLine($"[transit {clock.Elapsed.TotalSeconds,5:F0} s] {s}");

        // 1. the GTFS hour
        var feed = Gtfs.Read(gtfsZip, agency, number, Log);
        var hourResult = Gtfs.Hour(feed, date, hour);
        Log($"GTFS {date} {hour:00}:00-{hour + 1:00}:00: {hourResult.TripsRunning} trips run that day, {hourResult.TripsInHour} leave in the hour, "
            + $"{hourResult.TripsOtherPattern} on another pattern left out; {hourResult.Patterns.Count} patterns");
        if (hourResult.Patterns.Count == 0) { Console.Error.WriteLine("--transit: no trips in that hour"); return null; }
        var stopsLv95 = hourResult.Patterns.Select(p => p.Stops.Select(s => geo.ToLv95(s.Lat, s.Lon)).ToList()).ToList();

        // 2. the OSM relations of the line, then their ways and nodes
        var rels = PbfReader.Read(pbf, jobs, new PbfReader.Filter
        {
            KeepNode = (_, _) => false, KeepWay = _ => false, WayTags = new HashSet<string>(),
            KeepRelation = t => t.GetValueOrDefault("type") == "route" && t.GetValueOrDefault("route") == "bus" && t.GetValueOrDefault("ref") == number
                && (osmOperator.Length == 0 || (t.GetValueOrDefault("operator", "") + " " + t.GetValueOrDefault("network", "")).Contains(osmOperator, StringComparison.OrdinalIgnoreCase)),
            RelationTags = RelationTags,
        }).Relations;
        // near the line's stops only: a "ref=8" in another town is another line
        var all = stopsLv95.SelectMany(s => s).ToList();
        double minE = all.Min(p => p.E) - 2000, maxE = all.Max(p => p.E) + 2000, minN = all.Min(p => p.N) - 2000, maxN = all.Max(p => p.N) + 2000;
        var wayIds = rels.SelectMany(r => r.Members).Where(m => m.Type == PbfReader.MemberType.Way).Select(m => m.Ref).ToHashSet();
        Log($"OSM: {rels.Count} route=bus relations with ref={number}; reading their {wayIds.Count:N0} ways...");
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
        if (paths.Count == 0) { Console.Error.WriteLine($"--transit: no OSM route=bus relation ref={number} near the stops"); return null; }

        // 3. the TLM roads along the paths
        var near = new HashSet<TileId>();
        foreach (var (_, e, n, _) in paths)
            for (int i = 0; i < e.Length; i++) near.Add(TileId.FromLv95(e[i], n[i]));
        var roads = OsmOverlay.LoadTlm(tlmGpkg, new TileRegion(near, 200))
            .Where(l => l.Z is not null).Select(l => new BusRoute.RoadLine(l.E, l.N, l.Z!, l.HalfWidth)).ToList();
        Log($"TLM: {roads.Count:N0} road lines over {near.Count} tiles");

        var result = new TransitLine
        {
            Id = $"{Gtfs.Slug(feed.Agency)}-{number}", Number = number, Operator = feed.Agency, Mode = TransitMode.Bus,
            Colour = feed.Colour, TextColour = feed.TextColour,
            Source = $"GTFS {Path.GetFileName(gtfsZip)} {date} {hour:00}:00; route (c) OpenStreetMap contributors, ODbL; roads swissTLM3D",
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
            var placed = BusRoute.PlaceStops(me, mn, stops);
            int missing = placed.Count(p => p is null);
            Log($"pattern {pi} to {hp.Headsign}: relation {rel.Id} \"{rel.Tags.GetValueOrDefault("name", "")}\" (stops {fit:F1} m off it on average), "
                + $"{mapped.Count} points, {100.0 * onRoad / Math.Max(1, mapped.Count):F1}% on TLM roads; {hp.Stops.Count} stops, {missing} not on it; {hp.Trips.Count} trips");
            if (missing > 0 || placed[0] is null || placed[^1] is null)
            {
                for (int s = 0; s < placed.Count; s++) if (placed[s] is null) Log($"  stop {s} {hp.Stops[s].Name} ({stops[s].E:F0}, {stops[s].N:F0}) not on the route");
                Console.Error.WriteLine("--transit: a stop is off the route; check the OSM relation");
                return null;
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
                    Id = hp.Stops[s].Place, Name = hp.Stops[s].Name, DistanceM = Math.Round(q.DistanceM - first, 2), Side = q.Side,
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
                + $"({string.Join(", ", l.Patterns.Select(p => $"{p.LengthM / 1000:F1} km, {p.Stops.Count} stops"))}), {l.Trips.Count} trips an hour");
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
        Console.WriteLine(failures == 0 ? "transit self-check passed" : $"transit self-check: {failures} failed");
        return failures == 0 ? 0 : 1;
    }
}
