namespace UnitSport.Terrain.Format.Airports;

/// <summary>
/// What a region's built ground adds to the map (#2580): heights above the site's origin, NaN where unknown, and the
/// surveyed paved ground (swissTLM3D's) where there is one. Every member may be missing.
/// </summary>
public sealed class SiteSurvey
{
    public Func<SitePoint, double>? Ground { get; init; }
    /// <summary>The highest building point over a place, NaN where no building stands.</summary>
    public Func<SitePoint, double>? Roof { get; init; }
    /// <summary>Whether a place is paved movement area; null when no survey says.</summary>
    public Func<SitePoint, bool>? Paved { get; init; }

    public double GroundAt(SitePoint p) => Ground?.Invoke(p) is { } h ? Math.Round(h, 2) : double.NaN;

    /// <summary>The lowest ground round an outline.</summary>
    public double LowestRound(SiteArea a)
    {
        double low = double.NaN;
        if (Ground == null) return low;
        foreach (var p in LandsideRules.Every([.. a.Outer, a.Outer[0]], 10))
            if (Ground(p) is var h && !double.IsNaN(h) && !(h >= low)) low = h;
        return Math.Round(low, 2);
    }

    /// <summary>The height most of a building's roof is under (the 80th percentile over its plan: masts and plant rooms left out).</summary>
    public double RoofOf(SiteArea a)
    {
        if (Roof == null) return double.NaN;
        double x0 = a.Outer.Min(p => p.X), x1 = a.Outer.Max(p => p.X), y0 = a.Outer.Min(p => p.Y), y1 = a.Outer.Max(p => p.Y);
        double step = Math.Max(1, Math.Sqrt((x1 - x0) * (y1 - y0)) / 40);
        var h = new List<double>();
        for (double x = x0 + step / 2; x < x1; x += step)
            for (double y = y0 + step / 2; y < y1; y += step)
                if (new SitePoint(x, y) is var p && SiteGeometry.Contains(a, p) && Roof(p) is var v && !double.IsNaN(v)) h.Add(v);
        if (h.Count == 0) return double.NaN;
        h.Sort();
        return h[(int)(h.Count * 0.8)];
    }
}

/// <summary>
/// An <see cref="AirportSite"/> from what is mapped on an airport (#2580, <c>docs/notes/world/airports.md</c>): each fact is taken when
/// it is mapped and inferred by a rule when it is not, the same for every airport. Pure and deterministic: the same elements
/// give the same site, in whatever order they come.
/// </summary>
public static class AirportSiteBuilder
{
    /// <summary>The shortest runway an airport is made for, m.</summary>
    public const double MinRunway = 600;

    public const string OsmAttribution = "© OpenStreetMap contributors, ODbL 1.0";

    /// <summary>A taxiway's loose end this near another line was meant to meet it, m.</summary>
    private const double LooseEnd = 30;

    /// <summary>Fills an empty site (its code, names and origin set) from the mapped elements.</summary>
    public static AirportSite Build(AirportSite site, IReadOnlyList<AirportFeature> all, SiteSurvey? survey = null)
    {
        survey ??= new();
        var features = all.OrderBy(f => f.Source, StringComparer.Ordinal).ToList();
        if (site.Attribution.Length == 0) site.Attribution = OsmAttribution;

        // ---- the ground plan: boundary, runways, aprons -------------------------------------------
        var runways = RunwayRules.Build(features, MagneticField.Declination(site.Origin.Lat, site.Origin.Lon));
        site.Runways = runways.Select(r => r.Runway).ToList();
        if (site.Runways.Count == 0) return site;
        var field = features.Where(f => f.Is("aeroway", "aerodrome") && f.IsArea)
            .Where(f => SiteGeometry.InRing(f.Points, (site.Runways[0].A.At + site.Runways[0].B.At) * 0.5))
            .OrderByDescending(f => Math.Abs(SiteGeometry.SignedArea(f.Points))).FirstOrDefault();
        if (field != null) site.Boundary = SiteGeometry.Area(field.Points, field.Holes);
        bool Inside(SitePoint p) => field != null
            ? SiteGeometry.InRing(site.Boundary.Outer, p) || SiteGeometry.NearestOnRing(site.Boundary.Outer, p).Distance < 60
            : site.Runways.Any(r => SiteGeometry.Project(p, r.A.At, r.B.At).At.DistanceTo(p) < 800);
        bool AnyInside(AirportFeature f) => f.Points.Any(Inside);

        foreach (var f in features.Where(f => f.Is("aeroway", "apron") && f.IsArea && AnyInside(f)))
            site.Aprons.Add(new() { Source = f.Source, Ref = f.Tag("ref").Length > 0 ? f.Tag("ref") : f.Tag("name"), Area = SiteGeometry.Area(f.Points, f.Holes) });
        SiteIds.Assign(site.Aprons, "apron");

        var taxi = features.Where(f => f.Tag("aeroway") is "taxiway" or "taxilane" && f.Points.Count >= 2 && !f.Is("area", "yes") && AnyInside(f)).ToList();
        static List<SitePoint> LineOf(AirportFeature f) => f.Closed ? [.. f.Points, f.Points[0]] : f.Points;
        var taxiLines = taxi.Select(f => (IReadOnlyList<SitePoint>)LineOf(f)).ToList();

        site.Terminals = LandsideRules.Terminals(features.Where(AnyInside).ToList(), taxiLines, survey);
        site.Buildings = LandsideRules.Buildings(features, Inside, site.Terminals, survey);

        SiteApron? ApronAt(SitePoint p) => site.Aprons.FirstOrDefault(a => SiteGeometry.Contains(a.Area, p));
        bool OnRunway(SitePoint p) => site.Runways.Any(r => SiteGeometry.Project(p, r.A.At, r.B.At).At.DistanceTo(p) < r.Width / 2 + 5);
        bool Airside(SitePoint p) => ApronAt(p) != null || OnRunway(p) || taxiLines.Any(t => SiteGeometry.NearestOnLine(t, p).Distance < 20);

        // ---- stands ---------------------------------------------------------------------------------
        double longest = site.Runways[0].Length;
        var largest = StandRules.LargestFor(longest);
        // what an airport of its size is mostly used by
        var usual = Min(largest, AircraftCode.C);
        var leadIns = new Dictionary<SiteStand, List<SitePoint>>();
        var drawn = new Dictionary<SiteStand, IReadOnlyList<SitePoint>>();
        void AddStand(SiteStand s, List<SitePoint> line) { site.Stands.Add(s); leadIns[s] = line; }
        var positions = features.Where(f => f.Is("aeroway", "parking_position") && AnyInside(f)).ToList();
        static string NameOf(AirportFeature f) => f.Tag("ref").Length > 0 ? f.Tag("ref") : f.Tag("name");
        foreach (var f in positions.Where(f => f.IsLine && SiteGeometry.Length(f.Points) >= 5))
        {
            var (line, sure) = StandRules.NoseLast(f.Points, site.Terminals, taxiLines);
            var s = new SiteStand { Source = f.Source, Ref = NameOf(f), At = line[^1], Heading = StandRules.HeadingAtEnd(line) };
            if (!sure) s.MarkInferred(nameof(SiteStand.Heading));
            AddStand(s, line);
            drawn[s] = f.Points;
        }
        var bridged = StandRules.StopAtBridges(features.Where(AnyInside), site.Terminals, leadIns, drawn);
        foreach (var f in positions.Where(f => f.IsNode || f.IsArea))
        {
            var p = f.IsNode ? f.Points[0] : SiteGeometry.Centroid(f.Points);
            string name = NameOf(f);
            if (site.Stands.Any(s => s.Ref == name && name.Length > 0 && s.At.DistanceTo(p) < 100 || s.At.DistanceTo(p) < 3)) continue;
            // nose to the terminal it stands at, else away from the nearest taxiway
            var wall = site.Terminals.Select(t => SiteGeometry.NearestOnRing(t.Outline.Outer, p)).Where(n => n.Distance is > 1 and < 30).OrderBy(n => n.Distance).Select(n => (SitePoint?)n.At).FirstOrDefault();
            var lane = taxiLines.Select(t => SiteGeometry.NearestOnLine(t, p)).OrderBy(n => n.Distance).Select(n => ((SitePoint At, double Distance)?)n).FirstOrDefault();
            double heading = wall is { } w ? p.HeadingTo(w) : lane is { Distance: > 0.5 } l ? l.At.HeadingTo(p) : 0;
            var s = new SiteStand { Source = f.Source, Ref = name, At = p, Heading = heading };
            s.MarkInferred(nameof(SiteStand.Heading));
            AddStand(s, [p]);
        }
        // along terminals nobody mapped a stand at
        bool MayStand(SitePoint p) => Inside(p) && !OnRunway(p) && (survey.Paved != null ? survey.Paved(p)
            : site.Aprons.Count > 0 ? ApronAt(p) != null : taxiLines.Any(t => SiteGeometry.NearestOnLine(t, p).Distance < 120));
        foreach (var t in site.Terminals)
        {
            if (site.Stands.Any(s => SiteGeometry.NearestOnRing(t.Outline.Outer, s.At).Distance < 80)) continue;
            var clear = site.Terminals.Where(o => o != t).Select(o => o.Outline).Concat(site.Buildings.Select(b => b.Outline)).ToList();
            foreach (var (at, heading) in StandRules.AlongTerminal(t, usual, p => MayStand(p) && !clear.Any(o => SiteGeometry.InRing(o.Outer, p)), site.Stands))
                AddStand(new() { Provenance = Provenance.Inferred, At = at, Heading = heading, Size = usual }, [at]);
        }
        site.Stands = site.Stands.OrderBy(s => s.Provenance).ThenBy(s => s.Ref, AirportPlanner.RefOrder.Instance).ThenBy(s => s.Source, StringComparer.Ordinal).ToList();

        var sized = new Dictionary<SiteStand, bool>();
        foreach (var s in site.Stands)
        {
            var home = bridged.GetValueOrDefault(s) ?? StandRules.ContactOf(s.At, s.Heading, site.Terminals);
            s.Kind = home != null ? StandKind.Contact : StandKind.Remote;
            s.Terminal = home?.Id;
            s.Apron = ApronAt(s.At)?.Id;
            s.Ground = survey.GroundAt(s.At);
            if (s.Provenance == Provenance.Inferred) continue;
            s.MarkInferred(nameof(SiteStand.Size));
            var tag = features.First(f => f.Source == s.Source);
            if (RunwayRules.Metres(tag.Tag("maxwingspan").Length > 0 ? tag.Tag("maxwingspan") : tag.Tag("wingspan")) is { } span) { s.Size = StandRules.CodeForSpan(span); continue; }
            double room = StandRules.Room(s, site.Stands);
            sized[s] = room <= 200;
            s.Size = StandRules.SizeForRoom(Math.Min(room, 200), largest);
            // airliners board at a terminal, however close its positions are painted: overlapping ones exclude each other
            if (home != null) s.Size = sized[s] && s.Size > usual ? s.Size : usual;
        }
        // no neighbour says nothing of a stand away from the terminal: it takes what its apron's others do
        foreach (var s in site.Stands.Where(s => s.Kind == StandKind.Remote && sized.TryGetValue(s, out bool known) && !known))
        {
            var others = site.Stands.Where(o => o.Apron == s.Apron && o.Apron != null && sized.GetValueOrDefault(o)).Select(o => o.Size).Order().ToList();
            s.Size = others.Count > 0 ? others[others.Count / 2] : Min(largest, AircraftCode.B);
        }
        // sized beside them first: a neighbour does not grow into where a building stands
        site.Stands.RemoveAll(s => StandRules.UnderBuilding(s, survey, site.Buildings));
        StandRules.WidenMiddles(site.Stands, largest);
        ApronUses(site);
        SiteIds.Assign(site.Stands, "stand");
        StandRules.FindOverlaps(site.Stands);

        // ---- landside, gates, bridges -----------------------------------------------------------------
        site.Landside.Kerbs = LandsideRules.Kerbs(features, site.Terminals, Airside);
        site.Landside.CarParks = LandsideRules.CarParks(features, site.Terminals, Airside);
        site.Landside.Stops = LandsideRules.Stops(features, site.Terminals);
        site.Landside.Covers = Forecourts.Covers(features, site.Terminals, site.Landside.Kerbs);
        if (survey.Ground is { } heights) SiteLevels.Fill(site, heights);
        site.Gates = StandRules.Gates(features.Where(AnyInside), site.Terminals, site.Stands, site.Landside.Kerbs);
        site.JetBridges = StandRules.JetBridges(features.Where(AnyInside), site.Terminals, site.Stands, site.Gates);

        // ---- the taxi graph ---------------------------------------------------------------------------
        bool ils = features.Any(f => f.Is("aeroway", "holding_position") && f.Is("holding_position:type", "ILS"));
        foreach (var r in site.Runways)
        {
            r.Approach = RunwayRules.ApproachFor(r.Length, r.Surface, ils && r.Length >= 1200);
            r.A.Ground = survey.GroundAt(r.A.At);
            r.B.Ground = survey.GroundAt(r.B.At);
        }
        var net = new TaxiNetBuilder();
        foreach (var r in runways)
            net.Add(r.Line, new(TaxiEdgeKind.Runway, r.Runway.Id, r.Runway.Width, largest, r.Runway.IsInferred(nameof(SiteRunway.Width)), false, Provenance.Mapped));
        foreach (var f in taxi)
        {
            // a named taxiway is built for the airport's largest aircraft, a nameless one for the usual
            var code = f.Tag("ref").Length > 0 ? largest : Min(largest, AircraftCode.C);
            double? width = RunwayRules.Metres(f.Tag("width"));
            net.Add(LineOf(f), new(f.Is("aeroway", "taxilane") ? TaxiEdgeKind.Taxilane : TaxiEdgeKind.Taxiway, f.Tag("ref"),
                width ?? StandRules.TaxiwayWidth(code), code, width == null, f.Is("oneway", "yes"), Provenance.Mapped));
        }
        TaxiNetBuilder.Kind Link(TaxiEdgeKind kind, AircraftCode code) => new(kind, "", StandRules.TaxiwayWidth(code), code, true, false, Provenance.Inferred);
        foreach (var s in site.Stands)
            net.Add(leadIns[s], Link(TaxiEdgeKind.LeadIn, s.Size) with { Provenance = s.Provenance });
        net.JoinCrossings();
        net.LinkLooseEnds(LooseEnd, p => site.Runways.Min(r => SiteGeometry.Project(p, r.A.At, r.B.At).At.DistanceTo(p) is var d && d < r.Width / 2 + LooseEnd ? d + 1 : double.MaxValue) is var d && d < double.MaxValue ? d : 0,
            Link(TaxiEdgeKind.Taxiway, Min(largest, AircraftCode.C)));
        foreach (var s in site.Stands)
        {
            var line = leadIns[s];
            int stop = net.Point(s.At);
            if (net.MarkAt(stop) == null) net.Mark(stop, new() { Kind = TaxiNodeKind.Stand, Stand = s.Id, Provenance = s.Provenance });
            if (net.ReachesTaxiway(stop)) continue;
            // in from behind: straight back past the tail, then to the nearest taxiway
            var tail = line[0];
            var back = s.At + SitePoint.Dir(s.Heading + 180) * (s.Size <= AircraftCode.B ? 20 : 45);
            var kind = Link(TaxiEdgeKind.LeadIn, s.Size);
            bool Lane(int _, TaxiEdgeKind k) => k is TaxiEdgeKind.Taxiway or TaxiEdgeKind.Taxilane;
            var near = net.Nearest(tail, 3000, Lane) ?? net.Nearest(tail, 5000, (_, k) => k == TaxiEdgeKind.Runway);
            if (near is not { } n) continue;
            if (line.Count == 1 && n.Distance > s.At.DistanceTo(back) && net.Nearest(back, 3000, Lane) is { } behind)
            {
                net.Add(net.Point(back), stop, kind);
                (tail, n) = (back, behind);
            }
            if (net.Attach(tail, n.Distance + 1, (i, _) => i == n.Seg) is { } join) net.Add(join, net.Point(tail), kind);
        }

        // holding positions: on their taxiway, tied to the runway they guard
        foreach (var f in features.Where(f => f.Is("aeroway", "holding_position") && AnyInside(f)))
        {
            var p = f.IsNode ? f.Points[0] : f.Points[0] + (f.Points[^1] - f.Points[0]) * 0.5;
            if (net.Attach(p, 20, (_, k) => k is TaxiEdgeKind.Taxiway or TaxiEdgeKind.Taxilane) is not { } at) continue;
            if (net.MarkAt(at) != null) continue;
            string type = f.Tag("holding_position:type");
            net.Mark(at, new()
            {
                Kind = type == "intermediate" ? TaxiNodeKind.HoldTaxi : type == "ILS" ? TaxiNodeKind.HoldIls : TaxiNodeKind.Hold,
                Ref = f.Tag("ref").Length > 0 ? f.Tag("ref") : null,
            });
        }
        var walls = site.Terminals.Select(t => t.Outline).Concat(site.Buildings.Select(b => b.Outline)).ToList();
        net.Connect((a, b) => walls.Any(w => SiteGeometry.Crosses(w, a, b)), Link(TaxiEdgeKind.Taxiway, Min(largest, AircraftCode.C)));
        foreach (var r in site.Runways) net.PlaceHolds(r, RunwayRules.HoldDistance(r.CodeNumber, r.Approach));
        net.MarkRunwayPoints();
        site.Taxi = net.ToGraph();
        // a mapped position no runway is behind guards a taxiway
        foreach (var n in site.Taxi.Nodes) if (n.Kind is TaxiNodeKind.Hold or TaxiNodeKind.HoldIls && n.Runway == null) n.Kind = TaxiNodeKind.HoldTaxi;

        var nodeOf = new Dictionary<SitePoint, int>();
        for (int i = 0; i < site.Taxi.Nodes.Count; i++) nodeOf[site.Taxi.Nodes[i].At] = i;
        foreach (var s in site.Stands) s.Node = nodeOf.GetValueOrDefault(s.At, -1);
        return site;
    }

    private static AircraftCode Min(AircraftCode a, AircraftCode b) => a < b ? a : b;

    /// <summary>What aprons and stands are for: by name, else by what stands on them and next to them.</summary>
    private static void ApronUses(AirportSite site)
    {
        foreach (var a in site.Aprons)
        {
            var mine = site.Stands.Where(s => s.Apron == a.Id).ToList();
            a.Use = LandsideRules.IsCargo(a.Ref) ? ApronUse.Cargo
                : mine.Any(s => s.Kind == StandKind.Contact) ? ApronUse.Passenger
                : site.Buildings.Any(b => b.Role == BuildingRole.Hangar && SiteGeometry.NearestOnRing(a.Area.Outer, SiteGeometry.Centroid(b.Outline.Outer)).Distance < 60) ? ApronUse.Maintenance
                : mine.Any(s => s.Size >= AircraftCode.C) ? ApronUse.Passenger : ApronUse.General;
            a.MarkInferred(nameof(SiteApron.Use));
        }
        foreach (var s in site.Stands)
        {
            s.MarkInferred(nameof(SiteStand.Use));
            s.Use = s.Kind == StandKind.Contact ? ApronUse.Passenger
                : LandsideRules.IsCargo(s.Ref) ? ApronUse.Cargo
                : site.Aprons.FirstOrDefault(a => a.Id == s.Apron) is { } a ? (a.Use == ApronUse.Passenger && s.Size < AircraftCode.C ? ApronUse.General : a.Use)
                : s.Size >= AircraftCode.C ? ApronUse.Passenger : ApronUse.General;
        }
    }
}
