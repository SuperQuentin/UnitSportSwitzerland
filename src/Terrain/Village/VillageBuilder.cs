using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;

namespace UnitSport.Terrain.Village;

/// <summary>
/// A tile's village dressing (#2267) for the chunk build: plans it (<see cref="VillagePlan"/>) and draws every piece into one prop
/// mesh, with the solid pieces' collision faces for the tile's site collision (so the server builds them round bots too, like the
/// building sites' shells). Built on the near field only (stride 1): the pieces are a metre or two, nothing to see from farther.
/// </summary>
public static class VillageBuilder
{
    /// <summary>The dressing is drawn to about this far from the camera (each cell's mesh, by its middle plus its half diagonal): a fence is a few pixels past it.</summary>
    public const float DrawToM = 300f;

    /// <summary>Off for a before/after comparison (<c>--novillage</c>).</summary>
    public static bool Enabled = !Core.CmdArgs.Has("--novillage");

    /// <summary>The overhead layer's flags and flagpoles (#2278), off for a before/after (<c>--nooverhead</c>; the shop signs read it too).</summary>
    public static bool Overhead = !Core.CmdArgs.Has("--nooverhead");

    /// <summary>The plot edges along village streets (#2461), off for a before/after (<c>--noplotedges</c>).</summary>
    public static bool PlotEdges = !Core.CmdArgs.Has("--noplotedges");

    /// <summary>Every door's way to its street, forecourts and plot edges closed to their house (#2570), off for a before/after (<c>--nodoorways</c>).</summary>
    public static bool DoorWays = !Core.CmdArgs.Has("--nodoorways");

    /// <param name="doors">The tile's doors as the chunk build computed them (<c>BuildingFootprint.ComputeDoors</c>, every building's
    /// main door first): the plan takes each house's main door from here and its box from <c>BuildingTypes</c>, so nothing is
    /// worked out twice.</param>
    /// <param name="ground">The land cover as it is walked on (<see cref="VillageGround"/> applied), on the grid's points: where an
    /// estate's paths may end (#3145); null: at streets and footpaths only.</param>
    public static Dressing? For(TileId id, BuildingTile? tile, RoadTile? roads, ChunkGrid grid, IReadOnlyList<DoorSpot>? doors, byte[]? ground = null)
    {
        if (!Enabled || !Swiss(tile) || doors == null || tile!.Buildings.Count == 0 || grid.Stride != 1) return null;
        var (items, canton) = Planned(id, tile, roads, grid, doors, ground);
        return items.Count == 0 ? null : new Dressing(items, canton);
    }

    /// <summary>A tile's planned pieces and the canton whose flag they fly.</summary>
    public sealed record Dressing(IReadOnlyList<DressItem> Items, string? Canton);

    /// <summary>Whether a tile's place is dressed at all: a Swiss street look only (an Ontario leaf has no Swiss village, #2676).</summary>
    private static bool Swiss(BuildingTile? tile) => tile != null && StreetLightPlan.Swiss(tile.Profile);

    /// <summary>The solid pieces' collision faces, in the tile's frame.</summary>
    public static Vector3[] Faces(Dressing plan)
    {
        var faces = new VillagePieces.Geo { Mesh = false, Collision = true };
        foreach (var it in plan.Items) VillagePieces.Emit(faces, it, plan.Canton);
        return faces.Faces.ToArray();
    }

    /// <summary>The pieces' prop meshes, one per cell, so each is drawn by its own distance (a whole tile's box middle is up to
    /// 700 m off a piece); null where a cell has none.</summary>
    /// <param name="surface">The drawn ground's height at a place of the tile where its mesh is not the grid's (an earth leaf's,
    /// <c>LeafSurface</c>); null: the grid with the road blend.</param>
    /// <param name="real">The realistic styles' (#2885): what each cell draws with materials of its own goes there; null in the others.</param>
    public static PierMeshBuilder.MeshData?[] Meshes(Dressing plan, RoadTile? roads, ChunkGrid grid, Func<float, float, float>? surface = null, RealGeo?[]? real = null)
    {
        var cells = new VillagePieces.Geo?[Cells * Cells];
        // paths, forecourts and door steps are drawn on the ground as it is drawn (#2570: the tile's heights with the road blend at
        // the mesh's clearance, lower than the walked ground beside a street); their collision does not read it
        Func<Vector2, float>? Ground = null;
        if (DoorWays && surface != null) Ground = p => surface(p.X, p.Y);
        else if (DoorWays)
        {
            var drawn = new FloorLift.Walk(grid, roads != null ? TerrainMeshBuilder.ComputeRoadBlend(roads) : null, TerrainMeshBuilder.VisualBlendClearance);
            Ground = p => drawn.Surface(p.X, p.Y);
        }
        foreach (var it in plan.Items)
        {
            int cx = Math.Clamp((int)(it.At.X / CellM), 0, Cells - 1), cz = Math.Clamp((int)(it.At.Y / CellM), 0, Cells - 1);
            int cell = cz * Cells + cx;
            VillagePieces.Emit(cells[cell] ??= new VillagePieces.Geo { Collision = false, Ground = Ground, Real = real != null ? real[cell] ??= RealGeo.New() : null }, it, plan.Canton);
        }
        var data = new PierMeshBuilder.MeshData?[cells.Length];
        for (int c = 0; c < cells.Length; c++)
            if (cells[c] is { Indices.Count: > 0 } g)
                data[c] = new PierMeshBuilder.MeshData(g.Vertices.ToArray(), g.Colors.ToArray(), g.Indices.ToArray());
        return data;
    }

    // a tile's plan, kept while its decoded buildings are (#2405): its LOD and collision rebuilds read the same buildings, roads and
    // grid from the caching source, and plan the same pieces; anything else (another grid, the dev flags) plans again
    private sealed record PlanMemo(RoadTile? Roads, ChunkGrid Grid, int Doors, bool Overhead, bool MountainOff, byte[]? Cover, List<DressItem> Items, string? Canton);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BuildingTile, PlanMemo> Plans = new();

    private static (List<DressItem> Items, string? Canton) Planned(TileId id, BuildingTile tile, RoadTile? roads, ChunkGrid grid,
        IReadOnlyList<DoorSpot> doors, byte[]? ground)
    {
        bool mountainOff = RegionalLooks.MountainOff;
        if (Plans.TryGetValue(tile, out var memo) && ReferenceEquals(memo.Roads, roads) && ReferenceEquals(memo.Grid, grid)
            && memo.Doors == doors.Count && memo.Overhead == Overhead && memo.MountainOff == mountainOff && ReferenceEquals(memo.Cover, ground))
            return (memo.Items, memo.Canton);
        var items = Plan(id, tile, roads, grid, doors, out string? canton, cover: ground);
        Plans.AddOrUpdate(tile, new PlanMemo(roads, grid, doors.Count, Overhead, mountainOff, ground, items, canton));
        return (items, canton);
    }

    /// <summary>The dressing's mesh cells: <see cref="Cells"/>² of <see cref="CellM"/> m, by where each piece stands.</summary>
    public const int Cells = 4;
    public const float CellM = 250f;

    /// <summary>The tile's plan: the candidates' boxes and main doors, the drawn ground, the canton and region.</summary>
    public static List<DressItem> Plan(TileId id, BuildingTile tile, RoadTile? roads, ChunkGrid grid, IReadOnlyList<DoorSpot> doors,
        out string? canton, bool farmsOnly = false, byte[]? cover = null)
    {
        canton = null;
        var candidates = VillagePlan.Candidates(tile, out _);
        if (farmsOnly) candidates.RemoveAll(i => tile.Buildings[i].Kind != BuildingKind.Agricultural);
        var main = new DoorSpot?[tile.Buildings.Count];
        foreach (var d in doors)
            if (d.Slot == 0 && d.Width > 0 && d.Index >= 0 && d.Index < main.Length) main[d.Index] ??= d;
        // the town pass's doors (#2278): every main door in a village or a town, with its place and its building's use
        var fronts = new List<TownDoor>();
        if (!farmsOnly)
            foreach (var m in main)
                if (m is { } d && TownPlaceOf(d.Place) is var town && town != TownPlace.Other)
                    fronts.Add(new TownDoor(d.Index, new Vector2(d.Position.X, d.Position.Z), new Vector2(d.Outward.X, d.Outward.Z),
                        d.Position.Y, d.BuildingTop, town, UseOf(d)));
        if (candidates.Count == 0 && fronts.Count == 0 && !HasBridge(roads)) return [];
        var boxes = BuildingTypes.For(tile).Boxes;
        var plots = new Plot?[tile.Buildings.Count];
        foreach (int i in candidates)
            if (boxes[i] is { } box && main[i] is { } door)
                plots[i] = Plot.Of(box.Center, box.AxisU, box.Width, box.Depth, door.Position, door.Outward, door.Width);
        float Ground(Vector2 p)
        {
            var (e, n) = id.Global(p.X, p.Y);
            return (float)grid.SampleMeshHeight(e, n);
        }
        bool Paved(Vector2 p)
        {
            int c = (int)MathF.Round(p.X / (float)ChunkFormat.SpacingM), r = (int)MathF.Round(p.Y / (float)ChunkFormat.SpacingM);
            return (uint)c < ChunkFormat.GridSize && (uint)r < ChunkFormat.GridSize && VillagePlan.IsPaved((CoverClass)cover![r * ChunkFormat.GridSize + c]);
        }
        canton = CantonOf(id, tile);
        // a leaf's canton, region and commune by where it lies, not by its stand-in's name (#2676)
        var (place, seaLevel) = TileArea.PlaceOf(id);
        var region = VillageSense.RegionOf(canton, place, Ground(new Vector2(500, 500)) - seaLevel);
        // the plot edges' gaps (#2461): every door with its way out, garages' drives left to their own link (#558)
        var edgeDoors = farmsOnly ? [] : doors.Where(d => d.Width > 0).Select(d => new EdgeDoor(d.Index, new Vector2(d.Position.X, d.Position.Z),
            new Vector2(d.Outward.X, d.Outward.Z), d.Position.Y, d.Width, d.Vehicle, d.Slot == 0, d.Link.Kind != LinkKind.None,
            d.Front != ShopFrontKind.None || d.Venue > 0)).ToList();
        return VillagePlan.Plan(new VillagePlan.VillageInput(id, tile, plots, roads, Ground, canton, region)
            { Area = TileArea.Of(id), Place = place, FarmsOnly = farmsOnly, Fronts = fronts, Overhead = Overhead, Doors = edgeDoors, Edges = PlotEdges, DoorWays = DoorWays, Paved = cover?.Length == ChunkFormat.GridSize * ChunkFormat.GridSize ? Paved : null,
                Shapes = boxes.Select(b => b is { } x ? (x.Center, x.AxisU, x.Width, x.Depth) : ((Vector2, Vector2, float, float)?)null).ToList() });
    }

    /// <summary>S7's place stand-in as the town pass reads it.</summary>
    public static TownPlace TownPlaceOf(SettlementClass p) => p switch
    {
        SettlementClass.OldTown => TownPlace.OldTown,
        SettlementClass.CityCentre => TownPlace.Centre,
        SettlementClass.CityResidential or SettlementClass.Suburb => TownPlace.Quarter,
        SettlementClass.Village or SettlementClass.MountainVillage => TownPlace.Village,
        _ => TownPlace.Other,
    };

    /// <summary>What a door's building is to the town pass.</summary>
    public static TownUse UseOf(DoorSpot d) => d.Bank ? TownUse.Bank : d.Kind switch
    {
        BuildingKind.Civic => TownUse.Civic,
        BuildingKind.Sacral => TownUse.Church,
        BuildingKind.Commercial => TownUse.Commercial,
        BuildingKind.Apartment => d.Front != ShopFrontKind.None || d.Venue > 0 ? TownUse.Shops : TownUse.Flats,
        BuildingKind.House => TownUse.House,
        _ => TownUse.Other,
    };

    private static bool HasBridge(RoadTile? roads) => roads != null && roads.Segments.Any(s => (s.Flags & RoadFlags.Bridge) != 0);

    /// <summary>
    /// The farms' tractors (#2267), for the dormant fleet: the farm buildings' main doors from their own footprints (the same door
    /// <c>ComputeDoors</c> gives the chunk build, so the spot matches the yard the dressing is drawn round), then the plan's
    /// tractor spots. Worker thread.
    /// </summary>
    public static List<DressItem> Tractors(TileId id, BuildingTile tile, RoadTile? roads, ChunkGrid grid)
    {
        var farms = VillagePlan.Candidates(tile, out _).Where(i => tile.Buildings[i].Kind == BuildingKind.Agricultural).ToList();
        if (farms.Count == 0) return [];
        var fps = BuildingFootprint.Compute(tile, farms, roads, grid);
        var doors = fps.Where(f => f != null).Select(f => f!.Door).ToList();
        return Plan(id, tile, roads, grid, doors, out _, farmsOnly: true).Where(i => i.Kind == DressKind.Tractor).ToList();
    }

    /// <summary>Whether a tile has a farm building outside a town, the one thing the fleet's farm provider needs (no grid read otherwise).</summary>
    public static bool HasFarm(BuildingTile? tile) =>
        Enabled && tile is { Buildings.Count: > 0 } && Swiss(tile) && tile.Buildings.Any(b => b.Kind == BuildingKind.Agricultural)
        && VillagePlan.Candidates(tile, out _).Any(i => tile.Buildings[i].Kind == BuildingKind.Agricultural);

    /// <summary>
    /// The canton's code ("VD", "VS"...) of a tile, or null abroad: the one lookup of a whole tile's canton
    /// (<see cref="BuildingPlace.TileCanton"/>, #2697: a leaf's is most of its buildings'), or by where the tile lies when it has
    /// no building to ask (#2676).
    /// </summary>
    public static string? CantonOf(TileId id, BuildingTile? tile) =>
        tile != null && BuildingPlace.TileCanton(tile) is { Length: > 0 } canton ? canton : TileArea.CantonOf(id);
}
