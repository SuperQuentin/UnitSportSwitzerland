// Plain C# (GlobalPos, SwissGeodesy): linked into the unit tests (docs/notes/occasions/festival-furcon.md).

using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>A place of the programme: where it is, and the interior a body enters to reach it (null outdoors, or not placed yet).</summary>
public readonly record struct FurconSpot(GlobalPos At, string? Interior = null, float Radius = 0);

/// <summary>
/// The convention's site at Hasliberg Reuti (#2342, <c>docs/notes/occasions/festival-furcon.md</c>): the hotel's point (the festival's
/// site, inside its solid), and every other place as metres east and north of the site's middle, so the places follow the site
/// wherever it is held (a check's test field included). Rows are lat/lon, LV95 only as notation (<c>general/working-during-g2</c>);
/// the offsets are worked out from the rows once. The terrace, pool and campfire stand where TerraceLayout puts them (phase 3)
/// (the hostel's shelf, west of it).
/// </summary>
public static class FurconPlaces
{
    /// <summary>The hotel: a point strictly inside its solid (9 m margin), also the festival's site. GWR address Engi 448a, not named in game.</summary>
    public const double HotelLat = 46.732826, HotelLon = 8.207984;

    /// <summary>The hostel: a point strictly inside its solid (5.5 m margin). GWR address Engi 449d, not named in game.</summary>
    public const double HostelLat = 46.733439, HostelLon = 8.207205;

    /// <summary>The site's radius, m: the HUD's "now / next" shows inside it.</summary>
    public const double RadiusM = 200;

    /// <summary>The hotel's point as LV95 notation (the <see cref="FestivalSite"/> row's E/N).</summary>
    public static (double E, double N) HotelLv95 => SwissGeodesy.ToLv95(HotelLat, HotelLon);

    /// <summary>The hostel's point as LV95 notation.</summary>
    public static (double E, double N) HostelLv95 => SwissGeodesy.ToLv95(HostelLat, HostelLon);

    /// <summary>The cable car's top station (OSM's station point) and the village shop's front (the grocery way), lat/lon.</summary>
    public const double StationLat = 46.73289, StationLon = 8.20918, ShopLat = 46.7320736, ShopLon = 8.2112873;

    // metres east and north of the hotel's point, worked out once from the rows (true east and north there, GlobalPos maths)
    private static readonly (double East, double North) Hostel = FromHotel(HostelLat, HostelLon);
    private static readonly (double East, double North) Station = FromHotel(StationLat, StationLon);
    private static readonly (double East, double North) VillageShop = FromHotel(ShopLat, ShopLon);
    // the square: just over half way from the hotel's point to the station, past the hotel's east wing
    private static readonly (double East, double North) Square = (Station.East * 0.54, Station.North * 0.54);
    // the hostel's terrace (phase 3, TerraceLayout): the deck's middle, the pool's, the campfire ring's
    private static readonly (double East, double North) TerraceAt = TerraceLayout.ToOffset(0, 0);
    private static readonly (double East, double North) PoolAt = TerraceLayout.ToOffset(TerraceLayout.PoolX, TerraceLayout.PoolY);
    private static readonly (double East, double North) CampfireAt = TerraceLayout.ToOffset(TerraceLayout.FireX, TerraceLayout.FireY);

    private static GlobalPos Row(double lat, double lon)
    {
        var (e, n) = SwissGeodesy.ToLv95(lat, lon);
        return GlobalPos.FromLv95(e, n, 0);
    }

    private static (double East, double North) FromHotel(double lat, double lon)
    {
        var (east, north, _) = Row(HotelLat, HotelLon).OffsetTo(Row(lat, lon));
        return (east, north);
    }

    /// <summary>The station square in front of the hotel (arch, flags, walks start and end here).</summary>
    public static GlobalPos SquareOf(GlobalPos site) => site.Moved(Square.East, Square.North);

    /// <summary>The cable car's top station.</summary>
    public static GlobalPos StationOf(GlobalPos site) => site.Moved(Station.East, Station.North);

    /// <summary>The hostel's point.</summary>
    public static GlobalPos HostelOf(GlobalPos site) => site.Moved(Hostel.East, Hostel.North);

    /// <summary>
    /// Every place of <see cref="FurconPlace.All"/> before the interiors and the terrace say better: outdoor places at their spot,
    /// the hotel's rooms at the hotel's point, the hostel's at the hostel's.
    /// </summary>
    public static Dictionary<string, FurconSpot> Defaults(GlobalPos site)
    {
        var d = new Dictionary<string, FurconSpot>(StringComparer.Ordinal);
        foreach (string room in FurconPlace.InHotel) d[room] = new FurconSpot(site);
        foreach (string room in FurconPlace.InHostel) d[room] = new FurconSpot(HostelOf(site));
        d[FurconPlace.StationSquare] = new FurconSpot(SquareOf(site));
        d[FurconPlace.Village] = new FurconSpot(site.Moved(VillageShop.East, VillageShop.North));
        d[FurconPlace.Terrace] = new FurconSpot(site.Moved(TerraceAt.East, TerraceAt.North));
        d[FurconPlace.Pool] = new FurconSpot(site.Moved(PoolAt.East, PoolAt.North));
        d[FurconPlace.Campfire] = new FurconSpot(site.Moved(CampfireAt.East, CampfireAt.North));
        return d;
    }

    // ---- the site props (phase 1): the banner arch and the flag ring on the station square ----

    /// <summary>The flags round the arch: this many poles on a ring of <see cref="FlagRingM"/>, the arch's gap left open.</summary>
    public const int Flags = 8;

    public const double FlagRingM = 10;

    /// <summary>
    /// The banner arch: on the square, 8 m west of its middle (the hotel's side), facing east, so who comes from the station walks
    /// under it to the hotel. Returns the place and its true yaw (radians about up, counter-clockwise seen from above as a node's rotation;
    /// 0 = the posts stand east and west of each other, so -90 degrees puts them north and south, the way through east-west).
    /// </summary>
    public static (GlobalPos At, double TrueYaw) ArchOf(GlobalPos site) => (SquareOf(site).Moved(-8, 0), -Math.PI / 2);

    /// <summary>The flag poles: a ring round the square's middle, every 360/(Flags+2) degrees but the two either side of the arch's way.</summary>
    public static IEnumerable<GlobalPos> FlagsOf(GlobalPos site)
    {
        var mid = SquareOf(site);
        int slots = Flags + 2;
        for (int k = 0; k < slots; k++)
        {
            double a = k * Math.Tau / slots;      // 0 = east, counter-clockwise
            double east = Math.Cos(a), north = Math.Sin(a);
            if (Math.Abs(north) < 0.35) continue;   // the way through, east and west, stays open
            yield return mid.Moved(east * FlagRingM, north * FlagRingM);
        }
    }
}
