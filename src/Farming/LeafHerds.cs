using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;

namespace UnitSport.Farming;

/// <summary>
/// The herds of an earth leaf (#3279), planned from the very leaf they stand on: its own pastures and meadows, clear of its own
/// roads, buildings and paving (<see cref="HerdGround"/>). A Swiss leaf built without the farm layer takes its open country
/// instead (<see cref="HerdPlan.FromLand"/>); any other country's leaf without fields has none. Before, they came from
/// the LV95 tile over the place, which outside Switzerland is generated countryside: cows stood in London's junctions.
/// </summary>
public static class LeafHerds
{
    /// <summary>The leaf's herds, their places in LV95 notation (what <see cref="Herds"/> keeps, moves and sends by). Worker thread.</summary>
    public static List<Herd> For(CubeLeafContent leaf, LeafStand stand)
    {
        var id = stand.Id;
        var t = LeafFrames.Swiss.TransformOf(leaf.Key);
        bool On(float x, float z)
        {
            var (i, j) = t.LocalToLatticeGuess(x - LeafStandIn.Offset, z - LeafStandIn.Offset);
            return i >= 0 && j >= 0 && i <= t.Cells && j <= t.Cells;
        }
        bool fields = leaf.Fields is { Count: > 0 };
        if (!fields && !StreetLightPlan.Swiss(leaf.Profile)) return [];
        int side = leaf.Heights is { } h ? (1 << h.Bits) + 1 : 0;
        var cover = (stand.Cover ?? leaf.Cover) is { } c && side > 0 ? LeafStandIn.Cover(c, t, side) : null;
        List<Herd> herds;
        if (fields)
        {
            // cells off the leaf are the next leaf's, which holds the whole field too
            var tile = FieldTile.Build(id, HerdGround.OnStandIn(leaf.Fields!, (float)LeafStandIn.Offset), (x, z) => !On((float)x, (float)z));
            herds = HerdPlan.For(tile, new HerdGround(stand.Roads, stand.Buildings, cover, On));
        }
        else if (cover == null) return [];
        else herds = HerdPlan.FromLand(id, cover, stand.Buildings, stand.Roads, stand.Grid,
            new HerdGround(stand.Roads, stand.Buildings, cover, On, countryOnly: true), On);
        return herds.ConvertAll(InLv95);
    }

    /// <summary>
    /// A herd named in its leaf's stand-in tile with its anchor and spots in LV95, each spot by its own place: far from
    /// Switzerland the grid is turned and stretched against the leaf's axes.
    /// </summary>
    private static Herd InLv95(Herd plan)
    {
        var at = GlobalPos.OfTileEn(plan.Tile, plan.E, plan.N, 0).Lv95;
        var spots = new Vector2[plan.Spots.Length];
        for (int i = 0; i < spots.Length; i++)
        {
            var s = GlobalPos.OfTileEn(plan.Tile, plan.E + plan.Spots[i].X, plan.N + plan.Spots[i].Y, 0).Lv95;
            spots[i] = new Vector2((float)(s.E - at.E), (float)(s.N - at.N));
        }
        return plan with { E = at.E, N = at.N, Spots = spots };
    }
}
