using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.PaintArena;

/// <summary>
/// The bots over loopback (#2590, <c>tools/paintbotcheck.sh</c>): <c>BQ</c> opens alone and starts, seven bots fill, and everything is asserted on
/// this REMOTE peer (bodies in the arena in their team's look, moving, firing, painting, diving); <c>BW</c> joins mid-match, takes a bot's seat
/// with full health and tank, and leaves, a bot takes its place; then the results, the rematch lobby without bots, and every bot body gone.
/// </summary>
public partial class PaintNetProbe
{
    private async Task BotRole()
    {
        Say("ready");
        Prepare();
        if (_role == "BQ") await BotHost();
        else if (_role == "BS") await BotPictures();
        else await BotLate();
    }

    private FootPlayer? BodyOf(PaintMember m) => Pm.GetNodeOrNull<FootPlayer>("../Players/" + PlayerReplication.NodeName(m.Peer));

    private async Task BotHost()
    {
        Command("/paint open");
        Expect(await Until(() => S is { Phase: PaintPhase.Lobby } s && s.Opener == Pm.Me, 30), "opened alone");
        Expect(S!.Bots && S.PresentCount == 1, "bots are on by default, and the lobby holds the opener alone");
        Say($"open {S.Id}");
        Expect(await Heard("BW", "ready", 200), "the late joiner is on");
        if (!await SpeedUp(Password)) return;
        Command("/paint start");
        await InSky(_role);
        Expect(await Until(() => S!.PresentCount == 8 && S.Present.Count(m => m.Bot && m.Name != "Bot") == 7, 40), $"seven bots fill ({S!.Present.Count(m => m.Bot)} of {S.PresentCount})");
        Expect(S!.Count(PaintTeam.A) == 4 && S.Count(PaintTeam.B) == 4, "four a team");
        Expect(S.Present.Where(m => m.Bot).All(m => m.Peer < 0 && m.Name.Length > 0 && m.Name != "Bot"), "each bot has a name and no connection");

        var bots = S.Present.Where(m => m.Bot).Select(m => (m.Slot, m.Peer, m.Team)).ToList();
        Expect(await Until(() => bots.All(b => BodyOf(S!.Slot(b.Slot)!) != null && Pm.ViewOf(b.Slot) != null), 40), "all seven have a body and a paint look here");
        foreach (var b in bots)
            Expect(Pm.ViewOf(b.Slot) is { } v && v.Team == b.Team && v.WrongDress(b.Team).Length == 0, $"seat {b.Slot} is dressed as team {b.Team}");
        Expect(await Until(() => S is { Phase: PaintPhase.Playing } && ClockSync.SimNow >= S.PlayingAt, 60), "playing");

        var moved = new float[PaintWire.MaxPlayers];
        var dives = new int[PaintWire.MaxPlayers];
        var last = new Vector3[PaintWire.MaxPlayers];
        var under = new bool[PaintWire.MaxPlayers];
        uint splats0 = Pm.Sync!.Next;
        int[] shots0 = Pm.ShotsSeen.ToArray();
        // stand out of the way in the spawn; watch the others for half the match
        bool joined = false;
        await Until(() =>
        {
            foreach (var b in bots)
            {
                if (S!.Slot(b.Slot) is not { Bot: true } m || BodyOf(m) is not { } body) continue;
                var at = Pm.Arena!.ToLocal(body.GlobalPosition);
                if (last[b.Slot] != default && at.DistanceTo(last[b.Slot]) < 3f) moved[b.Slot] += at.DistanceTo(last[b.Slot]);
                last[b.Slot] = at;
                bool dive = PaintPose.TryUnpack(body.PaintPoseBits, out var pose) && pose.Dive;
                if (dive && !under[b.Slot]) dives[b.Slot]++;
                under[b.Slot] = dive;
            }
            if (!joined && ClockSync.SimNow > S!.PlayingAt + 45) { joined = true; Say("join"); }
            return ClockSync.SimNow > S!.PlayingAt + 100;
        }, 300);

        foreach (var b in bots)
            GD.Print($"{Log} seat {b.Slot} team {b.Team}: moved {moved[b.Slot]:F0} m, shots seen {Pm.ShotsSeen[b.Slot] - shots0[b.Slot]}, dives seen {dives[b.Slot]}");
        var whole = bots.Where(b => S!.Slot(b.Slot) is { Bot: true } m && m.Peer == b.Peer).ToList();
        Expect(whole.All(b => moved[b.Slot] > 20f), $"every bot moves ({string.Join(" ", whole.Select(b => moved[b.Slot].ToString("F0")))} m)");
        Expect(whole.All(b => Pm.ShotsSeen[b.Slot] - shots0[b.Slot] > 5), "every bot's shots are seen here");
        Expect(dives.Sum() >= 3, $"bots are seen diving ({dives.Sum()} times)");
        Expect(Pm.Sync.Next - splats0 > 200, $"paint arrives ({Pm.Sync.Next - splats0} splats)");

        Expect(await Heard("BW", "gone", 200), "the late joiner came and left");
        string? seat = await HeardStarting("BW", "seat ", 5);
        int slot = seat == null ? -1 : int.Parse(seat.Split(' ')[1]);
        Expect(slot >= 0 && await Until(() => S!.Slot(slot) is { Bot: true, Present: true }, 30), $"a bot took the leaver's seat {slot}");
        if (slot >= 0)
        {
            var m = S!.Slot(slot)!;
            Expect(S.Count(PaintTeam.A) == 4 && S.Count(PaintTeam.B) == 4 && m.Team.ToString() == seat!.Split(' ')[2], $"on the same team ({m.Team})");
            Vector3? from = null;
            Expect(await Until(() => S is { Phase: PaintPhase.Playing } && BodyOf(S.Slot(slot)!) is { } body && (from ??= body.GlobalPosition) is { } f && body.GlobalPosition.DistanceTo(f) > 3f, 60),
                "and plays on");
        }

        Expect(await Until(() => S is { Phase: PaintPhase.Results }, 240), "the results");
        var rows = PaintResults.Table(S!, Pm.Me);
        foreach (var r in rows) GD.Print($"{Log} result {r.Team} {r.Name}{(r.Bot ? " [bot]" : "")}: {PaintResults.Metres(r.Painted)} m2, {r.Hits} hits, {r.Downs} splatted");
        Expect(rows.Count == 8 && rows.Count(r => r.Bot) == 7, $"eight rows, seven marked bot ({rows.Count}, {rows.Count(r => r.Bot)})");
        Expect(rows.Where(r => r.Bot).All(r => r.Painted > 0), "every bot painted");
        Expect(rows.Sum(r => r.Hits) > 0, $"bots land hits ({rows.Sum(r => r.Hits)})");
        Expect(await Until(() => S is { Phase: PaintPhase.Lobby, PresentCount: 1 }, 60), "the rematch lobby holds the person alone");
        Expect(await Until(() => bots.All(b => Pm.GetNodeOrNull("../Players/" + PlayerReplication.NodeName(b.Peer)) == null), 30), "and every bot body is gone");
        await SpeedBack();
        Command("/paint leave");
        Expect(await Until(() => S == null && Pm.Games.Count == 0, 20), "left, and the lobby closed");
        Say("done");
    }

    // ---- the pictures (SHOTS=1 tools/paintbotcheck.sh): one windowed client against seven bots, test_output/paint_bots/ ----

    private async Task Snap(string name)
    {
        await Frames(10);
        string dir = ProjectSettings.GlobalizePath("res://test_output/paint_bots");
        System.IO.Directory.CreateDirectory(dir);
        var err = GetViewport().GetTexture().GetImage().SavePng($"{dir}/{name}.png");
        Expect(err == Error.Ok, $"picture {dir}/{name}.png ({err})");
    }

    /// <summary>A picture from a camera of the probe's own at <paramref name="eye"/> looking at <paramref name="at"/> (arena-local).</summary>
    private async Task SnapFrom(string name, Vector3 eye, Vector3 at)
    {
        var mine = GetViewport().GetCamera3D();
        var own = new Camera3D { Environment = ArenaNode.Sky(), Fov = 70f };
        Pm.Arena!.AddChild(own);
        own.GlobalTransform = new Transform3D(Basis.LookingAt((Pm.Arena.ToGlobal(at) - Pm.Arena.ToGlobal(eye)).Normalized(), Vector3.Up), Pm.Arena.ToGlobal(eye));
        own.MakeCurrent();
        await Snap(name);
        mine.MakeCurrent();
        own.QueueFree();
    }

    /// <summary>A place <paramref name="away"/> metres round <paramref name="at"/> and above it with nothing solid in between.</summary>
    private Vector3 ClearEye(Vector3 at, float away)
    {
        var eye = at + Vector3.Up * 3f;
        for (int i = 0; i < 8; i++)
        {
            var side = at + new Vector3(MathF.Cos(i * MathF.Tau / 8) * away, 1.8f, MathF.Sin(i * MathF.Tau / 8) * away);
            if (Pm.Arena!.Layout.Bounds.HasPoint(side) && !Pm.Arena.Layout.Raycast(at, side, out _, out _, out _)) return side;
        }
        return eye;
    }

    /// <summary>The bots this client sees: where each is (arena-local) and its pose.</summary>
    private IEnumerable<(PaintMember Member, Vector3 At, PaintPose Pose)> SeenBots()
    {
        if (S == null || Pm.Arena == null) yield break;
        foreach (var m in S.Present)
            if (m.Bot && BodyOf(m) is { } body && PaintPose.TryUnpack(body.PaintPoseBits, out var pose))
                yield return (m, Pm.Arena.ToLocal(body.GlobalPosition), pose);
    }

    private async Task BotPictures()
    {
        Ui.ActivitiesScreen.Open(Ui.ActivitiesScreen.Tab.Paint);
        Command("/paint open");
        Expect(await Until(() => S is { Phase: PaintPhase.Lobby }, 60) && await Until(() => HasText("Fill to 4 v 4"), 30), "the lobby shows the bots setting");
        await Snap("1_lobby");
        Command("/paint start");
        await InSky(_role);
        Expect(await Until(() => S is { Phase: PaintPhase.Playing } && ClockSync.SimNow >= S.PlayingAt && SeenBots().Count() == 7, 90), "playing against seven bots");
        double start = S!.PlayingAt;
        bool fight = false, swim = false, climb = false, mid = false;
        double said = 0;
        while (S is { Phase: PaintPhase.Playing } && !(fight && swim && climb && mid))
        {
            double t = ClockSync.SimNow - start;
            var bots = SeenBots().ToList();
            if (t >= said)
            {
                said += 15;
                GD.Print($"{Log} at {t:F0} s: " + string.Join(" ", bots.Select(b => $"{b.Member.Slot}:({b.At.X:F0},{b.At.Y:F0},{b.At.Z:F0}){(b.Pose.Dive ? "dive" : "")}/{Pm.ShotsSeen[b.Member.Slot]}sh")));
            }
            if (!mid && t > 75)
            {
                mid = true;
                await SnapFrom("3_arena_midmatch", new Vector3(0f, 34f, 22f), new Vector3(0f, 0f, 1f));
                await Snap("4_own_view_midmatch");
                continue;
            }
            if (!fight && t > 20)
                foreach (var a in bots)
                {
                    if (a.Pose.Dive) continue;
                    var foe = bots.FirstOrDefault(b => b.Member.Team != a.Member.Team && !b.Pose.Dive && a.At.DistanceTo(b.At) is > 4f and < 11f
                        && !Pm.Arena!.Layout.Raycast(a.At + Vector3.Up * 1.5f, b.At + Vector3.Up, out _, out _, out _));
                    if (foe.Member == null) continue;
                    var back = (a.At - foe.At).Normalized();
                    var side = new Vector3(-back.Z, 0, back.X);
                    fight = true;
                    await SnapFrom("2_fight", a.At + back * 3f + side * 1.6f + Vector3.Up * 2.6f, (a.At + foe.At) / 2 + Vector3.Up);
                    break;
                }
            foreach (var b in bots)
            {
                if (!climb && b.Pose.Climbing) { climb = true; await SnapFrom("5_climbing", ClearEye(b.At + Vector3.Up * 0.6f, 3.5f), b.At + Vector3.Up * 0.6f); break; }
                if (!swim && t > 30 && b.Pose.Dive) { swim = true; await SnapFrom("6_swimming", b.At + new Vector3(-2.2f, 2.0f, 1.6f), b.At + Vector3.Up * 0.2f); break; }
            }
            await Frames(1);
        }
        GD.Print($"{Log} pictures: fight {fight}, swim {swim}, climb {climb}, mid {mid}");
        Expect(fight && swim && mid, "a fight, a swimmer and the arena mid-match were pictured");
        Expect(await Until(() => S is { Phase: PaintPhase.Results }, 240), "the results");
        await Frames(60);
        await Snap("7_results");
        Command("/paint leave");
        Expect(await Until(() => S == null, 30), "left");
    }

    private async Task BotLate()
    {
        var open = await HeardStarting("BQ", "open ", 200);
        Expect(open != null, "a match was opened");
        if (open == null) return;
        Expect(await Heard("BQ", "join", 300), "told to join");
        Command("/paint join " + open.Split(' ')[1]);
        await InSky(_role);
        if (!Pm.InMatch || Pm.Play == null) return;
        var me = Pm.MyEntry!;
        Expect(Pm.Play.Vitals.Health >= PaintTuning.HealthMax - 0.5f && Pm.Play.Vitals.Tank >= PaintTuning.TankMax - 0.5f,
            $"a fresh health and tank, not the bot's ({Pm.Play.Vitals.Health:F0}, {Pm.Play.Vitals.Tank:F0})");
        Expect(S!.PresentCount == 8 && S.Count(PaintTeam.A) == 4 && S.Count(PaintTeam.B) == 4, "it took a bot's seat: still four a team");
        var host = S.Present.First(m => !m.Bot && m.Peer != Pm.Me);
        Expect(me.Team != host.Team, $"on the team with fewer people ({me.Team}, the host is {host.Team})");
        await Until(() => false, 6.0);
        Say($"seat {Pm.MySlot} {me.Team}");
        Command("/paint leave");
        Expect(await Until(() => !Pm.InMatch, 30), "left the match");
        Say("gone");
        await Heard("BQ", "done", 300);
    }
}
