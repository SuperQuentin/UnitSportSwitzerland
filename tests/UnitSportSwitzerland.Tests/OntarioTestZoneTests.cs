using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;
using UnitSport.Tools.RoadGen.TestRegion;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The signal test region's Ontario zone (#2482): its tiles under Ontario's rules, the Swiss ones under Switzerland's, and the
/// profile a non-Swiss LV95 tile carries in its bytes (<see cref="RoadCodec.TagProfile"/>). No build: the region's built tiles are
/// <see cref="SignalTestRegionTests"/>'.
/// </summary>
public class OntarioTestZoneTests
{
    [Fact]
    public void The_zones_tiles_get_Ontarios_rules_and_every_other_tile_Switzerlands()
    {
        var rules = SignalTestRegion.Compiled().Rules;
        Assert.NotNull(rules);
        int ontario = 0;
        foreach (var id in SignalTestRegion.Tiles())
        {
            var want = SignalTestRegion.IsOntarioTile(id.E, id.N) ? RulesProfileId.Ontario : RulesProfileId.Switzerland;
            Assert.Equal(want, rules!(id));
            if (want == RulesProfileId.Ontario) ontario++;
        }
        Assert.Equal(30, ontario);
        // the junction rows and the canton row stay Swiss
        foreach (var j in SignalTestRegion.Junctions.Where(j => !j.Name.StartsWith(SignalTestRegion.OntarioPrefix)))
            Assert.Equal(RulesProfileId.Switzerland, rules!(TileId.FromLv95(j.E, j.N)));
    }

    [Fact]
    public void The_zone_is_a_rewrite_block_of_its_own()
    {
        // blocks are 6 km of the LV95 grid (TileLoop.GroupIntoBlocks): every Ontario tile in one block, no Swiss tile in it
        static (int, int) Block(int e, int n) => ((int)Math.Floor(e / 6.0), (int)Math.Floor(n / 6.0));
        var blocks = SignalTestRegion.OntarioTiles().Select(t => Block(t.E, t.N)).Distinct().ToList();
        Assert.Single(blocks);
        Assert.DoesNotContain(SignalTestRegion.Tiles(), id => !SignalTestRegion.IsOntarioTile(id.E, id.N) && Block(id.E, id.N) == blocks[0]);
    }

    [Fact]
    public void Every_Ontario_junction_lies_in_the_zone_and_every_Swiss_one_outside_it()
    {
        var junctions = SignalTestRegion.Junctions;
        var zone = junctions.Where(j => j.Name.StartsWith(SignalTestRegion.OntarioPrefix)).ToList();
        Assert.Equal(13, zone.Count);   // 9 street junctions (#2516: the two-way left-turn lane), and the 400-series interchange's 4 ramp terminals (#2488)
        Assert.All(junctions, j =>
        {
            var id = TileId.FromLv95(j.E, j.N);
            Assert.Equal(j.Name.StartsWith(SignalTestRegion.OntarioPrefix), SignalTestRegion.IsOntarioTile(id.E, id.N));
        });
        // and every one is a place (Tab finds it)
        var places = SignalTestRegion.Places().Places.Select(p => p.Name).ToHashSet();
        Assert.All(zone, j => Assert.Contains(j.Name, places));
    }

    [Fact]
    public void A_zone_may_set_rules_without_a_canton_and_an_unknown_profile_is_an_error()
    {
        var design = SignalTestRegion.Design();
        Assert.DoesNotContain(DesignValidator.Validate(design), e => e.Path.StartsWith("zones"));
        design.Zones.Add(new DesignZone { TileE = 0, TileN = 0, Rules = "narnia" });
        Assert.Contains(DesignValidator.Validate(design), e => e.Path.EndsWith(".rules"));
    }

    [Theory]
    [InlineData(RulesProfileId.Switzerland)]
    [InlineData(RulesProfileId.Ontario)]
    public void An_LV95_tile_carries_its_profile_only_when_not_Swiss(RulesProfileId profile)
    {
        var tile = new RoadTile { Id = new TileId(2910, 1327), Segments = [], Profile = profile };
        using var ms = new MemoryStream();
        RoadCodec.Encode(tile, ms);
        byte[] bytes = ms.ToArray();
        bool hasSection = System.Text.Encoding.ASCII.GetString(bytes).Contains("RPRF");
        Assert.Equal(profile != RulesProfileId.Switzerland, hasSection);
        ms.Position = 0;
        Assert.Equal(profile, RoadCodec.Decode(ms).Profile);
        // a leaf's body never carries it (its leaf has the profile)
        using var body = new MemoryStream();
        RoadCodec.EncodeBody(tile, body);
        Assert.DoesNotContain("RPRF", System.Text.Encoding.ASCII.GetString(body.ToArray()));
    }
}
