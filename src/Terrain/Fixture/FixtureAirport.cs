using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Terrain.Fixture;

/// <summary>
/// The fixture course <c>airport</c> (#422, a full small airport since #2580) on flat ground, mapped the way OpenStreetMap maps
/// a real one (<see cref="Features"/>) and read by the same rules (<see cref="Site"/> by <see cref="AirportSiteBuilder"/>, the
/// parked aircraft by <see cref="AirportPlanner"/>). As in OSM some facts are missing, so the rules that infer them run here too:
/// no gates, no width class, one runway exit without its holding position. Metres from the start (the spawn, just west of the
/// terminal), X east, Y north:
/// <list type="bullet">
/// <item>runway 09/27, 2 700 m by 45 m along Y = 300 (X -300..2400): long enough for airliners;</item>
/// <item>taxiway A along Y = 150 with an exit at each end and one in the middle;</item>
/// <item>the terminal, a hall with a wider airside front, 16 100 m² (<see cref="TerminalOutline"/>), its wall at Y 22;</item>
/// <item>the terminal apron, X -80..380 and Y 22..130: six contact stands every 50 m from X 30, their lead-in lines from the
/// taxiway's edge (Y 120) south to the nose's stop (Y 40), A320s facing south, and a remote stand either side (11, 12);</item>
/// <item>the cargo apron, X 400..700: three stands (C1 at X 470, C2 at X 610, C3 at X 680 for the shuttle, #1492), nose stop at Y 0;</item>
/// <item>tower and fire station between them;</item>
/// <item>landside: a kerb loop off the road along Y -300 (every course has a road; the ground follows it, flat), a car park inside it.</item>
/// </list>
/// </summary>
public static class FixtureAirport
{
    public const double RunwayY = 300, RunwayX0 = -300, RunwayX1 = 2400, RunwayWidth = 45;
    public const double TaxiwayY = 150;
    public const double ApronX0 = 0, ApronX1 = 700, ApronY0 = -250, ApronY1 = 130, CargoX0 = 400;

    /// <summary>The terminal's airside wall, its front's landside wall, and the west end of the apron.</summary>
    public const double TerminalY1 = 22, TerminalFrontY0 = -5, RemoteX0 = -80;

    /// <summary>The runway's exits (X): the west end's, the middle one (no holding position mapped), the east end's.</summary>
    public static readonly double[] Exits = [RunwayX0 + 15, 1050, RunwayX1 - 15];

    /// <summary>The terminal's footprint, anticlockwise: a 300 m airside front, the hall behind it.</summary>
    public static readonly (double X, double Y)[] TerminalOutline = [(60, -45), (260, -45), (260, -5), (305, -5), (305, 22), (20, 22), (20, -5), (60, -5)];

    public static readonly (double X0, double Y0, double X1, double Y1) Tower = (340, -35, 350, -25), FireStation = (330, -120, 370, -95);

    /// <summary>The car park's ring, and the kerb road's: in from the landside road, along the terminal, out again.</summary>
    public static readonly (double X, double Y)[] CarPark = [(80, -240), (240, -240), (240, -100), (80, -100)];
    private const double LoopX0 = 45, LoopX1 = 275, KerbY = -60, LandsideY = ApronY0 - 50;

    public static FixtureCourse Create()
    {
        var c = new FixtureCourse
        {
            Name = "airport",
            Extent = (RunwayX0 - 200, ApronY0 - 200, RunwayX1 + 200, RunwayY + 300),
            Cover = (x, y) => Paved(x, y) ? CoverClass.PavedArea : CoverClass.Open,
            Airports = Plan,
            AirportSite = Site,
        }.Road(RoadClass.Major, new FixtureCourse.Pen(-200, LandsideY, FixtureCourse.FlatHeight, 0, 0).Straight(1000).Points)   // the landside road, east: a main road, its signs show the way in (#2633)
            .Road(RoadClass.Road, Loop().Points);
        void Box(double x0, double y0, double x1, double y1, float height, BuildingKind kind, byte floors) =>
            c.Blocks.Add(new FixtureCourse.Block((x0 + x1) / 2, (y0 + y1) / 2, (float)(x1 - x0), (float)(y1 - y0), height, Kind: kind, Floors: floors));
        Box(20, TerminalFrontY0, 305, TerminalY1, TerminalHeight, BuildingKind.Civic, 2);
        Box(60, -45, 260, TerminalFrontY0, TerminalHeight, BuildingKind.Civic, 2);
        Box(Tower.X0, Tower.Y0, Tower.X1, Tower.Y1, TowerHeight, BuildingKind.Civic, 8);
        Box(FireStation.X0, FireStation.Y0, FireStation.X1, FireStation.Y1, 7, BuildingKind.Civic, 1);
        c.CarParks.Add(CarPark.ToList());
        return c;
    }

    private const float TerminalHeight = 10, TowerHeight = 30;

    /// <summary>The kerb road: north off the landside road, east along the terminal, south back to it.</summary>
    private static FixtureCourse.Pen Loop()
    {
        const double r = 15;
        return new FixtureCourse.Pen(LoopX0, LandsideY, FixtureCourse.FlatHeight, 90, 0)
            .Straight(KerbY - LandsideY - r).Arc(r, -90).Straight(LoopX1 - LoopX0 - 2 * r).Arc(r, -90).Straight(KerbY - LandsideY - r);
    }

    /// <summary>Runway, taxiway or apron (the terminal, its landside and the buildings are not).</summary>
    public static bool Paved(double x, double y) =>
        (x >= RunwayX0 && x <= RunwayX1 && Math.Abs(y - RunwayY) <= RunwayWidth / 2)
        || (x >= RunwayX0 && x <= RunwayX1 && Math.Abs(y - TaxiwayY) <= 20)
        || (y >= TaxiwayY && y <= RunwayY && Exits.Any(e => Math.Abs(x - e) <= 15))
        || (x >= RemoteX0 && x <= ApronX1 && y >= TerminalY1 && y <= ApronY1)
        || (x >= RemoteX0 && x <= 18 && y >= -40 && y <= ApronY1)      // round the spawn
        || (x >= 380 && x <= ApronX1 && y >= ApronY0 && y <= ApronY1);

    /// <summary>The stands as mapped: ref, lead-in line (from the taxiway to the nose's stop), apron name.</summary>
    public static IEnumerable<(string Ref, (double X, double Y)[] Line, string Apron)> Stands()
    {
        for (int i = 0; i < 6; i++)
            yield return ($"{i + 1}", new[] { (30.0 + 50 * i, 120.0), (30.0 + 50 * i, 40.0) }, "Terminal apron");
        yield return ("11", new[] { (355.0, 120.0), (355.0, 80.0) }, "Terminal apron");
        yield return ("12", new[] { (-45.0, 120.0), (-45.0, 80.0) }, "Terminal apron");
        yield return ("C1", new[] { (470.0, 120.0), (470.0, 0.0) }, "Cargo apron");
        yield return ("C2", new[] { (610.0, 120.0), (610.0, 0.0) }, "Cargo apron");
        yield return ("C3", new[] { (680.0, 120.0), (680.0, 0.0) }, "Cargo apron");
    }

    /// <summary>The airport as OpenStreetMap would have it, X east and Y north of the start.</summary>
    public static List<AirportFeature> Features()
    {
        int next = 1;
        string Way() => $"way/{next++}";
        static SitePoint P(double x, double y) => new(x, y);
        static SitePoint[] Rect(double x0, double y0, double x1, double y1) => [P(x0, y0), P(x1, y0), P(x1, y1), P(x0, y1)];
        var list = new List<AirportFeature>
        {
            AirportFeature.Area(Way(), Rect(RunwayX0 - 100, LandsideY + 10, RunwayX1 + 100, RunwayY + 150), ("aeroway", "aerodrome"), ("icao", Code), ("iata", Iata), ("name", Name)),
            AirportFeature.Line(Way(), [P(RunwayX0, RunwayY), .. Exits.Select(x => P(x, RunwayY)), P(RunwayX1, RunwayY)], ("aeroway", "runway"), ("ref", "09/27"), ("width", "45"), ("surface", "asphalt")),
            AirportFeature.Line(Way(), Exits.Select(x => P(x, TaxiwayY)), ("aeroway", "taxiway"), ("ref", "A")),
            AirportFeature.Area(Way(), Rect(RemoteX0, TerminalY1, 380, ApronY1), ("aeroway", "apron"), ("name", "Terminal apron")),
            AirportFeature.Area(Way(), Rect(CargoX0, ApronY0, ApronX1, ApronY1), ("aeroway", "apron"), ("name", "Cargo apron")),
            AirportFeature.Area(Way(), TerminalOutline.Select(p => P(p.X, p.Y)), ("aeroway", "terminal"), ("building", "yes"), ("building:levels", "2"), ("height", "10"), ("name", "Terminal")),
            AirportFeature.Area(Way(), Rect(Tower.X0, Tower.Y0, Tower.X1, Tower.Y1), ("man_made", "tower"), ("service", "aircraft_control"), ("building", "yes"), ("height", "30")),
            AirportFeature.Area(Way(), Rect(FireStation.X0, FireStation.Y0, FireStation.X1, FireStation.Y1), ("amenity", "fire_station"), ("building", "yes")),
            AirportFeature.Area(Way(), CarPark.Select(p => P(p.X, p.Y)), ("amenity", "parking"), ("name", "P1")),
            AirportFeature.Line(Way(), [P(-200, LandsideY), P(LoopX0, LandsideY), P(LoopX1, LandsideY), P(800, LandsideY)], ("highway", "tertiary")),
            AirportFeature.Line(Way(), Loop().Points.Select(p => P(p.X, p.Y)), ("highway", "service"), ("oneway", "yes"), ("name", "Terminal road")),
            AirportFeature.Node("node/1", P(200, -52), ("highway", "bus_stop"), ("name", "Airport")),
        };
        for (int i = 0; i < Exits.Length; i++)
        {
            list.Add(AirportFeature.Line(Way(), [P(Exits[i], TaxiwayY), P(Exits[i], RunwayY - 90), P(Exits[i], RunwayY)], ("aeroway", "taxiway"), ("ref", $"A{i + 1}")));
            if (i != 1) list.Add(AirportFeature.Node($"node/{10 + i}", P(Exits[i], RunwayY - 90), ("aeroway", "holding_position"), ("holding_position:type", "runway"), ("ref", $"A{i + 1}")));
        }
        foreach (var (reference, line, _) in Stands())
            list.Add(AirportFeature.Line(Way(), line.Select(p => P(p.X, p.Y)), ("aeroway", "parking_position"), ("ref", reference)));
        // bridges at the four middle stands, from the wall to the aircraft's left side (east of it: it faces south)
        for (int i = 1; i < 5; i++)
            list.Add(AirportFeature.Line(Way(), [P(30 + 50 * i + 18, TerminalY1), P(30 + 50 * i + 18, 38), P(30 + 50 * i + 4, 44)], ("aeroway", "jet_bridge"), ("highway", "corridor"), ("level", "1")));
        return list;
    }

    public const string Code = "LSXX", Iata = "XXX", Name = "Fixture";

    /// <summary>The course point the site's plane is laid at.</summary>
    private const double OriginX = 1000, OriginY = 100;

    /// <summary>The fixture airport's network where the course is laid, as the preprocessor makes a real one's.</summary>
    public static AirportSite Site(CoursePlace at)
    {
        SwissGeo(at, OriginX, OriginY, out var origin);
        var site = new AirportSite { Code = Code, Iata = Iata, Name = Name, Attribution = "a test course", Origin = origin };
        SitePoint Place(SitePoint p)
        {
            SwissGeo(at, p.X, p.Y, out var g);
            return site.FromGeo(g.Lat, g.Lon);
        }
        var features = Features().Select(f => new AirportFeature
        {
            Source = f.Source, Tags = f.Tags, Closed = f.Closed, Points = f.Points.Select(Place).ToList(), Holes = f.Holes.Select(h => h.Select(Place).ToList()).ToList(),
        }).ToList();
        return AirportSiteBuilder.Build(site, features, new SiteSurvey { Ground = _ => 0 });
    }

    private static void SwissGeo(CoursePlace at, double x, double y, out GeoPoint geo)
    {
        var (e, n) = at.Exact(x, y);
        geo = GeoPoint.FromLv95(e, n, FixtureCourse.FlatHeight);
    }

    /// <summary>The fixture airport planned where the course is laid (LV95 notation), as the preprocessor plans a real one.</summary>
    public static AirportIndex Plan(CoursePlace at)
    {
        var taxiway = new List<(double E, double N)> { at.Lv95(RunwayX0, TaxiwayY), at.Lv95(RunwayX1, TaxiwayY) };
        var taxiways = new List<IReadOnlyList<(double E, double N)>> { taxiway };
        var candidates = new List<AirportPlanner.Candidate>();
        foreach (var (reference, line, apron) in Stands())
        {
            var pts = line.Select(p => at.Lv95(p.X, p.Y)).ToList();
            if (AirportPlanner.FromLine(pts, taxiways) is { } s)
                candidates.Add(new(reference, s.E, s.N, s.Heading, apron, apron.StartsWith("Cargo", StringComparison.Ordinal)));
        }
        double Ground(double e, double n) => FixtureCourse.FlatHeight;
        var (ae, an) = at.Lv95(1000, 100);
        var airport = new Airport { Name = Name, Code = Code, E = ae, N = an };
        var (r0e, r0n) = at.Lv95(RunwayX0, RunwayY);
        var (r1e, r1n) = at.Lv95(RunwayX1, RunwayY);
        airport.Runways.Add(AirportPlanner.Profile("09/27", r0e, r0n, r1e, r1n, RunwayWidth, Ground));
        airport.Stands = AirportPlanner.Choose(airport.Code, candidates, (e, n) => at.Course(e, n) is var (x, y) && Paved(x, y), Ground);
        return new AirportIndex { Airports = { airport } };
    }
}
