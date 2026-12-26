using System.Globalization;
using System.Text;
using System.Text.Json;
using UnitSport.Tools.RoadGen.Design;
using UnitSport.Tools.RoadGen.Design.Osm;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The OSM import (#2090): a synthetic crossroads read from Overpass JSON and from .osm XML gives the same design, one-ways turned
/// to their traffic, tag changes as stretches, the box cut, signals snapped to their junction, the attribution kept; every
/// fixture imports with no error. Building the fixtures takes minutes: <c>RoadGen --design-osm-check</c>.
/// </summary>
public sealed class OsmImportTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "project.godot"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    // a crossroads at (45.5, 5.5) in France, outside the LV95 range (ENU), arms ~300 m: W-E a primary, the west arm two ways (2 lanes, then 4 over its last 200 m), N a one-way
    // street drawn against its traffic (oneway=-1), S a residential street running past the box's south edge; a signal on the
    // west approach 15 m before the junction, a zebra on the south arm
    private const double Lat0 = 45.5, Lon0 = 5.5;
    private static (double Lat, double Lon) At(double east, double north) =>
        (Lat0 + north / 111_132.0, Lon0 + east / (111_320.0 * Math.Cos(Lat0 * Math.PI / 180)));

    private static readonly (long Id, double E, double N, string? Tags)[] Nodes =
    [
        (1, -300, 0, null), (2, -200, 0, null), (3, -15, 0, "highway=traffic_signals"), (4, 0, 0, null), (5, 300, 0, null),
        (6, 0, 300, null), (7, 0, -100, "highway=crossing&crossing=zebra"), (8, 0, -400, null),
    ];

    private static readonly (long Id, long[] Refs, string Tags)[] Ways =
    [
        (10, [1, 2], "highway=primary&lanes=2"),
        (11, [2, 3, 4, 5], "highway=primary&lanes=4&turn:lanes:forward=left|through|through;right"),
        (12, [6, 4], "highway=residential&oneway=-1&sidewalk=both"),   // drawn north to south, traffic runs north
        (13, [4, 7, 8], "highway=residential&sidewalk=separate"),
    ];

    private static (double S, double W, double N, double E) Box()
    {
        var (s, w) = At(-350, -300);
        var (n, e) = At(350, 350);
        return (s, w, n, e);
    }

    private static Dictionary<string, string> TagsOf(string? s) =>
        s is null ? [] : s.Split('&').Select(t => t.Split('=')).ToDictionary(t => t[0], t => t[1]);

    private static string Json() => Json(Nodes, Ways);

    private static string Json((long Id, double E, double N, string? Tags)[] nodes, (long Id, long[] Refs, string Tags)[] ways)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder("{\"osm3s\": {\"timestamp_osm_base\": \"2026-11-29T00:00:00Z\"}, \"elements\": [\n");
        var items = new List<string>();
        foreach (var (id, e, n, tags) in nodes)
        {
            var (lat, lon) = At(e, n);
            items.Add(string.Create(inv, $"{{\"type\": \"node\", \"id\": {id}, \"lat\": {lat:R}, \"lon\": {lon:R}") + Tags(tags) + "}");
        }
        foreach (var (id, refs, tags) in ways)
            items.Add($"{{\"type\": \"way\", \"id\": {id}, \"nodes\": [{string.Join(", ", refs)}]" + Tags(tags) + "}");
        sb.Append(string.Join(",\n", items)).Append("\n]}");
        return sb.ToString();

        static string Tags(string? t) => t is null ? "" : ", \"tags\": " + JsonSerializer.Serialize(TagsOf(t));
    }

    private static string Xml()
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<osm version=\"0.6\">\n<meta osm_base=\"2026-11-29T00:00:00Z\"/>\n");
        foreach (var (id, e, n, tags) in Nodes)
        {
            var (lat, lon) = At(e, n);
            sb.Append(inv, $"<node id=\"{id}\" lat=\"{lat:R}\" lon=\"{lon:R}\"");
            if (tags is null) { sb.Append("/>\n"); continue; }
            sb.Append(">");
            foreach (var (k, v) in TagsOf(tags)) sb.Append($"<tag k=\"{k}\" v=\"{v}\"/>");
            sb.Append("</node>\n");
        }
        foreach (var (id, refs, tags) in Ways)
        {
            sb.Append($"<way id=\"{id}\">");
            foreach (long r in refs) sb.Append($"<nd ref=\"{r}\"/>");
            foreach (var (k, v) in TagsOf(tags)) sb.Append($"<tag k=\"{k}\" v=\"{v}\"/>");
            sb.Append("</way>\n");
        }
        return sb.Append("</osm>\n").ToString();
    }

    private static OsmImportResult Crossroads(string text) =>
        OsmImporter.Import(text, new OsmImportOptions { Box = Box(), Name = "crossroads", Buildings = false });

    [Fact]
    public void A_crossroads_imports_as_designed()
    {
        var r = Crossroads(Json());
        Assert.True(r.Ok, string.Join("\n", r.Warnings.Where(w => w.Severity == DesignSeverity.Error)));
        var d = r.Design;

        // outside Switzerland: a local tangent plane, the area in the fake LV95 range
        Assert.Equal("enu", d.Source!.Projection);
        Assert.Equal("© OpenStreetMap contributors", d.Source.Attribution);
        Assert.Equal("https://www.openstreetmap.org/copyright", d.Source.Url);
        Assert.Equal("2026-11-29T00:00:00Z", d.Source.Timestamp);

        // four roads at the junction; W joined from two ways, its lanes as two stretches
        Assert.Equal(4, d.Roads.Count);
        var west = d.Roads.Single(x => x.Id == "w10");
        Assert.Equal(2, west.Stretches!.Count);
        Assert.Equal(2, west.Stretches[0].Lanes);
        Assert.Equal(4, west.Stretches[1].Lanes);
        Assert.Equal(100, west.Stretches[0].To, 0);
        Assert.Equal(["left"], west.Stretches[1].TurnForward![0]);
        Assert.Equal("10m Strasse", west.Class);   // the 4-lane way covers most of it
        Assert.Equal("Durchgangsstrasse", west.Importance);
        var east = d.Roads.Single(x => x.Id == "w11");
        Assert.Equal("10m Strasse", east.Class);   // lanes=4

        // the one-way drawn against its traffic: turned, so it runs from the junction north
        var north = d.Roads.Single(x => x.Id == "w12");
        Assert.Equal("yes", north.OneWay);
        Assert.True(north.Points[^1].N > north.Points[0].N);
        Assert.Equal("yes", north.Sidewalk);

        // the south arm cut at the box (300 m south of the junction), its separate sidewalks drawn as its own
        var south = d.Roads.Single(x => x.Id == "w13");
        var junction = west.Points[^1];
        Assert.Equal(-300, south.Points[^1].N - junction.N, 0.5);
        Assert.Equal("yes", south.Sidewalk);
        Assert.Equal(1, r.Counts["guess.sidewalk=separate drawn as the road's own sidewalk"]);

        // the signal 15 m before the junction: the junction's; the zebra on the south arm 100 m along
        var signal = Assert.Single(d.Signals);
        Assert.Equal(junction, signal.At);
        var zebra = Assert.Single(d.Crossings);
        Assert.Equal("zebra", zebra.Kind);
        Assert.Equal("w13", zebra.Road);
        Assert.Equal(100, zebra.Along, 0.5);

        // and it builds
        var build = DesignBuild.Run(d);
        Assert.NotEmpty(build.Tiles);
        Assert.DoesNotContain(build.Log, l => l.Contains("plans threw", StringComparison.Ordinal));
    }

    [Fact]
    public void A_divided_carriageway_is_as_wide_as_its_lanes()
    {
        // three divided secondaries, 600 m long: 8 m apart with 2 lanes one way and none mapped the other; 4 m apart with 2
        // lanes each way (held to the 4 m); 10 m apart with an OSM width of 5 m on one carriageway
        var nodes = new List<(long, double, double, string?)>();
        var ways = new List<(long, long[], string)>();
        void Pair(long id, double north, double gap, string east, string west)
        {
            nodes.AddRange([(id, -300, north - gap / 2, null), (id + 1, 300, north - gap / 2, null), (id + 2, 300, north + gap / 2, null), (id + 3, -300, north + gap / 2, null)]);
            ways.Add((id, [id, id + 1], "highway=secondary&oneway=yes" + east));
            ways.Add((id + 1, [id + 2, id + 3], "highway=secondary&oneway=yes" + west));
        }
        Pair(100, 100, 8, "&lanes=2", "");
        Pair(200, -100, 4, "&lanes=2", "&lanes=2");
        Pair(300, 250, 10, "&width=5", "");
        var r = OsmImporter.Import(Json(nodes.ToArray(), ways.ToArray()), new OsmImportOptions { Box = Box(), Name = "divided", Buildings = false });
        Assert.True(r.Ok, string.Join("\n", r.Warnings.Where(w => w.Severity == DesignSeverity.Error)));
        var d = r.Design;
        DesignRoad Road(long id) => d.Roads.Single(x => x.Id == "w" + id.ToString(CultureInfo.InvariantCulture));
        Assert.All(d.Roads, x => Assert.True(x.Divided));
        Assert.Equal("6m Strasse", Road(100).Class);
        Assert.Equal(6, Assert.Single(Road(100).Stretches!).Width);   // 2 x 3 m, where the class gives 0.55 x 6 m = 3.3 m
        Assert.Null(Road(101).Stretches);                             // one lane: the class's 3.3 m hold it
        Assert.Equal(4, Assert.Single(Road(200).Stretches!).Width);   // held to the 4 m between the carriageways
        Assert.Equal(4, Assert.Single(Road(201).Stretches!).Width);
        Assert.Equal(5, Assert.Single(Road(300).Stretches!).Width);   // OSM's width stays
        Assert.Null(Road(301).Stretches);
        Assert.Equal(3, r.Counts["roads.divided carriageways as wide as their lanes"]);
        Assert.Equal(2, r.Counts["guess.divided carriageway width held to the distance to the other carriageway"]);

        // the compiler builds a divided road at its stretch's width, the others at 0.55 x their class
        var compiled = DesignCompiler.Compile(d);
        var widths = new SortedSet<float>();
        foreach (var (road, _) in compiled.Region.RawRoads.Values)
            foreach (var seg in UnitSport.Terrain.Format.RoadCodec.Decode(new MemoryStream(road)).Segments) widths.Add(MathF.Round(seg.Width, 2));
        Assert.Equal([3.3f, 4f, 5f, 6f], widths);
    }

    [Fact]
    public void Xml_gives_the_same_design_as_json()
    {
        string a = DesignJson.Write(Crossroads(Json()).Design), b = DesignJson.Write(Crossroads(Xml()).Design);
        Assert.Equal(a, b);
    }

    [Fact]
    public void The_bridge_answers_with_the_design_and_its_report()
    {
        var (s, w, n, e) = Box();
        string options = string.Create(CultureInfo.InvariantCulture, $"{{\"bbox\": [{s:R}, {w:R}, {n:R}, {e:R}], \"buildings\": false, \"name\": \"crossroads\"}}");
        using var doc = JsonDocument.Parse(OsmCommands.ResultJson(Json(), options));
        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        var design = DesignJson.Read(doc.RootElement.GetProperty("design").GetRawText());
        Assert.Equal(DesignJson.Write(Crossroads(Json()).Design), DesignJson.Write(design));
        Assert.Contains(doc.RootElement.GetProperty("warnings").EnumerateArray(), x => x.GetProperty("path").GetString() == "import.roads");
        using var bad = JsonDocument.Parse(OsmCommands.ResultJson("not osm", null));
        Assert.False(bad.RootElement.GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void The_import_cantons_agree_with_switzerland_bin()
    {
        var full = UnitSport.Tools.RoadGen.Rewrite.TileRewriter.Cantons.Find();
        Assert.NotNull(full);
        var table = OsmCantons.BuiltIn();
        Assert.NotNull(table);   // (remake it with RoadGen --design-osm-cantons tools/RoadGen/Design/Osm/cantons.bin)
        int tiles = 0;
        for (int e = DesignValidator.SwissMinE; e < DesignValidator.SwissMaxE; e++)
            for (int n = DesignValidator.SwissMinN; n < DesignValidator.SwissMaxN; n++)
            {
                double x = e * 1000.0 + 500, y = n * 1000.0 + 500;
                Assert.Equal(full!.CodeAt(x, y), table!.CodeAt(x, y));
                if (table.CodeAt(x, y) is not null) tiles++;
            }
        Assert.True(tiles > 40_000, $"{tiles} Swiss km tiles");
        Assert.Equal("GE", table!.CodeAt(2500000, 1117000));
        Assert.Equal("ZH", table.CodeAt(2682000, 1248000));
    }

    [Trait("Reads", "Repo")]
    [Theory]
    [InlineData("geneva-rive")]
    [InlineData("zurich-langstrasse")]
    [InlineData("sion-etoile")]
    [InlineData("conthey-a9")]
    public void Every_fixture_imports_with_no_error(string name)
    {
        string text = File.ReadAllText(Path.Combine(Root(), OsmCommands.FixturesDir, name + ".json"));
        var r = OsmImporter.Import(text, new OsmImportOptions { Name = name });
        Assert.True(r.Ok, string.Join("\n", r.Warnings.Where(w => w.Severity == DesignSeverity.Error)));
        var d = r.Design;
        Assert.Equal("lv95", d.Source!.Projection);
        Assert.NotEmpty(d.Zones);   // the real canton
        Assert.True(d.Roads.Count > 20);
        string json = DesignJson.Write(d);
        Assert.Equal(json, DesignJson.Write(DesignJson.Read(json)));
        switch (name)
        {
            case "geneva-rive":
                Assert.True(d.Signals.Count >= 5);
                Assert.Contains(d.Roads, x => x.Kind == DesignRoadKind.Tram && x.OnStreet);
                Assert.Contains(d.Roads, x => x.Stretches?.Any(s => s.Tram) == true);
                Assert.All(d.Zones, z => Assert.Equal("GE", z.Canton));
                break;
            case "sion-etoile":
                Assert.Contains(d.Roads, x => x.Ring);
                Assert.NotEmpty(d.Buildings);
                break;
            case "conthey-a9":
                Assert.Contains(d.Roads, x => x.Class == "Autobahn" && x.Divided);
                Assert.Contains(d.Roads, x => x.Class == "Einfahrt");
                Assert.Contains(d.Roads, x => x.Class == "Ausfahrt");
                break;
        }
    }
}
