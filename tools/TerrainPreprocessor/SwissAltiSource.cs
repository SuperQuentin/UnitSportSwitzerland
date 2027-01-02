using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// swissALTI3D for the cube tiler (#1443, G1): the tiles of one spacing (0.5 m, or the 2 m corridor of
/// #1507) as float metres (not the build's 7 cm quantisation), parsed once into <c>E_N.f32</c> files
/// (<c>E_N_2m.f32</c> at 2 m) in a cache directory, then held in an LRU of <see cref="Capacity"/> tiles
/// (16 MB each at 0.5 m, 1 MB at 2 m). Heights are LHN95; NaN where the tile has none.
/// </summary>
public sealed class SwissAltiSource
{
    /// <summary>Metres between cell centres: 0.5, or 2.</summary>
    public double Spacing { get; }

    /// <summary>Cells a side of a 1 km tile: 2000 at 0.5 m, 500 at 2 m.</summary>
    public int Cells { get; }

    private static readonly Regex Name = new(@"swissalti3d_\d{4}_(\d{4})-(\d{4})_(0\.5|2)_2056", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private readonly Dictionary<TileId, string> _files = new();
    private readonly string _cacheDir;
    private readonly object _gate = new();
    private readonly Dictionary<TileId, (Lazy<float[]> Data, long Used)> _loaded = new();
    private long _clock;

    public int Capacity { get; init; } = 300;

    public IReadOnlyCollection<TileId> Tiles => _files.Keys;

    public SwissAltiSource(IEnumerable<string> dirs, string cacheDir, double spacing = 0.5)
    {
        _cacheDir = cacheDir;
        Spacing = spacing;
        Cells = (int)Math.Round(1000 / spacing);
        string tag = spacing == 0.5 ? "0.5" : spacing.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Directory.CreateDirectory(cacheDir);
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var dir in dirs)
            foreach (var path in Directory.EnumerateFiles(dir, "*.xyz*", opts))
                if (Name.Match(Path.GetFileName(path)) is { Success: true } m && m.Groups[3].Value == tag)
                    _files[new TileId(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value))] = path; // the newest year last, by name order
    }

    public bool Has(TileId id) => _files.ContainsKey(id);

    /// <summary>The tile's heights, row 0 north, centres at MinE + s/2 + s·c, MaxN − s/2 − s·r (s the spacing); null with no source.</summary>
    public float[]? Grid(TileId id)
    {
        if (!_files.ContainsKey(id)) return null;
        Lazy<float[]> lazy;
        lock (_gate)
        {
            if (_loaded.TryGetValue(id, out var hit))
            {
                _loaded[id] = (hit.Data, ++_clock);
                lazy = hit.Data;
            }
            else
            {
                if (_loaded.Count >= Capacity)
                {
                    var oldest = _loaded.MinBy(kv => kv.Value.Used).Key;
                    _loaded.Remove(oldest);
                }
                lazy = new Lazy<float[]>(() => Load(id), LazyThreadSafetyMode.ExecutionAndPublication);
                _loaded[id] = (lazy, ++_clock);
            }
        }
        return lazy.Value;
    }

    private float[] Load(TileId id)
    {
        string cache = Path.Combine(_cacheDir, Spacing == 0.5 ? $"{id.E}_{id.N}.f32" : $"{id.E}_{id.N}_{Spacing:0.##}m.f32");
        var grid = new float[Cells * Cells];
        if (File.Exists(cache) && new FileInfo(cache).Length == grid.Length * 4L)
        {
            using var fs = File.OpenRead(cache);
            fs.ReadExactly(MemoryMarshal.AsBytes(grid.AsSpan()));
            return grid;
        }
        XyzParser.ParseFloat(File.ReadAllBytes(_files[id]), _files[id], id, grid, new byte[1 << 20], Spacing);
        string tmp = cache + ".tmp";
        using (var fs = File.Create(tmp)) fs.Write(MemoryMarshal.AsBytes(grid.AsSpan()));
        File.Move(tmp, cache, overwrite: true);
        return grid;
    }

    /// <summary>The tile a worker read last, so most samples skip the lookup.</summary>
    public struct Cursor
    {
        public TileId Id;
        public float[]? Grid;
        public bool Missing;
    }

    /// <summary>LHN95 height at an LV95 point, bilinear between the four nearest cells (the nearest alone at a data edge), or NaN.</summary>
    public double Sample(double e, double n, ref Cursor cur)
    {
        // at 0.5 m the same doubles as (e − 0.25)·2: dividing by a power of two is exact
        double half = Spacing / 2, gx = (e - half) / Spacing, gy = (n - half) / Spacing;
        long c = (long)Math.Floor(gx), s = (long)Math.Floor(gy);
        double fx = gx - c, fy = gy - s;
        double h00 = At(c, s, ref cur), h10 = At(c + 1, s, ref cur), h01 = At(c, s + 1, ref cur), h11 = At(c + 1, s + 1, ref cur);
        if (double.IsNaN(h00) || double.IsNaN(h10) || double.IsNaN(h01) || double.IsNaN(h11))
            return (fx < 0.5, fy < 0.5) switch { (true, true) => h00, (false, true) => h10, (true, false) => h01, _ => h11 };
        return h00 + (h10 - h00) * fx + (h01 - h00) * fy + (h00 - h10 - h01 + h11) * fx * fy;
    }

    /// <summary>The cell whose centre is at s/2 + s·(c, s) metres, s the spacing (rows counted northward).</summary>
    private double At(long c, long s, ref Cursor cur)
    {
        var id = new TileId((int)Math.Floor(c / (double)Cells), (int)Math.Floor(s / (double)Cells));
        if (cur.Grid == null && !cur.Missing || cur.Id != id)
        {
            cur.Id = id;
            cur.Grid = Grid(id);
            cur.Missing = cur.Grid == null;
        }
        if (cur.Grid == null) return double.NaN;
        int col = (int)(c - (long)id.E * Cells), row = Cells - 1 - (int)(s - (long)id.N * Cells);
        return cur.Grid[row * Cells + col];
    }
}
