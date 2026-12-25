namespace UnitSport.Tools.RoadGen.Rewrite;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// The region-wide inputs of the network stage, read once (#1507): the OSM overlay (keyed by TLM line and the
/// distance along it), the OSM nodes (signals, restrictions, crossings), the cantons, the gantries' data and
/// places, the tram stops. The files are the LV95 build's (LV95 positions); <see cref="On"/> hands them to a run
/// on another plane (a work frame's), every position and bearing moved, for <see cref="ITileLoop"/>s outside
/// this assembly to build their <see cref="TileRewriter.Inputs"/>.
/// </summary>
public sealed class RegionData
{
    public OsmOverlayReader? Overlay { get; private init; }
    /// <summary>The OSM rail overlay beside the road overlay (#2063, <c>osm_rail.tsv</c>).</summary>
    public OsmRailReader? Rail { get; private init; }
    /// <summary>OSM's rail nodes beside it (#2063 phase 4, <c>osm_rail_nodes.tsv</c>), LV95.</summary>
    public OsmRailNodesReader? RailNodes { get; private init; }
    /// <summary>swissTLM3D's railway stations beside it (#2063 phase 5, <c>rail_stations.tsv</c>), LV95.</summary>
    public RailStationsReader? RailStations { get; private init; }
    public TileRewriter.Cantons? Cantons { get; private init; }
    public OsmNodesReader? Nodes { get; private init; }
    public GantryContext? Gantries { get; private init; }
    public List<(string Name, Vec2 At)> TramStops { get; private init; } = [];
    public List<TileRewriter.BusStop> BusStops { get; private init; } = [];
    /// <summary>#2242: the ways' names and the mapped furniture (<c>osm_names.tsv</c>, <c>osm_furniture.tsv</c> beside the overlay).</summary>
    public TileRewriter.StreetData? Streets { get; private init; }
    /// <summary>The official street names by swissTLM3D uuid (#2771, <see cref="StreetNameFile"/> beside the overlay); null when never looked up.</summary>
    public Dictionary<string, string>? StreetNames { get; private init; }
    /// <summary>The trolleybus lines' routes (#1107), LV95.</summary>
    public List<Vec2[]> TrolleyRoutes { get; private init; } = [];
    /// <summary>The motorway signs' sites (#2196, <c>motorway_signs.tsv</c> beside the overlay), LV95.</summary>
    public List<MotorwaySite> MotorwaySites { get; private init; } = [];

    /// <summary>The files <paramref name="options"/> names (its overlay, the nodes beside it, SITG, places, tram stops), logged as the LV95 run logs them.</summary>
    public static RegionData Load(TileRewriter.Options options, Action<string> log)
    {
        var overlay = options.OsmOverlay is { } overlayPath ? OsmOverlayReader.TryLoad(overlayPath) : null;
        var cantons = options.Cantons ?? TileRewriter.Cantons.Find();   // pedestrian heads per canton (#348); a test world's zones (#1038)
        // OSM traffic signals (#347), beside the overlay
        var nodes = options.OsmOverlay is { } nodesBeside
            ? OsmNodesReader.TryLoad(Path.Combine(Path.GetDirectoryName(nodesBeside) ?? ".", OsmNodesReader.FileName)) : null;
        var data = new RegionData
        {
            Overlay = overlay, Cantons = cantons, Nodes = nodes,
            Rail = options.OsmOverlay is { } railBeside
                ? OsmRailReader.TryLoad(Path.Combine(Path.GetDirectoryName(railBeside) ?? ".", OsmRailReader.FileName)) : null,
            RailNodes = options.OsmOverlay is { } railNodesBeside
                ? OsmRailNodesReader.TryLoad(Path.Combine(Path.GetDirectoryName(railNodesBeside) ?? ".", OsmRailNodesReader.FileName)) : null,
            RailStations = options.OsmOverlay is { } stationsBeside
                ? RailStationsReader.TryLoad(Path.Combine(Path.GetDirectoryName(stationsBeside) ?? ".", RailStationsReader.FileName)) : null,
            TramStops = options.TramStops is { } stopsPath ? TileRewriter.ReadAllTramStops(stopsPath) : [],
            BusStops = options.TransitLines is { } linesPath ? TileRewriter.ReadBusStops(linesPath) : [],
            TrolleyRoutes = options.TransitLines is { } routesPath ? TileRewriter.ReadTrolleyRoutes(routesPath) : [],
            MotorwaySites = MotorwaySitesReader.Read(options.MotorwaySigns
                ?? (options.OsmOverlay is { } signsBeside ? Path.Combine(Path.GetDirectoryName(signsBeside) ?? ".", MotorwaySitesReader.FileName) : null)),
            Streets = options.OsmOverlay is { } streetsBeside ? TileRewriter.StreetData.TryLoad(Path.GetDirectoryName(streetsBeside) ?? ".") : null,
            StreetNames = options.OsmOverlay is { } namesBeside
                ? StreetNameFile.TryLoad(Path.Combine(Path.GetDirectoryName(namesBeside) ?? ".", StreetNameFile.FileName)) : null,
        };
        log(data.StreetNames is { } sn ? $"  official street names (#2771): {sn.Count:N0} named lines"
            : $"  official street names (#2771): no {StreetNameFile.FileName}, the game guesses them from the addresses");
        if (data.MotorwaySites.Count > 0) log($"  motorway sign sites (#2196): {data.MotorwaySites.Count:N0}");
        if (data.Streets is { } sd) log($"  street names and furniture (#2242): {sd.Names.Count:N0} named ways, {sd.Furniture.Count:N0} mapped bus stops and bollards");
        if (data.TrolleyRoutes.Count > 0) log($"  trolleybus routes (#1107): {data.TrolleyRoutes.Count:N0} patterns from {options.TransitLines}");
        if (data.BusStops.Count > 0) log($"  bus stops (#2064): {data.BusStops.Count:N0} from {options.TransitLines}");
        if (TileRewriter.SignalSites.From(nodes) is { } sites) log($"  OSM traffic signals: {sites.Count:N0} junction signals");
        if (overlay is not null) log($"  OSM overlay: {overlay.RowCount:N0} rows from {options.OsmOverlay}");
        if (data.Rail is { } rail) log($"  OSM rail overlay (#2063): {rail.RowCount:N0} rows");
        if (data.RailStations is { } rs) log($"  railway stations (#2063): {rs.Rows.Count:N0}");
        log(cantons is null ? "  cantons: none found, every junction keeps the default heads and poles"
            : $"  cantons (signal heads, plates, poles): {cantons.Source}");
        return data;
    }

    /// <summary>
    /// The region's data handed in rather than read (#2069, <see cref="MemoryTileLoop"/>): an overlay and nodes parsed from their
    /// text, the cantons, the tram stops; logged as <see cref="Load"/> logs.
    /// </summary>
    public static RegionData From(OsmOverlayReader? overlay, OsmNodesReader? nodes, TileRewriter.Cantons? cantons,
        List<(string Name, Vec2 At)> tramStops, Action<string> log, List<TileRewriter.BusStop>? busStops = null)
    {
        var data = new RegionData { Overlay = overlay, Cantons = cantons, Nodes = nodes, TramStops = tramStops, BusStops = busStops ?? [] };
        if (TileRewriter.SignalSites.From(nodes) is { } sites) log($"  OSM traffic signals: {sites.Count:N0} junction signals");
        if (overlay is not null) log($"  OSM overlay: {overlay.RowCount:N0} rows in memory");
        log(cantons is null ? "  cantons: none, every junction keeps the default heads and poles"
            : $"  cantons (signal heads, plates, poles): {cantons.Source}");
        return data;
    }

    /// <summary>The gantries' data (#1110), loaded after the blocks are known, as the LV95 run does; null when off.</summary>
    public GantryContext? LoadGantries(TileRewriter.Options options, Action<string> log)
    {
        var gantries = options.Gantries ? GantryContext.Load(options.SitgSigns, options.Places) : null;
        if (gantries is not null) gantries.Overlay = Overlay;
        if (gantries?.Sitg is { } sitg) log($"  SITG lane signs (#1110): {sitg.Gantries.Count:N0} gantries from {options.SitgSigns}");
        return gantries;
    }

    /// <summary>
    /// Inputs on <paramref name="units"/>'s plane: the per-tile sources as given, the region's data moved by
    /// <paramref name="fromLv95"/> (an LV95 point onto the plane), <paramref name="bearing"/> (an LV95 bearing at an LV95
    /// point, degrees clockwise from north, as one on the plane) and <paramref name="toLv95"/> (a plane point to LV95, for
    /// the canton lattice). Sets <see cref="TileRewriter"/>'s walkers' tram crossings for the run (one run at a time).
    /// </summary>
    public TileRewriter.Inputs On(IUnits units,
        Func<double, double, (double X, double Y)> fromLv95, Func<double, double, double, double> bearing, Func<double, double, (double E, double N)> toLv95,
        Func<TileId, (RoadTile? Tile, RawRoads.Key?[]? Keys)> roads, Func<IReadOnlyCollection<TileId>, IGround?> ground,
        Func<TileId, BuildingTile?> buildings, Func<TileId, List<RawParking.Lot>>? parking, GantryContext? gantries,
        TileRewriter.BuildingCaches? shared = null, Func<double, double, (double X, double Y)>? fromLatLon = null)
    {
        // a file on another plane than LV95 (#2217: OSM's region outside Switzerland, in its own transverse Mercator) through
        // latitude and longitude onto this one
        Func<double, double, (double X, double Y)> Onto(string? crs)
        {
            if (crs is null) return fromLv95;
            if (fromLatLon is null) throw new InvalidOperationException($"the region's OSM files are on crs={crs}: the network stage needs a latitude and longitude onto its plane");
            var source = UnitSport.Terrain.Format.SourceCrs.Parse(crs);
            return (a, b) => { var (lat, lon) = source.ToLatLon(a, b); return fromLatLon(lat, lon); };
        }
        var nodes = Nodes?.Moved(Onto(Nodes.Crs));
        var railOnto = Onto(RailNodes?.Crs);
        TileRewriter.UncontrolledTramCrossings = TileRewriter.UncontrolledCrossings(nodes);
        return new TileRewriter.Inputs
        {
            Units = units, Roads = roads, Ground = ground, Buildings = buildings, Parking = parking, Shared = shared,
            Overlay = Overlay, OsmRail = Rail, Cantons = Cantons?.On(toLv95),
            RailNodes = RailNodes?.SwitchNodes(railOnto) ?? [],
            RailSignals = RailNodes?.Signals(railOnto) ?? [],
            RailPlatforms = RailNodes?.Platforms(railOnto) ?? [], RailStations = RailStations?.On(fromLv95) ?? [],
            SignalSites = TileRewriter.SignalSites.From(nodes), Restrictions = TileRewriter.Restrictions.From(nodes),
            Crossings = TileRewriter.CrossingNodes.From(nodes), Stops = TileRewriter.StopSites.From(nodes),
            Gantries = gantries?.Moved(fromLv95, bearing),
            Streets = Streets?.Moved(Onto(Streets.FurnitureCrs)), StreetNames = StreetNames,
            TramStops = TramStops.Select(s => { var (x, y) = fromLv95(s.At.X, s.At.Y); return (s.Name, new Vec2(x, y)); }).ToList(),
            BusStops = BusStops.Select(s =>
            {
                // the way along moved as a point a metre ahead
                var (x, y) = fromLv95(s.At.X, s.At.Y);
                var (x1, y1) = fromLv95(s.At.X + s.Dir.X, s.At.Y + s.Dir.Y);
                var d = new Vec2(x1 - x, y1 - y);
                return s with { At = new Vec2(x, y), Dir = d / d.Length };
            }).ToList(),
            TrolleyRoutes = TrolleyRoutes.Select(r => r.Select(p => { var (x, y) = fromLv95(p.X, p.Y); return new Vec2(x, y); }).ToArray()).ToList(),
            MotorwaySites = MotorwaySites.Select(s => s.Moved(fromLv95)).ToList(),
        };
    }
}
