using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>What keeps grass off the ground (src/Terrain/GroundMask.cs).</summary>
public class GroundMaskTests
{
    [Fact]
    public void A_slopes_snow_is_covered_but_not_its_edge()
    {
        // a run from 100 to 130 m east, between 200 and 260 m south of the tile's north edge
        var slot = new byte[PisteFormat.Size * PisteFormat.Size];
        var aux = new ushort[slot.Length];
        for (int row = 200; row <= 260; row++)
            for (int col = 100; col <= 130; col++)
            {
                int inside = System.Math.Min(System.Math.Min(row - 200, 260 - row), System.Math.Min(col - 100, 130 - col));
                slot[row * PisteFormat.Size + col] = 1;
                aux[row * PisteFormat.Size + col] = PisteFormat.PackAux(System.Math.Min(1, inside / PisteFormat.EdgeRampM), 0);
            }
        var mask = GroundMask.Of(null, null, new PisteTile(new TileId(2652, 1140), [], slot, aux));

        Assert.True(mask.Covers(new Vector3(115, 0, 230)));
        Assert.True(mask.Covers(new Vector3(101.2f, 0, 230)));
        Assert.False(mask.Covers(new Vector3(100.2f, 0, 230)));   // at its very edge blades stand
        Assert.False(mask.Covers(new Vector3(90, 0, 230)));
        Assert.False(mask.Covers(new Vector3(230, 0, 115)));      // east and south are not swapped
        Assert.False(mask.Covers(new Vector3(999.9f, 0, 999.9f)));
    }
}
