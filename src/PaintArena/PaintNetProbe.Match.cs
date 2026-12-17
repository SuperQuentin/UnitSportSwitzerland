using System.Globalization;
using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.PaintArena;

/// <summary>
/// The others' bodies and the match's end (#2408 phase 2, steps 13 and 15; design scenarios 3 and 11), roles of <c>--paintnet</c> run by <c>tools/paintcheck.sh</c> (phase
/// <c>match</c>): <c>Y</c> (team A, opens) is the diver and the shooter, <c>Z</c> and <c>D</c> (team B) watch it from the REMOTE side. Z is the window of <c>PICS=1</c>.
/// Scenario 3: Y stands (a figure, steps, a tag for a teammate, none for an enemy), dives off paint (the marmot), dives in its paint and keeps still (on Z and D: no figure, tag,
/// shadow, steps or compass pip), swims fast (the bump) and climbs a painted wall (the bump on it), comes up (the figure again); then Y splats Z (a burst, hidden until the server's Up,
/// no glide to the spawn, the shield on Up). Scenario 11: at the reveal every client says the same percentages, equal to its own grid. The reveal and results screens: Z leaves in the
/// reveal and D in the results (camera, pointer and HUD back, nothing left up), and Y presses Again (the lobby returns, the screen is gone) and leaves.
/// </summary>
public partial class PaintNetProbe
{
    private static bool IsMatchRole(string role) => role is "Y" or "Z" or "D";

    private static readonly Vector2[] RouteY = { new(-21, -1), new(-12.5f, -1), new(-12, -4.5f) };
    private static readonly Vector2[] RouteZ = { new(21, 1), new(12.5f, 2.4f), new(-2, 2.4f), new(-8, 2.4f), new(-12, 3f), new(-12, 4.5f) };
    private static readonly Vector2[] RouteD = { new(21, 1), new(12.5f, 2.4f), new(-2, 2.4f), new(-8, 2.4f), new(-12, 2.2f), new(-14, 2f) };
    private const float South = MathF.PI;

    private FootPlayer? BodyOf(long peer) => Pm.GetNodeOrNull<FootPlayer>("../Players/" + PlayerReplication.NodeName(peer));
    private long PeerOf(string role) => S!.Present.First(m => m.Name == "Paint" + role).Peer;

    private async Task MPic(string name)
    {
        if (!_pictures) return;
        await Frames2(16);
        string dir = ProjectSettings.GlobalizePath("res://test_output/paint_match");
        System.IO.Directory.CreateDirectory(dir);
        var err = GetViewport().GetTexture().GetImage().SavePng($"{dir}/{name}.png");
        Expect(err == Error.Ok, $"picture {dir}/{name}.png ({err})");
    }

    /// <summary>What nothing of a hidden swimmer may show on this client: the figure, its tag, its shadow, its steps and its pip on the compass.</summary>
    private bool NothingOf(long peer, int slot, out string why)
    {
        why = "";
        var b = BodyOf(peer);
        if (b == null) { why = "no body"; return false; }
        var shown = Pm.ShownOf(slot);
        if (shown is not { Figure: false, Marmot: false, Bump: false, Tag: false, Steps: false, Concealed: true }) { why = $"shown {shown}"; return false; }
        if (b.Visual is { Visible: true }) { why = "the figure (and its shadow) is visible"; return false; }
        if (b.GetChildren().OfType<Player.NameTag>().Any(t => t.Visible)) { why = "a name tag is visible"; return false; }
        if (Pm.ViewOf(slot) is { BumpVisible: true } or { MarmotVisible: true }) { why = "a bump or the marmot is drawn"; return false; }
        if (Adventure.Navigation.AdventureCompass.PeerAt?.Invoke(peer) != null) { why = "a pip on the compass"; return false; }
        return true;
    }

    private int StepsOf(FootPlayer b) => b.GetChildren().OfType<Audio.BodySteps>().Sum(s => s.Played);

    private async Task MatchRole()
    {
        bool y = _role == "Y", z = _role == "Z";
        Prepare();
        if (z && _pictures) GameSettings.Current.ChatBubbles = false;   // the probe's chat lines must not float over the figures
        var mouse = MouseCapture.Mode;
        if (y)
        {
            Expect(await Heard("Z", "ready", 400) && await Heard("D", "ready", 400), "all are on");
            Command("/paint open");
            Expect(await Until(() => S is { Phase: PaintPhase.Lobby } s && s.Opener == Pm.Me, 30), "Y opened");
            Say($"open {S!.Id}");
            Expect(await Until(() => S is { PresentCount: 3 }, 90), "Z and D joined");
            Say("joined");
            Expect(await Until(() => S!.Count(PaintTeam.A) == 1 && S.Count(PaintTeam.B) == 2, 90), "Y alone on A, Z and D on B");
            if (!_pictures && !await SpeedUp(Password)) return;
            await Until(() => false, 1.0);
            Command("/paint start");
        }
        else
        {
            if (!await JoinOf("Y")) return;
            await Until(() => S is { PresentCount: >= 2 } && Pm.MyEntry != null, 60);
            if (Pm.MyEntry!.Team != PaintTeam.B) Command("/paint team b");
            Expect(await Until(() => Pm.MyEntry?.Team == PaintTeam.B, 30), $"{_role} plays B");
        }
        // ---- the countdown and the HUD
        Expect(await Until(() => S is { Phase: PaintPhase.Countdown }, 120), "the countdown");
        await InSky(_role);
        var hud = Pm.Play!.Hud!;
        if (z)
        {
            Expect(await Until(() => hud.CountText.Length > 0 && hud.ClockText.Contains(':'), 30), $"the countdown figure ({hud.CountText}) and the full clock ({hud.ClockText}) show");
            await MPic("1_countdown");
        }
        Expect(await Until(() => S is { Phase: PaintPhase.Playing } && ClockSync.SimNow >= S.PlayingAt, 60), "the match is playing");
        Expect(hud.ScoreText.Length == 0, "no score in a match");
        Expect(!hud.StripText.Contains("reset", StringComparison.OrdinalIgnoreCase) && !hud.StripText.Contains("timer", StringComparison.OrdinalIgnoreCase) && hud.StripText.Length > 0,
            $"the controls strip has no reset or timer: '{hud.StripText}'");
        if (z) { await Until(() => hud.ClockText.Length > 0 && hud.SeatsShown >= 0, 10); await MPic("2_match_hud"); }

        // ---- everyone to their place
        await Walk(y ? RouteY : z ? RouteZ : RouteD, y ? East : North);
        Say("placed");
        Expect(await Heard(y ? "Z" : "Y", "placed", 120) && await Heard(y ? "D" : z ? "D" : "Z", "placed", 120), "all are in place");
        long yPeer = y ? Pm.Me : PeerOf("Y");
        int ySlot = S!.Find(yPeer)!.Slot;
        var yBody = y ? null : BodyOf(yPeer);
        if (!y) Expect(await Until(() => (yBody = BodyOf(yPeer)) != null && Pm.ShownOf(ySlot) != null, 30), "the diver's body is drawn here");

        // ---- standing: a figure with its marker and tank, steps, no tag for an enemy (B sees A)
        if (!y)
        {
            Expect(await Until(() => Pm.ShownOf(ySlot) is { Figure: true, Concealed: false }, 30), "Y stands: the figure is drawn");
            Expect(Pm.ShownOf(ySlot)!.Value.Tag == false, "and its name tag stays hidden (an enemy's)");
            Expect(!yBody!.GetChildren().OfType<Player.NameTag>().Any(t => t.Visible), "no enemy tag over its head");
            Expect(Pm.ViewOf(ySlot) is { } v && v.MarkerNode.Visible, "with its marker in hand");
            if (z) Aim(0f, pitch: 0.02f);
            if (z) await MPic("3_enemy_and_teammate_standing");
            var team = PeerOf(z ? "D" : "Z");
            Expect(Pm.ShownOf(S.Find(team)!.Slot) is { Figure: true, Tag: true }, "a teammate's figure and tag are drawn");
        }
        Say("saw1");
        if (y) { Expect(await Heard("Z", "saw1", 120) && await Heard("D", "saw1", 120), "the others saw it standing"); await DiverScript(); }
        else await WatchScript(yPeer, ySlot, yBody!);

        await EndScript(yPeer, mouse);
    }

    // ==== Y: the diver and the shooter ==============================================================================

    private void Hold(float yaw, bool dive, Vector2 move = default, float pitch = 0f, bool fire = false) =>
        Play.Controls = () => new PaintIntent(move, yaw, pitch, false, dive, fire);

    private async Task DiverScript()
    {
        // the marmot: a dive on bare floor
        Hold(East, true);
        Expect(await Until(() => Me!.PaintDiving, 10), "Y dives on bare floor");
        Say("marmot");
        Expect(await Heard("Z", "marmotseen", 60) && await Heard("D", "marmotseen", 60), "the others saw the marmot");
        Hold(East, false);
        await Until(() => !Me!.PaintDiving, 10);
        // paint: a patch under its feet, then a strip east to the wall's face
        Hold(East, false, pitch: -1.15f, fire: true);
        Expect(await Until(() => Pm.ShotsSent >= 8, 40), "Y painted under its feet");
        Hold(East, false, pitch: -0.18f, fire: true);
        Expect(await Until(() => Pm.ShotsSent >= 26, 40), "and a strip toward the wall");
        Hold(East, false);
        Expect(await Quiet(), "the paint is quiet");
        // dive in it and keep still: nothing of it anywhere on the others'
        Hold(East, true);
        Expect(await Until(() => PaintPose.TryUnpack(Me!.PaintPoseBits, out var p) && p.Dive && p.InPaint, 10), "Y dives in its own paint");
        Say("hidden");
        Expect(await Heard("Z", "hiddenseen", 90) && await Heard("D", "hiddenseen", 90), "on Z and D: no figure, tag, shadow, steps or compass pip");
        // swim fast, then into the wall: the bump, then the climb
        Hold(East, true, new Vector2(0, -1));
        Say("swim");
        Expect(await Heard("Z", "swum", 90) && await Heard("D", "swum", 90), "Z and D saw the bump and the climb");
        Hold(East, false);
        await Until(() => !Me!.PaintDiving, 10);
        Say("up");
        // it stands in the open and Z shoots it: no, it shoots Z
        Expect(await Heard("Z", "ready2", 60), "Z is ready to be hit");
        var z = BodyOf(PeerOf("Z"));
        Play.Controls = () =>
        {
            if (z == null || !IsInstanceValid(z)) return new PaintIntent(Vector2.Zero, South, 0, false, false, false);
            var d = Pm.Arena!.ToLocal(z.GlobalPosition) - LocalNow();
            float yaw = MathF.Atan2(-d.X, -d.Z), flat = new Vector2(d.X, d.Z).Length();
            return new PaintIntent(Vector2.Zero, yaw, MathF.Atan2(1.15f - 1.2f, flat) + 0.07f, false, false, true);
        };
        int zSlot = S!.Find(PeerOf("Z"))!.Slot;
        Expect(await Until(() => Pm.DownsSeen >= 1 && Pm.LastDownSlot == zSlot, 90), "Y splatted Z");
        Hold(East, false);
        Say("splatted");
        Expect(await Heard("Z", "backup", 90) && await Heard("D", "glideok", 90), "Z is back and nobody saw it glide");
    }

    // ==== Z and D: what the remote peer sees ========================================================================

    private async Task WatchScript(long yPeer, int ySlot, FootPlayer yBody)
    {
        bool z = _role == "Z";
        // the marmot
        Expect(await Heard("Y", "marmot", 90), "Y dives on bare floor");
        Expect(await Until(() => Pm.ShownOf(ySlot) is { Marmot: true, Figure: false } && Pm.ViewOf(ySlot)!.MarmotVisible, 20), "the marmot is drawn (a dive off paint is seen)");
        Expect(Pm.ShownOf(ySlot)!.Value.Concealed == false, "and it is not hidden");
        if (z) await MPic("4_marmot");
        Say("marmotseen");
        // hidden in its own paint, still
        Expect(await Heard("Y", "hidden", 120), "Y is under its paint");
        int steps0 = StepsOf(yBody);
        string why = "";
        Expect(await UntilHeld(() => NothingOf(yPeer, ySlot, out why), 1.5, 30), $"nothing of Y shows: no figure, shadow, tag, steps or pip ({why})");
        Expect(StepsOf(yBody) == steps0, "and no step was played");
        Expect(Pm.ViewOf(ySlot)!.MarkerNode.Visible == false, "no marker floats in the air either");
        Say("hiddenseen");
        // the bump while swimming, then the climb
        Expect(await Heard("Y", "swim", 60), "Y swims");
        bool bump = false, climb = false, climbBump = false, fig = false;
        double until = ClockSync.SimNow + 14;
        while (ClockSync.SimNow < until && !(bump && climbBump))
        {
            var sh = Pm.ShownOf(ySlot);
            bool onWall = PaintPose.TryUnpack(yBody.PaintPoseBits, out var pose) && pose.Climbing;
            if (sh is { Bump: true } && Pm.ViewOf(ySlot)!.BumpVisible) { bump = true; if (!(climbBump) && onWall) { climbBump = true; if (z) await MPic("6_climbing_bump"); } else if (z && !fig) { fig = true; await MPic("5_bump_swimming"); } }
            climb |= onWall;
            if (sh is { Figure: true }) fig |= false;
            await Frames2(2);
        }
        Expect(bump, "a bump and its ripples are drawn while Y swims fast");
        Expect(climb, "Y climbs the painted wall");
        Expect(climbBump, "and its bump is on the wall");
        Say("swum");
        Expect(await Heard("Y", "up", 60), "Y came up");
        Expect(await Until(() => Pm.ShownOf(ySlot) is { Figure: true }, 20), "Y is a figure again");

        // Y shoots Z: Z is hit, D watches Z go down and come back
        long zPeer = z ? Pm.Me : PeerOf("Z");
        int zSlot = S!.Find(zPeer)!.Slot;
        var zBody = z ? null : BodyOf(zPeer);
        if (z)
        {
            Aim(South - MathF.PI, pitch: 0f);
            await Walk(new[] { new Vector2(-12, 4.5f) }, North);
            Say("ready2");
            Expect(await Until(() => !Play.Vitals.Alive, 90), "Z is splatted");
            await MPic("7_splatted");
            Expect(hud0() != null, "the splat banner is up");
            double down = ClockSync.SimNow;
            Expect(await Until(() => Play.Vitals.Alive, 30), "Z comes back");
            Expect(Play.Vitals.Protected > 0f, "protected");
            Say("backup");
        }
        else
        {
            Expect(await Heard("Z", "ready2", 90), "Z is ready");
            // from the down to the up: Z is nothing, and never a figure gliding from where it fell
            int glides = 0, frames = 0;
            bool sawDown = false;
            double t0 = ClockSync.SimNow;
            while (ClockSync.SimNow < t0 + 60 && !(sawDown && Pm.ShownOf(zSlot) is { Figure: true } && ClockSync.SimNow - Pm.LastUpAt > 1.6))
            {
                var sh = Pm.ShownOf(zSlot);
                if (!Pm.IsAlive(zSlot)) sawDown = true;
                if (sawDown && sh is { Figure: true })
                {
                    frames++;
                    var l = Pm.Arena!.ToLocal(zBody!.GlobalPosition);
                    if (Pm.Arena.Layout.SpawnsB.Min(s => new Vector2(s.Position.X - l.X, s.Position.Z - l.Z).Length()) > 2.2f) glides++;
                }
                await Frames2(1);
            }
            Expect(sawDown, "D saw Z go down");
            Expect(glides == 0, $"no frame of Z gliding from where it fell to its spawn ({glides} of {frames})");
            Expect(Pm.ViewOf(zSlot) != null, "Z has a view");
            Say("glideok");
        }
        PaintHud? hud0() => Play.Hud;
    }

    // ==== the end: percentages, the reveal, the results =============================================================

    private async Task EndScript(long yPeer, Input.MouseModeEnum mouse)
    {
        bool y = _role == "Y", z = _role == "Z";
        var me = Me!;
        Expect(await Until(() => S is { Phase: PaintPhase.Reveal }, 400), "the reveal");
        // scenario 11: the same percentages on every client, equal to its own grid's
        int scoring = Pm.Arena!.Grid.ScoringCells;
        int a = S!.CellsA, b = S.CellsB;
        string mine = $"{PaintResults.Percent(PaintResults.Permille(a, scoring))} {PaintResults.Percent(PaintResults.Permille(b, scoring))}";
        Expect(await UntilHeld(() => Pm.Sync!.Grid.Confirmed.Count(PaintTeam.A) == a && Pm.Sync.Grid.Confirmed.Count(PaintTeam.B) == b, 0.6, 20), $"{_role}'s own grid holds the state's cells ({a} : {b})");
        Say($"pct {mine.Replace(' ', '_')}");
        foreach (var other in new[] { "Y", "Z", "D" })
            if (other != _role)
            {
                string? line = await HeardStarting(other, "pct ", 60);
                Expect(line != null && line == $"pct {mine.Replace(' ', '_')}", $"{_role}'s {mine} is {other}'s ({line})");
            }
        Expect(Pm.Screen != null && Pm.Screen.GetViewport().GetCamera3D() != me.CameraOrNull, $"{_role} looks at the arena from above");
        Expect(Pm.Play!.Hud is { Visible: false }, "its own HUD is out of the way");
        if (z)
        {
            await Until(() => Pm.Screen!.BarFill > 0.3f && Pm.Screen.BarFill < 0.95f && !Pm.Screen.WinnerNamed, 8);
            await MPic("8_reveal_midway");
            Expect(await Until(() => Pm.Screen!.WinnerNamed, 20), "the winner is named");
            await MPic("9_winner");
            // Z leaves in the reveal: the camera, the pointer and the HUD are back, nothing is left up
            Command("/paint leave");
            Expect(await Until(() => !Pm.InMatch, 60), "Z left in the reveal");
            Expect(Pm.Screen == null, "the reveal screen is gone");
            Expect(await Until(() => GetViewport().GetCamera3D() == me.CameraOrNull, 30), "its own camera is current again");
            Expect(MouseCapture.Mode == mouse, "the pointer is as it was");
            await Back("Z");
            return;
        }
        Expect(await Until(() => S is { Phase: PaintPhase.Results }, 60), "the results");
        Expect(await Until(() => Pm.Screen is { ResultsShown: true }, 20), "the results screen is up");
        var screen = Pm.Screen!;
        Expect(await Until(() => GetViewport().GuiGetFocusOwner() == screen.AgainButton, 10), "Again has the focus (keyboard and pad)");
        Expect(MouseCapture.Mode == Input.MouseModeEnum.Visible, "the pointer is free for the mouse");
        Expect(Texts(screen).Count(t => t.StartsWith("▲") || t.StartsWith("●")) == 3, "the table lists the three players");
        Expect(Texts(screen).Any(t => t.Contains("(left)")), "and says Z left");
        if (y) await MPic("10_results");
        if (!y)
        {
            // D leaves from the results with the Leave button
            screen.LeaveButton.EmitSignal(BaseButton.SignalName.Pressed);
            Expect(await Until(() => !Pm.InMatch, 60), "D left from the results");
            Expect(Pm.Screen == null && MouseCapture.Mode == mouse, "no screen left, the pointer as it was");
            Expect(await Until(() => GetViewport().GetCamera3D() == me.CameraOrNull, 30), "its own camera is current again");
            await Back("D");
            return;
        }
        // Y: Again, and the lobby comes back with the one that stayed
        screen.AgainButton.EmitSignal(BaseButton.SignalName.Pressed);
        Expect(screen.Staying, "Again is taken");
        int id = S.Id;
        Expect(await Until(() => S is { Phase: PaintPhase.Lobby } && S.Id == id && S.PresentCount == 1, 60), "the rematch lobby returns with Y in it");
        Expect(await Until(() => !Pm.InMatch && Pm.Screen == null, 60), "the arena is given back and no screen is left");
        Expect(MouseCapture.Mode == mouse, "the pointer is as it was");
        Expect(await Until(() => GetViewport().GetCamera3D() == me.CameraOrNull, 30), "its own camera is current again");
        await Back("Y");
        Command("/paint leave");
        Expect(await Until(() => S == null, 20), "Y left the lobby");
    }
}
