using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Train lines (#76 T1, <c>docs/plans/timetabled-trains.md</c>): GTFS rail lines (<see cref="Gtfs.ModeOf"/> <see cref="TransitMode.Train"/>)
/// with no OSM relation. Each direction's stops are cut to their longest run inside the region (a line through Lausanne to Brig
/// keeps its Léman stops, its trips starting at the first kept), each stop snapped onto the nearest swissTLM3D heavy-rail axis
/// (<see cref="StopReach"/>), and the route the shortest way a train runs between them on those axes (<see cref="RailRoute"/>),
/// resampled every <see cref="StepM"/> m at TLM's height. A stop keeps its station number (<see cref="TransitStop.Station"/>,
/// GTFS <c>didok</c>) and track (<see cref="TransitStop.Platform"/>), for the runtime to find its platform edge.
/// </summary>
public static partial class TransitStage
{
    /// <summary>A stop snaps onto a rail axis no farther than this from its GTFS platform point (m).</summary>
    public const double StopReach = 120;

    /// <summary>The route's points this far apart (m).</summary>
    public const double StepM = 10;

    /// <summary>How far beyond the train stops' box the rail axes are read (m): a route may swing out between two stations.</summary>
    private const double RailMargin = 3000;

    /// <summary>The train lines, each built or null with why.</summary>
    private static List<(Gtfs.LineKey Key, TransitLine? Line, string? Why)> BuildTrains(GeoInput geo, HashSet<TileId> region, string tlmGpkg,
        List<(Gtfs.LineKey Key, Gtfs.LineFeed Feed, Gtfs.HourResult Hour)> trains, string source, Action<string> Log)
    {
        var result = new List<(Gtfs.LineKey, TransitLine?, string?)>();
        var inRegion = new List<(double E, double N)>();
        foreach (var t in trains)
            foreach (var p in t.Hour.Patterns)
                foreach (var s in p.Stops)
                {
                    if (double.IsNaN(s.Lat)) continue;
                    var q = geo.ToLv95(s.Lat, s.Lon);
                    if (region.Contains(TileId.FromLv95(q.E, q.N))) inRegion.Add(q);
                }
        if (inRegion.Count == 0)
        {
            foreach (var t in trains) result.Add((t.Key, null, "no stop in the region"));
            return result;
        }
        var rails = LoadRailAxes(tlmGpkg, inRegion.Min(p => p.E) - RailMargin, inRegion.Min(p => p.N) - RailMargin,
            inRegion.Max(p => p.E) + RailMargin, inRegion.Max(p => p.N) + RailMargin);
        Log($"TLM: {rails.AxisCount:N0} heavy-rail axes round the train stops");
        foreach (var t in trains)
        {
            var line = BuildTrainLine(geo, region, rails, t.Key, t.Feed, t.Hour, source, Log, out string? why);
            result.Add((t.Key, line, why));
        }
        return result;
    }

    /// <summary>swissTLM3D's heavy-rail axes in service (<c>tlm_oev_eisenbahn</c> <c>verkehrsmittel</c> Bahn) in the box, LV95 with their height.</summary>
    public static RailRoute LoadRailAxes(string gpkg, double minE, double minN, double maxE, double maxN)
    {
        var rails = new RailRoute();
        using var conn = GeoPackageReader.Open(gpkg);
        using var cmd = GeoPackageReader.BboxQuery(conn, "tlm_oev_eisenbahn", new[] { "verkehrsmittel", "ausser_betrieb" }, minE, minN, maxE, maxN);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (r.IsDBNull(0) || r.GetString(0) != "Bahn") continue;
            if (!r.IsDBNull(1) && r.GetString(1) is "Wahr" or "true" or "1") continue;
            foreach (var part in GeoPackageReader.ParseLines((byte[])r[2]))
                if (part.Count >= 2) rails.Add(part.E, part.N, part.Z);
        }
        return rails;
    }

    /// <summary>
    /// A train line's trips on the route rows that stop in the region (#76): the Swiss feed's short names are not unique within an
    /// operator (SBB's R1 is a Vaud line and a Jura line), so a row none of whose trips calls at two stops in the region is dropped with its trips; the counts are logged.
    /// </summary>
    private static Gtfs.LineFeed InRegionRows(GeoInput geo, HashSet<TileId> region, Gtfs.LineKey key, Gtfs.LineFeed feed, Action<string> Log)
    {
        var keep = new HashSet<string>(StringComparer.Ordinal);
        var rows = feed.Trips.GroupBy(t => t.Route).ToList();
        var inside = new Dictionary<string, bool>(StringComparer.Ordinal);
        bool In(string stop)
        {
            if (inside.TryGetValue(stop, out bool b)) return b;
            b = feed.Stops.TryGetValue(stop, out var s) && !double.IsNaN(s.Lat) && geo.ToLv95(s.Lat, s.Lon) is var q && region.Contains(TileId.FromLv95(q.E, q.N));
            return inside[stop] = b;
        }
        foreach (var row in rows)
            if (row.Any(t => feed.Times.TryGetValue(t.Id, out var times) && times.Count(st => In(st.Stop)) >= 2)) keep.Add(row.Key);
        if (keep.Count < rows.Count)
            Log($"  {key}: {keep.Count} of {rows.Count} route rows stop in the region ({string.Join(", ", keep.Order())}); the others' trips left out");
        var copy = new Gtfs.LineFeed
        {
            Agency = feed.Agency, ShortName = feed.ShortName, LongName = feed.LongName, Colour = feed.Colour, TextColour = feed.TextColour,
            RouteType = feed.RouteType, FeedStart = feed.FeedStart, Times = feed.Times, Stops = feed.Stops, Services = feed.Services,
            Exceptions = feed.Exceptions, Trips = feed.Trips.Where(t => keep.Contains(t.Route)).ToList(),
        };
        return copy;
    }

    private static TransitLine? BuildTrainLine(GeoInput geo, HashSet<TileId> region, RailRoute rails, Gtfs.LineKey key, Gtfs.LineFeed feed,
        Gtfs.HourResult hourResult, string source, Action<string> Log, out string? why)
    {
        why = null;
        var result = new TransitLine
        {
            Id = $"{TrainLines.OperatorSlug(feed.Agency)}-{key.ShortName}", Number = key.ShortName, Operator = feed.Agency, Mode = TransitMode.Train,
            Colour = feed.Colour, TextColour = feed.TextColour,
            Source = $"{source}; route on swissTLM3D railway axes",
        };
        for (int pi = 0; pi < hourResult.Patterns.Count; pi++)
        {
            var hp = hourResult.Patterns[pi];
            var lv95 = hp.Stops.Select(s => double.IsNaN(s.Lat) ? (E: double.NaN, N: double.NaN) : geo.ToLv95(s.Lat, s.Lon)).ToList();
            // 1. the stops from the first in the region to the last (a stop between them in a gap of the region's tiles kept), each
            // snapped onto a rail axis
            var inside = lv95.Select(p => !double.IsNaN(p.E) && region.Contains(TileId.FromLv95(p.E, p.N))).ToList();
            var (r0, r1) = TrainLines.Span(inside);
            for (int i = r0; i < r1; i++)
                if (!inside[i]) Log($"  {key} pattern {pi}: stop {hp.Stops[i].Name} lies outside the region's tiles, between two inside: kept");
            var snapped = new List<(RailRoute.Place Place, double Off)?>();
            for (int i = 0; i < hp.Stops.Count; i++)
                snapped.Add(i >= r0 && i < r1 ? rails.Snap(lv95[i].E, lv95[i].N, StopReach) : null);
            for (int i = r0; i < r1; i++)
                if (snapped[i] is null) Log($"  {key} pattern {pi}: stop {hp.Stops[i].Name} has no rail axis within {StopReach} m: left out");
            int kept = snapped.Count(x => x is not null);
            if (kept < 2) { Log($"{key} pattern {pi} to {hp.Headsign}: {kept} stops in the region on a rail axis, left out"); continue; }
            var (pattern, stops, places) = Gtfs.KeepStops(hp, lv95, snapped);
            // 2. the route, stop to stop, leaving each stop the way the train arrived
            var points = new List<(double E, double N, double Z)>();
            var at = new double[stops.Count];
            (double E, double N)? heading = null;
            bool broken = false;
            for (int i = 0; i + 1 < stops.Count; i++)
            {
                var a = places[i]!.Value.Place;
                var b = places[i + 1]!.Value.Place;
                double straight = Math.Sqrt((stops[i + 1].E - stops[i].E) * (stops[i + 1].E - stops[i].E) + (stops[i + 1].N - stops[i].N) * (stops[i + 1].N - stops[i].N));
                var hop = rails.Path(a, b, heading, straight * 3 + 5000);
                if (hop is null)
                {
                    why = $"pattern {pi}: no rail way from {pattern.Stops[i].Name} to {pattern.Stops[i + 1].Name}";
                    broken = true;
                    break;
                }
                at[i] = RailRoute.Length(points);
                int first = points.Count > 0 ? 1 : 0;   // the stop's point is the last one already
                points.AddRange(hop.Skip(first));
                at[i + 1] = RailRoute.Length(points);
                if (hop.Count >= 2)
                {
                    var (p, q) = (hop[^2], hop[^1]);
                    double l = Math.Sqrt((q.E - p.E) * (q.E - p.E) + (q.N - p.N) * (q.N - p.N));
                    heading = l > 1e-9 ? ((q.E - p.E) / l, (q.N - p.N) / l) : heading;
                }
            }
            if (broken) return null;
            var route = RailRoute.Resample(points, StepM);
            var tp = new TransitPattern { Headsign = pattern.Headsign };
            foreach (var p in route)
            {
                double z = double.IsNaN(p.Z) ? geo.Ground(p.E, p.N) : p.Z;
                if (double.IsNaN(z)) z = SwissGeodesy.GroundH - 50;
                tp.Route.Add(new TransitRoutePoint(SwissGeodesy.ToEcef(p.E, p.N, z), Math.Round(p.D, 2)));
            }
            double length = route[^1].D;
            tp.Spans.Add(new TransitRouteSpan(0, Math.Round(length, 2), TransitMatch.Matched));
            double maxOff = 0;
            for (int s = 0; s < stops.Count; s++)
            {
                var st = pattern.Stops[s];
                var (se, sn) = stops[s];
                maxOff = Math.Max(maxOff, places[s]!.Value.Off);
                var on = rails.At(places[s]!.Value.Place);
                // the platform point's side of the way the train runs there
                var (dirE, dirN) = DirectionAt(points, at[s]);
                double cross = dirE * (sn - on.N) - dirN * (se - on.E);
                double g = geo.Ground(se, sn);
                tp.Stops.Add(new TransitStop
                {
                    Id = st.Place, Name = st.Name, Station = st.Didok, Platform = TrainLines.NormalisePlatform(st.Platform), PlatformId = st.Id,
                    DistanceM = Math.Round(Math.Min(at[s], length), 2), Side = cross > 0 ? 1 : -1,
                    Pos = SwissGeodesy.ToEcef(se, sn, double.IsNaN(g) ? SwissGeodesy.GroundH - 50 : g),
                });
            }
            Log($"{key} pattern {pi} to {pattern.Headsign}: {stops.Count} of {hp.Stops.Count} stops in the region ({pattern.Stops[0].Name} - {pattern.Stops[^1].Name}), "
                + $"route {length / 1000:F1} km on the rail axes, stops at most {maxOff:F0} m off it; {pattern.Trips.Count} trips, "
                + $"{tp.Stops.Count(x => x.Platform.Length > 0)} stops with a track number, {tp.Stops.Count(x => x.Station != 0)} with a station number");
            int index = result.Patterns.Count;
            result.Patterns.Add(tp);
            foreach (var t in pattern.Trips)
                result.Trips.Add(new TransitTrip { Pattern = index, StartS = t.StartS, ArriveS = t.ArriveS, DepartS = t.DepartS, GtfsTripId = t.Id, Headsign = t.Headsign });
        }
        if (result.Patterns.Count == 0) { why = "no direction with two stops in the region"; return null; }
        result.Name = string.Join(" - ", result.Patterns.Select(p => p.Headsign).Reverse());
        result.Trips.Sort((a, b) => a.Pattern != b.Pattern ? a.Pattern.CompareTo(b.Pattern) : a.StartS.CompareTo(b.StartS));
        return result;
    }

    /// <summary>The unit plan direction of a polyline at distance <paramref name="d"/> along it.</summary>
    private static (double E, double N) DirectionAt(List<(double E, double N, double Z)> points, double d)
    {
        double s = 0;
        for (int i = 1; i < points.Count; i++)
        {
            double de = points[i].E - points[i - 1].E, dn = points[i].N - points[i - 1].N, l = Math.Sqrt(de * de + dn * dn);
            if (l < 1e-9) continue;
            if (s + l >= d || i == points.Count - 1) return (de / l, dn / l);
            s += l;
        }
        return (0, 0);
    }

}

public static partial class TransitStage
{
    /// <summary>Of a train line's stops with a track number, at least this share must find a platform edge of that number (#76 T1).</summary>
    public const double PlatformShare = 0.9;

    /// <summary>A stop with no matching track number finds its platform when one of its station's lies this close to its GTFS platform point (m).</summary>
    public const double PlatformNear = 20;

    /// <summary>
    /// #76 T1's bar: every stop of every train line in <paramref name="file"/> that lies in the region's tiles (<paramref name="chunksDir"/>'s
    /// manifest) matches a station of those tiles by number (<c>RSTN</c>), and at least <see cref="PlatformShare"/> of those with a
    /// track number find their platform edge at that station (<c>RPLT</c>): an edge of that number, else (OSM numbers a halt's line
    /// tracks 106/206 where the timetable says 1/2) a platform of the station within <see cref="PlatformNear"/> m of the GTFS platform
    /// point. The misses are listed; a stop outside the tiles (kept between two inside) is counted apart. Exit 1 on a miss.
    /// </summary>
    public static int CheckTrainStops(string file, string chunksDir)
    {
        var lines = TransitLineFile.FromJson(File.ReadAllText(file)).Lines.Where(l => l.Mode == TransitMode.Train).ToList();
        if (lines.Count == 0) return 0;
        var manifest = Path.Combine(chunksDir, "manifest.json");
        var region = File.Exists(manifest) ? TerrainManifest.FromJson(File.ReadAllText(manifest)).Tiles.Select(t => t.Id).ToHashSet() : [];
        var stations = new Dictionary<int, ulong>();
        var tracks = new Dictionary<ulong, HashSet<string>>();
        var outlines = new Dictionary<ulong, List<(double E, double N)[]>>();
        foreach (var path in Directory.EnumerateFiles(chunksDir, "roads_*.road"))
        {
            var parts = Path.GetFileNameWithoutExtension(path).Split('_');
            var id = new TileId(int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture));
            RoadTile tile;
            using (var f = File.OpenRead(path)) tile = RoadCodec.Decode(f);
            foreach (var s in tile.Stations) if (s.Number != 0) stations[s.Number] = s.StationId;
            foreach (var p in tile.Platforms)
            {
                if (!tracks.TryGetValue(p.StationId, out var set)) tracks[p.StationId] = set = new(StringComparer.Ordinal);
                foreach (var r in p.Edges.Select(e => e.Ref).Append(p.Ref))
                    foreach (var one in (r ?? "").Split(';', '/', ','))
                        if (one.Trim().Length > 0) set.Add(TrainLines.NormalisePlatform(one));
                if (!outlines.TryGetValue(p.StationId, out var rings)) outlines[p.StationId] = rings = new();
                var ring = new (double E, double N)[p.Outline.Length / 3];
                for (int i = 0; i < ring.Length; i++) ring[i] = id.Global(p.Outline[3 * i], p.Outline[3 * i + 2]);
                rings.Add(ring);
            }
        }
        Console.WriteLine($"train stops (#76): {stations.Count} numbered stations in {chunksDir}, {tracks.Count} with platforms");
        int stops = 0, outside = 0, noStation = 0, withTrack = 0, byNumber = 0, byPlace = 0;
        foreach (var l in lines)
            foreach (var p in l.Patterns)
                foreach (var s in p.Stops)
                {
                    stops++;
                    var (se, sn, _) = SwissGeodesy.FromEcef(s.Pos);
                    if (!stations.TryGetValue(s.Station, out ulong id))
                    {
                        if (!region.Contains(TileId.FromLv95(se, sn))) { outside++; continue; }
                        noStation++;
                        Console.WriteLine($"  FAIL {l.Id}: {s.Name} ({s.Station}) is no station of the region's tiles");
                        continue;
                    }
                    if (s.Platform.Length == 0) continue;
                    withTrack++;
                    if (tracks.TryGetValue(id, out var refs) && refs.Contains(s.Platform)) { byNumber++; continue; }
                    double near = outlines.TryGetValue(id, out var rings) ? rings.Min(r => RingDistance(r, se, sn)) : double.MaxValue;
                    if (near <= PlatformNear) { byPlace++; continue; }
                    Console.WriteLine($"  miss {l.Id}: {s.Name} track {s.Platform} (the station's numbers: {(refs is null ? "none" : string.Join(" ", refs.Order()))}; "
                        + $"nearest platform {(near == double.MaxValue ? "none" : $"{near:F0} m")})");
                }
        double share = withTrack == 0 ? 1 : (byNumber + byPlace) / (double)withTrack;
        bool ok = noStation == 0 && share >= PlatformShare;
        Console.WriteLine($"train stops (#76): {stops} stops ({outside} outside the tiles), {noStation} with no station; of {withTrack} with a track number, "
            + $"{byNumber} on an edge of that number and {byPlace} by a platform within {PlatformNear} m ({share:P0}): {(ok ? "passed" : "FAILED")}");
        return ok ? 0 : 1;
    }

    /// <summary>Plan distance from a point to a closed ring (0 inside it).</summary>
    private static double RingDistance((double E, double N)[] ring, double e, double n)
    {
        bool inside = false;
        double best = double.MaxValue;
        for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
        {
            var (a, b) = (ring[j], ring[i]);
            if ((b.N > n) != (a.N > n) && e < (a.E - b.E) * (n - b.N) / (a.N - b.N) + b.E) inside = !inside;
            double dx = b.E - a.E, dy = b.N - a.N, l2 = dx * dx + dy * dy;
            double t = l2 < 1e-12 ? 0 : Math.Clamp(((e - a.E) * dx + (n - a.N) * dy) / l2, 0, 1);
            double px = a.E + dx * t - e, py = a.N + dy * t - n;
            best = Math.Min(best, Math.Sqrt(px * px + py * py));
        }
        return inside ? 0 : best;
    }
}

public static partial class TransitStage
{
    /// <summary>
    /// The train pieces on synthetic data (#76 T1): the mode of a GTFS rail type, the region span, track numbers, the operator's id,
    /// and the rail route: no V move through a switch's two legs, no reversal at a stop, the resampled route on the axes.
    /// </summary>
    private static void TrainSelfCheck(Action<bool, string> check)
    {
        check(Gtfs.ModeOf("106") is (TransitMode.Train, "train") && Gtfs.ModeOf("2") is (TransitMode.Train, _) && Gtfs.ModeOf("116") is null
              && Gtfs.ModeOf("109") is (TransitMode.Train, _), "trains: GTFS 2 and 100-117 are trains, 116 (rack) is not");
        check(TrainLines.Span([false, true, false, true, false]) == (1, 4) && TrainLines.Span([false, false]) == (0, 0), "trains: the stops from the first in the region to the last");
        check(TrainLines.NormalisePlatform("3AB") == "3" && TrainLines.NormalisePlatform(" 70 ") == "70" && TrainLines.NormalisePlatform("C") == "C", "trains: track numbers without sectors");
        check(TrainLines.OperatorSlug("Schweizerische Bundesbahnen SBB") == "sbb" && TrainLines.OperatorSlug("BLS AG (bls)") == "bls" && TrainLines.OperatorSlug("Transports Publics Genevois") == "tpg",
            "trains: operator ids from their acronym");

        // a line east from 0 to 1000 m, a switch at 500 m whose leg runs back west-north-west: from the leg's end a train must
        // not V back onto the line west of the switch, so the way from the leg's far end to the line's start goes nowhere
        var rails = new RailRoute();
        rails.Add([0, 500], [0, 0], [400, 400]);
        rails.Add([500, 1000], [0, 0], [400, 400]);
        rails.Add([500, 560, 900], [0, 4, 40], [400, 400, 400]);   // the diverging leg, leaving eastward
        var west = rails.Snap(100, 0, 10)!.Value.Place;
        var east = rails.Snap(900, 0, 10)!.Value.Place;
        var leg = rails.Snap(900, 40, 10)!.Value.Place;
        var straight = rails.Path(west, east, null, 5000);
        check(straight is { } s1 && Math.Abs(RailRoute.Length(s1) - 800) < 1e-6, "rail route: straight through the switch");
        check(rails.Path(leg, east, null, 5000) is null, "rail route: no V move from the leg onto the line beyond");
        var back = rails.Path(leg, west, null, 5000);
        check(back is { } s2 && Math.Abs(RailRoute.Length(s2) - (RailRoute.Length([(500, 0, 0), (560, 4, 0), (900, 40, 0)]) + 400)) < 1e-6,
            "rail route: from the leg through the switch onto the line");
        // arrived eastward at the east stop: it may not turn back west from there
        check(rails.Path(east, west, (1, 0), 5000) is null && rails.Path(east, west, (-1, 0), 5000) is not null, "rail route: no reversal at a stop");
        var route = RailRoute.Resample(straight!, 10);
        check(route.Count == 81 && Math.Abs(route[^1].D - 800) < 1e-9 && route.All(p => Math.Abs(p.N) < 1e-9), "rail route: resampled every 10 m, on the axes");
    }
}
