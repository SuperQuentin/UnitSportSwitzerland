using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;

namespace UnitSport.Combat;

/// <summary>
/// <c>--swordnet A|B</c> with <c>--connect</c> (driven by <c>tools/swordnetcheck.sh</c>, #1371): the sword over loopback, through the
/// real paths (the held buttons, the machine, the service, the server's guard).
/// <list type="bullet">
/// <item>A puts a training dummy in front of itself (<c>/dummy</c>); B must see it. A taps the attack three times: B must see A's
/// copy swing, the dummy's hits and its recoil; a held attack must land the charged blow; a dodge moves A and costs stamina.</item>
/// <item>Forged messages: ten dodges announced in one frame and a hit that no swing announced; the server must refuse most of them.</item>
/// <item>A server-run bot with a sword (<c>/bot arm sword</c>, <c>/bot swing</c>) hits the dummy.</item>
/// <item>With PvP on, A walks up to B and hits it: B loses health and is knocked back on its own machine; with PvP off it does not.</item>
/// </list>
/// </summary>
public partial class SwordNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--swordnet");

    private const string Password = "swordnet";
    private readonly List<SwordStrike> _landed = new();
    private readonly List<(long Who, SwordMove Move)> _swung = new();

    public SwordNetProbe(ItemController items) : base(items, "swordnet", "SN", "swordnet_") { }
    public SwordNetProbe() : this(null!) { }

    protected override void Fail(string why) => Expect(false, why);

    /// <summary>
    /// /pvp on|off, until the server says it is so (#1742): the probe's own lines (its step markers and commands) can run
    /// past the server's chat flood gate (a burst of 5, then 0.6 a second), which drops a line without a word, and a
    /// dropped /pvp off left PvP on for the rest of the check, flat or earth alike.
    /// </summary>
    private async Task<bool> SetPvp(bool on)
    {
        string word = on ? "PvP is ON" : "PvP is off";
        for (int tries = 0; tries < 4; tries++)
        {
            int before = _heard.Count;
            Chat.Send(on ? "/pvp on" : "/pvp off");
            if (await Until(() => _heard.Skip(before).Any(l => l.Contains(word, StringComparison.Ordinal)), 3)) return true;
            await Seconds(4.0);   // the gate's pause, and a token back
        }
        return false;
    }

    private static SwordService Svc => SwordService.Instance!;

    public override async void _Ready()
    {
        GameSettings.Current.AutoHolster = false;   // the probes idle for seconds with the sword out (#1369 would put it away)
        _role = Role ?? "A";
        SwordService.Landed += s => _landed.Add(s);
        SwordService.Swung += (who, move) => _swung.Add((who, move));
        if (!await Joined(150, () => SwordService.Instance != null)) { await Finish(0); return; }
        if (_role == "A") { Geometry(); await RunA(Me!); } else await RunB(Me!);
        Release();
        await Finish(3.0);
    }

    /// <summary>The blade's real reach per move, and the trail drawn from the very samples the hits are decided on.</summary>
    private void Geometry()
    {
        foreach (var move in new[] { SwordMove.Slash1, SwordMove.Slash2, SwordMove.Slash3, SwordMove.Slash4, SwordMove.Slash5, SwordMove.Charged, SwordMove.Plunge })
            for (int v = 0; v < 2; v++)
            {
                var t = Items.SwordBlade.Get(move, v, 3);
                GD.Print($"{Log} reach {move} set{v}: {t.Reach:F2} m from the body's axis, {t.Forward:F2} m straight ahead (window {t.From:F2}-{t.To:F2})");
                // the ribbon's tip edge is the blade's tip at each sample, pinned: the first vertex pair is exactly the first sample
                var mesh = Items.SwordTrails.Get(move, v, 3);
                var verts = mesh.SurfaceGetArrays(0)[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                Expect(verts.Length == Items.SwordBlade.Count * 2 && verts[1].IsEqualApprox(t.Tip[0]), $"the {move} set{v} trail starts on the blade's tip sample");
            }
        Expect(Items.SwordBlade.Get(SwordMove.Slash4, 0, 3).Reach > Items.SwordBlade.Get(SwordMove.Slash1, 0, 3).Reach, "the thrust reaches further than the diagonal slash");
        Expect(Items.SwordBlade.Get(SwordMove.Slash4, 1, 3).Reach > Items.SwordBlade.Get(SwordMove.Slash2, 1, 3).Reach, "the thrust reaches further than the backhand");
    }

    // ---- A: the swinger ---------------------------------------------------------------------------------------

    private async Task RunA(FootPlayer me)
    {
        bool ready = false;
        for (int i = 0; i < 40 && !ready; i++)
        {
            Say("hello");
            ready = await Heard("B", "ready", 3);
        }
        if (!ready) { Fail("B never got ready"); return; }
        _items.Inventory.Put(0, new ItemStack(ItemId.Sword, 1));
        _items.Inventory.Select(0);
        if (!await LogIn(Password)) return;
        if (!Expect2(await Until(() => me.Sword.Drawn, 5), "the sword is drawn")) return;

        Chat!.Send("/dummy");
        if (!Expect2(await Until(() => Svc.Dummies.Count == 1, 10), "A's /dummy stands in front of it")) return;
        var dummy = Svc.Dummies.Values.First();
        me.LookYaw = me.Rotation.Y;
        Say("dummy");
        // the dummy stands 2.6 m off: a swing's lunge (at most 1.2 m) and the blade's reach cannot cover that, so step up first (a miss from there is the point of the far test below)
        Input.ActionPress(PlayerInput.MoveForward);
        await Seconds(0.55);
        Input.ActionRelease(PlayerInput.MoveForward);
        await Seconds(0.5);

        // three taps, in the rhythm: the first three swings of the combo
        int before = _landed.Count;
        for (int i = 0; i < 3; i++)
        {
            await Tap(PlayerInput.UseItem);
            await Seconds(0.64);
        }
        await Until(() => _landed.Count >= before + 3, 5);
        var moves = _landed.Skip(before).Where(s => s.Kind == SwordTargetKind.Dummy).Select(s => s.Move).ToList();
        GD.Print($"{Log} combo landed {string.Join(",", moves)}; dummy hp {dummy.Hp}");
        Expect(moves.Count >= 3 && moves[0] == SwordMove.Slash1 && moves[1] == SwordMove.Slash2 && moves[2] == SwordMove.Slash3, "the first three swings of the combo land in order");
        Expect(dummy.Hp < SwordService.DummyHp - 30f, "the dummy lost health");
        GD.Print($"{Log} owner hand audit: the old hand frame was up to {me.HandBoneMaxDeg:F1} degrees off the skinned hand bone, its guessed socket up to {me.HandSocketMaxCm:F1} cm off the ring centre");
        Say("combo");
        await Seconds(1.0);

        // held after a swing: the charged blow
        before = _landed.Count;
        Input.ActionPress(PlayerInput.UseItem);
        await Seconds(1.5);
        Input.ActionRelease(PlayerInput.UseItem);
        await Until(() => _landed.Skip(before).Any(s => s.Move == SwordMove.Charged), 3);
        Expect(_landed.Skip(before).Any(s => s.Move == SwordMove.Charged), "a held attack lands the charged blow");
        float stamina = me.Sword.Machine.Stamina.Points;
        Expect(stamina < SwordStamina.Max, $"the charged blow cost stamina ({stamina:F0})");
        Say("charged");
        await Seconds(0.8);

        // a dodge: moves the body, costs stamina
        var from = me.GlobalPosition;
        await Tap(PlayerInput.SwordDodge);
        Expect(await Until(() => me.Sword.Machine.Move == SwordMove.Dodge, 1), "the dodge button starts a dodge");
        await Seconds(0.5);
        float moved = (me.GlobalPosition - from).Length();
        Expect(moved > 0.8f, $"the dodge carried A {moved:F1} m");
        Say("dodged");
        await Seconds(1.0);

        // forged: ten dodges in one frame, and a hit nobody swung
        for (int i = 0; i < 10; i++) Svc.SendAct(SwordMove.Dodge, 0f);
        int dodges = _landed.Count;
        for (int i = 0; i < 5; i++) Svc.SendHit(SwordMove.Slash1, SwordTargetKind.Dummy, dummy.Id);
        await Seconds(1.5);
        Expect(_landed.Count == dodges, "a hit no swing announced is refused");
        Say("forged");
        await Seconds(1.5);

        // out of the blade's reach: backed off 4 m from the dummy, a swing is a clean miss (the lunge is capped at 1.2 m), and a forged act and hit are refused
        Input.ActionPress(PlayerInput.MoveBack);
        await Seconds(1.2);
        Input.ActionRelease(PlayerInput.MoveBack);
        await Seconds(0.4);
        float away = (dummy.GlobalPosition - me.GlobalPosition).Length();
        GD.Print($"{Log} {away:F1} m from the dummy");
        Expect(away > 3.2f, $"A stands out of reach ({away:F1} m)");
        me.LookYaw = Mathf.Atan2(-(dummy.GlobalPosition.X - me.GlobalPosition.X), -(dummy.GlobalPosition.Z - me.GlobalPosition.Z));
        before = _landed.Count;
        Say("far");
        for (int i = 0; i < 2; i++)
        {
            await Tap(PlayerInput.UseItem);
            await Seconds(0.66);
        }
        await Seconds(0.6);
        Expect(_landed.Count == before, "a swing that cannot touch the dummy lands nothing");
        Svc.SendAct(SwordMove.Slash1, me.Rotation.Y, 0);
        Svc.SendHit(SwordMove.Slash1, SwordTargetKind.Dummy, dummy.Id);
        await Seconds(1.0);
        Expect(_landed.Count == before, "a forged hit from 3 m is refused");
        Say("missdone");
        await Seconds(1.0);
        await WalkTo(me, 2.0f, dummy.GlobalPosition);

        // a server-run bot with a sword swings at the dummy
        Chat.Send("/bot add 1");
        await Seconds(1.0);
        Chat.Send("/bot arm sword");
        await Seconds(0.5);
        before = _landed.Count;
        Chat.Send("/bot swing");
        Expect(await Until(() => _landed.Skip(before).Any(s => s.Attacker < 0 && s.Kind == SwordTargetKind.Dummy), 8), "a bot's sword hits the dummy");
        Say("bot");
        Chat.Send("/bot clear");
        await Seconds(1.0);

        // PvP on: A walks up to B and hits it
        if (!await SetPvp(true)) { Fail("the server never turned PvP on"); return; }
        await WalkTo(me, 1.9f);
        Say("close");
        await Seconds(0.5);
        before = _landed.Count;
        for (int i = 0; i < 2; i++)
        {
            await Tap(PlayerInput.UseItem);
            await Seconds(0.66);
        }
        await Until(() => _landed.Skip(before).Any(s => s.Kind == SwordTargetKind.Body), 4);
        Expect(_landed.Skip(before).Any(s => s.Kind == SwordTargetKind.Body), "with PvP on a blow lands on B");
        Say("pvp");
        if (!await Heard("B", "hurt", 15)) Fail("B never reported the hit");

        // PvP off: the same blow does nothing to a player
        if (!await SetPvp(false)) { Fail("the server never turned PvP off"); return; }
        await WalkTo(me, 1.9f);
        before = _landed.Count;
        for (int i = 0; i < 3; i++)
        {
            await Tap(PlayerInput.UseItem);
            await Seconds(0.66);
        }
        await Seconds(1.0);
        Expect(!_landed.Skip(before).Any(s => s.Kind == SwordTargetKind.Body), "with PvP off a blow does not land on B");
        Say("off");
        if (!await Heard("B", "done", 20)) Fail("B never finished");
    }

    // ---- B: the one who watches --------------------------------------------------------------------------------

    private async Task RunB(FootPlayer me)
    {
        if (!await Heard("A", "hello", 60)) { Fail("A never said hello"); return; }
        Say("ready");
        if (!await Heard("A", "dummy", 60)) { Fail("A never put the dummy down"); return; }
        Expect(Svc.Dummies.Count == 1, "B sees A's dummy");
        var dummy = Svc.Dummies.Values.FirstOrDefault();
        if (dummy == null) { Fail("no dummy"); return; }

        // windowed (SHOTS=1): B looks at the dummy and takes a picture of A's copy mid-swing, and of the dummy's recoil
        var look = dummy.GlobalPosition - me.GlobalPosition;
        me.LookYaw = Mathf.Atan2(-look.X, -look.Z);
        bool windowed = DisplayServer.GetName() != "headless";
        Expect2(await Until(() => Copy() is { Sword.Shown: not SwordMove.None }, 20), "A's copy swings (its sword is drawn turning)");
        if (windowed) { await Seconds(0.05); GD.Print($"{Log} shot {Shot("B_swing")}"); await RemoteGripShots(me); }
        float lean = 0f;
        Expect2(await Until(() => (lean = Mathf.Max(lean, dummy.Lean)) > 0.1f, 20), $"the dummy recoils on B's screen (lean {lean:F2})");
        if (windowed) GD.Print($"{Log} shot {Shot("B_recoil")}");
        Expect(await Until(() => _swung.Count(s => s.Move is >= SwordMove.Slash1 and <= SwordMove.Slash3) >= 3, 20), "B was told of A's three swings");
        Expect(await Until(() => dummy.Blows >= 3, 20), $"B saw the dummy take three blows ({dummy.Blows})");
        if (!await Heard("A", "combo", 30)) { Fail("A never finished the combo"); return; }
        Expect(dummy.Hp < SwordService.DummyHp, $"the dummy's health fell on B's screen ({dummy.Hp:F0})");
        // the remote copy's hand: the sword sits in the closed fist by the skinned hand's own frame, and the old frame was this far off it
        if (Copy() is { } seen)
            GD.Print($"{Log} remote hand audit: the old hand frame was up to {seen.HandBoneMaxDeg:F1} degrees off the skinned hand bone, its guessed socket up to {seen.HandSocketMaxCm:F1} cm off the ring centre");

        if (!await Heard("A", "charged", 40)) { Fail("A never charged"); return; }
        Expect(_swung.Any(s => s.Move == SwordMove.Charge), "B saw the wind-up");
        Expect(_landed.Any(s => s.Move == SwordMove.Charged), "B saw the charged blow land");
        Expect(_swung.Any(s => s.Move == SwordMove.Charged), "B was told of the charged blow");

        if (!await Heard("A", "dodged", 40)) { Fail("A never dodged"); return; }
        Expect(_swung.Any(s => s.Move == SwordMove.Dodge), "B saw A dodge");

        int dodgesBefore = _swung.Count(s => s.Move == SwordMove.Dodge);
        if (!await Heard("A", "forged", 40)) { Fail("A never forged"); return; }
        int forged = _swung.Count(s => s.Move == SwordMove.Dodge) - dodgesBefore;
        GD.Print($"{Log} {forged} of 10 forged dodges came through");
        Expect(forged < 10, $"the server's stamina refused some of ten dodges in a frame (took {forged})");

        int landedBefore = 0;
        if (!await Heard("A", "far", 60)) { Fail("A never backed off"); return; }
        landedBefore = _landed.Count;
        if (!await Heard("A", "missdone", 60)) { Fail("A never finished the misses"); return; }
        Expect(_landed.Count == landedBefore, "B saw no blow land while A swung out of reach and forged a hit");
        if (!await Heard("A", "bot", 60)) { Fail("A never saw the bot"); return; }
        Expect(_landed.Any(s => s.Attacker < 0 && s.Kind == SwordTargetKind.Dummy), "B saw the bot's blow on the dummy");

        // PvP: hit on this body, with a push
        if (!await Heard("A", "close", 60)) { Fail("A never came close"); return; }
        float healthBefore = me.Health;
        var startAt = me.GlobalPosition;
        if (!await Heard("A", "pvp", 30)) { Fail("A never hit"); return; }
        Expect2(await Until(() => me.Health < healthBefore - 5f, 8), $"a blow with PvP on hurts B ({healthBefore:F0} -> {me.Health:F0})");
        Expect(await Until(() => (me.GlobalPosition - startAt).Length() > 0.4f, 3), $"the blow knocked B back ({(me.GlobalPosition - startAt).Length():F1} m)");
        Expect(_landed.Any(s => s.Kind == SwordTargetKind.Body), "B heard the blow land on its own body");
        Say("hurt");

        // PvP off: nothing more
        float after = me.Health;
        if (!await Heard("A", "off", 40)) { Fail("A never finished"); return; }
        Expect(me.Health >= after - 0.01f, $"with PvP off the blows do nothing ({after:F0} -> {me.Health:F0})");
        Say("done");
    }

    // ---- helpers -----------------------------------------------------------------------------------------------

    private async Task Tap(string action)
    {
        Input.ActionPress(action);
        await Seconds(0.07);
        Input.ActionRelease(action);
    }

    /// <summary>Walks towards the other player's copy until within <paramref name="metres"/>, facing it.</summary>
    private async Task WalkTo(FootPlayer me, float metres, Vector3? at = null)
    {
        for (int i = 0; i < 120; i++)
        {
            if (at == null && Copy() is not { } other) break;
            var d = (at ?? Copy()!.GlobalPosition) - me.GlobalPosition;
            d.Y = 0;
            me.LookYaw = Mathf.Atan2(-d.X, -d.Z);
            if (d.Length() <= metres) break;
            Input.ActionPress(PlayerInput.MoveForward);
            await Seconds(0.05);
        }
        Input.ActionRelease(PlayerInput.MoveForward);
        await Seconds(0.2);
    }

    /// <summary>Windowed B: close-ups of A's copy's hand with the sword, from the posed remote figure (palm, back, thumb, below), over the next swing.</summary>
    private async Task RemoteGripShots(FootPlayer me)
    {
        string[] names = { "palm", "back", "thumb", "below" };
        for (int v = 0; v < 4; v++)
        {
            for (int f = 0; f < 18; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (Copy() is not { GripLocal: { } g } a || me.CameraOrNull is not { } cam) return;
            var target = a.GlobalTransform * g.Origin;
            var right = a.GlobalTransform.Basis.X.Normalized();
            var fwd = -a.GlobalTransform.Basis.Z.Normalized();
            var from = v switch { 0 => target - right * 0.5f, 1 => target + right * 0.5f, 2 => target + fwd * 0.5f, _ => target + Vector3.Down * 0.5f + fwd * 0.1f };
            var z = (from - target).Normalized();
            var up = Mathf.Abs(z.Y) > 0.95f ? fwd : Vector3.Up;
            var x = up.Cross(z).Normalized();
            cam.GlobalTransform = new Transform3D(new Basis(x, z.Cross(x), z), from);
            await ToSignal(RenderingServer.Singleton, RenderingServerInstance.SignalName.FramePostDraw);
            GD.Print($"{Log} shot {Shot("B_remote_grip_" + names[v])}");
        }
    }

    private static void Release()
    {
        foreach (var a in new[] { PlayerInput.UseItem, PlayerInput.SwordDodge, PlayerInput.MoveForward })
            Input.ActionRelease(a);
    }

    private bool Expect2(bool ok, string what)
    {
        Expect(ok, what);
        return ok;
    }

    /// <summary>The other player's copy here.</summary>
    private FootPlayer? Copy()
    {
        foreach (var s in PlayerSnapshot.Of(GetTree()))
            if (s.Player != Me && !s.Player.IsMultiplayerAuthority() && !s.Player.Npc && !s.Player.Bot) return s.Player;
        return null;
    }
}
