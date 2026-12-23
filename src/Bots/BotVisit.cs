using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Interiors;
using UnitSport.Player;

namespace UnitSport.Bots;

/// <summary>
/// A bot's visit to a building (#1330), a skill any brain may run: the nearest street door with a way in, through it
/// (the server opens it and builds the interior's collision in the bot's region, <see cref="InteriorManager.BotWantIn"/>),
/// to a room as far in as the ground floor goes (<see cref="InteriorNav"/>, rooms and doorways as a graph), a pause
/// there, and back out by the same door. Everything on the bot's own seams: <see cref="BotSkills.MoveTo"/> for the
/// walking, the door's map for the crossing (<see cref="InteriorManager.BotPass"/>). A locked door (#1766), a plan that
/// will not come, or a walk that makes no headway gives up: <see cref="Think"/> answers done, outside again if it can.
/// </summary>
public sealed class BotVisit
{
    private enum Phase { Find, ToDoor, In, Walk, Linger, Back, Out, Done }

    /// <summary>How far the doors are looked for.</summary>
    public const float FindRadius = 150f;
    /// <summary>Any one phase taking longer than this gives the visit up.</summary>
    private const double PhaseSeconds = 45;

    /// <summary>How often the last resort let a hopelessly stuck bot out of a building (checks).</summary>
    public static int Rescues { get; private set; }

    private static readonly Dictionary<long, int> RescuesBy = new();

    /// <summary>How often the last resort let the bot <paramref name="id"/> out (checks: <see cref="Rescues"/> counts every bot's, and a crowd's others are let out meanwhile).</summary>
    public static int RescuesOf(long id) => RescuesBy.GetValueOrDefault(id);

    private Phase _phase;
    private double _phaseAt = double.NaN;
    private string? _door;
    private Vector3 _doorAt;
    private readonly List<Vector3> _route = new();
    private int _leg;
    private double _lingerUntil;
    private float _toDoorMetres, _routeMetres;
    private Vector3 _lastWish;
    private bool _routed;
    private float _best = float.MaxValue;
    private double _bestAt;
    /// <summary>Times it made no headway since the last leg reached; every fourth it steps aside a moment, and a walk in is given up at the twelfth (#2342).</summary>
    private int _noHeadway;
    private const int StepAside = 4, GiveUpWalk = 12, GiveUpBack = 6;
    /// <summary>How far above or below a point of its way a body may stand and have reached it, m: a stair's steps, never a floor.</summary>
    private const float LegHeight = 1f;
    private double _asideUntil;
    private Vector3 _aside;
    /// <summary>It keeps to the right of a doorway wide enough, so the ones going in and the ones coming out pass.</summary>
    private static float Lane(DoorLink link) => Mathf.Clamp(link.HalfPass - 0.35f, 0f, 0.45f);
    /// <summary>On the way to a door, nearer than this it passes through other bodies (<see cref="FootPlayer.PassingDoor"/>), m.</summary>
    private const float PassReach = 5f;

    /// <summary>How far before the door it turns in, m: past the foot of its steps.</summary>
    private float Front(InteriorManager im) => Math.Max(1.2f, im.BotDoorStoop(_door!) + 0.7f);

    private static float Flat(Vector3 v) => new Vector2(v.X, v.Z).Length();

    /// <summary>Where it stands and the leg are in the plan, and what rays at four heights towards the leg meet (a stuck walk's log).</summary>
    private string Diagnose(Bot bot, InteriorManager im, PhysicsDirectSpaceState3D space, Vector3 leg)
    {
        var body = bot.Body;
        var pos = body.GlobalPosition;
        var sb = new System.Text.StringBuilder();
        if (im.BotInterior(body) is var (_, placement))
        {
            var a = placement.AffineInverse() * pos;
            var b = placement.AffineInverse() * leg;
            sb.Append($"at plan ({a.X:F2}, {a.Y:F2}, {a.Z:F2}), leg ({b.X:F2}, {b.Y:F2}, {b.Z:F2})");
            foreach (float h in new[] { 0.1f, 0.3f, 0.6f, 1.2f })
            {
                var from = pos + Vector3.Up * h;
                var to = leg with { Y = from.Y };
                var hit = BotRays.Cast(space, from, to, body.GetRid());
                if (hit.Count == 0) { sb.Append($"; {h:F1} m clear"); continue; }
                var at = placement.AffineInverse() * hit["position"].AsVector3();
                var n = placement.Basis.Inverse() * hit["normal"].AsVector3();
                sb.Append($"; {h:F1} m hits at {from.DistanceTo(hit["position"].AsVector3()):F2} m, plan ({at.X:F2}, {at.Y:F2}, {at.Z:F2}) normal ({n.X:F1}, {n.Y:F1}, {n.Z:F1})");
            }
        }
        sb.Append($"; v {body.Velocity.Length():F2}, floor {body.IsOnFloor()}, wish {_lastWish}");
        if (body.Sitting || body.DanceId != 0) sb.Append($", sitting {body.Sitting} dance {body.DanceId}");
        var frame = im.BotInterior(body)?.Placement ?? Transform3D.Identity;
        for (int i = 0; i < body.GetSlideCollisionCount(); i++)
        {
            var c = body.GetSlideCollision(i);
            var at = frame.AffineInverse() * c.GetPosition();
            var n = frame.Basis.Inverse() * c.GetNormal();
            sb.Append($"; touches {(c.GetCollider() as Node)?.Name} at ({at.X:F2}, {at.Y:F2}, {at.Z:F2}) normal ({n.X:F2}, {n.Y:F2}, {n.Z:F2})");
        }
        // which way it could go at all: a tenth of a metre each way in the plan's frame
        sb.Append("; free");
        for (int i = 0; i < 8; i++)
        {
            var way = new Vector3(Mathf.Cos(i * Mathf.Pi / 4), 0, Mathf.Sin(i * Mathf.Pi / 4));
            var hit = body.MoveAndCollide(frame.Basis * way * 0.1f, testOnly: true);
            sb.Append(FormattableString.Invariant($" ({way.X:F1},{way.Z:F1}) {(hit == null ? 0.1f : hit.GetTravel().Length()):F3}{(hit == null ? "" : $" {(hit.GetCollider() as Node)?.Name}")}"));
        }
        return sb.ToString();
    }
    private readonly Random _rng;
    private readonly HashSet<string> _tried;

    /// <summary>A visit; <paramref name="tried"/> are doors not to try again (shared across a bot's visits).</summary>
    public BotVisit(Random rng, HashSet<string> tried)
    {
        _rng = rng;
        _tried = tried;
    }

    /// <summary>
    /// An errand to a given place (the convention's bots, #2342): <paramref name="pick"/> chooses the door (its key, the sill in the bot's frame and the way out),
    /// <see cref="Goal"/> says where inside, and the bot stays there (<see cref="Hold"/>) until <see cref="Leave"/>.
    /// </summary>
    public BotVisit(Random rng, HashSet<string> tried, Func<InteriorManager, FootPlayer, (string Door, Vector3 At, Vector3 Out)?> pick)
        : this(rng, tried)
    {
        _pick = pick;
        Hold = true;
    }

    private readonly Func<InteriorManager, FootPlayer, (string Door, Vector3 At, Vector3 Out)?>? _pick;

    /// <summary>Where inside it walks: a floor and a point of the plan's frame, from the plan once it is known; null = a room as far in as the doorways go.</summary>
    public Func<InteriorLayout, (int Floor, float X, float Z)?>? Goal { get; set; }

    /// <summary>Only a building's main door (checks: a side door can have a wall or furniture right behind its sill, where no player gets in).</summary>
    public bool MainDoors { get; init; }

    /// <summary>Stay at the goal (never the timed linger) until <see cref="Leave"/>.</summary>
    public bool Hold { get; set; }

    /// <summary>Standing at its goal inside, ready for the next thing.</summary>
    public bool Arrived => _phase == Phase.Linger;

    /// <summary>It has been through the door.</summary>
    public bool Entered { get; private set; }

    /// <summary>The visit is over (back outside, or given up).</summary>
    public bool Finished => _phase == Phase.Done;

    /// <summary>The phase's name (logs).</summary>
    public string PhaseName => _phase.ToString();

    /// <summary>Inside or on its way in: the visit still holds the interior.</summary>
    public bool Active => _phase != Phase.Done;

    /// <summary>A new place in the same building: walks there from where it stands.</summary>
    public void Retarget(Func<InteriorLayout, (int Floor, float X, float Z)?> goal, double now)
    {
        Goal = goal;
        Hold = true;
        // also while it still walks to the old one: it went on there and counted as arrived (a drink ordered from the lobby, #2342)
        if (_phase is Phase.Linger or Phase.Walk) Go(Phase.Walk, now);
    }

    /// <summary>Done here: walks back to the door and out.</summary>
    public void Leave(double now)
    {
        Hold = false;
        switch (_phase)
        {
            case Phase.Linger: _lingerUntil = 0; break;
            case Phase.Walk: Go(Phase.Back, now); break;
            case Phase.Find or Phase.ToDoor: _phase = Phase.Done; break;   // never in: nothing to undo
        }
    }

    /// <summary>The door it went in by, once it has one.</summary>
    public string? Door => _door;

    /// <summary>
    /// Whether an airport's terminal has come to stand where its door was (#2579): the data's building there is gone, its
    /// door will never open, and the visit is over.
    /// </summary>
    public bool DoorGone(Bot bot) => _door != null && !bot.Body.Indoors
        && Airports.Terminal.AirportTerminals.For(bot.Body.Origin)?.At(_doorAt, 5f) != null;

    /// <summary>What it is doing, for logs.</summary>
    public string State => _phase.ToString();

    /// <summary>
    /// One thought. True once the visit is over (back outside, or given up); the intent is then left standing.
    /// </summary>
    public bool Think(Bot bot, double now, PhysicsDirectSpaceState3D space)
    {
        bool over = Step(bot, now, space);
        bot.Body.PassingDoor = !over && (_phase is Phase.In or Phase.Walk or Phase.Back or Phase.Out
            || _phase == Phase.ToDoor && Flat(_doorAt - bot.Body.GlobalPosition) < PassReach);
        return over;
    }

    private bool Step(Bot bot, double now, PhysicsDirectSpaceState3D space)
    {
        var body = bot.Body;
        var im = InteriorManager.Instance;
        bot.Intent = BotIntent.Stand;
        if (im == null || _phase == Phase.Done) return true;
        if (double.IsNaN(_phaseAt)) _phaseAt = now;
        // over a sill, or let out: it walks by itself (InteriorManager.StepBot), the mind only looks where it goes
        if (im.BotStepping(body, out var stride)) { bot.Intent.Wish = stride; _phaseAt = _bestAt = now; return false; }
        // the walk to the door gets time for its length too (walking pace, round gardens and fences), and so does the one inside:
        // from the hostel's door to its canteen is more than 45 s, and the bots were called back three points short of it (#2342)
        double allowed = PhaseSeconds + (_phase == Phase.ToDoor ? _toDoorMetres / (Hold ? 0.6 : 1.2) : _phase is Phase.Walk or Phase.Back ? _routeMetres / 0.6 : 0);
        if (now - _phaseAt > allowed && _phase != Phase.Linger)
        {
            string where = im.BotInterior(body) is var (gl, gp) ? $"plan ({PlanPoint(gp, body.GlobalPosition).X:F1}, {PlanPoint(gp, body.GlobalPosition).Y:F1}) room {InteriorNav.RoomAt(gl.GroundFloor, PlanPoint(gp, body.GlobalPosition))}" : "outside";
            if (!body.Indoors && _door != null && im.BotDoor(body, _door) is { } front)
            {
                // before the door: where it stands in the door's frame (the street at +Z), and the first thing between it and the sill
                var at = front.Outside.AffineInverse() * body.GlobalPosition;
                var from = body.GlobalPosition + Vector3.Up * 0.45f;
                var hit = BotRays.Cast(space, from, (front.Outside * new Vector3(0, 0, 0.05f)) with { Y = from.Y }, body.GetRid());
                where += FormattableString.Invariant($" at ({at.X:F2}, {at.Y:F2}, {at.Z:F2}) of the door, half pass {front.HalfPass:F2}, ")
                    + (hit.Count == 0 ? "the way clear" : FormattableString.Invariant($"blocked at {from.DistanceTo(hit["position"].AsVector3()):F2} m by {(hit["collider"].AsGodotObject() as Node)?.GetPath()}"));
            }
            string leg = _leg < _route.Count ? $"leg {_leg}/{_route.Count} {body.GlobalPosition.DistanceTo(_route[_leg]):F1} m off" : $"{_route.Count} legs";
            if (_leg < _route.Count)
            {
                // what stands between it and the leg: the first thing a knee-high ray meets
                var from = body.GlobalPosition + Vector3.Up * 0.45f;
                var to = _route[_leg] with { Y = from.Y };
                var hit = BotRays.Cast(space, from, to, body.GetRid());
                leg += hit.Count == 0 ? ", the way clear" : $", blocked at {from.DistanceTo(hit["position"].AsVector3()):F1} m by {(hit["collider"].AsGodotObject() as Node)?.Name}";
                leg += $", body y {body.GlobalPosition.Y:F2} leg y {_route[_leg].Y:F2}, nav stuck {bot.Nav.Stuck} following {bot.Nav.Following}, last wish {_lastWish}";
                // caught in something: a body-sized capsule at its place, and what it overlaps
                var q = new PhysicsShapeQueryParameters3D
                {
                    Shape = new CapsuleShape3D { Radius = 0.3f, Height = 1.7f },
                    Transform = new Transform3D(Basis.Identity, body.GlobalPosition + Vector3.Up * 0.9f),
                    Exclude = [body.GetRid()],
                };
                var over = space.IntersectShape(q, 4);
                leg += over.Count == 0 ? ", overlapping nothing" : $", overlapping {over.Count} ({string.Join(", ", System.Linq.Enumerable.Select(over, o => (o["collider"].AsGodotObject() as Node)?.Name.ToString() ?? "?"))})";
            }
            GD.Print($"[bots] {body.Name} \"{bot.Profile.Name}\" gives up its visit in {_phase} ({_door}): {where}, {leg}, wish {bot.Intent.Wish}, v {body.Velocity.Length():F1}");
            if (_door != null) _tried.Add(_door);
            // inside, the way out is still the point: a last go at the door, then done
            if (body.Indoors) { if (_phase is Phase.Back or Phase.Out) LetOut(bot, im, now); else Go(Phase.Back, now); return false; }
            return true;
        }
        switch (_phase)
        {
            case Phase.Find when _pick != null:
            {
                if (_pick(im, body) is not { } chosen)
                {
                    if (now - _phaseAt <= 8) return false;   // the tiles' doors are worked out in the background
                    GD.Print($"[bots] {body.Name} \"{bot.Profile.Name}\" finds no door for its errand");
                    Go(Phase.Done, now);
                    return true;
                }
                (_door, _doorAt) = (chosen.Door, chosen.At + chosen.Out * Math.Max(1.5f, im.BotDoorStoop(chosen.Door) + 0.7f));
                _toDoorMetres = Flat(chosen.At - body.GlobalPosition);
                Go(Phase.ToDoor, now);
                return false;
            }
            case Phase.Find:
            {
                // a shop or a venue (the region's map names them, #2239) before anyone's house: the nearest of those when any is
                // in reach, else the nearest door
                (string Door, Vector3 At, Vector3 Out, bool Public)? best = null;
                float bestD = float.MaxValue;
                foreach (var d in im.BotDoorsNear(body, FindRadius))
                {
                    if (_tried.Contains(d.Door) || MainDoors && DoorKey.TryParse(d.Door, out var key) && key.Slot != 0) continue;
                    float dist = body.GlobalPosition.DistanceTo(d.At);
                    bool better = best is not { } cur ? true : d.Public != cur.Public ? d.Public : dist < bestD;
                    if (better) (best, bestD) = (d, dist);
                }
                // the tiles' doors are worked out in the background: ask again in a while, then give up
                if (best is not { } b)
                {
                    if (now - _phaseAt <= 6) return false;
                    GD.Print($"[bots] {body.Name} \"{bot.Profile.Name}\" finds no door to visit within {FindRadius:F0} m");
                    return true;
                }
                (_door, _doorAt) = (b.Door, b.At + b.Out * Math.Max(1.5f, im.BotDoorStoop(b.Door) + 0.7f));
                if (b.Public) GD.Print($"[bots] {body.Name} \"{bot.Profile.Name}\" heads for a shop or venue ({b.Door}, {bestD:F0} m)");
                _toDoorMetres = bestD;
                Go(Phase.ToDoor, now);
                return false;
            }
            case Phase.ToDoor:
            {
                var state = im.BotWantIn(body, _door!);
                if (state == BotDoorState.Locked)
                {
                    _tried.Add(_door!);
                    Go(Phase.Find, now);
                    return false;
                }
                // ready: the doorstep from the door's own frame (on the facade, the street at +Z)
                var step = state == BotDoorState.Ready && im.BotDoor(body, _door!) is { } link ? link.Outside * new Vector3(Lane(link), 0, Front(im)) : _doorAt;
                if (BotSkills.MoveTo(bot, step, run: false, 0.9f, space, now) && state == BotDoorState.Ready) Go(Phase.In, now);
                return false;
            }
            case Phase.In:
            {
                im.BotWantIn(body, _door!);
                if (body.Indoors)
                {
                    Entered = true;
                    Go(Phase.Walk, now);
                    return false;
                }
                if (im.BotPass(body, _door!)) return false;
                // the last metre straight at the sill: MoveTo would take the facade beside the doorway for a wall and follow it
                if (im.BotDoor(body, _door!) is { } link)
                {
                    // beside the doorway, or beside its steps: out along the wall's normal first, then before it, then in. Straight at the
                    // sill from there it pressed against the steps' end till the visit ran out (#2342)
                    var at = link.Outside.AffineInverse() * body.GlobalPosition;
                    float front = Front(im), aside = link.HalfPass + 0.6f;
                    bool before = Math.Abs(at.X) < link.HalfPass - 0.05f;
                    Straight(bot, link.Outside * (before ? new Vector3(Lane(link), 0, -0.3f)
                        : at.Z < front - 0.25f ? new Vector3(Math.Sign(at.X) * Math.Max(Math.Abs(at.X), aside), 0, front)
                        : new Vector3(Lane(link), 0, front)));
                }
                return false;
            }
            case Phase.Walk:
            case Phase.Back:
            {
                // over the sill without meaning to (shoved, or stepping aside): out it is, never down the void beyond it
                if (body.Indoors && im.BotDoor(body, _door!) is { } sill)
                {
                    float off = (sill.Inside.AffineInverse() * body.GlobalPosition).Z;
                    if (_phase == Phase.Back && off > -4f || off > -0.05f) im.BotWantIn(body, _door!);   // open before it is there
                    if (off > -0.05f && im.BotPass(body, _door!)) { Go(Phase.Out, now); return false; }
                }
                if (now < _asideUntil) { bot.Intent.Wish = _aside; return false; }
                // the way from the walkable surface (stairs, holes and furniture in it): a map takes a sync or two to know
                // the interior after it was placed, so it is asked again for a few seconds
                if (!_routed)
                {
                    _leg = 0;
                    _routed = _phase == Phase.Walk ? PlanRoute(bot, im) : RouteBack(bot, im);
                    if (!_routed && now - _phaseAt < 5) return false;
                    _routed = true;
                    // the phase's first way: one asked again from further on is shorter, and the time already spent counts
                    float metres = 0;
                    for (int i = 0; i < _route.Count; i++) metres += (_route[i] - (i == 0 ? body.GlobalPosition : _route[i - 1])).Length();
                    _routeMetres = Math.Max(_routeMetres, metres);
                    if (_route.Count == 0)
                    {
                        if (_phase == Phase.Walk) { _lingerUntil = Hold ? double.MaxValue : now + 3; Go(Phase.Linger, now); }
                        else Go(Phase.Out, now);
                        return false;
                    }
                }
                if (_leg >= _route.Count)
                {
                    if (_phase == Phase.Walk)
                    {
                        _lingerUntil = Hold ? double.MaxValue : now + 4 + _rng.NextDouble() * 6;
                        Go(Phase.Linger, now);
                    }
                    else Go(Phase.Out, now);
                    return false;
                }
                // along the surface's points, straight: the path keeps clear of walls and furniture by construction, and
                // MoveTo's 2.2 m wall ray met a wall before nearly every corner and followed it off the path. No headway in
                // 2 s: the way asked again from where it stands. A point is reached at its own height: a way asked from a ledge off the surface starts at the
                // surface's point under it, and taking that as reached at once set the count of tries back each time, so the last resort never came (#2342)
                var pos = body.GlobalPosition;
                if (Flat(_route[_leg] - pos) < 0.35f && Mathf.Abs(_route[_leg].Y - pos.Y) < LegHeight) { _leg++; _noHeadway = 0; _bestAt = now; _best = float.MaxValue; return false; }
                float d = Flat(_route[_leg] - pos);
                if (d < _best - 0.2f) (_best, _bestAt) = (d, now);
                else if (now - _bestAt > 2)
                {
                    GD.Print($"[bots] {body.Name} \"{bot.Profile.Name}\" no headway to leg {_leg}/{_route.Count} ({d:F1} m): the way again; {Diagnose(bot, im, space, _route[_leg])}");
                    (_routed, _best, _bestAt) = (false, float.MaxValue, now);
                    _noHeadway++;
                    if (_noHeadway >= GiveUpWalk && _phase == Phase.Walk) { Go(Phase.Back, now); return false; }
                    if (_noHeadway >= GiveUpBack && _phase == Phase.Back) { LetOut(bot, im, now); return false; }
                    if (_noHeadway % StepAside == 0)
                    {
                        // not for ever at the same thing: a few seconds to one side, then the way from there
                        _aside = ((_route[_leg] - pos) with { Y = 0 }).Normalized().Cross(Vector3.Up) * (_rng.Next(2) == 0 ? 1 : -1);
                        _asideUntil = _bestAt = now + 1 + _rng.NextDouble() * 2;
                    }
                    return false;
                }
                // a shut door on the way (#2342): opened, and waited for a step before it, which is no lack of headway
                if (im.BotRoomDoor(body, _route, _leg)) { bot.Intent.Wish = Vector3.Zero; _bestAt = now; return false; }
                Straight(bot, _route[_leg]);
                _lastWish = bot.Intent.Wish;
                return false;
            }
            case Phase.Linger:
                if (now < _lingerUntil) return false;
                Go(Phase.Back, now);
                return false;
            case Phase.Out:
            {
                // a building visited is not visited again at once: the next visit is another door
                if (!body.Indoors) { _tried.Add(_door!); Go(Phase.Done, now); return true; }
                im.BotWantIn(body, _door!);   // the door open, the interior kept, until it is out
                // a leaf still swinging is waited for, a step before it
                if (im.BotPass(body, _door!) || !im.BotDoorWide(body, _door!)) return false;
                if (im.BotDoor(body, _door!) is { } link) Straight(bot, link.Inside * new Vector3(-Lane(link), 0, 0.3f));
                return false;
            }
            default:
                return true;
        }
    }

    /// <summary>
    /// The last resort of a bot that cannot get back to the door (#2342: a dozen stood in a corner of the hostel for hours, each giving up its way back and starting it
    /// again): walked out along the walkable surface whatever holds it, at walking pace, so nobody sees it jump. Off that surface altogether, it is put at the door
    /// once no human can see it there or here.
    /// </summary>
    private void LetOut(Bot bot, InteriorManager im, double now)
    {
        var body = bot.Body;
        Go(Phase.Back, now);
        if (im.BotDoor(body, _door!) is not { } link) return;
        string how;
        if (im.BotGlideOut(body, _door!)) how = "walked out through it";
        else if (BotDirector.Instance?.Unseen(bot, link.Inside * new Vector3(0, 0, -0.8f), _door!) == true) { im.BotPutAtDoor(body, _door!); how = "put at the door, unseen"; }
        else return;
        Rescues++;
        RescuesBy[bot.Id] = RescuesOf(bot.Id) + 1;
        GD.Print($"[bots] {body.Name} \"{bot.Profile.Name}\" cannot get back to {_door}: {how}");
    }

    /// <summary>A plain wish at a point, flat: the step through a doorway, where any wall in the way is the doorway's own jamb.</summary>
    private static void Straight(Bot bot, Vector3 target)
    {
        var to = target - bot.Body.GlobalPosition;
        to.Y = 0;
        bot.Intent.Wish = to.LengthSquared() > 0.0001f ? to.Normalized() : Vector3.Zero;
        bot.Intent.Run = false;
    }

    private void Go(Phase phase, double now)
    {
        _phase = phase;
        _phaseAt = now;
        (_noHeadway, _asideUntil, _best, _bestAt) = (0, 0, float.MaxValue, now);
        _leg = 0;
        (_routed, _routeMetres) = (false, 0);
        _route.Clear();
    }

    /// <summary>
    /// To the middle of a room as far in as the doorways go (<see cref="InteriorNav.Reachable"/>, the far end first), over
    /// the interior's walkable surface (<see cref="InteriorManager.BotPath"/>): the first room it reaches. False while the
    /// surface is not on the map yet.
    /// </summary>
    private bool PlanRoute(Bot bot, InteriorManager im)
    {
        _route.Clear();
        if (im.BotInterior(bot.Body) is not var (layout, placement)) return false;
        var floor = layout.GroundFloor;
        float y = layout.FloorY(Math.Min(layout.Below, layout.Floors.Count - 1));
        var pos = bot.Body.GlobalPosition;
        if (Goal?.Invoke(layout) is { } g)
        {
            // an errand's own place: over the surface to it (the nearest walkable point if furniture stands on it)
            var target = placement * new Vector3(g.X, layout.FloorY(g.Floor), g.Z);
            var way = im.BotPath(bot.Body, pos, target);
            if (way.Length == 0) return false;
            Take(way);
            return true;
        }
        int start = InteriorNav.RoomAt(floor, PlanPoint(placement, pos));
        var rooms = start < 0 ? new List<int>() : InteriorNav.Reachable(floor, start);
        rooms.Reverse();
        // now and then one on the way, not always the very far end
        if (rooms.Count > 1 && _rng.Next(3) == 0) (rooms[0], rooms[1]) = (rooms[1], rooms[0]);
        foreach (int room in rooms)
        {
            var mid = InteriorNav.Middle(floor.Rooms[room]);
            var goal = placement * new Vector3(mid.X, y, mid.Y);
            var path = im.BotPath(bot.Body, pos, goal);
            if (path.Length == 0) return false;   // not on the map yet: asked again
            if (path[^1].DistanceTo(goal) > 1.2f) continue;   // a room the surface does not reach (behind furniture, up a stair)
            Take(path);
            GD.Print($"[bots] visit route in {layout.Key}: room {start} -> room {room} ({floor.Rooms[room].Type}), {_route.Count} points");
            return true;
        }
        return true;
    }

    /// <summary>From wherever it is inside (a cellar it fell into included) back to a step inside the door it came in by.</summary>
    private bool RouteBack(Bot bot, InteriorManager im)
    {
        _route.Clear();
        if (im.BotDoor(bot.Body, _door!) is not { } link) return false;
        var step = link.Inside * new Vector3(0, 0, -0.8f);
        var path = im.BotPath(bot.Body, bot.Body.GlobalPosition, step);
        if (path.Length == 0) return false;
        Take(path);
        _route.Add(step);
        return true;
    }

    /// <summary>A path's points as legs: the start (where it stands) left out, points closer than 0.4 m merged.</summary>
    private void Take(Vector3[] path)
    {
        for (int i = 1; i < path.Length; i++)
            if (_route.Count == 0 || _route[^1].DistanceTo(path[i]) > 0.4f || i == path.Length - 1) _route.Add(path[i]);
    }

    private static Vector2 PlanPoint(Transform3D placement, Vector3 world)
    {
        var local = placement.AffineInverse() * world;
        return new Vector2(local.X, local.Z);
    }
}
