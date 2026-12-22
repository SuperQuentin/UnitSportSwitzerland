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
    private static readonly Vector2[] RouteZ = { new(21, 1), new(12.5f, 0.8f), new(8, 0.8f), new(6, 2.4f), new(-2, 2.4f), new(-8, 2.4f), new(-12, 2.4f), new(-12, 1f) };
    private static readonly Vector2[] RouteD = { new(21, 1), new(12.5f, 0.8f), new(8, 0.8f), new(6, 2.4f), new(-2, 2.4f), new(-8, 2.4f), new(-10, -1.5f) };
    private const float South = MathF.PI;

    private FootPlayer? BodyOf(long peer) => Pm.GetNodeOrNull<FootPlayer>("../Players/" + PlayerReplication.NodeName(peer));
    private readonly System.Collections.Generic.Dictionary<string, long> _peerOf = new();
    private long PeerOf(string role) => _peerOf.TryGetValue(role, out long p) ? p : S!.Present.First(m => m.Name == "Paint" + role).Peer;

    /// <summary>Remembers who plays which role as soon as the lobby names them (the list is rewritten on every push, so a lookup later can fall in a gap).</summary>
    /// <summary>The controls turn to <paramref name="who"/> each tick (the picture's camera follows the diver).</summary>
    private void Track(Func<FootPlayer?> who, Func<Vector3?>? at = null) => Play.Controls = () =>
    {
        var b = who();
        if (b == null || !IsInstanceValid(b) || Pm.Arena == null) return new PaintIntent(Vector2.Zero, 0f, 0f, false, false, false);
        // the camera looks at a given world point (the swimmer's bump, which is not where its hidden body is on a wall), else at the body
        var d = Pm.Arena.ToLocal(at?.Invoke() ?? b.GlobalPosition) - LocalNow();
        float flat = new Vector2(d.X, d.Z).Length();
        return new PaintIntent(Vector2.Zero, MathF.Atan2(-d.X, -d.Z), MathF.Atan2(d.Y - 0.6f, Math.Max(flat, 0.5f)), false, false, false);
    };

    private bool Learned()
    {
        foreach (var r in new[] { "Y", "Z", "D" })
            if (!_peerOf.ContainsKey(r) && S!.Present.FirstOrDefault(m => m.Name == "Paint" + r) is { } m) _peerOf[r] = m.Peer;
        return _peerOf.Count == 3;
    }

    private async Task MPic(string name, int settle = 16)
    {
        if (!_pictures) return;
        await Frames2(settle);
        var cam = GetViewport().GetCamera3D();
        GD.Print($"{Log} picture {name}: camera {cam?.GetPath()} environment {(cam?.Environment != null ? "own" : "world")} size {GetViewport().GetVisibleRect().Size}");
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

    /// <summary>
    /// The REMOTE body of <paramref name="role"/> wears <paramref name="team"/>'s colours, standing or as a marmot; then its view is dressed as the other team, checked
    /// for leftovers, and the next frames' pose dresses it back.
    /// </summary>
    private async Task Colours(string role, PaintTeam team, bool marmot)
    {
        string what = $"{role} (team {team}, {(marmot ? "marmot" : "standing")})";
        long peer = PeerOf(role);
        int slot = S!.Find(peer)!.Slot;
        string wrong = "no view";
        bool Right() => Pm.ViewOf(slot) is { } view && Pm.ShownOf(slot) is { } shown && (wrong = view.WrongDress(team)).Length == 0
            && (marmot ? shown.Marmot && view.MarmotVisible && !view.TankVisible : shown.Figure && view.TankVisible && !view.MarmotVisible);
        Expect(await Until(Right, 30), $"{what} shows its colours:{wrong}");
        var other = team == PaintTeam.A ? PaintTeam.B : PaintTeam.A;
        var v = Pm.ViewOf(slot)!;
        v.SetTeam(other);
        var left = v.WrongDress(other).Replace($" figure kit {team};", "");   // the figure's kit follows the pose, not the view
        Expect(left.Length == 0, $"{what} re-dressed as {other} keeps nothing of {team}:{left}");
        Expect(await Until(Right, 10), $"{what} is dressed back:{wrong}");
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
            Expect(await Until(() => hud.ClockText.Contains(':'), 30), $"the countdown figure ({hud.CountsSeen} shown) and the clock ({hud.ClockText}) show");
            await MPic("1_countdown");
        }
        Expect(await Until(() => S is { Phase: PaintPhase.Playing } && ClockSync.SimNow >= S.PlayingAt, 60), "the match is playing");
        await Until(Learned, 30);
        Expect(hud.ScoreText.Length == 0, "no score in a match");
        Expect(!hud.ControlsLine.Contains("reset", StringComparison.OrdinalIgnoreCase) && !hud.ControlsLine.Contains("timer", StringComparison.OrdinalIgnoreCase) && hud.ControlsLine.Length > 0,
            $"the controls strip has no reset or timer: '{hud.ControlsLine}'");
        if (z) { await Until(() => hud.ClockText.Length > 0 && hud.SeatsShown >= 0, 10); await MPic("2_match_hud"); }

        // ---- everyone to their place
        await Walk(y ? RouteY : z ? RouteZ : RouteD, y ? East : North);
        Say("placed");
        await Until(Learned, 30);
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
            if (z) Track(() => BodyOf(yPeer));
            if (z) await MPic("3_enemy_and_teammate_standing");
            string mate = "Paint" + (z ? "D" : "Z");
            if (!await Until(() => S!.Present.Any(m => m.Name == mate), 30)) GD.Print($"{Log} members: {string.Join(", ", S!.Present.Select(m => m.Name))}");
            var team = PeerOf(z ? "D" : "Z");
            Expect(Pm.ShownOf(S.Find(team)!.Slot) is { Figure: true, Tag: true }, "a teammate's figure and tag are drawn");
        }
        Say("saw1");
        // both teams as remote bodies: standing (A is Y, B is D or Z), then B as a marmot (A's is in the watch script)
        if (!y) await Colours("Y", PaintTeam.A, marmot: false);
        if (_role != "D") await Colours("D", PaintTeam.B, marmot: false);
        if (_role != "Z") await Colours("Z", PaintTeam.B, marmot: false);
        Say("dressed");
        if (_role == "D")
        {
            Expect(await Heard("Y", "dressed", 120) && await Heard("Z", "dressed", 120), "the others saw D standing");
            Me!.PaintPoseOverride = new PaintPose(PaintTeam.B, true, false, false, 0, false, false, true, Pm.MySlot).Pack();
            Say("bteam");
            Expect(await Heard("Y", "bsaw", 90) && await Heard("Z", "bsaw", 90), "the others saw D as a marmot");
            Me.PaintPoseOverride = null;
        }
        else
        {
            Expect(await Heard("D", "bteam", 180), "D dives with no paint under it");
            await Colours("D", PaintTeam.B, marmot: true);
            Say("bsaw");
        }
        if (y) { Expect(await Heard("Z", "saw1", 120) && await Heard("D", "saw1", 120), "the others saw it standing"); await DiverScript(); }
        else await WatchScript(yPeer, ySlot, yBody!);

        if (_pictures) await Lineup(yPeer);
        await EndScript(yPeer, mouse);
    }

    /// <summary>
    /// One picture of both teams as a stranger sees them at 8 m and at 25 m, from the front and from the back (#2408): Z stands at the west end of the row z 14.5 under the arcade roof, Y (team A) and D
    /// (team B) stand side by side at 8 m, then at 25 m, facing D and then facing away. D's four shots are put in one file, 2 x 2: front 8 m, front 25 m, back 8 m, back 25 m.
    /// </summary>
    private async Task Lineup(long yPeer)
    {
        bool cam = _role == "Z", y = _role == "Y";   // Z is the windowed client, so Z takes the pictures; Y (team A) and D (team B) stand
        const float row = 14.5f, x0 = -22f;
        float zOf = y ? row - 0.8f : row + 0.8f;
        // Walk steers straight at its point, so the first leg goes round the stalls by a corridor at x -15.6 (free of every box; the row z 14.5 lies under the arcade roof of the north-west corner, between its columns at z 12.5)
        var around = new[] { new Vector2(-12.5f, -0.3f), new Vector2(-15.6f, -0.3f), new Vector2(-15.6f, 14.5f) };
        // Z was splatted and came back on the east spawn platform, from where the way west is the one it walked at the start
        var fromEast = new[] { new Vector2(16.2f, 0.8f), new Vector2(12.5f, 0.8f), new Vector2(8f, 0.8f), new Vector2(6f, 2.4f), new Vector2(-2f, 2.4f), new Vector2(-8f, 2.4f), new Vector2(-12f, 2.4f) };
        IEnumerable<Vector2> Start() => Pm.Arena!.ToLocal(Me!.GlobalPosition).X > 5f ? fromEast.Concat(around) : around;
        async Task To(float dx, float yaw, bool first = false) { await Walk((first ? Start() : Array.Empty<Vector2>()).Append(new Vector2(x0 + dx, zOf)).ToArray(), yaw); }
        var shots = new List<Image>();
        async Task Shot(string stage, string who, bool marmot = false, bool close = false)
        {
            Expect(await Heard("Y", stage, 90) && await Heard("D", stage, 90), $"Y and D stand for {stage}");
            await Frames2(20);
            bool Drawn(long p) => Pm.ShownOf(S!.Find(p)!.Slot) is { } shown && (marmot ? shown.Marmot : shown.Figure);
            Expect(await Until(() => Drawn(yPeer) && Drawn(PeerOf("D")), 10), $"both are drawn at {stage}");
            await Frames2(10);
            // a close shot from a camera of its own, behind the two, so the player's own body is in front of neither
            Camera3D? mine = null, own = null;
            if (close)
            {
                await Until(() => false, 1.0);   // the dive's spray settles
                var mid = (Pm.Arena!.ToLocal(BodyOf(yPeer)!.GlobalPosition) + Pm.Arena.ToLocal(BodyOf(PeerOf("D"))!.GlobalPosition)) / 2f;
                var eye = mid + (marmot ? new Vector3(-1.5f, 1.0f, 0f) : new Vector3(-2.2f, 1.4f, 0f));
                var at = mid + new Vector3(0f, marmot ? 0.25f : 0.95f, 0f);
                var forward = (Pm.Arena.ToGlobal(at) - Pm.Arena.ToGlobal(eye)).Normalized();
                mine = GetViewport().GetCamera3D();
                own = new Camera3D { Environment = ArenaNode.Sky(), Fov = 65f };
                Pm.Arena.AddChild(own);
                own.GlobalTransform = new Transform3D(Basis.LookingAt(forward, Vector3.Up), Pm.Arena.ToGlobal(eye));
                own.MakeCurrent();
                await Frames2(10);
            }
            shots.Add(GetViewport().GetTexture().GetImage());
            if (own != null) { mine!.MakeCurrent(); own.QueueFree(); }
            Say(who);
        }
        if (cam)
        {
            await Walk(Start().Append(new Vector2(x0, row)).ToArray(), East);
            Say("lu_there");
            await Shot("lu_front8", "lu_next1");
            await Shot("lu_front25", "lu_next2");
            await Shot("lu_back25", "lu_next3");
            await Shot("lu_back8", "lu_next4");
            await Shot("lu_close", "lu_next5", close: true);   // both teams from behind, close: orange left, blue right
            await Shot("lu_marmots", "lu_done", marmot: true, close: true);   // both teams as marmots, side on
            int w = shots[0].GetWidth(), h = shots[0].GetHeight();
            var all = Image.CreateEmpty(w * 2, h * 2, false, shots[0].GetFormat());
            for (int i = 0; i < 4; i++) all.BlitRect(shots[i], new Rect2I(0, 0, w, h), new Vector2I(i % 2 * w, i / 2 * h));
            string dir = ProjectSettings.GlobalizePath("res://test_output/paint_match");
            Expect(all.SavePng($"{dir}/11_teams_8m_25m_front_back.png") == Error.Ok, "the line-up picture is saved");
            Expect(shots[4].SavePng($"{dir}/12_teams_behind_close.png") == Error.Ok && shots[5].SavePng($"{dir}/13_team_marmots.png") == Error.Ok, "the close pictures are saved");
            return;
        }
        Expect(await Heard("Z", "lu_there", 90), "Z is in place for the line-up");
        await To(8f, West, first: true); Say("lu_front8");
        Expect(await Heard("Z", "lu_next1", 90), "Z has the first shot");
        await To(25f, West); Say("lu_front25");
        Expect(await Heard("Z", "lu_next2", 90), "Z has the second shot");
        Aim(East); Say("lu_back25");
        Expect(await Heard("Z", "lu_next3", 90), "Z has the third shot");
        await To(8f, East); Say("lu_back8");
        Expect(await Heard("Z", "lu_next4", 90), "Z has the fourth shot");
        await To(3.5f, East); Say("lu_close");
        Expect(await Heard("Z", "lu_next5", 90), "Z has the close shot");
        Me!.PaintPoseOverride = new PaintPose(y ? PaintTeam.A : PaintTeam.B, true, false, false, 0, false, false, true, Pm.MySlot).Pack();
        Aim(North); Say("lu_marmots");
        Expect(await Heard("Z", "lu_done", 90), "Z has the marmots");
        Me.PaintPoseOverride = null;
    }

    // ==== Y: the diver and the shooter ==============================================================================

    private void Hold(float yaw, bool dive, Vector2 move = default, float pitch = 0f, bool fire = false) =>
        Play.Controls = () => new PaintIntent(move, yaw, pitch, false, dive, fire);

    private async Task DiverScript()
    {
        // the marmot: a pose that dives with no paint under it; then a liar, whose pose says it hides in paint the server does not see (it is a marmot in plain view after 0.4 s)
        Me!.PaintPoseOverride = new PaintPose(PaintTeam.A, true, false, false, 0, false, false, true, Pm.MySlot).Pack();
        Say("marmot");
        Expect(await Heard("Z", "marmotseen", 60) && await Heard("D", "marmotseen", 60), "the others saw the marmot");
        Me.PaintPoseOverride = new PaintPose(PaintTeam.A, true, true, false, 0, false, false, true, Pm.MySlot).Pack();
        Say("liar");
        Expect(await Heard("Z", "liarseen", 60) && await Heard("D", "liarseen", 60), "the others saw the liar as a marmot, and could shoot it");
        Me.PaintPoseOverride = null;
        await Until(() => false, 1.0);
        // paint: straight down under its feet (a disc of own paint), then a strip toward the wall's face
        Hold(East, false, pitch: -1.45f, fire: true);   // nearly straight down: a shot at -1.2 lands half a metre ahead and covers the feet's disc by luck (0.38 to 0.62 of it)
        // until the disc under the feet is own paint (what a dive asks), not a count of shots: how many land there depends on the frames a slow window drops
        Expect(await Until(() => Pm.ShotsSent >= 12 && PaintDiveRules.OwnFraction(Pm.Arena!.Grid, Pm.Arena.ToLocal(Me!.GlobalPosition), PaintTeam.A) >= PaintTuning.DiveEnterFraction + 0.1f, 40), $"Y painted under its feet (shots {Pm.ShotsSent}, tank {Play.Vitals.Tank:F0}, alive {Play.Vitals.Alive}, own under feet {PaintDiveRules.OwnFraction(Pm.Arena!.Grid, Pm.Arena.ToLocal(Me!.GlobalPosition), PaintTeam.A):F2}, canfire {Play.Source.CanFire}, diving {Me.PaintDiving}, at {Pm.Arena.ToLocal(Me.GlobalPosition)})");
        Hold(East, false);
        Expect(await Quiet(), "the paint is quiet");
        Hold(East, false, pitch: -0.18f, fire: true);
        Expect(await Until(() => Pm.ShotsSent >= 32, 40), "and a strip toward the wall");
        Hold(East, false);
        Expect(await Quiet(), "the paint is quiet again");
        Hold(East, true);
        Expect(await Until(() => PaintPose.TryUnpack(Me!.PaintPoseBits, out var p) && p.Dive && p.InPaint, 10), $"Y dives in its own paint (own fraction under the feet {Me!.PaintDiveFraction:F2}, diving {Me.PaintDiving}, in paint {Me.PaintInPaint}, at {Pm.Arena!.ToLocal(Me.GlobalPosition)}, tank {Play.Vitals.Tank:F0})");
        Say("hidden");
        Expect(await Heard("Z", "hiddenseen", 90) && await Heard("D", "hiddenseen", 90), "on Z and D: no figure, tag, shadow, steps or compass pip");
        // swim fast, then into the wall: the bump, then the climb
        // it stops pressing forward on the very frame the pose says it climbs (decided in the intent, not by a wait that a slow frame stretches: Y went on over the lip, across the
        // middle and against a stall 16 m on, and the watchers saw no climb)
        Play.Controls = () => PaintPose.TryUnpack(Me!.PaintPoseBits, out var onWall) && onWall.Climbing
            ? new PaintIntent(Vector2.Zero, East, 0f, false, true, false)
            : new PaintIntent(new Vector2(0, -1), East, 0f, false, true, false);
        Say("swim");
        // at the wall it stays on it (a slow watcher would see a body that has gone over the top)
        await Until(() => PaintPose.TryUnpack(Me!.PaintPoseBits, out var cp) && cp.Climbing, 20);
        if (PaintPose.TryUnpack(Me!.PaintPoseBits, out var wallPose)) GD.Print($"{Log} climbing at {LocalNow()} on a wall facing {PaintRemote.WallNormal(wallPose.WallDir)}");
        Hold(East, true);
        Expect(await Heard("Z", "swum", 90) && await Heard("D", "swum", 90), "Z and D saw the bump and the climb");
        Hold(East, false);
        await Until(() => !Me!.PaintDiving, 10);
        Say("up");
        await Walk(new[] { new Vector2(-12, -4.5f) }, South);
        // it stands in the open and Z shoots it: no, it shoots Z
        Expect(await Heard("Z", "ready2", 60), "Z is ready to be hit");
        var z = BodyOf(PeerOf("Z"));
        Play.Controls = () =>
        {
            if (z == null || !IsInstanceValid(z)) return new PaintIntent(Vector2.Zero, South, 0, false, false, false);
            var d = Pm.Arena!.ToLocal(z.GlobalPosition) - LocalNow();
            float yaw = MathF.Atan2(-d.X, -d.Z), flat = new Vector2(d.X, d.Z).Length();
            return new PaintIntent(Vector2.Zero, yaw, MathF.Atan2(1.0f - 1.5f, flat), false, false, true);
        };
        int zSlot = S!.Find(PeerOf("Z"))!.Slot;
        double dbgAt = 0;
        Expect(await Until(() =>
        {
            if (GameClock.Now - dbgAt > 4 && z != null && IsInstanceValid(z))
            {
                dbgAt = GameClock.Now;
                GD.Print($"{Log} aiming: Y at {LocalNow()} Z at {Pm.Arena!.ToLocal(z.GlobalPosition)} shots {Pm.ShotsSent} tank {Play.Vitals.Tank:F0} downs {Pm.DownsSeen}");
            }
            return Pm.DownsSeen >= 1 && Pm.LastDownSlot == zSlot;
        }, 90), "Y splatted Z");
        Hold(East, false);
        Say("splatted");
        Expect(await Heard("Z", "backup", 90) && await Heard("D", "glideok", 90), "Z is back and nobody saw it glide");
    }

    // ==== Z and D: what the remote peer sees ========================================================================

    private async Task WatchScript(long yPeer, int ySlot, FootPlayer yBody)
    {
        bool z = _role == "Z";
        // the marmot
        Expect(await Heard("Y", "marmot", 90), "Y dives with no paint under it");
        Expect(await Until(() => Pm.ShownOf(ySlot) is { Marmot: true, Figure: false } && Pm.ViewOf(ySlot)!.MarmotVisible, 20), "the marmot is drawn (a dive off paint is seen)");
        Expect(Pm.ShownOf(ySlot)!.Value.Concealed == false, "and it is not hidden");
        await Colours("Y", PaintTeam.A, marmot: true);
        if (z) await MPic("4_marmot");
        Say("marmotseen");
        // a liar: hidden in paint by its pose, over bare floor by the server's grid
        Expect(await Heard("Y", "liar", 60), "Y claims to hide in paint over bare floor");
        Expect(await Until(() => Pm.Exposed(ySlot) && Pm.ShownOf(ySlot) is { Marmot: true, Concealed: false }, 20), "the server told it exposed: a marmot in plain view, not a hidden swimmer");
        Say("liarseen");
        // hidden in its own paint, still
        Expect(await Heard("Y", "hidden", 120), "Y is under its paint");
        int steps0 = StepsOf(yBody);
        string why = "";
        Expect(await UntilHeld(() => NothingOf(yPeer, ySlot, out why), 1.5, 30), $"nothing of Y shows: no figure, shadow, tag, steps or pip ({why})");
        Expect(StepsOf(yBody) == steps0, "and no step was played");
        Expect(Pm.ViewOf(ySlot)!.MarkerNode.Visible == false, "no marker floats in the air either");
        // the pictures: the wall Y climbs faces west (x = -7.5 at z = -4.3), and from the ramp's foot D stood in the line of sight; the camera stands west of it, off D's line
        if (z && _pictures) await Walk(new[] { new Vector2(-12.5f, -2.2f) }, East);
        Say("hiddenseen");
        // the bump while swimming, then the climb
        Expect(await Heard("Y", "swim", 60), "Y swims");
        bool bump = false, climb = false, climbBump = false, swimPic = false;
        double until = ClockSync.SimNow + 90;   // Y holds the wall until this says "swum": the loop ends on what it saw, the time is only a cap for a run where it never comes
        // the camera looks at the bump itself (a hidden body is not where it shows: on a wall the bump stands off it)
        if (z) Track(() => yBody, () => Pm.ViewOf(ySlot) is { BumpVisible: true } v ? v.BumpWorld : null);
        while (ClockSync.SimNow < until && !(bump && climbBump && (swimPic || !z || DisplayServer.GetName() == "headless")))
        {
            var sh = Pm.ShownOf(ySlot);
            bool onWall = PaintPose.TryUnpack(yBody.PaintPoseBits, out var pose) && pose.Climbing;
            if (sh is { Bump: true } && Pm.ViewOf(ySlot) is { BumpVisible: true } view)
            {
                bump = true;
                if (!onWall && z && !swimPic) { swimPic = true; await MPic("5_bump_swimming", 2); Expect(view.BumpVisible, "the swimming bump was on screen in its picture"); }
                else if (onWall && !climbBump) { climbBump = true; if (z) { await MPic("6_climbing_bump", 10); Expect(view.BumpVisible && PaintPose.TryUnpack(yBody.PaintPoseBits, out var held) && held.Climbing, "the climbing bump was on screen in its picture"); } }
            }
            climb |= onWall;
            await Frames2(2);
        }
        if (z && DisplayServer.GetName() != "headless") Expect(swimPic, "a picture of the bump while swimming was taken");   // the pictures are a windowed run's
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
            Aim(North);
            Say("ready2");
            Expect(await Until(() => !Play.Vitals.Alive, 90), "Z is splatted");
            await MPic("7_splatted");
            Expect(hud0() != null, "the splat banner is up");
            double down = ClockSync.SimNow;
            Expect(await Until(() => Play.Vitals.Alive, 30), "Z comes back");
            Expect(Play.Vitals.Protected > 0f, "protected");
            Say("backup");
            // no step before D has finished watching it come back: a walk would read as a glide
            Expect(await Heard("D", "glideok", 90), "D watched Z come back");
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
                    if (Pm.Arena.Layout.SpawnsB.Min(s => new Vector2(s.Position.X - l.X, s.Position.Z - l.Z).Length()) > 2.2f) { glides++; GD.Print($"{Log} glide frame at {l}, up {ClockSync.SimNow - Pm.LastUpAt:F2} s ago, alive {Pm.IsAlive(zSlot)}"); }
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
        // the reveal is eight seconds of game time: at x4 that is two real seconds, and Z's leave "in the reveal" lands after the results began on a busy machine, so the table has no
        // "(left)" and Z is still there for the rematch. From here on the game runs at its own pace (the speed was Y's to set, so it is Y's to take back)
        if (_role == "Y" && !_pictures) await SpeedBack();
        // scenario 11: the same percentages on every client, equal to its own grid's
        int scoring = Pm.Arena!.Grid.ScoringCells;
        int a = S!.CellsA, b = S.CellsB;
        string mine = $"{PaintResults.Percent(PaintResults.Permille(a, scoring))} {PaintResults.Percent(PaintResults.Permille(b, scoring))}";
        Expect(await UntilHeld(() => Pm.Sync!.Grid.Confirmed.Count(PaintTeam.A) == a && Pm.Sync.Grid.Confirmed.Count(PaintTeam.B) == b, 0.6, 20), $"{_role}'s own grid holds the state's cells ({a} : {b})");
        Say($"pct {mine.Replace(' ', '_')}");
        // the others' numbers are heard after the leave for Z: its leave has to land in the reveal (a leave after the results began leaves no "(left)" in the others' table), and a wait
        // on two peers' lines, each as slow as the frames of a busy machine, took the eight seconds of the reveal
        async Task SamePercents()
        {
            foreach (var other in new[] { "Y", "Z", "D" })
                if (other != _role)
                {
                    string? line = await HeardStarting(other, "pct ", 60);
                    Expect(line != null && line == $"pct {mine.Replace(' ', '_')}", $"{_role}'s {mine} is {other}'s ({line})");
                }
        }
        if (!z) await SamePercents();
        Expect(Pm.Screen != null && Pm.Screen.GetViewport().GetCamera3D() != me.CameraOrNull, $"{_role} looks at the arena from above");
        Expect(Pm.Play!.Hud is { Visible: false }, "its own HUD is out of the way");
        if (z)
        {
            if (_pictures)
            {
                // the pictures are taken in real time, where the reveal's eight seconds leave room for them; a quick run leaves at once (a leave that lands after the results began
                // leaves no "(left)" in the others' table), and the others check the winner is named at the results
                await Until(() => Pm.Screen!.BarFill > 0.3f && Pm.Screen.BarFill < 0.95f && !Pm.Screen.WinnerNamed, 8);
                await MPic("8_reveal_midway");
                Expect(await Until(() => Pm.Screen!.WinnerNamed, 20), "the winner is named");
                await MPic("9_winner");
            }
            // Z leaves in the reveal: the camera, the pointer and the HUD are back, nothing is left up
            Expect(S is { Phase: PaintPhase.Reveal }, "Z is still in the reveal when it leaves (a leave after the results is no leave from a reveal)");
            Command("/paint leave");
            Expect(await Until(() => !Pm.InMatch, 60), "Z left in the reveal");
            Expect(Pm.Screen == null, "the reveal screen is gone");
            Expect(await Until(() => GetViewport().GetCamera3D() == me.CameraOrNull, 30), "its own camera is current again");
            Expect(MouseCapture.Mode == mouse, "the pointer is as it was");
            await SamePercents();
            await Back("Z");
            return;
        }
        Expect(await Until(() => S is { Phase: PaintPhase.Results }, 60), "the results");
        Expect(await Until(() => Pm.Screen is { ResultsShown: true }, 20), "the results screen is up");
        Expect(Pm.Screen is { WinnerNamed: true }, "the winner is named");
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
