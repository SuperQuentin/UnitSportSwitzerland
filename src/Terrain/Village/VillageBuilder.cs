using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Village;

/// <summary>
/// A tile's village dressing (#2267) for the chunk build: plans it (<see cref="VillagePlan"/>) and draws every piece into one prop
/// mesh, with the solid pieces' collision faces for the tile's site collision (so the server builds them round bots too, like the
/// building sites' shells). Built on the near field only (stride 1): the pieces are a metre or two, nothing to see from farther.
/// </summary>
public static class VillageBuilder
{
    /// <summary>Off for a before/after comparison (<c>--novillage</c>).</summary>
    public static bool Enabled = true;

    public static (PierMeshBuilder.MeshData? Mesh, Vector3[] Faces, int Pieces)? Build(TileId id, BuildingTile? tile, RoadTile? roads,
        ChunkGrid grid, bool mesh, bool collision)
    {
        if (!Enabled || tile == null || tile.Buildings.Count == 0 || grid.Stride != 1 || !(mesh || collision)) return null;
        var items = Plan(id, tile, roads, grid, out string? canton);
        if (items.Count == 0) return null;
        var g = new VillagePieces.Geo { Mesh = mesh, Collision = collision };
        foreach (var it in items) VillagePieces.Emit(g, it, canton);
        PierMeshBuilder.MeshData? data = mesh && g.Indices.Count > 0
            ? new PierMeshBuilder.MeshData(g.Vertices.ToArray(), g.Colors.ToArray(), g.Indices.ToArray()) : null;
        return (data, g.Faces.ToArray(), items.Count);
    }

    /// <summary>The tile's plan: footprints for the candidates only, the drawn ground, the canton and region.</summary>
    public static List<DressItem> Plan(TileId id, BuildingTile tile, RoadTile? roads, ChunkGrid grid, out string? canton)
    {
        canton = null;
        var candidates = VillagePlan.Candidates(tile, out _);
        if (candidates.Count == 0) return [];
        var some = BuildingFootprint.Compute(tile, candidates, roads, grid);
        var plots = new Plot?[tile.Buildings.Count];
        for (int k = 0; k < candidates.Count; k++)
            if (some[k] is { } fp)
                plots[candidates[k]] = new Plot(fp.Center, fp.AxisU, fp.Width, fp.Depth, fp.Door.Position, fp.Door.Outward, fp.Door.Width);
        float Ground(Vector2 p)
        {
            var (e, n) = id.Global(p.X, p.Y);
            return (float)grid.SampleMeshHeight(e, n);
        }
        canton = CantonOf(id);
        var region = VillageSense.RegionOf(canton, id, Ground(new Vector2(500, 500)));
        return VillagePlan.Plan(new VillagePlan.VillageInput(id, tile, plots, roads, Ground, canton, region));
    }

    private static readonly Lazy<Map.CountryData?> Country = new(() =>
    {
        try { return Map.CountryData.LoadEmbedded(); }
        catch { return null; }
    });

    /// <summary>The canton's code ("VD", "VS"...) of a tile, or null outside the country map (abroad, an earth leaf's stand-in).</summary>
    public static string? CantonOf(TileId id) => Map.CountryData.InGrid(id.E, id.N) ? Country.Value?.CantonAt(id)?.Code : null;
}
