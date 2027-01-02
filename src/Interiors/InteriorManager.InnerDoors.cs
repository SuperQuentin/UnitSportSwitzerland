using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Interiors;

/// <summary>
/// Flats' front doors (#557, <see cref="InnerDoorPlan"/>): a real leaf in the doorway off the
/// landing, open or shut as the server says, like a street door but with no portal behind it.
/// Some are locked (<see cref="InnerDoorPlan.Locked"/>): E opens the lock dial
/// (<see cref="Loot.LootService.PickOther"/>), the server checks the numbers
/// (<see cref="InnerDoorLock"/>) and the door stays unlocked for everyone until the server restarts.
/// </para>
///
/// <para>
/// Staff doors of shops and banks (#3301, <see cref="StaffDoorLock"/>) are the same leaves with a key lock or a card
/// reader. E with the business's key or card opens them (the door locks again once shut); without it E picks the key
/// lock with the dial or hacks the reader with the pads, which leaves the door unlocked. From the staff side they
/// always open.
/// </para>
///
/// <para>
/// Controls: E / Y at the door opens or shuts it, or starts the dial on a locked one; in VR, grip
/// the door (<see cref="TryInsideByHand"/>). The dial is the lockers' (A/D, the stick, the mouse).
/// </para>
/// </summary>
public partial class InteriorManager
{
    /// <summary>How near a flat's doorway a player must stand to work its door, m.</summary>
    private const float InnerDoorReach = 1.4f;
    /// <summary>A VR hand this near the doorway grips the door, m.</summary>
    private const float HandInnerReach = 0.6f;

    /// <summary>Open doors, (plan key, door index), as the server says.</summary>
    private readonly HashSet<(string Key, int Door)> _innerOpen = new();
    /// <summary>Locked doors somebody cracked.</summary>
    private readonly HashSet<(string Key, int Door)> _innerUnlocked = new();
    /// <summary>Client: how far each leaf has swung, for the ones moving.</summary>
    private readonly Dictionary<(string Key, int Door), float> _innerSwing = new();
    /// <summary>Client: the building whose doors were last asked for.</summary>
    private string? _innerAsked;
    private (string Key, int Door)? _innerPicking;

    private static float InnerSwingSeconds => DoorLink.SwingSecondsFor(InnerDoorWidth);
    private const float InnerDoorWidth = 0.9f;

    /// <summary>Where a flat's doorway is in its plan's frame, and which way is out of the flat.</summary>
    private static (Vector3 At, Vector3 Out) InnerDoorway(InteriorLayout l, InnerDoorPlan d)
    {
        var r = l.Floors[d.Floor].Rooms[d.Room];
        float y = l.FloorY(d.Floor) + d.Bottom;
        return d.Side switch
        {
            Side.Front => (new Vector3(d.Center, y, r.Z0), new Vector3(0, 0, -1)),
            Side.Back => (new Vector3(d.Center, y, r.Z1), new Vector3(0, 0, 1)),
            Side.Left => (new Vector3(r.X0, y, d.Center), new Vector3(-1, 0, 0)),
            _ => (new Vector3(r.X1, y, d.Center), new Vector3(1, 0, 0)),
        };
    }

    /// <summary>The flat door nearest a point of the plan on its floor, within <paramref name="reach"/>.</summary>
    private static int InnerDoorAt(InteriorLayout l, Vector3 local, float reach)
    {
        int floor = FloorAt(l, local.Y), best = -1;
        float bestD = reach;
        for (int i = 0; i < l.InnerDoors.Count; i++)
        {
            if (l.InnerDoors[i].Floor != floor) continue;
            var (at, _) = InnerDoorway(l, l.InnerDoors[i]);
            float d = new Vector2(at.X - local.X, at.Z - local.Z).Length();
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    public bool InnerDoorOpen(string key, int door) => _innerOpen.Contains((key, door));
    public bool InnerDoorLocked(InteriorLayout l, int door) =>
        (l.InnerDoors[door].Locked || l.InnerDoors[door].Lock != DoorLock.None) && !_innerUnlocked.Contains((l.Key, door));

    /// <summary>A staff door's doorway in its plan's frame and the way out of the staff room, for <see cref="StaffDoorProbe"/>.</summary>
    internal static (Vector3 At, Vector3 Out) StaffDoorway(InteriorLayout l, InnerDoorPlan d) => InnerDoorway(l, d);

    /// <summary>For <see cref="StaffDoorProbe"/>: asks as a cheating client would, with no item and no prompt.</summary>
    internal void ProbeStaffDoor(string key, int door, DoorOpener with, string code) => AskStaffDoor(key, door, with, code, Array.Empty<int>());

    /// <summary>Whether a point of the plan is on the staff side of a staff door: in the room the leaf swings into.</summary>
    private static bool StaffSide(InteriorLayout l, InnerDoorPlan d, Vector3 local)
    {
        var (at, way) = InnerDoorway(l, d);
        return d.Lock != DoorLock.None && (local - at).Dot(way) < -0.05f;
    }

    /// <summary>A business's code, worked out once: the prompt asks every frame.</summary>
    private readonly Dictionary<(string Key, int Unit), string> _staffCodes = new();

    private string StaffCode(string key, int unit) =>
        _staffCodes.TryGetValue((key, unit), out var code) ? code : _staffCodes[(key, unit)] = StaffDoorLock.Code(key, unit);

    /// <summary>Whether this player carries the key or card that opens the door.</summary>
    private bool HasStaffItem(InteriorLayout l, InnerDoorPlan d)
    {
        if (Items.ItemController.Instance?.Inventory is not { } pack) return false;
        var item = d.Lock == DoorLock.Card ? Items.ItemId.StaffCard : Items.ItemId.StaffKey;
        string code = StaffCode(l.Key, d.Unit);
        for (int i = 0; i < pack.Capacity; i++)
            if (pack[i].Id == item && pack[i].Data == code) return true;
        return false;
    }

    private bool TryInnerDoor(FootPlayer p, Vector3 local) => WorkInnerDoor(p, InnerDoorAt(_current!, local, InnerDoorReach));

    private bool TryInnerDoorByHand(FootPlayer p, Vector3 hand) => WorkInnerDoor(p, InnerDoorAt(_current!, hand, HandInnerReach));

    private bool WorkInnerDoor(FootPlayer p, int door)
    {
        if (door < 0) return false;
        var l = _current!;
        var d = l.InnerDoors[door];
        if (InnerDoorOpen(l.Key, door)) { AskInnerDoor(l.Key, door, false); return true; }
        if (d.Lock != DoorLock.None && InnerDoorLocked(l, door) && CurrentNode is { } node && !StaffSide(l, d, node.ToLocal(p.GlobalPosition)))
        {
            WorkStaffDoor(p, l, door);
            return true;
        }
        if (d.Lock == DoorLock.None && InnerDoorLocked(l, door))
        {
            if (Loot.LootService.Instance is not { } loot) return true;
            string key = l.Key;
            _innerPicking = (key, door);
            loot.PickOther(p, "flat door", InnerDoorLock.Combination(key, door), 1.6f, combo =>
            {
                if (Online) RpcId(1, MethodName.RequestInnerPick, key, door, combo);
                else ServeInnerPick(MyId, key, door, combo);
            });
            return true;
        }
        AskInnerDoor(l.Key, door, true);
        return true;
    }

    /// <summary>A locked staff door from its public side: the key or card, else the dial or the pads.</summary>
    private void WorkStaffDoor(FootPlayer p, InteriorLayout l, int door)
    {
        var d = l.InnerDoors[door];
        string key = l.Key;
        bool card = d.Lock == DoorLock.Card;
        if (HasStaffItem(l, d))
        {
            AskStaffDoor(key, door, card ? DoorOpener.Card : DoorOpener.Key, StaffCode(key, d.Unit), Array.Empty<int>());
            return;
        }
        if (Loot.LootService.Instance is not { } loot) return;
        _innerPicking = (key, door);
        if (card)
            loot.HackOther(p, "card reader", StaffDoorLock.Sequence(key, door),
                seq => AskStaffDoor(key, door, DoorOpener.Pads, "", seq));
        else
            loot.PickOther(p, "staff door", InnerDoorLock.Combination(key, door), 1.6f,
                combo => AskStaffDoor(key, door, DoorOpener.Dial, "", combo));
    }

    private void AskStaffDoor(string key, int door, DoorOpener with, string code, int[] tried)
    {
        if (Online) RpcId(1, MethodName.RequestStaffDoor, key, door, (int)with, code, tried);
        else ServeStaffDoor(MyId, key, door, with, code, tried);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestStaffDoor(string key, int door, int with, string code, int[] tried)
    {
        if (!Multiplayer.IsServer()) return;
        ServeStaffDoor(Multiplayer.GetRemoteSenderId(), key, door, (DoorOpener)with, code, tried);
    }

    /// <summary>
    /// Server (or offline): a try at a staff door with its key or card, the dial or the pads. Right: swung open for
    /// everyone; a picked or hacked lock stays unlocked, a key or card leaves it locked once shut again.
    /// </summary>
    private void ServeStaffDoor(long sender, string key, int door, DoorOpener with, string code, int[] tried)
    {
        if (!_cache.TryGetValue(key, out var l) || door < 0 || door >= l.InnerDoors.Count) return;
        var d = l.InnerDoors[door];
        if (d.Lock == DoorLock.None || Online && SpaceOf(sender) != key) return;
        // online, somebody the server cannot see is in reach of nothing; offline it is the player at the door
        float distance = Online ? float.MaxValue : 0;
        bool staffSide = false;
        if (LocalOf(sender, l) is { } at)
        {
            var (way, _) = InnerDoorway(l, d);
            distance = FloorAt(l, at.Y) == d.Floor ? new Vector2(way.X - at.X, way.Z - at.Z).Length() : float.MaxValue;
            staffSide = StaffSide(l, d, at);
        }
        if (!StaffDoorLock.Opens(d.Lock, with, staffSide, distance, InnerDoorReach + ServerLiftSlack, key, d.Unit, door, code, tried))
        {
            GD.Print($"[staffdoor] peer {sender} refused at {key} door {door} with {with}");
            if (sender == MyId) InnerPickRefused(); else RpcId(sender, MethodName.InnerPickRefused);
            Refuse(sender, "That does not open this door.");
            return;
        }
        GD.Print($"[staffdoor] {key} door {door} opened by peer {sender} with {with}");
        BroadcastInner(key, door, true, with is DoorOpener.Dial or DoorOpener.Pads);
    }

    /// <summary>The flat door E works from <paramref name="local"/>, and its leaf to outline (#1286).</summary>
    private Items.Interaction? InnerDoorInteraction(InteriorNode node, Vector3 local)
    {
        int door = InnerDoorAt(_current!, local, InnerDoorReach);
        if (door < 0) return null;
        var leaf = Items.Outline.Of(node.InnerLeaf(door));
        var plan = _current!.InnerDoors[door];
        if (InnerDoorLocked(_current, door) && !InnerDoorOpen(_current.Key, door) && !StaffSide(_current, plan, local))
        {
            string what = plan.Lock == DoorLock.None ? "Pick the lock"
                : plan.Lock == DoorLock.Card ? HasStaffItem(_current, plan) ? "Swipe the staff card" : "Hack the card reader"
                : HasStaffItem(_current, plan) ? "Unlock with the staff key" : "Pick the lock";
            return new(InputHints.Prompt(PlayerInput.InteractMount, what), leaf);
        }
        return new(InputHints.Prompt(PlayerInput.InteractMount, InnerDoorOpen(_current!.Key, door) ? "Close the door" : "Open the door"), leaf);
    }

    private void AskInnerDoor(string key, int door, bool open)
    {
        if (Online) RpcId(1, MethodName.RequestInnerDoor, key, door, open);
        else ServeInnerDoor(MyId, key, door, open);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestInnerDoor(string key, int door, bool open)
    {
        if (!Multiplayer.IsServer()) return;
        ServeInnerDoor(Multiplayer.GetRemoteSenderId(), key, door, open);
    }

    /// <summary>Server (or offline): opens or shuts a flat's door for someone at it, if it is not locked.</summary>
    private void ServeInnerDoor(long sender, string key, int door, bool open)
    {
        if (!_cache.TryGetValue(key, out var l) || door < 0 || door >= l.InnerDoors.Count) return;
        if (Online && SpaceOf(sender) != key) return;
        if (LocalOf(sender, l) is { } at && InnerDoorAt(l, at, InnerDoorReach + ServerLiftSlack) != door)
        {
            Refuse(sender, "Too far from the door.");
            return;
        }
        // shutting is always allowed; a staff door opens by hand from the staff side only
        if (open && InnerDoorLocked(l, door) && !(LocalOf(sender, l) is { } from && StaffSide(l, l.InnerDoors[door], from)))
        {
            Refuse(sender, "This door is locked.");
            return;
        }
        if (InnerDoorOpen(key, door) != open) BroadcastInner(key, door, open, false);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestInnerPick(string key, int door, int[] combo)
    {
        if (!Multiplayer.IsServer()) return;
        ServeInnerPick(Multiplayer.GetRemoteSenderId(), key, door, combo);
    }

    /// <summary>Server (or offline): the dial's numbers for a locked flat door. Right: unlocked and swung open for everyone.</summary>
    private void ServeInnerPick(long sender, string key, int door, int[] combo)
    {
        if (!_cache.TryGetValue(key, out var l) || door < 0 || door >= l.InnerDoors.Count) return;
        if (Online && SpaceOf(sender) != key || l.InnerDoors[door].Lock != DoorLock.None) return;
        if (!InnerDoorLock.Opens(key, door, combo))
        {
            GD.Print($"[flatdoor] peer {sender} gave a wrong combination for {key} door {door}");
            if (sender == MyId) InnerPickRefused(); else RpcId(sender, MethodName.InnerPickRefused);
            return;
        }
        GD.Print($"[flatdoor] {key} door {door} cracked by peer {sender}");
        BroadcastInner(key, door, true, true);
    }

    private void BroadcastInner(string key, int door, bool open, bool unlocked)
    {
        SetInnerDoor(key, door, open, unlocked);
        if (!Online) return;
        foreach (var (peer, space) in _spaces)
            if (space == key && peer != MyId) RpcId(peer, MethodName.SetInnerDoor, key, door, open, unlocked);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void SetInnerDoor(string key, int door, bool open, bool unlocked)
    {
        bool was = _innerOpen.Contains((key, door));
        if (open) _innerOpen.Add((key, door)); else _innerOpen.Remove((key, door));
        if (unlocked) _innerUnlocked.Add((key, door));
        if (_innerPicking == (key, door) && unlocked)
        {
            _innerPicking = null;
            Loot.LootService.Instance?.OtherPicked();
        }
        if (was != open && _presenting && _built.TryGetValue(key, out var node) && door < node.Layout.InnerDoors.Count)
        {
            var (at, _) = InnerDoorway(node.Layout, node.Layout.InnerDoors[door]);
            _sounds?.Door(node.GlobalTransform * (at + Vector3.Up * 1.0f), open);
        }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void InnerPickRefused() => Loot.LootService.Instance?.OtherRefused();

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestInnerDoors(string key)
    {
        if (!Multiplayer.IsServer()) return;
        long sender = Multiplayer.GetRemoteSenderId();
        foreach (var (k, door) in _innerOpen.Union(_innerUnlocked).Distinct())
            if (k == key)
                RpcId(sender, MethodName.SetInnerDoor, k, door, _innerOpen.Contains((k, door)), _innerUnlocked.Contains((k, door)));
    }

    /// <summary>Client, every frame: leaves swing toward what the server says; a building just entered is asked about its doors.</summary>
    private void PresentInnerDoors(double delta)
    {
        if (_current is { InnerDoors.Count: > 0 } here && _innerAsked != here.Key)
        {
            _innerAsked = here.Key;
            if (Online && !Multiplayer.IsServer()) RpcId(1, MethodName.RequestInnerDoors, here.Key);
        }
        foreach (var (plan, node) in _built)
        {
            var l = node.Layout;
            for (int i = 0; i < l.InnerDoors.Count; i++)
            {
                if (l.InnerDoors[i].Lock == DoorLock.Card) node.SetReader(i, _innerOpen.Contains((plan, i)) || _innerUnlocked.Contains((plan, i)));
                float target = _innerOpen.Contains((plan, i)) ? 1f : 0f;
                float now = _innerSwing.GetValueOrDefault((plan, i));
                if (now == target && node.InnerSwing(i) == target) continue;
                now = Mathf.MoveToward(now, target, (float)delta / InnerSwingSeconds);
                _innerSwing[(plan, i)] = now;
                node.SetInnerDoor(i, now);
            }
        }
    }
}
