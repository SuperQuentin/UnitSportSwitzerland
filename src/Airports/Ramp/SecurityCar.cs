using System;
using Godot;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

public enum SecurityAct : byte { Home, Comes, Tells, Leads, Leaves }

/// <summary>What the car wants a way for.</summary>
public enum SecurityWay : byte { ToThem, Out, Home }

/// <summary>Whom it is out for, as they are now.</summary>
/// <param name="Reason">None: they do nothing wrong any more.</param>
public readonly record struct SecurityTarget(RampPose At, float Speed, DriveReason Reason);

/// <summary>
/// The security car and its driver (#3264), on whoever decides: it drives to somebody, tells them off, leads them out and drives home. Ways are asked for
/// (<see cref="Ask"/>) and given back later (<see cref="Take"/>): a new one begins further along the one it is on, so it never jumps.
/// </summary>
public sealed class SecurityCar(RampPose post)
{
    private const float Gains = 3f, Brakes = 3.2f, Lateral = 3f, Word = 32, Lags = 38, Lost = 130;
    /// <summary>It looks for somebody so long, and waits for one who does not come so often, s and times: the first time, and when they are known.</summary>
    private const double Seeks = 150, Between = 12;

    public RampPose Post => post;
    public RampPose Pose { get; private set; } = post;
    public float V { get; private set; }
    public float Bend { get; private set; }
    public float Rolled { get; private set; }
    public SecurityAct Act { get; private set; }
    /// <summary>They have been here before.</summary>
    public bool Known { get; private set; }
    /// <summary>It has said something; it went without having been heeded.</summary>
    public bool Spoke { get; private set; }
    public bool GaveUp { get; private set; }

    /// <summary>A way from a pose, for the purpose: answered by <see cref="Take"/>.</summary>
    public required Action<SecurityWay, RampPose> Ask { get; init; }
    public required Action<SecurityLine> Says { get; init; }

    private RampWay? _way;
    private float _s, _join = float.PositiveInfinity;
    private (SecurityWay For, bool On)? _asked;
    private RampWay? _next;
    private Vector2 _goal;
    private double _in, _waits, _toldAt;
    private int _asks, _missed, _back;
    private bool _follow, _heeded;
    /// <summary>It has said that this is the way out.</summary>
    private bool _shown;

    public bool Out => Act != SecurityAct.Home;

    /// <summary>Somebody drives where they may not.</summary>
    public void Send(bool known)
    {
        (Known, Spoke, GaveUp, _asks, _missed, _back, _follow, _heeded, _shown) = (known, false, false, 0, 0, 0, false, false, false);
        Enter(SecurityAct.Comes);
        // (on its way home it turns round where it is)
        Want(SecurityWay.ToThem);
    }

    private void Enter(SecurityAct act) => (Act, _in, _waits) = (act, 0, 0);

    private void Want(SecurityWay what)
    {
        if (_asked is { } a && a.For == what) return;
        _next = null;
        // it can still stop there if the answer is late
        float ahead = V < 0.3f || _way == null ? 0 : V * V / (2 * Brakes) + V * 0.8f + 3;
        _join = _way == null ? 0 : MathF.Min(_way.Length, _s + ahead);
        _asked = (what, true);
        Ask(what, _way == null ? Pose : _way.At(_join));
    }

    /// <summary>The answer; null: there is no way.</summary>
    public void Take(SecurityWay what, RampWay? way)
    {
        if (_asked is not { } a || a.For != what) return;
        _asked = null;
        if (way == null)
        {
            _join = float.PositiveInfinity;
            _missed++;
            if (what == SecurityWay.Home && _missed > 3)
            {
                // shut in: it is in its place again, as if it had been fetched
                (_way, _s, V, Bend, Pose) = (null, 0, 0, 0, post);
                Enter(SecurityAct.Home);
            }
            else if (what == SecurityWay.Out) { Say(Known ? SecurityLine.GiveUpAgain : SecurityLine.GiveUp); GiveUp(); }
            else if (what == SecurityWay.ToThem && _missed > 6) GiveUp();
            return;
        }
        _missed = 0;
        _next = way;
        if (what == SecurityWay.ToThem) _goal = way.End.At;
        if (what == SecurityWay.Out) _follow = true;
    }

    private void GiveUp()
    {
        GaveUp = !_heeded;
        GoHome();
    }

    private void GoHome()
    {
        Enter(SecurityAct.Leaves);
        _asked = null;
        Want(SecurityWay.Home);
    }

    private void Say(SecurityLine l) { Spoke = true; _shown |= l == SecurityLine.Out; Says(l); }

    /// <param name="them">Null: they are gone, or out of their vehicle.</param>
    /// <param name="held">Something is right before it, or an aircraft is about to pass.</param>
    public void Step(double dt, SecurityTarget? them, bool held)
    {
        if (Act == SecurityAct.Home) return;
        _in += dt;
        float off = them is { } t ? t.At.At.DistanceTo(Pose.At) : float.PositiveInfinity;
        if (Act is SecurityAct.Comes or SecurityAct.Tells or SecurityAct.Leads && (them == null || them.Value.Reason == DriveReason.None))
        {
            _heeded = true;
            if (Spoke && !_shown && them != null && off < 90) Say(Act == SecurityAct.Leads && Rest < 25 ? SecurityLine.Out : Known ? SecurityLine.ThanksAgain : SecurityLine.Thanks);
            GoHome();
        }
        switch (Act)
        {
            case SecurityAct.Comes:
                if (off < Word && them!.Value.Speed < 12)
                {
                    if (!_follow) Say(Known ? SecurityLine.Again : them.Value.Reason == DriveReason.Runway ? SecurityLine.Runway : SecurityLine.Apron);
                    _toldAt = 0;
                    Enter(SecurityAct.Tells);
                }
                else if (_in > Seeks) GiveUp();
                // they have gone on: after them
                else if (_asked == null && _next == null && (_way == null || Rest < 1 || them!.Value.At.At.DistanceTo(_goal) > MathF.Max(35, off * 0.25f)) && (_waits += dt) > 1) { _waits = 0; Want(SecurityWay.ToThem); }
                break;
            case SecurityAct.Tells:
                // a moment for what was said, then the way out
                if ((_toldAt += dt) > 4 && _asked == null) { Say(SecurityLine.Follow); Want(SecurityWay.Out); Enter(SecurityAct.Leads); }
                break;
            case SecurityAct.Leads:
                if (_asked != null || _next != null) { _waits = 0; break; }
                bool there = Rest < 1;
                if (off > Lost && _back < (Known ? 3 : 1)) { _back++; Enter(SecurityAct.Comes); Want(SecurityWay.ToThem); break; }
                // who stands right before it bars its way: that is no following either
                bool barred = held && V < 0.3f && off < 10;
                if (off < Lags && !there && !barred) { _waits = 0; break; }
                // it waits for them, and in the end it goes
                if ((_waits += dt) < Between) break;
                _waits = 0;
                if (++_asks > (Known ? 7 : 3)) { Say(Known ? SecurityLine.GiveUpAgain : SecurityLine.GiveUp); GiveUp(); break; }
                Say(there ? SecurityLine.Out : SecurityLine.Wait);
                break;
            case SecurityAct.Leaves:
                if (_asked == null && _next == null)
                {
                    if (_way != null && Rest < 0.1f && Pose.At.DistanceTo(post.At) < 1) { (_way, V, Bend, Pose) = (null, 0, 0, post); Enter(SecurityAct.Home); return; }
                    if ((_way == null || Rest < 0.1f) && (_waits += dt) > 2) { _waits = 0; Want(SecurityWay.Home); }
                }
                break;
        }
        Drive((float)dt, held || Act == SecurityAct.Tells || Act == SecurityAct.Leads && off > Lags, Act == SecurityAct.Leads ? 8.5f : Act == SecurityAct.Leaves ? 11 : float.PositiveInfinity);
    }

    private float Rest => _way == null ? 0 : _way.Length - _s;

    private void Drive(float dt, bool stops, float most)
    {
        if (_next != null && (_way == null || _s >= _join - 0.02f)) (_way, _s, _join, _next) = (_next, 0, float.PositiveInfinity, null);
        if (_way == null) { V = 0; return; }
        float end = MathF.Min(_way.Length, _join), rest = end - _s;
        // (a way that goes on is not braked for)
        float v = stops ? 0 : MathF.Min(MathF.Min(most, _way.Fastest), _next != null ? float.PositiveInfinity : MathF.Sqrt(2 * Brakes * 0.8f * MathF.Max(0, rest)) + 0.25f);
        for (float d = 0; d <= V * V / (2 * Brakes) + 4; d += 2)
        {
            float bend = MathF.Abs(_way.BendAt(MathF.Min(_way.Length, _s + d)));
            if (bend > 1e-4f) v = MathF.Min(v, MathF.Sqrt(Lateral / bend + 2 * Brakes * 0.7f * d));
        }
        V = Mathf.MoveToward(V, v, (v > V ? Gains : Brakes) * dt);
        float go = MathF.Min(V * dt, MathF.Max(0, rest));
        if (go < V * dt - 1e-4f && _next == null) V = 0;
        _s += go;
        Rolled += go;
        (Pose, Bend) = (_way.At(_s), _way.BendAt(_s));
    }
}
