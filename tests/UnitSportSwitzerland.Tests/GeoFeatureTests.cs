using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// London's buildings, cover and fields from Canadian open data and OSM (#2218, Ontario P3): the eave-and-ridge rule on
/// DSM − DTM samples, the use from tags and land use, the class tables, an 8-bit class GeoTIFF read with no GDAL, and a
/// stream's channel.
/// </summary>
public class GeoFeatureTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "geofeat-" + Guid.NewGuid().ToString("N"));

    public GeoFeatureTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static List<double> Sorted(IEnumerable<double> v) => v.OrderBy(x => x).ToList();

    [Fact]
    public void A_two_storey_gable_reads_eave_and_ridge()
    {
        // a gable over a 10 x 8 m house: the roof rises linearly from 6 m at the eaves to 9.6 m at the ridge
        var samples = Sorted(Enumerable.Range(0, 100).Select(k => 6.0 + 3.6 * (1 - Math.Abs(k - 49.5) / 49.5)));
        var (wall, ridge, how) = GeoBuildings.Heights(samples, 80, GeoBuildings.RangeOf(BuildingKind.House), null, null);
        Assert.Equal(GeoBuildings.HeightFrom.Survey, how);
        Assert.InRange(wall, 6.0, 6.8);
        Assert.InRange(ridge, 9.0, 9.6);
    }

    [Fact]
    public void A_flat_roof_with_plant_on_it_stays_flat_at_its_median()
    {
        // a 12 m flat roof, a tenth of it under 3 m of air handlers
        var samples = Sorted(Enumerable.Range(0, 200).Select(k => k < 180 ? 12.0 + 0.001 * k : 15.0));
        var (wall, ridge, _) = GeoBuildings.Heights(samples, 900, GeoBuildings.RangeOf(BuildingKind.Apartment), null, null);
        Assert.InRange(wall, 12.0, 12.2);
        Assert.Equal(wall, ridge);
    }

    [Fact]
    public void A_tree_over_a_small_house_is_clamped_to_its_storeys()
    {
        // a bungalow roof at 4-6 m, half of it under an 18 m maple
        var samples = Sorted(Enumerable.Range(0, 100).Select(k => k < 50 ? 4.0 + 0.04 * k : 18.0));
        var range = GeoBuildings.RangeOf(BuildingKind.House);
        var (wall, ridge, how) = GeoBuildings.Heights(samples, 120, range, null, null);
        Assert.Equal(GeoBuildings.HeightFrom.Clamped, how);
        Assert.InRange(wall, range.MinWall, range.MaxWall);
        Assert.True(ridge - wall <= range.MaxRise + 1e-9);
    }

    [Fact]
    public void A_footprint_the_survey_shows_as_ground_takes_its_uses_default()
    {
        var samples = Sorted(Enumerable.Range(0, 50).Select(k => 0.05 * (k % 5)));
        var range = GeoBuildings.RangeOf(BuildingKind.House);
        var (wall, ridge, how) = GeoBuildings.Heights(samples, 150, range, null, null);
        Assert.Equal(GeoBuildings.HeightFrom.Bare, how);
        Assert.Equal(range.DefaultWall, wall);
        Assert.Equal(range.DefaultRidge, ridge);
        Assert.True(ridge - wall >= FranceBuildings.MinPitch, "a house's default is pitched");
    }

    [Fact]
    public void Osm_levels_bound_the_wall_and_roof_shape_decides_the_pitch()
    {
        var samples = Sorted(Enumerable.Range(0, 100).Select(k => 30.0 + 0.01 * k));
        var (wall, _, _) = GeoBuildings.Heights(samples, 800, GeoBuildings.RangeOf(BuildingKind.Apartment), null, 14);
        Assert.InRange(wall, 14 * 2.6, 14 * 3.6 + 1.5);
        var low = Sorted(Enumerable.Range(0, 100).Select(k => 5.0 + 0.002 * k));
        var (w2, r2, _) = GeoBuildings.Heights(low, 100, GeoBuildings.RangeOf(BuildingKind.House), "flat", null);
        Assert.Equal(w2, r2);
    }

    [Theory]
    [InlineData("building", "house", BuildingKind.House)]
    [InlineData("building", "apartments", BuildingKind.Apartment)]
    [InlineData("building", "residential", BuildingKind.Apartment)]
    [InlineData("building", "retail", BuildingKind.Commercial)]
    [InlineData("building", "warehouse", BuildingKind.Industrial)]
    [InlineData("building", "church", BuildingKind.Sacral)]
    [InlineData("building", "university", BuildingKind.Civic)]
    [InlineData("building", "garage", BuildingKind.Garage)]
    [InlineData("building", "shed", BuildingKind.Annex)]
    [InlineData("amenity", "place_of_worship", BuildingKind.Sacral)]
    [InlineData("amenity", "restaurant", BuildingKind.Commercial)]
    [InlineData("shop", "convenience", BuildingKind.Commercial)]
    public void Osm_tags_give_a_use(string key, string value, BuildingKind kind) =>
        Assert.Equal(kind, GeoBuildings.FromTags(new Dictionary<string, string> { [key] = value }));

    [Fact]
    public void Building_yes_says_nothing()
    {
        Assert.Null(GeoBuildings.FromTags(new Dictionary<string, string> { ["building"] = "yes" }));
        var area = new OsmAreas.Area(1, false, new Dictionary<string, string> { ["landuse"] = "residential" }, [Square(42.98, -81.25, 0.001)]);
        Assert.Equal("residential", GeoBuildings.UseOfArea(area));
    }

    [Fact]
    public void A_ten_metre_square_is_a_hundred_square_metres()
    {
        double dLat = 10 / 110_574.0, dLon = 10 / (111_320.0 * Math.Cos(42.98 * Math.PI / 180));
        var ring = new[] { (42.98, -81.25), (42.98, -81.25 + dLon), (42.98 + dLat, -81.25 + dLon), (42.98 + dLat, -81.25), (42.98, -81.25) };
        Assert.InRange(GeoBuildings.AreaM2(ring), 99.5, 100.5);
    }

    [Fact]
    public void Ontario_land_cover_and_crops_map_onto_the_games_classes()
    {
        Assert.Equal(CoverClass.Forest, GeoCover.OlcClass(23));
        Assert.Equal(CoverClass.Woodland, GeoCover.OlcClass(25));
        Assert.Equal(CoverClass.Wetland, GeoCover.OlcClass(38));
        Assert.Equal(CoverClass.Open, GeoCover.OlcClass(41)); // water comes from OHN, exactly
        Assert.Equal(CoverClass.Open, GeoCover.OlcClass(GeoCover.OlcImpervious));
        Assert.Equal(CropKind.Maize, GeoCover.AciCrop(147));
        Assert.Equal(CropKind.Legumes, GeoCover.AciCrop(158));
        Assert.Equal(CropKind.Wheat, GeoCover.AciCrop(145));
        Assert.Null(GeoCover.AciCrop(34)); // urban
    }

    [Fact]
    public void A_streams_channel_is_a_closed_band_round_each_segment()
    {
        var bands = GeoCover.Bands([(0, 0), (10, 0), (10, 10)], 2).ToList();
        Assert.Equal(2, bands.Count);
        foreach (var b in bands)
        {
            Assert.Equal(5, b.Count);
            Assert.Equal(b[0], b[^1]);
        }
        Assert.Equal(-2, bands[0].Min(p => p.X), 6);
        Assert.Equal(12, bands[0].Max(p => p.X), 6);
        Assert.Equal(2, bands[0].Max(p => p.Y), 6);
    }

    [Fact]
    public void An_8_bit_class_raster_reads_its_codes_by_latitude_and_longitude()
    {
        // a 4 x 3 raster of 15 m pixels in EPSG:26917 (NAD83 UTM 17N, as Ontario's GeoHub labels them), codes 10 r + c
        string path = Path.Combine(_dir, "classes.tif");
        double x0 = 478000, y0 = 4760000;
        WriteByteTiff(path, 4, 3, (c, r) => (byte)(10 * r + c), x0, y0, 15, 26917);
        using var raster = new GeoClassRaster(path);
        // the pixel (2, 1)'s centre, back to latitude and longitude through the CSRS zone it is taken as
        var (lat, lon) = raster.Crs.ToLatLon(x0 + 2.5 * 15, y0 - 1.5 * 15);
        Assert.Equal(12, raster.At(lat, lon));
        Assert.Equal(GeoClassRaster.None, raster.AtGrid(x0 - 30, y0));
    }

    private static (double Lat, double Lon)[] Square(double lat, double lon, double d) =>
        [(lat, lon), (lat, lon + d), (lat + d, lon + d), (lat + d, lon), (lat, lon)];

    /// <summary>An uncompressed, striped, single-band uint8 GeoTIFF with a pixel scale, a corner tie point and an EPSG code.</summary>
    private static void WriteByteTiff(string path, int w, int h, Func<int, int, byte> value, double x0, double y0, double pixel, int epsg)
    {
        var pixels = new byte[w * h];
        for (int r = 0; r < h; r++) for (int c = 0; c < w; c++) pixels[r * w + c] = value(c, r);
        var entries = new List<(ushort Tag, ushort Type, uint Count, byte[] Data)>
        {
            (256, 3, 1, BitConverter.GetBytes((ushort)w)), (257, 3, 1, BitConverter.GetBytes((ushort)h)),
            (258, 3, 1, BitConverter.GetBytes((ushort)8)), (259, 3, 1, BitConverter.GetBytes((ushort)1)),
            (262, 3, 1, BitConverter.GetBytes((ushort)1)), (273, 4, 1, new byte[4]), (277, 3, 1, BitConverter.GetBytes((ushort)1)),
            (278, 3, 1, BitConverter.GetBytes((ushort)h)), (279, 4, 1, BitConverter.GetBytes((uint)pixels.Length)),
            (339, 3, 1, BitConverter.GetBytes((ushort)1)),
            (33550, 12, 3, new[] { pixel, pixel, 0.0 }.SelectMany(BitConverter.GetBytes).ToArray()),
            (33922, 12, 6, new[] { 0.0, 0, 0, x0, y0, 0 }.SelectMany(BitConverter.GetBytes).ToArray()),
            // GeoKeyDirectory: version 1.1.0, 2 keys: GTModelType projected, ProjectedCSType epsg
            (34735, 3, 12, new ushort[] { 1, 1, 0, 2, 1024, 0, 1, 1, 3072, 0, 1, (ushort)epsg }.SelectMany(BitConverter.GetBytes).ToArray()),
        };
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        bw.Write((byte)'I'); bw.Write((byte)'I'); bw.Write((ushort)42); bw.Write(8u);
        long ifd = 8, dataAt = ifd + 2 + entries.Count * 12 + 4;
        var blobs = new List<byte[]>();
        long next = dataAt;
        var offsets = new List<long>();
        foreach (var e in entries)
        {
            if (e.Data.Length > 4) { offsets.Add(next); next += e.Data.Length; blobs.Add(e.Data); }
            else offsets.Add(-1);
        }
        long pixelsAt = next;
        bw.Write((ushort)entries.Count);
        for (int k = 0; k < entries.Count; k++)
        {
            var e = entries[k];
            bw.Write(e.Tag); bw.Write(e.Type); bw.Write(e.Count);
            if (e.Tag == 273) bw.Write((uint)pixelsAt);
            else if (offsets[k] >= 0) bw.Write((uint)offsets[k]);
            else { var pad = new byte[4]; e.Data.AsSpan(0, Math.Min(4, e.Data.Length)).CopyTo(pad); bw.Write(pad); }
        }
        bw.Write(0u);
        foreach (var b in blobs) bw.Write(b);
        bw.Write(pixels);
        File.WriteAllBytes(path, ms.ToArray());
    }
}
