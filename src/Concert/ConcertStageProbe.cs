using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Concert;

/// <summary>
/// <c>--concertstagecheck &lt;folder&gt;</c> (#2501), windowed, on the real tiles as <c>--concertdancecheck</c> (<c>--concert 5 --time 22</c>, a pop end stage at night):
/// a real CD's sung part (read from a COPY of a library, the longest sung stretch of it unless <c>--stagecd</c>), played on the shared clock. First the director runs
/// live for 44 s and every frame of every close shot of the singer is measured: the camera's angle to where the face looks, where the head falls in the frame, whether
/// another artist covers them (the distribution by camera and frame is printed). Then the real local player walks onto the deck and sings (the Sing emote), and is
/// checked: the microphone at the mouth and the lips moving, the follow spot's beam on them and its light rising with the attention, the lead turning to them
/// (guests at the left, the right and upstage), the attention letting go. Pictures into <c>test_output/concert/stage/&lt;style&gt;_*.png</c> (the old ones are
/// deleted first), the style from <c>--style</c>.
/// </summary>
public partial class ConcertStageProbe : Node
{
    public static bool Requested => CmdArgs.Has("--concertstagecheck");

    private readonly Func<FootPlayer?> _local;
    private ConcertRig? _rig;
    private string _style = "cartoon";
    private CdInfo? _cd;
    private double _t0, _span = 40, _begin;
    /// <summary>The sung window comes round after this long: past the director's run, which a seek would cut in two.</summary>
    private const double Loop = 60;
    /// <summary>How far the key's beam axis may pass from a walking lead's chest, m: well inside its cone.</summary>
    private const float KeyMiss = 0.6f;
    private FootPlayer? _me;
    private int _failed;
    private StagePlan? _plan;

    public ConcertStageProbe(Func<FootPlayer?> local)
    {
        _local = local;
        Name = "ConcertStageProbe";
    }

    public override void _Ready()
    {
        ConcertCameras.EveryFrame = true;   // pictures are read a few frames on (#3115)
        _ = Guarded();
    }

    private async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e)
        {
            Check(false, "the probe ran to the end: " + e);
            Finish();
        }
    }

    private async Task Wait(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    /// <summary>The song's time now: the sung window, looped.</summary>
    private double SongT() => _t0 + (Net.ClockSync.ServerNow - _begin) % Loop;

    public override void _Process(double delta)
    {
        if (_cd == null || _rig == null) return;
        double t = SongT();
        _rig.Music.Forced = (_cd, t);
        _rig.CrowdSong = (_cd, t);
    }

    private static string F(float v, int d = 2) => v.ToString("F" + d, CultureInfo.InvariantCulture);
    private static void Log(string s) => GD.Print("[concertstage] " + s);

    private void Check(bool ok, string what)
    {
        Log($"{(ok ? "ok" : "FAIL")}: {what}");
        if (!ok) _failed++;
    }

    private void Finish()
    {
        Log(_failed == 0 ? "RESULT: ok" : $"RESULT: FAILED ({_failed})");
        GetTree().Quit(_failed == 0 ? 0 : 1);
    }

    private async Task Run()
    {
        for (int i = 0; i < 1200 && (_me == null || !_me.IsOnFloor()); i++)
        {
            _me = _local();
            if (_me == null && i % 50 == 25)
            {
                Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = true });
                await Frame();
                Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = false });
            }
            await Wait(0.1);
        }
        for (int i = 0; i < 600 && _rig == null; i++)
        {
            _rig = ConcertRig.Live.Values.FirstOrDefault();
            await Wait(0.1);
        }
        if (_me == null || _rig?.Plan is not { } plan) { Check(false, "a player and a concert"); Finish(); return; }
        _plan = plan;
        _style = CmdArgs.Value("--style") ?? "cartoon";
        string dir = CmdArgs.Value("--concertstagecheck");
        if (!ChooseSong(dir)) { Check(false, "a CD with a sung stretch of 40 s in " + dir); Finish(); return; }
        CdLibrary.Instance?.AddForCheck(_cd!);
        _begin = Net.ClockSync.ServerNow;
        var me = _me;
        if (CmdArgs.Has("--stagetally")) { await Wait(1.0); TallyRun(_rig.Cameras); Finish(); return; }
        if (CmdArgs.Has("--stagereal")) { await RealRun(plan); Finish(); return; }
        if (CmdArgs.Has("--stagecost")) { await CostRun(plan); await AllocRun(); Finish(); return; }
        // no stand-in music (#2501): the player hears the concert's own PA, as in a game (the first pictures were taken with a stand-in and hid a missing microphone)
        string stage = ProjectSettings.GlobalizePath("res://test_output/concert/stage");
        DirAccess.MakeDirRecursiveAbsolute(stage);
        foreach (var old in DirAccess.GetFilesAt(stage)) if (old.EndsWith(".png") && old.StartsWith(_style + "_")) DirAccess.RemoveAbsolute(Path.Combine(stage, old));
        var cams = _rig.Cameras;
        ConcertCameras.ProgramWanted++;
        // the song starts in the middle: the lead is put where its plan has them, not walked there from between the songs
        await Wait(0.5);
        cams.Performers!.Rejoin();
        await Wait(3.0);
        await DirectorRun(cams);
        if (CmdArgs.Has("--stagedirector")) { ConcertCameras.ProgramWanted--; Finish(); return; }
        // the guest's part asks whether the lead turns to them: asked of a lead on their mark, not of one walking past the guest and back
        cams.Performers!.HoldAtHome();
        await GuestRun(cams, plan);
        ConcertCameras.ProgramWanted--;
        Finish();
    }

    /// <summary>The CD (<c>--stagecd</c> or the best of the folder) and the 40 s of it most sung.</summary>
    private bool ChooseSong(string dir)
    {
        double bestShare = 0.85;
        string only = CmdArgs.Value("--stagecd") ?? "";
        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            if (only.Length > 0 && Path.GetFileNameWithoutExtension(file) != only) continue;
            CdInfo? cd;
            try { cd = CdInfo.FromJson(File.ReadAllText(file)); }
            catch (Exception) { continue; }
            if (cd == null) continue;
            var map = VocalMaps.For(cd);
            for (double t = 12; t < cd.Duration - Loop - 5; t += 2)
            {
                float share = map.Share(t, t + _span);
                if (share > bestShare + 0.001) { bestShare = share; _cd = cd; _t0 = t; }
            }
        }
        if (_cd == null) return false;
        Log($"CD {_cd.Id} \"{_cd.Title}\", sung window {F((float)_t0, 1)}..{F((float)(_t0 + _span), 1)} s (share {F((float)bestShare)}), mood {SongMoodReader.At(_cd, _t0 + 5).Feel}, {F(_cd.Bpm, 0)} bpm");
        return true;
    }

    /// <summary><c>--stagetally</c>: the director's rigs, framings and techniques over the whole song.</summary>
    private void TallyRun(ConcertCameras cams)
    {
        var picks = cams.Tally(_cd!);
        static string Counts(IEnumerable<string> of) => string.Join(", ", of.GroupBy(x => x).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}"));
        Log($"tally: {picks.Count} cuts over the song");
        Log($"  rigs: {Counts(picks.Select(p => CameraRig.Names[p.Shot.Cam]))}");
        Log($"  framings: {Counts(picks.Select(p => p.Shot.Kind.ToString()))}");
        Log($"  techniques: {Counts(picks.Select(p => p.How.ToString()))}");
        foreach (var kind in new[] { ShotKind.Face, ShotKind.Bust, ShotKind.Full })
        {
            Log($"  {kind}: {Counts(picks.Where(p => p.Shot.Kind == kind).Select(p => CameraRig.Names[p.Shot.Cam]))}");
            Log($"  {kind} techniques: {Counts(picks.Where(p => p.Shot.Kind == kind).Select(p => p.How.ToString()))}");
        }
    }

    // ---- the director over a sung section ----------------------------------------------------------

    private async Task DirectorRun(ConcertCameras cams)
    {
        var shots = new Dictionary<string, int>();
        var seen = new HashSet<ShotKind>();
        Shot last = default;
        double shotStart = 0;
        int cuts = 0, frames = 0, badAngle = 0, badFrame = 0, badCover = 0, repeats = 0, paired = 0, exempt = 0;
        float worstAngle = 0f, worstX = 0f, worstY = 0f;
        int liveFrames = 0, unlit = 0, walked = 0, offBeam = 0;
        float worstBeam = 0f;
        int arc = 0, lastBars = 0;
        double arcStart = -1, lastSong = 0;
        double end = Net.ClockSync.ServerNow + 44;
        while (Net.ClockSync.ServerNow < end)
        {
            await Frame();
            double now = Net.ClockSync.ServerNow;
            // the key on a walking lead (#2597): how far its beam's axis passes from their chest, in every live section
            if (_rig!.Desk.Section is not (ShowSection.Blackout or ShowSection.WalkIn) && cams.Performers?.Lead is { } figure && _rig.KeyLamp is { } key)
            {
                liveFrames++;
                if (key.LightEnergy <= 0f) unlit++;
                else if (cams.Performers.LeadState.Speed > 0.3f)
                {
                    walked++;
                    var chest = figure.GlobalTransform * new Vector3(0f, 1.25f, 0f);
                    float miss = (chest - key.GlobalPosition).Cross(-key.GlobalBasis.Z.Normalized()).Length();
                    worstBeam = MathF.Max(worstBeam, miss);
                    if (miss > KeyMiss && offBeam++ < 10)
                        Log($"  key off by {F(miss)} m at song {F((float)SongT(), 2)} s (beat {F(_rig.Desk.Beat, 2)}, {_rig.Desk.Section}), {F((float)GetProcessDeltaTime() * 1000f, 0)} ms frame, lead at {figure.Position}, lamp at {key.GlobalPosition}, energy {F(key.LightEnergy)}");
                }
            }
            var shot = cams.OnAirShot;
            if (shot != last)
            {
                // the cuts are numbered again when their length changes (a new section, the lead's part starting or ending) and the song loops
                // in this probe: a camera may then come twice, only two cuts of the same length in a row never do
                bool sameRun = cams.CutBars == lastBars && SongT() >= lastSong;
                if (shot.Cam == last.Cam && cuts > 0 && sameRun) { repeats++; Log($"  repeat at song {F((float)SongT(), 1)} s (beat {F(_rig!.Desk.Beat, 1)}): {last} -> {shot}"); }
                last = shot;
                lastBars = cams.CutBars;
                lastSong = SongT();
                shotStart = now;
                cuts++;
                string name = $"{CameraRig.Names[Math.Clamp(shot.Cam, 0, CameraRig.Names.Length - 1)]} {shot.Kind}";
                shots[name] = shots.GetValueOrDefault(name) + 1;
            }
            if (!cams.SingerLed || !cams.Read(out var rd)) continue;
            var rig = cams.Rigs[shot.Cam];
            // a camera still on its way at its cut is a moving shot (#2597): measured once it has arrived
            if (!rig.Settled) continue;
            // a profile, a silhouette and their like are meant not to show the face from the front (ShotGrammar.Exempt)
            if (ShotGrammar.Exempt(cams.OnAirTechnique)) { exempt++; continue; }
            frames++;
            float limit = shot.Kind == ShotKind.Full ? 70f : 50f;
            if (rd.AngleDeg > limit) badAngle++;
            worstAngle = MathF.Max(worstAngle, rd.AngleDeg);
            worstX = MathF.Max(worstX, MathF.Abs(rd.NdcX));
            worstY = MathF.Max(worstY, MathF.Abs(rd.NdcY));
            if (rig.ShotPair > 0.5f)
            {
                // the shot has taken in somebody else standing in its frame: the lead shares it, deliberately
                // off-centre, so the middle-of-the-frame and cover rules below do not apply to these frames
                paired++;
                if (MathF.Abs(rd.NdcX) > 0.95f || MathF.Abs(rd.NdcY) > 0.95f) badFrame++;
                continue;
            }
            if (MathF.Abs(rd.NdcX) > 0.45f || MathF.Abs(rd.NdcY) > 0.8f) badFrame++;
            if (rd.Covered || rd.OtherSize > rd.LeadSize) badCover++;
            // the first few of them, to know what to look at
            if ((rd.AngleDeg > limit || MathF.Abs(rd.NdcX) > 0.45f || MathF.Abs(rd.NdcY) > 0.8f) && (badAngle + badFrame) % 10 == 1)
                Log($"  off at song {F((float)SongT(), 1)} s: {CameraRig.Names[shot.Cam]} {shot.Kind} {cams.OnAirTechnique}, {F(rd.AngleDeg, 0)} deg, x {F(rd.NdcX)} y {F(rd.NdcY)}, {F((float)(now - shotStart), 1)} s into the cut, lead {cams.Performers!.LeadState.Move} at {F(cams.Performers.LeadState.Speed, 1)} m/s");
            double since = now - shotStart;
            if (!seen.Contains(shot.Kind) && since > 0.8 && shot.OnLead)
            {
                seen.Add(shot.Kind);
                Take(cams, $"{_style}_singer_{shot.Kind.ToString().ToLowerInvariant()}");
            }
            if (shot.Kind is ShotKind.Bust or ShotKind.Face && arc < 3)
            {
                if (arc == 0 && since > 0.5) { arcStart = shotStart; Take(cams, $"{_style}_singer_arc_0"); arc = 1; }
                else if (arc == 1 && arcStart == shotStart && since > 1.8) { Take(cams, $"{_style}_singer_arc_1"); arc = 2; }
                else if (arc == 2 && arcStart == shotStart && since > 3.0) { Take(cams, $"{_style}_singer_arc_2"); arc = 3; }
                else if (arcStart != shotStart && arc > 0 && arc < 3) arc = 0;
            }
        }
        Log($"director: {cuts} cuts in 44 s, {frames} close-shot frames measured ({paired} sharing the frame with somebody else, {exempt} more on techniques that are meant to differ), same camera twice running {repeats} time(s)");
        foreach (var kv in shots.OrderBy(k => k.Key)) Log($"  {kv.Key}: {kv.Value} cut(s)");
        Log($"worst angle {F(worstAngle, 0)} deg, worst head offset in frame x {F(worstX)} y {F(worstY)}; frames over the angle limit {badAngle}, off-centre {badFrame}, covered or out-sized {badCover}");
        Log($"key light: {liveFrames} live frames, unlit in {unlit}; lead walking in {walked}, the beam's axis worst {F(worstBeam)} m from their chest, over {F(KeyMiss)} m in {offBeam}");
        Check(liveFrames > 100 && unlit <= liveFrames / 50, $"the lead is kept lit through the live sections ({unlit} of {liveFrames} frames unlit)");
        Check(walked > 100 && offBeam == 0, $"the key follows a walking lead: its axis within {F(KeyMiss)} m of their chest (worst {F(worstBeam)} m, {offBeam}/{walked} frames over)");
        Check(cuts >= 6, $"the director cut at least 6 times over a sung section ({cuts})");
        Check(frames > 100, $"close shots of the singer were on air ({frames} frames)");
        // the picker is a function of the cut alone: the cut after takes the other half of the rigs, but a kind only one rig can give (a Full from a
        // long-lens-only rig, then a Face) falls back to any rig, so a camera may come twice, rarely: logged above, and held to once in 44 s
        Check(repeats <= 1, $"the same camera twice running at most once in 44 s ({repeats})");
        Check(badAngle == 0, $"every frame of every close shot is within 50 deg of the face (70 for a full figure): worst {F(worstAngle, 0)}");
        Check(badFrame == 0, $"the singer's head stays in the middle of the frame (in it, when the shot films two): worst x {F(worstX)} y {F(worstY)}");
        Check(badCover == 0, "no other artist covers the singer or is bigger than them in frame (frames filming two apart)");
        foreach (var kind in new[] { ShotKind.Face, ShotKind.Bust, ShotKind.Full })
            if (!seen.Contains(kind)) await ForcedPicture(cams, kind);
    }

    /// <summary>A picture of a frame the director did not take in the run: its front camera, the same checks.</summary>
    private async Task ForcedPicture(ConcertCameras cams, ShotKind kind)
    {
        int cam = kind == ShotKind.Full ? 0 : 1;
        cams.Forced = new Shot(cam, kind, 0f);
        await Wait(1.6);
        if (cams.Read(out var rd)) Check(rd.AngleDeg <= (kind == ShotKind.Full ? 70f : 50f) && !rd.Covered, $"forced {kind} from {CameraRig.Names[cam]}: {F(rd.AngleDeg, 0)} deg, covered {rd.Covered}");
        Take(cams, $"{_style}_singer_{kind.ToString().ToLowerInvariant()}");
        cams.Forced = null;
    }

    // ---- the guest --------------------------------------------------------------------------------

    private static float Yaw(Vector3 v) => MathF.Atan2(-v.X, -v.Z);

    private async Task GuestRun(ConcertCameras cams, StagePlan plan)
    {
        var me = _me!;
        var guest = _rig!.Guest;
        var desk = _rig.Desk;
        float deck = plan.Event.DeckHeight, leadZ = plan.Round ? 0f : -plan.Event.Depth * 0.35f;
        float yaw = Yaw(plan.StagePoint(0, 0, 1) - plan.StagePoint(0, 0, 0));
        me.DebugThirdPerson(true);
        me.DanceId = 0;
        void Stand(float x, float z)
        {
            me.GlobalPosition = _rig.ToGlobal(plan.StagePoint(x, deck, z)) + Vector3.Up * 0.05f;
            me.Velocity = Vector3.Zero;
            me.LookYaw = yaw;
        }
        // a guest at the picture spot, not singing yet
        float px = 3.0f, pz = leadZ + 0.8f;
        Stand(px, pz);
        await Wait(1.2);
        Check(guest.Attention < 0.01f, "a player on the deck who is not singing is no guest");
        Check(_rig.FollowLamp is { LightEnergy: 0f }, "no follow spot for them");
        float off = await FrameMs();
        await Take2(cams, "a0.00", false);
        me.DanceId = FootPlayer.SingDanceId;
        await Wait(0.5);
        Check(me.SingingAlong, "the player sings along (the Sing emote)");
        float lastEnergy = 0f;
        foreach (float want in new[] { 0.3f, 0.7f, 1f })
        {
            guest.Freeze = false;
            for (int i = 0; i < 400 && guest.Attention < want - 0.005f; i++) await Wait(0.05);
            guest.Freeze = true;
            // wait for a stare (not a glance back to the crowd), then the turn's settling and the spot's motors
            for (int i = 0; i < 200; i++)
            {
                var g0 = cams.Performers?.Gaze;
                if (g0 != null && (MathF.Abs(g0.Head) > 0.03f || MathF.Abs(g0.Eyes) > 0.1f) || want < 0.5f) break;
                await Wait(0.1);
            }
            await Wait(2.5);
            float a = guest.Attention;
            Log($"attention {F(a)}: lead body {F(Mathf.RadToDeg(cams.Performers!.Gaze.Body), 0)} deg, head {F(Mathf.RadToDeg(cams.Performers.Gaze.Head), 0)} deg, eyes {F(cams.Performers.Gaze.Eyes)}");
            var lamp = _rig.FollowLamp!;
            float energy = lamp.LightEnergy;
            var chest = me.GlobalPosition + Vector3.Up * 1.25f;
            var axis = -lamp.GlobalBasis.Z.Normalized();
            float miss = (chest - lamp.GlobalPosition).Cross(axis).Length();
            Log($"  follow spot: energy {F(energy)}, axis misses the guest's chest by {F(miss)} m, desk level {F(desk.GuestLevel)}");
            Check(energy > lastEnergy + 0.05f, $"the guest's light rises with the attention ({F(lastEnergy)} -> {F(energy)})");
            lastEnergy = energy;
            if (a >= 0.65f) Check(miss <= 0.5f, $"the follow spot's beam is on the guest's chest ({F(miss)} m)");
            if (want >= 0.99f)
            {
                Check(energy >= 4f, $"the guest's light at full attention is a real light ({F(energy)})");
                await MicChecks(me);
                float on = await FrameMs();
                Log($"cost: {F(off, 1)} ms a frame with the follow spot off, {F(on, 1)} ms with it on (this machine is shared: a rough number)");
            }
            await Take2(cams, $"a{F(a)}", true);
        }
        guest.Freeze = false;
        // the lead's turn: guests at the right, the left and upstage, no glancing back counted against it
        foreach (var (name, x, z) in new[] { ("right", 3.0f, leadZ + 1.2f), ("left", -3.0f, leadZ + 1.2f), ("upstage", 1.0f, leadZ - 3.0f) })
        {
            Stand(x, z);
            for (int i = 0; i < 300 && guest.Attention < 0.99f; i++) await Wait(0.05);
            await TurnChecks(cams, me, name);
        }
        // the guest steps off the deck and stops singing: the attention lets go gradually
        me.DanceId = 0;
        Stand(0f, leadZ + 30f);
        await Wait(1.0);
        float a1 = guest.Attention;
        await Wait(8.0);
        Check(a1 > 0.5f && guest.Attention < 0.01f, $"the attention lets go gradually ({F(a1)} after 1 s, {F(guest.Attention)} after 9 s)");
        Check(MathF.Abs(cams.Performers!.Gaze.Body) < 0.02f, "and the lead is facing the crowd again");
        cams.Forced = null;
    }

    /// <summary>
    /// <c>--stagereal</c>: the Sing emote on the deck through the concert's own music (<see cref="ConcertRig.MusicNear"/>, no <see cref="ConcertRig.ProbeMusic"/>):
    /// with no song, with a song, with a CD that has no analysis and one with no tempo. The microphone must be out and drawn in each.
    /// </summary>
    private async Task RealRun(StagePlan plan)
    {
        var me = _me!;
        float deck = plan.Event.DeckHeight, leadZ = plan.Round ? 0f : -plan.Event.Depth * 0.35f;
        me.DebugThirdPerson(true);
        me.GlobalPosition = _rig!.ToGlobal(plan.StagePoint(3f, deck, leadZ + 0.8f)) + Vector3.Up * 0.05f;
        me.LookYaw = Yaw(plan.StagePoint(0, 0, 1) - plan.StagePoint(0, 0, 0));
        var real = _cd!;
        var scenarios = new (string Name, CdInfo? Song)[]
        {
            ("no song on the desk", null),
            ("an analysed CD", real),
            ("a CD with no analysis", real with { Id = real.Id + 9000, Analysis = null }),
            ("a CD with no tempo", real with { Id = real.Id + 9001, Bpm = 0f, Analysis = null }),
        };
        foreach (var (name, song) in scenarios)
        {
            me.DanceId = 0;
            await Wait(0.6);
            if (song != null) CdLibrary.Instance?.AddForCheck(song);
            _cd = song;
            _rig.Music.Forced = song == null ? null : (song, _t0 + 6);
            me.DanceId = FootPlayer.SingDanceId;
            await Wait(2.0);
            var near = ConcertRig.MusicNear(me.GlobalPosition);
            bool drawn = me.DrawnDance != null;
            bool mic = me.MicNode is { Visible: true };
            Log($"real music, {name}: concert music {(near is { } m ? $"cd {m.CdId}" : "none")}, figure drawn {drawn}, mic up {F(me.MicUp)}, mic node visible {mic}");
            Check(me.MicUp > 0.99f && drawn && mic, $"the microphone is out with {name}");
        }
        // a jump on the beat: the figure is in the air for most of a second, the microphone stays in hand
        _cd = real;
        me.DanceId = FootPlayer.SingDanceId;
        await Wait(1.5);
        int air = 0, shown = 0;
        for (int jump = 0; jump < 3; jump++)
        {
            me.Velocity = new Vector3(0f, 6f, 0f);
            for (int i = 0; i < 70; i++)
            {
                await Frame();
                if (me.PoseKind != FootPlayer.PoseAir) continue;
                air++;
                if (me.MicNode is { Visible: true }) shown++;
            }
            await Wait(0.6);
        }
        Log($"real music, in the air: {air} frames in the air, microphone drawn in {shown}");
        Check(air > 20 && shown == air, $"the microphone stays out through a jump ({shown}/{air} frames)");
        _rig.Music.Forced = null;
        me.DanceId = 0;
    }

    /// <summary>
    /// <c>--stagecost</c> (windowed, <c>--disable-vsync --resolution 1280x720 --render-scale 1</c>): what the key light and the follow spot cost. The guest sings at full
    /// attention (both lamps lit), the program camera's view of the deck is the screen, and the four states (both lamps, the follow spot off, the key off, both off)
    /// are taken in turn, six rounds in a rotating order so that no state owns the machine's quiet moments: per state the median of 150 frames' wall time, CPU
    /// time and GPU time of the main viewport (<see cref="RenderingServer.ViewportGetMeasuredRenderTimeGpu"/>), then the median of the rounds.
    /// </summary>
    private async Task CostRun(StagePlan plan)
    {
        var me = _me!;
        var rid = GetViewport().GetViewportRid();
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        RenderingServer.ViewportSetMeasureRenderTime(rid, true);
        Log($"vsync {DisplayServer.WindowGetVsyncMode()}, window {GetViewport().GetVisibleRect().Size}, renderer {RenderingServer.GetCurrentRenderingMethod()}, style {_style}, 3D scale {GetViewport().Scaling3DScale}");
        float deck = plan.Event.DeckHeight, leadZ = plan.Round ? 0f : -plan.Event.Depth * 0.35f;
        me.DebugThirdPerson(true);
        me.GlobalPosition = _rig!.ToGlobal(plan.StagePoint(3f, deck + 0.05f, leadZ + 1.2f));
        me.Velocity = Vector3.Zero;
        me.LookYaw = Yaw(plan.StagePoint(0, 0, 1) - plan.StagePoint(0, 0, 0));
        me.DanceId = FootPlayer.SingDanceId;
        var guest = _rig.Guest;
        for (int i = 0; i < 600 && guest.Attention < 0.99f; i++) await Wait(0.05);
        guest.Freeze = true;
        var eye = new Camera3D { Name = "CostCamera", Fov = 60f, Far = 600f };
        GetTree().Root.AddChild(eye);
        foreach (var (view, back, up) in new[] { ("far", 26f, 4f), ("near", 9f, 2.2f) })
        {
            eye.GlobalPosition = _rig.ToGlobal(plan.StagePoint(0f, deck + up, back));
            eye.LookAt(_rig.ToGlobal(plan.StagePoint(0f, deck + 1.5f, leadZ)), Vector3.Up);
            eye.MakeCurrent();
            await Wait(2.0);
            Log($"view {view} ({back} m from the deck): attention {F(guest.Attention)}, key lamp {F(_rig.KeyLamp!.LightEnergy)}, follow lamp {F(_rig.FollowLamp!.LightEnergy)}");
            await CostRounds(rid, view);
        }
        eye.QueueFree();
    }

    /// <summary>
    /// The per-frame calls of the guest, the lead's gaze and the cameras (<c>Direct</c> and the <see cref="ShotPicker"/> it calls run in <see cref="ConcertCameras.Step"/>)
    /// allocate nothing in steady state: bytes this thread allocated across 300 calls each, after a warm-up (the first calls fill caches).
    /// </summary>
    private async Task AllocRun()
    {
        var cams = _rig!.Cameras;
        double t = Time.GetTicksMsec() / 1000.0;
        long g = 0, l = 0, c = 0;
        for (int i = 0; i < 400; i++)
        {
            await Frame();
            if (i < 100) continue;
            long a = GC.GetAllocatedBytesForCurrentThread();
            _rig.Guest.Step(_rig, true, 0.016f);
            long b = GC.GetAllocatedBytesForCurrentThread();
            cams.Performers.Gaze.Step(0.016f, 0.8f, 1f, t + i * 0.016, 7u);
            long d = GC.GetAllocatedBytesForCurrentThread();
            cams.Step(t + i * 0.016);
            long e = GC.GetAllocatedBytesForCurrentThread();
            g += b - a; l += d - b; c += e - d;
        }
        Log($"allocation over 300 calls: ConcertGuest.Step {g} bytes, LeadGaze.Step {l} bytes, ConcertCameras.Step (Direct, ShotPicker) {c} bytes");
        Check(g == 0 && l == 0 && c == 0, "the guest, the gaze and the cameras allocate nothing per frame");
    }

    private async Task CostRounds(Rid rid, string view)
    {
        var names = new[] { "both lamps", "follow off", "key off", "both off" };
        var wall = new List<float>[4]; var cpu = new List<float>[4]; var gpu = new List<float>[4];
        for (int c = 0; c < 4; c++) { wall[c] = new(); cpu[c] = new(); gpu[c] = new(); }
        for (int round = 0; round < 6; round++)
        {
            for (int k = 0; k < 4; k++)
            {
                int c = (k + round) % 4;
                _rig.KeyOff = c is 2 or 3;
                _rig.FollowOff = c is 1 or 3;
                await Frames(40);
                var w = new List<float>(); var cp = new List<float>(); var gp = new List<float>();
                ulong last = Time.GetTicksUsec();
                for (int f = 0; f < 150; f++)
                {
                    await Frame();
                    ulong now = Time.GetTicksUsec();
                    w.Add((now - last) / 1000f);
                    last = now;
                    cp.Add((float)(RenderingServer.ViewportGetMeasuredRenderTimeCpu(rid) + RenderingServer.GetFrameSetupTimeCpu()));
                    gp.Add((float)RenderingServer.ViewportGetMeasuredRenderTimeGpu(rid));
                }
                wall[c].Add(Median(w)); cpu[c].Add(Median(cp)); gpu[c].Add(Median(gp));
            }
        }
        _rig.KeyOff = _rig.FollowOff = false;
        for (int c = 0; c < 4; c++)
            Log($"cost {view}: {names[c]}: wall {F(Median(wall[c]), 2)} ms (rounds {string.Join(" ", wall[c].Select(x => F(x, 2)))}), render CPU {F(Median(cpu[c]), 2)} ms, GPU {F(Median(gpu[c]), 2)} ms (rounds {string.Join(" ", gpu[c].Select(x => F(x, 2)))})");
        float gpuBoth = Median(gpu[0]), gpuOff = Median(gpu[3]), gpuKey = Median(gpu[1]), gpuFollow = Median(gpu[2]);
        Log($"cost {view}: summary: both lamps cost {F(gpuBoth - gpuOff, 2)} ms of GPU over none (key alone {F(gpuKey - gpuOff, 2)}, follow spot alone {F(gpuFollow - gpuOff, 2)}); wall {F(Median(wall[0]) - Median(wall[3]), 2)} ms");
        // read it, do not gate on it: a shared machine moves a 0.2 ms difference by a millisecond between rounds (other Godots run here)
    }

    private static float Median(List<float> v)
    {
        var s = v.OrderBy(x => x).ToArray();
        return s.Length == 0 ? 0f : s[s.Length / 2];
    }

    private async Task Frames(int n) { for (int i = 0; i < n; i++) await Frame(); }

    private async Task<float> FrameMs()
    {
        ulong t0 = Time.GetTicksUsec();
        for (int i = 0; i < 90; i++) await Frame();
        return (Time.GetTicksUsec() - t0) / 90000f;
    }

    private async Task MicChecks(FootPlayer me)
    {
        int sung = 0, near = 0, visible = 0, n = 0;
        float jawMin = 9f, jawMax = -9f, worst = 0f;
        // (a suit's muzzle, a mask's nose puts the lips further out: the grille is held to them, #2546)
        float reach = 0.15f + (me.MicAim - Avatar.HumanMeshBuilder.MicAtMouth).Length();
        for (int i = 0; i < 120; i++)
        {
            await Frame();
            n++;
            float t = (float)(SongT() - _rig!.Music.HeardDelay);   // the lips follow the song as heard
            bool voiced = CdAnalysisRuntime.SampleVocal(_cd!, t + CdAnalysisRuntime.LipLead, out float lv, out _, out _, out _, out _, out _) && lv > 0.3f;
            if (me.MicNode is { Visible: true } mic)
            {
                visible++;
                if (voiced)
                {
                    sung++;
                    var tip = mic.GlobalTransform * new Vector3(0f, Avatar.MicModel.HeadAt, 0f);
                    float away = tip.DistanceTo(me.MouthPoint);
                    worst = MathF.Max(worst, away);
                    if (away < reach) near++;
                }
            }
            jawMin = MathF.Min(jawMin, me.FaceJaw);
            jawMax = MathF.Max(jawMax, me.FaceJaw);
        }
        Log($"microphone: visible {visible}/{n} frames, sung frames {sung}, grille within {F(reach * 100f, 0)} cm of the mouth in {near}, worst {F(worst * 100f, 0)} cm; lips jaw {F(jawMin)}..{F(jawMax)}; mic up {F(me.MicUp)} lowered {F(me.MicLowered)}");
        Check(visible >= n * 0.9f, $"the microphone node is visible ({visible}/{n} frames)");
        Check(sung > 10 && near >= sung * 0.9f, $"the grille is at the mouth while the vocal is sung ({near}/{sung} frames, worst {F(worst * 100f, 0)} cm, at most {F(reach * 100f, 0)})");
        Check(jawMax - jawMin > 0.15f, $"the lips move ({F(jawMin)}..{F(jawMax)})");
    }

    private async Task TurnChecks(ConcertCameras cams, FootPlayer me, string name)
    {
        var lead = cams.Performers!.Lead!;
        int stared = 0, samples = 0;
        double held = 0;
        float best = 9f, want = 0f;
        float allowedFor = 15f;
        for (int i = 0; i < 1500; i++)
        {
            await Frame();
            // a glance back to the crowd and the turn there and back are not the turn to the guest: counted once the stare has held for 3 s
            held = cams.Performers.Staring(Net.ClockSync.ServerNow) ? held + GetProcessDeltaTime() : 0;
            var head = lead.GlobalTransform * lead.HeadPose;
            var fwd = -head.Basis.Z;
            var to = me.GlobalPosition + Vector3.Up * 1.4f - head.Origin;
            var f2 = new Vector2(fwd.X, fwd.Z).Normalized();
            var t2 = new Vector2(to.X, to.Z).Normalized();
            float err = MathF.Abs(MathF.Acos(Math.Clamp(f2.Dot(t2), -1f, 1f)));
            // the way to the guest from where the lead faces at rest: what the body and the head can reach
            var rest = (_rig!.GlobalBasis * (_plan!.StagePoint(0, 0, 1) - _plan.StagePoint(0, 0, 0))).Normalized();
            want = MathF.Acos(Math.Clamp(new Vector2(rest.X, rest.Z).Normalized().Dot(t2), -1f, 1f));
            if (i < 120) continue;
            allowedFor = 15f + Math.Max(0f, Mathf.RadToDeg(want) - Mathf.RadToDeg(LeadGaze.HeadMax + LeadGaze.BodyMax));
            best = MathF.Min(best, err);
            if (held >= 3.0)
            {
                samples++;
                if (err < Mathf.DegToRad(allowedFor + 0.001f)) stared++;
            }
            if (i % 60 == 0) Log($"  {name}: error {F(Mathf.RadToDeg(err), 0)} deg (body {F(Mathf.RadToDeg(cams.Performers.Gaze.Body), 0)}, head {F(Mathf.RadToDeg(cams.Performers.Gaze.Head), 0)}, eyes {F(cams.Performers.Gaze.Eyes)})");
        }
        // up to what the neck and the waist allow: the head 55 deg and the body 70 deg
        float limit = Mathf.RadToDeg(LeadGaze.HeadMax + LeadGaze.BodyMax);
        float reachable = Math.Min(Mathf.RadToDeg(want), limit);
        Log($"turn to a guest at the {name}: {F(Mathf.RadToDeg(want), 0)} deg off the crowd, reachable {F(reachable, 0)}; best error {F(Mathf.RadToDeg(best), 0)} deg, within 15 deg for {stared}/{samples} frames of a held stare");
        float allowed = 15f + Math.Max(0f, Mathf.RadToDeg(want) - limit);
        Check(Mathf.RadToDeg(best) <= allowed - 3f, $"the lead points at the guest at the {name} within {F(allowed, 0)} deg (best {F(Mathf.RadToDeg(best), 0)})");
        Check(samples > 100 && stared >= samples * 0.9f, $"and holds it for as long as they stare, glances back to the crowd apart ({stared}/{samples})");
    }

    /// <summary>The pictures of the guest at one attention: a two-shot and (from a little attention on) the guest alone, and a wide.</summary>
    private async Task Take2(ConcertCameras cams, string tag, bool alone)
    {
        cams.Forced = new Shot(1, ShotKind.TwoShot, 0f);
        await Wait(1.4);
        if (alone && cams.Read(out var rd))
        {
            Log($"  two-shot {tag}: the lead's face is {F(rd.AngleDeg, 0)} deg off the camera, at x {F(rd.NdcX)} y {F(rd.NdcY)}, covered {rd.Covered}");
            Check(!rd.Covered && MathF.Abs(rd.NdcX) < 0.95f && MathF.Abs(rd.NdcY) < 0.95f, $"the two-shot has the lead in frame and not hidden behind the guest ({tag})");
        }
        Take(cams, $"{_style}_guest_{tag}_two");
        if (alone)
        {
            cams.Forced = new Shot(1, ShotKind.Guest, 0f);
            await Wait(1.4);
            Take(cams, $"{_style}_guest_{tag}_alone");
        }
        cams.Forced = new Shot(7, ShotKind.Default, 0f);
        await Wait(1.2);
        Take(cams, $"{_style}_guest_{tag}_wide");
    }

    private void Take(ConcertCameras cams, string name)
    {
        var image = cams.ProgramTexture.GetImage();
        string path = ProjectSettings.GlobalizePath($"res://test_output/concert/stage/{name}.png");
        image.SavePng(path);
        double sum = 0;
        int n = 0, w = image.GetWidth(), h = image.GetHeight();
        for (int y = h * 3 / 10; y < h * 7 / 10; y += 4)
            for (int x = w * 4 / 10; x < w * 6 / 10; x += 4) { var c = image.GetPixel(x, y); sum += 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B; n++; }
        Log($"{name}.png: middle luma {F((float)(sum / Math.Max(1, n)), 3)}");
    }
}
