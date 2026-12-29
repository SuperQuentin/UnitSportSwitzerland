using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Core;

namespace UnitSport.Airports.People;

/// <summary>The officer in a passport booth and a player who comes to it (#3296): they look up at them, stamp, and go on. On this copy alone.</summary>
public partial class TerminalPeople
{
    /// <summary>Seconds they look at who has come, and seconds until they are done.</summary>
    private const double LooksFor = 0.7, StampsFor = 2.2;

    /// <summary>For the checks: how many officers are at it now.</summary>
    public int Stamping => _shown.Count(a => GameClock.Now < a.StampsTo);

    /// <summary>Whether an officer is seen in a booth, a point of the plan's frame.</summary>
    public bool Officer(Vector3 booth) => In(booth) != null;

    /// <summary>Whether an officer sits in a booth, who looks up at a body there. Both in the plan's frame.</summary>
    public bool LooksUp(Vector3 booth, Vector3 who)
    {
        if (In(booth) is not { } a) return false;
        a.StampsTo = GameClock.Now + StampsFor;
        a.LooksAt = new Vector2(who.X, who.Z);
        return true;
    }

    private Actor? In(Vector3 booth)
    {
        foreach (var a in _shown)
        {
            if (!a.Seen || a.Person.Role != CrowdRole.Staff || a.Person.Post != ServerKind.Booth || Math.Abs(a.Pose.At.Y - booth.Y) > 1 || new Vector2(a.Pose.At.X - booth.X, a.Pose.At.Z - booth.Z).Length() > 1.1f) continue;
            return a;
        }
        return null;
    }

    private static void Stamps(Actor a)
    {
        double left = a.StampsTo - GameClock.Now;
        if (left <= 0) return;
        a.Pose.Yaw = Turn.Facing(a.LooksAt - new Vector2(a.Pose.At.X, a.Pose.At.Z));
        if (left < StampsFor - LooksFor) a.Pose.Act = CrowdAct.Busy;
    }
}
