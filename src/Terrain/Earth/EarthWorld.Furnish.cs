using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;

namespace UnitSport.Terrain.Earth;

/// <summary>
/// The leaves' furniture (#1510, G2 C1 PR 2): roads, buildings and their doors, building sites, trees and water, made
/// by today's builders on each leaf's stand-in tile (<see cref="LeafStand"/>, the 1 m grid and the records shifted
/// into a tile's frame) and drawn in a <see cref="ChunkNode"/> placed by the leaf's transform and the shift. The doors
/// go into the <see cref="DoorIndex"/> under the stand-in tile's name, and <see cref="TileFurnished"/> carries the node
/// to the systems that dress a tile (signs, terraces, decorations), as the flat world's does.
/// </summary>
public sealed partial class EarthWorld
{
    /// <summary>The flat streamer, out of the tree: its materials, detail and ring policy, and what it keeps in world space.</summary>
    public ChunkManager? Flat { get; set; }

    /// <summary>Set once the node leaves the tree: a worker makes no Godot object after it (<c>tile-worker-create-godot-object</c>).</summary>
    private volatile bool _gone;

    public event Action<GroundTile, ChunkNode, DoorSpot[]>? TileFurnished;
    public event Action<GroundTile, ChunkNode>? TileUnfurnished;

    /// <summary>Leaves furnished (their node built).</summary>
    public int FurnishedCount { get; private set; }

    /// <summary>What a worker made for a leaf's node.</summary>
    private sealed class Furniture
    {
        public required TileId Id;
        public ArrayMesh? Roads;
        public StreetLife? StreetLife;
        public ArrayMesh?[]? RoadCells, PaintCells;
        public SignalBuilder.Lamps? Lamps;
        public RoadSignBuilder.Label[]? SignNames;
        public StopBuilder.Spot[]? StopSpots;
        public ArrayMesh?[]? BuildingCells, Proxies, StreetLightCells, ClutterCells;
        public Vector3[]? OccluderVertices;
        public int[]? OccluderIndices;
        public TileDressing.Meshes? Dressing;
        public ArrayMesh? Sites;
        public (PierMeshBuilder.MeshData? Lit, IReadOnlyList<Stadiums.GateSign>? Signs) Gates;
        public Construction.CraneRig[]? Cranes;
        public ChunkNode.TreeMeshes? Trees;
        public ArrayMesh? Water;
        public DoorSpot[] Doors = [];
        public int RoadCount, BuildingCount, TreeCount;
    }

    /// <summary>A stand-in tile's frame in the world: the leaf's anchor frame, shifted.</summary>
    public Transform3D StandInToWorld(CubeKey leaf) => LeafToWorld(leaf.Anchor) * LeafStand.TileInAnchor;

    /// <summary>A leaf's furniture, on a worker: as the flat world's chunk build makes a near tile's.</summary>
    /// <param name="drawn">The leaf's drawn vertices (anchor frame), which a village's paths are laid on.</param>
    private Furniture? Furnish(LeafStand stand, CubeLeafContent content, int side, float[] drawn, Dictionary<int, float>? pavingLift = null)
    {
        var flat = Flat;
        if (flat == null || _gone) return null;
        var m = flat.FurnishMaterials;
        var detail = flat.Detail;
        bool roadCells = Core.GameSettings.Lean;
        var grid = stand.Grid;
        var f = new Furniture { Id = stand.Id, Doors = stand.Doors ?? [] };
        // patterns from the leaf's place on the Earth, never the world frame's (#1512)
        var pattern = LeafPattern.For(content.Key);

        if (stand.Roads is { } roads && m.Road is { } roadMaterial)
        {
            f.RoadCount = roads.Segments.Count;
            // the street ground's old town from the stand-in tile's buildings (S1's map, #2296)
            if (RoadMeshBuilder.Build(roads, grid, detail, places: SettlementMap.For(stand.Buildings, stand.Id), works: stand.Mouths) is { } roadData)
            {
                // the ground beside its paths, for the realistic styles' overgrown edges (#2732)
                if (content.Cover is { } cells && cells.Length >= side * side)
                    PathBeside.Bake(roadData.Vertices, roadData.Colors, cells, side, LeafFrames.Swiss.TransformOf(content.Key), LeafStand.TileInAnchor.Origin);
                var paint = RoadPaintBuilder.Build(roads);
                if (_gone) return null;
                if (roadCells)
                {
                    f.RoadCells = ChunkNode.ToArrayMeshes(ChunkNode.SplitByCell(roadData), roadMaterial, pattern);
                    if (paint != null) f.PaintCells = ChunkNode.ToArrayMeshes(ChunkNode.SplitByCell(paint), roadMaterial, pattern);
                    using (Core.RenderGate.Hold()) f.Roads = new ArrayMesh();   // #2274
                }
                else
                {
                    f.Roads = ChunkNode.ToArrayMesh(roadData, roadMaterial, pattern: pattern);
                    if (paint != null) f.PaintCells = [ChunkNode.ToArrayMesh(paint, roadMaterial, pattern: pattern)];
                }
                f.Lamps = SignalBuilder.BuildLamps(roads);
                f.SignNames = RoadSignBuilder.Labels(roads);
                if (RoadSignBuilder.GantryLabels(roads) is { } gantry) f.SignNames = [.. f.SignNames ?? [], .. gantry];
                f.StopSpots = StopBuilder.Spots(roads);
            }
        }

        // the street lights (#2252) and the street trees' pits (#2289), planned with the stand-in
        if ((stand.StreetLights is { Count: > 0 } || stand.StreetTrees is { Count: > 0 }) && flat.StreetLightMaterials is { } lm
            && StreetLights.Build(stand.StreetLights ?? [], stand.StreetTrees) is { } lightCells)
        {
            f.StreetLightCells = new ArrayMesh?[lightCells.Lights.Length];
            for (int c = 0; c < f.StreetLightCells.Length; c++)
                f.StreetLightCells[c] = StreetLights.CellMesh(lightCells.Lights[c], lightCells.Pools[c], lm.Lamp, lm.Pool);
        }

        // the sidewalk clutter (#2297), planned with the stand-in
        if (stand.Clutter is { Count: > 0 } clutter && m.Prop is { } clutterProp && flat.Lod.StreetClutterToM > 0
            && StreetClutterPlan.Build(clutter, mesh: true, collision: false).Cells is { } clutterData)
            f.ClutterCells = clutterData.Select(c => c is { } d ? ChunkNode.ToPropMesh(d, clutterProp) : null).ToArray();
        // what the street's stationary people read (#2318)
        if (stand.Buildings is { } standBuildings)
            f.StreetLife = new StreetLife(stand.Clutter, SettlementMap.For(standBuildings, stand.Id), stand.Roads, stand.Dressing?.VillageItems,
                Interiors.StreetPosts.Of(stand.Roads, stand.StreetLights, stand.StreetTrees, content.Trees is { } own ? LeafStandIn.Trees(own) : null, stand.Clutter));

        // the village dressing (#2267) and the vineyards (#2530), planned with the stand-in (#2676)
        if (stand.Dressing is { } dressing && m.Prop is { } dressProp)
        {
            try { f.Dressing = dressing.Draw(dressProp, () => { if (_gone) throw new OperationCanceledException(); }, new LeafSurface(drawn, side).At); }
            catch (OperationCanceledException) { return null; }
        }

        List<Construction.PitCut>? pits = null;
        if (stand.Buildings is { } buildings)
        {
            f.BuildingCount = buildings.Buildings.Count;
            if (stand.Sites.Count > 0 && m.Prop is { } prop
                && Construction.SiteShellBuilder.Build(buildings, stand.Sites, grid, mesh: true, collision: false) is { } shells)
            {
                if (_gone) return null;
                if (shells.Mesh is { } shellData) f.Sites = ChunkNode.ToPropMesh(shellData, prop);
                pits = shells.Pits;
                if (shells.Cranes.Count > 0) f.Cranes = shells.Cranes.Select(c => Construction.CraneRig.Make(c, prop)).ToArray();
            }
            if (m.Building is { } buildingMaterial
                && BuildingMeshBuilder.Build(buildings, f.Doors, detail, grid, 1, stand.Rows) is { } buildingData)
            {
                if (_gone) return null;
                var owners = BuildingOcclusion.OwnersOf(buildings);
                var parts = BuildingOcclusion.SplitByCell(buildingData, owners);
                f.BuildingCells = new ArrayMesh?[parts.Length];
                for (int c = 0; c < parts.Length; c++)
                    if (parts[c] is { } part) f.BuildingCells[c] = ChunkNode.ToArrayMesh(part, buildingMaterial, pattern);
                if (BuildingOcclusion.Occluders(buildings) is var (ov, oi)) (f.OccluderVertices, f.OccluderIndices) = (ov, oi);
                if (BuildingMeshBuilder.BuildProxies(buildings) is { } proxyData)
                {
                    var proxyParts = BuildingOcclusion.SplitByCell(proxyData, owners);
                    f.Proxies = new ArrayMesh?[proxyParts.Length];
                    for (int c = 0; c < proxyParts.Length; c++)
                        if (proxyParts[c] is { } part) f.Proxies[c] = ChunkNode.ToArrayMesh(part, buildingMaterial, pattern);
                }
            }
        }

        // the stadiums' parts on this leaf (#1723), drawn with the sites' shells as on a flat tile: anchor frame to stand-in
        if (m.Prop is { } stadiumProp && _collisionSource.Stadiums?.Build(content.Key, mesh: true, collision: false) is { } stadium)
        {
            var shift = new Vector3((float)LeafStandIn.Offset, 0, (float)LeafStandIn.Offset);
            PierMeshBuilder.MeshData Shift(PierMeshBuilder.MeshData d) => d with { Vertices = d.Vertices.Select(v => v + shift).ToArray() };
            if (_gone) return null;
            if (stadium.Mesh is { } bowl)
            {
                if (f.Sites == null) f.Sites = ChunkNode.ToPropMesh(Shift(bowl), stadiumProp);
                else ChunkNode.WithPiers(f.Sites, Shift(bowl), stadiumProp);
            }
            // the gates' lit strips and lettering, added on the main thread
            f.Gates = (stadium.Lit is { } lit ? Shift(lit) : null,
                stadium.Signs?.Select(g => g with { At = g.At with { Origin = g.At.Origin + shift } }).ToArray());
        }

        // the piers and jetty decks (#1736): the prop material, as a tile draws them in its roads mesh
        if (m.Prop is { } pierProp && _collisionSource.Piers?.Build(content.Key, grid, mesh: true, collision: false) is { Mesh: { } decks })
        {
            if (_gone) return null;
            if (f.Sites == null) f.Sites = ChunkNode.ToPropMesh(decks, pierProp);
            else ChunkNode.WithPiers(f.Sites, decks, pierProp);
        }

        if ((content.Trees is { Count: > 0 } || f.Dressing?.Trees != null) && m.Tree is { } treeMaterial)
        {
            var trees = content.Trees is { } leafTrees
                ? LeafStandIn.Trees(pavingLift != null ? OnGradedPaving(leafTrees, content.Key, side, pavingLift) : leafTrees) : [];
            if (f.Dressing?.Trees is { } garden) trees.AddRange(garden);
            // the street trees the plan draws (#2289)
            if (stand.StreetTrees is { } streetTrees)
                foreach (var t in streetTrees)
                {
                    if (!t.Draw) continue;
                    float y = t.Y;
                    if (float.IsNaN(y)) { var (e, n) = stand.Id.Global(t.X, t.Z); y = (float)grid.SampleMeshHeight(e, n); }
                    trees.Add(new TreeInstance(t.X, y, t.Z, t.Height, StreetTreeLayout.KindOf(t.Species)));
                }
            // a tree does not stand in a pit (#619)
            if (pits is { Count: > 0 }) trees = trees.Where(t => !pits.Any(p => p.Rect.Contains(new Vector2(t.X, t.Z), 1f))).ToList();
            f.TreeCount = trees.Count;
            var bounds = new Aabb(new Vector3(0, grid.MinHeight - 10, 0), new Vector3(1000, grid.MaxHeight - grid.MinHeight + 80, 1000));
            var buffers = ChunkNode.BuildTreeBuffers(trees);
            if (_gone) return null;
            f.Trees = ChunkNode.BuildTreeMeshes(buffers, treeMaterial, bounds, detail);
        }

        // the still water and the streams riding in the roads, on the stand-in's 2 m layer
        if (m.Water is { } waterMaterial && content.Water is { } water)
        {
            var transform = LeafFrames.Swiss.TransformOf(content.Key);
            var layer = LeafStandIn.Water(water, transform, side, stand.Nearest, grid);
            // the still water cut at the leaf's edges, where the neighbour's takes over (#1632); the streams in the roads as they are
            var lake = WaterMeshBuilder.Build(layer, null, 1, detail) is { } still
                && LeafWaterClip.Clip(still.Vertices, still.Uvs, still.Indices, LeafWaterClip.EdgePlanes(content.Key)) is { } cut
                ? Told(cut, stand.Roads, transform) : null;
            var streams = stand.Roads != null ? WaterMeshBuilder.Build(layer, stand.Roads, 1, detail, channelsOnly: true) : null;
            if (Merge(lake, streams) is { } waterData && !_gone)
                f.Water = ChunkNode.ToArrayMesh(waterData, waterMaterial, pattern);
        }
        else if (m.Water is { } streamMaterial && stand.Roads != null
            && WaterMeshBuilder.Build(null, stand.Roads, 1, detail) is { } streams && !_gone)
            f.Water = ChunkNode.ToArrayMesh(streams, streamMaterial, pattern);
        return f;
    }

    private static WaterMeshBuilder.MeshData? Merge(WaterMeshBuilder.MeshData? a, WaterMeshBuilder.MeshData? b)
    {
        if (a == null || b == null) return a ?? b;
        int n = a.Vertices.Length;
        return new WaterMeshBuilder.MeshData([.. a.Vertices, .. b.Vertices], [.. a.Uvs, .. b.Uvs],
            [.. a.Indices, .. b.Indices.Select(i => i + n)],
            a.Flows != null && b.Flows != null ? [.. a.Flows, .. b.Flows] : null,
            a.Bodies != null && b.Bodies != null ? [.. a.Bodies, .. b.Bodies] : null);
    }

    /// <summary>The cut still water with its currents, read again at its new vertices (<see cref="WaterCurrents"/>).</summary>
    private static WaterMeshBuilder.MeshData Told((Vector3[] Vertices, Vector2[] Uvs, int[] Indices) cut, RoadTile? roads, LeafTransform at)
    {
        var (e, n) = at.LatticeToPlane(at.Cells / 2.0, at.Cells / 2.0);
        var (flows, bodies) = WaterCurrents.Tell(cut.Vertices, roads, (float)at.UndulationAt(0, 0), WaterCurrents.RiverBody(e, n));
        return new WaterMeshBuilder.MeshData(cut.Vertices, cut.Uvs, cut.Indices, flows, bodies);
    }

    /// <summary>A leaf's furniture into its node, on the main thread, as the flat world commits a tile's tail.</summary>
    private ChunkNode? Commit(CubeKey key, Furniture f)
    {
        var flat = Flat;
        var node = new ChunkNode { Name = $"Leaf_{key.FileStem}" };
        AddChild(node);
        node.Transform = StandInToWorld(key);
        if (f.Roads != null)
        {
            node.SetRoads(f.Roads);
            node.SetRoadCells(f.RoadCells, f.PaintCells, flat?.Lod.RoadPaintToM ?? 1000f);
            node.SetSignalLamps(f.Lamps);
            node.SetSignNames(f.SignNames);
            node.SetStops(f.StopSpots, f.Id);
        }
        if (f.BuildingCells != null)
            node.SetBuildingCells(f.BuildingCells, f.OccluderVertices, f.OccluderIndices, f.Proxies, flat?.Lod.BuildingBoxFromM ?? 1000f);
        f.Sites = Stadiums.StadiumBuilder.Dress(f.Sites, f.Gates.Lit, f.Gates.Signs, this);
        if (f.Sites != null) node.SetSites(f.Sites, f.Cranes, flat?.PierMaterial);
        if (f.StreetLightCells != null) node.SetStreetLights(f.StreetLightCells, flat?.Lod.StreetLightsToM ?? 350f);
        if (f.ClutterCells != null) node.SetStreetClutter(f.ClutterCells, flat?.Lod.StreetClutterToM ?? 200f);
        f.Dressing?.Commit(node, flat?.PierMaterial);
        node.StreetLife = f.StreetLife;
        DoorIndex.SetTile(f.Id, node.Transform, f.Doors);
        TileFurnished?.Invoke(GroundTile.FromLeaf(key), node, f.Doors);
        if (f.Trees != null)
        {
            node.SetTrees(f.Trees);
            node.SetTreeDensity(flat?.Lod.TreeDensity(0) ?? 1f);
        }
        if (f.Water != null) node.SetWater(f.Water);
        FurnishedCount++;
        return node;
    }

    /// <summary>A leaf's node out: its doors and what dressed it go first.</summary>
    private void Unfurnish(CubeKey key, ChunkNode node)
    {
        TileUnfurnished?.Invoke(GroundTile.FromLeaf(key), node);
        DoorIndex.ClearTile(LeafStandIn.Id(key));
        node.QueueFree();
        FurnishedCount--;
    }

    /// <summary>A stand-in tile's frame for <see cref="WorldOrigin.StandIns"/>: any leaf, loaded or not.</summary>
    private Transform3D? StandInFrame(TileId id) => LeafStandIn.TryLeaf(id, out var leaf) ? StandInToWorld(leaf) : null;

    /// <summary>The leaf's stand-in, prepared with its collision (kept for the last few leaves).</summary>
    public LeafStand? StandOf(CubeKey leaf) => _collisionSource.Prepared(leaf)?.Stand;

    /// <summary>
    /// What the town paving's grade (#2673) moved the ground under an Earth place: 0 off graded paving; null while its leaf is
    /// not here (a streamed one not come yet, or none), for the caller to ask again. The leaf prepared as its collision is, so
    /// the server and every client answer alike. Any thread.
    /// </summary>
    public float? PavingLiftAt(Core.GlobalPos place)
    {
        var ecef = place.Ecef;
        var key = CubeKey.FromEcef(ecef, LeafFrames.LeafLevel);
        if (_collisionSource.Prepared(key) is not { } prepared) return null;
        if (prepared.PavingLift is not { Count: > 0 } lift) return 0f;
        var (x, y, z) = key.Anchor.ToLocal(ecef);
        var (i, j, _) = LeafFrames.Swiss.TransformOf(key).LocalToLattice(x, y, z);
        return PavingGrade.LiftAt(lift, prepared.Side, i, j);
    }

    /// <summary>
    /// The graded bare ground under an Earth place, in its leaf's anchor frame (only differences between near points mean
    /// anything), and what the town paving's grade (#2673) moved it there; null while its leaf is not here. For a parked
    /// vehicle's rest (<see cref="PavingGrade.SlotRise"/>). Any thread.
    /// </summary>
    public (float Ground, float Lift)? PavingAt(Core.GlobalPos place)
    {
        var ecef = place.Ecef;
        var key = CubeKey.FromEcef(ecef, LeafFrames.LeafLevel);
        if (_collisionSource.Prepared(key) is not { } prepared) return null;
        var (x, y, z) = key.Anchor.ToLocal(ecef);
        var (i, j, _) = LeafFrames.Swiss.TransformOf(key).LocalToLattice(x, y, z);
        float ground = PavingGrade.HeightAt(prepared.Bare, prepared.Side, i, j);
        if (float.IsNaN(ground)) return null;
        return (ground, PavingGrade.LiftAt(prepared.PavingLift, prepared.Side, i, j));
    }

    /// <summary>A chunk source answering the leaves' stand-in tiles too, over <paramref name="inner"/>.</summary>
    public StandInChunkSource Source(IChunkSource inner) => new(inner, StandOf, Leaves.Get);

    public override void _EnterTree()
    {
        _gone = false;
        Origin.StandIns = StandInFrame;
        // a stand-in building's seeds from its Earth identity whenever they are asked, its leaf read or not yet (#1704)
        Core.Fnv.Resolve ??= ResolveAliases;
        // whose rules hold where (#2216): the profile each leaf was built with
        World.Rules.PlaceRules.Leaves = Leaves.ProfileOf;
        if (!World.Rules.PlaceRules.Apply(Core.CmdArgs.Value("--rules"), out var rulesError)) GD.PushError($"[earth] {rulesError}");
    }

    public override void _ExitTree()
    {
        _gone = true;
        if (World.Rules.PlaceRules.Leaves == (Func<CubeKey, RulesProfileId?>)Leaves.ProfileOf) World.Rules.PlaceRules.Leaves = null;
        if (Origin.StandIns == StandInFrame) Origin.StandIns = null;
        if (Core.Fnv.Resolve == ResolveAliases) Core.Fnv.Resolve = null;
    }

    private bool ResolveAliases(string key) => LeafStandIn.RegisterAliases(key, leaf => Leaves.Get(leaf)?.Buildings);

    /// <summary>
    /// The leaf's trees, which stand on its own heights, moved with the ground where the paving grade moved it (#2673): by
    /// the lift of the lattice vertex nearest each.
    /// </summary>
    private static IReadOnlyList<TreeInstance> OnGradedPaving(IReadOnlyList<TreeInstance> trees, CubeKey key, int side, Dictionary<int, float> lift)
    {
        var t = LeafFrames.Swiss.TransformOf(key);
        double k = (side - 1) / (double)t.Cells;
        var list = new List<TreeInstance>(trees.Count);
        foreach (var tree in trees)
        {
            var (i, j) = t.LocalToLatticeGuess(tree.X, tree.Z);
            int ci = (int)Math.Round(i * k), cj = (int)Math.Round(j * k);
            list.Add((uint)ci < (uint)side && (uint)cj < (uint)side && lift.TryGetValue(cj * side + ci, out float dy) ? tree with { Y = tree.Y + dy } : tree);
        }
        return list;
    }
}
