using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Items;

/// <summary>
/// <c>--ballooncheck [shots]</c> (#3293, offline, flat fixture): through the real item path, a balloon on oneself all the way up
/// (the pop, a landing with nothing pressed), the cooldown, a cut with Jump and the parachute, a teleport and a death in mid
/// flight, and a bot lifted and let go. <c>shots</c> saves pictures to <c>test_output/balloon_*.png</c>.
/// </summary>
public partial class BalloonCheck : ChatProbe
{
    public static bool Requested => Array.IndexOf(OS.GetCmdlineUserArgs(), "--ballooncheck") >= 0;
    private static bool Shots => OS.GetCmdlineUserArgs().Contains("shots");

    public BalloonCheck(ItemController items) : base(items, "ballooncheck", shots: "balloon_") { }
    public BalloonCheck() : this(null!) { }

    public override async void _Ready()
    {
        GD.Print($"{Log} start");
        await Seconds(2);
        GD.Print($"{Log} on foot: {Me != null}");
        if (Me == null) GetParent<ClientWorld>().ToggleMode();
        if (!await Until(() => Me is { } m && m.IsOnFloor() && Balloons.Instance != null, 120)) { Fail("no player on the ground"); return; }
        GD.Print($"{Log} standing");
        await Seconds(1);
        try
        {
            if (OS.GetCmdlineUserArgs().Contains("lake")) await IntoShallows(Me!);
            else if (OS.GetCmdlineUserArgs().Contains("held")) await HeldCloseUp(Me!);
            else if (OS.GetCmdlineUserArgs().Contains("real")) await RealPlace(Me!);
            else await Run(Me!, Balloons.Instance!);
        }
        catch (Exception e) { Expect(false, $"threw: {e}"); }
        await Finish(0.3);
    }

    private int Give()
    {
        if (SlotOf(ItemId.SkyBalloon) < 0) _items.Give(new ItemStack(ItemId.SkyBalloon, 1));
        int slot = SlotOf(ItemId.SkyBalloon);
        _items.Inventory.Select(slot);
        return slot;
    }

    private async Task Run(FootPlayer me, Balloons balloons)
    {
        _items.Inventory.Put(0, new ItemStack(ItemId.SkyBalloon, 1));
        float ground = me.GlobalPosition.Y, health = me.Health;
        float Up(FootPlayer p) => p.GlobalPosition.Y - ground;

        // ---- on oneself, to the top ---------------------------------------------------------------
        int slot = Give();
        await Seconds(0.3);
        _items.UseSlot(me, slot);
        Expect(me.BalloonState == FootPlayer.BalloonFilling && CountOf(ItemId.SkyBalloon) == 0, $"tied to myself, the item spent ({balloons.LastAnswer})");
        await Seconds(1.2);
        Expect(Up(me) is > 0.05f and < 1f, $"filling: the feet just off the ground ({Up(me):F2} m)");
        Expect(me.GetNodeOrNull<BalloonRig>(BalloonRig.NodeName) != null && me.PoseKind == FootPlayer.PoseHang, "hanging under a balloon");
        if (Shots) { me.LookPitch = 0.15f; await Seconds(0.4); Shot("inflating"); }
        // something else taken in hand meanwhile: both hands stay on the bar, the item is put away
        _items.Give(new ItemStack(ItemId.WaterBottle, 1));
        _items.Inventory.Select(SlotOf(ItemId.WaterBottle));
        Expect(await Until(() => me.BalloonState == FootPlayer.BalloonRising, 3), "yanked");
        var held = me.GetNodeOrNull<HeldItemVisual>("HeldItem");
        Expect(held != null && me.HeldItemId == (int)ItemId.WaterBottle && !held.GetChildren().OfType<MeshInstance3D>().Any(m => m.IsVisibleInTree()),
            "no item in the hands that hold the bar");
        Expect(await Until(() => Up(me) > 60, 8), $"rising ({Up(me):F0} m)");
        if (Shots) { me.LookPitch = 0.1f; await Seconds(0.1); Shot("rising"); me.LookPitch = 0.9f; await Seconds(0.3); Shot("rising_up"); me.LookPitch = 0.1f; }
        if (Shots) { await Until(() => Up(me) > 600, 30); me.LookPitch = -0.35f; await Seconds(0.3); Shot("high"); me.LookPitch = 0.1f; }
        float top = 0;
        Expect(await Until(() => { top = Mathf.Max(top, Up(me)); return me.BalloonState == FootPlayer.BalloonNone; }, 40), "it popped");
        Expect(top > BalloonRules.TopM - 5, $"at the top: {top:F0} m");
        if (Shots) { await Seconds(0.15); Shot("pop"); }
        Expect(await Until(() => me.IsOnFloor() && me.Velocity.Y > -1f, 60), $"down again ({Up(me):F1} m)");
        await Seconds(0.5);
        Expect(!me.KnockedOut && me.Health >= health - 0.01f, $"landed alive with nothing pressed ({health:F0} -> {me.Health:F0})");
        Expect(await Until(() => !me.HasNode(BalloonRig.NodeName), 6), "the balloon is gone");

        // ---- not again so soon ----------------------------------------------------------------------
        slot = Give();
        _items.UseSlot(me, slot);
        Expect(balloons.LastAnswer == BalloonRefusal.Cooldown && CountOf(ItemId.SkyBalloon) == 1 && me.BalloonState == 0,
            $"refused for the cooldown, the item kept ({balloons.LastAnswer})");

        // ---- cut with Jump, then the base jump ----------------------------------------------------
        balloons.ForgetCooldown(1);
        _items.UseSlot(me, slot);
        Expect(await Until(() => Up(me) > 120, 12), "up again");
        await Press(PlayerInput.Jump);
        Expect(me.BalloonState == 0, "Jump cut the line");
        float cut = Up(me);
        await Seconds(1.5);
        Expect(Up(me) < cut, $"falling after the cut ({cut:F0} -> {Up(me):F0} m)");
        await Press(PlayerInput.Jump);
        Expect(await Until(() => me.Ride != RideKind.OnFoot, 3), $"Jump again: the base jump opens ({me.Ride})");
        Expect(await Until(() => me.Ride == RideKind.OnFoot && me.IsOnFloor(), 90), $"down from the base jump ({Up(me):F1} m)");
        Expect(!me.KnockedOut && me.Health >= health - 0.01f, $"that landing did not hurt either ({me.Health:F0})");

        // ---- moved away, and dying, in mid flight ----------------------------------------------------
        balloons.ForgetCooldown(1);
        _items.UseSlot(me, Give());
        await Until(() => Up(me) > 30, 10);
        me.GlobalPosition = new Vector3(me.GlobalPosition.X + 200, ground + 2, me.GlobalPosition.Z);
        Expect(await Until(() => me.BalloonState == 0, 1), "a teleport takes the balloon off");
        Expect(await Until(() => me.IsOnFloor(), 10), "standing where the teleport put me");

        balloons.ForgetCooldown(1);
        _items.UseSlot(me, Give());
        await Until(() => Up(me) > 30, 10);
        me.TakeDamage(1000, 0, DamageCause.Crash);
        Expect(await Until(() => me.BalloonState == 0, 1), "death takes the balloon off");
        Expect(await Until(() => !me.KnockedOut && me.IsOnFloor(), 30), "back on my feet");

        // ---- a bot ------------------------------------------------------------------------------------
        if (Bots.BotDirector.Instance is not { } director) { Expect(false, "no bot director offline"); return; }
        await Seconds(1);
        var ahead = (-me.Camera.GlobalTransform.Basis.Z with { Y = 0 }).Normalized();
        var spot = me.Origin!.ToGlobal(me.GlobalPosition + ahead * 2f);
        var bot = director.Add(spot, me.Rotation.Y, Bots.BotProfile.For(3293, 0, Bots.BotDifficulty.Normal));
        if (bot == null || !await Until(() => bot.Body.IsOnFloor(), 20)) { Expect(false, "no bot on the ground"); return; }
        bot.Body.GlobalPosition = me.GlobalPosition + ahead * 2f;
        await Seconds(0.3);
        Expect(Balloons.Target(me).Body == bot.Body, "the bot in front is who it would go to");
        float floor = bot.Body.GlobalPosition.Y;
        _items.UseSlot(me, Give());
        Expect(bot.Body.BalloonState != 0 && me.BalloonState == 0, $"tied to the bot, not to me ({balloons.LastAnswer})");
        if (Shots) { me.LookPitch = 0.1f; await Seconds(1.6); Shot("bot_inflating"); me.LookPitch = 0.75f; await Seconds(1.1); Shot("bot_rising"); }
        Expect(await Until(() => bot.Body.GlobalPosition.Y - floor > 40, 10), "the bot rises");
        bot.Body.CutBalloon();
        float best = bot.Body.Health;
        Expect(await Until(() => bot.Body.IsOnFloor(), 30), "the bot comes down");
        await Seconds(0.3);
        Expect(!bot.Body.KnockedOut && bot.Body.Health >= best - 0.01f, $"the bot lands alive ({bot.Body.Health:F0})");
    }

    /// <summary>
    /// <c>--ballooncheck lake</c> (<c>--chunks fixture:lake</c>): after a balloon <see cref="FootPlayer.SoftLanding"/> holds, and a
    /// fall into water too shallow to brake it does not hurt. The first fall, without it, shows that the spot does.
    /// </summary>
    private async Task IntoShallows(FootPlayer me)
    {
        float dx = 1f;
        while (dx < 200f && Terrain.Fixture.Lake.Level - Terrain.Fixture.Lake.Ground(Terrain.Fixture.Lake.ShoreX + dx, 0) < 0.8) dx += 0.5f;
        var over = me.Origin!.ToGlobal(me.GlobalPosition + new Vector3((float)Terrain.Fixture.Lake.ShoreX + dx, 0, 0));

        async Task<float> Fall(bool soft)
        {
            me.GlobalPosition = me.Origin!.ToWorld(over) with { Y = (float)Terrain.Fixture.Lake.Level + 60f };
            me.Velocity = Vector3.Zero;
            me.SoftLanding = soft;
            float before = me.Health;
            await Seconds(1);   // the floor it left is still what it last reported
            await Until(() => me.IsOnFloor() || me.IsSwimming, 10);
            await Seconds(3);
            return before - me.Health;
        }

        float hurt = await Fall(soft: false);
        Expect(hurt > 5f, $"a 60 m fall into shallow water hurts ({hurt:F0})");
        await Until(() => !me.KnockedOut, 30);
        float after = await Fall(soft: true);
        Expect(after < 0.01f && !me.KnockedOut, $"the same fall after a balloon does not ({after:F0})");
    }

    /// <summary><c>--ballooncheck held</c> (windowed): close pictures of the packet in the hand, from three sides.</summary>
    private async Task HeldCloseUp(FootPlayer me)
    {
        _items.Inventory.Put(0, new ItemStack(ItemId.SkyBalloon, 1));
        _items.Inventory.Select(0);
        await Seconds(1.5);
        var mesh = me.GetNodeOrNull<HeldItemVisual>("HeldItem")?.GetChildren().OfType<MeshInstance3D>().FirstOrDefault(m => m.Visible && m.Mesh != null);
        if (mesh == null || me.HeldItemId != (int)ItemId.SkyBalloon) { Expect(false, $"the balloon is not in the hand ({(ItemId)me.HeldItemId})"); return; }
        var camera = new Camera3D { Fov = 40f, Near = 0.02f };
        AddChild(camera);
        var basis = me.GlobalTransform.Basis;
        foreach (var (name, side) in new[] { ("held_side", -basis.X), ("held_front", -basis.Z), ("held_above", new Vector3(0, 1, 0) + basis.Z * 0.6f) })
        {
            camera.GlobalPosition = mesh.GlobalPosition + side.Normalized() * 0.42f + Vector3.Up * 0.08f;
            camera.LookAt(mesh.GlobalPosition);
            camera.Current = true;
            await Seconds(0.3);
            Shot(name);
        }
        camera.QueueFree();
        Expect(true, "pictured");
    }

    /// <summary>
    /// <c>--ballooncheck real [cut]</c> (windowed, built tiles, <c>--at E,N</c>): one flight from where the game starts, pictures at
    /// launch, top and landing, and what happened: the height over the ground, the landing and the health it cost.
    /// <c>cut</c> lets go with Jump 250 m up.
    /// </summary>
    private async Task RealPlace(FootPlayer me)
    {
        string Where(FootPlayer p) => p.Global.Lv95 is var at ? $"LV95 {at.E:F0},{at.N:F0} alt {p.Global.Alt:F0}" : "";
        float Over() => me.Terrain!.TryGetSurface(me.GlobalPosition, out float g) ? me.GlobalPosition.Y - g : float.NaN;
        await Seconds(12);   // the tiles and buildings round the start
        await Until(() => me.IsOnFloor() && me.Velocity.Length() < 0.5f, 60);
        float health = me.Health;
        double altitude = me.Global.Alt;
        GD.Print($"{Log} start {Where(me)}, {Over():F2} m over the ground, floor slope {Mathf.RadToDeg(me.GetFloorNormal().AngleTo(Vector3.Up)):F0} deg");
        me.LookPitch = -0.15f;
        await Seconds(0.5);
        Shot("launch");
        int slot = Give();
        await Seconds(0.3);
        _items.UseSlot(me, slot);
        if (me.BalloonState == 0) { Expect(false, $"not tied: {Balloons.Instance!.LastAnswer}"); return; }
        await Seconds(1.6);
        Shot("filling");
        bool cut = OS.GetCmdlineUserArgs().Contains("cut");
        double top = 0;
        float leastOver = float.MaxValue;
        await Until(() =>
        {
            top = Math.Max(top, me.Global.Alt - altitude);
            if (me.BalloonState == FootPlayer.BalloonRising && me.Global.Alt - altitude > 30) leastOver = Mathf.Min(leastOver, Over());
            return me.BalloonState == 0 || me.Global.Alt - altitude > (cut ? 250 : BalloonRules.TopM - 25);
        }, 60);
        GD.Print($"{Log} up {me.Global.Alt - altitude:F0} m, {Over():F0} m over the ground under me (least {leastOver:F0}) at {Where(me)}");
        me.LookPitch = -0.45f;
        await Seconds(0.05);
        Shot("top");
        var down = new Camera3D { Fov = 100f, Near = 1f, Far = 60000f };
        AddChild(down);
        down.GlobalPosition = me.GlobalPosition + Vector3.Down * 3f;
        down.Rotation = new Vector3(-Mathf.Pi / 2f, 0, 0);
        down.Current = true;
        await Seconds(0.1);
        Shot("top_down");
        down.QueueFree();
        me.Camera.Current = true;
        if (cut) await Press(PlayerInput.Jump);
        else Expect(await Until(() => { top = Math.Max(top, me.Global.Alt - altitude); return me.BalloonState == 0; }, 20), "it popped");
        float fastest = 0;
        bool landed = await Until(() => { fastest = Mathf.Max(fastest, -me.Velocity.Y); return me.IsOnFloor() && me.Velocity.Y > -1f || me.IsSwimming; }, 150);
        float first = health - me.Health;
        GD.Print($"{Log} touched down: {landed}, fastest {fastest:F0} m/s, {Over():F2} m over the ground, slope "
            + $"{Mathf.RadToDeg(me.GetFloorNormal().AngleTo(Vector3.Up)):F0} deg, cost {first:F0}");
        await Seconds(8);   // a steep slope would have it sliding and falling on
        float over = Over();
        var roof = new PhysicsRayQueryParameters3D
        {
            From = me.GlobalPosition + Vector3.Up * 2f, To = me.GlobalPosition + Vector3.Up * 40f, CollideWithAreas = false,
            Exclude = new Godot.Collections.Array<Rid> { me.GetRid() },
        };
        bool under = me.GetWorld3D().DirectSpaceState.IntersectRay(roof).Count > 0;
        GD.Print($"{Log} 8 s later {Where(me)}, {over:F2} m over the ground, moving {me.Velocity.Length():F1} m/s, something overhead: {under}, "
            + $"health {health:F0} -> {me.Health:F0}, knocked out {me.KnockedOut}, swimming {me.IsSwimming}, top {top:F0} m");
        me.LookPitch = -0.35f;
        await Seconds(0.3);
        Shot("landing");
        Expect(landed, "came to the ground");
        Expect(over > -0.5f, $"not through the ground ({over:F2} m)");
        Expect(!me.KnockedOut && me.Health >= health - 0.01f, $"no damage ({health:F0} -> {me.Health:F0})");
    }

    private async Task Press(StringName action)
    {
        Input.ActionPress(action);
        await Seconds(0.15);
        Input.ActionRelease(action);
        await Seconds(0.15);
    }
}
