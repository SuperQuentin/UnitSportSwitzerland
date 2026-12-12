using System.Collections.Concurrent;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// A class raster anywhere on Earth (#2218): one band of byte codes in a GeoTIFF (Ontario Land Cover, AAFC's crop
/// inventory), read by <see cref="TiffFloat"/> with no GDAL and asked by latitude and longitude, the nearest pixel
/// (a code is never interpolated). Thread-safe; the blocks it touches are held.
/// </summary>
public sealed class GeoClassRaster : IDisposable
{
    public ISourceProjection Crs { get; }
    public string Path { get; }
    private readonly TiffFloat _tiff;
    private readonly ConcurrentDictionary<(int, int), float[]> _blocks = new();

    /// <summary>The value read outside the raster or at its nodata.</summary>
    public const int None = -1;

    public GeoClassRaster(string path, ISourceProjection? crs = null)
    {
        Path = path;
        _tiff = TiffFloat.Open(path);
        Crs = crs ?? FromEpsg(_tiff.Epsg ?? throw new InvalidDataException($"{path}: no EPSG code; name the grid (epsg:NNNN@PATH)"), _tiff.PixelX, path);
    }

    /// <summary><c>[GRID@]PATH</c>, as the geo options take a raster.</summary>
    public static GeoClassRaster Parse(string spec)
    {
        int at = spec.IndexOf('@');
        if (at > 0 && !spec[..at].Contains('/') && !spec[..at].Contains('\\'))
            return new GeoClassRaster(spec[(at + 1)..], SourceCrs.Parse(spec[..at]));
        return new GeoClassRaster(spec);
    }

    /// <summary>
    /// The grid of a class raster's EPSG code. Ontario's GeoHub labels its UTM rasters in the original NAD83 (269zz), which
    /// <see cref="SourceCrs"/> refuses for heights: a metre against NAD83(CSRS). A class raster's pixel is 10 m or more, so
    /// the metre is under a tenth of it: taken as the CSRS zone, and said so.
    /// </summary>
    private static ISourceProjection FromEpsg(int code, double pixel, string path)
    {
        if (code is >= 26907 and <= 26922 && pixel >= 10)
        {
            Console.WriteLine($"  {System.IO.Path.GetFileName(path)}: EPSG:{code} (NAD83) taken as NAD83(CSRS) UTM {code - 26900}N: a {pixel} m class pixel, the datums ~1 m apart");
            return TransverseMercatorSource.Utm(code - 26900, true, GeoDatum.Nad83Csrs, Egm2008SeaLevel.Instance);
        }
        return SourceCrs.FromEpsg(code);
    }

    public double PixelM => _tiff.PixelX;

    /// <summary>The code of the pixel holding a latitude and longitude (degrees), or <see cref="None"/>.</summary>
    public int At(double latDeg, double lonDeg)
    {
        var (x, y) = Crs.FromLatLon(latDeg, lonDeg);
        return AtGrid(x, y);
    }

    /// <summary>The code of the pixel holding a point of the raster's own grid, or <see cref="None"/>.</summary>
    public int AtGrid(double x, double y)
    {
        var t = _tiff;
        int c = (int)Math.Round((x - t.OriginX) / t.PixelX), r = (int)Math.Round((t.OriginY - y) / t.PixelY);
        if (c < 0 || r < 0 || c >= t.Width || r >= t.Height) return None;
        int bx = c / t.BlockW, by = r / t.BlockH;
        var block = _blocks.GetOrAdd((bx, by), k => t.ReadBlock(k.Item1, k.Item2));
        float v = block[(r - by * t.BlockH) * t.BlockW + (c - bx * t.BlockW)];
        if (t.NoData is { } nd && v == nd) return None;
        return (int)v;
    }

    public void Dispose() => _tiff.Dispose();
}
