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
/// always open. The item's pass (<see cref="StaffPass"/>) and the puzzle (<see cref="StaffPuzzles"/>) are the server's (#3567).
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

    /// <summary>For <see cref="StaffDoorProbe"/>: asks as a cheating client would, with no item, no prompt and no screen.</summary>
    internal void ProbeStaffDoor(string key, int door, DoorOpener with, string code, params int[] tried) => AskStaffDoor(key, door, with, code, tried);

    /// <summary>For <see cref="StaffDoorProbe"/>: asks for a puzzle without opening its screen; the numbers come in <see cref="ProbePuzzle"/>.</summary>
    internal void ProbeStaffPuzzle(string key, int door)
    {
        ProbePuzzle = null;
        RpcId(1, MethodName.RequestStaffPuzzle, key, door);
    }

    /// <summary>For <see cref="StaffDoorProbe"/>: the numbers of the last puzzle the server set for this client.</summary>
    internal int[]? ProbePuzzle { get; private set; }

    /// <summary>For <see cref="StaffDoorProbe"/>: how often the server refused this client a pass, an answer or a puzzle.</summary>
    internal int ProbeRefusals { get; private set; }

    /// <summary>Whether a point of the plan is on the staff side of a staff door: in the room the leaf swings into.</summary>
    private static bool StaffSide(InteriorLayout l, InnerDoorPlan d, Vector3 local)
    {
        var (at, way) = InnerDoorway(l, d);
        return d.Lock != DoorLock.None && (local - at).Dot(way) < -0.05f;
    }

    /// <summary>How a business's passes start, worked out once: the prompt asks every frame.</summary>
    private readonly Dictionary<(string Key, int Unit, DoorLock Lock), string> _staffHeads = new();
    /// <summary>Client: passes the server did not take (another server's, a lost secret's): their door is picked or hacked instead.</summary>
    private readonly HashSet<string> _deadPasses = new();
    private string? _passTried;

    /// <summary>The pass of the key or card this player carries for the door, or null.</summary>
    private string? StaffItemPass(InteriorLayout l, InnerDoorPlan d)
    {
        if (Items.ItemController.Instance?.Inventory is not { } pack) return null;
        var item = d.Lock == DoorLock.Card ? Items.ItemId.StaffCard : Items.ItemId.StaffKey;
        if (!_staffHeads.TryGetValue((l.Key, d.Unit, d.Lock), out var head))
            _staffHeads[(l.Key, d.Unit, d.Lock)] = head = StaffPass.Head(d.Lock, l.Key, d.Unit);
        for (int i = 0; i < pack.Capacity; i++)
            if (pack[i].Id == item && pack[i].Data is { } pass && pass.StartsWith(head, StringComparison.Ordinal) && !_deadPasses.Contains(pass)) return pass;
        return null;
    }

    private StaffPass? _passes;

    /// <summary>
    /// Server (or offline): what signs and checks the staff items, its secret in <c>user://staff_doors.key</c> and nowhere
    /// else: never logged, never sent.
    /// </summary>
    private StaffPass Passes => _passes ??= StaffPass.LoadOrCreate(
        ProjectSettings.GlobalizePath(WorldChoice.SavePath("user://staff_doors.key")), why => GD.PushError($"[staffdoor] {why}"));

    /// <summary>Server (or offline): the data of the key or card it hands out for a staff door (<see cref="Loot.LootService"/>, when a take is granted).</summary>
    internal string MintStaffPass(InteriorLayout l, InnerDoorPlan d) => Passes.Mint(d.Lock, l.Key, d.Unit);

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
        if (StaffItemPass(l, d) is { } pass)
        {
            _passTried = pass;
            AskStaffDoor(key, door, d.Lock == DoorLock.Card ? DoorOpener.Card : DoorOpener.Key, pass, Array.Empty<int>());
            return;
        }
        // one ask at a time: E again before the answer would only have the puzzle set twice
        if (_puzzleAsk is { } asked && asked.Key == key && asked.Door == door && Clock - asked.At < PuzzleAskSeconds) return;
        AskStaffPuzzle(p, key, door);
    }

    /// <summary>Client: the puzzle asked for, and not come yet.</summary>
    private (FootPlayer Player, string Key, int Door, double At)? _puzzleAsk;
    /// <summary>Client: the lock refused the answer of a screen still open; a new puzzle is asked for at this time.</summary>
    private (FootPlayer Player, string Key, int Door, double At)? _puzzleAgain;
    /// <summary>After this long without an answer E asks for the puzzle again, s.</summary>
    private const double PuzzleAskSeconds = 3;
    /// <summary>Longest plan key a client may send (a <see cref="DoorKey"/> is at most four whole numbers).</summary>
    private const int MaxKeyLength = 64;

    private void AskStaffPuzzle(FootPlayer p, string key, int door)
    {
        _puzzleAgain = null;
        _puzzleAsk = (p, key, door, Clock);
        if (Online) RpcId(1, MethodName.RequestStaffPuzzle, key, door);
        else ServeStaffPuzzle(MyId, key, door);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestStaffPuzzle(string key, int door)
    {
        if (!Multiplayer.IsServer()) return;
        ServeStaffPuzzle(Multiplayer.GetRemoteSenderId(), key, door);
    }

    private void ServeStaffPuzzle(long sender, string key, int door)
    {
        if (StartStaffPuzzle(sender, key, door) is not { } numbers)
        {
            TellStaffRefused(sender, key, door, DoorOpener.Hand);
            Refuse(sender, "The lock does not react.");
        }
        else if (sender == MyId) StaffPuzzle(key, door, numbers);
        else RpcId(sender, MethodName.StaffPuzzle, key, door, numbers);
    }

    /// <summary>
    /// Server (or offline): sets a fresh puzzle for somebody at a locked, shut staff door, its dial's combination or its
    /// pads' sequence; null when refused. The answer goes to <see cref="ServeStaffDoor"/>. A bot's server path too.
    /// </summary>
    public int[]? StartStaffPuzzle(long peer, string key, int door)
    {
        if (AtStaffDoor(peer, key, door) is not { } at || !(at.Distance <= InnerDoorReach + ServerLiftSlack)
            || InnerDoorOpen(key, door) || !InnerDoorLocked(at.Layout, door)) return null;
        // the least each screen takes, by its own timings: the tumblers' settling, most of what the pads show
        double atLeast = at.Door.Lock == DoorLock.Card ? Loot.SimonUi.ShowSeconds(StaffDoorLock.Pads) * 0.8 : Loot.LockPickUi.SettleSeconds * InnerDoorLock.Tumblers;
        return _staffPuzzles.Start(peer, key, door, at.Door.Lock, atLeast, Clock);
    }

    private readonly StaffPuzzles _staffPuzzles = new();

    /// <summary>Server (or offline): a staff door by what a client sent, and where the client's body is from it; null for none, or another building's.</summary>
    private (InteriorLayout Layout, InnerDoorPlan Door, float Distance, bool StaffSide)? AtStaffDoor(long peer, string key, int door)
    {
        if (key.Length > MaxKeyLength || !_cache.TryGetValue(key, out var l) || door < 0 || door >= l.InnerDoors.Count) return null;
        var d = l.InnerDoors[door];
        if (d.Lock == DoorLock.None || Online && SpaceOf(peer) != key) return null;
        // online, somebody the server cannot see is in reach of nothing; offline it is the player at the door
        if (LocalOf(peer, l) is not { } at) return (l, d, Online ? float.MaxValue : 0, false);
        var (way, _) = InnerDoorway(l, d);
        return (l, d, FloorAt(l, at.Y) == d.Floor ? new Vector2(way.X - at.X, way.Z - at.Z).Length() : float.MaxValue, StaffSide(l, d, at));
    }

    /// <summary>Client (or offline): the puzzle the server set: its screen opens, in place of one it refused.</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void StaffPuzzle(string key, int door, int[] numbers)
    {
        ProbePuzzle = numbers;
        if (_puzzleAsk is not { } ask || ask.Key != key || ask.Door != door) return;
        _puzzleAsk = null;
        // walked off, or into something else, before it came
        if (Loot.LootService.Instance is not { } loot || !IsInstanceValid(ask.Player) || !ask.Player.IsViewing
            || _current is not { } l || l.Key != key || !InnerDoorLocked(l, door)) return;
        _innerPicking = (key, door);
        if (l.InnerDoors[door].Lock == DoorLock.Card)
            loot.HackOther(ask.Player, "card reader", numbers, seq => AskStaffDoor(key, door, DoorOpener.Pads, "", seq));
        else
            loot.PickOther(ask.Player, "staff door", numbers, 1.6f, combo => AskStaffDoor(key, door, DoorOpener.Dial, "", combo));
        _puzzlePlayer = ask.Player;
    }

    /// <summary>Client: who works the puzzle's screen.</summary>
    private FootPlayer? _puzzlePlayer;

    private void TellStaffRefused(long peer, string key, int door, DoorOpener with)
    {
        if (peer == MyId) StaffRefused(key, door, (int)with);
        else RpcId(peer, MethodName.StaffRefused, key, door, (int)with);
    }

    /// <summary>
    /// Client (or offline): the server took no pass (<paramref name="with"/> Key or Card), no answer (Dial or Pads), or set
    /// no puzzle (Hand). A refused answer used the puzzle up, so a screen still open waits for a new one.
    /// </summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void StaffRefused(string key, int door, int with)
    {
        ProbeRefusals++;
        switch ((DoorOpener)with)
        {
            case DoorOpener.Key or DoorOpener.Card:
                if (_passTried is { } pass) _deadPasses.Add(pass);
                _passTried = null;
                break;
            case DoorOpener.Dial or DoorOpener.Pads:
                if (_innerPicking == (key, door) && _puzzlePlayer is { } p && Loot.LootService.Instance?.OtherOpen == true)
                    _puzzleAgain = (p, key, door, Clock + StaffPuzzles.WrongSeconds + 0.3);
                break;
            default:
                _puzzleAsk = null;
                if (_innerPicking == (key, door)) Loot.LootService.Instance?.OtherPicked();
                break;
        }
    }

    private void AskStaffDoor(string key, int door, DoorOpener with, string pass, int[] tried)
    {
        if (Online) RpcId(1, MethodName.RequestStaffDoor, key, door, (int)with, pass, tried);
        else ServeStaffDoor(MyId, key, door, with, pass, tried);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestStaffDoor(string key, int door, int with, string pass, int[] tried)
    {
        if (!Multiplayer.IsServer()) return;
        ServeStaffDoor(Multiplayer.GetRemoteSenderId(), key, door, (DoorOpener)with, pass, tried);
    }

    /// <summary>
    /// Server (or offline): a try at a staff door with its key's or card's pass, or the answer to the puzzle set for it
    /// (<see cref="StartStaffPuzzle"/>). Right: swung open for everyone; a picked or hacked lock stays unlocked, a key or
    /// card leaves it locked once shut again.
    /// </summary>
    private void ServeStaffDoor(long sender, string key, int door, DoorOpener with, string pass, int[] tried)
    {
        if (AtStaffDoor(sender, key, door) is not { } at) return;
        var d = at.Door;
        bool item = with is DoorOpener.Key or DoorOpener.Card, puzzle = with is DoorOpener.Dial or DoorOpener.Pads;
        // an answer uses the puzzle up wherever it is given from
        bool proven = item ? Passes.Proves(pass, d.Lock, key, d.Unit) : puzzle && _staffPuzzles.Answer(sender, key, door, with, tried, Clock);
        if (!StaffDoorLock.Opens(d.Lock, with, at.StaffSide, at.Distance, InnerDoorReach + ServerLiftSlack, proven))
        {
            GD.Print($"[staffdoor] peer {sender} refused at {key} door {door} with {with}{(proven ? " from out of reach" : "")}");
            // a good key tried from too far stays good
            if (puzzle || item && !proven) TellStaffRefused(sender, key, door, with);
            Refuse(sender, proven ? "Too far from the door." : puzzle ? "The lock reset itself." : "That does not open this door.");
            return;
        }
        GD.Print($"[staffdoor] {key} door {door} opened by peer {sender} with {with}");
        BroadcastInner(key, door, true, puzzle && proven);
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
                : plan.Lock == DoorLock.Card ? StaffItemPass(_current, plan) != null ? "Swipe the staff card" : "Hack the card reader"
                : StaffItemPass(_current, plan) != null ? "Unlock with the staff key" : "Pick the lock";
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
        if (_puzzleAgain is { } again && Clock >= again.At)
        {
            _puzzleAgain = null;
            // only for the screen that waits: not one shut meanwhile
            if (_innerPicking == (again.Key, again.Door) && Loot.LootService.Instance?.OtherOpen == true && IsInstanceValid(again.Player))
                AskStaffPuzzle(again.Player, again.Key, again.Door);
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
