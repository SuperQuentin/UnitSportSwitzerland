using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Where the cover's rings are stamped (#1507, G2 B3 PR 5a): a ring of an LV95 source (E, N and its own height,
/// closed) and its class, onto every lattice vertex it covers, by <see cref="CoverExtractor.Stamped"/>'s rule:
/// <see cref="CoverExtractor"/>'s LV95 tiles, or a work frame's leaves (<see cref="FrameCoverSpace"/>).
/// </summary>
public interface ICoverSpace
{
    void Stamp(GeoPackageReader.Ring ring, CoverClass cls);
}

/// <summary>
/// Rasterises every swissTLM3D area layer onto each tile's vertex lattice, then populates
/// it: random scatter in the wooded classes, a planting grid in orchards and nurseries,
/// and the surveyed positions of TLM's individual trees.
/// </summary>
public sealed class CoverExtractor
{
    private readonly string _gpkgPath;

    public CoverExtractor(string gpkgPath) => _gpkgPath = gpkgPath;

    public Dictionary<TileId, byte[]> Cover { get; } = new();
    public Dictionary<TileId, List<TreeInstance>> Trees { get; } = new();
    public int PolygonCount { get; private set; }
    public int TrafficAreaCount { get; private set; }

    /// <summary>Rings rasterised per source layer, for the run summary.</summary>
    public Dictionary<string, int> LayerRings { get; } = new();

    public int SurveyedTrees { get; private set; }
    public int PlantedTrees { get; private set; }
    public int ScatteredTrees { get; private set; }

    public readonly record struct TreeInstance(float X, float Y, float Z, float Height, byte Kind);

    /// <summary>
    /// Tree appearance, shared with <c>ChunkNode.SetTrees</c>: 0 conifer, 1 shrub,
    /// 2 fruit tree (orchard rows), 3 solitary broadleaf (TLM's surveyed single trees).
    /// </summary>
    private const byte KindConifer = 0, KindShrub = 1, KindFruit = 2, KindSolitary = 3;

    /// <summary>
    /// Per-tile mask of cells occupied by a road, rail or portal corridor. Trees are not
    /// planted there — TLM's forest polygons cover the whole wood including the road cut
    /// through it, so without this a tunnel mouth ends up behind a wall of trees growing
    /// in the carriageway.
    /// </summary>
    public Dictionary<TileId, bool[]> RoadMask { get; } = new();

    public void Extract(IReadOnlyCollection<TileId> tiles, Func<double, double, double?> heightOf)
    {
        foreach (var t in tiles)
            Cover[t] = new byte[CoverFormat.Size * CoverFormat.Size];

        // no margin: an area or a tree that touches no wanted tile draws on none
        var region = new TileRegion(tiles);

        using var conn = GeoPackageReader.Open(_gpkgPath);
        RasteriseLayers(conn, new Lv95CoverSpace(this), region);

        ScatterTrees(tiles, heightOf);
        PlantRows(tiles, heightOf);
        AddSurveyedTrees(conn, heightOf, region);

        // the three passes each ask for a list up front; drop the tiles that stayed bare
        foreach (var id in Trees.Where(kv => kv.Value.Count == 0).Select(kv => kv.Key).ToList())
            Trees.Remove(id);
    }

    /// <summary>
    /// The area layers, then the overrides, through a cover space (#1507: the LV95 tiles' lattice, or a work frame's
    /// leaves). Layers are rasterised in order of increasing specificity: what a human would name the ground wins over
    /// what grows on it. A car park stays last so it beats everything, and the pitch polygon beats the sports ground
    /// that contains it.
    /// </summary>
    public void RasteriseLayers(Microsoft.Data.Sqlite.SqliteConnection conn, ICoverSpace space, ISourceRegion region)
    {
        PolygonCount = Rasterise(conn, "tlm_bb_bodenbedeckung", CoverFormat.Parse, region, space);
        Rasterise(conn, "tlm_areale_nutzungsareal", CoverFormat.ParseLandUse, region, space);
        Rasterise(conn, "tlm_areale_freizeitareal", CoverFormat.ParseLeisure, region, space);
        Rasterise(conn, "tlm_bauten_sportbaute_ply", CoverFormat.ParseStructureArea, region, space);
        Rasterise(conn, "tlm_bauten_verkehrsbaute_ply", CoverFormat.ParseStructureArea, region, space);
        TrafficAreaCount = Rasterise(conn, "tlm_areale_verkehrsareal", CoverFormat.ParseTrafficArea, region, space);
        // hand-traced ground TLM does not map (docs/data/cover_overrides.json), last so it beats
        // every TLM layer; before the trees so an orchard it paves over is not planted
        if (OverridesPath != null) StampOverrides(OverridesPath, space);
    }

    /// <summary>
    /// What a vertex holding <paramref name="old"/> becomes when <paramref name="cls"/> is stamped on it: Water is never
    /// overwritten by a later, more specific layer.
    ///
    /// <para>
    /// The layers are stamped in order of increasing specificity, which is right for land use — an allotment inside a
    /// park should win. But a land-use polygon is an administrative boundary, not a ground surface, and several of them
    /// are drawn right across a river: the gravel extraction areas beside the Rhône at Riddes are mapped as Abbauareal
    /// over the water, which erased the river from the raster and left the Rhône rendering as a gap with a thin channel
    /// line through it. A quarry does not flow.
    /// </para>
    /// </summary>
    public static byte Stamped(byte old, CoverClass cls) =>
        (CoverClass)old == CoverClass.Water && cls != CoverClass.Water ? old : (byte)cls;

    /// <summary>JSON file of hand-traced cover polygons, or null for none.</summary>
    public string? OverridesPath { get; init; }

    /// <summary>
    /// Adds one tree to a tile after <see cref="Extract"/> has run: the car park planters (#499) are
    /// only known once the network stage has written its islands, which happens after this stage's
    /// own passes. The tile may have had no trees at all, so the list is created on demand.
    /// </summary>
    public void AddTree(TileId id, TreeInstance tree)
    {
        if (!Trees.TryGetValue(id, out var list)) Trees[id] = list = new List<TreeInstance>();
        list.Add(tree);
        PlantedTrees++;
    }

    /// <summary>
    /// Stamps the override polygons: <c>{"polygons":[{"cover":"ParkingPrivate","ring":[[E,N],...]}]}</c>
    /// in LV95. Rings off the batch's tiles fall away in <see cref="MarkIn"/>, which also keeps Water.
    /// </summary>
    private void StampOverrides(string path, ICoverSpace space)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        int rings = 0;
        foreach (var poly in doc.RootElement.GetProperty("polygons").EnumerateArray())
        {
            var cls = Enum.Parse<CoverClass>(poly.GetProperty("cover").GetString()!);
            var xyz = new List<double>();
            foreach (var p in poly.GetProperty("ring").EnumerateArray())
                xyz.AddRange(new[] { p[0].GetDouble(), p[1].GetDouble(), 0.0 });
            // close it: the scanline walks edges i -> i+1
            if (xyz[0] != xyz[^3] || xyz[1] != xyz[^2]) xyz.AddRange(new[] { xyz[0], xyz[1], 0.0 });
            space.Stamp(new GeoPackageReader.Ring(xyz.ToArray()), cls);
            rings++;
        }
        LayerRings["cover_overrides"] = rings;
    }

    /// <summary>
    /// Rasterises one polygonal layer, mapping its <c>objektart</c> through the supplied
    /// classifier. Returns the number of rings drawn.
    /// </summary>
    private int Rasterise(Microsoft.Data.Sqlite.SqliteConnection conn, string layer,
        Func<string?, CoverClass> classify, ISourceRegion region, ICoverSpace space)
    {
        int rings = 0;
        foreach (var reader in GeoPackageReader.TileRows(conn, layer, new[] { "objektart" }, region))
        {
            var cls = classify(reader.IsDBNull(0) ? null : reader.GetString(0));
            if (cls == CoverClass.Open || reader.IsDBNull(1)) continue;

            foreach (var ring in GeoPackageReader.ParsePolygons((byte[])reader.GetValue(1)))
            {
                rings++;
                space.Stamp(ring, cls);
            }
        }

        LayerRings[layer] = LayerRings.GetValueOrDefault(layer) + rings;
        return rings;
    }

    /// <summary>The LV95 tiles' cover space: the scanline below on the 1 m grid, into <see cref="Cover"/>.</summary>
    private sealed class Lv95CoverSpace(CoverExtractor x) : ICoverSpace
    {
        public void Stamp(GeoPackageReader.Ring ring, CoverClass cls) => x.Rasterise(ring, cls);
    }

    /// <summary>
    /// Scanline fill of one ring onto every tile lattice it touches. Rings are in map
    /// coordinates; each sample point is a terrain vertex, so cover and height line up
    /// index-for-index.
    /// </summary>
    private void Rasterise(GeoPackageReader.Ring ring, CoverClass cls)
    {
        int n = ring.Count;
        if (n < 4) return;

        double minE = double.MaxValue, maxE = double.MinValue;
        double minN = double.MaxValue, maxN = double.MinValue;
        for (int i = 0; i < n; i++)
        {
            double x = ring.Xyz[i * 3], y = ring.Xyz[i * 3 + 1];
            if (x < minE) minE = x;
            if (x > maxE) maxE = x;
            if (y < minN) minN = y;
            if (y > maxN) maxN = y;
        }

        double spacing = ChunkFormat.SpacingM;
        var xs = new List<double>(16);

        // walk sample rows (constant north) across the polygon's vertical extent
        double startN = Math.Floor(minN / spacing) * spacing;
        for (double sampleN = startN; sampleN <= maxN; sampleN += spacing)
        {
            xs.Clear();
            for (int i = 0; i < n - 1; i++)
            {
                double y0 = ring.Xyz[i * 3 + 1], y1 = ring.Xyz[(i + 1) * 3 + 1];
                if (y0 == y1) continue;
                // half-open test avoids double-counting shared vertices
                if (sampleN < Math.Min(y0, y1) || sampleN >= Math.Max(y0, y1)) continue;
                double x0 = ring.Xyz[i * 3], x1 = ring.Xyz[(i + 1) * 3];
                xs.Add(x0 + (sampleN - y0) / (y1 - y0) * (x1 - x0));
            }
            if (xs.Count < 2) continue;
            xs.Sort();

            for (int k = 0; k + 1 < xs.Count; k += 2)
            {
                double spanStart = Math.Ceiling(xs[k] / spacing) * spacing;
                for (double sampleE = spanStart; sampleE <= xs[k + 1]; sampleE += spacing)
                    Mark(sampleE, sampleN, cls);
            }
        }
    }

    /// <summary>
    /// Stamps one lattice vertex. A vertex on a tile boundary belongs to TWO tiles (four at
    /// a corner) because the edge row/column is shared, but <see cref="TileId.FromLv95"/>
    /// can only name one of them. Marking only that one leaves the neighbour's edge row
    /// unclassified, and since the water surface needs all four corners of a quad to be
    /// water, every tile seam that a river or lake crosses opens a 4 m gap.
    /// </summary>
    private void Mark(double e, double n, CoverClass cls)
    {
        int te = (int)Math.Floor(e / ChunkFormat.TileSizeM);
        int tn = (int)Math.Floor(n / ChunkFormat.TileSizeM);

        MarkIn(new TileId(te, tn), e, n, cls);
        // the west neighbour shares this vertex as its last column, the south neighbour as
        // its first row (row 0 is the north edge)
        MarkIn(new TileId(te - 1, tn), e, n, cls);
        MarkIn(new TileId(te, tn - 1), e, n, cls);
        MarkIn(new TileId(te - 1, tn - 1), e, n, cls);
    }

    private void MarkIn(TileId tile, double e, double n, CoverClass cls)
    {
        if (!Cover.TryGetValue(tile, out var cells)) return;

        double fc = (e - tile.MinE) / ChunkFormat.SpacingM;
        double fr = (tile.MaxN - n) / ChunkFormat.SpacingM;
        int col = (int)Math.Round(fc), row = (int)Math.Round(fr);
        if ((uint)col >= CoverFormat.Size || (uint)row >= CoverFormat.Size) return;
        // reject positions that only round onto this tile's lattice from outside it
        if (Math.Abs(fc - col) > 0.01 || Math.Abs(fr - row) > 0.01) return;

        int index = row * CoverFormat.Size + col;
        cells[index] = Stamped(cells[index], cls);
    }

    /// <summary>
    /// Places trees on a jittered grid whose spacing comes from the class density, so
    /// forests look natural rather than gridded while staying deterministic per tile.
    /// </summary>
    private void ScatterTrees(IReadOnlyCollection<TileId> tiles, Func<double, double, double?> heightOf)
    {
        foreach (var tile in tiles)
        {
            var cells = Cover[tile];
            var list = TreeList(tile);
            // deterministic per tile so re-runs produce identical output
            var rng = new Random(tile.E * 73856093 ^ tile.N * 19349663);

            for (int row = 0; row < CoverFormat.Size; row++)
                for (int col = 0; col < CoverFormat.Size; col++)
                {
                    int cell = row * CoverFormat.Size + col;
                    var cls = (CoverClass)cells[cell];
                    if (!CoverFormat.IsWooded(cls)) continue;
                    if (RoadMask.TryGetValue(tile, out var blocked) && blocked[cell]) continue;

                    float perCell = ScatterChance(cls, 1);
                    if (rng.NextDouble() > perCell) continue;

                    double e = tile.MinE + col * ChunkFormat.SpacingM + (rng.NextDouble() - 0.5) * 2.0;
                    double n = tile.MaxN - row * ChunkFormat.SpacingM + (rng.NextDouble() - 0.5) * 2.0;
                    double? h = heightOf(e, n);
                    if (h == null) continue;

                    var (height, kind) = ScatterTree(cls, rng);
                    list.Add(new TreeInstance(
                        (float)(e - tile.MinE), (float)h.Value, (float)(tile.MaxN - n), height, kind));
                    ScatteredTrees++;
                }
        }
    }

    // ---- the trees' rules, one copy for the LV95 tiles and the cube's leaves (#1507, G2 B3 PR 5b) -------------

    /// <summary>
    /// The chance a lattice vertex of <paramref name="areaM2"/> square metres holds a scattered tree: the class's density
    /// per hectare times 0.0004 a square metre, as the LV95 build has always taken it on its 1 m vertices (the factor is
    /// the 2 m cells of an older grid's; the density the game shows is its result, and the leaves keep it per area).
    /// </summary>
    public static float ScatterChance(CoverClass cls, double areaM2) => CoverFormat.TreeDensity(cls) * 0.0004f * (float)areaM2;

    /// <summary>A scattered tree's height and kind, from the generator after its chance and its jitter.</summary>
    public static (float Height, byte Kind) ScatterTree(CoverClass cls, Random rng)
    {
        float height = cls switch
        {
            CoverClass.Forest => 14f + (float)rng.NextDouble() * 10f,
            CoverClass.OpenForest => 10f + (float)rng.NextDouble() * 8f,
            CoverClass.Woodland => 7f + (float)rng.NextDouble() * 6f,
            _ => 2.5f + (float)rng.NextDouble() * 2f,
        };
        return (height, cls == CoverClass.Shrub ? KindShrub : KindConifer);
    }

    /// <summary>A scattered tree's jitter, metres either way of its vertex.</summary>
    public const double ScatterJitterM = 1.0;

    /// <summary>
    /// A planted row tree: a little wobble, well under the row spacing, so the grid reads as planted rather than as a
    /// texture (metres, the same east and south), and its height.
    /// </summary>
    public static (float Jitter, float Height) RowTree(CoverClass cls, Random rng)
    {
        float jitter = (float)((rng.NextDouble() - 0.5) * 0.6);
        float height = cls == CoverClass.Orchard ? 3.4f + (float)rng.NextDouble() * 1.4f : 2.2f + (float)rng.NextDouble() * 1.0f;
        return (jitter, height);
    }

    /// <summary>
    /// A surveyed tree's height: TLM has none, so it varies deterministically from the LV95 position (the source's own
    /// coordinates, so both builds grow the same tree) and an avenue is not a row of clones.
    /// </summary>
    public static float SurveyedHeight(double e, double n)
    {
        var rng = new Random((int)(e * 4) ^ ((int)(n * 4) << 8));
        return 9f + (float)rng.NextDouble() * 7f;
    }

    public const byte KindFruitTree = KindFruit, KindSolitaryTree = KindSolitary, KindConiferTree = KindConifer, KindShrubTree = KindShrub;

    private List<TreeInstance> TreeList(TileId tile)
    {
        if (!Trees.TryGetValue(tile, out var list)) Trees[tile] = list = new List<TreeInstance>();
        return list;
    }

    /// <summary>
    /// Plants orchards and nurseries on a regular grid. These are cultivated rows, and a
    /// random scatter at the same density reads as scrub — the layout is the whole point.
    /// The grid is anchored to world coordinates so it stays continuous across tile seams.
    /// </summary>
    private void PlantRows(IReadOnlyCollection<TileId> tiles, Func<double, double, double?> heightOf)
    {
        foreach (var tile in tiles)
        {
            var cells = Cover[tile];
            var list = TreeList(tile);
            var rng = new Random(tile.E * 40503 ^ tile.N * 12289);
            RoadMask.TryGetValue(tile, out var blocked);

            foreach (var cls in new[] { CoverClass.Orchard, CoverClass.Nursery })
            {
                double step = CoverFormat.PlantingSpacing(cls);
                double startE = Math.Ceiling(tile.MinE / step) * step;
                double startN = Math.Ceiling(tile.MinN / step) * step;

                for (double e = startE; e < tile.MinE + ChunkFormat.TileSizeM; e += step)
                    for (double n = startN; n < tile.MinN + ChunkFormat.TileSizeM; n += step)
                    {
                        int col = (int)Math.Round((e - tile.MinE) / ChunkFormat.SpacingM);
                        int row = (int)Math.Round((tile.MaxN - n) / ChunkFormat.SpacingM);
                        if ((uint)col >= CoverFormat.Size || (uint)row >= CoverFormat.Size) continue;

                        int cell = row * CoverFormat.Size + col;
                        if ((CoverClass)cells[cell] != cls) continue;
                        if (blocked != null && blocked[cell]) continue;

                        double? h = heightOf(e, n);
                        if (h == null) continue;

                        var (jitter, height) = RowTree(cls, rng);
                        list.Add(new TreeInstance(
                            (float)(e - tile.MinE) + jitter, (float)h.Value,
                            (float)(tile.MaxN - n) + jitter, height, KindFruit));
                        PlantedTrees++;
                    }
            }
        }
    }

    /// <summary>
    /// TLM surveys single trees outside the forest — in villages, along field boundaries
    /// and beside roads — as <c>tlm_bb_einzelbaum</c>. These are real positions rather than
    /// a scatter, and they are what makes open farmland stop looking like a bare heightmap.
    /// </summary>
    private void AddSurveyedTrees(Microsoft.Data.Sqlite.SqliteConnection conn,
        Func<double, double, double?> heightOf, TileRegion region)
    {
        foreach (var reader in GeoPackageReader.TileRows(conn, "tlm_bb_einzelbaum", new[] { "objektart" }, region))
        {
            if (reader.IsDBNull(1)) continue;
            foreach (var (e, n, _) in GeoPackageReader.ParsePoints((byte[])reader.GetValue(1)))
            {
                var tile = TileId.FromLv95(e, n);
                if (!Cover.ContainsKey(tile)) continue;

                int col = (int)Math.Round((e - tile.MinE) / ChunkFormat.SpacingM);
                int row = (int)Math.Round((tile.MaxN - n) / ChunkFormat.SpacingM);
                if ((uint)col >= CoverFormat.Size || (uint)row >= CoverFormat.Size) continue;

                // our road ribbon is 2 m-quantised and a little wider than the real
                // carriageway, so a surveyed roadside tree can still land on it
                if (RoadMask.TryGetValue(tile, out var blocked)
                    && blocked[row * CoverFormat.Size + col]) continue;

                double? h = heightOf(e, n);
                if (h == null) continue;

                TreeList(tile).Add(new TreeInstance(
                    (float)(e - tile.MinE), (float)h.Value, (float)(tile.MaxN - n), SurveyedHeight(e, n), KindSolitary));
                SurveyedTrees++;
            }
        }
    }
}
