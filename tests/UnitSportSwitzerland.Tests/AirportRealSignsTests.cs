using System.IO.Compression;
using System.Text.Json;
using UnitSport.Airports.Landside;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The road signs of three real airports (#3096), over the roads their regions hold (<c>airport_roads_ICAO.json.gz</c>: those near the ways
/// in, the kerbs and the car parks, thinned to 15 cm): whoever follows the signs alone comes to every terminal and every car park.
/// </summary>
public class AirportRealSignsTests
{
    [ThreadStatic] internal static bool NoTrees; // TMP
    private static AccessNetwork Network(JsonElement e)
    {
        static List<SitePoint> Line(JsonElement a)
        {
            var (list, x, y) = (new List<SitePoint>(), 0, 0);
            for (int i = 0; i + 1 < a.GetArrayLength(); i += 2)
            {
                (x, y) = (x + a[i].GetInt32(), y + a[i + 1].GetInt32());
                list.Add(new SitePoint(x / 10.0, y / 10.0));
            }
            return list;
        }
        var roads = e.GetProperty("roads").EnumerateArray().Select(r =>
        {
            int flags = r[4].GetInt32();
            return new AccessRoad(Line(r[7]), (RoadClass)r[0].GetInt32(), r[1].GetSingle(), r[2].GetInt32(), r[3].GetInt32(), (flags & 1) != 0, r[5].GetSingle(), r[6].GetSingle(), (flags & 2) != 0, (flags & 4) != 0);
        }).ToList();
        var junctions = e.GetProperty("junctions").EnumerateArray().Select(j =>
        {
            var corners = Line(j[3]);
            return new AccessJunction(Line(j[2])[0], j[1].GetDouble(), j[0].GetInt32(), j[4].EnumerateArray().Select(i => corners[i.GetInt32()]).Chunk(3).ToList());
        }).ToList();
        // (the lanes beyond a road's plain width, four corners each, #3386)
        var paving = e.TryGetProperty("paving", out var paved) ? paved.EnumerateArray().Select(q => new AccessPaving(q[0].GetInt32(), [.. Line(q[1])])).ToList() : [];
        return new AccessNetwork(roads, junctions, Line(e.GetProperty("posts")), paving) { Sight = Sight(e) };
    }

    /// <summary>The railings and walls near the large roads, and the ground there every 5 m, in decimetres (#3386).</summary>
    private static AccessSight Sight(JsonElement e)
    {
        var sight = new AccessSight([], []);
        if (!e.TryGetProperty("ground", out var rows)) return sight;
        foreach (var r in rows.EnumerateArray())
        {
            var (x, y, up) = (r[0].GetInt32(), r[1].GetInt32(), 0);
            for (int i = 2; i < r.GetArrayLength(); i++) sight.Cells[(x + i - 2, y)] = (up += r[i].GetInt32()) / 10f;
        }
        sight.Screens.AddRange(e.GetProperty("screens").EnumerateArray().Select(s => new AccessScreen(new(s[0].GetInt32() / 10.0, s[1].GetInt32() / 10.0),
            new((s[0].GetInt32() + s[2].GetInt32()) / 10.0, (s[1].GetInt32() + s[3].GetInt32()) / 10.0), s[4].GetInt32() / 10.0, s[5].GetInt32() / 10.0)));
        // (each tree's place from the one before, its foot, height and kind, #3543)
        var (tx, ty) = (0, 0);
        if (!NoTrees && e.TryGetProperty("trees", out var trees))
            foreach (var t in trees.EnumerateArray())
            {
                (tx, ty) = (tx + t[0].GetInt32(), ty + t[1].GetInt32());
                sight.Add(new(new(tx / 10.0, ty / 10.0), t[2].GetInt32() / 10.0, t[3].GetInt32() / 10.0, t[4].GetByte()));
            }
        return sight;
    }

    /// <summary>The roads as the game reads them (<c>KerbRoads</c>): a link that hangs between two bridges is one.</summary>
    private static AccessNetwork Hung(AccessNetwork n)
    {
        var ends = n.Roads.Where(r => r.Bridge).SelectMany(r => new[] { r.Line[0], r.Line[^1] }).ToList();
        bool Deck(SitePoint p) => ends.Any(e => e.DistanceTo(p) < 1.6);
        return n with { Roads = n.Roads.ConvertAll(r => SiteGeometry.Length(r.Line) < 15 && Deck(r.Line[0]) && Deck(r.Line[^1]) ? r with { Bridge = true } : r) };
    }

    /// <summary>A region's roads round its airport, and those further out.</summary>
    internal static (AccessNetwork Near, AccessNetwork Further) Roads(string icao)
    {
        using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "fixtures", "airports", $"airport_roads_{icao}.json.gz"));
        using var data = JsonDocument.Parse(new GZipStream(file, CompressionMode.Decompress));
        return (Network(data.RootElement.GetProperty("near")), data.RootElement.TryGetProperty("far", out var far) ? Network(far) : new AccessNetwork([], [], [], []));
    }

    internal static AccessRoutes Planned(string icao, bool hung, List<string> said)
    {
        var (near, further) = Roads(icao);
        if (hung) near = Hung(near);
        var site = PlannedTerminals.OwnSite(icao);
        // (as the network is read in the game: a terminal gives way to a street through its corner)
        foreach (var t in site.Terminals)
            if (SitePassages.Cut(t.Outline.Outer, [.. near.Roads.Where(r => r is { Layer: 0, Bridge: false, Tunnel: false, Restricted: false, Drivable: true })
                .Where(r => r.Line.Any(p => SiteGeometry.InRing(t.Outline.Outer, p))).Select(r => new SitePassages.Street(r.Line, r.Width / 2))]) is { } left)
                (t.Outline.Outer, t.Round) = (left, []);
        var routes = RoadSignPlan.Of(site, near, further, said.Add);
        Assert.NotNull(routes);
        return routes;
    }

    /// <param name="hung">With the links between bridges marked as bridges, as the game has them near a terminal.</param>
    /// <param name="terminals">Those with a kerb and a check-in beside the one "airport" means.</param>
    /// <param name="parks">The car parks one can park in and walk from (#3322): no parking house.</param>
    /// <param name="least">At how many junctions signs named each car park before #3386: none is lost.</param>
    [Theory]
    [InlineData("LSZH", false, 7, 2, "P16 P38", "")]
    [InlineData("LSZH", true, 7, 2, "P16 P38", "")]
    [InlineData("LSGG", false, 7, 0, "P1 P11 P2 P3 P43 P50", "P1=7 P2=1 P3=10 P11=10 P43=8 P50=6")]
    [InlineData("LSGG", true, 7, 0, "P1 P11 P2 P3 P43 P50", "P1=7 P2=1 P3=10 P11=10 P43=8 P50=6")]
    [InlineData("CYXU", false, 6, 0, "P1 P2 P3 P4 P5", "P1=1 P2=1 P3=4 P4=6 P5=6")]
    public void The_signs_alone_lead_to_every_terminal_and_every_car_park(string icao, bool hung, int ways, int terminals, string parks, string least)
    {
        var said = new List<string>();
        var routes = Planned(icao, hung, said);
        string all = string.Join("\n", said);
        Assert.True(routes.Routes.Count == ways, $"{routes.Routes.Count} ways in\n{all}");
        for (int r = 0; r < ways; r++) Assert.True(routes.DriveBySigns(r) == 0, $"way in {r} is lost at {routes.LostAt}\n{all}");
        Assert.Equal(terminals, routes.Goals.Count(g => g.Kind == RouteGoalKind.Terminal));
        Assert.Equal(parks, string.Join(" ", routes.Goals.Where(g => g.Kind == RouteGoalKind.CarPark).Select(g => g.Label).Order(StringComparer.Ordinal)));
        for (int g = 1; g < routes.Goals.Count; g++)
        {
            Assert.Contains(routes.Signs, s => s.For.Contains(routes.Goals[g]));
            for (int r = 0; r < ways; r++)
            {
                if (routes.Past.Contains((g, r))) continue;
                Assert.True(routes.Partings.Any(p => p.Goal == g && p.Route == r) && routes.DriveBySigns(r, g) == 0, $"{routes.Goals[g]} by way in {r}, lost at {routes.LostAt}\n{all}");
            }
            // (somebody is led there, whoever comes past it)
            Assert.Contains(routes.Partings, p => p.Goal == g);
        }
        foreach (string s in least.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var (label, count) = (s.Split('=')[0], int.Parse(s.Split('=')[1]));
            int now = routes.Signs.Where(x => x.For.Any(f => f.Label == label)).DistinctBy(x => x.Speaks).Count();
            Assert.True(now >= count, $"{label} has lost a sign: {now} of {count}\n{string.Join("\n", routes.Signs.Where(x => x.For.Any(f => f.Label == label)).Select(x => $"{x.At} {x.Turn} before {x.Speaks}"))}");
        }
    }
}
