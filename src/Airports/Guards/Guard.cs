using Godot;

namespace UnitSport.Airports.Guards;

public enum GuardAct : byte { Comes, Tells, Leads, Leaves, Gone }

/// <summary>
/// One guard with one player, from the corner to the last word (#2935), in the building's frame. The world gives it ways and
/// where the player is; it answers with where it stands and what it says.
/// </summary>
public sealed class Guard(GuardReason why, List<Vector3> coming)
{
    public const float ComesAt = 2.6f, LeadsAt = 1.5f, LeavesAt = 1.4f;
    /// <summary>Near enough to speak; further than this behind, a guard who leads waits; too far to go on talking. Metres.</summary>
    public const float SpeaksM = 2.4f, LagM = 6, LostM = 12;
    private const double SaysFor = 6, WaitsFor = 9, ComesFor = 50, LeavesFor = 25;

    /// <summary>A way was asked for: the world answers with <see cref="Take"/>. True: out to the street; false: to the player.</summary>
    public Action<bool>? Ask { get; init; }
    public Action<GuardLine>? Says { get; init; }

    public GuardReason Why { get; private set; } = why;
    public GuardAct Act { get; private set; } = GuardAct.Comes;
    public Vector3 At { get; private set; } = coming.Count > 0 ? coming[0] : default;
    public float Yaw { get; private set; }
    /// <summary>Metres a second now.</summary>
    public float Speed { get; private set; }
    /// <summary>Whether it ended with the guard giving up.</summary>
    public bool GaveUp { get; private set; }

    /// <summary>Whether a word was said.</summary>
    public bool Spoke => _said;

    private List<Vector3> _way = coming;
    /// <summary>Where it has been, to go back by.</summary>
    private readonly List<Vector3> _trail = coming.Count > 0 ? [coming[0]] : [];
    private int _leg = 1, _told;
    private double _since, _clean, _wait;
    private bool _asked, _said, _follow, _near;

    /// <summary>The way asked for; empty when there is none, which ends it.</summary>
    public void Take(List<Vector3> way)
    {
        if (!_asked) return;
        _asked = false;
        if (way.Count < 2)
        {
            // no way to them (behind a rope, on a counter): said from here, if that is near enough
            if (Act == GuardAct.Tells) Give(); else if (_near) Tell(GuardReason.None); else Leave();
            return;
        }
        (_way, _leg) = ([At, .. way.Skip(1)], 1);
    }

    /// <param name="now">Why a guard would come at this moment, <see cref="GuardReason.None"/> once it is settled.</param>
    /// <param name="player">Where the player is.</param>
    public void Step(double dt, GuardReason now, Vector3 player)
    {
        _since += dt;
        Speed = 0;
        _clean = now == GuardReason.None ? _clean + dt : 0;
        float far = At.DistanceTo(player);
        _near = far < LostM && Math.Abs(At.Y - player.Y) < 1.5f;
        if (Act is GuardAct.Comes or GuardAct.Tells or GuardAct.Leads && _clean > 0.8)
        {
            // settled: a thank you when it was said, and off
            if (_said && far < LostM) Says?.Invoke(Act == GuardAct.Leads && Why != GuardReason.Weapon ? GuardLine.Out : GuardLine.Thanks);
            Leave();
        }
        switch (Act)
        {
            case GuardAct.Comes:
                if (far < SpeaksM && Math.Abs(At.Y - player.Y) < 1.5f) { Tell(now); break; }
                if (_since > ComesFor) { Leave(); break; }
                // (as near as the way goes, a rope or a counter between: said from here)
                if (_leg >= _way.Count && _near && _way[^1].DistanceTo(player) <= 4) { Tell(now); break; }
                if (_leg >= _way.Count || _way[^1].DistanceTo(player) > 4) AskFor(false);
                Walk(dt, ComesAt);
                break;
            case GuardAct.Tells:
                Face(player);
                if (now != GuardReason.None && now != Why) { Tell(now); break; }
                if (far > LostM) { Again(); break; }
                if (_since < SaysFor) break;
                if (!_follow) { _follow = true; Says?.Invoke(GuardLine.Follow); AskFor(true); }
                if (_asked) break;
                Go(GuardAct.Leads);
                break;
            case GuardAct.Leads:
                if (far > LagM)
                {
                    Face(player);
                    if (_wait == 0) Says?.Invoke(GuardLine.Wait);
                    if ((_wait += dt) > WaitsFor) Again();
                    break;
                }
                _wait = 0;
                // (at the pace of who follows)
                Walk(dt, LeadsAt * Mathf.Clamp((LagM - far) / 3, 0.3f, 1));
                // at the way's end, and still a reason: enough
                if (_leg >= _way.Count) Give();
                break;
            case GuardAct.Leaves:
                Walk(dt, LeavesAt);
                if (_leg >= _way.Count || _since > LeavesFor) Act = GuardAct.Gone;
                break;
        }
    }

    private void Go(GuardAct act) => (Act, _since, _wait) = (act, 0, 0);

    private void Tell(GuardReason now)
    {
        if (now != GuardReason.None) Why = now;
        Go(GuardAct.Tells);
        (_said, _follow, _asked) = (true, false, false);
        Says?.Invoke(GuardRules.LineOf(Why));
    }

    /// <summary>They walked off: after them once more, then no longer.</summary>
    private void Again()
    {
        if (++_told >= 2) { Give(); return; }
        _asked = false;
        Go(GuardAct.Comes);
        AskFor(false);
    }

    private void Give()
    {
        GaveUp = true;
        Says?.Invoke(GuardLine.GiveUp);
        Leave();
    }

    /// <summary>Back the way it came.</summary>
    private void Leave()
    {
        _asked = false;
        (_way, _leg) = ([At, .. Enumerable.Reverse(_trail)], 1);
        _trail.Clear();
        Go(GuardAct.Leaves);
    }

    private void AskFor(bool toTheStreet)
    {
        if (_asked) return;
        _asked = true;
        Ask?.Invoke(toTheStreet);
    }

    private void Face(Vector3 p)
    {
        if (new Vector2(p.X - At.X, p.Z - At.Z).LengthSquared() > 0.01f) Yaw = MathF.Atan2(p.X - At.X, p.Z - At.Z);
    }

    private void Walk(double dt, float speed)
    {
        float left = speed * (float)dt;
        while (left > 0 && _leg < _way.Count)
        {
            var to = _way[_leg] - At;
            float d = to.Length();
            if (d < 1e-3f) { _leg++; continue; }
            Face(_way[_leg]);
            Speed = speed;
            float s = Math.Min(left, d);
            At += to * (s / d);
            left -= s;
            if (s >= d) { _trail.Add(At); _leg++; }
        }
    }
}
