using System.Text.Json.Serialization;

namespace UnitSport.Terrain.Format.Airports;

/// <summary>
/// A car park of several floors one drives into (#3398), as it was planned where the region is read: decks over the car park's outline, one
/// straight ramp from floor to floor in the same place on each, an aisle past it and one at either end of it. In its own frame:
/// <see cref="U"/> along the rows, <see cref="V"/> to their left, from <see cref="Origin"/>.
/// </summary>
public sealed class SiteParkHouse
{
    /// <summary>A floor over the one below, and its slab: 2.45 m to drive under.</summary>
    public const double Storey = 2.8, Slab = 0.35;
    /// <summary>The ramp's length and width (two lanes between their walls), the aisle across at either end of it, an aisle between two rows, metres.</summary>
    public const double RampLong = 22, RampWide = 7, Across = 7, Aisle = 6;
    /// <summary>A flight of stairs takes the place of two bays.</summary>
    public const double StairWide = 2 * ParkingBay.StandardWidth, StairDeep = ParkingBay.StandardDepth;
    /// <summary>The gap one walks through.</summary>
    public const double GateWide = 1.8;

    public SitePoint Origin { get; set; }
    /// <summary>What its rows run along, radians (east 0, north π/2).</summary>
    public double Axis { get; set; }
    /// <summary>The ground floor, metres over the airport's plane.</summary>
    public double Base { get; set; }
    /// <summary>What its walls go down to: the lowest ground round it.</summary>
    public double Foot { get; set; }
    /// <summary>Levels one parks on, the ground floor and the open roof with them.</summary>
    public int Floors { get; set; }
    /// <summary>Where the ramp begins, at its foot on every floor, and its right side.</summary>
    public double RampU { get; set; }
    public double RampV { get; set; }
    /// <summary>The corner of the stairs with the least u and v; whether the aisle lies on the side of more v.</summary>
    public double StairU { get; set; }
    public double StairV { get; set; }
    public bool StairUp { get; set; }
    /// <summary>The way in, from the street's middle to the aisle, with its height at either end; and how wide.</summary>
    public SitePoint Street { get; set; }
    public SitePoint Door { get; set; }
    public SitePoint Inside { get; set; }
    public double StreetUp { get; set; }
    /// <summary>Where one walks in and out: the gap in the ground floor's wall near the stairs, and the way out through it.</summary>
    public SitePoint Gate { get; set; }
    public SitePoint GateOut { get; set; }
    /// <summary>The slab before it, a slope from the ground floor to the ground outside: how long (0: none, one walks in where the cars drive), and how high its far end lies.</summary>
    public double GateLong { get; set; }
    public double GateUp { get; set; }
    /// <summary>The bays of every floor, and those of the ground floor the way in takes.</summary>
    public List<SiteParkRow> Rows { get; set; } = new();
    public List<SitePoint> Kept { get; set; } = new();
    /// <summary>Where columns stand, through all floors.</summary>
    public List<SitePoint> Columns { get; set; } = new();
    /// <summary>Solids of the survey it takes the place of, by their number and the middle of their box.</summary>
    public List<SiteSolid> Solids { get; set; } = new();
    /// <summary>What the survey has standing in it and stays: a stair tower. The decks go round it.</summary>
    public List<SiteArea> Towers { get; set; } = new();

    [JsonIgnore] public SitePoint U => new(Math.Cos(Axis), Math.Sin(Axis));
    [JsonIgnore] public SitePoint V => new(-Math.Sin(Axis), Math.Cos(Axis));
    public SitePoint At(double u, double v) => Origin + U * u + V * v;
    public SitePoint In(SitePoint p) => new(SiteGeometry.Dot(p - Origin, U), SiteGeometry.Dot(p - Origin, V));
    public double Up(int floor) => Base + floor * Storey;

    /// <summary>The middles of a floor's bays, each with the way a car in it faces.</summary>
    public IEnumerable<(SitePoint At, double Heading)> Bays(int floor)
    {
        foreach (var row in Rows)
            for (int i = 0; i < row.Count; i++)
                if (row.From + U * (i * ParkingBay.StandardWidth) is var at && (floor > 0 || !Kept.Any(k => k.DistanceTo(at) < 0.1))) yield return (at, row.Heading);
    }

    /// <summary>How high the ramp of a floor lies over that floor, this far from its foot: eased at both ends.</summary>
    public static double Rise(double along)
    {
        // half as steep over the first and the last metres, so that no car touches with its nose or its belly
        const double Ease = 3;
        double steep = Storey / (RampLong - Ease), a = Math.Clamp(along, 0, RampLong);
        return a < Ease ? a * steep / 2 : a <= RampLong - Ease ? (a - Ease / 2) * steep : Storey - (RampLong - a) * steep / 2;
    }
}

public static class ParkHouseSites
{
    /// <summary>The leaves an airport's parking houses lie in, with their ways in: read again as the first of its terminals comes and the last goes.</summary>
    public static HashSet<CubeKey> Leaves(AirportSite site, int leafLevel)
    {
        const double Step = 60;
        var leaves = new HashSet<CubeKey>();
        foreach (var park in site.Landside.CarParks)
        {
            if (park.House is not { } house) continue;
            var plane = site.Frame();
            List<SitePoint> ring = [.. park.Area.Outer, house.Street];
            var (x0, x1, y0, y1) = (ring.Min(q => q.X) - 3, ring.Max(q => q.X) + 3, ring.Min(q => q.Y) - 3, ring.Max(q => q.Y) + 3);
            int nx = Math.Max(1, (int)Math.Ceiling((x1 - x0) / Step)), ny = Math.Max(1, (int)Math.Ceiling((y1 - y0) / Step));
            for (int j = 0; j <= ny; j++)
                for (int i = 0; i <= nx; i++)
                    leaves.Add(CubeKey.FromEcef(plane.ToEcef(x0 + (x1 - x0) * i / nx, 0, -(y0 + (y1 - y0) * j / ny)), leafLevel));
            // (a solid that goes may lie in the next leaf)
            foreach (var s in house.Solids) leaves.Add(CubeKey.FromEcef(plane.ToEcef(s.At.X, 0, -s.At.Y), leafLevel));
        }
        return leaves;
    }
}

/// <summary>A building of the survey, by its number and the middle of its box.</summary>
public readonly record struct SiteSolid(uint Egid, SitePoint At);
