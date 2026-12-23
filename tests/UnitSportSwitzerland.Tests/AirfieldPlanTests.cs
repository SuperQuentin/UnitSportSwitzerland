using System.Globalization;
using System.IO.Compression;
using UnitSport.Airports.Airfield;
using UnitSport.Terrain.Fixture;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The airfield's paint, lights and signs (#2607) by the numbers of ICAO Annex 14, on the test world's airport and on the real networks of
/// London (Ontario), Geneva and Zurich (<c>fixtures/airports</c>, made by the preprocessor from OpenStreetMap, ODbL).
/// </summary>
public class AirfieldPlanTests
{
    private static readonly Dictionary<string, (AirportSite Site, AirfieldPlan Plan)> Made = new();

    private static (AirportSite Site, AirfieldPlan Plan) Get(string code)
    {
        lock (Made)
        {
            if (Made.TryGetValue(code, out var m)) return m;
            AirportSite site;
            if (code == "fixture") site = FixtureAirport.Site(CoursePlace.Flat(2600000, 1200000));
            else
            {
                using var gz = new GZipStream(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "fixtures", "airports", $"airport_site_{code}.json.gz")), CompressionMode.Decompress);
                site = AirportSite.FromJson(new StreamReader(gz).ReadToEnd());
            }
            var plan = AirfieldPlan.Of(site);
            if (Environment.GetEnvironmentVariable("AIRFIELD_DUMP") is { Length: > 0 } dir) Dump(site, plan, Path.Combine(dir, code + ".txt"));
            return Made[code] = (site, plan);
        }
    }

    /// <summary>The plan as lines of text, for <c>tools/airfield-plan-draw.py</c>.</summary>
    private static void Dump(AirportSite site, AirfieldPlan plan, string path)
    {
        using var w = new StreamWriter(path);
        string P(IEnumerable<SitePoint> pts) => string.Join(' ', pts.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.X:F2},{p.Y:F2}")));
        string N(double v) => v.ToString("F2", CultureInfo.InvariantCulture);
        foreach (var a in site.Aprons) w.WriteLine($"area apron {P(a.Area.Outer)}");
        foreach (var r in site.Runways) w.WriteLine($"band runway {N(r.Width)} {P([r.A.At, r.B.At])}");
        foreach (var e in site.Taxi.Edges.Where(e => e.Kind != TaxiEdgeKind.Runway)) w.WriteLine($"band taxi {N(e.Width)} {P([site.Taxi.Nodes[e.A].At, .. e.Via, site.Taxi.Nodes[e.B].At])}");
        foreach (var t in site.Terminals) w.WriteLine($"area building {P(t.Outline.Outer)}");
        foreach (var t in site.Buildings) w.WriteLine($"area building {P(t.Outline.Outer)}");
        foreach (var l in plan.Paint) w.WriteLine($"paint {l.Colour} {N(l.Width)} {P(l.Points)}");
        foreach (var l in plan.Lights) w.WriteLine($"light {l.Colour} {l.Part} {P([l.At])}");
        foreach (var p in plan.Papis) w.WriteLine($"light Red Papi {P(p.Units)}");
        foreach (var s in plan.Signs) w.WriteLine($"sign {N(s.Heading)} {P([s.At])} {string.Join('|', s.Panels.Select(p => $"{p.Look.ToString()[0]}:{p.Text}"))}");
        foreach (var m in plan.Masts) w.WriteLine($"mark mast {P([m.At])}");
        foreach (var m in plan.Windsocks) w.WriteLine($"mark windsock {P([m.At])}");
        foreach (var m in plan.Towers) w.WriteLine($"mark tower {P([m.At])} {N(m.CabFloor)}");
        foreach (var m in plan.FireStations) w.WriteLine($"mark fire {P([m.At, m.At + SitePoint.Dir(m.Heading) * 15])}");
    }

    public static TheoryData<string> All => ["fixture", "CYXU", "LSGG", "LSZH"];

    // ---- runways ----

    [Fact]
    public void The_test_runway_is_marked_as_a_long_precision_one()
    {
        var (site, plan) = Get("fixture");
        var r = site.Runways[0];
        PaintLine[] Of(PaintPart part) => plan.Paint.Where(p => p.Part == part).ToArray();
        Assert.Equal(24, Of(PaintPart.ThresholdStripe).Length);           // 12 on a 45 m runway, at each end
        Assert.All(Of(PaintPart.ThresholdStripe), s => Assert.InRange(s.Length, 29.99, 30.01));
        Assert.Equal(4, Of(PaintPart.AimingPoint).Length);
        // 2 700 m to land on: bars of 60 m, 400 m from the threshold
        foreach (var aim in Of(PaintPart.AimingPoint))
        {
            double a = aim.Points.Min(p => p.DistanceTo(r.A.At)), b = aim.Points.Min(p => p.DistanceTo(r.B.At));
            Assert.InRange(Math.Min(a, b), 400, 400.5);
            Assert.InRange(aim.Length, 59.9, 60.1);
        }
        // pairs at 150, 300, 600, 750, 900 m (the one at 450 m is by the aiming point): 3, 3, 2, 1, 1 bars a side
        Assert.Equal(2 * 2 * (3 + 3 + 2 + 1 + 1), Of(PaintPart.Touchdown).Length);
        Assert.Empty(Of(PaintPart.DisplacedArrow));
        // the centre line: stripe and gap 50 to 75 m, the stripe the longer
        var centre = Of(PaintPart.CentreLine).Select(l => (From: l.Points.Min(p => p.DistanceTo(r.A.At)), l.Length)).OrderBy(l => l.From).ToArray();
        Assert.InRange(centre.Length, 45, 52);
        for (int i = 1; i < centre.Length; i++)
        {
            double pitch = centre[i].From - centre[i - 1].From;
            Assert.InRange(pitch, 50, 75);
            Assert.True(centre[i].Length >= 30 && centre[i].Length >= pitch / 2);
        }
    }

    [Fact]
    public void Threshold_stripes_and_designator_stand_where_the_figure_says()
    {
        var r = new SiteRunway { Id = "09L/27R", Width = 45, CodeNumber = 4, Approach = RunwayApproach.Precision };
        r.A = new() { Designator = "09L", At = new(0, 0), Threshold = new(0, 0), Heading = 90 };
        r.B = new() { Designator = "27R", At = new(3000, 0), Threshold = new(3000, 0), Heading = 270 };
        var paint = RunwayMarkings.Of(r).ToList();
        var stripes = paint.Where(p => p.Part == PaintPart.ThresholdStripe && p.Points[0].X < 100).ToList();
        Assert.Equal(6, stripes.Min(s => s.Points[0].X), 3);
        Assert.Equal(19.5, stripes.Max(s => Math.Abs(s.Points[0].Y)) + 0.9, 3);   // to 3 m from the edge
        var ys = stripes.Select(s => s.Points[0].Y).Order().ToArray();
        Assert.Equal(2 * (ys[1] - ys[0] - 1.8), ys[6] - ys[5] - 1.8, 3);          // the space at the centre is twice the others
        // the letter 12 m past the stripes, the figures 6 m past the letter; the 9 on the right of the 0
        var figures = paint.Where(p => p.Part == PaintPart.Designator && p.Points[0].X < 200).SelectMany(p => p.Points).ToList();
        Assert.InRange(figures.Min(p => p.X), 47.9, 48.9);
        Assert.InRange(figures.Max(p => p.X), 71, 72.1);
        Assert.InRange(figures.Min(p => p.Y), -4.2, -3.5);
        // the L's foot goes to the right, seen from the approach (south, on a runway landed on eastward)
        var foot = paint.Where(p => p.Part == PaintPart.Designator && p.Points.All(q => q.X < 50)).SelectMany(p => p.Points).ToList();
        Assert.True(foot.Min(p => p.Y) < 0);
        Assert.Equal(83.9, paint.Where(p => p.Part == PaintPart.CentreLine).Min(p => p.Points[0].X), 0);
    }

    [Theory]
    [InlineData(18, 4), InlineData(23, 6), InlineData(30, 8), InlineData(45, 12), InlineData(50, 12), InlineData(60, 16)]
    public void The_stripes_count_the_width(double width, int stripes) => Assert.Equal(stripes, AirfieldNorms.ThresholdStripes(width));

    [Fact]
    public void A_displaced_threshold_has_its_bar_and_arrows_before_it()
    {
        var (site, plan) = Get("LSGG");
        var end = site.Runways[0].A;
        double displaced = end.At.DistanceTo(end.Threshold);
        Assert.InRange(displaced, 340, 350);
        var arrows = plan.Paint.Where(p => p.Part == PaintPart.DisplacedArrow).ToList();
        Assert.InRange(arrows.Count, 18, 21);   // seven arrows of three strokes
        Assert.All(arrows, a => Assert.All(a.Points, p => Assert.True(p.DistanceTo(end.At) < displaced)));
        Assert.Single(plan.Paint, p => p.Part == PaintPart.ThresholdBar);
        // and its edge lights are red to who lands, white or yellow to who comes the other way
        var before = plan.Lights.Where(l => l.Part == LightPart.RunwayEdge && AirfieldGround.On(site.Runways[0], l.At).Along < displaced - 2).ToList();
        Assert.NotEmpty(before);
        Assert.All(before, l => { Assert.Equal(LightColour.Red, l.Colour); Assert.Equal(LightColour.Yellow, l.Back); });
    }

    [Theory]
    [InlineData("CYXU"), InlineData("LSZH")]
    public void The_main_runways_paint_runs_through_a_crossing(string code)
    {
        var (site, plan) = Get(code);
        var ground = new AirfieldGround(site);
        for (int i = 1; i < ground.Runways.Count; i++)
            foreach (var p in plan.Paint.Where(p => p.Of == ground.Runways[i].Id && p.Part <= PaintPart.DisplacedArrow).SelectMany(p => p.Points))
                for (int k = 0; k < i; k++) Assert.False(AirfieldGround.InRunway(ground.Runways[k], p, -0.3), $"{ground.Runways[i].Id} is painted on {ground.Runways[k].Id} at {p}");
    }

    [Theory, MemberData(nameof(All))]
    public void Every_runway_end_is_complete(string code)
    {
        var (site, plan) = Get(code);
        foreach (var r in site.Runways)
            foreach (var end in new[] { r.A, r.B })
            {
                bool Near(PaintLine p, double d) => p.Of == r.Id && p.Points.All(q => q.DistanceTo(end.Threshold) < d);
                Assert.Equal(AirfieldNorms.ThresholdStripes(r.Width), plan.Paint.Count(p => p.Part == PaintPart.ThresholdStripe && Near(p, 60)));
                Assert.True(plan.Paint.Count(p => p.Part == PaintPart.Designator && Near(p, 110)) >= 3);
                Assert.Contains(plan.Papis, p => p.Runway == r.Id && p.Designator == end.Designator);
                Assert.Contains(plan.Approaches, p => p.Runway == r.Id && p.Designator == end.Designator);
            }
    }

    // ---- lights ----

    [Theory, MemberData(nameof(All))]
    public void A_papi_shows_two_and_two_on_the_glide_path(string code)
    {
        var (_, plan) = Get(code);
        foreach (var p in plan.Papis)
        {
            var row = (p.Units[0] + p.Units[^1]) * 0.5;
            int At(double degrees)
            {
                var eye = row - SitePoint.Dir(p.Heading) * 4000;
                return p.Whites(eye, 4000 * Math.Tan(degrees * Math.PI / 180));
            }
            Assert.Equal((0, 1, 2, 3, 4), (At(2.2), At(2.7), At(3.0), At(3.4), At(3.8)));
            Assert.Equal(0, p.Whites(row + SitePoint.Dir(p.Heading) * 1000, 100));   // nothing from behind
            // the units nearest the runway turn white last
            Assert.Equal(p.Settings.Order(), p.Settings);
        }
    }

    [Fact]
    public void The_edge_lights_turn_yellow_for_the_last_600_metres()
    {
        var (site, plan) = Get("fixture");
        var r = site.Runways[0];
        var edge = plan.Lights.Where(l => l.Part == LightPart.RunwayEdge).ToList();
        Assert.All(edge, l => Assert.InRange(Math.Abs(AirfieldGround.On(r, l.At).Across), 22.5, 25.5));
        foreach (var l in edge)
        {
            double left = r.Length - AirfieldGround.On(r, l.At).Along;   // rolling from A, whom the beam faces
            Assert.InRange(SiteGeometry.AngleBetween(l.Heading, r.A.Heading), 179, 180);
            Assert.Equal(left < 600 ? LightColour.Yellow : LightColour.White, l.Colour);
        }
        var along = edge.Select(l => AirfieldGround.On(r, l.At)).Where(p => p.Across > 0).Select(p => p.Along).Order().ToArray();
        for (int i = 1; i < along.Length; i++) Assert.InRange(along[i] - along[i - 1], 20, 60.01);
    }

    [Fact]
    public void Wide_runways_are_lit_for_low_visibility_and_narrower_ones_are_not()
    {
        foreach (string code in (string[])["LSGG", "LSZH"])
        {
            var (site, plan) = Get(code);
            Assert.Contains(plan.Lights, l => l.Part == LightPart.RunwayCentre);
            Assert.Contains(plan.Lights, l => l.Part == LightPart.TaxiCentre);
            Assert.DoesNotContain(plan.Lights, l => l.Part == LightPart.TaxiEdge);
            Assert.NotEmpty(plan.StopBars);
            Assert.All(plan.StopBars, b => Assert.False(site.Runways.Any(r => AirfieldGround.InRunway(r, b.At))));
        }
        var yxu = Get("CYXU").Plan;
        Assert.DoesNotContain(yxu.Lights, l => l.Part is LightPart.RunwayCentre or LightPart.TaxiCentre);
        Assert.Contains(yxu.Lights, l => l.Part == LightPart.TaxiEdge);
        Assert.Contains(yxu.Lights, l => l.Part == LightPart.ApproachFlash);
        Assert.Contains(yxu.Lights, l => l.Part == LightPart.RunwayGuard);
    }

    [Theory, MemberData(nameof(All))]
    public void No_light_on_a_stalk_stands_where_an_aircraft_rolls(string code)
    {
        var (site, plan) = Get(code);
        var ground = new AirfieldGround(site);
        foreach (var l in plan.Lights)
            if (l.Up > 0.1) Assert.False(ground.OnRunway(l.At) || (l.Part is LightPart.TaxiEdge or LightPart.RunwayGuard && ground.OnTaxiway(l.At)), $"{l.Part} at {l.At}");
    }

    // ---- taxiways, stands ----

    [Theory, MemberData(nameof(All))]
    public void Every_runway_hold_is_painted_across_its_taxiway_and_signed(string code)
    {
        var (site, plan) = Get(code);
        var ground = new AirfieldGround(site);
        var holds = ground.Holds.Where(h => h.Kind == TaxiNodeKind.Hold).ToList();
        Assert.NotEmpty(holds);
        int signed = 0;
        foreach (var h in holds)
        {
            Assert.Contains(plan.Paint, p => p.Part == PaintPart.RunwayHold && Math.Abs(p.Length - h.Width) < 0.01 && p.Points[0].DistanceTo(h.At) < h.Width);
            // it looks at the runway, whichever way the taxiway was mapped
            Assert.True(SiteGeometry.AngleBetween(h.Heading, h.At.HeadingTo(SiteGeometry.Project(h.At, h.Runway!.A.At, h.Runway.B.At).At)) <= 90);
            if (plan.Signs.Any(s => s.At.DistanceTo(h.At) < 40 && s.Panels.Any(p => p.Look == SignLook.Mandatory && p.Text == AirfieldSigns.Designators(h.Runway, h.At, h.Heading)))) signed++;
        }
        Assert.True(signed >= holds.Count * 0.9, $"{signed} of {holds.Count} holding positions have their sign");
    }

    [Theory, MemberData(nameof(All))]
    public void Signs_and_masts_stand_beside_the_pavement(string code)
    {
        var (site, plan) = Get(code);
        var ground = new AirfieldGround(site);
        Assert.All(plan.Signs, s => Assert.False(ground.Paved(s.At)));
        Assert.All(plan.Masts, m => Assert.False(ground.OnRunway(m.At, 50) || ground.OnTaxiway(m.At) || ground.InBuilding(m.At)));
        Assert.All(plan.Windsocks, w => Assert.False(ground.Paved(w.At, 10)));
        Assert.All(plan.Signs.SelectMany(s => s.Panels).SelectMany(p => p.Text), c => Assert.True(PaintFont.Has(c)));
        Assert.NotEmpty(plan.Masts);
        Assert.NotEmpty(plan.Windsocks);
        Assert.NotEmpty(plan.Towers);
        Assert.NotEmpty(plan.FireStations);
    }

    [Theory, MemberData(nameof(All))]
    public void Every_stand_has_its_line_its_bar_and_its_number(string code)
    {
        var (site, plan) = Get(code);
        var of = plan.Paint.Where(p => p.Of != "").ToLookup(p => (p.Of, p.Part));
        int numbers = 0;
        foreach (var s in site.Stands)
        {
            Assert.NotEmpty(of[(s.Id, PaintPart.StandLead)]);
            Assert.Single(of[(s.Id, PaintPart.StandStop)]);
            if (of[(s.Id, PaintPart.StandNumber)].Any()) numbers++;
        }
        Assert.True(numbers >= site.Stands.Count * 0.8, $"{numbers} of {site.Stands.Count} stands have a number");
    }

    [Theory, MemberData(nameof(All))]
    public void Two_colours_never_cross(string code)
    {
        var (_, plan) = Get(code);
        var yellow = plan.Paint.Where(p => p.Part is PaintPart.TaxiCentre or PaintPart.LeadOn).ToList();
        foreach (var white in plan.Paint.Where(p => p.Part == PaintPart.SideStripe))
            foreach (var y in yellow)
                for (int k = 1; k < y.Points.Length; k++)
                    Assert.Null(SiteGeometry.Intersect(white.Points[0], white.Points[^1], y.Points[k - 1], y.Points[k]));
    }

    [Fact]
    public void The_signs_of_a_hold_say_the_runway_as_it_lies()
    {
        var r = new SiteRunway { Id = "09/27", Width = 45, CodeNumber = 4 };
        r.A = new() { Designator = "09", At = new(0, 0), Heading = 90 };
        r.B = new() { Designator = "27", At = new(3000, 0), Heading = 270 };
        Assert.Equal("09-27", AirfieldSigns.Designators(r, new(1500, -90), 0));    // from the south the west end is on the left
        Assert.Equal("27-09", AirfieldSigns.Designators(r, new(1500, 90), 180));
        Assert.Equal("09", AirfieldSigns.Designators(r, new(20, -90), 0));
        Assert.Equal(('<', '{', '^', '}', '>'), (AirfieldSigns.Arrow(-90), AirfieldSigns.Arrow(-45), AirfieldSigns.Arrow(0), AirfieldSigns.Arrow(45), AirfieldSigns.Arrow(450)));
    }

    [Fact]
    public void A_low_mapped_tower_carries_a_shaft_and_a_high_one_its_cab()
    {
        var yxu = Assert.Single(Get("CYXU").Plan.Towers);
        Assert.True(yxu.Shaft > 0 && yxu.CabFloor is > 12 and < 60);
        var gva = Assert.Single(Get("LSGG").Plan.Towers);
        Assert.Equal(0, gva.Shaft);
        Assert.InRange(gva.CabFloor, 30, 37);
        Assert.Equal(-1, Assert.Single(Get("CYXU").Plan.FireStations).Building);   // none mapped there
    }

    [Fact]
    public void The_plan_is_the_same_every_time()
    {
        var site = Get("LSZH").Site;
        var (a, b) = (AirfieldPlan.Of(site), AirfieldPlan.Of(site));
        Assert.Equal(a.Lights, b.Lights);
        Assert.Equal(a.Paint.Count, b.Paint.Count);
        Assert.Equal(a.Signs.Select(s => s.At), b.Signs.Select(s => s.At));
    }
}
