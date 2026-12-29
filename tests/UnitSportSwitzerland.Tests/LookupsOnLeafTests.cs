using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;
using Xunit;

namespace UnitSport.Tests;

/// <summary>#3269: the castles and the IKEA stores, listed by LV95 points, are found on the Earth's leaves as on the flat tiles.</summary>
public class LookupsOnLeafTests
{
    private static Building Solid(double x, double z, float half, float height)
    {
        float x0 = (float)x - half, x1 = (float)x + half, z0 = (float)z - half, z1 = (float)z + half, top = 400 + height;
        return new Building { Kind = BuildingKind.Commercial, Egid = 1, MinY = 400, MaxY = top, Triangles = [x0, top, z0, x1, top, z0, x0, top, z1, x1, top, z0, x1, top, z1, x0, top, z1] };
    }

    private static BuildingTile Tile(TileId id, Building b) => new() { Id = id, Profile = RulesProfileId.Switzerland, Buildings = [b] };

    /// <summary>The leaf's stand-in holding a place, and the place in it, worked out through the Earth here on its own.</summary>
    private static (TileId Id, double X, double Z) OnLeaf(double e, double n)
    {
        var at = GlobalPos.FromEcef(SwissGeodesy.ToEcef(e, n, 0));
        var id = LeafStandIn.Id(CubeKey.FromEcef(at.Ecef, LeafFrames.LeafLevel));
        var (x, _, z) = at.InTile(id);
        return (id, x, z);
    }

    [Fact]
    public void Every_castle_is_found_on_its_leaf()
    {
        for (int c = 0; c < Castles.List.Length; c++)
        {
            var (id, x, z) = OnLeaf(Castles.List[c].Points[0], Castles.List[c].Points[1]);
            Assert.True(LeafStandIn.IsStandIn(id));
            Assert.True(Castles.Match(Tile(id, Solid(x, z, 5, 12))) is [>= 0], Castles.List[c].Name);
        }
    }

    [Fact]
    public void Every_store_is_found_on_its_leaf_and_not_a_kilometre_off()
    {
        foreach (var l in Landmarks.All)
        {
            var (id, x, z) = OnLeaf(l.E, l.N);
            Assert.Contains(l, Landmarks.Near(id));
            var at = Landmarks.LocalPoint(id, l);
            Assert.Equal(x, at.X, 1);
            Assert.Equal(z, at.Y, 1);
            Assert.True(BuildingTypes.Detect(Tile(id, Solid(x, z, 60, 14))).TypeOf(0) == BuildingType.Ikea, l.Name);
            Assert.False(BuildingTypes.Detect(Tile(id, Solid(x + 1000, z, 60, 14))).TypeOf(0) == BuildingType.Ikea, l.Name);
        }
    }

    [Fact]
    public void An_lv95_tile_keeps_its_own_arithmetic()
    {
        var id = new TileId(2499, 1118);
        Assert.Equal(id.Local(2499123.4, 1118567.8), GlobalPos.Lv95In(id, 2499123.4, 1118567.8));
    }
}
