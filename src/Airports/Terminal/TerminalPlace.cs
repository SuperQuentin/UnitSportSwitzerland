using Godot;
using UnitSport.Airports.Ramp;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// A terminal of an airport's network (#2580) as the planner reads it, and where it stands on the Earth: the plan's frame is the
/// plane touching the Earth in the middle of its outline, x east and z south, its floor at 0.
/// </summary>
public sealed partial class TerminalPlace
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

    /// <summary>The nearest wall before the nose wheel a link still goes round the nose from; and how near beside the body a door has no room for the shortest bridge, m.</summary>
    private const double TightNose = 9.5, TightSide = 10.6;

    /// <summary>
    /// Where the gate's door is wanted for a bridge nobody drew: off the aircraft's left, by its nose (#424). But where the building comes out between two
    /// aircraft and the gate is in that stub, too near beside the body for the shortest bridge, it is wanted in the wall before the nose (#3346).
    /// </summary>
    private static SitePoint BridgeDoor(SiteStand s, SitePoint gate, SiteTerminal t)
    {
        SitePoint ahead = SitePoint.Dir(s.Heading), left = SitePoint.Dir(s.Heading - 90), d = gate - s.At;
        double before = SiteGeometry.Dot(d, ahead), aside = SiteGeometry.Dot(d, left);
        SitePoint usual = s.At + left * BridgeSide;
        if (aside is < 2 or > TightSide || before > TightNose) return usual;
        double wall = double.MaxValue;
        var ring = t.Outline.Outer;
        for (int i = 0; i < ring.Count; i++)
        {
            SitePoint a = ring[i] - s.At, b = ring[(i + 1) % ring.Count] - s.At;
            double l0 = SiteGeometry.Dot(a, left), l1 = SiteGeometry.Dot(b, left);
            if (l0 > 0 == l1 > 0) continue;
            double f = SiteGeometry.Dot(a, ahead) + (SiteGeometry.Dot(b, ahead) - SiteGeometry.Dot(a, ahead)) * l0 / (l0 - l1);
            if (f > TightNose && f < wall) wall = f;
        }
        return wall < 60 ? s.At + ahead * wall : usual;
    }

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
        var (known, mains) = Buildings(site);
        if (known.Count == 0) return all;
        var stands = Passengers(site);
        var homes = Homes(site, known, mains, stands);
        var buses = BusGates(site, known, stands, homes);
        var ways = Ways(site, known, mains, stands, homes, buses);
        var sector = Sector(site, mains, stands, homes, buses);

        var stand = site.Terminals.Where(Stands).ToList();
        foreach (var shell in Shells(site, known, mains))
        {
            var (t, kerb, levels, frame, region, whole, towers, cuts, lifts) = shell;
            var middle = Middle(t.Outline.Outer);
            Vector2 P(SitePoint p) => In(frame, site, p);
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
                    : bridge.Line.Count > 1 ? bridge.Root : gate != null ? BridgeDoor(s, gate.At, t) : s.At + SitePoint.Dir(s.Heading - 90) * BridgeSide;
                served.Add(new TerminalStand(s.Id, P(door), Seats(s.Size), contact, buses.TryGetValue(s.Id, out string? bus) ? bus : GateName(site, s), Second: sector.Contains(s.Id), Walked: contact && bridge == null));
            }
            // the ground round its walls as every terminal's street leaves it, its neighbours' too
            var streets = known.Select(shell.Street).OfType<KerbGround>().ToList();
            float Rim(double own, SitePoint off) => (float)Math.Round(streets.Aggregate(own - levels.Floor, (y, s) => s.Settled(P(off), (float)y)), 2);
            var buswalls = served.Exists(s => !s.Contact) && BusWalls.Of(site).TryGetValue(t.Id, out var stops)
                ? stops.Select(w => new TerminalBusWall(P(w.At), (P(w.At + SitePoint.Dir(w.Facing) * 10) - P(w.At)).Normalized())).ToList() : [];
            var station = site.Landside.Stops.Where(s => s.Kind is LandsideStopKind.Station or LandsideStopKind.StationEntrance)
                .OrderBy(s => s.At.DistanceTo(middle)).FirstOrDefault(s => s.At.DistanceTo(middle) < 400);
            var (upper, decks, before) = Above(site, t, levels.Floor, P);
            var input = new TerminalInput
            {
                Key = $"{site.Code}-{t.Id}", Role = main ? TerminalRole.Main : TerminalRole.Satellite, Outline = region.Outer, Holes = region.Holes,
                Towers = cuts, Lifts = lifts, Ways = ways[t.Id],
                Through = main ? (float)Math.Round(stands.Where(s => ways[t.Id].Any(w => w.To == homes[s.Id])).Sum(s => (double)TerminalNorms.Passengers(Seats(s.Size)))) : 0,
                BaseY = 0, RoofY = levels.Roof, Uphill = levels.Uphill, Storey = levels.Storey,
                Rim = t.Round.Zip(SiteLevels.Points(t.Outline.Outer)).Select(r => new TerminalRim(P(r.Second.Wall), Rim(r.First, r.Second.Off))).ToList(),
                Beside = stand.Where(o => o != t && Near(o.Outline.Outer, t.Outline.Outer)).Select(o => new Region(o.Outline.Outer.Select(P).ToList())).ToList(),
                 Levels = t.IsInferred(nameof(SiteTerminal.Levels)) ? null : t.Levels, Storeys = t.IsInferred(nameof(SiteTerminal.Levels)) ? null : t.Levels,
                Stands = served, BusWalls = buswalls, Kerb = kerb == null ? null : P(Along(kerb.Line)), Upper = upper, UpperDecks = decks, UpperWall = before, Station = station == null ? null : P(station.At),
                Country = Country(site.Code), Second = served.Exists(s => s.Second) ? SecondCountry.At(site.Code) : null, Pois = t.Pois.Select(p => Poi(p, P(p.At))).OfType<TerminalPoi>().ToList(),
            };
            all.Add(new TerminalPlace { Site = site, Terminal = t, Input = input, Frame = frame, Outline = region, Whole = whole, Towers = towers, Strip = ApronStrip.Of(site, t, region, P), Street = shell.Street(t), Radius = whole.Outer.Max(p => p.Length()), Floor = shell.Floor });
        }
        return all;
    }

    /// <summary>A building before anybody is in it: its ground and walls without the towers in it. <paramref name="Street"/>: how a building's street leaves the ground, in this one's frame.</summary>
    private sealed record Shell(SiteTerminal Terminal, SiteKerb? Kerb, TerminalLevelling.Levels Levels, EnuFrame Frame, Region Outline, Region Whole, List<Region> Towers, List<Region> Cuts, List<TowerLift> Lifts)
    {
        public required Func<SiteTerminal, KerbGround?> Street { get; init; }
        /// <summary>The ground floor, ellipsoidal metres.</summary>
        public required double Floor { get; init; }
    }

    private static IEnumerable<Shell> Shells(AirportSite site, List<SiteTerminal> known, List<SiteTerminal> mains)
    {
        var floors = known.ToDictionary(t => t, t => TerminalLevelling.Of(site, t, KerbOf(site, t), mains.Contains(t)));
        foreach (var t in known)
        {
            var levels = floors[t];
            var geo = site.ToGeo(Middle(t.Outline.Outer), levels.Floor);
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
            yield return new(t, KerbOf(site, t), levels, frame, region, whole, towers, cuts, lifts)
            {
                Floor = geo.H,
                Street = o => floors[o] is var f && KerbOf(site, o) is { } k
                    ? KerbGround.Of(o, k, f.Floor + (f.Uphill == UphillSide.Street ? f.Storey : 0) - levels.Floor, k.Ground - levels.Floor, P) : null,
            };
        }
    }

    /// <summary>
    /// The streets before the buildings of <see cref="Of"/>, each in its building's frame, for whoever lays the ground only: nobody is given a stand or
    /// a bus door for them, which can take seconds (<see cref="BusWalls"/>) and is not known yet while a network is read (#3107).
    /// </summary>
    public static List<(EnuFrame Frame, KerbGround Street)> Streets(AirportSite site)
    {
        var (known, mains) = Buildings(site);
        return [.. Shells(site, known, mains).Select(s => (s.Frame, Street: s.Street(s.Terminal))).Where(s => s.Street != null).Select(s => (s.Frame, s.Street!))];
    }

    /// <summary>What one walks on up there lies this far over the street's own height, metres: <c>ForecourtShape.Over</c>, which the plans' tool is built without.</summary>
    public const float DeckOver = 0.08f;
    /// <summary>The street's height is asked for every so far along it; farther from its middle one it is another street's, metres.</summary>
    private const double KerbEvery = 6, OneStreet = 2, WallEvery = 2;

    /// <summary>
    /// Its street on a deck, by its height over the ground floor, and what is built up there: the decks of the forecourt that carries it (#3192, #3240) without the houses
    /// in them; another terminal's deck has a height of its own. Nothing where the region's roads have no street at such a height (<see cref="SiteKerb.Up"/>): a mapped layer alone builds no deck.
    /// </summary>
    private static (List<TerminalRim> Street, List<Region> Decks, List<TerminalRim> Wall) Above(AirportSite site, SiteTerminal t, double floor, Func<SitePoint, Vector2> P)
    {
        var kerb = site.Landside.Kerbs.Where(k => k.Terminal == t.Id && k.Layer > 0 && k.Line.Count > 1 && double.IsFinite(k.Up))
            .OrderByDescending(k => (int)k.Line.Zip(k.Line.Skip(1)).Sum(p => p.First.DistanceTo(p.Second))).ThenBy(k => k.Id, StringComparer.Ordinal).FirstOrDefault();
        if (kerb == null) return ([], [], []);
        List<Vector2> Ring(IEnumerable<SitePoint> r) => [.. r.Select(P)];
        var courts = site.Landside.Forecourts.Where(c => c.Decks.Any(d => kerb.Line.Any(p => SiteGeometry.Contains(d, p) || SiteGeometry.NearestOnRing(d.Outer, p).Distance < 3))).ToList();
        // as high as the deck is built there: a street is not level (the kerb's own height is its middle one)
        var level = new Forecourts.Level(courts.SelectMany(c => c.Upper));
        float Up(SitePoint p) => (float)Math.Round((level.Empty || level.At(p) is var up && Math.Abs(up - kerb.Up) > OneStreet ? kerb.Up : up) + DeckOver - floor, 2);
        // and right before the wall, where a door's landing would be: from there to the street it may climb by more than a sill
        var wall = new List<TerminalRim>();
        var ring = t.Outline.Outer;
        for (int i = 0; i < ring.Count; i++)
        {
            var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
            double long_ = a.DistanceTo(b);
            if (long_ < 0.5) continue;
            var (dx, dy) = ((b.X - a.X) / long_, (b.Y - a.Y) / long_);
            int n = Math.Max(1, (int)(long_ / WallEvery));
            for (int k = 0; k < n; k++)
                foreach (int side in new[] { -1, 1 })
                {
                    double s = (k + 0.5) * long_ / n, off = side * TerminalDoor.Landing;
                    var q = new SitePoint(a.X + dx * s - dy * off, a.Y + dy * s + dx * off);
                    if (!SiteGeometry.Contains(t.Outline, q) && courts.Any(c => c.Decks.Any(d => SiteGeometry.Contains(d, q)))) wall.Add(new TerminalRim(P(q), Up(q)));
                }
        }
        return ([.. LandsideRules.Every(kerb.Line, KerbEvery).Select(p => new TerminalRim(P(p), Up(p)))],
            [.. courts.SelectMany(c => c.Decks.Select(d => new Region(Ring(d.Outer), d.Holes.Concat(c.Houses.Select(h => h.Area.Outer)).Select(h => (IReadOnlyList<Vector2>)Ring(h)))))], wall);
    }

    /// <summary>The street before a terminal, the lowest and longest where there are several; null for one without.</summary>
    internal static SiteKerb? KerbOf(AirportSite site, SiteTerminal t) =>
        site.Landside.Kerbs.Where(k => k.Line.Count > 1 && k.Terminal == t.Id).OrderBy(k => k.Layer).ThenByDescending(k => k.Line.Count).FirstOrDefault();

    private static bool Stands(SiteTerminal t) => t.Outline.Outer.Count >= 3 && double.IsFinite(t.Base);

    /// <summary>The buildings whose ground is known, that have room for a plan (<see cref="TerminalFit"/>) and somebody in them (<see cref="Idle"/>), and those of them with a street; at least the largest counts as one.</summary>
    private static (List<SiteTerminal> Known, List<SiteTerminal> Mains) Buildings(AirportSite site)
    {
        var small = TerminalFit.Small(site);
        var known = site.Terminals.Where(t => Stands(t) && !small.Contains(t.Id)).OrderBy(t => t.Id, StringComparer.Ordinal).ToList();
        if (known.Where(t => !Idle(site, t, known)).ToList() is { Count: > 0 } used) known = used;
        var mains = known.Where(t => KerbOf(site, t) != null && !Pier(site, t, known)).ToList();
        if (mains.Count == 0 && known.Count > 0) mains.Add(known.MaxBy(t => Math.Abs(Area(t.Outline.Outer)))!);
        return (known, mains);
    }

    /// <summary>
    /// Whether nobody would ever be in a building the map calls a terminal (#3171): no street, no aircraft and no gate at it, no tower one goes up from
    /// inside, and on nobody's way. It stays the ordinary building it is, as one without room does; a furnished hall without a door would be seen through the glass only.
    /// </summary>
    private static bool Idle(AirportSite site, SiteTerminal t, List<SiteTerminal> known) => KerbOf(site, t) == null && !OnTheWay(site, t, known)
        && !site.Stands.Any(s => s.Terminal == t.Id && s.Use == ApronUse.Passenger) && !site.Gates.Any(g => g.Terminal == t.Id)
        && !site.Buildings.Any(b => TerminalTowers.In(t, b));

    private static bool OnTheWay(AirportSite site, SiteTerminal t, List<SiteTerminal> known) =>
        (Math.Abs(Area(t.Outline.Outer)) >= Hub || site.Buildings.Any(b => TerminalTowers.In(t, b))) && known.Count(o => o != t && Apart(o, t) < Touching) >= 2;

    /// <summary>
    /// The terminals people come to by road and on foot: those with a street and a check-in, no pier and no hut (#2999). Every one with a street
    /// where no building's ground is known.
    /// </summary>
    public static List<SiteTerminal> Arrivals(AirportSite site)
    {
        var (known, mains) = Buildings(site);
        return site.Terminals.Where(t => (known.Count == 0 || mains.Contains(t)) && site.Landside.Kerbs.Exists(k => k.Terminal == t.Id)).ToList();
    }

    /// <summary>The passengers' stands; positions painted over one another are one: the largest.</summary>
    private static List<SiteStand> Passengers(AirportSite site)
    {
        var stands = new List<SiteStand>();
        foreach (var s in site.Stands.Where(s => s.Use == ApronUse.Passenger).OrderByDescending(s => s.Size).ThenBy(s => s.Id, StringComparer.Ordinal))
            if (!stands.Any(o => o.Excludes?.Contains(s.Id) == true || s.Excludes?.Contains(o.Id) == true)) stands.Add(s);
        stands.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        return stands;
    }

    /// <summary>The passengers' stands that have a gate in a terminal's plan, by id: of two in each other's way only one has.</summary>
    public static HashSet<string> Served(AirportSite site) => Passengers(site).Select(s => s.Id).ToHashSet(StringComparer.Ordinal);

    private static bool Contact(SiteStand s) => s.Kind == StandKind.Contact && s.Terminal != null;

    /// <summary>
    /// The terminal each stand's passengers wait in, by its id. The remote stands are shared by the terminals with bus gates as
    /// many as each has of them, the nearest first (#2965); where none is mapped they go to the nearest terminal with a street.
    /// </summary>
    private static Dictionary<string, string> Homes(AirportSite site, List<SiteTerminal> known, List<SiteTerminal> mains, List<SiteStand> stands)
    {
        var homes = stands.Where(Contact).ToDictionary(s => s.Id, s => s.Terminal!, StringComparer.Ordinal);
        var remote = stands.Where(s => !Contact(s)).ToList();
        var gates = known.Select(t => (Terminal: t, Count: site.Gates.Count(g => g.Stand == null && g.Terminal == t.Id))).Where(g => g.Count > 0).ToList();
        // not from a building no bus gets to, where another has a wall it stops at (#3082)
        if (gates.Count > 1 && BusWalls.Of(site) is var walls && gates.Exists(g => walls.ContainsKey(g.Terminal.Id))) gates.RemoveAll(g => !walls.ContainsKey(g.Terminal.Id));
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

    private static string? GateName(AirportSite site, SiteStand s) =>
        site.Gates.FirstOrDefault(g => g.Stand == s.Id) is { Ref.Length: > 0 } gate ? gate.Ref : s.Ref.Length > 0 ? s.Ref : null;

    /// <summary>Stands boarded by bus have a door for three of them, eight in a building at most.</summary>
    internal static int BusDoors(int stands) => stands == 0 ? 0 : Math.Clamp((stands + 2) / 3, 1, BusDoorsMost);
    internal const int BusDoorsMost = 8;

    /// <summary>
    /// What the door says that the bus to each remote stand leaves from: the bus gates mapped in its terminal, else the names of its
    /// first stands. The schedule has the same (<see cref="BusGates(AirportSite)"/>), so a board, a pass and the door agree in every building.
    /// </summary>
    private static Dictionary<string, string> BusGates(AirportSite site, List<SiteTerminal> known, List<SiteStand> stands, Dictionary<string, string> homes)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var t in known)
        {
            var remote = stands.Where(s => !Contact(s) && homes[s.Id] == t.Id).ToList();
            var doors = site.Gates.Where(g => g.Stand == null && g.Terminal == t.Id && g.Ref.Length > 0).Select(g => g.Ref).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            if (doors.Count == 0) doors = remote.Select(s => GateName(site, s)).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
            int n = Math.Min(BusDoors(remote.Count), doors.Count);
            // one lounge for many stands rather than a door no bus gets to (#3082); beside those places there is room for one more
            if (remote.Count > 0 && BusWalls.Of(site).TryGetValue(t.Id, out var walls)) n = Math.Min(n, walls.Count + 1);
            for (int i = 0; i < remote.Count && n > 0; i++) names[remote[i].Id] = doors[i % n];
        }
        return names;
    }

    /// <summary>
    /// The buildings that remote stands may be boarded from, whichever of them have the buses in the end: where bus gates are mapped those, else the
    /// nearest to the stands. It asks for no way a bus drives, so what stands on the aprons may hang on it.
    /// </summary>
    public static HashSet<string> BusBuildings(AirportSite site)
    {
        var (known, mains) = Buildings(site);
        var with = known.Where(t => site.Gates.Any(g => g.Stand == null && g.Terminal == t.Id)).Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        if (with.Count > 0 || known.Count == 0) return with;
        var stands = Passengers(site);
        var homes = Homes(site, known, mains, stands);
        return [.. stands.Where(s => !Contact(s)).Select(s => homes[s.Id])];
    }

    /// <summary>The gate every remote stand is boarded from and its terminal, by the stand's id: the plans' own, without making them.</summary>
    public static Dictionary<string, (string Terminal, string Gate)> BusGates(AirportSite site)
    {
        var (known, mains) = Buildings(site);
        if (known.Count == 0) return [];
        var stands = Passengers(site);
        var homes = Homes(site, known, mains, stands);
        return BusGates(site, known, stands, homes).ToDictionary(b => b.Key, b => (homes[b.Key], b.Value), StringComparer.Ordinal);
    }

    /// <summary>
    /// A dock without a stand of its own is on the way when it is this large, square metres, and lies between the others, at two of
    /// them at least: a hall of shops. One by itself (a terminal of former times, open for a season) is an ordinary building (<see cref="Idle"/>), and so
    /// is a small one; but one with a control tower in it is planned however small, and a hall nobody can come to is none (#3337).
    /// </summary>
    private const double Hub = 2500;
    /// <summary>Two buildings this near are one to who walks through them, metres.</summary>
    private const double Touching = 5;

    /// <summary>
    /// Whether a building with a street is another terminal's pier (#3007): it touches one of twice its floor or more, aircraft stand at
    /// it, and its street is a side door, not a third as long as the other's. Its passengers check in over there.
    /// </summary>
    private static bool Pier(AirportSite site, SiteTerminal t, List<SiteTerminal> known)
    {
        static double Long(SiteKerb? k) => k == null ? 0 : k.Line.Zip(k.Line.Skip(1)).Sum(p => p.First.DistanceTo(p.Second));
        double own = Long(KerbOf(site, t)), floor = Math.Abs(Area(t.Outline.Outer));
        return own > 0 && site.Stands.Any(s => Contact(s) && s.Terminal == t.Id && s.Use == ApronUse.Passenger)
            && known.Any(o => o != t && Long(KerbOf(site, o)) > 3 * own && Math.Abs(Area(o.Outline.Outer)) >= 2 * floor && Apart(o, t) < Touching);
    }
    /// <summary>The most docks one terminal has a cabin to.</summary>
    private const int MostWays = 8;

    /// <summary>
    /// The ways between the airport's buildings (#2977): from every dock to the terminal its passengers check in at, one with a street
    /// and a third of the largest one's floor, and back. By the building's id.
    /// </summary>
    private static Dictionary<string, IReadOnlyList<TerminalPassage>> Ways(AirportSite site, List<SiteTerminal> known, List<SiteTerminal> mains, List<SiteStand> stands,
        Dictionary<string, string> homes, Dictionary<string, string> buses)
    {
        var ways = known.ToDictionary(t => t.Id, _ => (IReadOnlyList<TerminalPassage>)[], StringComparer.Ordinal);
        double Floor(SiteTerminal t) => Math.Abs(Area(t.Outline.Outer));
        double most = mains.Max(Floor);
        var large = mains.Where(m => Floor(m) * 3 >= most).ToList();
        var its = stands.ToLookup(s => homes[s.Id], StringComparer.Ordinal);
        List<string> Gates(string terminal) => its[terminal].Select(s => buses.TryGetValue(s.Id, out string? bus) ? bus : GateName(site, s)).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        // the nearest; for one far from all of them, whose way is long anyway, the one with the most room left for its passengers
        float Load(string terminal) => its[terminal].Sum(s => (float)Seats(s.Size));
        var load = large.ToDictionary(m => m.Id, m => Load(m.Id), StringComparer.Ordinal);
        var docks = new List<(SiteTerminal Dock, SiteTerminal Main)>();
        foreach (var (d, near) in known.Except(mains).Where(d => its.Contains(d.Id) || OnTheWay(site, d, known))
            .Select(d => (Dock: d, Near: large.OrderBy(m => Apart(m, d)).ThenBy(m => m.Id, StringComparer.Ordinal).First()))
            .OrderBy(d => Apart(d.Near, d.Dock) > TerminalNorms.FarDock).ThenByDescending(d => Load(d.Dock.Id)).ThenBy(d => d.Dock.Id, StringComparer.Ordinal))
        {
            var main = Apart(near, d) <= TerminalNorms.FarDock ? near : large.OrderBy(m => (load[m.Id] + Load(d.Id)) / Floor(m)).ThenBy(m => m.Id, StringComparer.Ordinal).First();
            load[main.Id] += Load(d.Id);
            docks.Add((d, main));
        }
        var abroad = BeyondBorder(site, docks, its);
        foreach (var m in large)
        {
            var mine = docks.Where(d => d.Main == m).OrderByDescending(d => its[d.Dock.Id].Sum(s => Seats(s.Size))).ThenBy(d => d.Dock.Id, StringComparer.Ordinal).Take(MostWays).Select(d => d.Dock).ToList();
            var said = TerminalNames.Groups([Gates(m.Id), .. mine.Select(d => Gates(d.Id))]);
            ways[m.Id] = [.. mine.Select((d, i) => new TerminalPassage(d.Id, d.Name, Metres(m, d), said[i + 1], [.. its[d.Id].Select(s => s.Id)], Offset(d), abroad.Contains(d.Id)))];
            foreach (var d in mine) ways[d.Id] = [new TerminalPassage(m.Id, m.Name, Metres(m, d), said[0], [.. its[m.Id].Select(s => s.Id)], Offset(d), abroad.Contains(d.Id))
                { Passing = its.Contains(d.Id) ? [] : [.. mine.Prepend(m).SelectMany(o => its[o.Id]).Select(s => s.Id)] }];
        }
        return ways;
        static float Metres(SiteTerminal a, SiteTerminal b) => (float)Math.Round(Apart(a, b));
        static int Offset(SiteTerminal dock)
        {
            uint h = 2166136261;
            foreach (char c in dock.Id) h = (h ^ c) * 16777619;
            return (int)(h % 60);
        }
    }

    /// <summary>
    /// Which gates are for flights abroad is mapped nowhere. Where an airport has docks that stand alone, far from every terminal, the
    /// farthest one with enough stands at its walls is: all its passengers come by the one way, where a border costs nobody else a step.
    /// And so is every dock most of whose stands are for wide-body aircraft (#3007): these fly far, and a border is on the way.
    /// </summary>
    private static HashSet<string> BeyondBorder(AirportSite site, List<(SiteTerminal Dock, SiteTerminal Main)> docks, ILookup<string, SiteStand> stands)
    {
        if (Country(site.Code).Border == BorderRule.None) return [];
        var far = docks.Where(d => Apart(d.Dock, d.Main) > TerminalNorms.FarDock && stands[d.Dock.Id].Count(Contact) >= TerminalNorms.BorderDock)
            .OrderByDescending(d => Apart(d.Dock, d.Main)).ThenBy(d => d.Dock.Id, StringComparer.Ordinal).Select(d => d.Dock.Id).Take(1);
        var wide = docks.Select(d => d.Dock.Id).Where(d => stands[d].Where(Contact).ToList() is { Count: > 0 } at && at.Count(s => s.Size > AircraftCode.D) * 2 > at.Count);
        return far.Concat(wide).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The docks beyond the border, by their ids, without making a plan; none where the airport has none.</summary>
    public static HashSet<string> Abroad(AirportSite site)
    {
        var (known, mains) = Buildings(site);
        if (known.Count == 0) return [];
        var stands = Passengers(site);
        var homes = Homes(site, known, mains, stands);
        return Ways(site, known, mains, stands, homes, BusGates(site, known, stands, homes))
            .Where(w => !mains.Exists(m => m.Id == w.Key) && w.Value.Any(o => o.Abroad)).Select(w => w.Key).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Metres from a building's wall to another's.</summary>
    private static double Apart(SiteTerminal a, SiteTerminal b)
    {
        double best = double.MaxValue;
        foreach (var (from, to) in new[] { (a.Outline.Outer, b.Outline.Outer), (b.Outline.Outer, a.Outline.Outer) })
            foreach (var p in from)
                for (int i = 0; i < to.Count; i++)
                {
                    var (q, r) = (to[i], to[(i + 1) % to.Count]);
                    var (dx, dy) = (r.X - q.X, r.Y - q.Y);
                    double l = dx * dx + dy * dy, u = l > 0 ? Math.Clamp(((p.X - q.X) * dx + (p.Y - q.Y) * dy) / l, 0, 1) : 0;
                    best = Math.Min(best, p.DistanceTo(new SitePoint(q.X + dx * u, q.Y + dy * u)));
                }
        return best;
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
    internal static SitePoint Along(List<SitePoint> line)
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
