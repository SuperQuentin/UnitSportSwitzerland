using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The cube build's source anywhere on Earth (#2195, Ontario P1): a small tiled float GeoTIFF written here in EPSG:2958
/// (NAD83(CSRS) / UTM 17N, as the Ontario DTM really is) over London, Ontario, with one sparse tile, read through
/// <see cref="GeoDem"/>: its grid from the geokeys, heights by latitude and longitude onto the ellipsoid through
/// EGM2008, a sparse tile as nodata (GDAL's reading), the leaves it covers, a box and a dz.
/// </summary>
public class GeoDemTests : IDisposable
{
    private const double X0 = 480000, Y0 = 4759600, Pixel = 20; // the top-left pixel's corner, 20 m pixels
    private const int Side = 48, Tile = 16;                       // 3 x 3 tiles of 16 px: 960 m a side
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "geodem-" + Guid.NewGuid().ToString("N"));
    private readonly string _path;

    /// <summary>The fixture's plane: metres above sea level at a point of the grid.</summary>
    private static double Plane(double x, double y) => 250 + 0.01 * (x - X0) - 0.02 * (Y0 - y);

    public GeoDemTests()
    {
        Directory.CreateDirectory(_dir);
        _path = Path.Combine(_dir, "london-fixture.tif");
        WriteTiff(_path, sparse: (2, 2));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void The_grid_comes_from_the_geokeys()
    {
        var dem = new GeoDem(_path);
        Assert.Equal(1, dem.FileCount);
        var (x, y) = dem.Crs.FromLatLon(42.9849, -81.2453);
        Assert.InRange(x, 480001.1006, 480001.1026); // PROJ, as GeoProjectionTests: within 1 mm
        Assert.InRange(y, 4759167.1565, 4759167.1585);
    }

    [Fact]
    public void Heights_are_the_plane_plus_the_geoid_by_latitude_and_longitude()
    {
        var dem = new GeoDem(_path);
        var cur = new GeoDem.Cursor();
        var rnd = new Random(2195);
        for (int k = 0; k < 200; k++)
        {
            // inside the written tiles (not the sparse one), off the outer half pixel
            double x = X0 + 15 + rnd.NextDouble() * (2 * Tile * Pixel - 30), y = Y0 - 15 - rnd.NextDouble() * (Side * Pixel - 30);
            var (lat, lon) = dem.Crs.ToLatLon(x, y);
            double h = dem.EllipsoidalHeight(lat, lon, ref cur);
            double want = Plane(x, y) + Egm2008SeaLevel.Instance.Undulation(lat, lon);
            Assert.True(Math.Abs(h - want) < 1e-3, $"({x:F1}, {y:F1}): {h:F4} vs {want:F4}");
        }
    }

    [Fact]
    public void A_sparse_tile_reads_as_no_data()
    {
        var dem = new GeoDem(_path);
        var cur = new GeoDem.Cursor();
        double x = X0 + 2.5 * Tile * Pixel, y = Y0 - 2.5 * Tile * Pixel;
        var (lat, lon) = dem.Crs.ToLatLon(x, y);
        Assert.True(double.IsNaN(dem.EllipsoidalHeight(lat, lon, ref cur)));
        Assert.True(double.IsNaN(dem.EllipsoidalHeight(lat + 0.1, lon, ref cur))); // off the file
    }

    [Fact]
    public void Leaves_are_those_under_data_and_in_the_box()
    {
        var dem = new GeoDem(_path);
        var all = dem.Leaves(14, probeM: 20);
        // every pixel with data falls in a leaf of the set, and no leaf only under the sparse tile is there
        var expected = new HashSet<CubeKey>();
        for (int r = 0; r < Side; r++)
            for (int c = 0; c < Side; c++)
            {
                if (c >= 2 * Tile && r >= 2 * Tile) continue;
                var (lat, lon) = dem.Crs.ToLatLon(X0 + (c + 0.5) * Pixel, Y0 - (r + 0.5) * Pixel);
                expected.Add(CubeKey.FromLatLon(lat, lon, 14));
            }
        Assert.Equal(expected.OrderBy(k => k.ToString()), all.OrderBy(k => k.ToString()));

        // a box over the western half keeps only leaves whose probes fall in it
        var (s, w) = dem.Crs.ToLatLon(X0, Y0 - Side * Pixel);
        var (n, e) = dem.Crs.ToLatLon(X0 + Side * Pixel / 2, Y0);
        var some = dem.Leaves(14, (s, w, n, e), probeM: 20);
        Assert.NotEmpty(some);
        Assert.True(some.Count < all.Count);
        Assert.Subset(all, some);
    }

    [Fact]
    public void A_stated_grid_and_dz_override_the_file()
    {
        var dem = GeoDem.Parse($"utm:17n:csrs@{_path},1.5");
        Assert.Equal(1.5, dem.OffsetZ);
        var cur = new GeoDem.Cursor();
        var plain = new GeoDem(_path);
        var cur2 = new GeoDem.Cursor();
        var (lat, lon) = plain.Crs.ToLatLon(X0 + 300, Y0 - 300);
        Assert.Equal(plain.EllipsoidalHeight(lat, lon, ref cur2) + 1.5, dem.EllipsoidalHeight(lat, lon, ref cur), 6);
    }

    /// <summary>
    /// A little-endian classic TIFF: one float32 band, 16 px tiles, uncompressed, GeoTIFF keys for EPSG:2958 (projected,
    /// pixel is area), GDAL's nodata tag; the tile at <paramref name="sparse"/> left unwritten (offset and count 0).
    /// </summary>
    private static void WriteTiff(string path, (int Tx, int Ty) sparse)
    {
        int across = Side / Tile, tiles = across * across, tileBytes = Tile * Tile * 4;
        var pixels = new MemoryStream();
        var offsets = new uint[tiles];
        var counts = new uint[tiles];
        const int dataStart = 8;
        for (int ty = 0; ty < across; ty++)
            for (int tx = 0; tx < across; tx++)
            {
                int t = ty * across + tx;
                if ((tx, ty) == sparse) continue;
                offsets[t] = (uint)(dataStart + pixels.Length);
                counts[t] = (uint)tileBytes;
                for (int r = 0; r < Tile; r++)
                    for (int c = 0; c < Tile; c++)
                    {
                        int col = tx * Tile + c, row = ty * Tile + r;
                        float h = (float)Plane(X0 + (col + 0.5) * Pixel, Y0 - (row + 0.5) * Pixel);
                        pixels.Write(BitConverter.GetBytes(h));
                    }
            }

        // the out-of-line values after the pixels, then the IFD
        var extra = new MemoryStream();
        long extraStart = dataStart + pixels.Length;
        long Put(byte[] b)
        {
            long at = extraStart + extra.Length;
            extra.Write(b);
            if (extra.Length % 2 == 1) extra.WriteByte(0);
            return at;
        }
        byte[] U32s(uint[] a) => a.SelectMany(BitConverter.GetBytes).ToArray();
        byte[] F64s(params double[] a) => a.SelectMany(BitConverter.GetBytes).ToArray();
        byte[] U16s(params ushort[] a) => a.SelectMany(BitConverter.GetBytes).ToArray();
        long offAt = Put(U32s(offsets)), cntAt = Put(U32s(counts));
        long scaleAt = Put(F64s(Pixel, Pixel, 0));
        long tieAt = Put(F64s(0, 0, 0, X0, Y0, 0));
        // version 1.1.0, 3 keys: model type projected, raster type area, projected CRS 2958
        long keysAt = Put(U16s(1, 1, 0, 3, 1024, 0, 1, 1, 1025, 0, 1, 1, 3072, 0, 1, 2958));
        long ndAt = Put(Encoding.ASCII.GetBytes("-32767\0"));

        var entries = new List<(ushort Tag, ushort Type, uint N, uint Value)>
        {
            (256, 3, 1, Side), (257, 3, 1, Side), (258, 3, 1, 32), (259, 3, 1, 1), (262, 3, 1, 1), (277, 3, 1, 1),
            (322, 3, 1, Tile), (323, 3, 1, Tile), (324, 4, (uint)tiles, (uint)offAt), (325, 4, (uint)tiles, (uint)cntAt),
            (339, 3, 1, 3), (33550, 12, 3, (uint)scaleAt), (33922, 12, 6, (uint)tieAt), (34735, 3, 16, (uint)keysAt),
            (42113, 2, 7, (uint)ndAt),
        };
        long ifdAt = extraStart + extra.Length;
        using var f = File.Create(path);
        var w = new BinaryWriter(f);
        w.Write((byte)'I'); w.Write((byte)'I'); w.Write((ushort)42); w.Write((uint)ifdAt);
        pixels.WriteTo(f);
        extra.WriteTo(f);
        w.Write((ushort)entries.Count);
        foreach (var (tag, type, n, value) in entries)
        {
            w.Write(tag); w.Write(type); w.Write(n);
            if (type == 3 && n == 1) { w.Write((ushort)value); w.Write((ushort)0); }
            else w.Write(value);
        }
        w.Write(0u);
    }
}
