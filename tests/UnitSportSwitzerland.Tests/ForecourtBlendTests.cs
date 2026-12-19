using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// A town street's forecourt (#2388): on a hillside the ground beside a town street stays within a pavement's fall of it for
/// <see cref="TerrainMeshBuilder.ForecourtM"/>, where the 1:1 cut let it rise against the facades; a country lane keeps its cut,
/// and ground below the street is not raised.
/// </summary>
public class ForecourtBlendTests
{
    private const int N = ChunkFormat.GridSize;

    /// <summary>A 5 m minor street along x at z 500, height 100, on ground rising 0.8 m a metre northward (toward -z).</summary>
    private static (float[] Map, float Edge) Hillside(bool town)
    {
        var seg = new RoadSegment
        {
            Class = RoadClass.Minor, Surface = RoadSurface.Paved, Width = 5f, Points = [100, 100, 500, 900, 100, 500],
            Attributes = new RoadAttributes(WidthCm: 500, Flags: town ? RoadAttrFlags.Urban : RoadAttrFlags.None),
        };
        var map = new float[N * N];
        for (int r = 0; r < N; r++)
            for (int c = 0; c < N; c++)
                map[r * N + c] = 100f + 0.8f * (500 - r);
        var blend = TerrainMeshBuilder.ComputeRoadBlend(new RoadTile { Segments = [seg] });
        TerrainMeshBuilder.ApplyRoadBlend(map, blend, 0);
        return (map, (float)RoadEmbankment.EdgeOffset(seg, right: false));
    }

    [Fact]
    public void A_town_streets_uphill_side_stays_level_to_its_facades()
    {
        var (map, edge) = Hillside(town: true);
        int at = 500 - (int)Math.Ceiling(edge + 2);   // 2-3 m past the uphill edge
        Assert.InRange(map[at * N + 500], 100f, 100f + (float)(TerrainMeshBuilder.ForecourtRise * TerrainMeshBuilder.ForecourtM) + 0.05f);
        // downhill (below the street) untouched beyond the fill's reach: the forecourt only lowers
        Assert.True(map[(500 + 12) * N + 500] <= 100f);
        // the cut meets the hillside further out: far up it, the raw ground
        Assert.Equal(100f + 0.8f * 20, map[(500 - 20) * N + 500], 2);
    }

    [Fact]
    public void A_country_lane_keeps_its_cut()
    {
        var (map, edge) = Hillside(town: false);
        int at = 500 - (int)Math.Ceiling(edge + 2);
        Assert.True(map[at * N + 500] > 101f, $"{map[at * N + 500]}");
    }
}
