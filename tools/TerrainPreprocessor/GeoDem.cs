using System.Globalization;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// An elevation model anywhere on Earth for the cube build (#2195, Ontario P1): float32 GeoTIFFs in their own grid (an
/// <see cref="ISourceProjection"/>: transverse Mercator, Lambert conformal conic, ...), heights above the grid's sea
/// level (<see cref="ISourceProjection.SeaLevel"/>, EGM2008 unless the source states better). Unlike
/// <see cref="ForeignDem"/> it knows nothing of LV95: a point is asked by latitude and longitude, and the source says
/// which leaves it covers by probing its own grid (<see cref="Leaves"/>).
///
/// <para>
/// <c>--geo-dem [GRID@]PATH[,dz]</c>: PATH a GeoTIFF or a folder of them; the grid is the files' EPSG code (geokeys) unless
/// GRID names it (<see cref="SourceCrs.Parse"/>), which a mislabelled source needs (the Ontario DTM's CSRS data labelled
/// EPSG:26917: <c>epsg:2958@DIR</c>). Readers are <see cref="TiffFloat"/>'s (tiled or striped, LZW/deflate, predictors);
/// decoded blocks in an LRU of <see cref="CacheBytes"/>.
/// </para>
/// </summary>
public sealed class GeoDem
{
    public ISourceProjection Crs { get; }
    public string Path { get; }
    public double OffsetZ { get; }
    public long CacheBytes = 1024L << 20;

    private sealed class Entry
    {
        public required TiffFloat Tiff;
        public double MinX, MinY, MaxX, MaxY;
    }

    private readonly List<Entry> _entries = new();
    private readonly object _gate = new();
    private readonly Dictionary<(int, int, int), (float[] Data, LinkedListNode<(int, int, int)> Node)> _cache = new();
    private readonly Dictionary<(int, int, int), Lazy<float[]>> _loading = new();
    private readonly LinkedList<(int, int, int)> _lru = new();
    private long _cachedBytes;

    public string Name => $"{Crs.Name} {System.IO.Path.GetFileName(Path.TrimEnd('/', '\\'))}{(OffsetZ != 0 ? $" dz {OffsetZ.ToString(CultureInfo.InvariantCulture)}" : "")}";

    public int FileCount => _entries.Count;

    public GeoDem(string path, ISourceProjection? crs = null, double offsetZ = 0)
    {
        Path = path;
        OffsetZ = offsetZ;
        var files = File.Exists(path) ? new[] { path }
            : Directory.EnumerateFiles(path, "*.tif", new EnumerationOptions { RecurseSubdirectories = true }).Where(f => !f.Contains(System.IO.Path.DirectorySeparatorChar + ".cache")).OrderBy(f => f, StringComparer.Ordinal).ToArray();
        int? epsg = null;
        foreach (var f in files)
        {
            var t = TiffFloat.Open(f);
            if (crs == null)
            {
                if (t.Epsg is not { } code) throw new InvalidDataException($"{f}: no EPSG code in its geokeys; name the grid (--geo-dem epsg:NNNN@PATH)");
                if (epsg != null && epsg != code) throw new InvalidDataException($"{f}: EPSG:{code}, but {epsg} before it in {path}: one grid per --geo-dem");
                epsg = code;
            }
            double hx = t.PixelX / 2, hy = t.PixelY / 2;
            _entries.Add(new Entry
            {
                Tiff = t,
                MinX = t.OriginX - hx, MaxX = t.OriginX + (t.Width - 0.5) * t.PixelX,
                MaxY = t.OriginY + hy, MinY = t.OriginY - (t.Height - 0.5) * t.PixelY,
            });
        }
        if (_entries.Count == 0) throw new FileNotFoundException($"no GeoTIFF in {path}");
        Crs = crs ?? SourceCrs.FromEpsg(epsg!.Value);
    }

    /// <summary><c>[GRID@]PATH[,dz]</c>, as <c>--geo-dem</c> takes it.</summary>
    public static GeoDem Parse(string spec)
    {
        ISourceProjection? crs = null;
        int at = spec.IndexOf('@');
        if (at > 0 && !spec[..at].Contains('/') && !spec[..at].Contains('\\'))
        {
            crs = SourceCrs.Parse(spec[..at]);
            spec = spec[(at + 1)..];
        }
        double dz = 0;
        int comma = spec.LastIndexOf(',');
        if (comma > 0 && double.TryParse(spec[(comma + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
        {
            dz = d;
            spec = spec[..comma];
        }
        return new GeoDem(spec, crs, dz);
    }

    /// <summary>The block a worker read last.</summary>
    public struct Cursor
    {
        internal int Entry, Bx, By;
        internal float[]? Data;
        public Cursor() { Entry = -1; }
    }

    /// <summary>
    /// The ellipsoidal height of the ground at a latitude and longitude (WGS84, degrees): the source's height there
    /// (bilinear; the nearest sample at a data edge), its dz, plus its sea level's undulation. NaN with no data.
    /// </summary>
    public double EllipsoidalHeight(double latDeg, double lonDeg, ref Cursor cur)
    {
        var (x, y) = Crs.FromLatLon(latDeg, lonDeg);
        double h = Sample(x, y, ref cur);
        return double.IsNaN(h) ? h : h + OffsetZ + Crs.SeaLevel.Undulation(latDeg, lonDeg);
    }

    /// <summary>The height above the source's sea level at a point of its grid, or NaN.</summary>
    public double Sample(double x, double y, ref Cursor cur)
    {
        int ei = Find(x, y, cur.Entry);
        if (ei < 0) return double.NaN;
        var t = _entries[ei].Tiff;
        double fx = (x - t.OriginX) / t.PixelX, fy = (t.OriginY - y) / t.PixelY;
        double gx = Math.Floor(fx), gy = Math.Floor(fy);
        fx -= gx; fy -= gy;
        int c = (int)gx, r = (int)gy;
        double h00 = At(ei, c, r, ref cur), h10 = At(ei, c + 1, r, ref cur), h01 = At(ei, c, r + 1, ref cur), h11 = At(ei, c + 1, r + 1, ref cur);
        if (double.IsNaN(h00) || double.IsNaN(h10) || double.IsNaN(h01) || double.IsNaN(h11))
        {
            // at a data or file edge: the nearest sample (a neighbouring file's for a cell past this one's edge)
            double xn = t.OriginX + Math.Round((x - t.OriginX) / t.PixelX) * t.PixelX, yn = t.OriginY - Math.Round((t.OriginY - y) / t.PixelY) * t.PixelY;
            int en = Find(xn, yn, ei);
            if (en < 0) return double.NaN;
            var tn = _entries[en].Tiff;
            return At(en, (int)Math.Round((xn - tn.OriginX) / tn.PixelX), (int)Math.Round((tn.OriginY - yn) / tn.PixelY), ref cur);
        }
        return (h00 * (1 - fx) + h10 * fx) * (1 - fy) + (h01 * (1 - fx) + h11 * fx) * fy;
    }

    private double At(int ei, int col, int row, ref Cursor cur)
    {
        var t = _entries[ei].Tiff;
        if ((uint)col >= (uint)t.Width || (uint)row >= (uint)t.Height) return double.NaN;
        int bx = col / t.BlockW, by = row / t.BlockH;
        if (cur.Entry != ei || cur.Bx != bx || cur.By != by || cur.Data == null)
        {
            cur.Entry = ei; cur.Bx = bx; cur.By = by;
            cur.Data = Block(ei, bx, by);
        }
        float h = cur.Data[(row - by * t.BlockH) * t.BlockW + (col - bx * t.BlockW)];
        return float.IsNaN(h) || (t.NoData is { } nd && h == nd) || h < -1000 || h > 9000 ? double.NaN : h;
    }

    private int Find(double x, double y, int hint)
    {
        if (hint >= 0 && Inside(_entries[hint], x, y)) return hint;
        for (int i = 0; i < _entries.Count; i++)
            if (Inside(_entries[i], x, y)) return i;
        return -1;
    }

    private static bool Inside(Entry e, double x, double y) => x >= e.MinX && x < e.MaxX && y > e.MinY && y <= e.MaxY;

    private float[] Block(int ei, int bx, int by)
    {
        var key = (ei, bx, by);
        Lazy<float[]> lazy;
        lock (_gate)
        {
            if (_cache.TryGetValue(key, out var hit))
            {
                _lru.Remove(hit.Node);
                _lru.AddFirst(hit.Node);
                return hit.Data;
            }
            if (!_loading.TryGetValue(key, out lazy!))
                _loading[key] = lazy = new Lazy<float[]>(() => _entries[ei].Tiff.ReadBlock(bx, by));
        }
        var data = lazy.Value;
        lock (_gate)
        {
            _loading.Remove(key);
            if (!_cache.ContainsKey(key))
            {
                _cache[key] = (data, _lru.AddFirst(key));
                _cachedBytes += data.Length * 4L;
                while (_cachedBytes > CacheBytes && _lru.Count > 1)
                {
                    var old = _lru.Last!.Value;
                    _lru.RemoveLast();
                    _cachedBytes -= _cache[old].Data.Length * 4L;
                    _cache.Remove(old);
                }
            }
        }
        return data;
    }

    /// <summary>
    /// The leaves this source covers, read in its own grid (the plan's "each source states its coverage through its
    /// projection"): a probe every <paramref name="probeM"/> metres of the grid where the data has a height, each giving
    /// the leaf it falls in, kept when it lies in <paramref name="box"/> (S, W, N, E degrees) if one is given. Block by
    /// block, so each block is decoded once.
    /// </summary>
    public HashSet<CubeKey> Leaves(int level, (double S, double W, double N, double E)? box = null, double probeM = 50)
    {
        var keys = new HashSet<CubeKey>();
        var gate = new object();
        for (int ei = 0; ei < _entries.Count; ei++)
        {
            var t = _entries[ei].Tiff;
            int step = Math.Max(1, (int)Math.Round(probeM / t.PixelX));
            int e = ei;
            Parallel.For(0, t.BlocksAcross * t.BlocksDown, b =>
            {
                int bx = b % t.BlocksAcross, by = b / t.BlocksAcross;
                var local = new HashSet<CubeKey>();
                float[]? data = null;
                // probes on the file's own lattice of every step-th pixel, so blocks agree on where they are
                int c0 = bx * t.BlockW, r0 = by * t.BlockH;
                int cFirst = (c0 + step - 1) / step * step, rFirst = (r0 + step - 1) / step * step;
                for (int r = rFirst; r < Math.Min(r0 + t.BlockH, t.Height); r += step)
                    for (int c = cFirst; c < Math.Min(c0 + t.BlockW, t.Width); c += step)
                    {
                        data ??= t.ReadBlock(bx, by);
                        float h = data[(r - r0) * t.BlockW + (c - c0)];
                        if (float.IsNaN(h) || (t.NoData is { } nd && h == nd) || h < -1000 || h > 9000) continue;
                        var (lat, lon) = Crs.ToLatLon(t.OriginX + c * t.PixelX, t.OriginY - r * t.PixelY);
                        if (box is { } q && (lat < q.S || lat > q.N || lon < q.W || lon > q.E)) continue;
                        local.Add(CubeKey.FromLatLon(lat, lon, level));
                    }
                if (local.Count > 0) lock (gate) keys.UnionWith(local);
            });
        }
        return keys;
    }
}
