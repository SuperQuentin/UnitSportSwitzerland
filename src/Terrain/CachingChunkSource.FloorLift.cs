using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

public sealed partial class CachingChunkSource
{
    // The game's half of the #2271 floor lift (see LoadBuildingsAsync); the unit tests compile CachingChunkSource without it.
    static partial void LiftsFloors(ref bool on) => on = !FloorLift.Off;
    static partial void LiftFloors(BuildingTile tile, ChunkGrid? grid, RoadTile? roads) => FloorLift.Apply(tile, grid, roads);
}
