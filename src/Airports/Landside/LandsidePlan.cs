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
    /// <summary>Car park surfaces, sidewalk patches and painted crossings of the road tiles, as triangles.</summary>
    public List<(SitePoint[] Ring, AccessSurface Surface)> Patches { get; } = [];
}

/// <summary>
/// The street side of one terminal (#2633), the only copy of where its kerb's bays, its marked walks and their posts are: signs,
/// drawing and bots all read it. A pure function of the airport's network, the terminal's street doors and the built ground.
/// </summary>
public sealed class LandsidePlan
{
    /// <summary>A car park smaller than this is no passenger's, and only so many are signed; the furthest one walks from, metres.</summary>
    private const int MinPlaces = 40, MostParks = 6;
    private const double Furthest = 700;
    /// <summary>A stop this far from every street door is no way to the terminal where a nearer one of its kind is, metres.</summary>
    private const double StopFurthest = 400;

    /// <summary>A cell whose middle is this near something solid is not walked, metres.</summary>
    private const double Clear = 0.6;

    public required AccessGround Ground { get; init; }
    public required AccessWalks Walks { get; init; }
    public required List<KerbBay> Bays { get; init; }

    /// <summary>The places people walk from: public car parks, stops and the station of this terminal.</summary>
    public static List<AccessPlace> PlacesOf(AirportSite site, SiteTerminal terminal)
    {
        var places = new List<AccessPlace>();
        double Wall(SitePoint p) => SiteGeometry.NearestOnRing(terminal.Outline.Outer, p).Distance;
        // each car park and stop belongs to the nearest terminal with a street
        var streets = site.Terminals.Where(t => t == terminal || site.Landside.Kerbs.Any(k => k.Terminal == t.Id)).ToList();
        bool Ours(SitePoint p) => streets.All(t => t == terminal || SiteGeometry.NearestOnRing(t.Outline.Outer, p).Distance >= Wall(p));
        int n = 0;
        // an airport that numbers its car parks means those: what has neither number nor name beside them is somebody else's
        var numbers = site.Landside.CarParks.Select(Label).OfType<string>().ToHashSet(StringComparer.Ordinal);
        bool Passengers(SiteCarPark p) => !p.Private && !SaysPrivate(p.Name) && (numbers.Count < 3 || p.Name.Length > 0 || Label(p) != null);
        foreach (var (p, at) in site.Landside.CarParks.Where(p => Passengers(p) && !p.Underground && p.Capacity >= MinPlaces && p.Area.Outer.Count >= 3)
                     .Select(p => (Park: p, At: SiteGeometry.Centroid(p.Area.Outer))).Where(p => Wall(p.At) < Furthest && Ours(p.At))
                     .OrderByDescending(p => p.Park.Capacity).ThenBy(p => p.Park.Id, StringComparer.Ordinal).Take(MostParks).OrderBy(p => Wall(p.At)))
        {
            string label = Label(p) ?? "";
            while (label.Length == 0 || places.Any(o => o.Label == label) || Label(p) != label && numbers.Contains(label)) label = $"P{++n}";
            places.Add(new AccessPlace(p.Id, AccessPlaceKind.CarPark, label, at, p.Provenance));
        }
        foreach (var s in site.Landside.Stops.Where(s => Wall(s.At) < Furthest && Ours(s.At)).OrderBy(s => s.Id, StringComparer.Ordinal))
        {
            var kind = s.Kind switch
            {
                LandsideStopKind.Bus => AccessPlaceKind.Bus, LandsideStopKind.Tram => AccessPlaceKind.Tram, LandsideStopKind.TaxiRank => AccessPlaceKind.TaxiRank,
                _ => AccessPlaceKind.Station,
            };
            // a station is walked to by its entrance; its own point may lie on the tracks, or under the ground
            if (s.Kind == LandsideStopKind.Station && site.Landside.Stops.Any(o => o.Kind == LandsideStopKind.StationEntrance && Ours(o.At) && o.At.DistanceTo(s.At) < 400)) continue;
            // poles of one stop, entrances of one station: signed once
            if (places.Any(o => o.Kind == kind && o.At.DistanceTo(s.At) < 40)) continue;
            places.Add(new AccessPlace(s.Id, kind, kind == AccessPlaceKind.Bus && s.Ref is { Length: > 0 and <= 2 } r ? r : "", s.At, s.Provenance));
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

    /// <summary>A car park's own number, when it is one a sign can carry: "P3", "P31-32".</summary>
    private static string? Label(SiteCarPark p)
    {
        foreach (string s in new[] { p.Ref ?? "", p.Name })
        {
            string first = s.Split(' ', ',', '(')[0];
            if (first.Length is > 1 and <= 6 && first[0] == 'P' && char.IsAsciiDigit(first[1])) return first;
        }
        return null;
    }

    /// <param name="doors">Just outside the terminal's street doors.</param>
    public static LandsidePlan Of(AirportSite site, SiteTerminal terminal, IReadOnlyList<SitePoint> doors, LandsideData data)
    {
        var places = PlacesOf(site, terminal);
        double Walk(AccessPlace p) => doors.Min(d => d.DistanceTo(p.At));
        places = places.Where(p => p.Kind == AccessPlaceKind.CarPark || Walk(p) < StopFurthest || !places.Any(o => o.Kind == p.Kind && Walk(o) < Walk(p))).ToList();
        var all = places.Select(p => p.At).Concat(doors).Concat(terminal.Outline.Outer).ToList();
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

        var walks = new AccessWalks(ground, doors, places);
        var bays = new List<KerbBay>();
        // the ground floor's kerb; a ramp to the upper floor has the drop-off alone and no post of ours yet
        if (site.Landside.Kerbs.Where(k => k.Terminal == terminal.Id).OrderBy(k => k.Layer).ThenByDescending(k => SiteGeometry.Length(k.Line)).FirstOrDefault() is { Layer: 0 } kerb)
            bays = KerbPlan.Of(kerb, terminal, doors, site.Landside.Stops, data.Roads, walks.Crossings.Select(c => (c.From + c.To) * 0.5).ToList());
        return new LandsidePlan { Ground = ground, Walks = walks, Bays = bays };
    }
}
