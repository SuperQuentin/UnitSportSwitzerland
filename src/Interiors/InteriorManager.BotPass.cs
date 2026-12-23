using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Bots;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Interiors;

/// <summary>
/// A bot's steps no collision has a say in (#2342): over the sill of an open door, and, as a last resort, along its way out of a building it is stuck in. The facade has
/// no hole (a player gets an exception from it, <see cref="BeforeMove"/>, which only the player's own peer can do), so a bot near the sill used to be put on the other side:
/// up to 1.4 m in one frame, through a leaf still shut. Now it walks: every physics step its own <c>MoveAndSlide</c> is replaced by a step of walking
/// pace (<see cref="StepBot"/>), and at the sill it changes sides by the door's exact map, as a player does. The two frames of a door are the same hole, so along it
/// nothing jumps, for whoever looks from either side.
/// </summary>
public partial class InteriorManager
{
    /// <summary>How far past the sill a pass ends, m: clear of the wall on that side.</summary>
    private const float PassEnd = 0.5f;

    /// <summary>A pass or a glide that gets no steps (the body sits, is down, was moved away) is dropped after this, s.</summary>
    private const double StepPatience = 1;

    private sealed class BotStep
    {
        public required string Plan;
        /// <summary>The way out of a stuck bot, in the plan's frame; null for a door.</summary>
        public List<Vector3>? Way;
        public int Leg;
        public string Door = "";
        public bool Inward;
        public DoorLink? Link;
        public Transform3D At;
        public double SteppedAt;
        public Vector3 Wish;
    }

    private readonly Dictionary<FootPlayer, BotStep> _botSteps = new();
    /// <summary>Server: when each open door was opened (<see cref="BotDirector.Clock"/>): its leaf takes a moment to swing.</summary>
    private readonly Dictionary<string, double> _openedAt = new();

    /// <summary>Server: whether a door has stood open long enough for its leaf to be out of the way on every screen.</summary>
    public bool BotDoorWide(FootPlayer bot, string door) =>
        _doors.ContainsKey(door) && BotDoor(bot, door) is { } link && BotDirector.Clock - _openedAt.GetValueOrDefault(door) >= link.SwingSeconds;

    /// <summary>Server: whether a bot is being walked over a sill or out of where it was stuck, and which way (its wish meanwhile, so it faces and strides there).</summary>
    public bool BotStepping(FootPlayer bot, out Vector3 wish)
    {
        wish = Vector3.Zero;
        if (!_botSteps.TryGetValue(bot, out var s)) return false;
        if (BotDirector.Clock - s.SteppedAt > StepPatience) { _botSteps.Remove(bot); return false; }
        wish = s.Wish;
        return true;
    }

    /// <summary>
    /// Server: starts a bot through <paramref name="door"/> if it stands before the sill, in or out, and the door is wide open (<see cref="BotDoorWide"/>). True once it is on its
    /// way: <see cref="BotStepping"/> until it stands on the other side.
    /// </summary>
    public bool BotPass(FootPlayer bot, string door)
    {
        if (_botSteps.ContainsKey(bot)) return true;
        if (Origin == null || !_planKeys.TryGetValue(door, out var plan) || !_cache.TryGetValue(plan, out var layout) || !BotDoorWide(bot, door)) return false;
        bool inward = !bot.Indoors;
        if (!inward && bot.InteriorKey != plan) return false;
        if (inward && !Keep(bot, layout)) return false;
        if (BotDoor(bot, door) is not { } link) return false;
        var local = (inward ? link.Outside : link.Inside).AffineInverse() * bot.GlobalPosition;
        float half = inward ? link.HalfPass : link.InsideWidth / 2;
        // both frames' Z points out of the building: outside a bot stands at +Z (the street), inside at −Z (the room)
        float z = inward ? local.Z : -local.Z;
        // out, also one shoved past the sill: beyond it is only the void
        if (z < (inward ? -0.3f : -1f) || z > BotCrossReach || Mathf.Abs(local.X) > Mathf.Max(half, 0.2f) || Mathf.Abs(local.Y) > 1.2f) return false;
        _botSteps[bot] = new BotStep
        {
            Plan = plan, Door = door, Inward = inward, Link = link, At = PlacementFor(layout, OriginOf(bot)), SteppedAt = BotDirector.Clock,
            Wish = (inward ? link.Outside : link.Inside).Basis.Z * (inward ? -1 : 1),
        };
        return true;
    }

    /// <summary>
    /// Server, the last resort of a bot stuck inside (#2342): walks it along the walkable surface to just inside <paramref name="door"/>, whatever is in its way. At walking
    /// pace, so nobody sees it jump. False when the surface does not lead there from within <paramref name="reach"/> of where it is.
    /// </summary>
    public bool BotGlideOut(FootPlayer bot, string door, float reach = 2.5f)
    {
        if (BotInterior(bot) is not var (layout, placement) || BotDoor(bot, door) is not { } link) return false;
        var step = link.Inside * new Vector3(0, 0, -0.8f);
        var way = BotPath(bot, bot.GlobalPosition, step);
        if (way.Length == 0 || way[0].DistanceTo(bot.GlobalPosition) > reach || way[^1].DistanceTo(step) > 1.2f) return false;
        var back = placement.AffineInverse();
        _botSteps[bot] = new BotStep { Plan = layout.Key, Way = [.. way.Select(p => back * p), back * step], At = placement, SteppedAt = BotDirector.Clock };
        return true;
    }

    /// <summary>Server, when not even <see cref="BotGlideOut"/> finds a way: puts a bot just inside <paramref name="door"/>. For one nobody sees, there or here.</summary>
    public void BotPutAtDoor(FootPlayer bot, string door)
    {
        if (BotDoor(bot, door) is not { } link) return;
        bot.GlobalPosition = link.Inside * new Vector3(0, 0.05f, -0.8f);
        bot.Velocity = Vector3.Zero;
        bot.ResetPhysicsInterpolation();
    }

    /// <summary>After a bot's move from <paramref name="before"/>: the step it takes instead, while it passes a door or is let out.</summary>
    private void StepBot(FootPlayer bot, Vector3 before)
    {
        if (!_botSteps.TryGetValue(bot, out var s)) return;
        double now = BotDirector.Clock;
        if (!_cache.TryGetValue(s.Plan, out var layout) || now - s.SteppedAt > StepPatience) { _botSteps.Remove(bot); return; }
        s.SteppedAt = now;
        var at = PlacementFor(layout, OriginOf(bot));
        if (at != s.At)
        {
            // the frame moved under it (a region re-anchored, the origin shifted)
            s.At = at;
            if (s.Door.Length > 0) s.Link = BotDoor(bot, s.Door);
        }
        float pace = bot.WalkSpeed, step = pace * (float)bot.GetPhysicsProcessDeltaTime();
        if (s.Way is { } way) Glide(bot, s, way, before, pace, step);
        else if (s.Link is { } link) Pass(bot, s, link, before, pace, step);
        else _botSteps.Remove(bot);
    }

    private void Pass(FootPlayer bot, BotStep s, DoorLink link, Vector3 before, float pace, float step)
    {
        bool inside = bot.Indoors;
        var frame = inside ? link.Inside : link.Outside;
        var p = frame.AffineInverse() * before;
        float dir = s.Inward ? -1 : 1, z = p.Z + dir * step;
        // onto the sill on the way to it, on the floor of the room beyond it; the street may lie lower than the sill: it steps down there itself
        float left = Mathf.Abs(p.Z), y = inside == s.Inward ? Mathf.Max(p.Y, 0.02f) : p.Y * (left > step ? (left - step) / left : 0f);
        var to = new Vector3(Mathf.Clamp(p.X, -link.HalfPass, link.HalfPass), y, z);
        to.X = Mathf.MoveToward(p.X, to.X, step);
        if (inside != s.Inward && (s.Inward ? z < 0 : z >= 0))
        {
            // over the sill: the same step, on the other side
            var map = s.Inward ? link.ToInside : link.ToOutside;
            var x = map.Basis.X;
            to.Y = Mathf.Max(to.Y, 0.02f);
            bot.GlobalPosition = frame * to;
            bot.CrossDoor(s.Inward ? s.Plan : null, map * bot.GlobalPosition, Mathf.Atan2(-x.Z, x.X), map.Basis);
            if (FootPlayer.NetId(bot.Name) is { } id) Broadcast(id, s.Inward ? s.Plan : "");
            GD.Print($"[interior] bots: {bot.Name} went {(s.Inward ? "in" : "out")} through {s.Door}");
            frame = s.Inward ? link.Inside : link.Outside;
        }
        else bot.GlobalPosition = frame * to;
        s.Wish = frame.Basis.Z * dir;
        bot.Velocity = s.Wish * pace;
        if (bot.Indoors == s.Inward && z * dir >= PassEnd) _botSteps.Remove(bot);
    }

    private void Glide(FootPlayer bot, BotStep s, List<Vector3> way, Vector3 before, float pace, float step)
    {
        var p = s.At.AffineInverse() * before;
        while (s.Leg < way.Count && p.DistanceTo(way[s.Leg]) < 0.05f) s.Leg++;
        if (s.Leg >= way.Count) { _botSteps.Remove(bot); return; }
        var next = p.MoveToward(way[s.Leg], step);
        var flat = (s.At.Basis * (way[s.Leg] - p)) with { Y = 0 };
        if (flat.LengthSquared() > 1e-4f) s.Wish = flat.Normalized();
        bot.GlobalPosition = s.At * next;
        bot.Velocity = s.Wish * pace;
    }

    /// <summary>Server: drops the steps of bots that are gone.</summary>
    private void TickBotSteps()
    {
        if (_botSteps.Count == 0) return;
        foreach (var bot in _botSteps.Keys.Where(b => !IsInstanceValid(b)).ToList()) _botSteps.Remove(bot);
    }
}
