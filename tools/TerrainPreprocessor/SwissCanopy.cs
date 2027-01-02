using System.Globalization;
using System.Text.RegularExpressions;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// What stands on the ground in Switzerland (#3565, docs/notes/tools/swiss-canopy.md): swissSURFACE3D's raster (0.5 m, everything) minus
/// swissALTI3D (0.5 m, bare ground), both on the same LV95 cells. One 1 km tile is subtracted once and kept (16 MB of canopy and 16 MB of ground), the
/// last <see cref="Capacity"/> of them. Reads are thread-safe. The files are downloads, so input: a name that is not swisstopo's pattern is
/// skipped, and a raster that is not the 2000 x 2000 LV95 tile its name says is refused.
/// </summary>
public sealed class SwissCanopy : IDisposable
{
    public const int Cells = 2000;

    private const long MaxFileBytes = 64L << 20;

    /// <summary>Tiles kept: ~32 MB each.</summary>
    private const int Capacity = 30;

    private static readonly Regex Name = new(@"^swisssurface3d-raster_(\d{4})_(\d{4})-(\d{4})_0\.5_2056_5728\.tif$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private sealed record Tile(float[] Canopy, float[] Ground);

    private readonly Dictionary<TileId, (int Year, string Path)> _files = new();
    private readonly SwissAltiSource _ground;
    private readonly object _gate = new();
    private readonly Dictionary<TileId, (Lazy<Tile?> Data, long Used)> _loaded = new();
    private long _clock;

    public SwissCanopy(string dsmDir, IReadOnlyList<string> altiDirs, string cacheDir)
    {
        if (!Directory.Exists(dsmDir)) throw new DirectoryNotFoundException($"no swissSURFACE3D folder: {dsmDir}");
        foreach (var path in Directory.EnumerateFiles(dsmDir, "*.tif"))
            if (Name.Match(Path.GetFileName(path)) is { Success: true } m)
            {
                int year = Int(m.Groups[1].Value);
                var id = new TileId(Int(m.Groups[2].Value), Int(m.Groups[3].Value));
                if (!_files.TryGetValue(id, out var have) || year > have.Year) _files[id] = (year, path);
            }
        _ground = new SwissAltiSource(altiDirs, cacheDir) { Capacity = 8 };
    }

    public int TileCount => _files.Count;

    private static int Int(string s) => int.Parse(s, CultureInfo.InvariantCulture);

    public bool Covers(double e, double n) => TileAt(Cell(e), Cell(n)) is { } id && _files.ContainsKey(id) && _ground.Has(id);

    /// <summary>Metres above the ground in the cell under an LV95 point; NaN where either source has nothing.</summary>
    public float Height(double e, double n) => At(Cell(e), Cell(n), ground: false);

    /// <summary>The highest of the 3 x 3 cells round a point: a crown's top on a lattice coarser than the raster.</summary>
    public float Top(double e, double n)
    {
        long c = Cell(e), r = Cell(n);
        float top = float.NaN;
        for (long dr = -1; dr <= 1; dr++)
            for (long dc = -1; dc <= 1; dc++)
            {
                float h = At(c + dc, r + dr, ground: false);
                if (!float.IsNaN(h) && !(h <= top)) top = h;
            }
        return top;
    }

    /// <summary>The ground's slope in degrees over 4 m, from swissALTI3D itself (no leaf edge in it); NaN without data.</summary>
    public double SlopeDeg(double e, double n)
    {
        long c = Cell(e), r = Cell(n);
        double dx = (At(c + 4, r, true) - At(c - 4, r, true)) / 4.0, dy = (At(c, r + 4, true) - At(c, r - 4, true)) / 4.0;
        return Math.Atan(Math.Sqrt(dx * dx + dy * dy)) * 180 / Math.PI;
    }

    /// <summary>
    /// How rough the surface is round a point: the median of |4h - its four neighbours| over 3.5 x 3.5 m. A crown's is about 1.2 m, a roof's
    /// under 0.1 m (Sion, tile 2596-1119): it tells a tree from a building no footprint knows, whatever the building's height.
    /// </summary>
    public double Roughness(double e, double n)
    {
        long c = Cell(e), r = Cell(n);
        Span<float> v = stackalloc float[49];
        int k = 0;
        for (long dr = -3; dr <= 3; dr++)
            for (long dc = -3; dc <= 3; dc++)
            {
                float lap = Math.Abs(4 * At(c + dc, r + dr, false) - At(c + dc - 1, r + dr, false) - At(c + dc + 1, r + dr, false)
                    - At(c + dc, r + dr - 1, false) - At(c + dc, r + dr + 1, false));
                if (!float.IsNaN(lap)) v[k++] = lap;
            }
        if (k == 0) return double.NaN;
        v[..k].Sort();
        return v[k / 2];
    }

    /// <summary>Half-metre cells counted from LV95's origin, east and north.</summary>
    private static long Cell(double m) => (long)Math.Floor(m * 2);

    private static TileId? TileAt(long c, long r) => c < 0 || r < 0 || c > 10_000_000 || r > 10_000_000 ? null : new TileId((int)(c / Cells), (int)(r / Cells));

    private float At(long c, long r, bool ground)
    {
        if (TileAt(c, r) is not { } id || Load(id) is not { } t) return float.NaN;
        int col = (int)(c % Cells), row = Cells - 1 - (int)(r % Cells);
        return (ground ? t.Ground : t.Canopy)[row * Cells + col];
    }

    [ThreadStatic] private static (SwissCanopy? Owner, TileId Id, Tile? Data) _last;

    private Tile? Load(TileId id)
    {
        if (ReferenceEquals(_last.Owner, this) && _last.Id == id) return _last.Data;
        Lazy<Tile?> lazy;
        lock (_gate)
        {
            if (_loaded.TryGetValue(id, out var hit)) lazy = hit.Data;
            else
            {
                if (_loaded.Count >= Capacity) _loaded.Remove(_loaded.MinBy(kv => kv.Value.Used).Key);
                lazy = new Lazy<Tile?>(() => Read(id));
            }
            _loaded[id] = (lazy, ++_clock);
        }
        var data = lazy.Value;
        _last = (this, id, data);
        return data;
    }

    private Tile? Read(TileId id)
    {
        if (!_files.TryGetValue(id, out var file) || _ground.Grid(id) is not { } ground) return null;
        if (new FileInfo(file.Path).Length > MaxFileBytes) throw new InvalidDataException($"{file.Path}: larger than a swissSURFACE3D tile can be");
        using var tif = TiffFloat.Open(file.Path);
        if (tif.Width != Cells || tif.Height != Cells || tif.SampleBytes != 4 || tif.BlockW is < 1 or > 4096 || tif.BlockH is < 1 or > 4096
            || tif.Epsg is { } epsg && epsg != 2056 || Math.Abs(tif.PixelX - 0.5) > 1e-6 || Math.Abs(Math.Abs(tif.PixelY) - 0.5) > 1e-6
            || Math.Abs(tif.OriginX - (id.E * 1000 + 0.25)) > 0.3 || Math.Abs(tif.OriginY - (id.N * 1000 + 999.75)) > 0.3)
            throw new InvalidDataException($"{file.Path}: not the 0.5 m LV95 tile {id.E}-{id.N} its name says");
        var canopy = new float[Cells * Cells];
        for (int by = 0; by < tif.BlocksDown; by++)
            for (int bx = 0; bx < tif.BlocksAcross; bx++)
            {
                var block = tif.ReadBlock(bx, by);
                int r1 = Math.Min(tif.BlockH, Cells - by * tif.BlockH), c1 = Math.Min(tif.BlockW, Cells - bx * tif.BlockW);
                for (int r = 0; r < r1; r++)
                    for (int c = 0; c < c1; c++)
                    {
                        float s = block[r * tif.BlockW + c];
                        int k = (by * tif.BlockH + r) * Cells + bx * tif.BlockW + c;
                        float g = ground[k];
                        // no height of Switzerland is outside 0..5000 m: a nodata value under any name, or a damaged file
                        canopy[k] = s is > 0 and < 5000 && g is > 0 and < 5000 ? s - g : float.NaN;
                    }
            }
        return new Tile(canopy, ground);
    }

    public void Dispose()
    {
        lock (_gate) _loaded.Clear();
        _last = default;
    }
}
