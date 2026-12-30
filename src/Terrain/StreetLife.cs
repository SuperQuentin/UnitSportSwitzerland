using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// What a tile's street gives the people who stay on it (#2318, <c>World.StreetDwellers</c>), in the tile node's frame: the
/// sidewalk clutter (#2297, its benches), the settlement class map (#2252) and the road tile (its stops, how far the carriageway
/// is), and the village dressing (#2267: its benches, the square's fountain and linden, S32 #2571); and the posts its awnings keep off (#3372). Kept on the
/// <see cref="ChunkNode"/> from the build that planned them, so nothing is planned twice.
/// </summary>
public sealed record StreetLife(List<ClutterItem>? Clutter, SettlementMap Map, RoadTile? Roads,
    IReadOnlyList<Village.DressItem>? Village = null, IReadOnlyList<Interiors.StreetPost>? Posts = null);
