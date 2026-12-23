using System.Globalization;
using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.PaintArena;

/// <summary>
/// The arena in the sky over the network (#2408 phase 2, step 10; scenarios 1, 8, 9 and 11 of the design), roles of <c>--paintnet</c> run by <c>tools/paintcheck.sh</c>:
/// <c>E F</c> and <c>G H</c> are two matches at once (each pair sees the other at its arena place within 0.3 m and nothing else; H leaves mid-match and,
/// back on the ground, receives neither match; G leaves after it; E and F play to the normal end and are back with pack and cash).
/// <c>K L R</c>: K is killed outright in a match (L stays), and R, K's identity again, wakes at K's start place. <c>M N Q</c>: the server is killed in a
/// match and restarted from <c>user://paint_returns.json</c>, and Q, M's identity again, wakes at M's start place. Pack and cash are checked on each way back.
/// </summary>
public partial class PaintNetProbe
{
    private GlobalPos _home;
    private int _packBefore;

    private static bool IsArenaRole(string role) => role is "E" or "F" or "G" or "H" or "K" or "L" or "R" or "M" or "N" or "Q" or "V" or "W" or "P" or "U" or "X" or "I" or "J" or "Y" or "Z" or "D";
    /// <summary>The bots phase (tools/paintbotcheck.sh, #2590): <c>bq</c> opens alone against bots, <c>bw</c> joins late and leaves.</summary>
    private static bool IsBotRole(string role) => role is "BQ" or "BW" or "BS";

    private async Task ArenaRole()
    {
        Say("ready");
        if (_role is "E" or "F" or "G" or "H") await Twin();
        else if (_role is "K" or "L" or "R") await Killed();
        else if (_role is "V" or "W") await Shots();
        else if (IsFightRole(_role)) await FightRole();
        else if (IsMatchRole(_role)) await MatchRole();
        else await Crashed();
    }

    private async Task Frames2(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    /// <summary>What the renderer has of the arena (for the pictures): its mesh, layers, the camera and the lights.</summary>
    private void DescribeArena()
    {
        var arena = Pm.Arena!;
        var mi = arena.GetNodeOrNull<MeshInstance3D>("Boxes");
        var cam = GetViewport().GetCamera3D();
        GD.Print($"{Log} arena at {arena.GlobalPosition} visible {arena.IsVisibleInTree()}, mesh {(mi == null ? "none" : $"{mi.GetAabb()} layers {mi.Layers} visible {mi.IsVisibleInTree()} material {mi.Mesh?.SurfaceGetMaterial(0)}")}; camera {cam?.GlobalPosition} cull {cam?.CullMask}");
    }

    private new async Task Shot(string name)
    {
        await Frames2(12);
        string dir = ProjectSettings.GlobalizePath("res://test_output/paint_enter");
        System.IO.Directory.CreateDirectory(dir);
        var err = GetViewport().GetTexture().GetImage().SavePng($"{dir}/{name}.png");
        Expect(err == Error.Ok, $"picture {dir}/{name}.png ({err})");
    }

    /// <summary>The pictures: V is windowed, W is its opponent. The arena from a spawn with the other in view, the horizon, the sky, and the way back.</summary>
    private async Task Shots()
    {
        Prepare();
        if (_role == "W")
        {
            if (!await JoinOf("V")) return;
            await InSky("W");
            await SayPlace();
            Expect(await Heard("V", "done", 200), "V has its pictures");
            Command("/paint leave");
            await Back("W");
            return;
        }
        Say("ready");
        Expect(await Heard("W", "ready", 120), "W is on");
        Command("/paint open");
        Expect(await Until(() => S is { Phase: PaintPhase.Lobby } s && s.Opener == Pm.Me, 30), "V opened");
        Say($"open {S!.Id}");
        Expect(await Until(() => S is { PresentCount: 2 }, 90), "W joined");
        await Until(() => false, 1.0);
        Command("/paint start");
        await InSky("V");
        await SayPlace();
        await SeesPartnerAt("W");
        DescribeArena();
        var (yaw, _) = Me!.PaintView;
        void Look(float y, float pitch) => Pm.Play!.Controls = () => new PaintIntent(Vector2.Zero, y, pitch, false, false, false);
        Look(yaw, 0.08f);
        await Shot("1_spawn_other_in_view");
        Look(yaw, 0.30f);
        await Shot("2_horizon");
        Look(yaw, 1.0f);
        await Shot("3_sky");
        Look(yaw + Mathf.Pi, 0.25f);
        await Shot("4_away_from_the_arena");
        Look(yaw, -0.6f);
        await Shot("5_down_the_arena");
        Say("done");
        Command("/paint leave");
        await Back("V");
        await Until(() => false, 2.0);
        await Shot("6_the_return");
    }

    /// <summary>The bodies of other real players this client has been sent.</summary>
    private List<FootPlayer> OtherBodies()
    {
        var list = new List<FootPlayer>();
        if (Pm.GetNodeOrNull("../Players") is not { } players) return list;
        foreach (var c in players.GetChildren())
            if (c is FootPlayer { Npc: false } p && p != Me) list.Add(p);
        return list;
    }

    private static bool Near(GlobalPos a, GlobalPos b, double metres) =>
        a.HorizontalDistanceTo(b) < metres;

    /// <summary>A pack to lend (shells and francs): what must be the same when the match is over.</summary>
    private void Prepare()
    {
        _items.Inventory.Add(ItemId.Shells, 5);
        _items.Inventory.Add(ItemId.Francs, 25);
        _packBefore = PackTotal();
        _home = Me!.Global;
        var (e, n, _) = _home.Lv95;
        GD.Print($"{Log} home {e.ToString("F2", CultureInfo.InvariantCulture)},{n.ToString("F2", CultureInfo.InvariantCulture)} pack {_packBefore}");
    }


    /// <summary>Joins the match <paramref name="opener"/> opened (it says its id): never "any game", which would be another pair's.</summary>
    private async Task<bool> JoinOf(string opener)
    {
        string? o = await HeardStarting(opener, "open ", 400);
        if (o == null) { Fail($"{opener} never opened a match"); return false; }
        Command("/paint join " + o.Split(' ')[1]);
        return true;
    }

    private string Bodies() => string.Join("; ", OtherBodies().Select(b => $"{b.Name} {(b.Visible ? "visible" : "hidden")} {(b.GlobalPosition - Me!.GlobalPosition).Length():F0} m"));

    private bool InArena() => Pm.InMatch && Pm.Arena != null && Me?.PaintMode != null;

    /// <summary>Standing in the arena, in the sky above the spawn: the altitude, the lent pack, and the arena-local place said to the others.</summary>
    private async Task InSky(string what)
    {
        Expect(await Until(InArena, 120), $"{what} sent into the arena");
        if (!InArena()) return;
        Expect(Me!.Global.Alt is > 5500 and < 6500, $"{what} stands in the sky ({Me.Global.Alt:F0} m)");
        Expect(PackTotal() == _items.Inventory.Cash, $"{what}'s pack is lent: only the cash is left ({PackTotal()} = {_items.Inventory.Cash})");
        Expect(Pm.ReturnPlace is { } back && Near(back, _home, 4), $"{what}'s return place is where it stood");
        // nobody asleep lies in the arena (#2408): the sleepers of the ground are not drawn for a body in a match, whatever the frame
        Expect(Sleepers.Instance is not { DrawnCount: > 0 }, $"{what}: no body asleep is drawn in the arena ({Sleepers.Instance?.DrawnCount} drawn of {Sleepers.Instance?.Count})");
    }

    private async Task SayPlace()
    {
        await Until(() => Me!.IsOnFloor() && Me.Velocity.LengthSquared() < 0.01f, 30);
        await Until(() => false, 1.0);
        var l = Pm.Arena!.ToLocal(Me!.GlobalPosition);
        Say(string.Create(CultureInfo.InvariantCulture, $"pos {l.X:F2} {l.Y:F2} {l.Z:F2}"));
    }

    private async Task<bool> SeesPartnerAt(string partner)
    {
        string? p = await HeardStarting(partner, "pos ", 300);
        if (p == null) { Fail($"{partner} never said where it stands"); return false; }
        var v = p.Split(' ');
        var want = Pm.Arena!.ToWorld(new Vector3(float.Parse(v[1], CultureInfo.InvariantCulture), float.Parse(v[2], CultureInfo.InvariantCulture), float.Parse(v[3], CultureInfo.InvariantCulture)));
        bool ok = await Until(() => OtherBodies().Any(b => b.GlobalPosition.DistanceTo(want) < 0.3f), 40);
        Expect(ok, $"{_role} sees {partner} at its arena place within 0.3 m ({string.Join(", ", OtherBodies().Select(b => b.GlobalPosition.DistanceTo(want).ToString("F2", CultureInfo.InvariantCulture)))} m off)");
        return ok;
    }

    /// <summary>Back on the ground: out of the match, at the start place, the pack and cash as they were.</summary>
    private async Task Back(string what)
    {
        Expect(await Until(() => !Pm.InMatch && Me!.PaintMode == null, 120), $"{what} is out of the match");
        Expect(await Until(() => Near(Me!.Global, _home, 6) && Me.Global.Alt < 1500 && Me.IsOnFloor(), 90), $"{what} is back where it started ({Me!.Global.Alt:F0} m)");
        Expect(await Until(() => PackTotal() == _packBefore, 20), $"{what}'s pack and cash are back ({PackTotal()} of {_packBefore})");
    }

    private async Task Twin()
    {
        bool opener = _role is "E" or "G";
        string partner = _role switch { "E" => "F", "F" => "E", "G" => "H", _ => "G" };
        Prepare();
        if (_role == "E") Expect(await Heard("F", "ready", 400) && await Heard("G", "ready", 400) && await Heard("H", "ready", 400), "all four are on");
        if (opener)
        {
            Command("/paint open");
            Expect(await Until(() => S is { Phase: PaintPhase.Lobby } s && s.Opener == Pm.Me, 30), $"{_role} opened");
            Say($"open {S!.Id}");
            Expect(await Until(() => S is { PresentCount: 2 }, 90), "the partner joined");
        }
        else
        {
            if (!await JoinOf(partner)) return;
            Expect(await Until(() => S is { PresentCount: 2 }, 30), $"{_role} joined");
        }
        int id = S!.Id;
        if (opener) { await Until(() => false, 1.0); Command("/paint start"); }

        await InSky(_role);
        await SayPlace();
        if (!await SeesPartnerAt(partner)) return;
        Expect(await UntilHeld(() => OtherBodies().Count == 1, 1.5, 30), $"{_role} is sent the partner's body and nobody else's ({OtherBodies().Count} bodies)");
        Expect(await UntilHeld(() => OtherBodies().All(b => b.PaintGhost), 0.5, 20), $"the partner's body is not solid ({string.Join("; ", OtherBodies().Select(b => b.Name + " ghost " + b.PaintGhost))}; members {string.Join(", ", S!.Present.Select(m => PlayerReplication.NodeName(m.Peer)))}; in match {Pm.InMatch})");

        if (_role == "H")
        {
            // mid-match means Playing: a leave in the countdown cancels the match (below its minimum) and sends G back to the ground with it, which then sees H 1 m away, rightly;
            // on a quick machine (the earth frame) the checks above end inside the countdown's five seconds
            Expect(await Until(() => S is { Phase: PaintPhase.Playing }, 60), "H leaves only once the match is playing");
            Command("/paint leave");
            await Back("H (left mid-match)");
            Expect(await UntilHeld(() => OtherBodies().Count == 0, 1.5, 30), $"H, back on the ground, receives none of the two matches' bodies ({Bodies()})");
            Say("ground");
            await Heard("E", "back", 600);
            return;
        }
        Expect(await Heard("H", "ground", 400), "H reported from the ground");
        if (_role == "G")
        {
            // the match forfeits with one player left: it plays its reveal and results (still in the arena), then the way back
            Expect(await UntilHeld(() => OtherBodies().Count == 0, 1.0, 30), $"G, alone in its match, receives nobody ({Bodies()})");
            await Back("G (its match ended)");
            Say("back");
            return;
        }
        if (_role == "E" && !await SpeedUp(Password)) return;
        // the normal end: the reveal, the results, and out of the arena
        Expect(await Until(() => Told(id, PaintPhase.Reveal), 600), $"{_role} is told the reveal");
        await Back($"{_role} (the match ended)");
        Expect(await Until(() => Told(id, PaintPhase.Results), 120), $"{_role} is told the results");
        if (_role == "E") await SpeedBack();
        Say("back");
        if (_role == "E") Expect(await Heard("F", "back", 120) && await Heard("G", "back", 120), "all are back");
    }

    private async Task Killed()
    {
        if (_role == "R") { await Woke("K", "R"); return; }
        Prepare();
        if (_role == "K")
        {
            Command("/paint open");
            Expect(await Until(() => S is { Phase: PaintPhase.Lobby } s && s.Opener == Pm.Me, 30), "K opened");
            Say($"open {S!.Id}");
            Expect(await Until(() => S is { PresentCount: 2 }, 90), "L joined");
            await Until(() => false, 1.0);
            Command("/paint start");
            await InSky("K");
            Say("in");
            // the process dies in the sky, with no goodbye
            GD.Print($"{Log} RESULT: {(_failures == 0 ? "ok" : $"FAILED ({_failures})")}");
            await Until(() => false, 0.5);
            OS.Kill(OS.GetProcessId());
            await Until(() => false, 30);
            return;
        }
        if (!await JoinOf("K")) return;
        await InSky("L");
        Expect(await Heard("K", "in", 60), "K is in the sky");
        Expect(await Until(() => S is { PresentCount: 1 }, 120), "the server dropped K from the match");
        // K's sleeper lies at its return place on the ground and is sent to nobody who is in a match
        await Until(() => false, 1.5);
        Expect(Sleepers.Instance is { } asleep && !asleep.Shows("PaintK") && asleep.DrawnCount == 0, "K's sleeper was not sent to L, who is in the arena, and none is drawn there");
        Say("kgone");
        // the match goes on without K and ends: L is sent back with its pack
        await Back("L");
        Expect(await Until(() => Sleepers.Instance?.Shows("PaintK") == true && Sleepers.Instance.DrawnCount > 0, 20), "back on the ground, L is told K lies asleep and sees it");
    }

    /// <summary>The identity of a killed process, connected again: it lies at the place it started from, awake, on the ground, with its pack and cash.</summary>
    private async Task Woke(string was, string me)
    {
        var home = (CmdArgs.Value("--painthome") ?? "0,0").Split(',');
        var at = GlobalPos.FromLv95(double.Parse(home[0], CultureInfo.InvariantCulture), double.Parse(home[1], CultureInfo.InvariantCulture), 0);
        Expect(await Until(() => Near(Me!.Global, at, 8) && Me.Global.Alt < 1500, 60), $"{me} ({was}'s identity) woke where {was} started from, not in the sky ({Me!.Global.Alt:F0} m)");
        Expect(!Pm.InMatch && Me.PaintMode == null && Pm.Arena == null, $"{me} is in no match");
        Expect(_items.Inventory.Cash >= 25 && PackTotal() >= 30, $"{me}'s pack and cash are intact ({PackTotal()}, cash {_items.Inventory.Cash})");
        Say("woke");
    }

    private async Task Crashed()
    {
        if (_role == "Q") { await Woke("M", "Q"); return; }
        Prepare();
        if (_role == "M")
        {
            Command("/paint open");
            Expect(await Until(() => S is { Phase: PaintPhase.Lobby } s && s.Opener == Pm.Me, 30), "M opened");
            Say($"open {S!.Id}");
            Expect(await Until(() => S is { PresentCount: 2 }, 90), "N joined");
            await Until(() => false, 1.0);
            Command("/paint start");
        }
        else
        {
            if (!await JoinOf("M")) return;
        }
        await InSky(_role);
        GD.Print($"{Log} in the sky");
        // the script kills the server now: the client lets the arena go on the lost link, with nobody to teleport it
        Expect(await Until(() => !Multiplayer.HasMultiplayerPeer() || Multiplayer.MultiplayerPeer.GetConnectionStatus() != MultiplayerPeer.ConnectionStatus.Connected, 120), $"{_role} lost the server");
        Expect(await Until(() => !Pm.InMatch && Me!.PaintMode == null, 20), $"{_role} let the arena go on the lost link");
    }
}
