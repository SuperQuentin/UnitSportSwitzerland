namespace UnitSport.Terrain.Format.Airports;

/// <summary>
/// The bays of an airport's open car parks nothing else marks (#3266): the map has the area, <see cref="ParkingPlanner"/> lays its rows.
/// Planned once, where the region is read, and kept as rows; every peer lays them on its own ground. Pure.
/// </summary>
public static class OpenParks
{
    /// <summary>A car park of one floor on open ground: no roof's, no garage's, none below.</summary>
    public static bool Open(SiteCarPark p) => !p.Underground && p.Levels <= 1 && p.Layer == 0 && p.Area.Outer.Count >= 3;

    /// <summary>Its rows; null where none fits.</summary>
    public static SiteParkLot? Plan(SiteCarPark park, IReadOnlyList<ParkingPlanner.Border> borders, IParkingGround ground)
    {
        var ring = park.Area.Outer.Select(q => (q.X, q.Y)).ToList();
        var inside = new Holes(ground, park.Area);
        // the ground may slope under a long row: the bays are laid on it one by one; no end is given to a planter
        var options = new ParkingPlanner.Options { RowTolerance = double.PositiveInfinity, IslandAfterBays = int.MaxValue - 2 };
        // square to the street past it, or to its own shape where the streets through it leave more bays so
        var lot = ParkingPlanner.Plan(ring, borders, inside, options: options);
        if (borders.Count > 0 && ParkingPlanner.Plan(ring, [], inside, options: options) is { Rejected: null } own && (lot.Rejected != null || own.Bays.Count > lot.Bays.Count * 1.2)) lot = own;
        if (lot.Rejected != null) return null;
        bool parallel = lot.Layout == ParkingPlanner.Module.Parallel;
        var made = new SiteParkLot
        {
            Park = park.Id, Axis = lot.Axis, Cell = parallel ? options.ParallelLength : options.BayWidth,
            Depth = parallel ? options.ParallelDepth : lot.Layout == ParkingPlanner.Module.Angled ? options.AngledRowDepth : options.BayDepth,
        };
        var u = new SitePoint(Math.Cos(lot.Axis), Math.Sin(lot.Axis));
        SiteParkRow? row = null;
        foreach (var b in lot.Bays)
        {
            var at = b.OnSite;
            if (row != null && row.Heading == b.HeadingRad && row.Flags == b.Flags && at.DistanceTo(row.From + u * (row.Count * made.Cell)) < 0.01) { row.Count++; continue; }
            made.Rows.Add(row = new() { From = at, Count = 1, Heading = b.HeadingRad, Flags = b.Flags });
        }
        // one alone between two streets is no row
        made.Rows.RemoveAll(r => r.Count < 2);
        return made.Rows.Count > 0 ? made : null;
    }

    /// <summary>The middles of a row's bays.</summary>
    public static IEnumerable<SitePoint> Bays(SiteParkLot lot, SiteParkRow row)
    {
        var u = new SitePoint(Math.Cos(lot.Axis), Math.Sin(lot.Axis));
        for (int i = 0; i < row.Count; i++) yield return row.From + u * (i * lot.Cell);
    }

    /// <summary>A row's lines: one between two bays and at either end, open to the aisle, and one along the closed end of each bay.</summary>
    public static IEnumerable<(SitePoint A, SitePoint B)> Lines(SiteParkLot lot, SiteParkRow row)
    {
        var u = new SitePoint(Math.Cos(lot.Axis), Math.Sin(lot.Axis));
        var v = new SitePoint(-u.Y, u.X);
        // a car stands with its nose to the aisle
        double side = v.X * Math.Cos(row.Heading) + v.Y * Math.Sin(row.Heading) < -0.01 ? -1 : 1;
        var (half, deep) = (u * (lot.Cell / 2), v * (side * lot.Depth / 2));
        for (int i = 0; i <= row.Count; i++)
        {
            var at = row.From + u * ((i - 0.5) * lot.Cell);
            yield return (at - deep, at + deep);
            if (i < row.Count) yield return (at - deep, at + half * 2 - deep);
        }
    }

    /// <summary>What the map cuts out of the car park is no part of it.</summary>
    private sealed class Holes(IParkingGround ground, SiteArea area) : IParkingGround
    {
        public double Ground(double e, double n) => ground.Ground(e, n);
        public bool Occupied(double e, double n) => area.Holes.Any(h => SiteGeometry.InRing(h, new(e, n))) || ground.Occupied(e, n);
        public bool OnRoad(double e, double n, double alongE, double alongN) => ground.OnRoad(e, n, alongE, alongN);
    }
}

/// <summary>The rows of one car park, on the airport's plane.</summary>
public sealed class SiteParkLot
{
    /// <summary>The <see cref="SiteCarPark"/>'s id.</summary>
    public string Park { get; set; } = "";
    /// <summary>What its rows run along, radians (east 0, north π/2).</summary>
    public double Axis { get; set; }
    /// <summary>A bay along the row and across it, metres.</summary>
    public double Cell { get; set; }
    public double Depth { get; set; }
    public List<SiteParkRow> Rows { get; set; } = new();
}

/// <summary>Bays side by side, alike.</summary>
public sealed class SiteParkRow
{
    /// <summary>The middle of its first bay; the others follow along the lot's axis.</summary>
    public SitePoint From { get; set; }
    public int Count { get; set; }
    /// <summary>Where a car in it faces, radians (east 0, north π/2).</summary>
    public double Heading { get; set; }
    public ParkingBayFlags Flags { get; set; }
}
