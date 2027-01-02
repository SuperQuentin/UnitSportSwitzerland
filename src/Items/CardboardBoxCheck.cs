using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Items;

/// <summary>
/// <c>--boxcheck [shots]</c> (offline, <c>--systems ui,physics</c>: the flat fixture): the cardboard box (#3294)
/// through the real item path. Use gets under it, only the box and the shoes show, the walk is slow, nothing else
/// works, Jump, Use and another slot take it off. With <c>shots</c> (windowed) it saves test_output/box_*.png.
/// </summary>
public partial class CardboardBoxCheck : Node
{
    public static bool Requested => Array.IndexOf(OS.GetCmdlineUserArgs(), "--boxcheck") >= 0;
    private static bool Shots => OS.GetCmdlineUserArgs().Contains("shots");

    private readonly ItemController _items;
    private int _failures;

    public CardboardBoxCheck(ItemController items) => _items = items;
    public CardboardBoxCheck() : this(null!) { }

    private FootPlayer? Me => GetViewport().GetCamera3D()?.GetParent() as FootPlayer;

    public static void Stock(Inventory inv)
    {
        inv.Put(0, new ItemStack(ItemId.CardboardBox, 1));
        inv.Put(1, new ItemStack(ItemId.EnergyBar, 2));
        inv.Select(0);
    }

    public override async void _Ready()
    {
        await Until(() => GetViewport().GetCamera3D() != null, 60);
        await Seconds(2.0);
        if (Me == null) GetParent<Core.ClientWorld>().ToggleMode();
        if (!await Until(() => Me is { } m && m.IsOnFloor(), 120))
        {
            GD.Print("[boxcheck] RESULT: FAILED - no player on the ground");
            GetTree().Quit(1);
            return;
        }
        await Seconds(0.5);
        try { await Run(Me!); }
        catch (Exception e) { Expect(false, $"threw: {e.Message}"); }
        GD.Print(_failures == 0 ? "[boxcheck] RESULT: ok" : $"[boxcheck] RESULT: FAILED ({_failures})");
        await Seconds(0.3);
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }

    private async Task Run(FootPlayer me)
    {
        var visual = me.GetNodeOrNull<CardboardBoxVisual>("CardboardBox");
        Expect(visual != null, "the player carries the box's visual");
        if (Shots)   // away from the fire at the spawn and its smoke
        {
            me.GlobalPosition += new Vector3(-30, 0.3f, 12);
            await Seconds(0.5);
            Expect(await Until(() => me.IsOnFloor(), 10), "on the ground, clear of the camp");
        }
        var walk = Vector3.Zero;
        bool jump = false;
        // walk and jump by intent, as a bot would
        me.Npc = true;
        me.WalkControls = () => (walk, false);
        me.FootActions = () => (jump, false, false);

        _items.Inventory.Select(0);
        await Seconds(0.3);
        Expect(!me.InBox, "holding the box is not being under it");
        if (Shots) await Pictures(me, "held", thirdOnly: false);
        _items.Inventory.Select(0);
        _items.UseSlot(me, 0);
        Expect(await Until(() => me.InBox && me.Boxed, 2), "Use gets under it");
        await Seconds(0.3);
        Expect(visual!.BoxShowing && visual.FeetShowing, "the box and the shoes show");
        Expect(me.BodyHeight <= CardboardBoxRules.BodyHeight + 0.01f && !me.CanEmote && !me.BoxMoving, $"crouched ({me.BodyHeight:F2} m), still, no dancing");
        if (Shots) await Pictures(me, "closed", thirdOnly: false);

        walk = new Vector3(0, 0, -1);
        var from = me.GlobalPosition;
        await Seconds(2.0);
        float speed = MathX.FlatLength(me.Velocity);
        Expect(me.BoxMoving && speed > 0.5f && speed <= CardboardBoxRules.WalkSpeed + 0.05f, $"a slow walk ({speed:F2} m/s, {from.DistanceTo(me.GlobalPosition):F1} m)");
        if (Shots) await Pictures(me, "walking", thirdOnly: false);
        walk = Vector3.Zero;
        Expect(await Until(() => !me.BoxMoving, 2), "stops, and is still");

        _items.UseSlot(me, 1);
        await Seconds(0.3);
        Expect(_items.Inventory[1].Count == 2 && me.InBox, "nothing else works from under it");

        jump = true;
        Expect(await Until(() => !me.InBox, 2), "Jump comes out");
        float highest = me.GlobalPosition.Y;
        await Until(() => { highest = Mathf.Max(highest, me.GlobalPosition.Y); return false; }, 0.5);
        Expect(highest - from.Y < 0.2f, $"and that press does not jump ({highest - from.Y:F2} m)");
        jump = false;
        await Seconds(0.3);
        Expect(me.BodyHeight > 1.7f && !visual.BoxShowing && me.CanEmote, "standing again, the box gone");

        _items.UseSlot(me, 0);
        Expect(await Until(() => me.InBox, 2), "under it again");
        _items.UseSlot(me, 0);
        Expect(await Until(() => !me.InBox, 2), "Use comes out");

        // a body resting a hair inside the floor, as the solver leaves it: that floor is no ceiling
        _items.UseSlot(me, 0);
        await Until(() => me.InBox, 2);
        me.GlobalPosition += Vector3.Down * 0.002f;
        _items.UseSlot(me, 0);
        Expect(!me.InBox, "stands up with its feet a hair inside the floor");
        await Seconds(0.3);

        _items.UseSlot(me, 0);
        await Until(() => me.InBox, 2);
        _items.Inventory.Select(1);
        Expect(await Until(() => !me.InBox, 2), "another item in hand takes it off");
        _items.Inventory.Select(0);
    }

    /// <summary>Windowed: the box from the eye and from two sides behind.</summary>
    private async Task Pictures(FootPlayer me, string name, bool thirdOnly)
    {
        if (DisplayServer.GetName() == "headless") return;
        me.ShowThirdPerson(true);
        foreach (var (label, yaw) in new[] { ("behind", 0f), ("front", Mathf.Pi), ("side", Mathf.Pi / 2) })
        {
            me.LookYaw = me.Rotation.Y + yaw;
            me.LookPitch = -0.18f;
            await Seconds(0.8);
            Shot($"{name}_{label}");
        }
        me.ShowThirdPerson(false);
        me.LookYaw = me.Rotation.Y;
        me.LookPitch = -0.05f;
        await Seconds(0.8);
        Shot($"{name}_first");
        me.ShowThirdPerson(true);
        me.LookPitch = -0.2f;
    }

    private void Shot(string name)
    {
        var dir = ProjectSettings.GlobalizePath("res://test_output");
        System.IO.Directory.CreateDirectory(dir);
        GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(dir, $"box_{name}.png"));
    }

    private async Task<bool> Until(Func<bool> condition, double seconds)
    {
        double end = GameClock.Now + seconds;
        while (!condition())
        {
            if (GameClock.Now > end) return false;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        return true;
    }

    private async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    private void Expect(bool ok, string what)
    {
        GD.Print($"[boxcheck] {(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) _failures++;
    }
}
