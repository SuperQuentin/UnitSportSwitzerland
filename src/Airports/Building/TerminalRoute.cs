using Godot;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// A way through a terminal walked point by point, for a body that reads no keys (a bot, a check): the plan's own
/// (<see cref="AirportTerminals.Way"/>), kept in the building's frame, which moves with the origin. It answers a wish; the
/// body's own walk, the escalators and the server's authority do the rest.
/// </summary>
public sealed class TerminalRoute(IReadOnlyList<Vector3> points)
{
    /// <summary>A point is reached this near, metres; no headway for this long is being stuck, seconds.</summary>
    private const float Reach = 0.4f;
    private const double StuckSeconds = 4;

    private int _leg;
    private float _best = float.MaxValue;
    private double _bestAt = double.NaN;

    public IReadOnlyList<Vector3> Points => points;
    public int Leg => _leg;
    public bool Done => _leg >= points.Count;
    public bool Stuck { get; private set; }
    public float Length => Enumerable.Range(1, Math.Max(0, points.Count - 1)).Sum(i => points[i].DistanceTo(points[i - 1]));

    /// <summary>
    /// The way to go now, a direction in this world of at most length 1; zero when it is there or stuck.
    /// <paramref name="step"/> is how far the body gets before it is asked again: a point is not overshot.
    /// </summary>
    public Vector3 Wish(TerminalBuilding building, Vector3 world, double now, float step = 0)
    {
        var at = building.ToLocal(world);
        while (!Done)
        {
            var to = points[_leg] - at;
            float d = new Vector2(to.X, to.Z).Length();
            if (d < Math.Max(Reach, Math.Min(step, 0.6f)) && Math.Abs(to.Y) < 1) { _leg++; (_best, _bestAt) = (float.MaxValue, now); continue; }
            if (d < _best - 0.15f || double.IsNaN(_bestAt)) (_best, _bestAt) = (d, now);
            else if (now - _bestAt > StuckSeconds) { Stuck = true; return Vector3.Zero; }
            return (building.GlobalBasis * new Vector3(to.X, 0, to.Z)).Normalized();
        }
        return Vector3.Zero;
    }
}
