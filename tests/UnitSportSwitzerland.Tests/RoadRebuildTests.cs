using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The editor's rebuild (#2077): the road graph (<see cref="DesignGraph"/>: neighbours, hops, bike strokes), an edit's diff by id
/// (<see cref="DesignEdit"/>), and a rebuild of a small design equal to its full build byte for byte, from a context smaller than the
/// design. The test region's edits and a sweep are checked by <c>RoadGen --design-check --sweep N</c> (minutes, not a unit test).
/// </summary>
public sealed class RoadRebuildTests
{
    private static DesignRoad Road(string id, params (double E, double N)[] points) => new()
    {
        Id = id, Points = points.Select(p => new DesignPoint(p.E, p.N)).ToList(), Class = "6m Strasse", Importance = "Verbindungsstrasse",
        Owner = "Gemeinde", Highway = "tertiary",
    };

    /// <summary>Two crossroads 1.4 km apart on one long east-west road over three tiles, a side street at each, a spur alone in a fourth tile.</summary>
    private static RoadDesign Town() => new()
    {
        Name = "town",
        Area = new DesignArea { Origin = new(2910000, 1320000), TilesE = 4, TilesN = 1 },
        Roads =
        [
            Road("A1", (100, 500), (700, 500)), Road("A2", (700, 500), (2100, 500)), Road("A3", (2100, 500), (2800, 500)),
            Road("N1", (700, 500), (700, 900)), Road("S1", (700, 500), (700, 100)),
            Road("N2", (2100, 500), (2100, 900)), Road("S2", (2100, 500), (2100, 100)),
            Road("F", (3600, 200), (3850, 200)),
        ],
        Buildings = [new DesignBuilding { Id = "H", Min = new(740, 540), Max = new(760, 560), Height = 10 }],
    };

    [Fact]
    public void The_graph_joins_roads_that_meet_and_counts_hops()
    {
        var g = new DesignGraph(Town().Roads);
        Assert.Equal(["A1", "A2", "N1", "S1"], g.Around(["N1"], 1).Order(StringComparer.Ordinal));
        Assert.Contains("N2", g.Around(["N1"], 2));
        Assert.DoesNotContain("F", g.Around(["N1"], 4));
        // straight on along A from A1: the chain within 600 m beyond it (A2 is 1.4 km, so A3 is past the window)
        Assert.Equal(["A1", "A2"], g.AlongStrokes(["A1"]).Order(StringComparer.Ordinal));
        Assert.Equal(["N1", "S1"], g.AlongStrokes(["N1"]).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void An_edit_names_what_changed_by_id()
    {
        var a = Town();
        var b = DesignJson.Read(DesignJson.Write(a));
        b.Roads.Single(r => r.Id == "N1").Sidewalk = "both";
        b.Roads.RemoveAll(r => r.Id == "F");
        b.Buildings.Add(new DesignBuilding { Id = "G", Min = new(10, 10), Max = new(20, 20), Height = 5 });
        var edit = DesignEdit.Between(a, b);
        Assert.Equal(["F", "N1"], edit.Roads.Order(StringComparer.Ordinal));
        Assert.Equal(["G"], edit.Buildings);
        Assert.False(edit.Zones);
        Assert.True(DesignEdit.Between(a, DesignJson.Read(DesignJson.Write(a))).IsEmpty);
    }

    [Fact]
    public void A_rebuild_plans_the_edits_context_alone_and_equals_a_full_build()
    {
        var design = Town();
        var build = DesignBuild.Run(design);
        var edited = DesignJson.Read(DesignJson.Write(design));
        edited.Roads.Single(r => r.Id == "N1").Stretches = [new DesignStretch { From = 0, To = 400, Lanes = 3 }];
        var rebuilt = build.Rebuild(edited);
        var full = DesignBuild.Run(edited);
        Assert.NotNull(rebuilt.Part);   // not built whole
        Assert.DoesNotContain("F", rebuilt.Edit!.Context);
        Assert.Empty(DesignBuild.Differences(rebuilt.Tiles, full.Tiles));
        // an edit that changes nothing keeps every tile
        Assert.Same(build.Tiles, build.Rebuild(DesignJson.Read(DesignJson.Write(design))).Tiles);
    }

    [Fact]
    public void A_preview_builds_the_edits_roads_and_a_street_round_them_alone()
    {
        // (#2150) not exact: the changed road and the roads meeting it, drawn over the tiles it covers until the exact rebuild lands
        var design = Town();
        var build = DesignBuild.Run(design);
        var edited = DesignJson.Read(DesignJson.Write(design));
        edited.Roads.Single(r => r.Id == "N1").Stretches = [new DesignStretch { From = 0, To = 400, Lanes = 3 }];
        var preview = build.Preview(edited);
        Assert.NotNull(preview);
        Assert.True(preview!.Roads is >= 2 and < 8, $"{preview.Roads} roads");
        Assert.Contains(new TileId(2910, 1320), preview.Covers);
        Assert.NotEmpty(preview.Tiles);
        // nothing changed: no preview; and the build previewed from is left as it was
        Assert.Null(build.Preview(DesignJson.Read(DesignJson.Write(design))));
        Assert.Empty(DesignBuild.Differences(build.Rebuild(edited).Tiles, DesignBuild.Run(edited).Tiles));
    }

    [Fact]
    public void A_design_on_cells_rebuilds_equal_to_its_full_build()
    {
        // (#2123) the same town on 250 m cells: the rebuild replaces cells and merges their km tiles again
        var design = Town();
        design.Area.CellM = 250;
        var build = DesignBuild.Run(design);
        Assert.NotNull(build.Cells);
        Assert.True(build.Tiles.Keys.ToHashSet().SetEquals(build.Cells!.Keys.Select(build.Grid!.KmOf)));
        var edited = DesignJson.Read(DesignJson.Write(design));
        edited.Roads.Single(r => r.Id == "N1").Stretches = [new DesignStretch { From = 0, To = 400, Lanes = 3 }];
        var rebuilt = build.Rebuild(edited);
        var full = DesignBuild.Run(edited);
        Assert.Empty(DesignBuild.Differences(rebuilt.Tiles, full.Tiles));
        Assert.NotNull(rebuilt.Part);   // its context, not a whole build
        Assert.DoesNotContain("F", rebuilt.Edit!.Context);
    }
}
