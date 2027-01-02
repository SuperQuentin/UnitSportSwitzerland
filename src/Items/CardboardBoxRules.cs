using System;

namespace UnitSport.Items;

// Plain C#, no Godot: linked into the unit tests (docs/notes/items/cardboard-box.md).

/// <summary>The cardboard box's numbers and rules (#3294): its size, the walk under it, who sees it move, and its post fare.</summary>
public static class CardboardBoxRules
{
    /// <summary>The box over the feet, m: from <see cref="Bottom"/> (the shoes show under it) to <see cref="Top"/>.</summary>
    public const float Width = 0.76f, Depth = 0.72f, Bottom = 0.20f, Top = 1.06f;
    /// <summary>The body under it (capsule) and the eye at its slot, m.</summary>
    public const float BodyHeight = 1.10f, EyeHeight = 0.86f;
    /// <summary>The walk under it, m/s: slow and crouched.</summary>
    public const float WalkSpeed = 0.9f;
    /// <summary>Above this the box is moving (published stride speed), m/s.</summary>
    public const float MovingSpeed = 0.15f;
    /// <summary>A watcher notices a moving box this far, m, within this half angle of where it faces.</summary>
    public const float SeeRange = 15f, SeeHalfAngleDeg = 60f;
    /// <summary>One "!" per watcher in this long, s, and how long it shows.</summary>
    public const double AlertEvery = 4.0, AlertShown = 1.2;
    /// <summary>A bot does not notice a still box beyond this, m.</summary>
    public const float BotStillSense = 3f;
    /// <summary>A second player gets under a standing box from this near, m.</summary>
    public const float ShareReach = 1.8f;
    /// <summary>Parcel post pays this share of the fare.</summary>
    public const double ParcelShare = 0.5;

    public static bool Moving(float speed) => speed > MovingSpeed;

    /// <summary>
    /// Whether a watcher whose eye is at (<paramref name="x"/>, <paramref name="y"/>, <paramref name="z"/>) from the box
    /// (box minus eye) and who faces (<paramref name="fx"/>, <paramref name="fz"/>) has it in view: range and cone only,
    /// the caller casts the ray.
    /// </summary>
    public static bool InView(float x, float y, float z, float fx, float fz)
    {
        if (x * x + y * y + z * z > SeeRange * SeeRange) return false;
        float flat = MathF.Sqrt(x * x + z * z), face = MathF.Sqrt(fx * fx + fz * fz);
        if (flat < 0.01f || face < 0.01f) return true;
        return (x * fx + z * fz) / (flat * face) >= MathF.Cos(SeeHalfAngleDeg * MathF.PI / 180f);
    }

    /// <summary>Whether a watcher last alerted at <paramref name="last"/> may be alerted again.</summary>
    public static bool MayAlert(double last, double now) => now - last >= AlertEvery;

    /// <summary>Whether a bot notices a box <paramref name="distance"/> away that is <paramref name="moving"/> or not.</summary>
    public static bool BotNotices(bool moving, float distance) => moving || distance <= BotStillSense;

    /// <summary>A fare sent as parcel post: the share, rounded up to whole francs.</summary>
    public static int ParcelFare(int chf) => (int)Math.Ceiling(chf * ParcelShare - 1e-9);
}
