using UnitSport.Core;

namespace UnitSport.Net;

/// <summary>
/// The server's range checks on what a client asks for (#2677): coarse on purpose. The client has already applied the
/// exact reach, and the server's copy of it is behind; this only refuses what is plainly somewhere else. Between Earth
/// places (<see cref="GlobalPos"/>), never world vectors: on the server the two may be in different regions' frames
/// (#1456), or on different bodies, which is never near. Pure, so tier 0 checks it.
/// </summary>
public static class ServerReach
{
    /// <summary>Allowed over the client's own reach for a copy that is a little behind, m.</summary>
    public const double Slack = 5;

    /// <summary>And this many seconds of the asker's own motion: a position sent before the request, or lost.</summary>
    public const double LagSeconds = 1;

    /// <summary>How far away the server lets something be that a client may reach from <paramref name="reach"/> m, at <paramref name="speed"/> m/s.</summary>
    public static double Limit(double reach, double speed) => reach + Slack + speed * LagSeconds;

    /// <summary>Whether <paramref name="target"/> is within the limit of <paramref name="asker"/>. A place or speed that is not a number is not.</summary>
    public static bool Within(GlobalPos asker, GlobalPos target, double reach, double speed) =>
        asker.DistanceTo(target) <= Limit(reach, speed);
}
