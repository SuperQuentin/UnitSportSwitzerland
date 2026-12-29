using System.Globalization;

namespace UnitSport.Terrain.Format.Airports;

/// <summary>Terminals, the other buildings, and what is on a terminal's town side: kerb, car parks, stops (#2580). Pure.</summary>
public static class LandsideRules
{
    /// <summary>A terminal smaller than this is a passage or a canopy, m².</summary>
    private const double MinTerminalArea = 250;

    /// <summary>A storey of a terminal, and what its roof adds, m; and the sane range of a height read from a survey.</summary>
    private const double Storey = 4.5, Roof = 1.5, MinHeight = 4, MaxHeight = 60;

    private static int Int(string s) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;

    /// <summary>
    /// The terminals: <c>aeroway=terminal</c> buildings (not canopies, passages or parts of another one), the largest first. When none is
    /// mapped, a <c>building=transportation</c> or <c>building=terminal</c> within 250 m of a taxiway.
    /// </summary>
    public static List<SiteTerminal> Terminals(IReadOnlyList<AirportFeature> features, IReadOnlyList<IReadOnlyList<SitePoint>> taxiways, SiteSurvey survey)
    {
        var areas = features.Where(f => f.IsArea && f.Is("aeroway", "terminal") && !f.Is("building", "roof")).ToList();
        if (areas.Count == 0)
            areas = features.Where(f => f.IsArea && f.Tag("building") is "terminal" or "transportation"
                && taxiways.Any(t => SiteGeometry.NearestOnLine(t, SiteGeometry.Centroid(f.Points)).Distance < 250)).ToList();
        var list = new List<SiteTerminal>();
        foreach (var f in areas.OrderByDescending(f => Math.Abs(SiteGeometry.SignedArea(f.Points))).ThenBy(f => f.Source, StringComparer.Ordinal))
        {
            var outline = SiteGeometry.Area(f.Points, f.Holes);
            if (outline.Outer.Count < 3 || SiteGeometry.AreaOf(outline) < MinTerminalArea) continue;
            // a part mapped inside another terminal's outline
            if (list.Any(t => outline.Outer.Count(p => SiteGeometry.InRing(t.Outline.Outer, p) || SiteGeometry.NearestOnRing(t.Outline.Outer, p).Distance < 0.5) >= outline.Outer.Count * 0.9)) continue;
            // a bridge building between two others
            if (Int(f.Tag("building:min_level")) > 0 && f.Tag("building:part").Length > 0) continue;
            var t = new SiteTerminal { Source = f.Source, Ref = f.Tag("ref"), Name = f.Tag("name"), Outline = outline };
            Fill(f, outline, survey, t, out double b, out double h);
            (t.Base, t.Height) = (b, h);
            t.Levels = Int(f.Tag("building:levels"));
            if (t.Levels <= 0) { t.Levels = Math.Max(1, (int)Math.Round((h - Roof) / Storey)); t.MarkInferred(nameof(SiteTerminal.Levels)); }
            t.LevelsBelow = Int(f.Tag("building:levels:underground"));
            if (t.LevelsBelow == 0) t.LevelsBelow = Math.Max(0, -(int)Math.Floor(StandRules.Levels(f.Tag("level")).DefaultIfEmpty(0).Min()));
            list.Add(t);
        }
        SiteIds.Assign(list, "terminal");
        // what is mapped inside them
        foreach (var f in features.OrderBy(f => f.Source, StringComparer.Ordinal))
        {
            if (PoiTag(f) is not { } tag) continue;
            var p = f.IsNode ? f.Points[0] : f.IsArea ? SiteGeometry.Centroid(f.Points) : f.Points[f.Points.Count / 2];
            if (list.FirstOrDefault(t => SiteGeometry.Contains(t.Outline, p)) is not { } home) continue;
            home.Pois.Add(new() { Id = f.Source, Source = f.Source, Ref = f.Tag("ref"), Name = f.Tag("name"), Tag = tag, At = p, Levels = StandRules.Levels(f.Tag("level")) });
        }
        return list;
    }

    /// <summary>The tag that says what an indoor element is; null for a building, a gate or a plain wall.</summary>
    private static string? PoiTag(AirportFeature f)
    {
        if (f.Tag("building").Length > 0 || f.Tag("building:part").Length > 0) return null;
        if (f.Tag("conveying").Length > 0) return "conveying=" + f.Tag("conveying");
        if (f.Is("highway", "elevator") || f.Is("highway", "steps")) return "highway=" + f.Tag("highway");
        foreach (string key in new[] { "aeroway", "shop", "amenity", "tourism", "office", "vending" })
            if (f.Tag(key) is { Length: > 0 } v && v is not ("gate" or "terminal" or "jet_bridge" or "parking_position" or "apron" or "taxiway" or "navigationaid" or "parking"))
                return $"{key}={v}";
        return f.Tag("indoor") is "room" or "area" or "corridor" ? "indoor=" + f.Tag("indoor") : null;
    }

    /// <summary>A building's foot and height: the survey's, a <c>height</c> tag first; storeys when there is neither.</summary>
    private static void Fill(AirportFeature f, SiteArea outline, SiteSurvey survey, SiteRecord record, out double foot, out double height)
    {
        foot = survey.LowestRound(outline);
        if (RunwayRules.Metres(f.Tag("height")) is { } tagged) { height = tagged; return; }
        record.MarkInferred(nameof(SiteTerminal.Height));
        double top = survey.RoofOf(outline);
        double levels = Math.Max(1, Int(f.Tag("building:levels")));
        height = !double.IsNaN(top) && !double.IsNaN(foot) && top - foot >= MinHeight ? Math.Min(top - foot, MaxHeight)
            : record is SiteBuilding { Role: BuildingRole.Tower } ? 25
            : record is SiteBuilding { Role: BuildingRole.Hangar or BuildingRole.Cargo } ? Math.Clamp(Math.Sqrt(SiteGeometry.AreaOf(outline)) * 0.25, 5, 25)
            : levels * Storey + Roof;
        height = Math.Round(height, 1);
    }

    /// <summary>Tower, fire station, hangars and cargo sheds inside the airport.</summary>
    public static List<SiteBuilding> Buildings(IReadOnlyList<AirportFeature> features, Func<SitePoint, bool> inside, IReadOnlyList<SiteTerminal> terminals, SiteSurvey survey)
    {
        var list = new List<SiteBuilding>();
        foreach (var f in features.OrderBy(f => f.IsArea ? 0 : 1).ThenBy(f => f.Source, StringComparer.Ordinal))
        {
            if (!f.IsArea && !f.IsNode || RoleOf(f) is not { } role) continue;
            var at = f.IsNode ? f.Points[0] : SiteGeometry.Centroid(f.Points);
            if (!inside(at)) continue;
            // the same tower or fire station mapped as an area and as a node in it
            if (f.IsNode && list.Any(b => b.Role == role && SiteGeometry.NearestOnRing(b.Outline.Outer, at).Distance < 60)) continue;
            // a node gets the footprint its kind usually has
            double r = role == BuildingRole.Tower ? 4 : 15;
            var outline = f.IsArea ? SiteGeometry.Area(f.Points, f.Holes) : SiteGeometry.Area([at + new SitePoint(-r, -r), at + new SitePoint(r, -r), at + new SitePoint(r, r), at + new SitePoint(-r, r)]);
            var b = new SiteBuilding { Role = role, Source = f.Source, Name = f.Tag("name"), Ref = f.Tag("ref"), Outline = outline };
            if (f.IsNode) b.MarkInferred(nameof(SiteBuilding.Outline));
            Fill(f, outline, survey, b, out double foot, out double h);
            (b.Base, b.Height) = (foot, h);
            list.Add(b);
        }
        list = list.OrderBy(b => b.Role).ThenByDescending(b => b.Role == BuildingRole.Tower ? b.Height : 0).ThenBy(b => b.Source, StringComparer.Ordinal).ToList();
        SiteIds.Assign(list, "building");
        return list;
    }

    private static BuildingRole? RoleOf(AirportFeature f)
    {
        if (f.Is("aeroway", "tower") || f.Is("aeroway", "control_tower") || f.Is("service", "aircraft_control") && f.Is("man_made", "tower")
            || f.Tag("tower:type") is "aircraft_control" or "airport_control") return BuildingRole.Tower;
        if (f.Is("amenity", "fire_station") || f.Is("building", "fire_station")) return f.Is("location", "underground") ? null : BuildingRole.FireStation;
        if (f.Is("aeroway", "hangar") || f.Is("building", "hangar")) return f.IsArea ? BuildingRole.Hangar : null;
        if (f.IsArea && f.Tag("building").Length > 0 && IsCargo(f.Tag("name"))) return BuildingRole.Cargo;
        return null;
    }

    public static bool IsCargo(string s) => s.Contains("cargo", StringComparison.OrdinalIgnoreCase) || s.Contains("fret", StringComparison.OrdinalIgnoreCase)
        || s.Contains("fracht", StringComparison.OrdinalIgnoreCase) || s.Contains("freight", StringComparison.OrdinalIgnoreCase);

    // ---- kerbs ----------------------------------------------------------------------------------

    private static readonly HashSet<string> Roads =
        ["service", "unclassified", "residential", "tertiary", "secondary", "primary", "tertiary_link", "secondary_link", "primary_link", "living_street", "road"];

    public static bool IsPublicRoad(AirportFeature f) => f.IsLineOrRing() && Roads.Contains(f.Tag("highway")) && f.Tag("access") is not ("no" or "private" or "permit" or "official")
        && f.Tag("service") is not ("parking_aisle" or "emergency_access") && f.Tag("tunnel").Length == 0;

    private static bool IsLineOrRing(this AirportFeature f) => f.Points.Count >= 2;

    /// <summary>The road's stretch counted as a terminal's kerb: this near its wall, m, and at least so long.</summary>
    private const double KerbReach = 40, KerbMin = 25;

    /// <summary>
    /// Each terminal's set-down roads: on every road layer the longest stretch of public road along its wall. A terminal with no
    /// such road that has contact stands gets one along its longest wall away from the apron.
    /// </summary>
    public static List<SiteKerb> Kerbs(IReadOnlyList<AirportFeature> features, IReadOnlyList<SiteTerminal> terminals, Func<SitePoint, bool> airside)
    {
        var kerbs = new List<SiteKerb>();
        var roads = features.Where(IsPublicRoad).OrderBy(f => f.Source, StringComparer.Ordinal).ToList();
        foreach (var t in terminals)
        {
            var best = new SortedDictionary<int, (double Score, List<SitePoint> Line, AirportFeature F)>();
            foreach (var f in roads)
            {
                var line = f.Closed ? f.Points.Append(f.Points[0]).ToList() : f.Points;
                foreach (var part in Along(line, t, airside))
                {
                    double score = SiteGeometry.Length(part) * (f.Is("service", "drive-through") ? 1.5 : 1);
                    int layer = Math.Max(0, Int(f.Tag("layer")));
                    if (!best.TryGetValue(layer, out var b) || score > b.Score) best[layer] = (score, f.Is("oneway", "-1") ? part.AsEnumerable().Reverse().ToList() : part, f);
                }
            }
            foreach (var (layer, b) in best)
                kerbs.Add(new() { Source = b.F.Source, Ref = b.F.Tag("name"), Line = b.Line, Terminal = t.Id, Layer = layer });
        }
        // none anywhere: along the main terminal's longest wall away from the apron
        if (kerbs.Count == 0 && terminals.Count > 0)
        {
            var t = terminals[0];
            var ring = StandRules.Walls(t.Outline.Outer, 4);
            int side = -1;
            double longest = 0;
            for (int i = 0; i < ring.Count; i++)
            {
                var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
                var front = (a + b) * 0.5 + SitePoint.Dir(SiteGeometry.OutwardHeading(ring, i)) * 25;
                if (a.DistanceTo(b) > longest && !airside(front)) (longest, side) = (a.DistanceTo(b), i);
            }
            if (side >= 0)
            {
                var off = SitePoint.Dir(SiteGeometry.OutwardHeading(ring, side)) * 10;
                kerbs.Add(new() { Provenance = Provenance.Inferred, Line = [ring[side] + off, ring[(side + 1) % ring.Count] + off], Terminal = t.Id });
            }
        }
        SiteIds.Assign(kerbs, "kerb");
        return kerbs;
    }

    /// <summary>The stretches of a line that stay beside a terminal's wall, outside it and off the airside.</summary>
    private static IEnumerable<List<SitePoint>> Along(List<SitePoint> line, SiteTerminal t, Func<SitePoint, bool> airside)
    {
        var ring = t.Outline.Outer;
        if (line.Min(p => SiteGeometry.NearestOnRing(ring, p).Distance) > 400) yield break;
        var current = new List<SitePoint>();
        foreach (var p in Every(line, 5))
        {
            bool beside = SiteGeometry.NearestOnRing(ring, p).Distance <= KerbReach && !SiteGeometry.InRing(ring, p) && !airside(p);
            if (beside) { current.Add(p); continue; }
            if (SiteGeometry.Length(current) >= KerbMin) yield return Tidy(current);
            current = new();
        }
        if (SiteGeometry.Length(current) >= KerbMin) yield return Tidy(current);

        static List<SitePoint> Tidy(List<SitePoint> l)
        {
            var r = new List<SitePoint> { l[0] };
            for (int i = 1; i < l.Count - 1; i++)
                if (SiteGeometry.AngleBetween(r[^1].HeadingTo(l[i]), l[i].HeadingTo(l[i + 1])) > 0.5) r.Add(l[i]);
            r.Add(l[^1]);
            return r;
        }
    }

    /// <summary>A line's own points with more between them, at most <paramref name="step"/> apart.</summary>
    public static IEnumerable<SitePoint> Every(IReadOnlyList<SitePoint> line, double step)
    {
        yield return line[0];
        for (int i = 1; i < line.Count; i++)
        {
            var (a, b) = (line[i - 1], line[i]);
            int n = Math.Max(1, (int)Math.Ceiling(a.DistanceTo(b) / step));
            for (int k = 1; k <= n; k++) yield return a + (b - a) * ((double)k / n);
        }
    }

    // ---- car parks and stops --------------------------------------------------------------------

    /// <summary>How far from a terminal's wall a car park or a stop still belongs to it, m.</summary>
    private const double CarParkReach = 700, StopReach = 400;

    public static List<SiteCarPark> CarParks(IEnumerable<AirportFeature> features, IReadOnlyList<SiteTerminal> terminals, Func<SitePoint, bool> airside)
    {
        var list = new List<SiteCarPark>();
        foreach (var f in features.Where(f => f.Is("amenity", "parking") && f.IsArea).OrderBy(f => f.Source, StringComparer.Ordinal))
        {
            var at = SiteGeometry.Centroid(f.Points);
            double area = Math.Abs(SiteGeometry.SignedArea(f.Points));
            if (area < 200 || airside(at) || Wall(terminals, at) > CarParkReach) continue;
            var p = new SiteCarPark
            {
                Source = f.Source, Ref = f.Tag("ref"), Name = f.Tag("name"), Area = SiteGeometry.Area(f.Points, f.Holes),
                Underground = f.Is("parking", "underground"), Private = f.Tag("access") is "private" or "no" or "permit",
                Levels = Math.Max(1, Int(f.Tag("building:levels"))), Capacity = Int(f.Tag("capacity")),
                Layer = Math.Max(Int(f.Tag("layer")), f.Tag("location") is "bridge" or "roof" or "rooftop" ? 1 : 0),
            };
            if (p.Levels == 1 && f.Is("parking", "multi-storey") && f.Tag("building:levels").Length == 0) { p.Levels = 4; p.MarkInferred(nameof(SiteCarPark.Levels)); }
            // 28 m² a place with its share of the aisle
            if (p.Capacity == 0) { p.Capacity = (int)(area / 28 * p.Levels); p.MarkInferred(nameof(SiteCarPark.Capacity)); }
            list.Add(p);
        }
        SiteIds.Assign(list, "carpark");
        return list;
    }

    public static List<SiteStop> Stops(IEnumerable<AirportFeature> features, IReadOnlyList<SiteTerminal> terminals)
    {
        var list = new List<SiteStop>();
        foreach (var f in features.OrderBy(f => f.Source, StringComparer.Ordinal))
        {
            LandsideStopKind? kind = f.Is("highway", "bus_stop") ? LandsideStopKind.Bus
                : f.Is("railway", "tram_stop") ? LandsideStopKind.Tram
                // (a people mover's stop is mapped as a station too, #3322: it takes nobody to a train)
                : f.Tag("railway") is "station" or "halt" && f.Tag("station") is not ("funicular" or "monorail" or "miniature" or "people_mover") ? LandsideStopKind.Station
                : f.Tag("railway") is "subway_entrance" or "train_station_entrance" ? LandsideStopKind.StationEntrance
                : f.Is("amenity", "taxi") ? LandsideStopKind.TaxiRank : null;
            if (kind == null) continue;
            var at = f.IsNode ? f.Points[0] : f.IsArea ? SiteGeometry.Centroid(f.Points) : f.Points[f.Points.Count / 2];
            if (Wall(terminals, at) > StopReach) continue;
            // both directions' poles, or a rank's several ways, stay apart; the same thing twice in one place does not
            if (list.Any(s => s.Kind == kind && s.At.DistanceTo(at) < 5)) continue;
            list.Add(new() { Kind = kind.Value, Source = f.Source, Ref = f.Tag("local_ref").Length > 0 ? f.Tag("local_ref") : f.Tag("ref"), Name = f.Tag("name"), At = at });
        }
        SiteIds.Assign(list, "stop");
        return list;
    }

    private static double Wall(IReadOnlyList<SiteTerminal> terminals, SitePoint p) =>
        terminals.Select(t => SiteGeometry.InRing(t.Outline.Outer, p) ? 0 : SiteGeometry.NearestOnRing(t.Outline.Outer, p).Distance).DefaultIfEmpty(double.MaxValue).Min();
}
