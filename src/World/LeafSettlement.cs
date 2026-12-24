using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// (#2709) A leaf's settlement classes and building footprints for the walkers on the earth world: what
/// <c>Traffic.PlacesAround</c> reads per LV95 tile on the flat world, here from the leaf's own buildings (the entry its roads
/// came from), so the class at a point is the same whatever other leaves happen to be loaded. Points in the leaf's anchor
/// frame (x east, z south, metres). The classification is the leaf's stand-in tile's map (<see cref="SettlementMap.For"/>, agreed with
/// S3's #2697), the anchor at <see cref="StandInOffset"/> east and south of the tile's corner. Plain C#: tier 0 checks it.
/// </summary>
public sealed class LeafSettlement
{
    /// <summary>Where the anchor lies in the stand-in tile, m east and south of its north-west corner (<c>LeafStandIn.Offset</c>).</summary>
    public const float StandInOffset = 500f;

    private readonly SettlementMap _map;
    private readonly BuildingFootprints? _footprints;

    private LeafSettlement(SettlementMap map, BuildingFootprints? footprints) => (_map, _footprints) = (map, footprints);

    /// <summary>A leaf with no buildings: open country, nothing solid.</summary>
    public static readonly LeafSettlement Open = new(SettlementMap.Uniform(default, SettlementClass.OpenCountry), null);

    /// <summary>
    /// The classes and footprints of a leaf's stand-in tile (<c>LeafStandIn.Buildings</c>: its buildings shifted by
    /// <see cref="StandInOffset"/>), by the map call every reader of a tile uses (<see cref="SettlementMap.For"/>; S3's #2697
    /// makes the stand-in carry the leaf's outline and lift, and the leaf build's own class grid, through the same call).
    /// Null or no buildings: <see cref="Open"/>.
    /// </summary>
    public static LeafSettlement Of(BuildingTile? standIn) =>
        standIn is not { Buildings.Count: > 0 } ? Open : new LeafSettlement(SettlementMap.For(standIn, standIn.Id), BuildingFootprints.Of(standIn));

    /// <summary>The class at a point of the leaf's anchor frame.</summary>
    public SettlementClass At(double x, double z) => _map.At((float)(x + StandInOffset), (float)(z + StandInOffset));

    /// <summary>Whether a point of the leaf's anchor frame lies in a building's footprint.</summary>
    public bool Solid(double x, double z) => _footprints != null && _footprints.Covers((float)(x + StandInOffset), (float)(z + StandInOffset));
}
