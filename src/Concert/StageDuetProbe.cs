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
/// <para>
/// The program too (the camera on air, what the screens and a recording show): through a drop's sequence both heads in and
/// neither hidden, both whole at the jump, both heads in at the glances; the shares of its shots; pictures <c>program_*.png</c>.
/// <c>--stageduetblind</c> measures the director as it was before it knew the duet. <c>--stageduetcheck none</c>: no CD, the
/// desk's made-up songs; a concert whose lead keeps to the decks (a DJ, <c>--concert 9</c>) checks the unison only.
/// </para>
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

    /// <summary>What the program showed through the duet.</summary>
    private sealed class Program
    {
        public int Sequence, SequenceHeads, SequenceClear, SequenceCovered, Unison, Jump, JumpWhole, Glance, GlanceHeads, Paired, CutsAtJump;
        public readonly Dictionary<ShotKind, int> Kinds = new();
        public float JumpFill, UnisonFill;
        public readonly Dictionary<string, int> Coverers = new();
        public float LeadUp, PlayerUp, Hands = 9f, StandLead = 9f, StandPlayer = 9f, Highest;
        public int Cam = -1;
        public ShotKind Kind;
        public readonly HashSet<string> Taken = new();
    }

    private static float Ankle(Avatar.SkinnedFigure f) =>
        MathF.Min((f.GlobalTransform * f.BoneAt(Avatar.HumanMeshBuilder.BoneFootL)).Y, (f.GlobalTransform * f.BoneAt(Avatar.HumanMeshBuilder.BoneFootR)).Y) - f.GlobalPosition.Y;

    private async Task Watch(Program p, string folder, double beat, double held)
    {
        var cams = _rig!.Cameras;
        var artists = cams.Performers!;
        var me = _me!;
        if (me.DrawnFigure is not { } mine || artists.Lead is not { } lead) return;
        var duet = artists.DuetNow;
        var shot = cams.OnAirShot;
        bool cut = shot.Cam != p.Cam || shot.Kind != p.Kind;
        (p.Cam, p.Kind) = (shot.Cam, shot.Kind);
        float leadAnkle = Ankle(lead), myAnkle = Ankle(mine);
        if (duet.Move is StageMove.StepTouch or StageMove.HeadNodGroove) (p.StandLead, p.StandPlayer) = (MathF.Min(p.StandLead, leadAnkle), MathF.Min(p.StandPlayer, myAnkle));
        if (artists.Pairing == null || artists.Choreography is not { } plan) return;
        p.Paired++;
        p.Kinds[shot.Kind] = p.Kinds.GetValueOrDefault(shot.Kind) + 1;
        if (!cams.ReadDuet(mine, out var seen)) return;
        int k = plan.DropOver(beat, beat + 0.001);
        if (k >= 0)
        {
            double at = plan.DropAt(k).At;
            p.Sequence++;
            if (seen.Heads) p.SequenceHeads++;
            if (seen.Clear) p.SequenceClear++;
            if (seen.Covered >= 0)
            {
                p.SequenceCovered++;
                string who = $"{CameraRig.Names[seen.Covered]} on {CameraRig.Names[shot.Cam]}";
                p.Coverers[who] = p.Coverers.GetValueOrDefault(who) + 1;
            }
            if (cut && beat > at - 1 && beat < at + 1) p.CutsAtJump++;
        }
        if (duet.Move == StageMove.JumpOnDrop)
        {
            p.Jump++;
            if (seen.Whole) p.JumpWhole++;
            if (seen.Whole) p.JumpFill = MathF.Max(p.JumpFill, seen.Fill);
            p.LeadUp = MathF.Max(p.LeadUp, leadAnkle - p.StandLead);
            p.PlayerUp = MathF.Max(p.PlayerUp, myAnkle - p.StandPlayer);
        }
        if (duet.Move == StageMove.Pogo)
            foreach (int a in new[] { Avatar.HumanMeshBuilder.BoneHandL, Avatar.HumanMeshBuilder.BoneHandR })
                foreach (int b in new[] { Avatar.HumanMeshBuilder.BoneHandL, Avatar.HumanMeshBuilder.BoneHandR })
                    p.Hands = MathF.Min(p.Hands, (lead.GlobalTransform * lead.BoneAt(a)).DistanceTo(mine.GlobalTransform * mine.BoneAt(b)));
        // standing, hands down: the figures' own height
        if (k < 0 && shot.Kind == ShotKind.Pair && duet.Move is StageMove.StepTouch or StageMove.HeadNodGroove) { p.Unison++; p.UnisonFill += seen.Fill; }
        bool glance = k < 0 && held > 0.35;
        if (glance)
        {
            p.Glance++;
            if (seen.Heads) p.GlanceHeads++;
        }

        string? name = null;
        float up = p.StandLead > 1f ? 0f : MathF.Min(leadAnkle - p.StandLead, myAnkle - p.StandPlayer);
        if (shot.Kind == ShotKind.Guest && p.Taken.Add("single_player")) name = "single_player";
        else if (glance && held > 0.5 && shot.Kind == ShotKind.PairClose && p.Taken.Add("glance")) name = "glance";
        else if (duet.Move == StageMove.CrouchToCrowd && duet.MoveBeats > 2f && p.Taken.Add("windup")) name = "windup";
        else if (duet.Move == StageMove.JumpOnDrop && up > p.Highest + 0.02f) (p.Highest, name) = (up, "jump");
        else if (duet.Move == StageMove.Pogo && duet.MoveBeats > 2.5f && p.Taken.Add("pogo")) name = "pogo";
        else if (k < 0 && !duet.Eyes && shot.Kind == ShotKind.Pair && duet.MoveBeats > 3f && p.Taken.Add("unison")) name = "unison";
        if (name == null) return;
        cams.ProgramTexture.GetImage().SavePng(Path.Combine(folder, $"program_{name}.png"));
        Log($"  program {name} at beat {F((float)beat, 1)}: {shot.Kind} on {CameraRig.Names[shot.Cam]}, {duet.Move}, heads {seen.Heads}, whole {seen.Whole}, clear {seen.Clear}, fill {F(100f * seen.Fill, 0)} %, covered by {(seen.Covered < 0 ? "nothing" : CameraRig.Names[seen.Covered])}, feet up {F(up)} m");
    }

    private static string Share(int n, int of) => of == 0 ? "no frame" : $"{n}/{of} ({F(100f * n / of, 1)} %)";

    /// <summary>A foot's contact with the deck: how far its ankle moved while down, as the two walk (#3058).</summary>
    private sealed class Contact
    {
        private Vector3 _on;
        private bool _down;
        private float _far, _floor = float.MaxValue;
        public readonly List<float> Drifts = new();

        public void Step(Vector3 ankle, float up, bool walking)
        {
            _floor = MathF.Min(_floor, up);
            bool down = walking && up < _floor + 0.006f;
            if (down && !_down) (_on, _far) = (ankle, 0f);
            else if (down) _far = MathF.Max(_far, new Vector2(ankle.X - _on.X, ankle.Z - _on.Z).Length());
            else if (_down) Drifts.Add(_far);
            _down = down;
        }
    }

    /// <summary>What the two did as they walked and danced out of step (#3058).</summary>
    private sealed class Walked
    {
        public readonly Contact[] Feet = { new(), new(), new(), new() };
        public float Lead, Player, Closest = 9f, StillPlayer, StillLead, WorstLag;
        public int Following, Canon, CanonLeadLate, Still, Walking, NoStep;
        public float OffPlan, Turned;
        public Vector3? LeadWas, PlayerWas;
        // the lead's free arm in the walking cells: frames, frames with the hand over the shoulder, the longest it stayed put (beats)
        public int ArmFrames, ArmUp;
        public float ArmHeld;
        public Vector3? HandAt;
        public double HandSince;
    }

    private void FreeArm(Walked w, ConcertPerformers artists, Avatar.SkinnedFigure lead)
    {
        double beat = artists.DuetBeat;
        var move = artists.LeadDrawn?.Move;
        if (artists.Choreography?.Travels((long)(beat / StageDuet.Cell)) != true
            || move != Avatar.HumanMeshBuilder.StageMoveIndex(StageMove.StepTouch) && move != Avatar.HumanMeshBuilder.StageMoveIndex(StageMove.Grapevine))
        {
            w.HandAt = null;
            return;
        }
        // the rig's right: the hand without the microphone, and its shoulder
        var hand = lead.BoneAt(Avatar.HumanMeshBuilder.BoneHandR);
        var shoulder = lead.BoneAt(Avatar.HumanMeshBuilder.BoneHandR - 3);
        w.ArmFrames++;
        if (hand.Y > shoulder.Y) w.ArmUp++;
        if (w.HandAt is not { } was || was.DistanceTo(hand - shoulder) > 0.08f) (w.HandAt, w.HandSince) = (hand - shoulder, beat);
        else w.ArmHeld = MathF.Max(w.ArmHeld, (float)(beat - w.HandSince));
    }

    private void Walk(Walked w, ConcertPerformers artists, Avatar.SkinnedFigure lead, Avatar.SkinnedFigure mine, double held, double beat)
    {
        var me = _me!;
        var at = lead.GlobalPosition;
        var plan = artists.Pairing;
        // walking on the way, turned to the crowd (the turn out of the walk over is a turn, not a slide)
        bool walking = artists.Following && artists.LeadState.Speed > 0.35f && MathX.FlatLength(me.Velocity) > 0.35f
            && (-mine.GlobalBasis.Z with { Y = 0f }).AngleTo(artists.CrowdWay(me) with { Y = 0f }) < 0.35f;
        if (walking)
        {
            w.Walking++;
            if (artists.PartnerStep(me, 0f) == null) w.NoStep++;
            if (artists.PartnerPlan(me.GetInstanceId()) is { } path)
            {
                var spot = path.At(artists.DuetBeat + (plan?.Offset ?? 0));
                var here = artists.ToLocal(me.GlobalPosition);
                var there = _rig!.Plan!.StagePoint(spot.X, 0f, spot.Z);
                w.OffPlan = MathF.Max(w.OffPlan, new Vector2(here.X - there.X, here.Z - there.Z).Length());
                w.Turned = MathF.Max(w.Turned, Mathf.RadToDeg((-mine.GlobalBasis.Z with { Y = 0f }).AngleTo(artists.CrowdWay(me) with { Y = 0f })));
            }
        }
        for (int i = 0; i < 4; i++)
        {
            var f = i < 2 ? lead : mine;
            var ankle = f.GlobalTransform * f.BoneAt(i % 2 == 0 ? Avatar.HumanMeshBuilder.BoneFootL : Avatar.HumanMeshBuilder.BoneFootR);
            w.Feet[i].Step(ankle, ankle.Y - f.GlobalPosition.Y, walking);
        }
        FreeArm(w, artists, lead);
        if (artists.Following)
        {
            w.Following++;
            if (w.LeadWas is { } l) w.Lead += new Vector2(at.X - l.X, at.Z - l.Z).Length();
            if (w.PlayerWas is { } p) w.Player += new Vector2(me.GlobalPosition.X - p.X, me.GlobalPosition.Z - p.Z).Length();
            w.Closest = MathF.Min(w.Closest, new Vector2(at.X - me.GlobalPosition.X, at.Z - me.GlobalPosition.Z).Length());
            // a glance or a drop's sequence, once the walk before it has had a moment to settle
            if (held > 0.35 || artists.Choreography?.DropOver(beat - 1, beat) >= 0)
            {
                w.Still++;
                w.StillPlayer = MathF.Max(w.StillPlayer, MathX.FlatLength(me.Velocity));
                w.StillLead = MathF.Max(w.StillLead, artists.LeadState.Speed);
            }
        }
        w.LeadWas = artists.Following ? at : null;
        w.PlayerWas = artists.Following ? me.GlobalPosition : null;
        if (plan is { } pair && me.DrawnDance is { } a && artists.LeadDanceNow is { } b)
        {
            float diff = Beats(a) - Beats(b);
            if (MathF.Abs(diff) > 0.4f)
            {
                w.Canon++;
                if (pair.Lead.LagAt(artists.DuetBeat + pair.Offset) > 0f || pair.Other.LagAt(artists.DuetBeat + pair.Offset) < 0f) w.CanonLeadLate++;
            }
            w.WorstLag = MathF.Max(w.WorstLag, MathF.Abs(diff));
        }
    }

    private static float Beats(in Avatar.DanceParams d) => (d.Bar + d.BarPhase) * 4f;

    /// <summary>How far, in beats, the two are apart beyond their planned canon (#3058).</summary>
    internal static float OffCanon(ConcertPerformers artists, in Avatar.DanceParams mine, in Avatar.DanceParams theirs)
    {
        double on = artists.DuetBeat;
        float lag = artists.Pairing is { } canon ? canon.Lead.LagAt(on + canon.Offset) - canon.Other.LagAt(on + canon.Offset) : 0f;
        return MathF.Abs(Beats(mine) - Beats(theirs) - lag);
    }

    /// <summary>The two walking over to their spots (#3058): when each gets there, how near they come, and that the lead neither turns back nor is re-placed.</summary>
    private sealed class Approach
    {
        public float Player = -1f, Lead = -1f, Closest = 9f, Turned;
        public int Turns, Places;
        private object? _place;
        private Vector2 _was, _way;
        private float _clock, _sample;
        private double _from = double.NaN;

        public bool Done => Player >= 0f && Lead >= 0f;

        public void Step(ConcertPerformers artists, FootPlayer me, float dt)
        {
            if (Done) return;
            // the song's clock: a long frame is time too
            double now = Net.ClockSync.ServerNow;
            if (double.IsNaN(_from)) _from = now;
            _clock = (float)(now - _from);
            var (mine, theirs) = artists.WayErrors(me);
            if (Player < 0f && mine < 0.25f) Player = _clock;
            if (Lead < 0f && theirs < 0.25f && artists.Pairing != null) Lead = _clock;
            var lead = artists.Lead!.GlobalPosition;
            Closest = MathF.Min(Closest, new Vector2(lead.X - me.GlobalPosition.X, lead.Z - me.GlobalPosition.Z).Length());
            if (artists.DuetPlaceNow is { } place && !ReferenceEquals(place, _place))
            {
                if (_place != null) Places++;
                _place = place;
            }
            _sample += dt;
            if (_sample < 0.3f) return;
            _sample = 0f;
            var at = new Vector2(lead.X, lead.Z);
            var moved = at - _was;
            _was = at;
            if (moved.Length() < 0.12f || moved.Length() > 2f) return;
            if (_way != default)
            {
                float turn = Mathf.RadToDeg(MathF.Abs(moved.AngleTo(_way)));
                Turned = MathF.Max(Turned, turn);
                if (turn > 90f) Turns++;
            }
            _way = moved;
        }

        public string Says => $"the player there after {F(Player, 1)} s, the lead after {F(Lead, 1)} s, nearest {F(Closest)} m, {Places} new places, the lead's way turns at most {F(Turned, 0)} deg ({Turns} turns back)";
    }

    private void CheckApproach(Approach a, string when)
    {
        Log($"walking over {when}: {a.Says}");
        Check(a.Done && MathF.Abs(a.Player - a.Lead) < 3f, $"{when}, both reach their spots together ({F(a.Player, 1)} s and {F(a.Lead, 1)} s)");
        // one new plan as they set off, at most one more on arrival: never a re-placing every second
        Check(a.Places <= 2 && a.Turns <= 1 && a.Closest > 0.9f, $"{when}, the lead neither hops nor turns back ({a.Places} new places, {a.Turns} turns back, nearest {F(a.Closest)} m)");
    }

    /// <summary>The partner's own wish takes them off the way at once, the emote going on; walking back, the two walk over together again.</summary>
    private async Task OwnWish()
    {
        var me = _me!;
        var artists = _rig!.Cameras.Performers!;
        var plan = _rig.Plan!;
        float side = MathF.Sign(_rig.ToLocal(me.GlobalPosition).X - _rig.ToLocal(artists.Lead!.GlobalPosition).X);
        var away = _rig.GlobalBasis * (plan.StagePoint(side == 0f ? 1f : side, 0f, 0f) - plan.StagePoint(0f, 0f, 0f));
        var from = me.GlobalPosition;
        me.WalkControls = () => (away, false);
        await Wait(2.0);
        var went = me.GlobalPosition - from;
        Check(!me.DuetWalksThem && me.DancingDuet && went.Normalized().Dot(away.Normalized()) > 0.95f && went.Length() > 2f,
            $"their own wish takes them at once and the emote goes on ({F(went.Length())} m their own way, walked {me.DuetWalksThem})");
        me.WalkControls = () => (Vector3.Zero, false);
        await Wait(3.0);
        var back = new Approach();
        double until = Net.ClockSync.ServerNow + 20;
        // back towards the spot with their own wish, then let go
        me.WalkControls = () =>
        {
            var spot = artists.WaySpot(artists.DuetBeat);
            var to = (_rig.ToGlobal(plan.StagePoint(spot.X, plan.Event.DeckHeight, spot.Z)) - me.GlobalPosition) with { Y = 0f };
            return (to.Length() > 1.2f ? to.LimitLength(0.5f) : Vector3.Zero, false);
        };
        while (artists.WayErrors(me).Partner > 1.2f && Net.ClockSync.ServerNow < until)
        {
            await Frame();
            back.Step(artists, me, (float)GetProcessDeltaTime());
        }
        me.WalkControls = null;
        until = Net.ClockSync.ServerNow + 30;
        while (!back.Done && Net.ClockSync.ServerNow < until)
        {
            await Frame();
            back.Step(artists, me, (float)GetProcessDeltaTime());
        }
        Check(me.DuetWalksThem, "back near their spot, they are walked again");
        CheckApproach(back, "back from their own walk");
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
            if (cd?.Analysis == null || cd.Bpm < 1f) continue;
            double drop = cd.Analysis.Drops?.FirstOrDefault(d => d > Lead && d < cd.Duration - 15) ?? 0;
            // without a drop (only when asked for by name): from the middle of the song
            if (drop <= 0 && only.Length == 0) continue;
            (_cd, _drop, _t0) = (cd, drop, drop > 0 ? drop - Lead : cd.Duration * 0.3);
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
        bool desk = cds == "none";
        if (!desk && !Choose(cds)) { Check(false, "a CD with a drop in " + cds); Finish(); return; }
        if (_cd != null) CdLibrary.Instance?.AddForCheck(_cd);
        ConcertCameras.DuetBlind = CmdArgs.Has("--stageduetblind");
        ConcertCameras.ProgramWanted++;
        bool dj = plan.Event.Genre is Genre.Electronic;
        Log($"{plan.Event.Genre} concert, {(desk ? "no CD" : "a CD")}{(ConcertCameras.DuetBlind ? ", the director blind to the duet" : "")}");
        _begin = Net.ClockSync.ServerNow;
        var me = _me;
        var artists = _rig.Cameras.Performers!;
        await Wait(0.5);
        artists.Rejoin();

        float deck = plan.Event.DeckHeight, leadZ = -plan.Event.Depth * 0.35f;
        me.DebugThirdPerson(true);
        // beside the lead as they stand: the desk's own songs have them walking from the start
        var (atX, atZ) = desk ? (artists.LeadState.X + 1.8f, MathF.Min(artists.LeadState.Z + 2.4f, leadZ + 2.4f)) : (1.8f, leadZ + 2.4f);
        me.GlobalPosition = _rig.ToGlobal(plan.StagePoint(atX, deck, atZ)) + Vector3.Up * 0.05f;
        me.Velocity = Vector3.Zero;
        await Wait(1.5);
        Log($"at the start: {_rig.Desk.Section}, CD {_rig.Music.Song?.Id}, desk music {_rig.Desk.Music != null}, lead dancing {artists.LeadDanceNow != null}, {F(me.GlobalPosition.DistanceTo(artists.Lead!.GlobalPosition))} m away");
        Check(me.DuetInteraction()?.Text == $"Dance with {plan.Event.Artist}", $"the prompt offers the duet ({me.DuetInteraction()?.Text})");
        me.TryInteract();
        await Frame();
        Check(me.DancingDuet, "E starts the duet");

        // its own folder when two run side by side
        string folder = ProjectSettings.GlobalizePath("res://test_output/" + (CmdArgs.Has("--stageduetout") ? CmdArgs.Value("--stageduetout") : "duet"));
        DirAccess.MakeDirRecursiveAbsolute(folder);
        foreach (var old in DirAccess.GetFilesAt(folder)) if (old.EndsWith(".png")) DirAccess.RemoveAbsolute(Path.Combine(folder, old));
        var views = new[] { View("front"), View("side") };

        double dropBeat = double.PositiveInfinity;
        if (_cd != null && _drop > 0)
        {
            double per = 60.0 / _cd.Bpm, first = _cd.BeatOffset + (_cd.Analysis?.Downbeat ?? 0) * per;
            dropBeat = Math.Round((_drop - first) / per);
        }
        double Beat() => _cd != null ? ConcertPerformers.GridBeats(_cd, SongT() - _rig.Music.HeardDelay) : artists.DuetBeat;
        var over = new Approach();
        if (!dj)
        {
            // from their own eye they are not walked: the lead comes over and only the lead moves
            me.DebugThirdPerson(false);
            double wait = Net.ClockSync.ServerNow + 30;
            while (artists.Pairing == null && Net.ClockSync.ServerNow < wait) await Frame();
            var stood = me.GlobalPosition;
            await Wait(3.0);
            Check(artists.Pairing != null && me.GlobalPosition.DistanceTo(stood) < 0.05f, $"in first person they are not walked ({F(me.GlobalPosition.DistanceTo(stood))} m)");
            me.DebugThirdPerson(true);
        }
        var seen = new Program();
        var walked = new Walked();

        var figure = artists.Lead!;
        var zones = plan.SafeZones;
        int same = 0, joined = 0, inZone = 0;
        int frames = 0;
        ulong stepped = Time.GetTicksMsec();
        double beatBefore = artists.DuetBeat;
        float worstPhase = 0f, worstStep = 0f, stepFrame = 0f, frameBefore = 0f, arrivedAt = -1f, dz = 9f;
        void Step(float moved)
        {
            ulong now = Time.GetTicksMsec();
            float real = (now - stepped) / 1000f;
            stepped = now;
            // the figure is placed at a frame's start and read at its end, so the walk of a long frame shows in the next one, a short one:
            // what counts is how far past a brisk walk over the two they are
            float past = moved - 2f * (real + frameBefore);
            float was = frameBefore;
            double song = artists.DuetBeat - beatBefore;
            beatBefore = artists.DuetBeat;
            frameBefore = real;
            if (past > 0.3f) Log($"the lead moved {F(moved)} m in a frame of {F(real)} s after one of {F(was)} s, the song {F((float)song)} beats on, at beat {F((float)artists.DuetBeat)}, partner {artists.Partner != 0}, speed {F(artists.LeadState.Speed)}");
            if (past > worstStep) (worstStep, stepFrame) = (past, real);
        }
        Vector3 last = figure.Position;
        int glance = 0, glanceOk = 0, jumpFrames = 0, jumpMoves = 0, faceOk = 0;
        float worstGlance = 0f, worstFace = 0f;
        var taken = new HashSet<string>();
        double start = Net.ClockSync.ServerNow, held = 0;
        // past the drop's sequence and a few cuts more, or the same length with none
        while (Net.ClockSync.ServerNow - start < 100 && (double.IsInfinity(dropBeat) ? Net.ClockSync.ServerNow - start < 60 : Beat() < dropBeat + 48))
        {
            await Frame();
            // after the draw: what is measured is what the picture shows
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            double beat = Beat();
            var duet = artists.DuetNow;
            if (!dj) over.Step(artists, me, (float)GetProcessDeltaTime());
            Step((figure.Position - last).Length());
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
                // apart by their canon's beats and nothing else
                float off = OffCanon(artists, mine, theirs);
                worstPhase = MathF.Max(worstPhase, off);
                if (mine.Move == theirs.Move && off < 0.01f) same++;
            }
            // the desk's made-up song: its next drop, as it comes
            if (double.IsInfinity(dropBeat) && desk && artists.Choreography is { } made && made.DropOver(beat, beat + 40) is >= 0 and var next
                && made.DropAt(next).At > beat + 12) dropBeat = made.DropAt(next).At;
            // (a glance while they still walk over to their spots is not one yet)
            held = (dj || over.Done) && duet.Eyes && duet.Face < 0.5f ? held + GetProcessDeltaTime() : 0;
            await Watch(seen, folder, beat, held);
            if (me.DrawnFigure is { } drawn) Walk(walked, artists, figure, drawn, held, beat);
            if (!beside && !artists.Following) continue;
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
            float apartBeats = me.DrawnDance is { } m1 && artists.LeadDanceNow is { } m2 ? MathF.Abs(Beats(m1) - Beats(m2)) : 0f;
            if (artists.Following && artists.LeadState.Speed > 0.5f && MathX.FlatLength(me.Velocity) > 0.5f && !taken.Contains("7_walk")) shot = "7_walk";
            else if (artists.Following && artists.LeadState.Speed > 0.5f && duet.MoveBeats > 4.5f && !taken.Contains("8_walk_on")) shot = "8_walk_on";
            else if (apartBeats > 0.9f && !taken.Contains("9_canon")) shot = "9_canon";
            else if (!duet.Eyes && duet.Face < 0.01f && duet.MoveBeats > 2f && beat < dropBeat - 12) shot = "1_unison";
            else if (held > 0.5) shot = "2_glance";
            else if (duet.Move == StageMove.CrouchToCrowd && duet.MoveBeats > 2f) shot = "3_windup";
            else if (duet.Move == StageMove.JumpOnDrop && duet.MoveBeats is > 1.4f and < 1.7f) shot = "4_jump";
            else if (duet.Move == StageMove.Pogo && duet.MoveBeats > 2.5f) shot = "5_pogo";
            else if (duet.Move == StageMove.OverheadClap && duet.MoveBeats > 2f && duet.Face < 0.6f && beat > dropBeat) shot = "6_clapout";

            // a picture stalls frames, the player's steps with them and not the song: none while the walk over is measured
            if (!dj && !over.Done) shot = null;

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
                if (shot == "9_canon") Log($"  canon picture: {F(apartBeats)} beats apart");
                Log($"  picture {shot} at beat {F((float)beat, 1)}: {duet.Move}, face {F(duet.Face)}, look {F(duet.Look)}, heads {F(headErr, 0)} deg, bodies {F(bodyErr, 0)} deg");
                last = figure.Position;
            }
        }

        if (dj)
            Check(frames > 300 && same == frames && artists.Pairing == null && seen.Paired == 0, $"the DJ keeps to the decks and the player dances their move at their phase ({same}/{frames} frames, worst phase {F(worstPhase, 4)})");
        else
        {
            Check(arrivedAt >= 0 && dz < 0.35f, $"the lead comes beside the player, at their depth ({F(dz)} m)");
            Check(joined > 300 && frames > 0 && same == frames, $"both figures draw the same move, apart only by their canon ({same}/{frames} frames, worst {F(worstPhase, 4)} beats)");
            var drifts = walked.Feet.Select(f => f.Drifts).ToArray();
            float Share95(IEnumerable<float> d) { var all = d.OrderBy(x => x).ToArray(); return all.Length == 0 ? 0f : all[(int)(0.95f * (all.Length - 1))]; }
            var leadFeet = drifts[0].Concat(drifts[1]).ToArray();
            var myFeet = drifts[2].Concat(drifts[3]).ToArray();
            Log($"travel: {walked.Following} frames on the pair's way, the lead walked {F(walked.Lead)} m, the player {F(walked.Player)} m, nearest {F(walked.Closest)} m");
            Log($"travel: {walked.Walking} frames walking, {walked.NoStep} without the planted steps, the player up to {F(walked.OffPlan)} m off the plan, the figure up to {F(walked.Turned, 0)} deg off the crowd");
            Log($"travel: planted ankles while walking: lead {leadFeet.Length} contacts, 95 % within {F(100f * Share95(leadFeet), 1)} cm; player {myFeet.Length} contacts, 95 % within {F(100f * Share95(myFeet), 1)} cm");
            Log($"travel: contacts (cm) lead {string.Join(' ', leadFeet.Select(x => F(100f * x, 1)))}; player {string.Join(' ', myFeet.Select(x => F(100f * x, 1)))}");
            Log($"canon: {walked.Canon} frames out of step ({walked.CanonLeadLate} with the lead the late one), up to {F(walked.WorstLag)} beats");
            if (!desk)
            {
                Check(walked.ArmFrames > 100 && walked.ArmUp >= walked.ArmFrames / 4 && walked.ArmHeld <= 2.5f,
                    $"walking, the lead's free arm dances: over the shoulder in {Share(walked.ArmUp, walked.ArmFrames)}, still {F(walked.ArmHeld)} beats at most");
                Check(walked.Lead > 2f && walked.Player > 2f, $"the two travel the stage (lead {F(walked.Lead)} m, player {F(walked.Player)} m)");
                Check(walked.Closest >= 1.1f, $"never on top of each other ({F(walked.Closest)} m)");
                Check(walked.Still > 10 && walked.StillPlayer < 0.2f && walked.StillLead < 0.05f, $"both stand through the glances and the drop ({walked.Still} frames, player {F(walked.StillPlayer)} m/s, lead {F(walked.StillLead)} m/s)");
                Check(leadFeet.Length > 5 && Share95(leadFeet) < 0.04f, $"the lead's feet stay where they land ({F(100f * Share95(leadFeet), 1)} cm)");
                Check(myFeet.Length > 5 && Share95(myFeet) < 0.06f, $"and the player's ({F(100f * Share95(myFeet), 1)} cm)");
                Check(walked.Canon > 30, $"one of them dances behind or ahead now and then ({walked.Canon} frames)");
            }
            Check(glance > 20 && glanceOk >= glance * 0.95f, $"at a glance each head is on the other within 15 deg ({glanceOk}/{glance} frames, worst {F(worstGlance, 0)})");
            if (jumpFrames > 0 || _drop > 0)
            {
                Check(jumpFrames > 5 && faceOk == jumpFrames, $"at the drop both face each other within 20 deg ({faceOk}/{jumpFrames} frames, worst {F(worstFace, 0)})");
                Check(jumpFrames > 5 && jumpMoves == jumpFrames, $"and both jump ({jumpMoves}/{jumpFrames} frames)");
            }
            Check(inZone == 0, $"no foot of the lead in a safe zone ({inZone} frames)");

            int two = seen.Kinds.GetValueOrDefault(ShotKind.Pair) + seen.Kinds.GetValueOrDefault(ShotKind.PairClose) + seen.Kinds.GetValueOrDefault(ShotKind.TwoShot);
            Log($"program: {seen.Paired} frames in the duet: {string.Join(", ", seen.Kinds.OrderByDescending(x => x.Value).Select(x => $"{x.Key} {F(100f * x.Value / seen.Paired, 1)} %"))}; two-shots {Share(two, seen.Paired)}");
            Log($"program: jump {F(seen.LeadUp)} m (lead) and {F(seen.PlayerUp)} m (player) off the deck; the hands come within {F(seen.Hands)} m in the pogo");
            if (seen.Sequence > 0)
                Log($"program: an operator or a camera body covers a dancer in {Share(seen.SequenceCovered, seen.Sequence)} of the drop's sequence; {string.Join(", ", seen.Coverers.Select(x => $"{x.Key} {x.Value}"))}");
            Log($"program: the two fill {F(100f * seen.JumpFill, 0)} % of the height at the jump, {(seen.Unison == 0 ? "no unison two-shot" : F(100f * seen.UnisonFill / seen.Unison, 0) + " % in unison")}");
            void Program(bool good, string what)
            {
                if (ConcertCameras.DuetBlind) Log("before: " + what);
                else Check(good, what);
            }
            if (seen.Sequence > 0 || _drop > 0)
            {
                Program(seen.Sequence > 100 && seen.SequenceHeads >= seen.Sequence * 0.95f, $"the program holds both heads through the drop's sequence ({Share(seen.SequenceHeads, seen.Sequence)})");
                Program(seen.SequenceClear >= seen.Sequence * 0.95f, $"neither hidden there ({Share(seen.SequenceClear, seen.Sequence)})");
                Program(seen.Jump > 5 && seen.JumpWhole == seen.Jump, $"both whole at the jump ({Share(seen.JumpWhole, seen.Jump)})");
                Program(seen.CutsAtJump == 0, $"no cut within a beat of the jump ({seen.CutsAtJump})");
            }
            Program(seen.Glance > 20 && seen.GlanceHeads >= seen.Glance * 0.95f, $"both heads in the picture at the glances ({Share(seen.GlanceHeads, seen.Glance)})");
        }

        if (!dj)
        {
            CheckApproach(over, "at the start");
            await OwnWish();
        }

        // the end: E was how it began, the player walking off ends it as any emote
        me.DanceId = 0;
        double until = Net.ClockSync.ServerNow + 40;
        float back = 9f;
        while (Net.ClockSync.ServerNow < until)
        {
            await Frame();
            Step((figure.Position - last).Length());
            last = figure.Position;
            if (artists.PlanNow is { } p) back = new Vector2(artists.LeadState.X - p.X, artists.LeadState.Z - p.Z).Length();
            if (dj || artists.Partner == 0 && back < 0.05f) break;
        }
        if (!dj) Check(artists.Partner == 0 && back < 0.05f, $"the duet over, the lead is back on the show's plan ({F(back)} m off it)");
        await Wait(1.0);
        Check(MathF.Abs(me.DrawnFigure!.Gaze) < 0.01f && me.DrawnFigure.Basis.IsEqualApprox(Basis.Identity), "and the player's figure is turned back as before");
        Check(worstStep <= 0.3f, $"the lead never jumps ({F(worstStep)} m past a walk in a frame at most, a frame of {F(stepFrame)} s)");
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
