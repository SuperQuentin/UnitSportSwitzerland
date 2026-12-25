using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Leaves;

/// <summary>
/// The ground a tile owns, in its own frame (x east, z south, metres), and where on the map it is (#2676): what a planner that
/// lays things on "the tile" asks instead of taking the 1 km square. An LV95 tile owns the whole square; a leaf's stand-in
/// (<see cref="LeafStandIn"/>) only the leaf's quad in the middle of it (~610 m a side): past it the grid is a filled-in copy of
/// the edge's heights and the ground is the next leaf's, which lays its own things there.
/// </summary>
public sealed class TileArea
{
    /// <summary>An LV95 tile's: the whole square.</summary>
    public static readonly TileArea Square = new(null);

    // a leaf's four edges: a point on each and its inward unit normal; null for the square
    private readonly (Vector2 At, Vector2 In)[]? _edges;

    private TileArea((Vector2, Vector2)[]? edges) => _edges = edges;

    /// <summary>The area of a tile by its name: a leaf's quad for a stand-in, else the square.</summary>
    public static TileArea Of(TileId id)
    {
        if (!LeafStandIn.TryLeaf(id, out var leaf)) return Square;
        var t = LeafFrames.Swiss.TransformOf(leaf);
        int n = t.Cells;
        Vector2 Corner(int i, int j)
        {
            // the anchor lies on the ellipsoid; height moves a corner by centimetres
            var (x, _, z) = t.LatticeToLocal(i, j, 0);
            return new Vector2((float)(x + LeafStandIn.Offset), (float)(z + LeafStandIn.Offset));
        }
        return OfQuad(Corner(0, 0), Corner(n, 0), Corner(n, n), Corner(0, n));
    }

    /// <summary>A convex quad's area from its corners in order, either way round.</summary>
    public static TileArea OfQuad(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        var mid = (a + b + c + d) / 4f;
        var corners = new[] { a, b, c, d };
        var edges = new (Vector2, Vector2)[4];
        for (int k = 0; k < 4; k++)
        {
            var p = corners[k];
            var along = (corners[(k + 1) % 4] - p).Normalized();
            var inward = new Vector2(-along.Y, along.X);
            edges[k] = (p, (mid - p).Dot(inward) < 0 ? -inward : inward);
        }
        return new TileArea(edges);
    }

    /// <summary>Whether a point lies in the area, at least <paramref name="margin"/> m inside its edges.</summary>
    public bool Contains(Vector2 p, float margin = 0f)
    {
        if (_edges == null)
            return p.X >= margin && p.Y >= margin && p.X <= ChunkFormat.TileSizeM - margin && p.Y <= ChunkFormat.TileSizeM - margin;
        foreach (var (at, inward) in _edges)
            if ((p - at).Dot(inward) < margin) return false;
        return true;
    }

    /// <summary>
    /// Where a tile is on the Swiss map: the LV95 tile it is, or for a leaf's stand-in the one its anchor lies in, with what to
    /// take off a height in the tile's frame to get one above sea level (a leaf's heights stand on the ellipsoid, ~50 m under
    /// the sea's surface; 0 for an LV95 tile). A canton or a region is asked of this name, never the stand-in's.
    /// </summary>
    public static (TileId Tile, float SeaLevel) PlaceOf(TileId id)
    {
        if (!LeafStandIn.TryLeaf(id, out var leaf)) return (id, 0f);
        var (e, n, h) = SwissGeodesy.FromEcef(leaf.Anchor.Origin);
        return (TileId.FromLv95(e, n), (float)-h);
    }

    private static readonly Lazy<Map.CountryData?> Country = new(() =>
    {
        try { return Map.CountryData.LoadEmbedded(); }
        catch { return null; }
    });

    /// <summary>The canton's code ("VD", "VS"...) of a tile by where it lies (<see cref="PlaceOf"/>), or null outside the country map (abroad).</summary>
    public static string? CantonOf(TileId id) => Country.Value?.CantonAt(PlaceOf(id).Tile)?.Code;
}
