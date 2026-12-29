using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Interiors;
using UnitSport.Player;

namespace UnitSport.Airports.People;

/// <summary>
/// The crowd and the players on the same seats (#3255). Whoever of the crowd would sit where a player does takes another of that bench, on this copy
/// alone: their day stays as it is, they are shown beside it until they get up. With no other free they are not drawn (<see cref="Aside"/>).
/// </summary>
public partial class TerminalPeople
{
    /// <summary>How soon somebody sees that their seat is gone, ms, and how many places on they go.</summary>
    private const int SeesMs = 3000, PlacesOn = 5;
    private const float ShiftMs = 1.1f;
    private readonly List<Vector3> _players = [];

    /// <summary>Whether one of the crowd is shown sitting there, a floor's point of the plan's frame.</summary>
    public bool Seated(Vector3 at)
    {
        foreach (var a in _shown)
            if (a.Seen && a.Pose.Act == CrowdAct.Sit && OnSeat(a.Pose.At + new Vector3(a.Shift.X, 0, a.Shift.Y), at)) return true;
        return false;
    }

    private static bool OnSeat(Vector3 a, Vector3 b) => Math.Abs(a.Y - b.Y) < 0.6f && new Vector2(a.X - b.X, a.Z - b.Z).LengthSquared() < 0.35f * 0.35f;

    private bool Played(Vector3 at)
    {
        foreach (var p in _players) if (OnSeat(p, at)) return true;
        return false;
    }

    /// <summary>The players and bots who sit in this terminal now.</summary>
    private void Sitting()
    {
        _players.Clear();
        foreach (var body in InteriorNode.BeamBodies)
            if (body is FootPlayer { PoseKind: FootPlayer.PoseSit } && IsInstanceValid(body) && body.IsInsideTree() && ToLocal(body.GlobalPosition) is var at && _bounds.HasPoint(at)) _players.Add(at);
    }

    private void Reseat(Actor a, int t, float delta, bool was)
    {
        if (_players.Count == 0 && a.Else == null && a.Shift == Vector2.Zero) return;
        // the seat they have, or are about to
        var pose = a.Pose;
        if (pose.Act != CrowdAct.Sit && _players.Count > 0)
        {
            int hint = a.Hint;
            if (a.Person.Track.At(t + SeesMs, ref hint, out var soon)) pose = soon;
        }
        if (pose.Act != CrowdAct.Sit) a.Else = null;
        else if (a.Else is { } e ? Gone(a, new Vector3(e.Hip.X, pose.At.Y, e.Hip.Y)) : Played(pose.At)) a.Else = Other(a, pose.At);
        var want = a.Else is { } s ? s.Hip - new Vector2(pose.At.X, pose.At.Z) : Vector2.Zero;
        if (!was) a.Shift = want;
        if (a.Shift == want) return;
        var left = want - a.Shift;
        float len = left.Length(), step = ShiftMs * delta;
        a.Shift = len <= step ? want : a.Shift + left / len * step;
        // not sitting down before they are there
        if (len > step && a.Pose.Act == CrowdAct.Sit) (a.Pose.Act, a.Pose.Speed) = (CrowdAct.Walk, ShiftMs);
    }

    /// <summary>A seat somebody went on to is taken: a player sits there, or one of the crowd whose own it is.</summary>
    private bool Gone(Actor a, Vector3 at)
    {
        if (Played(at)) return true;
        foreach (var o in _shown)
            if (o != a && o.Seen && o.Pose.Act == CrowdAct.Sit && OnSeat(o.Pose.At + new Vector3(o.Shift.X, 0, o.Shift.Y), at)) return true;
        return false;
    }

    private TerminalSeat? Other(Actor a, Vector3 at)
    {
        if (AirportTerminals.SeatsOf(_plan) is not { } seats) return null;
        var (flat, level) = (new Vector2(at.X, at.Z), LevelOf(at.Y));
        if (seats.Nearest(level, flat, 0.3f, _ => true) is not { } own) return null;
        return seats.Nearest(level, flat, PlacesOn * TerminalNorms.SeatPitch + 0.1f, s => s.Bench == own.Bench && s != own && !Gone(a, new Vector3(s.Hip.X, at.Y, s.Hip.Y)));
    }
}
