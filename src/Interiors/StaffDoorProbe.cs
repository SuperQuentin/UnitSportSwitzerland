using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Loot;
using UnitSport.Player;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// <c>--staffdoorcheck A|B|C</c> with <c>--connect</c> (#3301, <c>tools/staffdoorcheck.sh</c>): staff doors of shops and
/// banks over a real server, coordinated over chat like <see cref="LiftSyncProbe"/>. A and B stand at one card reader's
/// door: a wrong code and a key are refused, B opens it from the staff side, A opens it with the card (B sees it, and
/// sees it lock again once shut), then hacks it with the pads and picks a key lock with the dial. C joins afterwards and
/// must find both unlocked.
/// </summary>
public partial class StaffDoorProbe : ChatProbe
{
    public static string? Role => RoleArg("--staffdoorcheck");

    private readonly WorldOrigin _origin;

    public StaffDoorProbe(ItemController items, WorldOrigin origin) : base(items, "staffdoor", "SD", "staffdoor_") => _origin = origin;

    public StaffDoorProbe() : this(null!, null!) { }

    protected override bool EchoSay => false;

    private sealed record Spot(DoorIndex.Entry Door, InteriorLayout Plan, int Leaf);

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (!await Joined(120)) return;
        var me = Me!;
        var interiors = InteriorManager.Instance!;
        var (card, key) = await Find(me, interiors);
        if (card == null || key == null) { Fail($"no shop with a card reader ({card != null}) and one with a key lock ({key != null}) near the start"); return; }
        GD.Print($"{Log} card reader at {card.Plan.Key} door {card.Leaf}, key lock at {key.Plan.Key} door {key.Leaf}");

        if (!await Enter(me, interiors, card)) return;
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
        var pads = loot.Simon!;
        var d = card.Plan.InnerDoors[card.Leaf];
        Expect(me.TryInteract() && pads.IsOpen, "without the card, E at the reader opens the pads");
        loot.StopPicking();
        if (!await Heard("B", "tried", 60)) { Fail("B never tried"); return; }
        if (!await Heard("B", "staffside", 60)) { Fail("B never came out"); return; }
        Expect(!interiors.InnerDoorOpen(card.Plan.Key, card.Leaf) && interiors.InnerDoorLocked(card.Plan, card.Leaf), "shut and locked again");

        _items.Give(new ItemStack(ItemId.StaffCard, 1, StaffDoorLock.Code(card.Plan.Key, d.Unit)));
        await Seconds(0.3);
        bool pressed = me.TryInteract();
        Expect(pressed && !pads.IsOpen && await Until(() => interiors.InnerDoorOpen(card.Plan.Key, card.Leaf), 6), "with the card, E opens it at once");
        Say("carded");
        if (!await Heard("B", "sawopen", 60)) { Fail("B never saw it open"); return; }
        me.TryInteract();
        Expect(await Until(() => !interiors.InnerDoorOpen(card.Plan.Key, card.Leaf), 6) && interiors.InnerDoorLocked(card.Plan, card.Leaf), "shut, it is locked again");
        Say("shut");
        if (!await Heard("B", "sawshut", 60)) { Fail("B never saw it shut"); return; }

        var pack = _items.Inventory;
        for (int i = 0; i < pack.Capacity; i++)
            if (pack[i].Id == ItemId.StaffCard) pack.TakeFrom(i, 1);
        await Seconds(0.3);
        Expect(me.TryInteract() && pads.IsOpen, "the pads again, to hack it");
        var seq = StaffDoorLock.Sequence(card.Plan.Key, card.Leaf);
        for (int round = 0; round < seq.Length && pads.IsOpen; round++)
        {
            if (!await Until(() => !pads.IsOpen || pads.AwaitingInput, 20)) break;
            for (int i = 0, n = pads.Round; i < n && pads.AwaitingInput; i++) pads.Press(seq[i]);
        }
        Expect(await Until(() => !interiors.InnerDoorLocked(card.Plan, card.Leaf) && interiors.InnerDoorOpen(card.Plan.Key, card.Leaf), 8) && !pads.IsOpen,
            "hacked: unlocked and swung open; the pads went");
        Say("hacked");

        if (!await Enter(me, interiors, key)) return;
        Stand(me, interiors, key, 0, 0.7f);
        await Seconds(1.0);
        var ui = loot.LockUi!;
        Expect(interiors.InnerDoorLocked(key.Plan, key.Leaf) && me.TryInteract() && ui.IsOpen, "without the key, E at the key lock opens the dial");
        var combo = InnerDoorLock.Combination(key.Plan.Key, key.Leaf);
        for (int stage = 0; stage < combo.Length; stage++)
        {
            int dir = LockPickUi.Direction(stage);
            bool clicked = false;
            for (int f = 0; f < 2400 && !clicked; f++)
            {
                ui.Turn(dir * 0.3f);
                clicked = ui.Clicking;
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            if (!await Until(() => ui.Stage > stage, 3)) { Fail($"tumbler {stage + 1} would not drop"); return; }
        }
        Expect(await Until(() => !interiors.InnerDoorLocked(key.Plan, key.Leaf) && interiors.InnerDoorOpen(key.Plan.Key, key.Leaf), 6) && !ui.IsOpen,
            "picked: unlocked and swung open; the dial went");
        await Finish(1);
    }

    private async Task Second(FootPlayer me, InteriorManager interiors, Spot card)
    {
        var d = card.Plan.InnerDoors[card.Leaf];
        // a client that asks without pressing anything: a wrong code, then the right code on a key
        interiors.ProbeStaffDoor(card.Plan.Key, card.Leaf, DoorOpener.Card, "00000000");
        interiors.ProbeStaffDoor(card.Plan.Key, card.Leaf, DoorOpener.Key, StaffDoorLock.Code(card.Plan.Key, d.Unit));
        await Seconds(2.0);
        Expect(!interiors.InnerDoorOpen(card.Plan.Key, card.Leaf), "a wrong code and a key are refused at a card reader");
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

    /// <summary>The first shop or bank round the start with a card reader, and the first with a key lock, in key order.</summary>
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
            if (c >= 0) card ??= new Spot(door, l, c);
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
