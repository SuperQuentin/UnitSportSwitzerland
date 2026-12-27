using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// The OSM street trees (#2289, street life S5): <c>street_trees.tsv.gz</c>, written by <c>TerrainPreprocessor --streettrees</c>
/// (every OSM tree and sampled tree row within 14 m of a town street) and embedded in the game, read once, bucketed by the flat
/// world's tiles and the Earth's leaves. <see cref="InTile"/> hands a tile (or a leaf's stand-in) its trees in its own frame.
/// A leaf draws only its own trees (#2879): its stand-in's 1000 m square reaches into its neighbours, whose trees come too, as
/// <see cref="OsmTree.Own"/> false, so a kerb at the leaf's edge sees the avenue, but the neighbour draws them.
/// Earth positions (G2): placed through <see cref="GlobalPos"/>, never an LV95 store.
/// </summary>
public static class StreetTrees
{
    public const string ResourceName = "street_trees.tsv.gz";

    private static readonly Lazy<Index> Loaded = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Whether street trees are planted at all, OSM's and the kerb fill (off for before shots: <c>--no-streettrees</c>).</summary>
#if GODOT
    public static bool Enabled { get; set; } = !CmdArgs.Has("--no-streettrees");
#else
    public static bool Enabled { get; set; } = true;   // the unit tests (no command line there)
#endif

    /// <summary>The OSM trees whose foot lies in a tile (or a leaf's stand-in), in its frame (x east, z south); empty for most.</summary>
    public static IReadOnlyList<OsmTree> InTile(TileId id)
    {
        if (!Enabled) return Array.Empty<OsmTree>();
        var index = Loaded.Value;
        return index.Rows.Count == 0 ? Array.Empty<OsmTree>() : index.InTile(id);
    }

    /// <summary>The trees in a tile, from a list of its own (the unit tests'; the game's is <see cref="InTile"/>).</summary>
    public static IReadOnlyList<OsmTree> InTile(IReadOnlyList<StreetTreeRecord> rows, TileId id) => new Index(rows.ToList()).InTile(id);

    private sealed class Index
    {
        /// <summary>
        /// The trees of a tile, or of a leaf and its eight neighbours inside its stand-in's square: a leaf's own are drawn, the
        /// neighbours' are <see cref="OsmTree.Own"/> false (drawn by their leaf; here they only keep the kerb fill off).
        /// </summary>
        public IReadOnlyList<OsmTree> InTile(TileId id)
        {
            var cells = new List<(int[] Cell, bool Own)>();
            if (Leaves.LeafStandIn.TryLeaf(id, out var leaf))
            {
                if (ByLeaf.TryGetValue(leaf, out var mine)) cells.Add((mine, true));
                foreach (var key in leaf.Neighbours())
                    if (ByLeaf.TryGetValue(key, out var cell)) cells.Add((cell, false));
            }
            else if (ByTile.TryGetValue(id, out var cell)) cells.Add((cell, true));
            if (cells.Count == 0) return Array.Empty<OsmTree>();
            var list = new List<OsmTree>();
            foreach (var (cell, own) in cells)
                foreach (int i in cell)
                {
                    var (x, _, z) = Places[i].InTile(id);
                    if (x < 0 || x >= ChunkFormat.TileSizeM || z < 0 || z >= ChunkFormat.TileSizeM) continue;
                    var r = Rows[i];
                    list.Add(new OsmTree((float)x, (float)z, r.Species, r.Height, r.Row, own));
                }
            return list;
        }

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
