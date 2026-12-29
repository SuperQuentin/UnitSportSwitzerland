using Godot;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;

namespace UnitSport.Terrain;

public sealed partial class CachingChunkSource
{
    // The game's half of the #2271 floor lift (see LoadBuildingsAsync); the unit tests compile CachingChunkSource without it.
    static partial void LiftsFloors(ref bool on) => on = !FloorLift.Off;

    /// <summary>
    /// Each tile's lifts, one float a building, kept for the session: the lift reads the tile's full grid and its road blend,
    /// too much to redo each time the budget evicts a building tile and something asks for it again (#2271). Checked
    /// against the tile's building count and bases, so a tile whose buildings changed (real ones over generated) lifts anew.
    /// </summary>
    private readonly Dictionary<TileId, (double Print, float[] Lifts)> _lifts = new();

    /// <summary>Tiles' lifts kept at most; past it the table starts over (a float a building: ~2 MB of lifts).</summary>
    private const int MaxLiftTiles = 4096;

    private static double Print(BuildingTile tile)
    {
        double p = tile.Buildings.Count;
        foreach (var b in tile.Buildings) p = p * 1.000001 + b.MinY + 0.5 * b.MaxY;
        return p;
    }

    // a generated tile's houses are the generator's own kinds: no town block to re-read
    partial void ReadTownBlocks(TileId id, BuildingTile tile, AddressTile? addresses)
    {
        if (_inner is FallbackChunkSource fill && fill.Covers(id)) return;
        int read = TownBlocks.Apply(tile, addresses);
        // the rows of houses (#2711), for the doors (#2715); a leaf's stand-in has read its own already
        if (!LeafStandIn.IsStandIn(id)) HouseRows.Read(tile, addresses);
        // once per tile load, the same on every peer (#2712: tools/townblocknetcheck.sh compares server and client)
        if (addresses != null || read > 0) GD.Print($"[townblocks] {id}: {read} read, {addresses?.Entrances.Length ?? -1} entrances");
        // and where its estate blocks' stairwells have their doors (#3145: tools/estatedoornetcheck.sh)
        int estates = 0;
        uint print = 2166136261;
        for (int i = 0; i < tile.Buildings.Count; i++)
        {
            if (tile.Buildings[i].EntrancePoints.Length == 0) continue;
            estates++;
            foreach (char c in $"{i}:{EstateRule.EntrancePrint(tile.Buildings[i])};") print = (print ^ c) * 16777619;
        }
        if (estates > 0) GD.Print($"[estates] {id}: {estates} blocks, {print:x8}");
    }

    // a big works by an apron is a terminal or a hangar (#3036): a real tile's own cover tells; a leaf's stand-in has read its own,
    // a generated tile has no airport
    partial void WantsAirfieldCover(TileId id, BuildingTile tile, ref bool wanted) =>
        wanted = !(_inner is FallbackChunkSource fill && fill.Covers(id)) && !LeafStandIn.IsStandIn(id) && TownWorks.WantsCover(tile);

    // the tile's register entrances, a few kilobytes: for a tile with a minor record to read (#2672), and for the rows of houses its
    // shop fronts stop at (#2715). Every peer reads the same file (a client the server's), so kinds, storeys and doors agree
    partial void WantsEntrances(BuildingTile tile, ref bool want) =>
        want = TownBlocks.WantsEntrances(tile) || !HouseRows.Off && tile.Buildings.Count > 0;

    partial void KnownLifts(TileId id, BuildingTile tile, ref bool known)
    {
        // a generated tile is not lifted: its roads are staged from its neighbours' buildings, read through this cache, so
        // lifting it (which reads its roads) lifted its neighbours, which read theirs: full grids and staged roads built
        // outward across the generated world, a check past 6.4 GB from 3.3 (#2271). Its houses stand 0.8 m under their
        // lowest corner, not under a median, as before the lift
        if (_inner is FallbackChunkSource fill && fill.Covers(id)) { known = true; return; }
        (double Print, float[] Lifts) kept;
        lock (_lifts)
            if (!_lifts.TryGetValue(id, out kept)) return;
        if (kept.Lifts.Length != tile.Buildings.Count || kept.Print != Print(tile)) return;
        for (int i = 0; i < kept.Lifts.Length; i++) tile.Buildings[i].FloorLift = kept.Lifts[i];
        known = true;
    }

    partial void LiftFloors(TileId id, BuildingTile tile, ChunkGrid? grid, RoadTile? roads)
    {
        FloorLift.Apply(tile, grid, roads);
        // a coarse or missing grid lifts nothing: not kept, so the full grid's lift comes when it can
        if (grid == null || grid.Stride != 1) return;
        var lifts = new float[tile.Buildings.Count];
        for (int i = 0; i < lifts.Length; i++) lifts[i] = tile.Buildings[i].FloorLift;
        lock (_lifts)
        {
            if (_lifts.Count >= MaxLiftTiles) _lifts.Clear();
            _lifts[id] = (Print(tile), lifts);
        }
    }

    partial void ForgetLifts() { lock (_lifts) _lifts.Clear(); }
}
