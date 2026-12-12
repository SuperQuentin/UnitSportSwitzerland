using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The source grids outside Switzerland (#2195, Ontario P1): transverse Mercator and Lambert conformal conic against
/// PROJ (GDAL 3.13.3's PROJ 9, <c>osr.CoordinateTransformation</c>, traditional axis order), to the millimetre both
/// ways. NAD83(CSRS) points are from EPSG:4617, original NAD83 ones from 4269 (the projection is the same GRS80 maths;
/// the datum is what <see cref="SourceCrs"/> refuses), WGS84 from 4326, ETRS89 from 4258.
/// </summary>
public class GeoProjectionTests
{
    [Theory]
    // EPSG:3979, NAD83(CSRS) / Canada Atlas Lambert: London, Toronto, Thunder Bay, Vancouver, Halifax, Iqaluit, Lake Erie, the CM, Ellesmere
    [InlineData(3979, 42.9849, -81.2453, 1143967.4489, -553178.2398)]
    [InlineData(3979, 43.6532, -79.3832, 1277388.2040, -443572.4616)]
    [InlineData(3979, 48.3809, -89.2477, 426557.8608, -49628.5690)]
    [InlineData(3979, 49.2827, -123.1207, -1977819.5378, 475889.5348)]
    [InlineData(3979, 44.6488, -63.5752, 2438484.3544, 126771.6192)]
    [InlineData(3979, 63.7467, -68.517, 1231372.8041, 1869604.0612)]
    [InlineData(3979, 42.0, -83.0, 1021037.1278, -693481.0115)]
    [InlineData(3979, 56.0, -95.0, 0.0000, 769896.6036)]
    [InlineData(3979, 82.5, -62.3, 477559.6196, 3808571.3332)]
    // EPSG:2958, NAD83(CSRS) / UTM 17N: London, the slice's corners, and out to 5.5° from the central meridian
    [InlineData(2958, 42.9849, -81.2453, 480001.1016, 4759167.1575)]
    [InlineData(2958, 42.925, -81.31, 474701.6913, 4752532.8379)]
    [InlineData(2958, 43.03, -81.19, 484520.9477, 4764163.7672)]
    [InlineData(2958, 46.0, -84.0, 267706.6415, 5098424.0795)]
    [InlineData(2958, 42.0, -78.0, 748464.9207, 4654130.8912)]
    [InlineData(2958, 50.0, -75.5, 894063.5983, 5553139.8695)]
    [InlineData(2958, 44.0, -86.5, 59018.4610, 4886598.8519)]
    // EPSG:32617 / 32717, WGS84 UTM 17N / 17S (the WGS84 ellipsoid: 0.1 mm off GRS80's northing at London)
    [InlineData(32617, 42.9849, -81.2453, 480001.1016, 4759167.1576)]
    [InlineData(32617, 0.5, -80.0, 611276.4412, 55273.5119)]
    [InlineData(32617, -0.5, -82.5, 333074.6736, -55284.1084)]
    [InlineData(32717, -12.0464, -77.0428, 931018.3923, 8665205.4492)]
    [InlineData(32717, -0.5, -82.5, 333074.6736, 9944715.8916)]
    // EPSG:25832, ETRS89 / UTM 32N: what DemProjection.Utm does from LV95
    [InlineData(25832, 47.5, 9.5, 537656.6740, 5260850.8752)]
    [InlineData(25832, 46.5, 7.0, 346537.8136, 5151546.6055)]
    [InlineData(25832, 54.0, 12.0, 696620.8984, 5987687.7103)]
    public void Lands_where_PROJ_puts_it_and_back(int epsg, double lat, double lon, double x, double y)
    {
        var p = SourceCrs.FromEpsg(epsg, Egm2008SeaLevel.Instance);
        var (a, b) = p.FromLatLon(lat, lon);
        Assert.InRange(a - x, -0.001, 0.001);
        Assert.InRange(b - y, -0.001, 0.001);
        var (la, lo) = p.ToLatLon(x, y);
        // a millimetre is 9e-9° of latitude
        Assert.InRange((la - lat) * 111_000, -0.001, 0.001);
        Assert.InRange((lo - lon) * 111_000 * Math.Cos(lat * Math.PI / 180), -0.001, 0.001);
    }

    // EPSG:26917 from 4269 (original NAD83): the same numbers as 2958 from 4617, so the maths is the same; the datum differs
    [Theory]
    [InlineData(42.9849, -81.2453, 480001.1016, 4759167.1575)]
    [InlineData(46.0, -84.0, 267706.6415, 5098424.0795)]
    [InlineData(42.0, -78.0, 748464.9207, 4654130.8912)]
    [InlineData(50.0, -75.5, 894063.5983, 5553139.8695)]
    public void Original_NAD83_projects_alike_but_is_refused_as_a_source(double lat, double lon, double x, double y)
    {
        var tm = TransverseMercatorSource.Utm(17, true, GeoDatum.Nad83Csrs, Egm2008SeaLevel.Instance);
        var (a, b) = tm.FromLatLon(lat, lon);
        Assert.InRange(a - x, -0.001, 0.001);
        Assert.InRange(b - y, -0.001, 0.001);
        // PROJ moves EPSG:26917 (480000, 4759000) to 2958's (480000.304, 4758999.069): a source naming 26917 for CSRS
        // data lands a metre off, so it must say which it is
        var e = Assert.Throws<ArgumentException>(() => SourceCrs.FromEpsg(26917));
        Assert.Contains("epsg:2958", e.Message);
        Assert.Throws<ArgumentException>(() => SourceCrs.Parse("utm:17n:nad83"));
    }

    [Fact]
    public void Specs_name_the_same_grids()
    {
        var a = SourceCrs.Parse("epsg:2958").FromLatLon(42.9849, -81.2453);
        var b = SourceCrs.Parse("utm:17n:csrs").FromLatLon(42.9849, -81.2453);
        var c = SourceCrs.Parse("tm:0,-81,0.9996,500000,0:csrs").FromLatLon(42.9849, -81.2453);
        var d = SourceCrs.Parse("lcc:49,77,49,-95,0,0:csrs").FromLatLon(42.9849, -81.2453);
        Assert.Equal(a, b);
        Assert.Equal(a, c);
        Assert.Equal(SourceCrs.Parse("epsg:3979").FromLatLon(42.9849, -81.2453), d);
    }

    [Fact]
    public void Lambert_conformal_matches_Lambert93_where_both_apply()
    {
        // Lambert-93 as a parameter set: the general class gives the French sources' numbers
        var l93 = new Lambert93Source(SwissSeaLevel.Instance);
        var gen = SourceCrs.Parse("lcc:44,49,46.5,3,700000,6600000:etrs89");
        foreach (var (lat, lon) in new[] { (46.2, 6.1), (48.4, -4.5), (43.3, 5.4) })
        {
            var (x1, y1) = l93.FromLatLon(lat, lon);
            var (x2, y2) = gen.FromLatLon(lat, lon);
            Assert.InRange(x2 - x1, -1e-6, 1e-6);
            Assert.InRange(y2 - y1, -1e-6, 1e-6);
        }
    }

    [Fact]
    public void Egm2008_is_London_sea_level()
    {
        // EGM2008 at London, ON: about -36 m (the geoid is below the ellipsoid over the Great Lakes)
        double n = Egm2008SeaLevel.Instance.Undulation(42.9849, -81.2453);
        Assert.InRange(n, -37.5, -34.5);
    }
}
