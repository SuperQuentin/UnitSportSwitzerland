using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Landside;

/// <summary>What stands and grows in front of an airport that a walk goes round, on the site's plane.</summary>
public sealed class LandsideData
{
    public List<AccessRoad> Roads { get; } = [];
    /// <summary>The buildings' footprints, as rings.</summary>
    public List<SitePoint[]> Buildings { get; } = [];
    public List<SitePoint> Trees { get; } = [];
    /// <summary>Walls, fences, rails, poles, shelters, street clutter: what else stops somebody on foot (<see cref="SolidGround"/>), as lines.</summary>
    public List<(SitePoint A, SitePoint B)> Solids { get; } = [];
    /// <summary>Where the ground is too steep to walk (<see cref="SolidGround.Steep"/>), a point a metre.</summary>
    public List<SitePoint> Steep { get; } = [];
    /// <summary>The ways on foot over bridges and through underpasses, at their own height.</summary>
    public List<AccessDeck> Decks { get; } = [];
    /// <summary>The bays painted in the car parks (#3076).</summary>
    public List<AccessBay> CarBays { get; } = [];
    /// <summary>Car park surfaces, sidewalk patches and painted crossings of the road tiles, as triangles.</summary>
    public List<(SitePoint[] Ring, AccessSurface Surface)> Patches { get; } = [];
}

/// <summary>
/// The street side of one terminal (#2633), the only copy of where its kerb's bays, its marked walks and their posts are: signs,
/// drawing and bots all read it. A pure function of the airport's network, the terminal's street doors and the built ground.
/// </summary>
public sealed class LandsidePlan
{
    /// <summary>A car park smaller than this is no passenger's, and only so many are signed.</summary>
    private const int MinPlaces = 40, MostParks = 8;
    /// <summary>The furthest one walks from: a stop, and a car park to a terminal with a check-in (some 15 minutes), metres.</summary>
    private const double Furthest = 700, ParkFurthest = 1000;
    /// <summary>A stop this far from every street door is no way to the terminal where a nearer one of its kind is, metres.</summary>
    private const double StopFurthest = 400;
    /// <summary>An entrance is a station's this near to it, metres.</summary>
    private const double EntranceReach = 400;

    /// <summary>A cell whose middle is this near something solid is not walked, metres.</summary>
    private const double Clear = 0.6;

    public required AccessGround Ground { get; init; }
    public required AccessWalks Walks { get; init; }
    public required List<KerbBay> Bays { get; init; }
    /// <summary>The bridges the walks may go over: what <see cref="AccessWalk.Over"/> counts.</summary>
    public required IReadOnlyList<AccessDeck> Decks { get; init; }
    public required IReadOnlyList<AccessRoad> Roads { get; init; }

    /// <summary>
    /// Whether one can park there (#3322): one floor on open ground, where the bays are (#3266), or a house of several that was
    /// built with a way in (#3398). Any other parking house is a closed building in the survey's data.
    /// </summary>
    public static bool CanPark(SiteCarPark p) => p.House != null || p is { Levels: 1, Layer: 0, Underground: false };

    /// <summary>The passenger car parks of an airport, houses too, whether one can drive into them or not: the public streets lead to them.</summary>
    public static List<SiteCarPark> PublicParks(AirportSite site)
    {
        // an airport that numbers its car parks means those: what has neither number nor name beside them is somebody else's
        int numbers = Numbers(site).Count;
        return site.Landside.CarParks.FindAll(p => !p.Private && !SaysPrivate(p.Name) && (numbers < 3 || p.Name.Length > 0 || Label(p) != null)
            && !p.Underground && p.Capacity >= MinPlaces && p.Area.Outer.Count >= 3);
    }

    private static HashSet<string> Numbers(AirportSite site) => site.Landside.CarParks.Select(Label).OfType<string>().ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The car parks passengers are led to, each with the terminal it belongs to (the nearest with a street) and the label every sign gives
    /// it, on foot and on the road: its own number, or the next one nobody has. Only those one can park in, and walk from to a check-in.
    /// </summary>
    public static List<(SiteCarPark Park, SiteTerminal Terminal, string Label)> CarParksOf(AirportSite site)
    {
        var streets = Terminal.TerminalPlace.Arrivals(site);
        if (streets.Count == 0) return [];
        double Wall(SiteTerminal t, SitePoint p) => SiteGeometry.NearestOnRing(t.Outline.Outer, p).Distance;
        var known = PublicParks(site).OrderByDescending(p => p.Capacity).ThenBy(p => p.Id, StringComparer.Ordinal).ToList();
        // of two that claim one number the larger has it, a house too: its number is on its wall
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in known)
            if (Label(p) is { } label && !labels.ContainsValue(label)) labels[p.Id] = label;
        var own = known.Where(CanPark).Select(p => (Park: p, At: SiteGeometry.Centroid(p.Area.Outer)))
            .Select(p => (p.Park, p.At, Terminal: streets.MinBy(t => Wall(t, p.At))!))
            .Where(p => Wall(p.Terminal, p.At) < ParkFurthest)
            .GroupBy(p => p.Terminal).SelectMany(g => g.Take(MostParks)).ToList();
        var numbers = Numbers(site);
        int n = 0;
        var list = new List<(SiteCarPark, SiteTerminal, string)>();
        foreach (var t in streets)
            foreach (var p in own.Where(p => p.Terminal == t).OrderBy(p => Wall(t, p.At)))
            {
                if (!labels.TryGetValue(p.Park.Id, out var label))
                {
                    do label = $"P{++n}"; while (numbers.Contains(label) || labels.ContainsValue(label));
                    labels[p.Park.Id] = label;
                }
                list.Add((p.Park, t, label));
            }
        return list;
    }

    /// <summary>The places people walk from: public car parks, stops and the station of this terminal.</summary>
    /// <param name="led">Whether the public streets lead to a stop (<see cref="StreetReach.Leads"/>): one behind the fence, for the shuttles
    /// between the piers and the buses to the aircraft, is nobody's way in. Null: the roads are not known yet, every stop.</param>
    public static List<AccessPlace> PlacesOf(AirportSite site, SiteTerminal terminal, Func<AccessPlaceKind, SitePoint, bool>? led = null)
    {
        var places = new List<AccessPlace>();
        double Wall(SitePoint p) => SiteGeometry.NearestOnRing(terminal.Outline.Outer, p).Distance;
        // each car park and stop belongs to the nearest terminal with a street and a check-in
        var streets = Terminal.TerminalPlace.Arrivals(site);
        bool Ours(SitePoint p) => streets.All(t => t == terminal || SiteGeometry.NearestOnRing(t.Outline.Outer, p).Distance >= Wall(p));
        double Nearest(SitePoint p) => streets.Append(terminal).Min(t => SiteGeometry.NearestOnRing(t.Outline.Outer, p).Distance);
        foreach (var (p, _, label) in CarParksOf(site).Where(p => p.Terminal == terminal))
            places.Add(new AccessPlace(p.Id, AccessPlaceKind.CarPark, label, p.House is { } h ? h.Gate + h.GateOut * 1.5 : SiteGeometry.Centroid(p.Area.Outer), p.Provenance) { Edge = p.Area.Outer });
        // one station serves the terminals round it: of those near enough, the one nearest to any check-in, not to this one's (a map built
        // before #3322 has people mover stops among them, and between buildings one of those may be nearer)
        var trains = site.Landside.Stops.Where(s => s.Kind is LandsideStopKind.Station or LandsideStopKind.StationEntrance && Wall(s.At) < (Ours(s.At) ? Furthest : StopFurthest)
            && led?.Invoke(AccessPlaceKind.Station, s.At) != false).ToList();
        if (led != null && trains.Where(s => s.Kind == LandsideStopKind.Station).OrderBy(s => Nearest(s.At)).ThenBy(s => s.Id, StringComparer.Ordinal).FirstOrDefault() is { } station)
            trains.RemoveAll(s => s != station && (s.Kind == LandsideStopKind.Station || s.At.DistanceTo(station.At) >= EntranceReach));
        foreach (var s in site.Landside.Stops.Where(s => trains.Contains(s) || s.Kind is not (LandsideStopKind.Station or LandsideStopKind.StationEntrance) && Wall(s.At) < Furthest && Ours(s.At))
            .OrderBy(s => s.Id, StringComparer.Ordinal))
        {
            var kind = s.Kind switch
            {
                LandsideStopKind.Bus => AccessPlaceKind.Bus, LandsideStopKind.Tram => AccessPlaceKind.Tram, LandsideStopKind.TaxiRank => AccessPlaceKind.TaxiRank,
                _ => AccessPlaceKind.Station,
            };
            if (led?.Invoke(kind, s.At) == false) continue;
            // a station is walked to by its entrance; its own point may lie on the tracks, or under the ground
            if (s.Kind == LandsideStopKind.Station && trains.Any(o => o.Kind == LandsideStopKind.StationEntrance && o.At.DistanceTo(s.At) < EntranceReach)) continue;
            // poles of one stop, entrances of one station: signed once
            if (places.Any(o => o.Kind == kind && o.At.DistanceTo(s.At) < 40)) continue;
            places.Add(new AccessPlace(s.Id, kind, kind == AccessPlaceKind.Bus && s.Ref is { Length: > 0 and <= 2 } r ? r : "", s.At, s.Provenance)
            {
                // (an entrance is called by its street, if at all: what it leads to has the name)
                Name = kind != AccessPlaceKind.Station ? "" : trains.Where(o => o.Kind == LandsideStopKind.Station && o.At.DistanceTo(s.At) < EntranceReach).MinBy(o => o.At.DistanceTo(s.At))?.Name ?? s.Name,
                Shared = kind == AccessPlaceKind.Station && !Ours(s.At),
            });
        }
        return places;
    }

    /// <summary>The plan in one number: what the peers' copies are compared by.</summary>
    public ulong Fingerprint()
    {
        ulong h = 14695981039346656037;
        void Add(SitePoint p)
        {
            foreach (long v in new[] { (long)Math.Round(p.X * 10), (long)Math.Round(p.Y * 10) }) h = (h ^ (ulong)v) * 1099511628211;
        }
        foreach (var w in Walks.Walks) w.Line.ForEach(Add);
        foreach (var p in Walks.Posts) Add(p.At);
        foreach (var b in Bays) b.Edge.ForEach(Add);
        return h;
    }

    /// <summary>A car park whose name keeps passengers out ("P45 (privé)"), where no tag does.</summary>
    private static bool SaysPrivate(string name) => new[] { "privé", "private", "privat", "staff", "personnel", "personal", "employees" }.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>A car park's own number, when it is one a sign can carry: "P3", "P31-32", "Parking 3".</summary>
    private static string? Label(SiteCarPark p) => Label(p.Ref ?? "", p.Name);

    public static string? Label(string reference, string name)
    {
        // (a number said in words is what its signs show; a code beside it is the building's)
        if (name.Split(' ') is [var word, var number] && word.StartsWith("Park", StringComparison.OrdinalIgnoreCase) && number.Length <= 3 && number.All(char.IsAsciiDigit)) return $"P{number}";
        foreach (string s in new[] { reference, name })
        {
            string first = s.Split(' ', ',', '(')[0];
            if (first.Length is > 1 and <= 6 && first[0] == 'P' && char.IsAsciiDigit(first[1])) return first;
        }
        return null;
    }

    /// <param name="doors">Just outside the terminal's street doors.</param>
    public static LandsidePlan Of(AirportSite site, SiteTerminal terminal, IReadOnlyList<SitePoint> doors, LandsideData data)
    {
        double Walk(AccessPlace p) => doors.Min(d => d.DistanceTo(p.At));
        List<AccessPlace> Near(List<AccessPlace> of) => of.FindAll(p => p.Kind == AccessPlaceKind.CarPark || Walk(p) < StopFurthest || !of.Exists(o => o.Kind == p.Kind && Walk(o) < Walk(p)));
        var places = Near(PlacesOf(site, terminal, new StreetReach(site, data.Roads).Leads));
        // (those behind the fence too: the way from another may go round by the ground they lie on)
        var all = Near(PlacesOf(site, terminal)).Concat(places).Select(p => p.At).Concat(doors).Concat(terminal.Outline.Outer).ToList();
        const double margin = 60;
        var ground = new AccessGround(new(all.Min(p => p.X) - margin, all.Min(p => p.Y) - margin), new(all.Max(p => p.X) + margin, all.Max(p => p.Y) + margin));
        // (a street, a path or a sidewalk up the bank is one all the same)
        foreach (var p in data.Steep) ground.Dot(p, 0.6, AccessSurface.Bank);
        foreach (var p in site.Landside.CarParks) if (!p.Underground) ground.Fill(p.Area.Outer, AccessSurface.Parking, p.Area.Holes);
        foreach (var (ring, s) in data.Patches) if (s is AccessSurface.Parking or AccessSurface.Sidewalk) ground.Fill(ring, s);
        ground.Lay(data.Roads);
        foreach (var (ring, s) in data.Patches) if (s is AccessSurface.Carriageway or AccessSurface.Zebra) ground.Fill(ring, s);
        // what nobody walks on: the airside, and what is built
        foreach (var a in site.Aprons) ground.Fill(a.Area.Outer, AccessSurface.Blocked, a.Area.Holes);
        foreach (var r in site.Runways) ground.Band([r.A.At, r.B.At], -r.Width / 2 - 30, r.Width / 2 + 30, AccessSurface.Blocked);
        foreach (var e in site.Taxi.Edges) ground.Band([site.Taxi.Nodes[e.A].At, .. e.Via ?? [], site.Taxi.Nodes[e.B].At], -15, 15, AccessSurface.Blocked);
        foreach (var b in data.Buildings) ground.Fill(b, AccessSurface.Blocked);
        foreach (var t in data.Trees) ground.Dot(t, 0.6, AccessSurface.Blocked);
        foreach (var (a, b) in data.Solids)
            if (a.DistanceTo(b) < 0.5) ground.Dot((a + b) * 0.5, Clear, AccessSurface.Blocked); else ground.Band([a, b], -Clear, Clear, AccessSurface.Blocked);
        foreach (var t in site.Terminals) ground.Fill(t.Outline.Outer, AccessSurface.Blocked, t.Outline.Holes);
        // (a door's own step is always free: the raster may have closed it)
        foreach (var d in doors) if (ground.At(d) == AccessSurface.Blocked) ground.Dot(d, 1, AccessSurface.Open);
        ground.Lay(data.CarBays);
        ground.Lay(data.Decks);

        var walks = new AccessWalks(ground, doors, places);
        var bays = new List<KerbBay>();
        // the ground floor's kerb; a ramp to the upper floor has the drop-off alone and no post of ours yet
        if (site.Landside.Kerbs.Where(k => k.Terminal == terminal.Id).OrderBy(k => k.Layer).ThenByDescending(k => SiteGeometry.Length(k.Line)).FirstOrDefault() is { Layer: 0 } kerb)
            bays = KerbPlan.Of(kerb, terminal, doors, site.Landside.Stops, data.Roads, walks.Crossings.Select(c => (c.From + c.To) * 0.5).ToList());
        return new LandsidePlan { Ground = ground, Walks = walks, Bays = bays, Decks = data.Decks, Roads = data.Roads };
    }
}
