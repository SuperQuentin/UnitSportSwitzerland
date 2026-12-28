using System;

namespace UnitSport.Birds;

/// <summary>
/// The gentle zoom on a coot's solo (#3290): when it starts, holds and ends, and the factor on the player's field of
/// view over time. Pure (no Godot types): <c>BirdLife.Zoom</c> feeds it. Local and cosmetic, nothing on the wire.
/// </summary>
public struct SoloZoom
{
    /// <summary>The field of view at full zoom, as a factor of the player's own.</summary>
    public const float Narrow = 0.6f;

    /// <summary>Seconds in and out.</summary>
    public const float In = 1.5f, Out = 1f;

    /// <summary>It only starts with at least this much of the solo left.</summary>
    public const float MinLeft = 2f;

    // tan of 25 and of 15 degrees: well inside the zoomed frame, so the aim never has to move
    private const float TanAcross = 0.4663f, TanUp = 0.2679f;

    private float _t;
    private double? _on, _done;

    /// <summary>Whether a point in the camera's space (x right, y up, z back) is where the zoomed view would keep it.</summary>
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
        return 1f - (1f - Narrow) * _t * _t * (3f - 2f * _t);
    }
}
