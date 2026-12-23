using System;
using Godot;

namespace UnitSport.Bots;

/// <summary>
/// The phase 1 brain (#837): a target that strolls round where it was put, stopping now and then,
/// so a remote peer sees it walk, turn and stand, and a player has something alive to shoot. No
/// senses, no goals: <c>BrBrain</c> replaces it in phase 2.
/// </summary>
public sealed class WanderBrain : IBotBrain
{
    /// <summary>How far from home it strolls.</summary>
    public const float Range = 25f;
    private const float Arrived = 1.5f;

    /// <summary>Walking this long without covering <see cref="StuckMetres"/>: the goal is out of reach, pick another.</summary>
    private const double StuckSeconds = 3;
    private const float StuckMetres = 1f;

    private Vector3? _home;
    private Vector3? _goal;
    private double _restUntil;
    private Random? _rng;
    private Vector3 _progressFrom;
    private double _progressAt;

    /// <summary><c>--botsindoors</c> (checks): every new goal is a visit to the nearest building with a way in.</summary>
    public static readonly bool AlwaysVisit = Core.CmdArgs.Has("--botsindoors");
    /// <summary><c>--botssamedoor</c> (checks, with the above): a door visited is taken again, and only main doors, so a whole crowd goes in and out by one door (#2342).</summary>
    private static readonly bool SameDoor = Core.CmdArgs.Has("--botssamedoor");
    /// <summary>Otherwise one goal in this many, after a pause, is a visit (#1330); never in a test run, whose checks count on a stroll.</summary>
    private const int VisitOneIn = 6;
    private BotVisit? _visit;
    /// <summary>The same for an airport's terminal (#2579), when one is as near as a door may be.</summary>
    private BotTerminalVisit? _terminal;
    private double _strollUntil;
    private readonly System.Collections.Generic.HashSet<string> _triedDoors = new();

    public string Status => _terminal != null ? $"terminal visit: {_terminal.State}" : _visit != null ? $"visit: {_visit.State}" : _goal != null ? "strolling" : "standing";

    public double Think(Bot bot, double now)
    {
        var body = bot.Body;
        _rng ??= new Random(bot.N * 7349);
        _home ??= body.GlobalPosition;
        bot.Intent = BotIntent.Stand;
        if (body.Eliminated || body.KnockedOut) return 0.5;
        // a UFO sighting (#863): look up and wave, or run out from under a beam
        if (BotUfo.React(bot, now)) return 0.25;
        // a player's birthday near (#1423): walk up and wish them a happy birthday
        if (BotBirthday.React(bot, now)) return 0.25;
        // a building's inside (#1330): through a door, to a room, back out; strolling on from where it comes out
        if (_visit?.DoorGone(bot) == true) _visit = null;
        if (_visit != null || _terminal != null)
        {
            if (!(_terminal?.Think(bot, now, body.Space) ?? _visit!.Think(bot, now, body.Space))) return 0.2;
            if (SameDoor && _visit?.Door is { } again) _triedDoors.Remove(again);
            (_visit, _terminal) = (null, null);
            _goal = null;
            _home = body.GlobalPosition;
            // a stroll before anything else: straight back in (seen) reads as a body caught in the door
            _restUntil = now + 4;
            _strollUntil = now + (SameDoor ? 5 : 20);
            return 0.5;
        }
        if (now < _restUntil) return 0.5;

        // pressed against a wall or a house: a new goal, from where it stands
        if (_goal != null && now - _progressAt > StuckSeconds)
        {
            if (Flat(body.GlobalPosition - _progressFrom).Length() < StuckMetres) _goal = null;
            _progressFrom = body.GlobalPosition;
            _progressAt = now;
        }
        if (_goal is not { } goal || Flat(goal - body.GlobalPosition).Length() < Arrived)
        {
            if (_goal != null && _rng.NextDouble() < 0.5)
            {
                _goal = null;
                _restUntil = now + 2 + _rng.NextDouble() * 4;   // a pause, looking round
                return 0.5;
            }
            if (Interiors.InteriorManager.Instance != null && now >= _strollUntil && (AlwaysVisit || !Core.GameSettings.TestRun && _rng.Next(VisitOneIn) == 0))
            {
                if (!SameDoor && BotTerminalVisit.Near(bot)) _terminal = new BotTerminalVisit(_rng);
                else _visit = new BotVisit(_rng, _triedDoors) { MainDoors = SameDoor };
                _goal = null;
                return 0.2;
            }
            double a = _rng.NextDouble() * Math.Tau, r = Range * Math.Sqrt(_rng.NextDouble());
            _goal = goal = _home.Value + new Vector3((float)(Math.Cos(a) * r), 0, (float)(Math.Sin(a) * r));
            _progressFrom = body.GlobalPosition;
            _progressAt = now;
        }
        var to = Flat(goal - body.GlobalPosition);
        bot.Intent.Wish = to.LengthSquared() > 0.01f ? to.Normalized() : Vector3.Zero;
        return 0.2;
    }

    private static Vector3 Flat(Vector3 v) => new(v.X, 0, v.Z);
}
