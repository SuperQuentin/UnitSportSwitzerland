using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Fixture;

/// <summary>
/// The <c>scan</c> fixture course (#3292): one of each kind of ground the terrain scanner tells apart, round the start,
/// for <c>--scancheck</c> and <c>tools/scannetcheck.sh</c>. Metres from the start (the spawn), X east, Y north, flat at
/// <see cref="FixtureCourse.FlatHeight"/>:
/// <list type="bullet">
/// <item>east, north of the start (Y in <see cref="SteepFrom"/>..<see cref="SteepTo"/>): a 45° slope from
/// x = <see cref="FaceX"/> (steep);</item>
/// <item>east, south of it (mirrored): a 62° face (too steep);</item>
/// <item>a pond west of the start, <see cref="PondDepth"/> m deep (deep water);</item>
/// <item>glacier cover on the flat north and south of <see cref="GlacierFrom"/> m (hidden crevasses).</item>
/// </list>
/// </summary>
public static class Scan
{
    public const double Flat = FixtureCourse.FlatHeight;
    public const double FaceX = 10, FaceH = 25, SteepFrom = 4, SteepTo = 28, SteepDeg = 45, WallDeg = 62;
    public const double PondX = -25, PondR = 14, PondDepth = 3, GlacierFrom = 34;

    /// <summary>A bridge deck over flat ground, west of the start: its two ends (m east), its line (m north) and its height over the flat.</summary>
    public const double BridgeFrom = -46, BridgeTo = -10, BridgeNorth = -22, BridgeUp = 4;

    public static FixtureCourse Create()
    {
        var course = new FixtureCourse
        {
            Name = "scan",
            Terrain = Ground,
            Water = Water,
            Cover = Cover,
            Extent = (-160, -160, 160, 160),
        };
        course.Bridges.Add(course.Roads.Count);
        return course.Road(RoadClass.Road, Enumerable.Range(0, (int)((BridgeTo - BridgeFrom) / 4) + 1)
            .Select(i => (BridgeFrom + i * 4, BridgeNorth, Flat + BridgeUp)).ToList());
    }

    public static double Ground(double x, double y)
    {
        double r = Math.Sqrt((x - PondX) * (x - PondX) + y * y);
        if (r < PondR) return Flat - PondDepth * Math.Min(1, (PondR - r) / 4);
        double side = Math.Abs(y);
        if (x <= FaceX || side < SteepFrom || side > SteepTo) return Flat;
        double tan = Math.Tan((y > 0 ? SteepDeg : WallDeg) * Math.PI / 180);
        return Flat + Math.Min(FaceH, (x - FaceX) * tan);
    }

    public static (double Level, double Fetch) Water(double x, double y) =>
        Math.Sqrt((x - PondX) * (x - PondX) + y * y) < PondR + 1 && Ground(x, y) < Flat ? (Flat - 0.2, 2 * PondR) : (double.NaN, 0);

    public static CoverClass Cover(double x, double y)
    {
        if (Math.Abs(y) >= GlacierFrom) return CoverClass.Glacier;
        if (Ground(x, y) > Flat + 0.05) return CoverClass.Rock;
        return Ground(x, y) < Flat ? CoverClass.LooseScree : CoverClass.Open;
    }
}
