using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Core;

/// <summary>
/// Where a thing at a place stands, in the space of the node that holds it (#2659, #2948). Two things go wrong when each
/// holder works it out for itself: an origin shift turns the holder by a hundredth of a degree, so a difference of world
/// positions is no local position (0.93 m too high 2.4 km from the origin); and the ground sharpens as finer tiles arrive,
/// so a height kept from the first one is metres off on a slope. Ask again while the thing is shown
/// (<see cref="Key"/> tells whether the ground under it changed).
/// </summary>
public static class GroundSpot
{
    /// <summary>
    /// <paramref name="at"/> in <paramref name="space"/>'s own axes, on the ground when the ground is there (it arrives with its tile),
    /// at its own altitude until then.
    /// </summary>
    public static Vector3 In(Node3D space, OriginFrame frame, GlobalPos at, Func<Vector3, float?> ground, out bool grounded)
    {
        var w = frame.ToWorld(at);
        grounded = false;
        if (ground(w) is { } y)
        {
            // up along the plumb line there, not the world's Y: a place's altitude may be 0, and 2 km up the two are metres apart
            w = frame.ToWorld(at.WithAlt(frame.AltitudeOf(w with { Y = y })));
            if (ground(w) is { } z) w.Y = z;
            grounded = true;
        }
        return space.ToLocal(w);
    }

    /// <summary>For the checks: how many things there are, and how far the worst of them is from the ground (metres; +inf without ground).</summary>
    public static (int Things, float WorstM) Off(IEnumerable<Vector3> world, Func<Vector3, float?> ground)
    {
        int n = 0;
        float worst = 0;
        foreach (var w in world)
        {
            n++;
            worst = Mathf.Max(worst, ground(w) is { } y ? Mathf.Abs(w.Y - y) : float.PositiveInfinity);
        }
        return (n, worst);
    }

    /// <summary>For the checks: a holder as an origin shift 2.4 km on leaves it, moved and turned by a hundredth of a degree or two.</summary>
    public static void AsAfterShift(Node3D holder) =>
        holder.GlobalTransform = new Transform3D(new Basis(Vector3.Forward, 0.0004f), holder.GlobalPosition + new Vector3(2400, 0, 0));

    /// <summary>The ground's height in decimetres, for a "has anything changed" key: another one when the ground sharpens under a thing.</summary>
    public static int Key(float? ground) => ground is { } y ? Mathf.RoundToInt(y * 10) : int.MinValue;
}
