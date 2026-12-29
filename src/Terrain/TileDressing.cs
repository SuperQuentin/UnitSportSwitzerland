using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Village;
using UnitSport.Terrain.Vineyard;

namespace UnitSport.Terrain;

/// <summary>
/// What a tile's own data dresses it with (#2676): the village dressing (#2267, <see cref="VillageBuilder"/>) and the vineyards
/// (#2530, <see cref="VineyardBuilder"/>), planned, collided and drawn the same way by both ground pipelines: the flat world's
/// chunk build (<c>ChunkManager.StartBuild</c>) and an earth leaf's stand-in (<c>LeafStand.Make</c>, drawn by
/// <c>EarthWorld.Furnish</c>). The plan is a pure function of the tile's buildings, doors, roads, grid and land cover, so every
/// peer, the server with its bots included, lays and collides the same pieces.
/// </summary>
public sealed class TileDressing
{
    private readonly VillageBuilder.Dressing? _village;
    private readonly VineyardBuilder.Dressing? _vines;
    private readonly ChunkGrid _grid;
    private readonly RoadTile? _roads;

    private TileDressing(VillageBuilder.Dressing? village, VineyardBuilder.Dressing? vines, ChunkGrid grid, RoadTile? roads) =>
        (_village, _vines, _grid, _roads) = (village, vines, grid, roads);

    /// <summary>The village's pieces, for the people who stay by them (S32, #2571); null with none.</summary>
    public IReadOnlyList<DressItem>? VillageItems => _village?.Items;

    /// <summary>The planned vineyards; null with none.</summary>
    public VineyardLayout? Vineyards => _vines?.Layout;

    /// <summary>
    /// Whether <see cref="Plan"/> could find anything: buildings with their doors, or a vineyard in the cover. A cheap test, so a
    /// caller need not read the roads of a tile with neither.
    /// </summary>
    public static bool Any(BuildingTile? buildings, IReadOnlyList<DoorSpot>? doors, byte[]? cover) =>
        buildings != null && doors != null || VineyardBuilder.HasVineyard(cover);

    /// <summary>A tile's dressing, or null with none. Any thread.</summary>
    /// <param name="doors">The doors that are there (<c>DoorWarden.Openable</c>); null: no village.</param>
    /// <param name="cover">The land cover on the grid's own points; null: no vineyard.</param>
    /// <param name="drawn">Whether it will be drawn: a server plans the terrace walls it collides, not the vine rows.</param>
    /// <param name="ground">The cover as it is walked on, for a tile with an estate (<see cref="VillagePlan.HasEstate"/>, #3145).</param>
    public static TileDressing? Plan(TileId id, ChunkGrid grid, BuildingTile? buildings, RoadTile? roads, IReadOnlyList<DoorSpot>? doors,
        byte[]? cover, bool drawn, byte[]? ground = null)
    {
        var village = VillageBuilder.For(id, buildings, roads, grid, doors, ground);
        var vines = VineyardBuilder.For(id, grid, cover, roads, buildings, drawn);
        return village == null && vines == null ? null : new TileDressing(village, vines, grid, roads);
    }

    /// <summary>What stops a body: the village's solid pieces and the terrace walls, in the tile's frame. They stand with the
    /// ground (a tile's site faces), never let through at an open door.</summary>
    public Vector3[] Faces()
    {
        var village = _village != null ? VillageBuilder.Faces(_village) : [];
        var walls = _vines != null ? VineyardBuilder.Faces(_vines) : [];
        return village.Length == 0 ? walls : walls.Length == 0 ? village : [.. village, .. walls];
    }

    /// <summary>The dressing's meshes, made on a worker; <paramref name="check"/> runs before each Godot object is made
    /// (<c>tile-worker-create-godot-object</c>) and throws when the world is closing.</summary>
    /// <param name="surface">The drawn ground where it is not the grid's own mesh (<see cref="VillageBuilder.Meshes"/>).</param>
    public Meshes Draw(Material prop, Action check, Func<float, float, float>? surface = null)
    {
        ArrayMesh?[] Made(PierMeshBuilder.MeshData?[] cells, RealGeo?[]? own = null)
        {
            check();
            return cells.Select((c, i) =>
            {
                var mesh = c is { } d ? ChunkNode.ToPropMesh(d, prop) : null;
                return own?[i] is { } r ? r.Onto(mesh) : mesh;
            }).ToArray();
        }
        // the realistic styles' stone, hedges and trees (#2885)
        bool real = Styles.RealPlants.On;
        var meshes = new Meshes();
        if (_village != null)
        {
            var own = real ? new RealGeo?[VillageBuilder.Cells * VillageBuilder.Cells] : null;
            meshes.Village = Made(VillageBuilder.Meshes(_village, _roads, _grid, surface, own), own);
            if (real)
                foreach (var it in _village.Items)
                    if (VillagePieces.RealTree(it) is { } tree) (meshes.Trees ??= []).Add(tree);
        }
        if (_vines != null)
        {
            var own = real ? new RealGeo?[VineyardBuilder.Cells * VineyardBuilder.Cells] : null;
            var drawn = VineyardBuilder.Meshes(_vines, own);
            meshes.Walls = Made(drawn.WallCells, own);
            if (drawn.StoneCells != null) meshes.Stones = Made(drawn.StoneCells);
            meshes.Rows = drawn.Vines;
        }
        return meshes;
    }

    /// <summary>A tile's dressing ready to stand on its node.</summary>
    public sealed class Meshes : IDisposable
    {
        internal ArrayMesh?[]? Village, Walls, Stones;
        internal VineyardBuilder.VineCell?[]? Rows;

        /// <summary>The garden trees a realistic style draws among the tile's own (#2885); null in the others, whose pieces they are.</summary>
        public List<TreeInstance>? Trees;

        /// <summary>Onto a tile's node (main thread), in place of what it had.</summary>
        public void Commit(ChunkNode node, Material? prop)
        {
            node.SetVillage(Village);
            node.SetVineyard(Walls, Stones, Rows, prop);
        }

        /// <summary>Never committed: the meshes freed (under the caller's <c>RenderGate</c>).</summary>
        public void Dispose()
        {
            foreach (var cells in (ArrayMesh?[]?[])[Village, Walls, Stones])
                if (cells != null)
                    foreach (var cell in cells) cell?.Dispose();
        }
    }
}
