using System;

namespace UnitSport.Birds;

/// <summary>
/// The gentle zoom on a coot's solo (#3290): when it starts, holds and ends, the factor on the player's field of
/// view over time and the turn of the drawn view towards the soloist, on the same curve. Pure (no Godot types): <c>BirdLife.Zoom</c> feeds it. Local and cosmetic, nothing on the wire.
/// </summary>
public struct SoloZoom
{
    /// <summary>The field of view at full zoom, as a factor of the player's own.</summary>
    public const float Narrow = 0.31f;   // of 68 degrees: 21, about 3.6 times the size on screen

    /// <summary>Seconds in and out.</summary>
    public const float In = 2f, Out = 1.3f;

    /// <summary>It only starts with at least this much of the solo left.</summary>
    public const float MinLeft = 3f;

    // tan of 25 and of 15 degrees: what counts as looking at it. Wider than the zoomed frame, so the drawn view turns (Turn)
    private const float TanAcross = 0.4663f, TanUp = 0.2679f;

    private float _t;
    private double? _on, _done;

    /// <summary>How far in the zoom is, 0 to 1 on its smooth curve: the share of <see cref="Turn"/> drawn.</summary>
    public readonly float Weight => _t * _t * (3f - 2f * _t);

    /// <summary>Started and not ended: the turn follows the view and the soloist. After, the last one is kept and eased out.</summary>
    public readonly bool Going => _on != null;

    /// <summary>
    /// The turn, about the world's up and then the view's right, from the view's forward <c>f</c> to the direction
    /// <c>to</c> the soloist, radians (yaw as atan2(-x, -z), pitch up).
    /// </summary>
    public static (float Yaw, float Pitch) Turn(float fx, float fy, float fz, float toX, float toY, float toZ) =>
        (MathF.IEEERemainder(MathF.Atan2(-toX, -toZ) - MathF.Atan2(-fx, -fz), MathF.Tau),
         MathF.Atan2(toY, MathF.Sqrt(toX * toX + toZ * toZ)) - MathF.Atan2(fy, MathF.Sqrt(fx * fx + fz * fz)));

    /// <summary>Whether a point in the camera's space (x right, y up, z back) counts as looked at.</summary>
    public static bool Framed(float x, float y, float z) => z < 0f && MathF.Abs(x) < -z * TanAcross && MathF.Abs(y) < -z * TanUp;

    /// <summary>
    /// The factor on the field of view after <paramref name="dt"/> seconds. <paramref name="solo"/> names the solo under
    /// way (null for none), <paramref name="framed"/> that it is looked at with enough of it left,
    /// <paramref name="allowed"/> that the view is the player's on foot, <paramref name="acted"/> that the player did
    /// anything. Once ended by the player or the view it does not start again in that solo. Always 1 in VR.
    /// </summary>
    public float Update(float dt, double? solo, bool framed, bool allowed, bool acted, bool vr)
    {
        if (vr)
        {
            (_t, _on) = (0f, null);
            return 1f;
        }
        if (_on is { } on)
        {
            if (solo != on) _on = null;
            else if (acted || !allowed) (_on, _done) = (null, on);
        }
        if (_on == null && solo is { } now && now != _done && framed && allowed && !acted) _on = now;
        _t = _on != null ? MathF.Min(1f, _t + dt / In) : MathF.Max(0f, _t - dt / Out);
        return 1f - (1f - Narrow) * Weight;
    }
}
