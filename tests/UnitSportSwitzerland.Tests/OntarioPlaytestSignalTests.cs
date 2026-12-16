using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Rewrite;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The London playtest's signal and sign corrections (#2438, #2183): ONE WAY arrows along the traffic.
/// </summary>
public class OntarioPlaytestSignalTests
{
    // Queens Avenue in London is one-way westbound (OSM way 26445203); frame x east, z south
    private const double West = -1;

    [Fact]
    public void One_way_arrow_points_along_the_traffic_as_the_viewer_sees_it()
    {
        // a plate on the street's south side faces south: its viewer looks north, east on their right, the traffic to their left
        Assert.Equal(OtmSignKind.OneWayLeft, TileRewriter.OneWayArrow(0, 1, West, 0));
        // on the north side it faces north: the viewer looks south, west on their right
        Assert.Equal(OtmSignKind.OneWayRight, TileRewriter.OneWayArrow(0, -1, West, 0));
        // a northbound street, the plate facing east: the viewer looks west, north on their right
        Assert.Equal(OtmSignKind.OneWayRight, TileRewriter.OneWayArrow(1, 0, 0, -1));
    }

    [Fact]
    public void One_way_arrow_agrees_with_the_games_sign_frame()
    {
        // the game draws OneWayRight toward RoadSignBuilder.Frame's right: front (-sin h, -cos h), right (front.z, -front.x),
        // with h = atan2(-fx, -fz) as TileRewriter writes it
        var rng = new Random(2438);
        for (int i = 0; i < 200; i++)
        {
            double a = rng.NextDouble() * Math.Tau, b = rng.NextDouble() * Math.Tau;
            double fx = Math.Cos(a), fz = Math.Sin(a), tx = Math.Cos(b), tz = Math.Sin(b);
            double h = Math.Atan2(-fx, -fz);
            double frontX = -Math.Sin(h), frontZ = -Math.Cos(h);
            double rightX = frontZ, rightZ = -frontX;
            double along = tx * rightX + tz * rightZ;
            if (Math.Abs(along) < 1e-3) continue;
            Assert.Equal(along > 0 ? OtmSignKind.OneWayRight : OtmSignKind.OneWayLeft, TileRewriter.OneWayArrow(fx, fz, tx, tz));
        }
    }

    [Fact]
    public void Stop_here_on_red_is_book_5s_rb_78()
    {
        byte v = (byte)OtmSignKind.StopHereOnRed;
        Assert.Equal(OtmSignKind.StopHereOnRed, OtmSigns.KindOf(v));
        Assert.Equal((0.60f, 0.90f), OtmSigns.Plate(v));
        Assert.Equal(OtmSigns.LowerEdge + 0.90f, OtmSigns.Height(v), 3);
        Assert.Contains("ON RED", OtmSigns.Words(v));
        // a Swiss sign set never gets one: the kind exists only on Ontario's far-side approaches
        Assert.Equal((PointPropType.OtmSign, v), OtmSigns.Translate(PointPropType.OtmSign, v, SignSet.OntarioOtm));
    }
}
