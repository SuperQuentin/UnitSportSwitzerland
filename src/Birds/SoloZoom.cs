using System;

namespace UnitSport.Birds;

/// <summary>
/// The gentle zoom on a coot's solo (#3290): when it starts, holds and ends, the factor on the player's field of
/// view over time and the turn of the drawn view towards the soloist, on the same curve. A hand on a mouse is never
/// still, so small look movement neither ends nor delays it: only a turn of <see cref="Turned"/>, or something done,
/// does, and after <see cref="Calm"/> it may start again. Pure (no Godot types): <c>BirdLife.Zoom</c> feeds it.
/// Local and cosmetic, nothing on the wire.
/// </summary>
public struct SoloZoom
{
    /// <summary>The field of view at full zoom, as a factor of the player's own.</summary>
    public const float Narrow = 0.31f;   // of 68 degrees: 21, about 3.6 times the size on screen

    /// <summary>Seconds in and out.</summary>
    public const float In = 2f, Out = 1.3f;

    /// <summary>It only starts with at least this much of the solo left.</summary>
    public const float MinLeft = 3f;

    /// <summary>A deliberate turn: this far (radians) from where the look was when the zoom began.</summary>
    public const float Turned = 8f * MathF.PI / 180f;

    /// <summary>Seconds with nothing done before it starts again after ending.</summary>
    public const float Calm = 1f;

    /// <summary>
    /// What counts as looking at it (radians from the view's middle): wider than the zoomed frame, so the drawn view
    /// turns (<see cref="Turn"/>). Started, it may leave by <see cref="Slack"/> more before that ends it.
    /// </summary>
    public const float Across = 25f * MathF.PI / 180f, Up = 25f * MathF.PI / 180f, Slack = 6f * MathF.PI / 180f;

    private float _t, _calm, _yaw, _pitch;
    private double? _solo;
    private bool _on, _started, _ended;
    private string? _why;

    /// <summary>How far in the zoom is, 0 to 1 on its smooth curve: the share of <see cref="Turn"/> drawn.</summary>
    public readonly float Weight => _t * _t * (3f - 2f * _t);

    /// <summary>Started and not ended: the turn follows the view and the soloist. After, the last one is kept and eased out.</summary>
    public readonly bool Going => _on;

    /// <summary>
    /// The turn, about the world's up and then the view's right, from the view's forward <c>f</c> to the direction
    /// <c>to</c> the soloist, radians (yaw as atan2(-x, -z), pitch up).
    /// </summary>
    public static (float Yaw, float Pitch) Turn(float fx, float fy, float fz, float toX, float toY, float toZ) =>
        (MathF.IEEERemainder(MathF.Atan2(-toX, -toZ) - MathF.Atan2(-fx, -fz), MathF.Tau),
         MathF.Atan2(toY, MathF.Sqrt(toX * toX + toZ * toZ)) - MathF.Atan2(fy, MathF.Sqrt(fx * fx + fz * fz)));

    /// <summary>Whether a point in the camera's space (x right, y up, z back) counts as looked at, the gate widened by <paramref name="slack"/>.</summary>
    public static bool Framed(float x, float y, float z, float slack = 0f) =>
        z < 0f && MathF.Abs(MathF.Atan2(x, -z)) < Across + slack && MathF.Abs(MathF.Atan2(y, -z)) < Up + slack;

    /// <summary>
    /// The factor on the field of view after <paramref name="dt"/> seconds. <paramref name="solo"/> names the solo under
    /// way (null for none), <paramref name="early"/> that enough of it is left to start, <paramref name="framed"/> that
    /// it is looked at, <paramref name="kept"/> that it still is (the wider gate), <paramref name="stop"/> what the
    /// player is doing that rules it out (null for nothing), <paramref name="yaw"/> and <paramref name="pitch"/> the
    /// look. <paramref name="said"/> is a line for the log, once per start, end or solo that passed without it.
    /// Always 1 in VR.
    /// </summary>
    public float Update(float dt, double? solo, bool early, bool framed, bool kept, string? stop, float yaw, float pitch,
        bool vr, out string? said)
    {
        said = null;
        if (solo != _solo)
        {
            if (_on) said = "solo zoom ends: the solo is over";
            else if (_solo != null && !_started) said = $"no zoom this solo: {_why ?? "looked at too late"}";
            (_solo, _on, _started, _ended, _why) = (solo, false, false, false, null);
        }
        if (vr)
        {
            (_t, _on, _why) = (0f, false, "VR");
            return 1f;
        }
        bool turned = MathF.Sqrt(MathF.Pow(MathF.IEEERemainder(yaw - _yaw, MathF.Tau), 2f) + MathF.Pow(pitch - _pitch, 2f)) > Turned;
        if (_on)
        {
            if (stop != null || turned || !kept)
            {
                (_on, _ended, _calm, _yaw, _pitch) = (false, true, 0f, yaw, pitch);
                said = $"solo zoom ends: {stop ?? (turned ? "turned away" : "the soloist left the view")}";
            }
        }
        else
        {
            // calm is counted from where the look rests: a turn starts it over
            if (stop != null || turned) (_calm, _yaw, _pitch) = (0f, yaw, pitch);
            else _calm += dt;
            if (solo != null && early && framed && stop == null && (!_ended || (_calm >= Calm && _t == 0f)))
            {
                said = _ended ? "solo zoom starts again" : "solo zoom starts";
                (_on, _started, _yaw, _pitch) = (true, true, yaw, pitch);
            }
            else if (solo != null && early && !_started) _why = stop ?? (framed ? null : "the soloist was not looked at");
        }
        _t = _on ? MathF.Min(1f, _t + dt / In) : MathF.Max(0f, _t - dt / Out);
        return 1f - (1f - Narrow) * Weight;
    }
}
