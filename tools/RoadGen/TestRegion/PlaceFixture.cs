namespace UnitSport.Tools.RoadGen.TestRegion;

using System.Globalization;
using System.IO.Compression;
using System.Text;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Rewrite;

/// <summary>
/// A real place carried into a test region (#2324): its km tiles' raw roads as the road extractor left them (<c>roads_raw</c>, with
/// their keys), the OSM rows of those roads, the OSM nodes and motorway signs inside it, and its terrain simplified to a vertex every
/// <see cref="Stride"/> metres; one gzip file committed with the region (<c>RoadGen --extract-place</c> writes it from a built place).
/// The region moves it by whole km (its tiles keep their local coordinates) and lifts its heights onto its own ground.
/// Data: swisstopo swissALTI3D and swissTLM3D (open data, (c) swisstopo), OpenStreetMap (ODbL, (c) OpenStreetMap contributors).
/// </summary>
public sealed class PlaceFixture
{
    private const string Magic = "UPLC";
    private const int Version = 1;

    public required string Name { get; init; }
    /// <summary>The place's south-west km tile and its size in km tiles.</summary>
    public required int MinTileE { get; init; }
    public required int MinTileN { get; init; }
    public required int TilesE { get; init; }
    public required int TilesN { get; init; }
    /// <summary>Metres between the kept terrain vertices (a divisor of 1000).</summary>
    public required int Stride { get; init; }
    /// <summary>Per tile: heights (m) on the coarse grid, row 0 north; the raw road file's bytes and its keys' text.</summary>
    public required Dictionary<TileId, (float[] Heights, byte[] Road, string? Keys)> Tiles { get; init; }
    /// <summary>The OSM overlay's rows of the place's roads (no header).</summary>
    public required List<string> OverlayRows { get; init; }
    /// <summary>The OSM nodes inside the place (no header).</summary>
    public required List<string> NodeRows { get; init; }
    /// <summary>The motorway signs inside the place (no header).</summary>
    public required List<string> SignRows { get; init; }

    /// <summary>Coarse vertices a side.</summary>
    public int Size => 1000 / Stride + 1;

    /// <summary>The place's terrain at an LV95 point of the place (its own coordinates), bilinear; null outside.</summary>
    public double? HeightAt(double e, double n)
    {
        var id = TileId.FromLv95(e, n);
        if (!Tiles.TryGetValue(id, out var t)) return null;
        double x = (e - id.E * 1000.0) / Stride, y = ((id.N + 1) * 1000.0 - n) / Stride;
        int c = Math.Clamp((int)Math.Floor(x), 0, Size - 2), r = Math.Clamp((int)Math.Floor(y), 0, Size - 2);
        double fx = Math.Clamp(x - c, 0, 1), fy = Math.Clamp(y - r, 0, 1);
        var g = t.Heights;
        return (g[r * Size + c] * (1 - fx) + g[r * Size + c + 1] * fx) * (1 - fy) + (g[(r + 1) * Size + c] * (1 - fx) + g[(r + 1) * Size + c + 1] * fx) * fy;
    }

    // ---- extracting from a built place --------------------------------------------------------------

    /// <summary>
    /// <c>RoadGen --extract-place NAME --chunks DIR --temp DIR --tiles E0-E1,N0-N1 --stride M --place-out FILE</c>: the place's fixture from
    /// a chunk directory (terrain) and its raw input (roads, overlay, nodes, signs). Lists where its motorways cross its edges.
    /// </summary>
    public static int Extract(string name, string chunks, string temp, int e0, int e1, int n0, int n1, int stride, string outPath, Action<string> log)
    {
        if (1000 % stride != 0) { log($"stride {stride}: a divisor of 1000"); return 1; }
        var inv = CultureInfo.InvariantCulture;
        int size = 1000 / stride + 1;
        var tiles = new Dictionary<TileId, (float[], byte[], string?)>();
        var uuids = new HashSet<string>(StringComparer.Ordinal);
        string rawDir = RawRoads.DirFor(temp);
        for (int e = e0; e <= e1; e++)
            for (int n = n0; n <= n1; n++)
            {
                var id = new TileId(e, n);
                ChunkGrid grid;
                using (var fs = File.OpenRead(Path.Combine(chunks, ChunkFormat.ChunkFileName(id)))) grid = ChunkCodec.Decode(fs);
                var h = new float[size * size];
                for (int r = 0; r < size; r++)
                    for (int c = 0; c < size; c++)
                        h[r * size + c] = (float)grid.HeightMetersAt(c * stride, r * stride);
                string roadPath = RawRoads.RoadPath(rawDir, id), keysPath = RawRoads.KeysPath(rawDir, id);
                byte[] road = File.Exists(roadPath) ? File.ReadAllBytes(roadPath) : [];
                string? keys = File.Exists(keysPath) ? File.ReadAllText(keysPath) : null;
                foreach (var line in (keys ?? "").Split('\n'))
                    if (line.Split('\t') is [var u, ..] && u.StartsWith('{')) uuids.Add(u);
                tiles[id] = (h, road, keys);
                if (road.Length > 0) Crossings(id, road, e0, e1, n0, n1, log);
            }
        double minE = e0 * 1000.0, maxE = (e1 + 1) * 1000.0, minN = n0 * 1000.0, maxN = (n1 + 1) * 1000.0;
        bool Inside(string[] f, int ei, int ni) => f.Length > Math.Max(ei, ni)
            && double.TryParse(f[ei], NumberStyles.Float, inv, out double pe) && double.TryParse(f[ni], NumberStyles.Float, inv, out double pn)
            && pe >= minE && pe < maxE && pn >= minN && pn < maxN;
        var overlay = Rows(Path.Combine(temp, "osm_overlay.tsv")).Where(r => r.Split('\t') is [var u, ..] && uuids.Contains(u)).ToList();
        var nodes = Rows(Path.Combine(temp, OsmNodesReader.FileName)).Where(r => Inside(r.Split('\t'), 2, 3)).ToList();
        var signs = Rows(Path.Combine(temp, "motorway_signs.tsv")).Where(r => Inside(r.Split('\t'), 1, 2)).ToList();
        var place = new PlaceFixture
        {
            Name = name, MinTileE = e0, MinTileN = n0, TilesE = e1 - e0 + 1, TilesN = n1 - n0 + 1, Stride = stride,
            Tiles = tiles, OverlayRows = overlay, NodeRows = nodes, SignRows = signs,
        };
        using (var fs = File.Create(outPath)) place.Write(fs);
        log(string.Create(inv, $"[extract-place] {name}: {tiles.Count} tiles at {stride} m, {uuids.Count} roads, {overlay.Count} OSM rows, {nodes.Count} nodes, {signs.Count} signs; {new FileInfo(outPath).Length / 1024} KiB in {outPath}"));
        return 0;
    }

    /// <summary>The data rows of a source file (no comment or header line).</summary>
    private static IEnumerable<string> Rows(string path)
    {
        if (!File.Exists(path)) yield break;
        bool header = false;
        foreach (var line in File.ReadLines(path))
        {
            if (line.StartsWith('#') || line.Length == 0) continue;
            if (!header) { header = true; continue; }
            yield return line;
        }
    }

    /// <summary>The ends of motorway and ramp pieces lying on the place's outer edge (where a region joins its motorways).</summary>
    private static void Crossings(TileId id, byte[] road, int e0, int e1, int n0, int n1, Action<string> log)
    {
        var tile = RoadCodec.Decode(new MemoryStream(road));
        foreach (var s in tile.Segments)
        {
            if (s.Class is not (RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp) || s.PointCount < 2) continue;
            foreach (int i in (ReadOnlySpan<int>)[0, s.PointCount - 1])
            {
                double e = id.E * 1000.0 + s.Points[i * 3], n = (id.N + 1) * 1000.0 - s.Points[i * 3 + 2];
                bool edge = Math.Abs(e - e0 * 1000.0) < 0.5 || Math.Abs(e - (e1 + 1) * 1000.0) < 0.5 || Math.Abs(n - n0 * 1000.0) < 0.5 || Math.Abs(n - (n1 + 1) * 1000.0) < 0.5;
                if (!edge) continue;
                int j = i == 0 ? 1 : s.PointCount - 2;
                double de = e - (id.E * 1000.0 + s.Points[j * 3]), dn = n - ((id.N + 1) * 1000.0 - s.Points[j * 3 + 2]);
                log(string.Create(CultureInfo.InvariantCulture,
                    $"  edge: {s.Class} {s.Flags} w {s.Width:F1} at {e:F1},{n:F1} y {s.Points[i * 3 + 1]:F1}, {(i == 0 ? "start" : "end")}, heading out {Math.Atan2(de, dn) * 180 / Math.PI:F0} deg"));
            }
        }
    }

    // ---- the file ----------------------------------------------------------------------------------

    public void Write(Stream output)
    {
        using var gz = new GZipStream(output, CompressionLevel.SmallestSize, leaveOpen: true);
        using var w = new BinaryWriter(gz, Encoding.UTF8);
        w.Write(Magic.ToCharArray());
        w.Write(Version);
        w.Write(Name);
        w.Write(MinTileE); w.Write(MinTileN); w.Write(TilesE); w.Write(TilesN); w.Write(Stride);
        foreach (var (id, (h, road, keys)) in Tiles.OrderBy(t => t.Key.E).ThenBy(t => t.Key.N))
        {
            w.Write(id.E); w.Write(id.N);
            // heights in cm, each a difference from the one before: smooth ground compresses well
            int prev = 0;
            foreach (float v in h)
            {
                int cm = (int)Math.Round(v * 100);
                w.Write7BitEncodedInt(ZigZag(cm - prev));
                prev = cm;
            }
            w.Write(road.Length); w.Write(road);
            w.Write(keys is not null);
            if (keys is not null) w.Write(keys);
        }
        WriteRows(w, OverlayRows);
        WriteRows(w, NodeRows);
        WriteRows(w, SignRows);
    }

    public static PlaceFixture Read(Stream input)
    {
        using var gz = new GZipStream(input, CompressionMode.Decompress, leaveOpen: true);
        using var r = new BinaryReader(gz, Encoding.UTF8);
        if (new string(r.ReadChars(4)) != Magic) throw new InvalidDataException("not a place fixture");
        int version = r.ReadInt32();
        if (version != Version) throw new InvalidDataException($"place fixture version {version}");
        string name = r.ReadString();
        int e0 = r.ReadInt32(), n0 = r.ReadInt32(), te = r.ReadInt32(), tn = r.ReadInt32(), stride = r.ReadInt32();
        int size = 1000 / stride + 1;
        var tiles = new Dictionary<TileId, (float[], byte[], string?)>();
        for (int k = 0; k < te * tn; k++)
        {
            var id = new TileId(r.ReadInt32(), r.ReadInt32());
            var h = new float[size * size];
            int prev = 0;
            for (int i = 0; i < h.Length; i++)
            {
                prev += UnZigZag(r.Read7BitEncodedInt());
                h[i] = prev / 100f;
            }
            byte[] road = r.ReadBytes(r.ReadInt32());
            string? keys = r.ReadBoolean() ? r.ReadString() : null;
            tiles[id] = (h, road, keys);
        }
        return new PlaceFixture
        {
            Name = name, MinTileE = e0, MinTileN = n0, TilesE = te, TilesN = tn, Stride = stride, Tiles = tiles,
            OverlayRows = ReadRows(r), NodeRows = ReadRows(r), SignRows = ReadRows(r),
        };
    }

    private static void WriteRows(BinaryWriter w, List<string> rows)
    {
        w.Write(rows.Count);
        foreach (var row in rows) w.Write(row);
    }

    private static List<string> ReadRows(BinaryReader r)
    {
        int n = r.ReadInt32();
        var rows = new List<string>(n);
        for (int i = 0; i < n; i++) rows.Add(r.ReadString());
        return rows;
    }

    private static int ZigZag(int v) => (v << 1) ^ (v >> 31);
    private static int UnZigZag(int v) => (int)((uint)v >> 1) ^ -(v & 1);
}
