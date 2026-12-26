using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The ground between a terminal's wall and an apron mapped a few metres short of it is apron (#2901).</summary>
[Collection(UnitSport.Tests.FixtureWorld.Collection)] // shares TerminalGround with TerminalPlaceTests, which builds a fixture course too
public class ApronStripTests(Xunit.Abstractions.ITestOutputHelper output)
{
    /// <summary>A hall 40 m by 20 m, its wall at y = 0 looking down on an apron <paramref name="gap"/> metres off.</summary>
    private static ApronStrip? Hall(double gap, SiteSurface runway = SiteSurface.Paved, Action<AirportSite>? also = null)
    {
        var hall = new SiteTerminal { Id = "t", Outline = Box(0, 0, 40, 20) };
        var site = new AirportSite
        {
            Runways = [new SiteRunway { Surface = runway }], Terminals = [hall],
            Aprons = [new SiteApron { Area = Box(0, -gap - 60, 40, -gap) }],
        };
        also?.Invoke(site);
        return ApronStrip.Of(site, hall, new Region(hall.Outline.Outer.Select(At).ToList()), At);
    }

    private static SiteArea Box(double x0, double y0, double x1, double y1) => new() { Outer = [new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)] };
    private static Vector2 At(SitePoint p) => new((float)p.X, (float)p.Y);

    [Fact]
    public void AnApronAFewMetresShortReachesTheWall()
    {
        var strip = Hall(5)!;
        for (float y = 0.2f; y < 5; y += 0.4f) Assert.True(strip.Paved(new(20, -y)), $"{y} m out");
        // a little under the floor, so its colour is whole at the wall
        Assert.True(strip.Paved(new(20, 1)));
        Assert.False(strip.Paved(new(20, 5)));
        // the other three sides keep theirs
        Assert.False(strip.Paved(new(20, 21)));
        Assert.False(strip.Paved(new(-3, 10)));
        Assert.False(strip.Paved(new(43, 10)));
    }

    [Fact]
    public void AWideGreenACarParkAndAnotherBuildingStay()
    {
        Assert.False(Hall(9)?.Paved(new(20, -2)) ?? false);
        Assert.Null(Hall(5, SiteSurface.Gravel));
        var parked = Hall(5, also: s => s.Landside.CarParks.Add(new SiteCarPark { Area = Box(0, -4, 10, -1) }))!;
        Assert.False(parked.Paved(new(5, -2)));
        Assert.True(parked.Paved(new(20, -2)));
        var beside = Hall(5, also: s => s.Terminals.Add(new SiteTerminal { Id = "o", Outline = Box(0, -4, 10, -2) }))!;
        Assert.False(beside.Paved(new(5, -1)));
        Assert.True(beside.Paved(new(20, -1)));
        // a green the apron is mapped round, before the wall
        var green = Hall(0, also: s => s.Aprons[0].Area.Holes.Add([new(5, -6), new(15, -6), new(15, -1), new(5, -1)]))!;
        Assert.False(green.Paved(new(10, -3)));
    }

    /// <summary>Square metres of the gap that become apron over real networks; what is off by more, or on the street's side, stays.</summary>
    [Theory]
    [InlineData("CYXU", 780, 830)]
    [InlineData("LSGG", 0, 1)]
    [InlineData("LSZH", 600, 700)]
    public void RealAirports(string icao, double least, double most)
    {
        var (site, terminals) = PlannedTerminals.Airport(icao);
        double filled = 0, lawn = 0;
        foreach (var (p, _) in terminals)
        {
            Region Read(SiteArea a) => new(a.Outer.Select(p.In).ToList(), a.Holes.Where(h => h.Count >= 3).Select(h => (IReadOnlyList<Vector2>)h.Select(p.In).ToList()));
            var aprons = site.Aprons.Where(a => a.Area.Outer.Count >= 3).Select(a => Read(a.Area)).ToList();
            var built = site.Buildings.Select(b => b.Outline).Concat(site.Terminals.Select(t => t.Outline)).Where(o => o.Outer.Count >= 3).Select(Read).ToList();
            var parks = site.Landside.CarParks.Where(c => c.Area.Outer.Count >= 3).Select(c => Read(c.Area)).ToList();
            var kerbs = site.Landside.Kerbs.SelectMany(k => k.Line).Select(p.In).ToList();
            double own = 0, kept = 0;
            const float step = 0.5f, by = 16;
            for (float x = p.Outline.Min.X - by; x < p.Outline.Max.X + by; x += step)
                for (float y = p.Outline.Min.Y - by; y < p.Outline.Max.Y + by; y += step)
                {
                    var q = new Vector2(x, y);
                    float wall = p.Outline.EdgeDistance(q);
                    if (wall > by || built.Any(r => r.Contains(q)) || aprons.Any(r => r.Contains(q))) continue;
                    if (p.Strip?.Paved(q) != true) { kept += step * step; continue; }
                    own += step * step;
                    Assert.True(wall <= ApronStrip.Widest && aprons.Min(a => a.EdgeDistance(q)) <= ApronStrip.Widest, $"{p.Key}: paved {wall:F1} m from the wall");
                    Assert.DoesNotContain(parks, r => r.Contains(q));
                }
            Assert.All(kerbs, k => Assert.False(p.Strip?.Paved(k) ?? false, $"{p.Key}: a kerb is paved over"));
            if (own > 0) output.WriteLine($"{p.Key} {p.Terminal.Name}: {own:F0} m2 filled, {kept:F0} m2 within {by} m of its walls kept");
            filled += own;
            lawn += kept;
        }
        output.WriteLine($"{icao}: {filled:F0} m2 filled, {lawn:F0} m2 kept");
        Assert.InRange(filled, least, most);
        Assert.True(lawn > 1000);
    }

    /// <summary>
    /// A spot of a few metres closed in by paving is paved, whatever of the two paved classes is round it. A wider green, one open
    /// to the lawn, a spot of anything else and one outside the airport stay. The spots are those of London's own ground at Apron V.
    /// </summary>
    [Theory]
    [InlineData(CoverClass.PavedArea)]
    [InlineData(CoverClass.Runway)]
    public void ASpotInThePavingIsPaved(CoverClass paving)
    {
        var (p, plan) = PlannedTerminals.Airport("CYXU").Terminals.Single();
        try
        {
            TerminalGround.Add(p, plan!);
            var key = CubeKey.FromEcef(p.Frame.Origin, 14);
            Assert.Contains(key, TerminalGround.Leaves(p, 14));
            const int bits = 9;
            int n = (1 << bits) + 1;
            var flat = Enumerable.Repeat((float)p.Floor, n * n).ToArray();
            var v = CubeGeometry.Vertices(key, bits, flat);
            Vector2 Place(int k)
            {
                var (x, _, z) = p.Frame.ToLocal(key.Anchor.ToEcef(v[k * 3], v[k * 3 + 1], v[k * 3 + 2]));
                return new Vector2((float)x, (float)z);
            }
            int Nearest(Vector2 q) => Enumerable.Range(0, n * n).MinBy(k => Place(k).DistanceSquaredTo(q));
            int Spot(double lat, double lon)
            {
                var (x, _, z) = p.Frame.ToLocal(Ellipsoid.Wgs84.ToEcef(new Geodetic(lat, lon, p.Floor)));
                return Nearest(new Vector2((float)x, (float)z));
            }
            int[] real = [Spot(43.028128, -81.146392), Spot(43.028232, -81.146518), Spot(43.028652, -81.147012), Spot(43.028756, -81.147138)];
            Assert.Equal(4, real.Distinct().Count());
            Assert.All(real, k => Assert.True(p.InAirport(Place(k)) && p.Outline.EdgeDistance(Place(k)) > ApronStrip.Widest));
            var cover = Enumerable.Repeat((byte)paving, n * n).ToArray();
            foreach (int k in real) cover[k] = (byte)CoverClass.Open;
            // a green one point wider than a spot, a slanting line of points, and a pond, well clear of the four
            int green = real[0] + 20 * n, line = real[0] + 40 * n, pond = real[0] + 60 * n;
            for (int j = 0; j <= TerminalGround.SpotAcross; j++)
                for (int i = 0; i <= TerminalGround.SpotAcross; i++) cover[green + j * n + i] = (byte)CoverClass.Open;
            for (int i = 0; i < 12; i++) cover[line + i * n + i] = (byte)CoverClass.Open;
            cover[pond] = (byte)CoverClass.Water;
            int outside = Enumerable.Range(0, n * n).FirstOrDefault(k => k % n is > 5 and < 500 && k / n is > 5 and < 500 && !p.InAirport(Place(k)), -1);
            if (outside >= 0) cover[outside] = (byte)CoverClass.Open;
            var leaf = new CubeLeafContent { Key = key, Heights = new CubeTile { Key = key, Bits = bits, Heights = flat }, Cover = [.. cover] };
            TerminalGround.Dress(leaf);
            Assert.All(real, k => Assert.Equal((byte)paving, leaf.Cover![k]));
            Assert.Equal((byte)CoverClass.Open, leaf.Cover![green]);
            Assert.Equal((byte)CoverClass.Open, leaf.Cover[line + 3 * n + 3]);
            Assert.Equal((byte)CoverClass.Water, leaf.Cover[pond]);
            if (outside >= 0) Assert.Equal((byte)CoverClass.Open, leaf.Cover[outside]);
            output.WriteLine($"outside tried: {outside >= 0}");
        }
        finally { TerminalGround.Clear(); }
    }

    /// <summary>The leaf the game reads: London's grass between wall and apron is paved, the rest is as it was, and a stream stays one.</summary>
    [Fact]
    public void TheGroundIsPavedAsItIsRead()
    {
        var (p, plan) = PlannedTerminals.Airport("CYXU").Terminals.Single();
        try
        {
            TerminalGround.Add(p, plan!);
            const int bits = 9;
            int n = (1 << bits) + 1, paved = 0, kept = 0;
            foreach (var key in TerminalGround.Leaves(p, 14))
            {
                var flat = Enumerable.Repeat((float)p.Floor, n * n).ToArray();
                CubeLeafContent Leaf(CoverClass c) => new()
                {
                    Key = key, Heights = new CubeTile { Key = key, Bits = bits, Heights = [.. flat] }, Cover = Enumerable.Repeat((byte)c, n * n).ToArray(),
                };
                var (grass, water) = (Leaf(CoverClass.Open), Leaf(CoverClass.Water));
                TerminalGround.Dress(grass);
                TerminalGround.Dress(water);
                var v = CubeGeometry.Vertices(key, bits, flat);
                for (int k = 0; k < n * n; k++)
                {
                    var (x, _, z) = p.Frame.ToLocal(key.Anchor.ToEcef(v[k * 3], v[k * 3 + 1], v[k * 3 + 2]));
                    var q = new Vector2((float)x, (float)z);
                    bool strip = p.Strip!.Paved(q);
                    if (strip) { paved++; Assert.Equal((byte)TerminalGround.Paving, grass.Cover![k]); }
                    else if (grass.Cover![k] == (byte)CoverClass.Open) kept++;
                    bool street = p.Street!.Paved(q);   // before the doors, to the kerb (#2970)
                    if (street) Assert.NotEqual((byte)CoverClass.Open, grass.Cover![k]);
                    else if (p.Outline.EdgeDistance(q) > ApronStrip.Widest) Assert.Equal((byte)CoverClass.Open, grass.Cover![k]);
                    if (strip && p.Outline.EdgeDistance(q) > 6) Assert.Equal((byte)CoverClass.Water, water.Cover![k]);
                }
            }
            output.WriteLine($"{paved} points paved, {kept} kept");
            Assert.True(paved > 500 && kept > paved);
        }
        finally { TerminalGround.Clear(); }
    }
}
