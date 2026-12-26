using System.Text.Json;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;
using UnitSport.Tools.RoadGen.Export;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// A bus lane in a design's explicit profile (#2181, on #2113's strips): the kind <c>busLane</c> validated (its travel, no arrows, at
/// its kerb), written into the section text and its side's <see cref="RoadSide"/>, and the example built in memory exported with bus
/// lanes, bus paths through the core and bus endpoints the web app's simulation drives.
/// </summary>
public sealed class BusLaneProfileTests
{
    private static DesignStrip S(string kind, double width, string? travel = null, params string[] turn) =>
        new() { Kind = kind, Width = width, Travel = travel, Turn = turn.Length > 0 ? [.. turn] : null };

    private static List<DesignStrip> BusStreet() =>
        [S("sidewalk", 2), S("busLane", 3.25, "backward"), S("lane", 3, "backward"), S("lane", 3, "forward"), S("busLane", 3.25, "forward"), S("sidewalk", 2)];

    private static RoadDesign Small(List<DesignStrip> profile) => new()
    {
        Name = "bus",
        Area = new DesignArea { Origin = new(2930000, 1330000), TilesE = 1, TilesN = 1 },
        Roads =
        [
            new DesignRoad { Id = "W", Points = [new(100, 500), new(500, 500)], Class = "10m Strasse", Importance = "Durchgangsstrasse", Owner = "Kanton", Highway = "primary", Profile = profile },
            new DesignRoad { Id = "S", Points = [new(500, 100), new(500, 500)], Class = "8m Strasse", Importance = "Durchgangsstrasse", Owner = "Kanton", Highway = "secondary" },
        ],
    };

    private static string Example()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "project.godot"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!.FullName, "tools/RoadGen/Design/examples/bus-lane.json")).ReplaceLineEndings("\n");
    }

    [Fact]
    public void A_bus_lane_is_in_the_section_text_and_on_its_side()
    {
        var x = DesignProfiles.ToSection(BusStreet());
        Assert.Contains("bus:325:-", x.Text);
        Assert.Contains("bus:325:+", x.Text);
        Assert.Equal(x, ExplicitSection.Parse(x.Text));
        Assert.Equal(12.5f, x.CarriagewayWidth, 3);
        var (right, left) = (x.Side(right: true), x.Side(right: false));
        Assert.True(right.HasBusLane && left.HasBusLane);
        Assert.Equal(33, right.BusDm);
        Assert.Equal((sbyte)1, right.BusTravel);
        Assert.Equal((sbyte)-1, left.BusTravel);
        // past a parking lane at the kerb it is still the side's bus lane; past a car lane it is none
        Assert.Equal(325, DesignProfiles.ToSection([S("lane", 3, "backward"), S("busLane", 3.25, "forward"), S("parking", 2)]).EdgeBusLane(right: true).Cm);
        Assert.Equal(0, DesignProfiles.ToSection([S("busLane", 3.25, "backward"), S("lane", 3, "backward"), S("lane", 3, "forward")]).EdgeBusLane(right: true).Cm);
    }

    [Fact]
    public void The_validator_asks_a_bus_lane_its_way_and_its_kerb()
    {
        var errors = DesignValidator.Validate(Small([S("sidewalk", 2), S("busLane", 3.25), S("lane", 3, "backward"), S("busLane", 3.25, "forward", "right"), S("sidewalk", 2)]))
            .Where(e => e.Severity == DesignSeverity.Error).ToList();
        string all = string.Join("\n", errors);
        Assert.True(errors.Any(e => e.Path == "roads[W].profile[1].travel"), all);   // no way
        Assert.True(errors.Any(e => e.Path == "roads[W].profile[3].turn"), all);     // arrows
        // a car lane between it and its kerb
        errors = DesignValidator.Validate(Small([S("sidewalk", 2), S("lane", 3, "backward"), S("busLane", 3.25, "forward"), S("lane", 3, "forward"), S("sidewalk", 2)]))
            .Where(e => e.Severity == DesignSeverity.Error).ToList();
        all = string.Join("\n", errors);
        Assert.True(errors.Any(e => e.Path == "roads[W].profile[2]" && e.Message.Contains("kerb")), all);
        Assert.DoesNotContain(DesignValidator.Validate(Small(BusStreet())), e => e.Severity == DesignSeverity.Error);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void The_bus_lane_example_validates_and_is_written_as_RoadGen_writes_it()
    {
        string text = Example();
        var design = DesignJson.Read(text);
        Assert.Equal(DesignJson.Write(design) + "\n", text);
        Assert.DoesNotContain(DesignValidator.Validate(design), e => e.Severity == DesignSeverity.Error);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void The_example_is_exported_with_bus_lanes_paths_and_endpoints()
    {
        var bench = UnitSport.Tools.RoadGen.TestRegion.RegionBench.RunDesign(Example(), _ => { }, edits: 0);
        Assert.Equal(0, bench.Code);
        using var doc = JsonDocument.Parse(bench.Json);
        var graph = doc.RootElement.GetProperty("laneGraph");
        Assert.Equal(16, graph.GetProperty("modes").GetProperty("bus").GetInt32());
        var lanes = graph.GetProperty("lanes").EnumerateArray().ToList();
        int Modes(int i) => lanes[i].GetProperty("modes").GetInt32();
        string Kind(int i) => lanes[i].GetProperty("kind").GetString()!;
        var busLanes = Enumerable.Range(0, lanes.Count).Where(i => Kind(i) == "busLane").ToList();
        var busPaths = Enumerable.Range(0, lanes.Count).Where(i => Kind(i) == "path" && Modes(i) == 16).ToList();
        Assert.NotEmpty(busLanes);
        Assert.All(busLanes, i => Assert.Equal(16, Modes(i)));
        // every bus path from a bus lane, on through the core onto a bus lane or a car lane; and a bus lane's stop line at the lights
        Assert.True(busPaths.Count >= 2, $"{busPaths.Count} bus paths");
        foreach (int p in busPaths)
        {
            Assert.Contains(busLanes, b => lanes[b].GetProperty("next").EnumerateArray().Any(n => n.GetInt32() == p));
            Assert.All(lanes[p].GetProperty("next").EnumerateArray().Select(n => n.GetInt32()), n => Assert.Contains(Kind(n), new[] { "busLane", "road" }));
            Assert.True(lanes[p].GetProperty("group").GetInt32() >= 0);
        }
        Assert.Contains(busLanes, b => lanes[b].TryGetProperty("stop", out _));
        // no car lane leads onto a bus lane
        for (int i = 0; i < lanes.Count; i++)
            if (Modes(i) == 1)
                Assert.DoesNotContain(lanes[i].GetProperty("next").EnumerateArray().Select(n => n.GetInt32()), n => Kind(n) == "busLane");
        var buses = doc.RootElement.GetProperty("endpoints").EnumerateArray().Where(e => e.GetProperty("mode").GetString() == "bus").ToList();
        Assert.Equal(2, buses.Count);
        Assert.All(buses, e => Assert.True(e.GetProperty("generates").GetBoolean() && e.GetProperty("destination").GetBoolean()));
    }
}
