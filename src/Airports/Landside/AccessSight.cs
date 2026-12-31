using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Landside;

/// <summary>A piece of a railing or a wall beside a road, and how high its top is over the airport's plane, metres.</summary>
public readonly record struct AccessScreen(SitePoint A, SitePoint B, double TopA, double TopB);

/// <summary>What may stand between a driver and a sign (#3386): the ground, whose banks rise beside a road, and the railings and walls on it.</summary>
/// <param name="Cells">The ground's height over the airport's plane, every <see cref="Cell"/> metres beside the large roads.</param>
public sealed record AccessSight(List<AccessScreen> Screens, Dictionary<(int X, int Y), float> Cells)
{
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
        return new([.. Screens, .. o.Screens], cells);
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
