using System;

namespace UnitSport.Net;

/// <summary>
/// Dead reckoning of a server-traffic vehicle along its path (#2062 P3, the user's ask: traffic follows known paths, so a
/// peer is sent where it is along its path and how it moves there, not its position many times a second). Pure, tier-0
/// tested (<c>TrafficWireTests</c>).
/// <list type="bullet">
/// <item>A <see cref="Motion"/> is the vehicle's distance along its current path (<see cref="TrafficWire.Path"/>), speed,
/// acceleration, and its offset right of the path's line and how fast that changes, at a server time.</item>
/// <item>Both sides run the same <see cref="Predict"/>: the client draws the prediction at the server clock's now (no
/// interpolation delay), the server sends a new motion to a peer only when that peer's prediction would be more than
/// <see cref="Tolerance"/> off what the vehicle really does (<see cref="Due"/>), or after <see cref="KeepAlive"/>.</item>
/// <item>The tolerance is tight where something can touch the vehicle: within <see cref="TouchM"/> of the peer's own body
/// (its physics collides with the drawn vehicle), loose far away.</item>
/// </list>
/// </summary>
public static class TrafficMotion
{
    /// <param name="T">Server time of the state.</param>
    /// <param name="S">Metres along the path from its start.</param>
    /// <param name="Speed">m/s along the path, never below 0 (a vehicle backing up is re-pathed).</param>
    /// <param name="Accel">m/s², held until the next motion (a braking vehicle stops at 0 and stays).</param>
    /// <param name="Lateral">Metres right of the path's line.</param>
    /// <param name="LateralRate">m/s, held for at most <see cref="LateralFor"/> s (a lane change ends).</param>
    public readonly record struct Motion(double T, float S, float Speed, float Accel, float Lateral, float LateralRate);

    /// <summary>Within this of the peer's body the tolerance is <see cref="TouchTolerance"/> (m).</summary>
    public const float TouchM = 40f;
    public const float TouchTolerance = 0.05f;
    public const float NearTolerance = 0.25f;
    public const float FarTolerance = 0.6f;

    /// <summary>The longest a prediction runs on one motion (s): past it the vehicle holds where it got to.</summary>
    public const float MaxAhead = 6f;

    /// <summary>The longest a lateral rate is carried on (s): a lane change takes 3-5 s.</summary>
    public const float LateralFor = 2f;

    /// <summary>The prediction at server time <paramref name="t"/>: distance along the path, speed, lateral offset.</summary>
    public static (float S, float Speed, float Lateral) Predict(in Motion m, double t)
    {
        float dt = (float)Math.Clamp(t - m.T, 0, MaxAhead);
        float v = m.Speed, a = m.Accel, s;
        if (a < 0f && v > 0f && dt > -v / a)
        {
            float stop = -v / a;   // it comes to a stand within the step
            s = m.S + v * stop + 0.5f * a * stop * stop;
            v = 0f;
        }
        else if (v <= 0f && a <= 0f) { s = m.S; v = 0f; }
        else
        {
            s = m.S + v * dt + 0.5f * a * dt * dt;
            v = Math.Max(0f, v + a * dt);
        }
        float lateral = m.Lateral + m.LateralRate * Math.Min(dt, LateralFor);
        return (s, v, lateral);
    }

    /// <summary>The tolerance for a vehicle this far (m) from the peer's body.</summary>
    public static float Tolerance(float fromBody) => fromBody <= TouchM ? TouchTolerance
        : fromBody <= TrafficInterest.NearM ? NearTolerance : FarTolerance;

    /// <summary>
    /// The longest a peer goes without a motion for a vehicle this far (s), however well it predicts; 1 s also far away while the
    /// motion sent holds an acceleration (#2717): ordinary motions go unreliably and the server takes one as delivered once sent,
    /// so a peer that lost one went on from the one before, its acceleration with it. At Lausanne a car 240 m out ran off at
    /// 14 m/s against its 8, 19 m out in 2.5 s, until the 5 s keep-alive. A steady one drifts by its speed's error only.
    /// </summary>
    public static double KeepAlive(float fromBody, float accel = 0f) => fromBody <= TrafficInterest.NearM || Math.Abs(accel) > SteadyAccel ? 1.0 : 5.0;

    /// <summary>Under this a motion's acceleration counts as none for the keep-alive (m/s²).</summary>
    public const float SteadyAccel = 0.05f;

    /// <summary>
    /// Whether the peer needs a new motion now: the one it was last sent (<paramref name="sent"/>) predicts the vehicle more
    /// than the tolerance off where it is (<paramref name="now"/>: along, or across at half the tolerance), or it predicts a
    /// stand while the vehicle moves off (a start from a red is the moment a peer must see), or the keep-alive is up.
    /// </summary>
    public static bool Due(in Motion sent, in Motion now, float fromBody)
    {
        if (now.T - sent.T >= KeepAlive(fromBody, sent.Accel)) return true;
        var (s, v, lateral) = Predict(sent, now.T);
        float tol = Tolerance(fromBody);
        if (Math.Abs(s - now.S) > tol || Math.Abs(lateral - now.Lateral) > tol * 0.5f) return true;
        return v == 0f && now.Speed > 0.2f;
    }

    /// <summary>
    /// How a client eases from what it drew to a fresh motion's prediction (s): a correction is spread over this, never a jump,
    /// unless it is over <see cref="SnapMetres"/>.
    /// </summary>
    public const float Ease = 0.3f;
    public const float SnapMetres = 10f;
}
