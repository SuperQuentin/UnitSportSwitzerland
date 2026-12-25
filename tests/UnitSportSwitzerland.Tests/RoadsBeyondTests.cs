using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>#2707: a junction near a tile's edge sees the streets that start in the next tile, on LV95 tiles and on leaves.</summary>
public class RoadsBeyondTests
{
    private static RoadSegment Seg(float x0, float z0, float x1, float z1, sbyte oneWay = 0) => new()
    {
        Class = RoadClass.Minor, Width = 5f, Points = [x0, 0, z0, x1, 0, z1],
        Attributes = new RoadAttributes(Flags: RoadAttrFlags.Urban, OneWay: oneWay),
    };

    /// <summary>A 6 m junction about (x, z) with two streets of the tile: a one-way running in from the west, a two-way to the south.</summary>
    private static RoadTile Corner(float x, float z) => new()
    {
        Segments = [Seg(x - 60, z, x - 3, z, +1), Seg(x, z + 3, x, z + 60)],
        Junctions = [new RoadJunction { Vertices = [x - 3, 0, z - 3, x + 3, 0, z - 3, x + 3, 0, z + 3, x - 3, 0, z + 3], Indices = [0, 1, 2, 0, 2, 3] }],
    };

    [Fact]
    public void A_one_way_street_going_on_in_the_next_tile_gets_no_no_entry()
    {
        var id = new TileId(2507, 1128);
        var roads = Corner(996, 500);
        Assert.Contains(StreetSignPlan.OneWays(roads), s => s.Kind == StreetSignKind.NoEntry);   // the tile alone: the street seems to end
        var next = Assert.Single(RoadsBeyond.Tiles(id, roads, StreetSignPlan.MouthReach));
        Assert.Equal(id.Neighbour(1, 0), next);
        // the neighbour's records start at its west edge
        var beyond = RoadsBeyond.Into(id, roads, next, new RoadTile { Segments = [Seg(0, 500, 60, 500, +1)] });
        Assert.Equal(1000f, beyond[0].Segment.Points[0], 3);
        var signs = StreetSignPlan.OneWays(roads, beyond);
        Assert.DoesNotContain(signs, s => s.Kind == StreetSignKind.NoEntry);
        var way = Assert.Single(signs, s => s.Kind == StreetSignKind.OneWay);
        Assert.True(way.Foot.X > 1000f && way.Foot.Z > 500f, "on the right of the drivers going east");
        Assert.True(way.Facing.X < -0.9f);
    }

    [Fact]
    public void The_same_on_leaves_whose_frames_differ()
    {
        var leaf = CubeKey.FromLatLon(46.3, 6.24, LeafTileName.Level);
        var id = LeafStandIn.Id(leaf);
        // the leaf's east edge in its stand-in tile, from the leaf's own ground up
        float x = 500;
        while (CubeKey.FromEcef(leaf.Anchor.ToEcef(x - 500, 0, 0), LeafTileName.Level) == leaf) x += 0.25f;
        var roads = Corner(x - 4, 500);
        var next = Assert.Single(RoadsBeyond.Tiles(id, roads, StreetSignPlan.MouthReach));
        Assert.True(LeafTileName.TryLeaf(next, out var other) && leaf.Neighbours().Contains(other));
        // the street as the neighbour holds it, in its own anchor frame
        float[] Theirs(float px)
        {
            var (nx, ny, nz) = other.Anchor.ToLocal(leaf.Anchor.ToEcef(px - 500, 0, 0));
            return [(float)nx, (float)ny, (float)nz];
        }
        var street = new RoadSegment
        {
            Class = RoadClass.Minor, Width = 5f, Points = [.. Theirs(x), .. Theirs(x + 60)],
            Attributes = new RoadAttributes(Flags: RoadAttrFlags.Urban, OneWay: 1),
        };
        var beyond = RoadsBeyond.Into(id, roads, next, new RoadTile { Segments = [street] });
        Assert.Equal(x, beyond[0].Segment.Points[0], 2);
        Assert.Equal(500f, beyond[0].Segment.Points[2], 2);
        Assert.DoesNotContain(StreetSignPlan.OneWays(roads, beyond), s => s.Kind == StreetSignKind.NoEntry);
    }

    [Fact]
    public void The_rest_of_a_street_cut_at_the_edge_is_no_arm_of_its_own()
    {
        // the junction's own east arm is cut a metre on; the neighbour holds the rest from there
        var roads = Corner(996, 500);
        roads.Segments.Add(Seg(999, 500, 1000, 500));
        StreetSignPlan.BeyondStreet[] beyond = [new(Seg(1000, 500, 1060, 500))];
        Assert.Equal(StreetSignPlan.Junctions(roads, _ => true)[0].Arms.Count, StreetSignPlan.Junctions(roads, _ => true, beyond)[0].Arms.Count);
    }

    [Fact]
    public void A_one_way_street_cut_just_past_the_junction_gets_its_one_way_sign_only()
    {
        // both ends of the 2 m piece lie within the junction's reach: its outer end is no arm coming back
        var roads = new RoadTile
        {
            Segments = [Seg(940, 500, 993, 500), Seg(996, 503, 996, 560), Seg(998, 500, 1000, 500, +1)],
            Junctions = Corner(996, 500).Junctions,
        };
        Assert.Equal(StreetSignKind.OneWay, Assert.Single(StreetSignPlan.OneWays(roads)).Kind);
    }

    [Fact]
    public void Two_junctions_side_by_side_across_an_edge_post_one_sign_at_the_mouth_they_share()
    {
        var id = new TileId(2507, 1128);
        var next = id.Neighbour(1, 0);
        // the one-way street is the neighbour's, and starts within reach of both junctions
        var mine = new RoadTile { Segments = [Seg(940, 500, 993, 500), Seg(996, 503, 996, 560)], Junctions = Corner(996, 500).Junctions };
        var theirs = new RoadTile
        {
            Segments = [Seg(1, 497, 1, 440, +1), Seg(7, 500, 60, 500)],
            Junctions = Corner(4, 500).Junctions,
        };
        var here = StreetSignPlan.OneWays(mine, RoadsBeyond.Into(id, mine, next, theirs));
        var there = StreetSignPlan.OneWays(theirs, RoadsBeyond.Into(next, theirs, id, mine));
        Assert.Empty(here);
        Assert.Equal(StreetSignKind.OneWay, Assert.Single(there).Kind);
        // it still counts as an arm here: alone, the junction has two
        Assert.Equal(3, StreetSignPlan.Junctions(mine, _ => true, RoadsBeyond.Into(id, mine, next, theirs))[0].Arms.Count);
    }

    [Fact]
    public void A_junction_well_inside_asks_for_no_neighbour() =>
        Assert.Empty(RoadsBeyond.Tiles(new TileId(2507, 1128), Corner(500, 500), StreetSignPlan.MouthReach));

    [Fact]
    public void A_node_past_the_edge_is_the_neighbours()
    {
        // two of the neighbour's streets meet where the zone changes: not this tile's joint
        StreetSignPlan.BeyondStreet[] beyond = [new(Seg(1010, 100, 1050, 100)), new(Seg(1050, 100, 1090, 100))];
        var roads = Corner(996, 500);
        Assert.Equal(StreetSignPlan.Joints(roads).Count, StreetSignPlan.Joints(roads, beyond).Count);
    }
}
