using Godot;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Village;

namespace UnitSport.Terrain.Vineyard;

/// <summary>
/// A tile's vineyards for the chunk build (#2530, Street life S26): plans them (<see cref="VineyardPlan"/>), draws the terrace walls
/// and path steps into a prop mesh per 250 m cell (like the village dressing), collects the walls' collision faces for the tile's site
/// collision (the server builds them too: a wall stops a walker, a car and a round bot), and packs the vine rows' instances by
/// <see cref="VineCellM"/> m cell for <see cref="NearVines"/>, which draws those within <see cref="VinesToM"/> of the camera. Near field
/// only (the 1 m lattice).
/// </summary>
public static class VineyardBuilder
{
    /// <summary>Off for a before/after comparison (<c>--novineyards</c>).</summary>
    public static bool Enabled = !Core.CmdArgs.Has("--novineyards");

    /// <summary>The vine rows alone off (<c>--novinerows</c>), the walls' stones alone off (<c>--nowallstones</c>): what each costs.</summary>
    public static bool Rows = !Core.CmdArgs.Has("--novinerows"), Stones = !Core.CmdArgs.Has("--nowallstones");

    /// <summary>The walls' plain faces and tops and the steps: <see cref="Cells"/>² cells of <see cref="CellM"/> m, drawn to
    /// <see cref="WallsToM"/> past their half diagonal.</summary>
    public const int Cells = 4;
    public const float CellM = 250f;
    public const float WallsToM = 300f;

    /// <summary>The walls' stones: <see cref="StoneCells"/>² cells of <see cref="StoneCellM"/> m, drawn to <see cref="StonesToM"/> past
    /// their half diagonal (a Lavaux tile's stones are some 200,000 triangles; from farther the plain face reads the same).</summary>
    public const int StoneCells = 8;
    public const float StoneCellM = 125f;
    public const float StonesToM = 60f;

    /// <summary>The vines' cells: <see cref="VineCells"/>² of <see cref="VineCellM"/> m, what <see cref="NearVines"/> looks through; it
    /// draws every module within <see cref="VinesToM"/> of the camera, and past them the ground's own painted rows carry on.</summary>
    public const int VineCells = 20;
    public const float VineCellM = 50f;
    public const float VinesToM = 62f;

    private const int FloatsPerInstance = 16;

    /// <summary>One vine cell: its MultiMesh buffer (12 transform floats, 4 colour floats an instance), count and bounds.</summary>
    public sealed record VineCell(float[] Buffer, int Count, Aabb Bounds);

    /// <summary>A tile's planned vineyards; <paramref name="Valais"/>: its walls are schist, not Lavaux's limestone.</summary>
    public sealed record Dressing(VineyardLayout Layout, bool Valais);

    /// <summary>What a tile's vineyards draw: the walls and steps by <see cref="CellM"/> cell, the stones by
    /// <see cref="StoneCellM"/>, the vine rows by <see cref="VineCellM"/> (null: <c>--nowallstones</c>, <c>--novinerows</c>).</summary>
    public sealed record Drawn(PierMeshBuilder.MeshData?[] WallCells, PierMeshBuilder.MeshData?[]? StoneCells, VineCell?[]? Vines);

    // a tile's plan, kept while its decoded grid is: the LOD and collision rebuilds read the same grid, cover and roads
    private sealed record Memo(byte[] Cover, RoadTile? Roads, bool WallsOnly, VineyardLayout Layout);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ChunkGrid, Memo> Plans = new();

    /// <summary>The tile's plan (memoised on the grid). <paramref name="boxes"/> are the buildings' plan boxes, or null.</summary>
    public static VineyardLayout Planned(TileId id, ChunkGrid grid, byte[] cover, RoadTile? roads,
        IReadOnlyList<(Vector2, Vector2, float, float)>? boxes, bool wallsOnly)
    {
        if (Plans.TryGetValue(grid, out var memo) && ReferenceEquals(memo.Cover, cover) && ReferenceEquals(memo.Roads, roads)
            && (!memo.WallsOnly || wallsOnly))
            return memo.Layout;
        var layout = VineyardPlan.Plan(new VineyardPlan.Input(id, grid, cover, roads, boxes) { WallsOnly = wallsOnly, Area = Leaves.TileArea.Of(id) });
        Plans.AddOrUpdate(grid, new Memo(cover, roads, wallsOnly, layout));
        return layout;
    }

    /// <summary>Whether a cover raster holds enough vineyard to plan (a cheap scan, so a tile without any costs nothing more).</summary>
    public static bool HasVineyard(byte[]? cover) => cover != null && Array.IndexOf(cover, (byte)CoverClass.Vineyard) >= 0;

    /// <param name="drawn">The rows and steps too, not the walls alone (a server plans what it collides).</param>
    public static Dressing? For(TileId id, ChunkGrid grid, byte[]? cover, RoadTile? roads, BuildingTile? buildings, bool drawn)
    {
        if (!Enabled || grid.Stride != 1 || !HasVineyard(cover)) return null;
        List<(Vector2, Vector2, float, float)>? boxes = null;
        if (buildings is { Buildings.Count: > 0 })
        {
            boxes = new();
            foreach (var b in Interiors.BuildingTypes.For(buildings).Boxes)
                if (b is { } x) boxes.Add((x.Center, x.AxisU, x.Width, x.Depth));
        }
        var layout = Planned(id, grid, cover!, roads, boxes, wallsOnly: !drawn);
        return layout.VineyardCells == 0 ? null : new Dressing(layout, VillageBuilder.CantonOf(id, buildings) == "VS");
    }

    /// <summary>The terrace walls' collision faces, in the tile's frame.</summary>
    public static Vector3[] Faces(Dressing plan)
    {
        var faces = new VillagePieces.Geo { Mesh = false, Collision = true };
        foreach (var w in plan.Layout.Walls) VineyardPieces.Wall(faces, w, plan.Valais);
        return faces.Faces.ToArray();
    }

    /// <summary>What the vineyards draw (planned with <c>drawn</c>).</summary>
    /// <param name="real">The realistic styles' (#2885), by <see cref="CellM"/> cell: the walls and steps go there; null in the others.</param>
    public static Drawn Meshes(Dressing plan, RealGeo?[]? real = null)
    {
        var (layout, valais) = plan;
        if (real != null)
        {
            RealGeo Cell(Vector2 p) =>
                real[Math.Clamp((int)(p.Y / CellM), 0, Cells - 1) * Cells + Math.Clamp((int)(p.X / CellM), 0, Cells - 1)] ??= RealGeo.New();
            foreach (var w in layout.Walls) VineyardPieces.RealWall(Cell(w.Front[w.Count / 2]), w, valais);
            foreach (var s in layout.Steps) VineyardPieces.RealSteps(Cell(s.At), s);
            return new Drawn(new PierMeshBuilder.MeshData?[Cells * Cells], null, Rows ? Pack(layout.Rows) : null);
        }
        var cells = new VillagePieces.Geo?[Cells * Cells];
        var stoneCells = Stones ? new VillagePieces.Geo?[StoneCells * StoneCells] : null;
        int CellOf(Vector2 p) => Math.Clamp((int)(p.Y / CellM), 0, Cells - 1) * Cells + Math.Clamp((int)(p.X / CellM), 0, Cells - 1);
        int StoneCellOf(Vector2 p) =>
            Math.Clamp((int)(p.Y / StoneCellM), 0, StoneCells - 1) * StoneCells + Math.Clamp((int)(p.X / StoneCellM), 0, StoneCells - 1);
        foreach (var w in layout.Walls)
        {
            var mid = w.Front[w.Count / 2];
            VineyardPieces.Wall(cells[CellOf(mid)] ??= new VillagePieces.Geo { Collision = false }, w, valais, stones: false);
            if (stoneCells != null)
                VineyardPieces.Wall(stoneCells[StoneCellOf(mid)] ??= new VillagePieces.Geo { Collision = false }, w, valais, body: false);
        }
        foreach (var s in layout.Steps)
            VineyardPieces.Steps(cells[CellOf(s.At)] ??= new VillagePieces.Geo { Collision = false }, s);
        return new Drawn(Data(cells), stoneCells != null ? Data(stoneCells) : null, Rows ? Pack(layout.Rows) : null);
    }

    private static PierMeshBuilder.MeshData?[] Data(VillagePieces.Geo?[] cells)
    {
        var data = new PierMeshBuilder.MeshData?[cells.Length];
        for (int c = 0; c < cells.Length; c++)
            if (cells[c] is { Indices.Count: > 0 } g)
                data[c] = new PierMeshBuilder.MeshData(g.Vertices.ToArray(), g.Colors.ToArray(), g.Indices.ToArray());
        return data;
    }

    /// <summary>The rows' instances by cell, in Godot's packed MultiMesh layout.</summary>
    public static VineCell?[] Pack(IReadOnlyList<VineRow> rows)
    {
        var counts = new int[VineCells * VineCells];
        int CellOf(VineRow r)
        {
            float x = (r.A.X + r.B.X) * 0.5f, z = (r.A.Z + r.B.Z) * 0.5f;
            return Math.Clamp((int)(z / VineCellM), 0, VineCells - 1) * VineCells + Math.Clamp((int)(x / VineCellM), 0, VineCells - 1);
        }
        foreach (var r in rows) counts[CellOf(r)]++;
        var buffers = new float[counts.Length][];
        var lo = new Vector3[counts.Length];
        var hi = new Vector3[counts.Length];
        for (int c = 0; c < counts.Length; c++)
        {
            if (counts[c] == 0) continue;
            buffers[c] = new float[counts[c] * FloatsPerInstance];
            lo[c] = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            hi[c] = -lo[c];
        }
        var fill = new int[counts.Length];
        foreach (var r in rows)
        {
            int c = CellOf(r);
            int o = fill[c]++ * FloatsPerInstance;
            var x = r.B - r.A;
            var plan = new Vector2(x.X, x.Z);
            var across = plan.LengthSquared() > 1e-6f ? new Vector2(-plan.Y, plan.X).Normalized() : new Vector2(0, 1);
            if (r.Flip) across = -across;
            var b = buffers[c];
            // Transform3D as three rows of (basis x, y, z columns, origin): x runs the module from A to B, y is up, z across the row
            b[o + 0] = x.X; b[o + 1] = 0; b[o + 2] = across.X; b[o + 3] = r.A.X;
            b[o + 4] = x.Y; b[o + 5] = 1; b[o + 6] = 0; b[o + 7] = r.A.Y;
            b[o + 8] = x.Z; b[o + 9] = 0; b[o + 10] = across.Y; b[o + 11] = r.A.Z;
            var tint = Tint(r.Tone);
            b[o + 12] = tint.R; b[o + 13] = tint.G; b[o + 14] = tint.B; b[o + 15] = 1f;
            lo[c] = lo[c].Min(r.A).Min(r.B);
            hi[c] = hi[c].Max(r.A).Max(r.B);
        }
        var result = new VineCell?[counts.Length];
        for (int c = 0; c < counts.Length; c++)
            if (counts[c] > 0)
            {
                var min = lo[c] - new Vector3(0.6f, 0.3f, 0.6f);
                var max = hi[c] + new Vector3(0.6f, 1.7f, 0.6f);
                result[c] = new VineCell(buffers[c], counts[c], new Aabb(min, max - min));
            }
        return result;
    }

    /// <summary>A parcel's tint: a little yellower or bluer, lighter or darker, so parcels read apart.</summary>
    public static Color Tint(byte tone)
    {
        float u = (tone & 15) / 15f, v = (tone >> 4) / 15f;
        float k = 0.88f + v * 0.22f;
        return new Color(k * (0.92f + u * 0.16f), k, k * (1.06f - u * 0.14f));
    }

    private static ArrayMesh? _module;
    private static Material? _moduleMaterial;
    private static readonly object ModuleLock = new();

    /// <summary>The shared vine module mesh under the prop material: built once, never per tile (a MultiMesh does not own its mesh).</summary>
    public static ArrayMesh ModuleMesh(Material material)
    {
        lock (ModuleLock)
        {
            if (_module == null || _moduleMaterial != material)
            {
                var g = VineyardPieces.ModuleData();
                _module = ChunkNode.ToPropMesh(new PierMeshBuilder.MeshData(g.Vertices.ToArray(), g.Colors.ToArray(), g.Indices.ToArray()), material);
                _moduleMaterial = material;
            }
            return _module;
        }
    }

    /// <summary>The cells' MultiMeshes (the model viewer's: the game draws its rows through <see cref="NearVines"/>).</summary>
    /// <param name="module">A realistic style's module (<see cref="Styles.RealPlants.Vines"/>); null: Cartoon's under <paramref name="material"/>.</param>
    public static MultiMesh?[] MultiMeshes(VineCell?[] cells, Material material, Mesh? module = null)
    {
        var mesh = module ?? ModuleMesh(material);
        var result = new MultiMesh?[cells.Length];
        for (int c = 0; c < cells.Length; c++)
        {
            if (cells[c] is not { } cell) continue;
            var multi = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                Mesh = mesh,
                CustomAabb = cell.Bounds,
                InstanceCount = cell.Count,
            };
            multi.Buffer = cell.Buffer;
            result[c] = multi;
        }
        return result;
    }
}
