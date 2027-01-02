using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Loot;
using UnitSport.Player;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// <c>--staffdoorcheck A|B|C</c> with <c>--connect</c> (#3301, #3567, <c>tools/staffdoorcheck.sh</c>): staff doors of shops and
/// banks over a real server, coordinated over chat like <see cref="LiftSyncProbe"/>. A and B stand at one card reader's
/// door. B cheats: a worked-out old code, a forged pass, an answer to no puzzle, an instant answer, the same again later and
/// a take from across the building are all refused. B opens it from the staff side. A takes the card where it lies and opens
/// it (B sees it, and sees it lock again once shut), drops the card, which B picks up and uses; then A hacks the door with
/// the pads and picks a key lock with the dial, past an answer refused on the way. C joins afterwards and must find both
/// unlocked. <c>offline</c>, without <c>--connect</c>: the card, the pads and the dial, this client its own server.
/// </summary>
public partial class StaffDoorProbe : ChatProbe
{
    public static string? Role => RoleArg("--staffdoorcheck");

    private readonly WorldOrigin _origin;

    private readonly Action? _toggleMode;

    /// <param name="toggleMode">T: off the fly camera, which a game without a server starts on.</param>
    public StaffDoorProbe(ItemController items, WorldOrigin origin, Action? toggleMode) : base(items, "staffdoor", "SD", "staffdoor_") =>
        (_origin, _toggleMode) = (origin, toggleMode);

    public StaffDoorProbe() : this(null!, null!, null) { }

    protected override bool EchoSay => false;

    /// <summary>A staff door, and the piece of furniture its card is in (-1 for none).</summary>
    private sealed record Spot(DoorIndex.Entry Door, InteriorLayout Plan, int Leaf, int Piece = -1);

    public override async void _Ready()
    {
        _role = Role ?? "A";
        bool alone = _role == "OFFLINE";
        if (alone)
        {
            await Seconds(0.5);
            _toggleMode?.Invoke();
            if (!await Until(() => Me is { } p && p.IsOnFloor(), 120)) { Fail("no player on the ground"); return; }
        }
        else if (!await Joined(120)) return;
        var me = Me!;
        var interiors = InteriorManager.Instance!;
        var (card, key) = await Find(me, interiors);
        if (card == null || key == null) { Fail($"no shop with a card reader ({card != null}) and one with a key lock ({key != null}) near the start"); return; }
        GD.Print($"{Log} card reader at {card.Plan.Key} door {card.Leaf}, key lock at {key.Plan.Key} door {key.Leaf}");

        if (!await Enter(me, interiors, card)) return;
        if (alone)
        {
            if (!await TakeCard(me, interiors, card)) return;
            Stand(me, interiors, card, 0, 0.7f);
            await Seconds(1.0);
            Expect(me.TryInteract() && interiors.InnerDoorOpen(card.Plan.Key, card.Leaf), "offline, E with the card opens it");
            me.TryInteract();
            TakeFromPack();
            if (await Hack(me, interiors, card) && await Pick(me, interiors, key)) await Finish(0);
            return;
        }
        if (_role == "C") { await Late(me, interiors, card, key); return; }

        string other = _role == "A" ? "B" : "A";
        bool both = false;
        Stand(me, interiors, card, _role == "A" ? -0.25f : 0.35f, _role == "A" ? 0.7f : 1.0f);
        await Seconds(1.0);
        for (int tries = 0; tries < 60 && !both; tries++) { Say("here"); both = await Heard(other, "here", 2); }
        if (!both) { Fail($"{other} never came"); return; }
        Say("here");
        Expect(interiors.InnerDoorLocked(card.Plan, card.Leaf) && !interiors.InnerDoorOpen(card.Plan.Key, card.Leaf), "the staff door starts locked and shut");
        if (_role == "A") await First(me, interiors, card, key);
        else await Second(me, interiors, card);
    }

    private async Task First(FootPlayer me, InteriorManager interiors, Spot card, Spot key)
    {
        var loot = LootService.Instance!;
        Expect(me.TryInteract() && await Until(() => loot.Simon!.IsOpen, 6), "without the card, E at the reader opens the pads");
        loot.StopPicking();
        if (!await Heard("B", "tried", 90)) { Fail("B never tried"); return; }
        if (!await Heard("B", "staffside", 60)) { Fail("B never came out"); return; }
        Expect(!interiors.InnerDoorOpen(card.Plan.Key, card.Leaf) && interiors.InnerDoorLocked(card.Plan, card.Leaf), "shut and locked again");

        if (!await TakeCard(me, interiors, card)) return;
        Stand(me, interiors, card, -0.25f, 0.7f);
        await Seconds(1.0);
        bool pressed = me.TryInteract();
        Expect(pressed && await Until(() => interiors.InnerDoorOpen(card.Plan.Key, card.Leaf), 6) && !loot.Simon!.IsOpen, "with the card, E opens it at once");
        Say("carded");
        if (!await Heard("B", "sawopen", 60)) { Fail("B never saw it open"); return; }
        me.TryInteract();
        Expect(await Until(() => !interiors.InnerDoorOpen(card.Plan.Key, card.Leaf), 6) && interiors.InnerDoorLocked(card.Plan, card.Leaf), "shut, it is locked again");
        Say("shut");
        if (!await Heard("B", "sawshut", 60)) { Fail("B never saw it shut"); return; }

        Expect(_items.DropStack(null, TakeFromPack()), "dropped the card");
        Say("dropped");
        if (!await Heard("B", "used it", 60)) { Fail("B never used the dropped card"); return; }
        if (!await Until(() => !interiors.InnerDoorOpen(card.Plan.Key, card.Leaf), 6)) { Fail("B's door never shut"); return; }

        if (!await Hack(me, interiors, card)) return;
        Say("hacked");
        if (!await Enter(me, interiors, key) || !await Pick(me, interiors, key)) return;
        await Finish(1);
    }

    /// <summary>Searches the piece the business's card is in, as a player does, and takes it.</summary>
    private async Task<bool> TakeCard(FootPlayer me, InteriorManager interiors, Spot card)
    {
        var loot = LootService.Instance!;
        var f = card.Plan.Furniture[card.Piece];
        var node = interiors.CurrentNode!;
        bool there = false;
        foreach (int turn in new[] { 0, 1, 3, 2 })   // from its front, else from a side that is free
        {
            var way = new Basis(Vector3.Up, (f.Turns + turn) * Mathf.Pi / 2) * new Vector3(0, 0, (turn % 2 == 0 ? f.D : f.W) / 2 + 0.55f);
            var face = node.GlobalTransform.Basis * -way;
            me.EnterInterior(card.Plan.Key, node.GlobalTransform * (new Vector3(f.X, card.Plan.FloorY(f.Floor) + 0.1f, f.Z) + way), Mathf.Atan2(-face.X, -face.Z));
            me.Velocity = Vector3.Zero;
            await Seconds(1.0);
            if (there = LootService.NearestContainer(me, card.Plan, node) == card.Piece) break;
        }
        if (!there || !loot.TrySearch(me) || !await Until(() => loot.IsOpen && !loot.Waiting, 10)) { Fail($"could not search the {f.Type} the card is in"); return false; }
        int index = loot.OpenContents().Where(c => c.Stack.Id == ItemId.StaffCard).Select(c => c.Index).FirstOrDefault(-1);
        if (index < 0) { Fail("the card is not there"); return false; }
        loot.Take(index);
        bool got = await Until(() => Pass() != null, 6);
        loot.Close();
        Expect(got && Pass()!.StartsWith(StaffPass.Head(DoorLock.Card, card.Plan.Key, card.Plan.InnerDoors[card.Leaf].Unit), StringComparison.Ordinal), "took the card, with this business's pass");
        return got;
    }

    /// <summary>The pass of the staff card in the pack, or null.</summary>
    private string? Pass()
    {
        for (int i = 0; i < _items.Inventory.Capacity; i++)
            if (_items.Inventory[i].Id == ItemId.StaffCard) return _items.Inventory[i].Data;
        return null;
    }

    private ItemStack TakeFromPack()
    {
        var pack = _items.Inventory;
        for (int i = 0; i < pack.Capacity; i++)
            if (pack[i].Id == ItemId.StaffCard) return pack.TakeFrom(i, 1);
        return ItemStack.Empty;
    }

    private async Task<bool> Hack(FootPlayer me, InteriorManager interiors, Spot card)
    {
        var pads = LootService.Instance!.Simon!;
        Stand(me, interiors, card, -0.25f, 0.7f);
        await Seconds(1.0);
        Expect(me.TryInteract() && await Until(() => pads.IsOpen, 6), "without the card, the pads, to hack it");
        var seq = pads.Sequence;
        for (int round = 0; round < seq.Length && pads.IsOpen; round++)
        {
            if (!await Until(() => !pads.IsOpen || pads.AwaitingInput, 20)) break;
            for (int i = 0, n = pads.Round; i < n && pads.AwaitingInput; i++) pads.Press(seq[i]);
        }
        bool done = await Until(() => !interiors.InnerDoorLocked(card.Plan, card.Leaf) && interiors.InnerDoorOpen(card.Plan.Key, card.Leaf), 8) && !pads.IsOpen;
        Expect(done, "hacked: unlocked and swung open; the pads went");
        return done;
    }

    private async Task<bool> Pick(FootPlayer me, InteriorManager interiors, Spot key)
    {
        if (interiors.Current?.Key != key.Plan.Key && !await Enter(me, interiors, key)) return false;
        Stand(me, interiors, key, 0, 0.7f);
        await Seconds(1.0);
        var ui = LootService.Instance!.LockUi!;
        Expect(interiors.InnerDoorLocked(key.Plan, key.Leaf) && me.TryInteract() && await Until(() => ui.IsOpen, 6), "without the key, E at the key lock opens the dial");
        // an answer the server refuses uses the puzzle up: the dial still open gets a new one
        var first = interiors.ProbePuzzle;
        interiors.ProbeStaffDoor(key.Plan.Key, key.Leaf, DoorOpener.Dial, "", 0, 0, 0);
        Expect(await Until(() => interiors.ProbePuzzle != first, 8) && ui.IsOpen && ui.Stage == 0, "refused once, the dial goes on with a new combination");
        for (int stage = 0; stage < ui.Tumblers; stage++)
        {
            int dir = LockPickUi.Direction(stage);
            bool clicked = false;
            for (int f = 0; f < 2400 && !clicked; f++)
            {
                ui.Turn(dir * 0.3f);
                clicked = ui.Clicking;
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            if (!await Until(() => ui.Stage > stage, 3)) { Fail($"tumbler {stage + 1} would not drop"); return false; }
        }
        Expect(await Until(() => !interiors.InnerDoorLocked(key.Plan, key.Leaf) && interiors.InnerDoorOpen(key.Plan.Key, key.Leaf), 6) && !ui.IsOpen,
            "picked: unlocked and swung open; the dial went");
        return true;
    }

    /// <summary>What a modified client would try at the reader, from in front of it, and across the building at the card.</summary>
    private async Task Cheat(FootPlayer me, InteriorManager interiors, Spot card)
    {
        string plan = card.Plan.Key;
        int unit = card.Plan.InnerDoors[card.Leaf].Unit;
        async Task Refused(string what, Action ask)
        {
            int before = interiors.ProbeRefusals;
            ask();
            Expect(await Until(() => interiors.ProbeRefusals > before, 6) && !interiors.InnerDoorOpen(plan, card.Leaf) && interiors.InnerDoorLocked(card.Plan, card.Leaf), $"refused: {what}");
        }
        string old = ((uint)(Fnv.Unit($"{plan}|staffcode|{unit}") * uint.MaxValue)).ToString("x8");
        var oldPads = Enumerable.Range(0, StaffDoorLock.Pads).Select(i => (int)(Fnv.Unit($"{plan}|staffpads|{card.Leaf}|{i}") * 4) % 4).ToArray();
        await Refused("the code worked out from the building, as before #3567", () => interiors.ProbeStaffDoor(plan, card.Leaf, DoorOpener.Card, old));
        await Refused("a pass signed by somebody else", () => interiors.ProbeStaffDoor(plan, card.Leaf, DoorOpener.Card, new StaffPass(new byte[StaffPass.SecretBytes]).Mint(DoorLock.Card, plan, unit)));
        await Refused("a pass 100,000 characters long", () => interiors.ProbeStaffDoor(plan, card.Leaf, DoorOpener.Card, new string('x', 100_000)));
        await Refused("the worked-out sequence, with no puzzle asked for", () => interiors.ProbeStaffDoor(plan, card.Leaf, DoorOpener.Pads, "", oldPads));
        await Seconds(StaffPuzzles.WrongSeconds + 0.5);
        interiors.ProbeStaffPuzzle(plan, card.Leaf);
        if (!await Until(() => interiors.ProbePuzzle != null, 6)) { Fail("no puzzle came"); return; }
        var right = interiors.ProbePuzzle!;
        await Refused("the right answer at once", () => interiors.ProbeStaffDoor(plan, card.Leaf, DoorOpener.Pads, "", right));
        await Seconds(SimonUi.ShowSeconds(StaffDoorLock.Pads));
        await Refused("the same answer again, once a person could have given it", () => interiors.ProbeStaffDoor(plan, card.Leaf, DoorOpener.Pads, "", right));

        // from the corner of the floor farthest from the piece the card is in
        var f = card.Plan.Furniture[card.Piece];
        var far = card.Plan.Floors[f.Floor].Rooms.SelectMany(r => new[] { (r.X0 + 0.5f, r.Z0 + 0.5f), (r.X1 - 0.5f, r.Z0 + 0.5f), (r.X0 + 0.5f, r.Z1 - 0.5f), (r.X1 - 0.5f, r.Z1 - 0.5f) })
            .MaxBy(c => new Vector2(c.Item1 - f.X, c.Item2 - f.Z).Length());
        me.EnterInterior(plan, interiors.CurrentNode!.GlobalTransform * new Vector3(far.Item1, card.Plan.FloorY(f.Floor) + 0.1f, far.Item2), 0);
        me.Velocity = Vector3.Zero;
        await Seconds(1.0);
        int stack = LootTables.ContentsOf(card.Plan, card.Piece, LootTables.Epoch(plan, DateTimeOffset.UtcNow.ToUnixTimeSeconds())).FindIndex(s => s.Id == ItemId.StaffCard);
        LootService.Instance!.TakeUnchecked(plan, card.Piece, stack);
        await Seconds(2.0);   // a refusal leaves nothing to see here; A finds the card still there
        GD.Print($"{Log} asked for the card from {new Vector2(far.Item1 - f.X, far.Item2 - f.Z).Length():F1} m");
        Expect(Pass() == null, "refused: the card from across the building");
    }

    private async Task Second(FootPlayer me, InteriorManager interiors, Spot card)
    {
        await Cheat(me, interiors, card);
        Say("tried");

        Stand(me, interiors, card, 0, -0.7f);
        await Seconds(1.0);
        bool pressed = me.TryInteract();
        Expect(pressed && await Until(() => interiors.InnerDoorOpen(card.Plan.Key, card.Leaf), 6), "from the staff side E opens it without anything");
        me.TryInteract();
        Expect(await Until(() => !interiors.InnerDoorOpen(card.Plan.Key, card.Leaf), 6), "and shuts it");
        Stand(me, interiors, card, 0.35f, 1.0f);
        await Seconds(1.0);
        Say("staffside");

        var node = interiors.CurrentNode!;
        if (!await Heard("A", "carded", 60)) { Fail("A never used the card"); return; }
        Expect(await Until(() => interiors.InnerDoorOpen(card.Plan.Key, card.Leaf) && node.InnerSwing(card.Leaf) >= 1f, 6), "B sees it open");
        Say("sawopen");
        if (!await Heard("A", "shut", 60)) { Fail("A never shut it"); return; }
        Expect(await Until(() => !interiors.InnerDoorOpen(card.Plan.Key, card.Leaf) && node.InnerSwing(card.Leaf) <= 0f, 6), "B sees it shut");
        Say("sawshut");

        if (!await Heard("A", "dropped", 60)) { Fail("A never dropped the card"); return; }
        DroppedItem? Lying() => DroppedItems.Instance!.Items.FirstOrDefault(i => i.Stack.Id == ItemId.StaffCard);
        if (!await Until(() => Lying() != null, 10)) { Fail("B never saw the dropped card"); return; }
        Expect(Lying()!.Stack.Data == null, "the card on the floor does not show its pass");
        DroppedItems.Instance!.PickUp(Lying()!, stack => _items.Give(stack));
        Expect(await Until(() => Pass() != null, 6), "picked up, it has it");
        bool used = me.TryInteract();
        Expect(used && await Until(() => interiors.InnerDoorOpen(card.Plan.Key, card.Leaf), 6), "B opens the door with the card A dropped");
        me.TryInteract();
        Expect(await Until(() => !interiors.InnerDoorOpen(card.Plan.Key, card.Leaf), 6), "and shuts it");
        Say("used it");
        if (!await Heard("A", "hacked", 120)) { Fail("A never hacked it"); return; }
        Expect(await Until(() => !interiors.InnerDoorLocked(card.Plan, card.Leaf) && node.InnerSwing(card.Leaf) >= 1f, 6), "B sees it hacked: unlocked and open");
        await Finish(1);
    }

    private async Task Late(FootPlayer me, InteriorManager interiors, Spot card, Spot key)
    {
        Expect(await Until(() => !interiors.InnerDoorLocked(card.Plan, card.Leaf) && interiors.InnerDoorOpen(card.Plan.Key, card.Leaf), 8),
            "joining later, the hacked door is unlocked and open");
        if (!await Enter(me, interiors, key)) return;
        Expect(await Until(() => !interiors.InnerDoorLocked(key.Plan, key.Leaf) && interiors.InnerDoorOpen(key.Plan.Key, key.Leaf), 8),
            "and so is the picked one");
        await Finish(1);
    }

    /// <summary>The first shop or bank round the start with a card reader and its card left in it, and the first with a key lock, in key order.</summary>
    private async Task<(Spot?, Spot?)> Find(FootPlayer me, InteriorManager interiors)
    {
        var at = me.GlobalPosition;
        bool Near(DoorIndex.Entry d) => d.Kind == BuildingKind.Commercial && d.Key.Slot == 0 && new Vector2(d.World.X - at.X, d.World.Z - at.Z).Length() < 250f;
        if (!await Until(() => DoorIndex.All().Any(Near), 40)) return (null, null);
        await Seconds(3.0);
        Spot? card = null, key = null;
        foreach (var door in DoorIndex.All().Where(Near).OrderBy(d => d.Key.ToString(), StringComparer.Ordinal).Take(60))
        {
            InteriorLayout? l = null;
            try { l = await interiors.GetOrCreate(door.Key.ToString()); } catch (Exception e) { GD.PushWarning($"{Log} {door.Key}: {e.Message}"); }
            if (l == null) continue;
            int c = l.InnerDoors.FindIndex(x => x.Lock == DoorLock.Card), k = l.InnerDoors.FindIndex(x => x.Lock == DoorLock.Key);
            int piece = Enumerable.Range(0, l.Furniture.Count).FirstOrDefault(i => LootTables.StaffItemDoor(l, i) is { Lock: DoorLock.Card } d && c >= 0 && d.Unit == l.InnerDoors[c].Unit, -1);
            if (piece >= 0) card ??= new Spot(door, l, c, piece);
            if (k >= 0) key ??= new Spot(door, l, k);
            if (card != null && key != null) break;
        }
        return (card, key);
    }

    private async Task<bool> Enter(FootPlayer me, InteriorManager interiors, Spot spot)
    {
        var door = DoorIndex.Find(spot.Door.Key) ?? spot.Door;
        string doorKey = door.Key.ToString();
        var inward = -door.Outward;
        if (me.Indoors) interiors.Leave(me);   // or the server keeps us in the last building
        me.LeaveInterior(door.World + door.Outward * 1.2f + Vector3.Up * 0.3f, Mathf.Atan2(-inward.X, -inward.Z));
        me.Velocity = Vector3.Zero;
        await Seconds(1.5);
        await Until(() => me.IsOnFloor(), 10);
        bool open = false;
        for (int attempt = 0; attempt < 4 && !open; attempt++)
        {
            if (!interiors.IsOpen(doorKey)) me.TryInteract();
            open = await UntilHeld(() => interiors.Links.TryGetValue(doorKey, out var lk) && lk.Passable && lk.Swing >= 1f, DoorSettle, 5 + attempt * 2);
        }
        if (!open) { Fail($"the door {doorKey} never opened"); return false; }
        if (!await WalkInThrough(me, interiors.Links[doorKey].Outside, () => me.Indoors && interiors.Current?.Key == spot.Plan.Key))
        {
            Fail($"could not walk in through {doorKey}");
            return false;
        }
        await Seconds(1.0);
        return true;
    }

    /// <summary>Stands <paramref name="out"/> m before the staff door on its public side (behind it when negative), facing it.</summary>
    private static void Stand(FootPlayer me, InteriorManager interiors, Spot spot, float along, float @out)
    {
        var node = interiors.CurrentNode!;
        var d = spot.Plan.InnerDoors[spot.Leaf];
        var (at, way) = InteriorManager.StaffDoorway(spot.Plan, d);
        var side = new Vector3(way.Z, 0, -way.X);
        var feet = at + way * @out + side * along + Vector3.Up * 0.1f;
        var face = node.GlobalTransform.Basis * (-way * Mathf.Sign(@out));
        me.EnterInterior(spot.Plan.Key, node.GlobalTransform * feet, Mathf.Atan2(-face.X, -face.Z));
        me.Velocity = Vector3.Zero;
    }
}
