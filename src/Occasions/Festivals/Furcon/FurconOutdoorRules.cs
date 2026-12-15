// Plain C#, no Godot: linked into the unit tests (docs/notes/occasions/festival-furcon.md, "Outdoors (phase 3)").

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The hostel's terrace (#2342, phase 3) in its own frame, and where that frame stands: metres east and north of the hotel's point (as every
/// <see cref="FurconPlaces"/> offset), read once off the real ground and solids with <c>--furconsurvey</c>. The terrace is the flat shelf west of the
/// hostel, facing the valley: its local +X points away from the hostel (west-south-west), +Y to the left of that. Everything here is local
/// metres; <see cref="ToOffset"/> and <see cref="ToLocal"/> turn them. The deck is a plinth over the ground (the terrain cannot be dug), the pool
/// a tub standing on it, so a swimmer needs no pit.
/// </summary>
public static class TerraceLayout
{
    /// <summary>The frame's origin, metres east and north of the hotel's point, and the turn of its +X, degrees counter-clockwise from east.</summary>
    public const double OriginEast = -82, OriginNorth = 64, YawDeg = 250;

    /// <summary>The deck: x and y half extents, m.</summary>
    public const double DeckHalfX = 10, DeckHalfY = 6;

    /// <summary>The deck's top over the highest ground under it, m (the plinth hides the rest).</summary>
    public const double DeckLift = 0.15;

    /// <summary>The tub: its middle in the frame, the water's size inside it, the rim round it, its height over the deck and the water's depth, m.</summary>
    public const double PoolX = 4, PoolY = 0, PoolLength = 8, PoolWidth = 4, RimWidth = 1.0, TubHeight = 1.6, WaterDepth = 1.5;

    /// <summary>The ramp up to the rim on the tub's hostel-side end: where its foot is (x), how wide it is, m.</summary>
    public const double RampFootX = -7, RampWidth = 1.6;

    /// <summary>The campfire ring's middle in the frame, its ring and seat radii, m.</summary>
    public const double FireX = 2, FireY = -11.5, FireRing = 0.9, SeatRadius = 2.4;

    /// <summary>The heat lamp's post (the drying dryer) in the frame, and how far its warmth reaches, m.</summary>
    public const double LampX = -4, LampY = 5, LampReach = 4;

    private static double C => Math.Cos(YawDeg * Math.PI / 180);

    private static double S => Math.Sin(YawDeg * Math.PI / 180);

    /// <summary>A point of the frame as metres east and north of the hotel's point.</summary>
    public static (double East, double North) ToOffset(double x, double y) => (OriginEast + x * C - y * S, OriginNorth + x * S + y * C);

    /// <summary>Metres east and north of the hotel's point as a point of the frame.</summary>
    public static (double X, double Y) ToLocal(double east, double north)
    {
        double de = east - OriginEast, dn = north - OriginNorth;
        return (de * C + dn * S, -de * S + dn * C);
    }

    /// <summary>The turn of the frame's +X as a bearing in radians counter-clockwise from east.</summary>
    public static double YawRad => YawDeg * Math.PI / 180;

    /// <summary>Whether a point (metres east and north of the hotel's point) is over the pool's water.</summary>
    public static bool InPool(double east, double north)
    {
        var (x, y) = ToLocal(east, north);
        return Math.Abs(x - PoolX) <= PoolLength / 2 && Math.Abs(y - PoolY) <= PoolWidth / 2;
    }

    /// <summary>Whether a point is within the heat lamp's warmth.</summary>
    public static bool NearLamp(double east, double north)
    {
        var (x, y) = ToLocal(east, north);
        return (x - LampX) * (x - LampX) + (y - LampY) * (y - LampY) <= LampReach * LampReach;
    }
}

/// <summary>
/// A fursuit's wetness (#2342): one number 0 (dry) to 1 (soaked), held by the server. In the pool it rises in seconds; out of it, it dries slowly
/// in the open and quickly by a lounge fan or the terrace's heat lamp. <see cref="Soaked"/> is the flag that goes on the wire (once on change),
/// with a gap between wet and dry so it does not flicker at the edge. Pure, a second at a time.
/// </summary>
public static class SoakRules
{
    /// <summary>Wet at or over this: soaked; dry again under <see cref="DryBelow"/>.</summary>
    public const float WetAt = 0.6f, DryBelow = 0.2f;

    /// <summary>Per second: soaked in 3 s in the water, dry in about 3 minutes in the open, in 20 s by a fan or the lamp.</summary>
    public const float Soak = 1f / 3f, DryOpen = 1f / 180f, DryFan = 1f / 20f;

    public static float Step(float wet, bool inPool, bool dryerNear, float dt)
    {
        float rate = inPool ? Soak : dryerNear ? -DryFan : -DryOpen;
        return Math.Clamp(wet + rate * dt, 0f, 1f);
    }

    /// <summary>The flag after a step: set when wet reaches <see cref="WetAt"/>, cleared under <see cref="DryBelow"/>, else kept.</summary>
    public static bool Soaked(float wet, bool was) => wet >= WetAt || (was && wet >= DryBelow);
}

/// <summary>The group walk's route (#2342): metres east and north of the hotel's point, ground-sampled and kept off the solids with <c>--furconsurvey</c>.</summary>
public static class WalkRoute
{
    /// <summary>The square, the village's core (stop), the way back, the viewpoint above Reuti (stop), and the way back to the square.</summary>
    public static readonly (double East, double North)[] Points =
    [
        (48, 4), (76, -4), (166, -44), (214, -50),                          // 3: the village core (photo stop)
        (166, -44), (76, -4), (54, 20), (26, 96), (44, 86), (64, 128), (48, 158), (58, 176), (92, 172), (104, 146), (124, 126), (136, 124),
        (136, 104), (144, 96), (150, 100),                                  // 18: the viewpoint (photo stop)
        (144, 96), (136, 104), (136, 124), (124, 126), (104, 146), (92, 172), (58, 176), (48, 158), (64, 128), (44, 86), (26, 96), (54, 20), (48, 4),
    ];

    /// <summary>The indices of <see cref="Points"/> that are photo stops.</summary>
    public static readonly int[] StopPoints = [3, 18];

    public static WalkPath Path() => new(Points);

    public static WalkRun Run()
    {
        var path = Path();
        return new WalkRun(path, StopPoints.Select(path.AlongOf).ToArray());
    }

    /// <summary>The lead's marker holds these many metres in front of the members at the start, and a member joins within <see cref="WalkRules.JoinReach"/> of the start point.</summary>
    public static (double East, double North) Start => Points[0];
}
