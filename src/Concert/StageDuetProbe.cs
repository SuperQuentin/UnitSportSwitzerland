using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Concert;

/// <summary>
/// <c>--stageduetcheck &lt;folder&gt;</c> (#2888), windowed, on the real tiles as <c>--concertstagecheck</c> (<c>--concert 5 --time 22</c>): a real CD with a
/// drop (a COPY of a library, <c>--stagecd</c>) held on the shared clock from 30 s before it. The local player is put on the deck and starts the duet with
/// E (<see cref="FootPlayer.TryInteract"/>). Every frame: the two figures draw the same move at the same phase, the lead never jumps and keeps their feet
/// out of the safe zones; at the glances each head is on the other, at the drop both face each other and jump; then the duet ends and the lead goes back to
/// the plan. Pictures of each moment from two angles into <c>test_output/duet/</c>.
/// </summary>
public partial class StageDuetProbe : Node
{
    public static bool Requested => CmdArgs.Has("--stageduetcheck");

    /// <summary>The song starts this long before its drop, s.</summary>
    private const double Lead = 32;

    private readonly Func<FootPlayer?> _local;
    private ConcertRig? _rig;
    private FootPlayer? _me;
    private CdInfo? _cd;
    private double _t0, _begin, _drop;
    private int _failed;

    public StageDuetProbe(Func<FootPlayer?> local)
    {
        _local = local;
        Name = "StageDuetProbe";
    }

    public override void _Ready() => _ = Guarded();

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

    private static string F(float v, int d = 2) => v.ToString("F" + d, CultureInfo.InvariantCulture);
    private static void Log(string s) => GD.Print("[stageduet] " + s);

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

    private double SongT() => _t0 + Net.ClockSync.ServerNow - _begin;

    public override void _Process(double delta)
    {
        if (_cd == null || _rig == null) return;
        double t = SongT();
        _rig.Music.Forced = (_cd, t);
        _rig.CrowdSong = (_cd, t);
    }

    private bool Choose(string dir)
    {
        string only = CmdArgs.Value("--stagecd") ?? "";
        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            if (only.Length > 0 && Path.GetFileNameWithoutExtension(file) != only) continue;
            CdInfo? cd;
            try { cd = CdInfo.FromJson(File.ReadAllText(file)); }
            catch (Exception) { continue; }
            if (cd?.Analysis?.Drops is not { Length: > 0 } drops || cd.Bpm < 1f) continue;
            double drop = drops.FirstOrDefault(d => d > Lead && d < cd.Duration - 15);
            if (drop <= 0) continue;
            (_cd, _drop, _t0) = (cd, drop, drop - Lead);
            Log($"CD {cd.Id} \"{cd.Title}\", {F(cd.Bpm, 0)} bpm, drop at {F((float)drop, 1)} s");
            return true;
        }
        return false;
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
        string cds = CmdArgs.Value("--stageduetcheck");
        if (!Choose(cds)) { Check(false, "a CD with a drop in " + cds); Finish(); return; }
        CdLibrary.Instance?.AddForCheck(_cd!);
        _begin = Net.ClockSync.ServerNow;
        var me = _me;
        var artists = _rig.Cameras.Performers!;
        await Wait(0.5);
        artists.Rejoin();

        float deck = plan.Event.DeckHeight, leadZ = -plan.Event.Depth * 0.35f;
        me.DebugThirdPerson(true);
        me.GlobalPosition = _rig.ToGlobal(plan.StagePoint(1.8f, deck, leadZ + 2.4f)) + Vector3.Up * 0.05f;
        me.Velocity = Vector3.Zero;
        await Wait(1.5);
        Check(me.DuetInteraction()?.Text == $"Dance with {plan.Event.Artist}", $"the prompt offers the duet ({me.DuetInteraction()?.Text})");
        me.TryInteract();
        await Frame();
        Check(me.DancingDuet, "E starts the duet");

        string folder = ProjectSettings.GlobalizePath("res://test_output/duet");
        DirAccess.MakeDirRecursiveAbsolute(folder);
        foreach (var old in DirAccess.GetFilesAt(folder)) if (old.EndsWith(".png")) DirAccess.RemoveAbsolute(Path.Combine(folder, old));
        var views = new[] { View("front"), View("side") };

        double per = 60.0 / _cd!.Bpm, first = _cd.BeatOffset + (_cd.Analysis?.Downbeat ?? 0) * per;
        double dropBeat = Math.Round((_drop - first) / per);
        double Beat() => ConcertPerformers.GridBeats(_cd, SongT() - _rig.Music.HeardDelay);

        var figure = artists.Lead!;
        var zones = plan.SafeZones;
        int frames = 0, same = 0, joined = 0, inZone = 0;
        float worstPhase = 0f, worstStep = 0f, arrivedAt = -1f, dz = 9f;
        Vector3 last = figure.Position;
        int glance = 0, glanceOk = 0, jumpFrames = 0, jumpMoves = 0, faceOk = 0;
        float worstGlance = 0f, worstFace = 0f;
        var taken = new HashSet<string>();
        double start = Net.ClockSync.ServerNow, held = 0;
        while (Beat() < dropBeat + 16)
        {
            await Frame();
            double beat = Beat();
            var duet = artists.DuetNow;
            worstStep = MathF.Max(worstStep, (figure.Position - last).Length());
            last = figure.Position;
            var (l, r) = artists.Ankles(0);
            foreach (var ankle in new[] { l, r })
            {
                var d = new Vector2(ankle.X, ankle.Z) - plan.Origin;
                var fwd = plan.Forward;
                if (!StageZones.Free(zones, d.Dot(new Vector2(-fwd.Y, fwd.X)), d.Dot(fwd))) inZone++;
            }
            var gap = _rig.ToLocal(me.GlobalPosition) - figure.Position;
            float flat = new Vector2(gap.X, gap.Z).Length();
            bool beside = artists.Partner == me.GetInstanceId() && flat < 2f && artists.LeadState.Speed < 0.05f;
            if (me.DrawnDance is { } mine && artists.LeadDanceNow is { } theirs)
            {
                frames++;
                float off = MathF.Abs(mine.BeatPhase - theirs.BeatPhase) + MathF.Abs(mine.BarPhase - theirs.BarPhase);
                worstPhase = MathF.Max(worstPhase, off);
                if (mine.Move == theirs.Move && mine.Bar == theirs.Bar && off < 0.001f) same++;
            }
            if (!beside) continue;
            joined++;
            if (arrivedAt < 0)
            {
                arrivedAt = (float)(Net.ClockSync.ServerNow - start);
                var f = plan.Forward;
                dz = MathF.Abs(new Vector2(gap.X, gap.Z).Dot(f));
                Log($"the lead is beside the player after {F(arrivedAt, 1)} s, {F(flat)} m away, {F(dz)} m apart in depth, beat {F((float)beat, 1)} (drop {F((float)dropBeat, 0)})");
            }

            var mineFig = me.DrawnFigure!;
            var myHead = mineFig.GlobalTransform * mineFig.HeadPose;
            var theirHead = figure.GlobalTransform * figure.HeadPose;
            float headErr = MathF.Max(Off(-theirHead.Basis.Z, myHead.Origin - theirHead.Origin), Off(-myHead.Basis.Z, theirHead.Origin - myHead.Origin));
            float bodyErr = MathF.Max(Off(-figure.GlobalBasis.Z, mineFig.GlobalPosition - figure.GlobalPosition),
                Off(-mineFig.GlobalBasis.Z, figure.GlobalPosition - mineFig.GlobalPosition));
            bool drop = beat >= dropBeat && beat < dropBeat + 2;
            // a glance, once its eyes have had a third of a second to get there
            held = duet.Eyes && duet.Face < 0.5f ? held + GetProcessDeltaTime() : 0;
            if (held > 0.35)
            {
                glance++;
                worstGlance = MathF.Max(worstGlance, headErr);
                if (headErr <= 15f) glanceOk++;
            }
            if (drop)
            {
                jumpFrames++;
                worstFace = MathF.Max(worstFace, bodyErr);
                if (bodyErr <= 20f) faceOk++;
                if (me.DrawnDance is { } a && artists.LeadDanceNow is { } b && a.Move == b.Move
                    && a.Move == Avatar.HumanMeshBuilder.StageMoveIndex(StageMove.JumpOnDrop)) jumpMoves++;
            }

            string? shot = null;
            if (!duet.Eyes && duet.Face < 0.01f && duet.MoveBeats > 2f && beat < dropBeat - 12) shot = "1_unison";
            else if (held > 0.5) shot = "2_glance";
            else if (duet.Move == StageMove.CrouchToCrowd && duet.MoveBeats > 2f) shot = "3_windup";
            else if (duet.Move == StageMove.JumpOnDrop && duet.MoveBeats is > 1.4f and < 1.7f) shot = "4_jump";
            else if (duet.Move == StageMove.Pogo && duet.MoveBeats > 2.5f) shot = "5_pogo";
            else if (duet.Move == StageMove.OverheadClap && duet.MoveBeats > 2f && duet.Face < 0.6f && beat > dropBeat) shot = "6_clapout";

            // the two cameras follow the pair: from the crowd side, and from off to the lead's side
            var mid = (figure.GlobalPosition + me.GlobalPosition) / 2f + Vector3.Up * 1.15f;
            var crowd = artists.CrowdWay(me).Normalized();
            float side = _rig.ToLocal(figure.GlobalPosition).X > _rig.ToLocal(me.GlobalPosition).X ? 1f : -1f;
            for (int i = 0; i < views.Length; i++)
            {
                var way = crowd.Rotated(Vector3.Up, Mathf.DegToRad(i == 0 ? 12f : 62f) * side);
                views[i].Camera.LookAtFromPosition(mid + way * 3.6f + Vector3.Up * 0.35f, mid, Vector3.Up);
            }
            if (shot != null && taken.Add(shot))
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                foreach (var (port, _, name) in views) port.GetTexture().GetImage().SavePng(Path.Combine(folder, $"{shot}_{name}.png"));
                Log($"  picture {shot} at beat {F((float)beat, 1)}: {duet.Move}, face {F(duet.Face)}, look {F(duet.Look)}, heads {F(headErr, 0)} deg, bodies {F(bodyErr, 0)} deg");
                last = figure.Position;
            }
        }

        Check(arrivedAt >= 0 && dz < 0.35f, $"the lead comes beside the player, at their depth ({F(dz)} m)");
        Check(joined > 300 && frames > 0 && same == frames, $"both figures draw the same move at the same phase ({same}/{frames} frames, worst phase {F(worstPhase, 4)})");
        Check(glance > 20 && glanceOk >= glance * 0.95f, $"at a glance each head is on the other within 15 deg ({glanceOk}/{glance} frames, worst {F(worstGlance, 0)})");
        Check(jumpFrames > 5 && faceOk == jumpFrames, $"at the drop both face each other within 20 deg ({faceOk}/{jumpFrames} frames, worst {F(worstFace, 0)})");
        Check(jumpFrames > 5 && jumpMoves == jumpFrames, $"and both jump ({jumpMoves}/{jumpFrames} frames)");
        Check(inZone == 0, $"no foot of the lead in a safe zone ({inZone} frames)");

        // the end: E was how it began, the player walking off ends it as any emote
        me.DanceId = 0;
        double until = Net.ClockSync.ServerNow + 40;
        float back = 9f;
        while (Net.ClockSync.ServerNow < until)
        {
            await Frame();
            worstStep = MathF.Max(worstStep, (figure.Position - last).Length());
            last = figure.Position;
            if (artists.PlanNow is { } p) back = new Vector2(artists.LeadState.X - p.X, artists.LeadState.Z - p.Z).Length();
            if (artists.Partner == 0 && back < 0.05f) break;
        }
        Check(artists.Partner == 0 && back < 0.05f, $"the duet over, the lead is back on the show's plan ({F(back)} m off it)");
        await Wait(1.0);
        Check(MathF.Abs(me.DrawnFigure!.Gaze) < 0.01f && me.DrawnFigure.Basis.IsEqualApprox(Basis.Identity), "and the player's figure is turned back as before");
        Check(worstStep <= 0.3f, $"the lead never jumps ({F(worstStep)} m in a frame at most)");
        Finish();
    }

    /// <summary>The angle, flat, between where <paramref name="facing"/> points and <paramref name="to"/>, deg.</summary>
    private static float Off(Vector3 facing, Vector3 to)
    {
        var a = new Vector2(facing.X, facing.Z).Normalized();
        var b = new Vector2(to.X, to.Z).Normalized();
        return Mathf.RadToDeg(MathF.Acos(Math.Clamp(a.Dot(b), -1f, 1f)));
    }

    private (SubViewport Port, Camera3D Camera, string Name) View(string name)
    {
        var port = new SubViewport { Size = new Vector2I(1280, 720), RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Msaa3D = Viewport.Msaa.Msaa4X };
        AddChild(port);
        var camera = new Camera3D { Fov = 38f, Far = 800f };
        port.AddChild(camera);
        camera.MakeCurrent();
        return (port, camera, name);
    }
}
