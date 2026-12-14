using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// The OSM street trees (#2289, street life S5): <c>street_trees.tsv.gz</c>, written by <c>TerrainPreprocessor --streettrees</c>
/// (every OSM tree and sampled tree row within 14 m of a town street) and embedded in the game, read once, bucketed by the flat
/// world's tiles and the Earth's leaves. <see cref="InTile"/> hands a tile (or a leaf's stand-in) its trees in its own frame.
/// Earth positions (G2): placed through <see cref="GlobalPos"/>, never an LV95 store.
/// </summary>
public static class StreetTrees
{
    public const string ResourceName = "street_trees.tsv.gz";

    private static readonly Lazy<Index> Loaded = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Whether street trees are planted at all, OSM's and the kerb fill (off for before shots: <c>--no-streettrees</c>).</summary>
    public static bool Enabled { get; set; } = !CmdArgs.Has("--no-streettrees");

    /// <summary>The OSM trees whose foot lies in a tile (or a leaf's stand-in), in its frame (x east, z south); empty for most.</summary>
    public static IReadOnlyList<OsmTree> InTile(TileId id)
    {
        if (!Enabled) return Array.Empty<OsmTree>();
        var index = Loaded.Value;
        if (index.Rows.Count == 0) return Array.Empty<OsmTree>();
        var cells = new List<int[]>();
        if (Leaves.LeafStandIn.TryLeaf(id, out var leaf))
        {
            foreach (var key in leaf.Neighbours().Prepend(leaf))
                if (index.ByLeaf.TryGetValue(key, out var cell)) cells.Add(cell);
        }
        else if (index.ByTile.TryGetValue(id, out var cell)) cells.Add(cell);
        if (cells.Count == 0) return Array.Empty<OsmTree>();
        var list = new List<OsmTree>();
        foreach (var cell in cells)
            foreach (int i in cell)
            {
                var (x, _, z) = index.Places[i].InTile(id);
                if (x < 0 || x >= ChunkFormat.TileSizeM || z < 0 || z >= ChunkFormat.TileSizeM) continue;
                var r = index.Rows[i];
                list.Add(new OsmTree((float)x, (float)z, r.Species, r.Height, r.Row));
            }
        return list;
    }

    private sealed class Index
    {
        public readonly List<StreetTreeRecord> Rows;
        public readonly GlobalPos[] Places;
        public readonly Dictionary<TileId, int[]> ByTile;
        public readonly Dictionary<CubeKey, int[]> ByLeaf;

        public Index(List<StreetTreeRecord> rows)
        {
            Rows = rows;
            Places = rows.Select(r => GlobalPos.FromEcef(r.Geo.ToEcef())).ToArray();
            ByTile = Enumerable.Range(0, rows.Count).GroupBy(i => Places[i].Tile).ToDictionary(g => g.Key, g => g.ToArray());
            ByLeaf = Enumerable.Range(0, rows.Count)
                .GroupBy(i => CubeKey.FromLatLon(rows[i].Geo.Lat, rows[i].Geo.Lon, CelestialBody.EarthLeafLevel))
                .ToDictionary(g => g.Key, g => g.ToArray());
        }
    }

    private static Index Load()
    {
        try
        {
            using var s = typeof(StreetTrees).Assembly.GetManifestResourceStream(ResourceName);
            // only the game's assembly embeds the list: the unit tests compile without it
            if (s == null) return new Index(new List<StreetTreeRecord>());
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var index = new Index(StreetTreeFormat.Read(s));
            Console.WriteLine($"[streettrees] {index.Rows.Count} OSM street trees read in {sw.ElapsedMilliseconds} ms");
            return index;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[streettrees] {ResourceName}: {e.Message}");
            return new Index(new List<StreetTreeRecord>());
        }
    }
}
