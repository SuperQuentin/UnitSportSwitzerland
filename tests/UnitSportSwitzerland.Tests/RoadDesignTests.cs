using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;
using UnitSport.Tools.RoadGen.TestRegion;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The RoadGen design model (#2069): the example JSON is the test region's design, JSON round trips, the validator names what is
/// wrong, and the in-memory build gives the test region's tiles byte for byte (against the shared file build,
/// <see cref="TestRegionBuilds"/>). Partial rebuilds are checked by <c>RoadGen --design-check</c> (minutes, not a unit test).
/// </summary>
public sealed class RoadDesignTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "project.godot"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void The_example_is_the_test_regions_design()
    {
        string example = File.ReadAllText(Path.Combine(Root(), DesignCommands.ExamplePath)).ReplaceLineEndings("\n");
        // (regenerate it with RoadGen --design-dump tools/RoadGen/Design/examples/signal-test-region.json)
        Assert.Equal(DesignJson.Write(SignalTestRegion.Design()) + "\n", example);
    }

    [Fact]
    public void A_design_read_back_writes_and_compiles_the_same()
    {
        var design = SignalTestRegion.Design();
        string json = DesignJson.Write(design);
        var again = DesignJson.Read(json);
        Assert.Equal(json, DesignJson.Write(again));
        var (a, b) = (DesignCompiler.Compile(design), DesignCompiler.Compile(again));
        Assert.Empty(DesignBuild.ChangedTiles(a, b));
        Assert.Equal(a.Region.OsmOverlay, b.Region.OsmOverlay);
        Assert.Equal(a.Region.OsmNodes, b.Region.OsmNodes);
        Assert.Equal(a.Region.TramStops, b.Region.TramStops);
    }

    [Fact]
    public void The_test_regions_design_has_no_errors()
    {
        var errors = DesignValidator.Validate(SignalTestRegion.Design()).Where(e => e.Severity == DesignSeverity.Error).ToList();
        Assert.True(errors.Count == 0, string.Join("\n", errors));
    }

    private static RoadDesign Small() => new()
    {
        Name = "small",
        Area = new DesignArea { Origin = new(2910000, 1320000), TilesE = 1, TilesN = 1 },
        Roads =
        [
            new DesignRoad { Id = "W", Points = [new(100, 500), new(500, 500)], Class = "8m Strasse", Importance = "Durchgangsstrasse", Owner = "Kanton", Highway = "secondary" },
            new DesignRoad { Id = "E", Points = [new(500, 500), new(900, 500)], Class = "8m Strasse", Importance = "Durchgangsstrasse", Owner = "Kanton", Highway = "secondary" },
            new DesignRoad { Id = "S", Points = [new(500, 100), new(500, 500)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary" },
        ],
        Signals = [new DesignSignal { Id = "J", At = new(500, 500) }],
    };

    [Fact]
    public void A_small_design_validates_and_builds_in_memory()
    {
        var design = Small();
        Assert.Empty(DesignValidator.Validate(design));
        var build = DesignBuild.Run(design);
        var tile = Assert.Single(build.RoadTiles);
        Assert.Equal(new TileId(2910, 1320), tile.Id);
        Assert.Single(tile.Signals);
    }

    [Fact]
    public void An_edit_whose_surroundings_end_at_a_turn_ban_is_previewed_and_rebuilt()
    {
        // S edited: E runs on over 14 junctions with a side road and bans at each, so however far the edit's surroundings reach, they
        // hold one road of a ban and not its other
        var design = Small();
        design.Area.TilesE = 6;
        var e = design.Roads.Single(r => r.Id == "E");
        DesignRoad Copy(string id, DesignPoint a, DesignPoint b) => new() { Id = id, Points = [a, b], Class = e.Class, Importance = e.Importance, Owner = e.Owner, Highway = e.Highway };
        design.Restrictions = [];
        string last = "E";
        for (int k = 0; k < 14; k++)
        {
            DesignPoint at = new(900 + 300 * k, 500);
            design.Roads.Add(Copy($"M{k}", at, new(at.E + 300, 500)));
            design.Roads.Add(Copy($"N{k}", at, new(at.E, 200)));
            design.Restrictions.Add(new DesignRestriction { Id = $"m{k}", At = at, From = $"M{k}", To = last, Kind = "no_right_turn_on_red" });
            design.Restrictions.Add(new DesignRestriction { Id = $"n{k}", At = at, From = $"N{k}", To = last, Kind = "no_left_turn" });
            last = $"M{k}";
        }
        Assert.Empty(DesignValidator.Validate(design));
        var edited = DesignJson.Read(DesignJson.Write(design));
        edited.Roads.Single(r => r.Id == "S").Points[0] = new(480, 100);
        var build = DesignBuild.Run(design);
        var preview = build.Preview(edited);
        Assert.NotNull(preview);
        Assert.True(preview.Roads < design.Roads.Count, "the preview held every road: nothing tested");
        var (rebuilt, full) = (build.Rebuild(edited), DesignBuild.Run(edited));
        Assert.True(rebuilt.Edit!.Context.Count < design.Roads.Count, "the rebuild held every road: nothing tested");
        Assert.Equal(full.Tiles.Count, rebuilt.Tiles.Count);
        Assert.All(full.Tiles, t => Assert.True(t.Value.Bytes.AsSpan().SequenceEqual(rebuilt.Tiles[t.Key].Bytes), $"tile {t.Key.E}-{t.Key.N}"));
    }

    [Fact]
    public void The_validator_names_the_element_and_field()
    {
        var design = Small();
        design.Roads[0].Class = "9m Strasse";
        design.Roads[1].Id = "W";
        design.Roads[2].Stretches = [new DesignStretch { From = 0, To = 450, Lanes = 2 }];
        design.Signals[0].At = new(510, 500);
        design.Crossings.Add(new DesignCrossing { Id = "X", Road = "nowhere", Along = 3 });
        var errors = DesignValidator.Validate(design);
        Assert.Contains(errors, e => e.Id == "W" && e.Path == "roads[W].class");
        Assert.Contains(errors, e => e.Path == "roads[W].id" && e.Message.Contains("twice"));
        Assert.Contains(errors, e => e.Id == "S" && e.Path == "roads[S].stretches[0].to");
        Assert.Contains(errors, e => e.Id == "J" && e.Path == "signals[J].at");
        Assert.Contains(errors, e => e.Id == "X" && e.Path == "crossings[X].road");
        Assert.Throws<DesignException>(() => DesignCompiler.Compile(design));
    }

    [Fact]
    public void A_design_in_Switzerland_or_of_a_newer_schema_is_refused()
    {
        var design = Small();
        design.Area.Origin = new(2600000, 1200000);
        Assert.Contains(DesignValidator.Validate(design), e => e.Path == "area.origin" && e.Message.Contains("Switzerland"));
        var newer = Assert.Throws<DesignException>(() => DesignJson.Read("{\"schema\": 99}"));
        Assert.Contains("newer", newer.Errors[0].Message);
    }

    [Fact]
    public void The_in_memory_build_is_the_file_builds_byte_for_byte()
    {
        var files = TestRegionBuilds.Get(writeJunctions: true);
        var build = DesignBuild.Run(SignalTestRegion.Design());
        var onDisk = Directory.EnumerateFiles(files.Dir, "roads_*.road").Select(Path.GetFileName).ToHashSet();
        // #2324: the files also lay in Perly (a place fixture outside the design, as the browser's build has none): its two tiles
        // are the files' alone, and the motorway it joins is planned with it there; the junction rows are the same byte for byte
        bool Perly(TileId id) => SignalTestRegion.IsPerlyTile(id.E, id.N);
        Assert.All(build.Tiles.Keys, id => Assert.False(Perly(id), $"tile {id.E}-{id.N}"));
        Assert.Equal(onDisk.Count, build.Tiles.Count + 2);
        int compared = 0;
        foreach (var (id, tile) in build.Tiles)
        {
            Assert.Contains(RoadFormat.FileName(id), onDisk);
            if (id.N < SignalTestRegion.JunctionRowsN) continue;
            Assert.True(File.ReadAllBytes(Path.Combine(files.Dir, RoadFormat.FileName(id))).AsSpan().SequenceEqual(tile.Bytes), $"tile {id.E}-{id.N}");
            compared++;
        }
        Assert.True(compared >= 30, $"{compared} of {build.Tiles.Count} compared");
    }
}
