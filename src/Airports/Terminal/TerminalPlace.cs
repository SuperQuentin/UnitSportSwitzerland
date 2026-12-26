using Godot;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// A terminal of an airport's network (#2580) as the planner reads it, and where it stands on the Earth: the plan's frame is the
/// plane touching the Earth in the middle of its outline, x east and z south, its floor at 0.
/// </summary>
public sealed class TerminalPlace
{
    public required AirportSite Site { get; init; }
    public required SiteTerminal Terminal { get; init; }
    public required TerminalInput Input { get; init; }
    public required EnuFrame Frame { get; init; }
    /// <summary>The outline in <see cref="Frame"/>, and its furthest corner from the middle, metres.</summary>
    public required Region Outline { get; init; }
    /// <summary>The same with the control towers that stand in it (#2965), and those of them whose mapped walls carry their cab.</summary>
    public required Region Whole { get; init; }
    public IReadOnlyList<Region> Towers { get; init; } = [];
    public required float Radius { get; init; }
    /// <summary>The ground floor, ellipsoidal metres.</summary>
    public required double Floor { get; init; }

    public string Key => Input.Key;

    /// <summary>
    /// Where a finished plan stands in <see cref="Frame"/>: the planner turns every terminal to have its street on one side, and
    /// gives the turn back in <see cref="TerminalPlan.Frame"/>.
    /// </summary>
    public static Transform3D Stand(TerminalPlan plan)
    {
        var (o, x, z) = (plan.Frame.Origin, plan.Frame.AxisX, plan.Frame.AxisZ);
        return new Transform3D(new Basis(new Vector3(x.X, 0, x.Y), Vector3.Up, new Vector3(z.X, 0, z.Y)), new Vector3(o.X, 0, o.Y));
    }

    /// <summary>How its ground meets its walls once it is planned: what <see cref="TerminalGround"/> lays round it.</summary>
    public (TerminalApron Apron, Turn Frame)? Laid { get; set; }

    /// <summary>The ground between its walls and an apron that stops short of them, null where there is none.</summary>
    public required ApronStrip? Strip { get; init; }

    /// <summary>How high the ground may stand before its street doors, over its floor; null where no kerb is near.</summary>
    public KerbGround? Street { get; init; }

    /// <summary>Whether a point of the terminal's plan is inside the airport's boundary; true where none is known.</summary>
    public bool InAirport(Vector2 p) => (_boundary ??= new Region(Site.Boundary.Outer.Select(In).ToList())) is not { Outer.Length: >= 3 } b || b.Contains(p);
    private Region? _boundary;

    /// <summary>A point of the airport's plan in the terminal's.</summary>
    public Vector2 In(SitePoint p) => In(Frame, Site, p);

    /// <summary>How far to the left of the nose a gate's door is wanted when its bridge is not mapped, m.</summary>
    private const double BridgeSide = 14;

    private static Vector2 In(EnuFrame frame, AirportSite site, SitePoint p)
    {
        var (x, _, z) = frame.ToLocal(site.ToGeo(p).ToEcef());
        // to the millimetre: the projection's last bits are the platform's, and every peer plans from the same numbers (PlanMath)
        return new Vector2((float)Math.Round(x, 3), (float)Math.Round(z, 3));
    }

    /// <summary>
    /// Every terminal of an airport whose ground is known. Stands go to the terminal they touch; remote ones, boarded by bus, to
    /// those with the bus gates, else to the nearest with a street (<see cref="Homes"/>). A terminal without a kerb where another has one is reached only from airside: a satellite.
    /// </summary>
    public static List<TerminalPlace> Of(AirportSite site)
    {
        var all = new List<TerminalPlace>();
        var known = site.Terminals.Where(t => t.Outline.Outer.Count >= 3 && double.IsFinite(t.Base)).OrderBy(t => t.Id, StringComparer.Ordinal).ToList();
        if (known.Count == 0) return all;
        var kerbs = site.Landside.Kerbs.Where(k => k.Line.Count > 1).ToLookup(k => k.Terminal);
        bool Street(SiteTerminal t) => kerbs.Contains(t.Id);
        var mains = known.Where(Street).ToList();
        if (mains.Count == 0) mains.Add(known.MaxBy(t => Math.Abs(Area(t.Outline.Outer)))!);

        // positions painted over one another are one stand: the largest
        var stands = new List<SiteStand>();
        foreach (var s in site.Stands.Where(s => s.Use == ApronUse.Passenger).OrderByDescending(s => s.Size).ThenBy(s => s.Id, StringComparer.Ordinal))
            if (!stands.Any(o => o.Excludes?.Contains(s.Id) == true || s.Excludes?.Contains(o.Id) == true)) stands.Add(s);
        stands.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        var homes = Homes(site, known, mains, stands);
        // who flies from a dock without a street checks in, is searched and claims his bags in the terminals that have one
        double through = stands.Where(s => mains.All(m => m.Id != homes[s.Id])).Sum(s => (double)TerminalNorms.Passengers(Seats(s.Size)));
        double floor = mains.Sum(m => Math.Abs(Area(m.Outline.Outer)));

        SiteKerb? KerbOf(SiteTerminal t) => kerbs[t.Id].OrderBy(k => k.Layer).ThenByDescending(k => k.Line.Count).FirstOrDefault();
        var floors = known.ToDictionary(t => t, t => TerminalLevelling.Of(site, t, KerbOf(t), mains.Contains(t)));
        foreach (var t in known)
        {
            var middle = Middle(t.Outline.Outer);
            var kerb = KerbOf(t);
            var levels = floors[t];
            var geo = site.ToGeo(middle, levels.Floor);
            var frame = new EnuFrame(new Geodetic(geo.Lat, geo.Lon, geo.H));
            Vector2 P(SitePoint p) => In(frame, site, p);
            var outline = t.Outline.Outer.Select(P).ToList();
            var holes = t.Outline.Holes.Where(h => h.Count >= 3).Select(h => (IReadOnlyList<Vector2>)h.Select(P).ToList()).ToList();
            // a control tower in it stands on the ground by itself, and the floor goes round it
            var whole = new Region(outline, holes);
            var region = whole;
            var (towers, cuts, lifts) = (new List<Region>(), new List<Region>(), new List<TowerLift>());
            foreach (var b in site.Buildings.Where(b => TerminalTowers.In(t, b)))
            {
                var foot = TerminalTowers.Of(b);
                var walls = TerminalTowers.Walls(b, foot);
                var cut = new Region(TerminalTowers.Cut(t, walls).Select(P).ToList());
                region = Round(region, cut);
                cuts.Add(cut);
                if (foot.Shaft <= 0) towers.Add(new Region(walls.Select(P).ToList()));
                if (TerminalTowers.Door(site, b) is { Into: { } into } d && into == t)
                    lifts.Add(new TowerLift(P(d.At), (P(d.At + SitePoint.Dir(d.Outward) * 10) - P(d.At)).Normalized()));
            }
            // too little of it left: the building stays, and the tower on it
            if (region.Area < TerminalTowers.Least * whole.Area) continue;
            bool main = mains.Contains(t);
            var served = new List<TerminalStand>();
            foreach (var s in stands)
            {
                bool contact = Contact(s);
                if (homes[s.Id] != t.Id) continue;
                var gate = site.Gates.FirstOrDefault(g => g.Stand == s.Id);
                var bridge = site.JetBridges.FirstOrDefault(b => b.Stand == s.Id);
                // a bridge nobody drew leaves the building where it would reach the door: off the aircraft's left, by its nose (#424)
                var door = !contact ? s.At : bridge == null ? gate?.At ?? s.At
                    : bridge.Line.Count > 1 ? bridge.Root : s.At + SitePoint.Dir(s.Heading - 90) * BridgeSide;
                served.Add(new TerminalStand(s.Id, P(door), Seats(s.Size), contact, gate is { Ref.Length: > 0 } ? gate.Ref : s.Ref.Length > 0 ? s.Ref : null));
            }
            // the ground round its walls as every terminal's street leaves it, its neighbours' too
            KerbGround? Before(SiteTerminal o) => floors[o] is var f && KerbOf(o) is { } k
                ? KerbGround.Of(o, k, f.Floor + (f.Uphill == UphillSide.Street ? f.Storey : 0) - levels.Floor, k.Ground - levels.Floor, P) : null;
            var streets = known.Select(Before).OfType<KerbGround>().ToList();
            float Rim(double own, SitePoint off) => (float)Math.Round(streets.Aggregate(own - levels.Floor, (y, s) => s.Settled(P(off), (float)y)), 2);
            var station = site.Landside.Stops.Where(s => s.Kind is LandsideStopKind.Station or LandsideStopKind.StationEntrance)
                .OrderBy(s => s.At.DistanceTo(middle)).FirstOrDefault(s => s.At.DistanceTo(middle) < 400);
            var input = new TerminalInput
            {
                Key = $"{site.Code}-{t.Id}", Role = main ? TerminalRole.Main : TerminalRole.Satellite, Outline = region.Outer, Holes = region.Holes,
                Towers = cuts, Lifts = lifts, Through = main ? (float)Math.Round(through * Math.Abs(Area(t.Outline.Outer)) / floor) : 0,
                BaseY = 0, RoofY = levels.Roof, Uphill = levels.Uphill, Storey = levels.Storey,
                Rim = t.Round.Zip(SiteLevels.Points(t.Outline.Outer)).Select(r => new TerminalRim(P(r.Second.Wall), Rim(r.First, r.Second.Off))).ToList(),
                Beside = known.Where(o => o != t && Near(o.Outline.Outer, t.Outline.Outer)).Select(o => new Region(o.Outline.Outer.Select(P).ToList())).ToList(),
                 Levels = t.IsInferred(nameof(SiteTerminal.Levels)) ? null : t.Levels, Storeys = t.IsInferred(nameof(SiteTerminal.Levels)) ? null : t.Levels,
                Stands = served, Kerb = kerb == null ? null : P(Along(kerb.Line)), Station = station == null ? null : P(station.At),
                Country = Country(site.Code), Pois = t.Pois.Select(p => Poi(p, P(p.At))).OfType<TerminalPoi>().ToList(),
            };
            all.Add(new TerminalPlace { Site = site, Terminal = t, Input = input, Frame = frame, Outline = region, Whole = whole, Towers = towers, Strip = ApronStrip.Of(site, t, region, P), Street = Before(t), Radius = outline.Max(p => p.Length()), Floor = geo.H });
        }
        return all;
    }

    /// <summary>How many bus gates a terminal with a street has when it has no gate mapped.</summary>
    private const int StreetGates = 6;

    private static bool Contact(SiteStand s) => s.Kind == StandKind.Contact && s.Terminal != null;

    /// <summary>
    /// The terminal each stand's passengers wait in, by its id. The remote stands are shared by the terminals with bus gates as
    /// many as each has of them, the nearest first (#2965); where none is mapped they go to the nearest terminal with a street.
    /// A terminal with a street and no gate at all takes part too: the crowd only knows who flies from where he checks in.
    /// </summary>
    private static Dictionary<string, string> Homes(AirportSite site, List<SiteTerminal> known, List<SiteTerminal> mains, List<SiteStand> stands)
    {
        var homes = stands.Where(Contact).ToDictionary(s => s.Id, s => s.Terminal!, StringComparer.Ordinal);
        var remote = stands.Where(s => !Contact(s)).ToList();
        var gates = known.Select(t => (Terminal: t, Count: site.Gates.Count(g => g.Stand == null && g.Terminal == t.Id))).Where(g => g.Count > 0).ToList();
        if (gates.Count > 0) gates.AddRange(mains.Where(m => gates.All(g => g.Terminal != m) && !homes.ContainsValue(m.Id)).Select(m => (m, StreetGates)));
        int all = gates.Sum(g => g.Count);
        // (whole stands that add up to all of them)
        var left = new Dictionary<string, int>(StringComparer.Ordinal);
        int before = 0;
        foreach (var (t, count) in gates)
        {
            left[t.Id] = remote.Count * (before + count) / all - remote.Count * before / all;
            before += count;
        }
        foreach (var (s, t, _) in remote.SelectMany(s => gates.Select(g => (Stand: s, g.Terminal, Far: Middle(g.Terminal.Outline.Outer).DistanceTo(s.At))))
                     .OrderBy(p => p.Far).ThenBy(p => p.Stand.Id, StringComparer.Ordinal).ThenBy(p => p.Terminal.Id, StringComparer.Ordinal))
            if (left[t.Id] > 0 && homes.TryAdd(s.Id, t.Id)) left[t.Id]--;
        foreach (var s in remote) homes.TryAdd(s.Id, mains.MinBy(m => Middle(m.Outline.Outer).DistanceTo(s.At))!.Id);
        return homes;
    }

    /// <summary>
    /// Whether an airport's network that came in takes the place of a different one known: the server's always that of this copy's
    /// own, never the other way round, and of two of one origin the later.
    /// </summary>
    public static bool Replaces(bool served, int order, bool knownServed, int knownOrder) => served == knownServed ? order > knownOrder : served;

    /// <summary>Seats of a usual aircraft of a size class.</summary>
    public static int Seats(AircraftCode size) => size switch
    {
        AircraftCode.A => 9, AircraftCode.B => 50, AircraftCode.C => 164, AircraftCode.D => 220, AircraftCode.E => 300, _ => 480,
    };

    /// <summary>The border's rule by the country in the code: Canada and the United States have their own ICAO letters.</summary>
    public static TerminalCountry Country(string icao) => icao.Length == 4 && icao[0] is 'C' or 'K' ? TerminalCountry.NorthAmerica : TerminalCountry.Schengen;

    private static TerminalPoi? Poi(SitePoi p, Vector2 at)
    {
        ZoneKind? kind = p.Tag switch
        {
            "amenity=toilets" => ZoneKind.Toilets,
            "amenity=restaurant" or "amenity=cafe" or "amenity=fast_food" or "amenity=bar" or "amenity=pub" or "amenity=food_court" => ZoneKind.Food,
            "amenity=car_rental" => ZoneKind.CarRental,
            _ => p.Tag.StartsWith("shop=", StringComparison.Ordinal) ? ZoneKind.Shop : null,
        };
        return kind is { } k ? new TerminalPoi(k, at, p.Name.Length > 0 ? p.Name : null, p.Levels.Count > 0 ? (float)p.Levels[0] : null) : null;
    }

    /// <summary>Whether two rings' boxes are a few metres apart at most.</summary>
    private static bool Near(List<SitePoint> a, List<SitePoint> b)
    {
        const double by = TerminalApron.Flat + TerminalApron.Flange;
        return a.Min(p => p.X) < b.Max(p => p.X) + by && b.Min(p => p.X) < a.Max(p => p.X) + by && a.Min(p => p.Y) < b.Max(p => p.Y) + by && b.Min(p => p.Y) < a.Max(p => p.Y) + by;
    }

    /// <summary>The largest part of a region round a cut; the cut moved by a hair where the two only touch.</summary>
    private static Region Round(Region of, Region cut)
    {
        for (int k = 0; k < 12; k++)
        {
            var by = new Vector2(0.0037f * k, 0.0023f * k * (k % 2 == 0 ? 1 : -1));
            if (of.Minus(cut.Map(p => p + by)) is { } parts) return parts.Count == 0 ? of : parts.MaxBy(p => p.Area)!;
        }
        return of;
    }

    /// <summary>The middle of a ring's box: the plan's origin only has to be near.</summary>
    private static SitePoint Middle(List<SitePoint> ring) => new((ring.Min(p => p.X) + ring.Max(p => p.X)) / 2, (ring.Min(p => p.Y) + ring.Max(p => p.Y)) / 2);

    private static double Area(List<SitePoint> ring)
    {
        double a = 0;
        for (int i = 0; i < ring.Count; i++) { var (p, q) = (ring[i], ring[(i + 1) % ring.Count]); a += p.X * q.Y - q.X * p.Y; }
        return a / 2;
    }

    /// <summary>The point halfway along a line.</summary>
    private static SitePoint Along(List<SitePoint> line)
    {
        double half = 0;
        for (int i = 1; i < line.Count; i++) half += line[i].DistanceTo(line[i - 1]) / 2;
        for (int i = 1; i < line.Count; i++)
        {
            double d = line[i].DistanceTo(line[i - 1]);
            if (half <= d && d > 0) return line[i - 1] + (line[i] - line[i - 1]) * (half / d);
            half -= d;
        }
        return line[^1];
    }
}
