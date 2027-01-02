using System.Linq;
using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Items;

/// <summary>
/// <c>--boxnet A|B</c> with <c>--connect</c> (driven by <c>tools/boxnetcheck.sh</c>, #3294): the cardboard box as
/// the other player sees it. A gets under its box and walks; B, facing it, sees the box and the shoes, no name
/// over it while still, the slow walk, and a "!" over itself (and A sees that "!" over B); turned away, B gets
/// none. Then both under one box: B shares A's and is carried along.
/// </summary>
public partial class CardboardBoxNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--boxnet");

    public CardboardBoxNetProbe(ItemController items) : base(items, "boxnet", "BX", "boxnet_") { }
    public CardboardBoxNetProbe() : this(null!) { }

    protected override void Fail(string why) => Expect(false, why);

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (!await Joined(150)) { await Finish(0); return; }
        try { if (_role == "A") await RunA(Me!); else await RunB(Me!); }
        catch (Exception e) { Expect(false, $"threw: {e}"); }
        Input.ActionRelease(PlayerInput.MoveForward);
        await Finish(2.0);
    }

    private async Task RunA(FootPlayer me)
    {
        _items.Inventory.Put(0, new ItemStack(ItemId.CardboardBox, 1));
        _items.Inventory.Select(0);
        // away from the fire at the spawn, for the pictures; before B places itself by this body
        me.GlobalPosition += new Vector3(-30, 0.3f, 12);
        await Seconds(0.5);
        Expect(await Until(() => me.IsOnFloor(), 10), "A on the ground away from the fire");
        bool ready = false;
        for (int i = 0; i < 60 && !ready; i++)
        {
            Say("hello");
            ready = await Heard("B", "ready", 3);
        }
        if (!ready) { Fail("B never got ready"); return; }
        me.LookYaw = -Mathf.Pi / 2;   // walks along +X, across B's view
        await Seconds(0.3);
        _items.UseSlot(me, 0);
        Expect(await Until(() => me.InBox, 3), $"A got under its box (held {_items.Inventory.HeldId}, {me.PoseKind}, floor {me.IsOnFloor()}, {me.EnterBox() ?? "enters"})");
        Say("in");
        if (!await Heard("B", "sees", 30)) { Fail("B never saw the box"); return; }

        Input.ActionPress(PlayerInput.MoveForward);
        Expect(await Until(() => TheirVisual() is { Alerts: > 0 }, 10), "A sees the \"!\" over B, who saw it move");
        await Heard("B", "alerted", 15);
        Input.ActionRelease(PlayerInput.MoveForward);
        Say("still");
        if (!await Heard("B", "away", 30)) { Fail("B never looked away"); return; }
        Input.ActionPress(PlayerInput.MoveForward);
        await Seconds(5);
        Input.ActionRelease(PlayerInput.MoveForward);
        Say("walked");
        if (!await Heard("B", "checked", 30)) { Fail("B never checked"); return; }

        // ---- two under one box ----
        Say("share");
        if (!await Heard("B", "under", 30)) { Fail("B never got under"); return; }
        Expect(await Until(() => Copy() is { InBox: true } b && b.RidingWith == Multiplayer.GetUniqueId(), 8), "A sees B under its box");
        var from = me.GlobalPosition;
        Input.ActionPress(PlayerInput.MoveForward);
        await Seconds(4);
        Input.ActionRelease(PlayerInput.MoveForward);
        Say($"carried {MathX.FlatLength(me.GlobalPosition - from):F1}");
        if (!await Heard("B", "rode", 30)) { Fail("B never rode along"); return; }
        _items.UseSlot(me, 0);
        Expect(await Until(() => !me.InBox, 3), $"A came out ({me.PoseKind}, held {_items.Inventory.HeldId}, holstered {_items.Inventory.Holstered}, {me.LeaveBox() ?? "leaves"})");
        Say("out");
        await Heard("B", "gone", 30);
    }

    private async Task RunB(FootPlayer me)
    {
        if (!await Heard("A", "hello", 60)) { Fail("A never said hello"); return; }
        if (!await Until(() => Copy() != null, 20)) { Fail("A is not here"); return; }
        await Seconds(1.0);   // where A stands now, not where it spawned
        var a = Copy()!;
        // 6 m from A, looking at it
        me.GlobalPosition = a.GlobalPosition + new Vector3(1.5f, 0.4f, 6f);
        await Seconds(0.3);
        Face(me, a);
        Say("ready");
        if (!await Heard("A", "in", 30)) { Fail("A never got under"); return; }
        Expect(await Until(() => a.InBox && TheirVisual() is { BoxShowing: true, FeetShowing: true }, 8), "A's copy is a box on two shoes");
        Expect(a.GetNodeOrNull<Label3D>("NameTag") is { Visible: false }, "no name over a still box");
        await Seconds(1.0);
        int before = MyVisual(me)?.Alerts ?? -1;
        Expect(before == 0, $"a still box raises nothing ({before})");
        await ShotOf("B_still");
        var start = a.GlobalPosition;
        double t0 = RealClock.Now;   // A moves in real time; B's game clock runs slow when B cannot keep up
        Say("sees");

        Expect(await Until(() => MyVisual(me) is { Alerts: > 0 }, 10), $"B gets a \"!\" when the box moves in its view ({me.GlobalPosition.DistanceTo(a.GlobalPosition):F1} m, facing {(-me.GlobalBasis.Z).Dot((a.GlobalPosition - me.GlobalPosition).Normalized()):F2})");
        Expect(MyVisual(me)!.MarkShowing, "and it shows");
        await ShotOf("B_alert");
        await Seconds(2.0);
        Face(me, a);
        Expect(a.BoxMoving, "A's copy walks under the box");
        float speed = MathX.FlatLength(a.GlobalPosition - start) / (float)(RealClock.Now - t0);
        Expect(speed > 0.2f && speed <= CardboardBoxRules.WalkSpeed + 0.2f, $"slowly ({speed:F2} m/s)");
        Expect(a.GetNodeOrNull<Label3D>("NameTag") is { Visible: true }, "a moving box has its name");
        await ShotOf("B_walking");
        Say("alerted");
        if (!await Heard("A", "still", 20)) { Fail("A never stopped"); return; }
        Expect(await Until(() => !a.BoxMoving, 8), "A's copy stands still");

        me.LookYaw += Mathf.Pi;
        await Seconds(1.0);
        int away = MyVisual(me)!.Alerts;
        Say("away");
        if (!await Heard("A", "walked", 30)) { Fail("A never walked again"); return; }
        Expect(MyVisual(me)!.Alerts == away, $"no \"!\" with one's back turned ({away} -> {MyVisual(me)!.Alerts})");
        await Until(() => !a.BoxMoving, 8);
        Say("checked");

        // ---- two under one box ----
        if (!await Heard("A", "share", 30)) { Fail("A never offered"); return; }
        me.GlobalPosition = a.GlobalPosition + new Vector3(0, 0.2f, 1.2f);
        await Seconds(0.5);
        Face(me, a);
        Expect(me.TryInteract(), "E at the box");
        Expect(await Until(() => me.RidingWith != 0 && me.InBox, 8), "B is under A's box");
        Say("under");
        if (!await Heard("A", "carried", 30)) { Fail("A never walked us"); return; }
        Expect(await Until(() => me.GlobalPosition.DistanceTo(a.GlobalPosition) < 0.5f, 5), $"B went with A ({me.GlobalPosition.DistanceTo(a.GlobalPosition):F2} m apart)");
        await ShotOf("B_shared");
        Say("rode");
        if (!await Heard("A", "out", 30)) { Fail("A never came out"); return; }
        Expect(await Until(() => !a.InBox && TheirVisual() is { BoxShowing: false }, 8), "A's copy is out, the box gone");
        Expect(await Until(() => me.RidingWith == 0 && !me.InBox, 8), "and so is B");
        Say("gone");
    }

    private static void Face(FootPlayer me, FootPlayer who)
    {
        var to = who.GlobalPosition - me.GlobalPosition;
        me.LookYaw = Mathf.Atan2(-to.X, -to.Z);
        me.LookPitch = -0.15f;
    }

    private async Task ShotOf(string name)
    {
        if (DisplayServer.GetName() == "headless") return;
        await Seconds(0.3);
        GD.Print($"{Log} shot {Shot(name)}");
    }

    private static CardboardBoxVisual? MyVisual(FootPlayer me) => me.GetNodeOrNull<CardboardBoxVisual>("CardboardBox");
    private CardboardBoxVisual? TheirVisual() => Copy()?.GetNodeOrNull<CardboardBoxVisual>("CardboardBox");

    /// <summary>The other player's copy here.</summary>
    private FootPlayer? Copy() => GetTree().GetNodesInGroup(FootPlayer.Group).OfType<FootPlayer>()
        .FirstOrDefault(p => p != Me && !p.IsMultiplayerAuthority() && !p.Npc);
}
