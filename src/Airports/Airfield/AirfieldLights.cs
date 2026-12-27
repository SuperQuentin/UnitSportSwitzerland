using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Airfield;

/// <summary>
/// The lights of the runways and taxiways by Annex 14, 5.3, and the apron's floodlight masts. A light is given with the way its beam
/// points: a runway's edge is white, its last 600 m yellow, its threshold green to those who land and red to those who roll out.
/// </summary>
public static class AirfieldLights
{
    private static double Opposite(double heading) => SiteGeometry.Normalize(heading + 180);

    public static void Add(AirfieldPlan plan, AirfieldGround ground)
    {
        foreach (var r in ground.Runways) if (r.Surface == SiteSurface.Paved) Runway(plan, ground, r);
        if (ground.Marked) Taxiways(plan, ground);
        Masts(plan, ground);
    }

    // ---- runways ----

    private static void Runway(AirfieldPlan plan, AirfieldGround ground, SiteRunway r)
    {
        bool low = AirfieldNorms.LowVisibility(ground.Site, r);
        double length = r.Length, row = r.Width / 2 + AirfieldNorms.EdgeLightOut;
        double dispA = r.A.At.DistanceTo(r.A.Threshold), dispB = r.B.At.DistanceTo(r.B.Threshold);
        var a = RunwayMarkings.Frame(r.A);
        double caution = r.Approach == RunwayApproach.Visual ? 0 : AirfieldNorms.CautionZone(length);
        bool Crossed(SitePoint p) => ground.Runways.Any(o => o != r && AirfieldGround.InRunway(o, p));

        // what a light at x shows to those rolling from A, and to those rolling from B
        LightColour Edge(double x, double displaced) => x < displaced - 1 ? LightColour.Red : length - x < caution ? LightColour.Yellow : LightColour.White;
        int n = (int)Math.Ceiling(length / AirfieldNorms.EdgeLightEvery(r));
        for (int i = 0; i <= n; i++)
            foreach (int s in (int[])[-1, 1])
            {
                double x = length * i / n;
                var p = a.At(x, s * row);
                if (!Crossed(p)) plan.Lights.Add(new(LightPart.RunwayEdge, Edge(x, dispA), p, 0.35, Opposite(r.A.Heading), Edge(length - x, dispB)));
            }

        if (low)
        {
            // the centre line: red in the last 300 m, red and white by turns for the 600 m before
            LightColour Centre(double left, int k) => left <= 300 ? LightColour.Red : left <= 900 && k % 2 == 0 ? LightColour.Red : LightColour.White;
            int m = (int)Math.Floor(length / 30);
            for (int i = 1; i < m; i++)
            {
                double x = length * i / m;
                var p = a.At(x, 0.6);
                if (!Crossed(p)) plan.Lights.Add(new(LightPart.RunwayCentre, Centre(length - x, i), p, 0.02, Opposite(r.A.Heading), Centre(x, i)));
            }
        }

        foreach (var (end, far) in new[] { (r.A, r.B), (r.B, r.A) })
        {
            var f = RunwayMarkings.Frame(end);
            double displaced = end.At.DistanceTo(end.Threshold), toward = Opposite(end.Heading);
            bool precision = r.Approach == RunwayApproach.Precision;
            // the threshold's green row, a metre before it; wing bars where it is not the end of the pavement
            int count = precision ? (int)Math.Ceiling(2 * row / 3) + 1 : 6;
            for (int i = 0; i < count; i++)
                plan.Lights.Add(new(LightPart.Threshold, LightColour.Green, f.At(displaced - 1, -row + 2 * row * i / (count - 1)), displaced > 1 ? 0.02 : 0.35, toward));
            if (displaced > 1 || low)
                for (int i = 1; i <= 5; i++)
                    foreach (int s in (int[])[-1, 1])
                        plan.Lights.Add(new(LightPart.WingBar, LightColour.Green, f.At(displaced - 1, s * (row + 2.5 * i)), 0.35, toward));
            // the end's red row, seen from the runway: two groups with the gap an aircraft rolls out through
            for (int i = 0; i < 4; i++)
                foreach (int s in (int[])[-1, 1])
                    plan.Lights.Add(new(LightPart.RunwayEnd, LightColour.Red, f.At(-1.6, s * (row / 2 + row / 2 * i / 3)), 0.35, end.Heading));

            if (low)
            {
                double space = AirfieldNorms.AimingPoint(AirfieldNorms.Landing(end, far), r.Width).Space / 2;
                for (double d = 60; d <= Math.Min(900, end.Threshold.DistanceTo(far.Threshold) / 2); d += 60)
                    for (int i = 0; i < 4; i++)
                        foreach (int s in (int[])[-1, 1])
                            plan.Lights.Add(new(LightPart.Touchdown, LightColour.White, f.At(displaced + d, s * (space + i * 1.5)), 0.02, toward));
            }
            Approach(plan, ground, r, end, low);
            if (r.CodeNumber >= 2) Papi(plan, ground, r, end, far);
        }
    }

    private static void Approach(AirfieldPlan plan, AirfieldGround ground, SiteRunway r, RunwayEnd end, bool low)
    {
        if (r.Approach == RunwayApproach.Visual) return;
        int group = plan.Approaches.Count;
        plan.Approaches.Add(new(r.Id, end.Designator, end.Threshold));
        double displaced = end.At.DistanceTo(end.Threshold), toward = Opposite(end.Heading);
        var f = RunwayMarkings.Frame(end);
        void Light(LightPart part, LightColour colour, double before, double x)
        {
            double ahead = displaced - before;
            var p = f.At(ahead, x);
            // set in the pavement before a displaced threshold, on masts beyond it; none on another runway, a taxiway or a building
            if (ground.Runways.Any(o => o != r && AirfieldGround.InRunway(o, p, 2)) || (ahead < 0 && ground.OnTaxiway(p, -1, 2)) || ground.InBuilding(p, 1)) return;
            plan.Lights.Add(new(part, colour, p, ahead >= 0 ? 0.02 : 0.5, toward, Group: group));
        }
        void Bar(LightPart part, LightColour colour, double before, double half, double every)
        {
            int n = Math.Max(1, (int)Math.Round(2 * half / every));
            for (int i = 0; i <= n; i++) Light(part, colour, before, -half + 2 * half * i / n);
        }

        if (r.Approach == RunwayApproach.NonPrecision)
        {
            // the simple system: 420 m of centre line, a crossbar at 300 m
            for (double d = 60; d <= 420; d += 60) { if (d != 300) Bar(LightPart.Approach, LightColour.White, d, 1.5, 1.5); }
            Bar(LightPart.Approach, LightColour.White, 300, 15, 2.7);
        }
        else if (plan.Rules == AirfieldRules.Canada)
        {
            // barrettes, one bar at 300 m, and flashers running to the threshold
            double reach = low ? 720 : 420, every = low ? 30 : 60;
            for (double d = every; d <= reach; d += every) Bar(LightPart.Approach, LightColour.White, d, 2.1, 1.05);
            foreach (int s in (int[])[-1, 1])
                for (double x = 4.5; x <= 15; x += 1.5) Light(LightPart.Approach, LightColour.White, 300, s * x);
            for (double d = reach + 60; d <= reach + 300; d += 60) Light(LightPart.ApproachFlash, LightColour.White, d, 0);
        }
        else
        {
            // five crossbars that narrow toward a point 300 m past the threshold, the centre line one, two, then three lights wide
            for (double d = 30; d <= 900; d += 30)
            {
                int wide = d <= 300 ? 1 : d <= 600 ? 2 : 3;
                if (d % 150 == 0 && d < 900) Bar(LightPart.Approach, LightColour.White, d, (d + 300) * 0.025, 2.7);
                else for (int i = 0; i < wide; i++) Light(LightPart.Approach, LightColour.White, d, (i - (wide - 1) / 2.0) * 1.5);
            }
        }
        if (low)
            for (double d = 30; d <= 270; d += 30)
                for (int i = 0; i < 4; i++)
                    foreach (int s in (int[])[-1, 1]) Light(LightPart.ApproachSide, LightColour.Red, d, s * (9 + i * 1.5));
    }

    /// <summary>
    /// Four units beside the aiming point, on the left of who lands; on the right, or a little further on, where a taxiway is in the way.
    /// </summary>
    private static void Papi(AirfieldPlan plan, AirfieldGround ground, SiteRunway r, RunwayEnd end, RunwayEnd far)
    {
        double at = end.At.DistanceTo(end.Threshold) + AirfieldNorms.AimingPoint(AirfieldNorms.Landing(end, far), r.Width).At;
        var (inner, every) = r.CodeNumber <= 2 ? (10.0, 6.0) : (15.0, 9.0);
        var f = RunwayMarkings.Frame(end);
        SitePoint[]? units = null;
        foreach (double shift in (double[])[0, 30, -30, 60])
            foreach (int s in (int[])[-1, 1])
            {
                if (units != null) break;
                var row = Enumerable.Range(0, 4).Select(i => f.At(at + shift, s * (r.Width / 2 + inner + (3 - i) * every))).ToArray();
                if (row.All(p => !ground.Paved(p, 5) && !ground.InBuilding(p, 3))) units = row;
            }
        if (units == null) return;
        double[] settings = r.Approach == RunwayApproach.Precision
            ? [2 + 25 / 60.0, 2 + 45 / 60.0, 3 + 15 / 60.0, 3 + 35 / 60.0]
            : [2 + 30 / 60.0, 2 + 50 / 60.0, 3 + 10 / 60.0, 3 + 30 / 60.0];
        plan.Papis.Add(new(r.Id, end.Designator, end.Heading, units, settings));
    }

    // ---- taxiways ----

    private static void Taxiways(AirfieldPlan plan, AirfieldGround ground)
    {
        bool low = ground.Runways.Any(r => AirfieldNorms.LowVisibility(ground.Site, r));
        var taken = new SpotGrid(3);
        if (low)
        {
            // green down the centre lines, green and yellow by turns on the way off a runway
            foreach (var line in plan.Paint.Where(l => l.Part is PaintPart.LeadOn or PaintPart.TaxiCentre).ToList())
            {
                bool bent = SiteGeometry.AngleBetween(line.Points[0].HeadingTo(line.Points[1]), line.Points[^2].HeadingTo(line.Points[^1])) > 6;
                double length = line.Length, every = bent ? AirfieldNorms.TaxiCurveLightEvery : AirfieldNorms.TaxiLightEvery;
                int n = Math.Max(1, (int)Math.Round(length / every));
                for (int i = 0; i < n; i++)
                {
                    var (p, heading) = PathLine.Walk(line.Points, length * (i + 0.5) / n);
                    p += new SitePoint(SitePoint.Dir(heading).Y, -SitePoint.Dir(heading).X) * 0.35;   // beside the paint
                    if (!taken.Take(p)) continue;
                    plan.Lights.Add(new(LightPart.TaxiCentre, line.Part == PaintPart.LeadOn && i % 2 == 1 ? LightColour.Yellow : LightColour.Green, p, 0.02, double.NaN));
                }
            }
        }
        else
        {
            for (int i = 0; i < ground.Lines.Count; i++)
            {
                var e = ground.Site.Taxi.Edges[i];
                if (e.Kind != TaxiEdgeKind.Taxiway) continue;
                foreach (int s in (int[])[-1, 1])
                    foreach (var part in PathLine.Where(PathLine.Shift(ground.Lines[i], s * (e.Width / 2 + AirfieldNorms.TaxiEdgeLightOut)),
                        p => TaxiMarkings.IsEdge(ground, p, i) && !ground.OnTaxiway(p, -1, 0.5) && !ground.OnRunway(p, 5), 2, 1))
                    {
                        double length = SiteGeometry.Length(part), turn = 0;
                        for (int k = 2; k < part.Length; k++) turn += SiteGeometry.AngleBetween(part[k - 2].HeadingTo(part[k - 1]), part[k - 1].HeadingTo(part[k]));
                        int n = Math.Max(1, (int)Math.Ceiling(length / (turn > 15 ? 15 : AirfieldNorms.TaxiEdgeLightEvery)));
                        for (int k = 0; k <= n; k++)
                        {
                            var p = PathLine.Walk(part, length * k / n).At;
                            if (taken.Take(p)) plan.Lights.Add(new(LightPart.TaxiEdge, LightColour.Blue, p, 0.35, double.NaN));
                        }
                    }
            }
        }

        foreach (var h in ground.Holds)
        {
            if (h.Runway is not { Surface: SiteSurface.Paved } r || h.Kind != TaxiNodeKind.Hold) continue;
            var u = SitePoint.Dir(h.Heading);
            var right = new SitePoint(u.Y, -u.X);
            if (AirfieldNorms.LowVisibility(ground.Site, r))
            {
                int bar = plan.StopBars.Count;
                plan.StopBars.Add(new(h.Node, r.Id, h.At, h.Heading));
                int n = (int)Math.Ceiling(h.Width / AirfieldNorms.StopBarEvery);
                for (int i = 0; i <= n; i++)
                    plan.Lights.Add(new(LightPart.StopBar, LightColour.Red, h.At + u * 1.5 + right * (h.Width * ((double)i / n - 0.5)), 0.02, Opposite(h.Heading), Group: bar));
            }
            // guard lights either side: a pair of yellow lamps by turns
            foreach (int s in (int[])[-1, 1])
                foreach (int lamp in (int[])[0, 1])
                {
                    var p = h.At + right * (s * (h.Width / 2 + 3) + (lamp - 0.5) * 0.5);
                    if (!ground.OnTaxiway(p, -1, 0.5) && !ground.OnRunway(p, 5)) plan.Lights.Add(new(LightPart.RunwayGuard, LightColour.Yellow, p, 0.7, Opposite(h.Heading), Group: lamp));
                }
        }
    }

    // ---- aprons ----

    /// <summary>The floodlight masts alone, as in the whole plan.</summary>
    public static List<FloodMast> MastsOf(AirportSite site)
    {
        var plan = new AirfieldPlan();
        Masts(plan, new AirfieldGround(site));
        return plan.Masts;
    }

    /// <summary>What buses need before a wall to stop there, to pass and to turn, metres: with masts 8 to 11 m out they stopped and could not turn away.</summary>
    public const double BusRoom = 14;

    /// <summary>Masts between the stands at their heads, lighting the aprons from the side away from the pilots' eyes; along the edge of an apron without stands.</summary>
    private static void Masts(AirfieldPlan plan, AirfieldGround ground)
    {
        var site = ground.Site;
        var envelopes = site.Stands.Select(s => (s, Span: StandRules.Of(s.Size).Span / 2)).ToList();
        // before a gate of no stand the buses stop, one behind another, and turn
        var forecourts = site.Gates.Where(g => g.Stand == null).ToList();
        bool Forecourt(SitePoint p) => forecourts.Exists(g =>
        {
            var (d, u) = (p - g.At, SitePoint.Dir(g.Facing));
            return SiteGeometry.Dot(d, u) is > -2 and < 32 && Math.Abs(SiteGeometry.Cross(u, d)) < 18;
        });
        // where such a door is in the wall only the building's plan knows: none stands before the walls of a building that has one (#3010)
        var withBuses = Terminal.TerminalPlace.BusGates(site).Values.Select(g => g.Terminal).ToHashSet(StringComparer.Ordinal);
        var walls = site.Terminals.Where(t => withBuses.Contains(t.Id) && t.Outline.Outer.Count > 2).Select(t => t.Outline.Outer).ToList();
        bool BusWall(SitePoint p) => walls.Exists(w => SiteGeometry.NearestOnRing(w, p).Distance < BusRoom);
        bool Free(SitePoint p) => !Forecourt(p) && !BusWall(p) && !ground.InBuilding(p, 1.5) && !ground.OnRunway(p, 60) && !ground.OnTaxiway(p, -1, 3)
            && !envelopes.Any(e =>
            {
                var d = p - e.s.At;
                if (d.Length > 80) return false;
                var u = SitePoint.Dir(e.s.Heading);
                double ahead = SiteGeometry.Dot(d, u), side = Math.Abs(SiteGeometry.Cross(u, d));
                var (length, nose) = ApronMarkings.Aircraft(e.s.Size);
                // the wings are behind the nose: beside the nose a mast stands close
                return ahead > -length && ahead < nose + 1 && side < (ahead > -0.2 * length ? Math.Min(e.Span, 5 + Math.Max(0, -ahead)) : e.Span);
            });
        void Add(SitePoint p, double heading, double height)
        {
            if (!plan.Masts.Any(m => m.At.DistanceTo(p) < 40) && Free(p)) plan.Masts.Add(new(p, heading, height));
        }
        foreach (var s in site.Stands)
        {
            var u = SitePoint.Dir(s.Heading);
            var right = new SitePoint(u.Y, -u.X);
            var (span, clear) = StandRules.Of(s.Size);
            double height = s.Size >= AircraftCode.C ? 22 : 14;
            var (_, nose) = ApronMarkings.Aircraft(s.Size);
            int before = plan.Masts.Count;
            // with no building ahead a road runs past the noses: the mast stands close beside them
            bool open = !Enumerable.Range(1, 6).Any(i => ground.InBuilding(s.At + u * (nose + 5 * i), 1.5));
            // light aircraft parked in the open have none: what drives by passes close to them
            if (open && s.Size == AircraftCode.A) continue;
            foreach (double ahead in open ? (double[])[nose + 2, nose + 5] : [nose + 9, nose + 5, nose + 2])
                foreach (int side in (int[])[1, -1])
                    if (plan.Masts.Count == before) Add(s.At + u * ahead + right * (side * (span + clear) / 2), Opposite(s.Heading), height);
        }
        foreach (var apron in site.Aprons)
        {
            if (apron.Area.Outer.Count < 3 || SiteGeometry.AreaOf(apron.Area) < 1500 || site.Stands.Any(s => s.Apron == apron.Id)) continue;
            var ring = apron.Area.Outer;
            // a strip between hangars is as narrow as a taxiway: lit from their walls, not from masts
            if (2 * SiteGeometry.AreaOf(apron.Area) / (SiteGeometry.Length(ring) + ring[^1].DistanceTo(ring[0])) < 28) continue;
            double next = 20, walked = 0;
            for (int i = 0; i < ring.Count; i++)
            {
                var (p, q) = (ring[i], ring[(i + 1) % ring.Count]);
                double length = p.DistanceTo(q), outward = SiteGeometry.OutwardHeading(ring, i);
                for (; next < walked + length; next += 80) Add(p + (q - p) * ((next - walked) / length) + SitePoint.Dir(outward) * 2, Opposite(outward), 14);
                walked += length;
            }
        }
    }

    /// <summary>Points kept a distance apart.</summary>
    private sealed class SpotGrid(double apart)
    {
        private readonly Dictionary<(int, int), List<SitePoint>> _cells = new();

        public bool Take(SitePoint p)
        {
            var (x, y) = ((int)Math.Floor(p.X / apart), (int)Math.Floor(p.Y / apart));
            for (int i = x - 1; i <= x + 1; i++)
                for (int j = y - 1; j <= y + 1; j++)
                    if (_cells.TryGetValue((i, j), out var l) && l.Any(o => o.DistanceTo(p) < apart)) return false;
            if (!_cells.TryGetValue((x, y), out var list)) _cells[(x, y)] = list = new();
            list.Add(p);
            return true;
        }
    }
}
