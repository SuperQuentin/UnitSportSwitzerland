using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;
using UnitSport.Tools.RoadGen.TestRegion;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Explicit cross sections (#2113, phase 6 of #2066): a road's strips and widths as a design gives them. Schema 1 designs read
/// unchanged, the validator names a bad strip by its path, a design without a profile compiles as before (no profile column), and a
/// built explicit street is a section with the strips as given. The build against full rebuilds: <c>RoadGen --design-check</c>.
/// </summary>
public sealed class ExplicitSectionTests
{
    private static DesignStrip S(string kind, double width, string? travel = null, params string[] turn) =>
        new() { Kind = kind, Width = width, Travel = travel, Turn = turn.Length > 0 ? [.. turn] : null };

    /// <summary>The issue's road: two lanes of 3.0 and 3.25 m, a 1.5 m bike lane, 2 m sidewalks.</summary>
    private static List<DesignStrip> TwoLane() =>
        [S("sidewalk", 2), S("lane", 3, "backward"), S("lane", 3.25, "forward"), S("bikeLane", 1.5), S("sidewalk", 2)];

    private static RoadDesign Small(List<DesignStrip>? profile) => new()
    {
        Name = "explicit",
        Area = new DesignArea { Origin = new(2930000, 1330000), TilesE = 1, TilesN = 1 },
        Roads =
        [
            new DesignRoad { Id = "W", Points = [new(100, 500), new(500, 500)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary", Profile = profile },
            new DesignRoad { Id = "E", Points = [new(500, 500), new(900, 500)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary", Profile = profile },
            new DesignRoad { Id = "S", Points = [new(500, 100), new(500, 500)], Class = "8m Strasse", Importance = "Durchgangsstrasse", Owner = "Kanton", Highway = "secondary" },
        ],
        Signals = [new DesignSignal { Id = "J", At = new(500, 500) }],
    };

    [Fact]
    public void A_schema_1_design_reads_unchanged_as_schema_2()
    {
        string json = DesignJson.Write(SignalTestRegion.Design()).Replace("\"schema\": 2", "\"schema\": 1");
        var read = DesignJson.Read(json);
        Assert.Equal(RoadDesign.CurrentSchema, read.Schema);
        Assert.Equal(DesignJson.Write(SignalTestRegion.Design()), DesignJson.Write(read));
        // no explicit sections but the Ontario zone's median arterial (#2482, #2443: one road with its raised median) and its
        // stroad with a two-way left-turn lane (#2516, ON-J34)
        Assert.All(read.Roads.Where(r => r.Profile is not null || r.Stretches?.Any(s => s.Profile is not null) == true),
            r => Assert.True(r.Id.StartsWith("ON-MD", StringComparison.Ordinal) || r.Id.StartsWith("ON-TW", StringComparison.Ordinal), r.Id));
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void The_explicit_example_validates_and_is_written_as_RoadGen_writes_it()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "project.godot"))) dir = dir.Parent;
        Assert.NotNull(dir);
        string text = File.ReadAllText(Path.Combine(dir!.FullName, "tools/RoadGen/Design/examples/explicit-sections.json")).ReplaceLineEndings("\n");
        var design = DesignJson.Read(text);
        Assert.Equal(DesignJson.Write(design) + "\n", text);
        Assert.DoesNotContain(DesignValidator.Validate(design), e => e.Severity == DesignSeverity.Error);
    }

    [Fact]
    public void Without_a_profile_the_overlay_has_no_profile_column()
    {
        var plain = DesignCompiler.Compile(Small(null));
        Assert.Contains("osm_overlay v4", plain.Region.OsmOverlay);
        Assert.DoesNotContain("profile", plain.Region.OsmOverlay);
        var shaped = DesignCompiler.Compile(Small(TwoLane()));
        Assert.Contains("osm_overlay v7", shaped.Region.OsmOverlay);
        Assert.Contains("walk:200|car:300:-|car:325:+|bike:150:+|walk:200", shaped.Region.OsmOverlay);
    }

    [Fact]
    public void A_section_text_round_trips()
    {
        var x = DesignProfiles.ToSection([S("sidewalk", 2.5), S("parking", 2), S("lane", 3, "backward", "left", "through"), S("median", 1.5),
            S("tram", 6), S("lane", 3.25, "forward", "right"), S("bikeLane", 1.5), S("verge", 0.75), S("sidewalk", 2)]);
        var back = ExplicitSection.Parse(x.Text)!;
        Assert.Equal(x, back);
        Assert.Equal(17.25f, x.CarriagewayWidth, 3);
        Assert.Equal(SignalMoves.Left | SignalMoves.Through, x.Strips[2].Moves);
        Assert.Equal(1, x.Strips[6].Travel);   // a bike lane right of the middle goes with the drawing
    }

    [Fact]
    public void The_validator_names_a_bad_strip_by_its_path()
    {
        var design = Small([S("sidewalk", 1.2), S("lane", 2.5, "backward"), S("sidewalk", 2), S("lane", 3, "forward"), S("lane", 3, "backward"), S("sidewalk", 2)]);
        design.Roads[1].Profile = TwoLane();
        design.Roads[1].OneWay = "yes";
        var errors = DesignValidator.Validate(design).Where(e => e.Severity == DesignSeverity.Error).ToList();
        string all = string.Join("\n", errors);
        Assert.Contains(errors, e => e.Id == "W" && e.Path == "roads[W].profile[0].width");
        Assert.Contains(errors, e => e.Path == "roads[W].profile[1].width" && e.Message.Contains("2.75"));
        Assert.True(errors.Any(e => e.Path == "roads[W].profile[2].kind"), all);   // a sidewalk between the kerbs
        Assert.True(errors.Any(e => e.Path == "roads[W].profile[3].travel"), all);   // a lane going forward left of one going back
        Assert.True(errors.Any(e => e.Path == "roads[E].oneWay"), all);   // one-way, but a lane goes backward
    }

    [Fact]
    public void A_stretchs_counts_must_agree_with_its_profile()
    {
        var design = Small(null);
        design.Roads[0].Stretches = [new DesignStretch { From = 0, To = 200, LanesForward = 2, Profile = TwoLane() }];
        var errors = DesignValidator.Validate(design).Where(e => e.Severity == DesignSeverity.Error).ToList();
        Assert.Contains(errors, e => e.Path == "roads[W].stretches[0].lanesForward");
    }

    [Fact]
    public void An_explicit_street_is_built_as_its_strips()
    {
        var design = Small(TwoLane());
        Assert.DoesNotContain(DesignValidator.Validate(design), e => e.Severity == DesignSeverity.Error);
        var build = DesignBuild.Run(design);
        var tile = Assert.Single(build.RoadTiles);
        // the explicit streets outside the junction's transitions: one section each, the strips exactly as given
        var streets = tile.Transitions.Where(t => t.Stations.Length == 2 && t.Strips.Count == 5 && t.Strips.Any(s => s.Kind == StripKind.BikeLane)).ToList();
        Assert.Equal(2, streets.Count);
        foreach (var t in streets)
        {
            Assert.Equal([StripKind.Sidewalk, StripKind.CarLane, StripKind.CarLane, StripKind.BikeLane, StripKind.Sidewalk], t.Strips.Select(s => s.Kind));
            Assert.Equal([2f, 3f, 3.25f, 1.5f, 2f], t.Strips.Select(s => s.Widths[0]));
            Assert.True(t.Segment.Attributes.Has(RoadAttrFlags.InTransition));
            Assert.Equal(7.75f, t.Segment.Width, 2);
            var (left, right) = t.CarriagewayAt(10);
            Assert.Equal(7.75f, right - left, 2);
            Assert.True(Math.Abs(left + right) < 0.011f, $"kerbs at {left}, {right}");
        }
        // and its lines: a centre line and the bike lane's yellow dashes along each, no rule's
        Assert.Equal(4, tile.Paint.Count(p => p.Transition is { } t && streets.Contains(t)));
    }
}
