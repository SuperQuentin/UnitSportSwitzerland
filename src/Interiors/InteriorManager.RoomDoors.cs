using Godot;
using UnitSport.Bots;
using UnitSport.Player;

namespace UnitSport.Interiors;

/// <summary>
/// Server (or offline): the doors between rooms (#2342, <see cref="InteriorGenerator.HasRoomDoors"/>). They are inner doors like a flat's, worked with the
/// same E / Y / grip, and besides: they shut by themselves behind whoever went through, and server-run bots open them on their way
/// (<see cref="BotRoomDoor"/>). The server's bodies meet no leaf, so nobody is ever held by one there.
/// </summary>
public partial class InteriorManager
{
    /// <summary>How long a room's door stands open with nobody at it, s.</summary>
    private const double RoomDoorStay = 2.5;
    /// <summary>Someone standing by an open door keeps it for this many times as long, no longer: an idler does not hold a room in sight for ever.</summary>
    private const double RoomDoorPatience = 4;
    private const double RoomDoorTick = 0.2;

    private double _roomDoorTick;
    /// <summary>Open room doors: how long each has been left alone.</summary>
    private readonly Dictionary<(string Key, int Door), double> _roomDoorQuiet = new();
    /// <summary>When each room door was opened, on the bots' clock.</summary>
    private readonly Dictionary<(string Key, int Door), double> _roomDoorAt = new();
    private readonly HashSet<string> _roomDoorPlans = new();
    private readonly List<Vector3> _roomBodies = new();

    private void TickRoomDoors(double delta)
    {
        if ((_roomDoorTick += delta) < RoomDoorTick || Origin == null) return;
        double dt = _roomDoorTick;
        _roomDoorTick = 0;
        _roomDoorPlans.Clear();
        foreach (var (_, key) in _spaces) _roomDoorPlans.Add(key);
        foreach (var (key, _) in _innerOpen) _roomDoorPlans.Add(key);
        foreach (string key in _roomDoorPlans)
        {
            if (!_cache.TryGetValue(key, out var l) || !InteriorGenerator.HasRoomDoors(l)) continue;
            _roomBodies.Clear();
            foreach (var (peer, space) in _spaces)
                if (space == key && LocalOf(peer, l) is { } at) _roomBodies.Add(at);
            for (int i = 0; i < l.InnerDoors.Count; i++) TickRoomDoor(l, i, dt);
        }
    }

    private void TickRoomDoor(InteriorLayout l, int door, double dt)
    {
        var d = l.InnerDoors[door];
        bool near = false, inIt = false;
        foreach (var body in _roomBodies)
        {
            var (across, depth, up) = AtDoor(l, d, body);
            if (Mathf.Abs(up) > 1.5f) continue;
            inIt |= InDoorway(d, across, depth);
            near |= Mathf.Abs(across) < d.Width / 2 + 0.3f && depth > -DoorLeaf.RoomLeafWidth(d.Width) - 0.35f && depth < InnerDoorReach + 0.1f;   // as far as it is opened from
        }
        var id = (l.Key, door);
        if (!InnerDoorOpen(l.Key, door))
        {
            // somebody in the way of a shut leaf (a bot let out along the floor, someone who slipped in as it swung to): it gives way
            if (inIt) OpenRoomDoor(l.Key, door);
            return;
        }
        double quiet = inIt ? 0 : _roomDoorQuiet.GetValueOrDefault(id) + (near ? dt / RoomDoorPatience : dt);
        _roomDoorQuiet[id] = quiet;
        if (quiet <= RoomDoorStay) return;
        _roomDoorQuiet.Remove(id);
        BroadcastInner(l.Key, door, false, false);
    }

    private void OpenRoomDoor(string key, int door)
    {
        _roomDoorQuiet.Remove((key, door));
        _roomDoorAt[(key, door)] = BotDirector.Clock;
        BroadcastInner(key, door, true, false);
    }

    /// <summary>A point of the plan at a doorway: along the wall, out of the leaf's room (negative inside it), and above the sill, m.</summary>
    private static (float Across, float Depth, float Up) AtDoor(InteriorLayout l, InnerDoorPlan d, Vector3 local)
    {
        var (at, outward) = InnerDoorway(l, d);
        var to = local - at;
        return (to.Dot(outward.Cross(Vector3.Up)), to.Dot(outward), to.Y);
    }

    /// <summary>Whether a body stands where the shut leaf does. Not one that leans on it from either side (the leaf lies on the room's face of the wall).</summary>
    private static bool InDoorway(InnerDoorPlan d, float across, float depth) =>
        Mathf.Abs(across) < d.Width / 2 + 0.1f && depth is > -0.34f and < 0.15f;

    /// <summary>Server: whether shutting this door now would shut it on somebody.</summary>
    private bool SomeoneInDoorway(InteriorLayout l, int door)
    {
        foreach (var (peer, space) in _spaces)
            if (space == l.Key && LocalOf(peer, l) is { } body)
            {
                var (across, depth, up) = AtDoor(l, l.InnerDoors[door], body);
                if (Mathf.Abs(up) < 1.5f && InDoorway(l.InnerDoors[door], across, depth)) return true;
            }
        return false;
    }

    /// <summary>
    /// Server: a bot on its way (<paramref name="route"/> from <paramref name="leg"/>, its own frame) opens the shut room door it is about to go through. True
    /// while it should stand and wait for the leaf to swing, clear of it.
    /// </summary>
    public bool BotRoomDoor(FootPlayer bot, List<Vector3> route, int leg)
    {
        if (bot.InteriorKey is not { } plan || !_cache.TryGetValue(plan, out var l) || !InteriorGenerator.HasRoomDoors(l) || Origin == null) return false;
        var back = PlacementFor(l, OriginOf(bot)).AffineInverse();
        var from = back * bot.GlobalPosition;
        float left = 2.6f;
        for (int i = leg; i < route.Count && left > 0; i++)
        {
            var to = back * route[i];
            for (int door = 0; door < l.InnerDoors.Count; door++)
            {
                var d = l.InnerDoors[door];
                var (a0, z0, up) = AtDoor(l, d, from);
                var (a1, z1, _) = AtDoor(l, d, to);
                // the way goes through the leaf's plane, in the opening
                const float leaf = -0.08f;
                if (Mathf.Abs(up) > 1.5f || (z0 > leaf) == (z1 > leaf)) continue;
                float t = (leaf - z0) / (z1 - z0), far = from.DistanceTo(to) * t;
                if (Mathf.Abs(Mathf.Lerp(a0, a1, t)) > d.Width / 2 + 0.05f || far > left) continue;
                if (InnerDoorLocked(l, door)) continue;
                if (!InnerDoorOpen(plan, door)) OpenRoomDoor(plan, door);
                else _roomDoorQuiet.Remove((plan, door));   // held for whoever comes behind
                if (BotDirector.Clock - _roomDoorAt.GetValueOrDefault((plan, door)) > InnerSwingSeconds * 0.7) return false;
                // clear of the leaf: a step short of it from the corridor, out of its sweep in the room
                var (_, here, _) = AtDoor(l, d, back * bot.GlobalPosition);
                return here > leaf ? here < 0.8f : here > -DoorLeaf.RoomLeafWidth(d.Width) - 0.4f;
            }
            left -= from.DistanceTo(to);
            from = to;
        }
        return false;
    }
}
