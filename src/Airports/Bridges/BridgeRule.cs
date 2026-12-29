using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Fleet;
using UnitSport.Airports.Terminal;
using UnitSport.Airports.Traffic;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Bridges;

// Plain C# (linked into the unit tests).

/// <summary>
/// Which gates of a terminal have a jet bridge, and what each is like (#424): a pure function of the airport's network and the
/// terminal's plan, the same on every peer. A gate has one when the network says its stand does (mapped, or a big airport's) and one
/// can be stood there: link and tunnel clear of the building, of the aircraft and of the neighbours', nowhere steeper than one walks
/// up easily. Of all that can be, the shortest and straightest. Where none can, the aircraft gets stairs as before.
/// </summary>
public static class BridgeRule
{
    private const float Deg = MathF.PI / 180;
    private static readonly float[] Levels = [0, 2, 4, 6, 9, 12, 16, 20, 25, 30], Offs = [BridgeSize.Walk + 0.5f, 3, 5, 8];

    /// <summary>A turned rectangle on the plan.</summary>
    internal readonly record struct Slab(Vector2 Middle, Vector2 Along, float Half, float Across)
    {
        public static Slab Between(Vector2 a, Vector2 b, float across) => new((a + b) / 2, (b - a).Normalized(), (b - a).Length() / 2, across);
        public Vector2 Side => new(-Along.Y, Along.X);

        public bool Touches(in Slab o, float gap)
        {
            var d = o.Middle - Middle;
            float reach = Half + Across + o.Half + o.Across + gap;
            if (d.LengthSquared() > reach * reach) return false;
            return !Apart(Along, this, o, d, gap) && !Apart(Side, this, o, d, gap) && !Apart(o.Along, this, o, d, gap) && !Apart(o.Side, this, o, d, gap);
        }

        private static bool Apart(Vector2 n, in Slab a, in Slab b, Vector2 d, float gap) => MathF.Abs(d.Dot(n)) >= a.Reach(n) + b.Reach(n) + gap;
        private float Reach(Vector2 n) => MathF.Abs(Along.Dot(n)) * Half + MathF.Abs(Side.Dot(n)) * Across;

        public bool Touches(Region building)
        {
            if (building.Contains(Middle)) return true;
            foreach (var (a, b) in building.Edges())
                if ((b - a).LengthSquared() > 1e-4f && Touches(Between(a, b, 0.01f), 0)) return true;
            return false;
        }
    }

    /// <summary>An aircraft on a stand, in the building's frame: where it is, its door, and what must stay clear of it.</summary>
    internal sealed record Parked(SiteStand Stand, BridgeSill Sill, Slab[] Body, float Ground);

    /// <summary>The front door of an aircraft standing on a stand, in the building's frame.</summary>
    public static BridgeSill SillOn(TerminalPlace place, TerminalPlan plan, SiteStand stand, AirFrame frame) => On(place, plan, stand, frame).Sill;

    internal static Parked On(TerminalPlace place, TerminalPlan plan, SiteStand stand, AirFrame frame)
    {
        var nose = plan.Frame.In(place.In(stand.At));
        var ahead = (plan.Frame.In(place.In(stand.At + SitePoint.Dir(stand.Heading) * 100)) - nose).Normalized();
        var left = new Vector2(ahead.Y, -ahead.X);
        var at = nose - ahead * (float)frame.Wheelbase;
        float ground = Ground(place, stand);
        float length = (float)frame.Length, span = (float)frame.Span;
        var (door, side, sill) = ((float)frame.Door.Ahead, (float)frame.Door.Side, (float)frame.Door.Sill);
        return new Parked(stand, new BridgeSill(at + ahead * door + left * side, left, ground + sill),
        [
            Slab.Between(at + ahead * (float)frame.Nose, at - ahead * (float)frame.Tail, side),
            // the wing with its engines: from ahead of the inlets
            Slab.Between(at + ahead * (length * 0.225f), at - ahead * (length * 0.1f), span * 0.2f),
            Slab.Between(at + ahead * (length * 0.08f), at - ahead * (length * 0.12f), span / 2),
        ], ground);
    }

    private static float Ground(TerminalPlace place, SiteStand stand)
    {
        if (!double.IsFinite(stand.Ground)) return 0;
        var (_, y, _) = place.Frame.ToLocal(place.Site.ToGeo(stand.At, stand.Ground).ToEcef());
        return (float)Math.Round(y, 3);
    }

    public static List<BridgePlan> Of(TerminalPlace place, TerminalPlan plan) => Of(place, plan, null);

    /// <param name="why">Told of every gate that gets none, for the check.</param>
    internal static List<BridgePlan> Of(TerminalPlace place, TerminalPlan plan, Action<string>? why)
    {
        var made = new List<BridgePlan>();
        var taken = new List<Slab[]>();
        var wanted = place.Site.JetBridges.Select(b => b.Stand).ToHashSet(StringComparer.Ordinal);
        if (wanted.Count == 0) return made;
        var near = Near(place, plan);
        var apron = new TerminalApron(plan);
        for (int g = 0; g < plan.Gates.Count; g++)
        {
            var gate = plan.Gates[g];
            if (!gate.Contact || !wanted.Contains(gate.Stand) || plan.Doors[gate.Door].Kind != DoorKind.Gate) continue;
            if (near.FirstOrDefault(s => s.Stand.Id == gate.Stand) is not { } own || made.Any(m => m.Stand == gate.Stand)) continue;
            var reason = new Reason();
            // for the usual aircraft of the stand, and if it can be had for all the others that may stand there: those a
            // player can walk into first
            var fits = AircraftTypes.All.Where(t => (int)t.Size <= (int)own.Stand.Size).ToList();
            BridgeSill[] walked = [.. fits.Where(t => t.Walkable).Select(Sill)], all = [.. walked, .. fits.Where(t => !t.Walkable && (int)t.Size == (int)own.Stand.Size).Select(Sill)];
            var best = Best(plan, apron, g, own, all, near, taken, reason) ?? Best(plan, apron, g, own, walked, near, taken, reason) ?? Best(plan, apron, g, own, [], near, taken, reason);
            BridgeSill Sill(AircraftType t) => SillOn(place, plan, own.Stand, AirFrame.For(t));
            if (best is not { } b) { why?.Invoke($"gate {gate.Ref} stand {gate.Stand}: {reason}"); continue; }
            made.Add(b.Plan);
            taken.Add(b.Room);
        }
        return made;
    }

    private static List<Parked> Near(TerminalPlace place, TerminalPlan plan)
    {
        var middle = plan.Outline.Min + (plan.Outline.Max - plan.Outline.Min) / 2;
        float reach = (plan.Outline.Max - plan.Outline.Min).Length() / 2 + 120;
        // (of two in each other's way only one is ever used, #3346: a bridge at that one keeps clear of nobody on the other)
        var served = TerminalPlace.Served(place.Site);
        return [.. place.Site.Stands.Where(s => s.Use != ApronUse.Passenger || served.Contains(s.Id)).OrderBy(s => s.Id, StringComparer.Ordinal).Select(s => On(place, plan, s, AirFrame.For(s.Size))).Where(s => s.Sill.Edge.DistanceTo(middle) < reach)];
    }

    /// <summary>
    /// The gates of a floor over the apron that no bridge reaches have stairs down to it (#3177), as real docks have: covered, along the wall
    /// where there is room, clear of aircraft, bridges and the doors below. None for a gate where they do not go: its door stays shut.
    /// </summary>
    /// <param name="bridges">The terminal's (<see cref="Of(TerminalPlace, TerminalPlan)"/>).</param>
    public static List<BridgePlan> Stairs(TerminalPlace place, TerminalPlan plan, IEnumerable<BridgePlan> bridges)
    {
        var made = new List<BridgePlan>();
        var has = bridges.ToList();
        var bridged = has.Select(b => b.Door).ToHashSet();
        bool Without(TerminalGate g) => g.Contact && plan.Doors[g.Door] is { Kind: DoorKind.Gate, To: TerminalDoor.Outside } && !bridged.Contains(g.Door) && !TerminalApron.WalksOut(plan, g.Door);
        if (!plan.Gates.Exists(Without)) return made;
        var near = Near(place, plan);
        var apron = new TerminalApron(plan);
        var taken = has.SelectMany(b => Link(b).Append(Whole(b, b.Parked)).Concat(Enumerable.Range(0, 9).Select(i => Whole(b, BridgeMotion.Between(b.Parked, b.Usual.Off, i / 8f)))).Append(Tunnel(b, b.Usual.At))).ToList();
        for (int g = 0; g < plan.Gates.Count; g++)
        {
            var gate = plan.Gates[g];
            if (!Without(gate) || made.Exists(m => m.Door == gate.Door) || near.Find(s => s.Stand.Id == gate.Stand) is not { } own) continue;
            var door = plan.Doors[gate.Door];
            float y0 = plan.Levels[door.Level].Y;
            foreach (var (turn, off) in Offs.SelectMany(o => new[] { (-1, o), (1, o) }).Append((0, 0f)))
            {
                var p = new BridgePlan
                {
                    Stand = gate.Stand, Gate = g, Door = gate.Door, DoorAt = door.At, DoorOut = door.Out, DoorY = y0, Turn = turn, Off = off, Run = y0 / BridgeSize.Steps, Level = 0,
                    Rotunda = default, RotundaY = 0, Ground = 0, Tunnels = 0, Tunnel = 0, Parked = default, Usual = default,
                };
                // as long as the ground at its foot is under the floor, which is known where the foot is
                for (int i = 0; i < 3; i++)
                {
                    float ground = apron.Top(p.FlightAt + p.LinkOut * (p.Run + 0.2f), own.Ground);
                    p = p with { Run = Math.Max(0, y0 - ground) / BridgeSize.Steps, RotundaY = ground, Ground = ground };
                }
                if (p.Rise > -TerminalApron.OnFoot) continue;
                p = p with { Rotunda = p.FlightAt + p.LinkOut * p.Run };
                // the steps, and the floor before the lowest
                var room = Foot(p);
                if (room.Any(s => s.Touches(plan.Outline) || near.Any(o => Hits(s, o, 0.8f)) || taken.Any(t => t.Touches(s, 0.3f)) || plan.Beside.Any(s.Touches))) continue;
                if (plan.Doors.Exists(d => d != door && d.To == TerminalDoor.Outside && plan.Levels[d.Level].Y < y0 - 1 && Slab.Between(d.At, d.At + d.Out * 3, d.Width / 2) is var before && room.Any(s => s.Touches(before, 0.2f)))) continue;
                made.Add(p);
                taken.AddRange(room);
                break;
            }
        }
        return made;
    }

    /// <summary>The way down a gate's stairs, from the door to the lowest step.</summary>
    public static List<Vector3> Down(BridgePlan p)
    {
        var way = new List<Vector3> { BridgeParts.At(p.DoorAt, p.DoorY) };
        if (p.Turn != 0) way.Add(BridgeParts.At(p.DoorAt + p.DoorOut * p.Off, p.DoorY));
        way.Add(BridgeParts.At(p.FlightAt, p.DoorY));
        way.Add(BridgeParts.At(p.Rotunda, p.RotundaY));
        return way;
    }

    /// <summary>What a gate's stairs take of the apron: before the door, along the flight and a stride on from its foot.</summary>
    internal static Slab[] Foot(BridgePlan p)
    {
        const float across = BridgeSize.Walk + 0.2f;
        var flight = Slab.Between(p.Turn == 0 ? p.DoorAt + p.DoorOut * 0.3f : p.FlightAt, p.Rotunda + p.LinkOut * 1.5f, across);
        return p.Turn == 0 ? [flight] : [Slab.Between(p.DoorAt + p.DoorOut * 0.3f, p.DoorAt + p.DoorOut * (p.Off + across), across), flight];
    }

    /// <summary>Why none could be stood at a gate: what the tries that came furthest met, the most frequent of it.</summary>
    private sealed class Reason
    {
        private readonly Dictionary<string, int> _met = [];
        private int _step;
        public void Met(int step, string what)
        {
            if (step < _step) return;
            if (step > _step) { _met.Clear(); _step = step; }
            _met[what] = _met.GetValueOrDefault(what) + 1;
        }
        public override string ToString() => _met.Count == 0 ? "the door is nowhere between 6 and 42 m from a rotunda over the apron" : _met.OrderByDescending(m => m.Value).ThenBy(m => m.Key, StringComparer.Ordinal).First().Key;
    }

    private static (BridgePlan Plan, Slab[] Room)? Best(TerminalPlan plan, TerminalApron apron, int g, Parked own, BridgeSill[] also, List<Parked> near, List<Slab[]> taken, Reason reason)
    {
        var door = plan.Doors[plan.Gates[g].Door];
        float y0 = plan.Levels[door.Level].Y, top = own.Sill.Y + BridgeSize.AboveSill;
        // from a floor over them (#3177) it may go down as far as the lowest door it is for
        if (y0 > top) foreach (var other in also) top = MathF.Min(top, other.Y + BridgeSize.AboveSill);
        var tries = new List<(float Cost, BridgePlan Plan)>();
        foreach (var (turn, off) in Offs.SelectMany(o => new[] { (-1, o), (1, o) }).Prepend((0, 0f)))
            for (int k = 0; k <= 10; k++)
            {
                // the rest of the height is the tunnel's
                float rise = (top - y0) * k / 10, high = MathF.Abs(rise);
                // the tunnel turns on the rotunda: over the apron, not in it
                if (y0 + rise < own.Ground + BridgeSize.OverApron) continue;
                float run = high <= BridgeSize.RampRise ? high / BridgeSize.Ramp : high / BridgeSize.Steps;
                foreach (float level in Levels)
                {
                    var p = new BridgePlan
                    {
                        Stand = own.Stand.Id, Gate = g, Door = plan.Gates[g].Door, DoorAt = door.At, DoorOut = door.Out, DoorY = y0, Turn = turn, Off = off, Run = run, Level = level,
                        Rotunda = default, RotundaY = y0 + rise, Ground = own.Ground, Tunnels = 2, Tunnel = 0, Parked = default, Usual = default,
                    };
                    p = p with { Rotunda = p.FlightAt + p.LinkOut * (run + level + BridgeSize.Hinge) };
                    float far = p.Rotunda.DistanceTo(own.Sill.Edge + own.Sill.Out * BridgeSize.CabOut);
                    if (far < 6 || far > 42) continue;
                    float cost = run + level * 0.7f + far * 0.35f + (p.HasSteps ? 3 : 0) + (turn != 0 ? 2 + off : 0);
                    tries.Add((cost, p));
                }
            }
        foreach (var (_, p) in tries.OrderBy(t => t.Cost))
            for (int n = 2; n <= 3; n++)
                if (Stood(plan, apron, p, n, own, also, near, taken, reason) is { } ok) return ok;
        return null;
    }

    /// <summary>The bridge with its tunnels cut and its resting place found, when it can stand there and nothing is in its way.</summary>
    private static (BridgePlan, Slab[])? Stood(TerminalPlan plan, TerminalApron apron, BridgePlan p, int n, Parked own, BridgeSill[] also, List<Parked> near, List<Slab[]> taken, Reason reason)
    {
        float far = MathF.Max(p.Rotunda.DistanceTo(own.Sill.Edge + own.Sill.Out * BridgeSize.CabOut),
            p.Rotunda.DistanceTo(own.Sill.Edge + own.Sill.Out * (BridgeSize.CabOut + BridgeSize.BackOff)));
        // some more than it needs, for the aircraft that is not the usual one
        float tunnel = MathF.Max(2.6f, (far + 1.5f - 2 * BridgeSize.Hinge + (n - 1) * BridgeSize.Overlap) / n);
        p = p with { Tunnels = n, Tunnel = MathF.Round(tunnel * 20) / 20 };
        if (BridgeMotion.Dock(p, own.Sill) is not { } dock) { reason.Met(1, BridgeMotion.Misfit(p, own.Sill)); return null; }
        foreach (var other in also) if (BridgeMotion.Dock(p, other, 1) == null) return null;
        var link = Link(p);
        foreach (var s in link)
        {
            if (s.Touches(plan.Outline)) { reason.Met(2, "the building is in the link's way"); return null; }
            foreach (var o in near) if (Hits(s, o, 1.5f)) { reason.Met(2, o == own ? "its own aircraft is in the link's way" : $"the aircraft of stand {o.Stand.Id} is in the link's way"); return null; }
        }
        if (Tunnel(p, dock.At).Touches(plan.Outline)) { reason.Met(3, "the building is in the tunnel's way"); return null; }
        if (Hits(Tunnel(p, dock.At), own, 0.35f) || Hits(Tunnel(p, dock.Off), own, 0.6f)) { reason.Met(3, "its own aircraft is in the tunnel's way"); return null; }
        if (Sunk(apron, p)) { reason.Met(4, "the ground is in the link's way"); return null; }

        // it waits as near to where it works as is out of everybody's way, short, its floor where it will be needed
        float link0 = Turn.Facing(p.LinkOut);
        for (int step = 0; step <= 18; step++)
            foreach (int way in step == 0 ? new[] { 1 } : [1, -1])
            {
                float yaw = dock.Off.Yaw + way * step * 5 * Deg;
                if (MathF.Abs(BridgeMotion.Wrap(yaw - link0)) > BridgeSize.Swing) continue;
                float length = MathF.Max(p.Shortest, 2 * BridgeSize.Hinge + MathF.Abs(dock.At.Y - p.RotundaY) / BridgeSize.Slope);
                if (length > p.Longest) continue;
                var parked = new BridgePose(BridgeMotion.Wrap(yaw), length, dock.At.Y, BridgeMotion.Wrap(yaw));
                var rest = Whole(p, parked);
                if (rest.Touches(plan.Outline) || near.Any(o => Hits(rest, o, 2.5f))) { reason.Met(5, "nowhere to wait clear of the building and every aircraft"); continue; }
                var q = p with { Parked = parked, Usual = dock };
                var room = new List<Slab>(link);
                bool free = true;
                for (int i = 0; i <= 8 && free; i++)
                {
                    var pose = BridgeMotion.Between(parked, dock.Off, i / 8f);
                    var whole = Whole(q, pose);
                    // (others that can never stand there while its own aircraft does are not in its way then)
                    free = !whole.Touches(plan.Outline) && !Hits(whole, own, 0.5f)
                        && !near.Any(o => o != own && own.Stand.Excludes?.Contains(o.Stand.Id) != true && o.Stand.Excludes?.Contains(own.Stand.Id) != true && !own.Body[0].Touches(o.Body[0], 0) && Hits(whole, o, 1));
                    room.Add(whole);
                }
                room.Add(Tunnel(q, dock.At));
                if (free && taken.Any(t => t.Any(a => room.Any(b => a.Touches(b, 0.3f))))) { free = false; reason.Met(7, "another bridge is in its way"); }
                else if (!free) reason.Met(6, "something is in its way from where it waits to the door");
                if (free) return (q, [.. room]);
            }
        return null;
    }

    /// <summary>
    /// Whether the ground comes up through the link's floor somewhere: it is laid level before the gate's door, and rises to the
    /// apron's own height from there on, which a long building's one floor can be metres under.
    /// </summary>
    private static bool Sunk(TerminalApron apron, BridgePlan p)
    {
        const float step = 0.5f;
        // most links are soon over all the ground there is
        float highest = apron.Highest(p.Ground) - 0.02f;
        float outward = p.Turn == 0 ? BridgeSize.Landing : p.Off + BridgeSize.Walk;
        for (float d = step; d < outward; d += step) if (Under(p.DoorAt + p.DoorOut * d, p.DoorOut, p.DoorY)) return true;
        float all = p.Run + p.Level + BridgeSize.Hinge;
        for (float d = 0; d < all; d += step) if (Under(p.FlightAt + p.LinkOut * d, p.LinkOut, BridgeParts.FlightY(p, d))) return true;
        return false;

        bool Under(Vector2 at, Vector2 way, float floor)
        {
            if (floor >= highest) return false;
            var side = new Vector2(-way.Y, way.X) * BridgeSize.Walk;
            return apron.Top(at - side, p.Ground) > floor + 0.02f || apron.Top(at + side, p.Ground) > floor + 0.02f;
        }
    }

    private static bool Hits(in Slab s, Parked o, float gap)
    {
        foreach (var b in o.Body) if (s.Touches(b, gap)) return true;
        return false;
    }

    /// <summary>The fixed part: its corridor's pieces and the rotunda, clear of the wall it leaves.</summary>
    private static Slab[] Link(BridgePlan p)
    {
        const float across = BridgeSize.Walk + 0.2f;
        var way = p.LinkOut;
        var end = Slab.Between(p.Rotunda - way * BridgeSize.Drum, p.Rotunda + way * BridgeSize.Drum, BridgeSize.Drum);
        var start = p.Turn == 0 ? p.DoorAt + p.DoorOut * 0.3f : p.FlightAt;
        var flight = Slab.Between(start, p.Rotunda, across);
        return p.Turn == 0 ? [flight, end] : [Slab.Between(p.DoorAt + p.DoorOut * 0.3f, p.DoorAt + p.DoorOut * (p.Off + across), across), flight, end];
    }

    private static Slab Tunnel(BridgePlan p, in BridgePose at) =>
        Slab.Between(p.Rotunda + at.Along * BridgeSize.Hinge, p.Rotunda + at.Along * (at.Length - BridgeSize.Hinge), BridgeSize.Outside);

    /// <summary>The tunnel with its cab.</summary>
    private static Slab Whole(BridgePlan p, in BridgePose at) =>
        Slab.Between(p.Rotunda + at.Along * BridgeSize.Hinge, p.Rotunda + at.Along * (at.Length + BridgeSize.Drum), BridgeSize.Drum);
}
