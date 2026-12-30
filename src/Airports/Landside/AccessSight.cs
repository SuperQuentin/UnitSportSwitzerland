using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Landside;

/// <summary>A piece of a railing or a wall beside a road, and how high its top is over the airport's plane, metres.</summary>
public readonly record struct AccessScreen(SitePoint A, SitePoint B, double TopA, double TopB);

/// <summary>A tree beside a road (#3543): its foot over the airport's plane, how high it is and which kind (<see cref="TreeInstance.Kind"/>), as the leaf holds it.</summary>
public readonly record struct AccessTree(SitePoint At, double Foot, double Height, byte Kind)
{
    /// <summary>What a line of sight keeps off a trunk or a crown, metres: the board is read past it, not just seen.</summary>
    private const double Off = 0.3;
    private const double Trunk = 0.3;

    /// <summary>How far from its middle it hides what is behind it, so high over its foot; negative where nothing of it is. Round what any style draws of it.</summary>
    public double Hides(double up)
    {
        double at = up / Math.Max(Height, 0.1), wide = Height * StreetTreeLayout.Slenderness(Kind);
        if (at is < 0 or > 1) return -1;
        // a shrub stands on no trunk
        if (Kind == 1) return wide + Off;
        if (Kind is 0 or StreetTreeLayout.KindStreetConifer) return (at < 0.22 ? Trunk : Math.Max(Trunk, wide * Math.Min(1, 1.06 * (1 - at) / 0.78))) + Off;
        double round = (at - 0.64) / 0.36;
        return (at < 0.3 ? Trunk : Math.Max(Trunk, wide * 0.9 * Math.Sqrt(Math.Max(0, 1 - round * round)))) + Off;
    }
}

/// <summary>What may stand between a driver and a sign (#3386): the ground, whose banks rise beside a road, the railings and walls on it, and trees (#3543).</summary>
/// <param name="Cells">The ground's height over the airport's plane, every <see cref="Cell"/> metres beside the large roads.</param>
public sealed record AccessSight(List<AccessScreen> Screens, Dictionary<(int X, int Y), float> Cells)
{
    /// <summary>The trees beside the large roads, by squares of <see cref="Square"/> metres.</summary>
    public Dictionary<(int X, int Y), List<AccessTree>> Trees { get; } = [];
    private const double Square = 20;

    public void Add(AccessTree t)
    {
        var at = ((int)Math.Floor(t.At.X / Square), (int)Math.Floor(t.At.Y / Square));
        if (!Trees.TryGetValue(at, out var list)) Trees[at] = list = [];
        list.Add(t);
    }

    /// <summary>The trees whose crowns may reach between two points.</summary>
    public List<AccessTree> TreesBetween(SitePoint a, SitePoint b)
    {
        const double reach = 12;
        var found = new List<AccessTree>();
        for (int x = (int)Math.Floor((Math.Min(a.X, b.X) - reach) / Square); x <= (int)Math.Floor((Math.Max(a.X, b.X) + reach) / Square); x++)
            for (int y = (int)Math.Floor((Math.Min(a.Y, b.Y) - reach) / Square); y <= (int)Math.Floor((Math.Max(a.Y, b.Y) + reach) / Square); y++)
                if (Trees.TryGetValue((x, y), out var list)) found.AddRange(list);
        return found;
    }

    /// <summary>Whether no trunk and no crown is on a straight line between two points, each with its height.</summary>
    public static bool Past(SitePoint eye, double eyeUp, SitePoint board, double boardUp, IReadOnlyList<AccessTree> trees)
    {
        double length = eye.DistanceTo(board);
        if (length < 1) return true;
        var dir = (board - eye) * (1 / length);
        foreach (var t in trees)
        {
            // (a crown behind the board that reaches over it hides its edge)
            double s = Math.Clamp(SiteGeometry.Dot(t.At - eye, dir), 0, length - 0.2);
            if ((eye + dir * s).DistanceTo(t.At) < t.Hides(eyeUp + (boardUp - eyeUp) * s / length - t.Foot)) return false;
        }
        return true;
    }

    /// <summary>The ground's grid, and how many of its cells to either side of a road are kept.</summary>
    public const int Cell = 5, Beside = 5;

    /// <summary>The roads whose signs are read in passing, and stand on banks.</summary>
    public static bool Matters(AccessRoad r) => r is { Layer: 0, Tunnel: false, Class: RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp or RoadClass.Major };

    /// <summary>The cells beside a road.</summary>
    public static IEnumerable<(int X, int Y)> Along(AccessRoad r)
    {
        foreach (var p in LandsideRules.Every(r.Line, Cell))
            for (int i = -Beside; i <= Beside; i++)
                for (int j = -Beside; j <= Beside; j++)
                    if (i * i + j * j <= Beside * Beside) yield return ((int)Math.Round(p.X / Cell) + i, (int)Math.Round(p.Y / Cell) + j);
    }

    /// <summary>The ground's height, NaN where it was not read: there it hides nothing.</summary>
    public double Ground(SitePoint p)
    {
        double x = p.X / Cell, y = p.Y / Cell;
        var (i, j) = ((int)Math.Floor(x), (int)Math.Floor(y));
        var (u, v) = (x - i, y - j);
        return (At(i, j) * (1 - u) + At(i + 1, j) * u) * (1 - v) + (At(i, j + 1) * (1 - u) + At(i + 1, j + 1) * u) * v;
        double At(int a, int b) => Cells.TryGetValue((a, b), out float up) ? up : double.NaN;
    }

    /// <summary>With another part of the same country.</summary>
    public AccessSight And(AccessSight o)
    {
        var cells = new Dictionary<(int, int), float>(Cells);
        foreach (var (at, up) in o.Cells) cells.TryAdd(at, up);
        var both = new AccessSight([.. Screens, .. o.Screens], cells);
        foreach (var t in Trees.Values.Concat(o.Trees.Values).SelectMany(l => l)) both.Add(t);
        return both;
    }

    /// <summary>A driver's eye over the road, metres.</summary>
    public const double Eye = 1.2;
    private const double Step = 1.5;

    /// <summary>Whether a straight line between two points, each with its height, is free of the ground and of every screen.</summary>
    /// <param name="near">The screens that may be in the way.</param>
    public bool Free(SitePoint eye, double eyeUp, SitePoint board, double boardUp, IReadOnlyList<AccessScreen> near)
    {
        double length = eye.DistanceTo(board);
        var dir = (board - eye) * (1 / Math.Max(length, 0.01));
        double Up(double s) => eyeUp + (boardUp - eyeUp) * s / length;
        for (double s = Step; s < length - 0.5; s += Step) if (Ground(eye + dir * s) > Up(s)) return false;
        foreach (var w in near)
        {
            var along = w.B - w.A;
            double cross = SiteGeometry.Cross(dir, along);
            if (Math.Abs(cross) < 1e-6) continue;
            var to = w.A - eye;
            double s = SiteGeometry.Cross(to, along) / cross, t = SiteGeometry.Cross(to, dir) / cross;
            if (s > 0 && s < length - 0.05 && t is >= 0 and <= 1 && w.TopA + (w.TopB - w.TopA) * t > Up(s)) return false;
        }
        return true;
    }
}
