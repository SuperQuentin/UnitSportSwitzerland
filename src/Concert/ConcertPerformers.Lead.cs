using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Avatar;

namespace UnitSport.Concert;

/// <summary>
/// The lead on the stage (#2597): a singer goes where their <see cref="ShowBlocking"/> has them, their feet where
/// <see cref="StageFeet"/> puts them, posed every frame (one skinned figure: bones only). The rest of the artists roam about
/// their marks (<see cref="RoamPath"/>), stepping the same way. A DJ and the jazz quartet keep their posts.
/// </summary>
public partial class ConcertPerformers
{
    private StageFloor? _floor;
    private IStageBlocking? _source;
    private DeskBlocking? _desked;
    private StageRest? _rest;
    private readonly Dictionary<(int Cd, CdAnalysis? Analysis), ShowBlocking> _songs = new();
    private StageState _shown;
    private bool _placed;
    private double _lastBeat, _lastAt;
    private float _lift;

    /// <summary>
    /// Puts the lead on their plan at the next frame instead of walking them to it: a check that starts in the middle of a song measures the show, not the
    /// walk there.
    /// </summary>
    internal void Rejoin()
    {
        _placed = false;
        _source = null;
        _handMic = -1f;
    }

    private StageRest? _held;

    /// <summary>Puts the lead on their mark and keeps them there: a check of their turning needs one who is not walking off while it looks.</summary>
    internal void HoldAtHome()
    {
        if (_floor == null) return;
        _held = new StageRest(_floor.HomeX, _floor.HomeZ, _plan.Event.Bpm);
        Rejoin();
    }

    /// <summary>The genres whose lead sings and walks the stage.</summary>
    private bool Singing => _plan.Event.Genre is Genre.Rock or Genre.Pop or Genre.HipHop or Genre.Ballad;

    /// <summary>Where the lead is and what they do now, stage frame: for the cameras' checks.</summary>
    public StageState LeadState => _shown;

    /// <summary>Where the lead's feet are, stadium frame, for the lights; null before they are placed on a plan.</summary>
    public Vector3? LeadAt => _placed ? _people[Singer].Node.Position : null;

    /// <summary>The lead on their plan <paramref name="seconds"/> from now, for the cameras that move before they do; null when they keep to a post.</summary>
    public StageState? Ahead(double seconds) => Blocking?.At(_beat + seconds * _bpm / 60.0);

    /// <summary>
    /// The plan the lead walks to <paramref name="song"/>, the same on every peer (not this peer's catch-up walk, <see cref="Blocking"/>): a CD's own on its
    /// grid (<see cref="GridBeats"/>), else whatever they keep now, on the desk's beat.
    /// </summary>
    internal IStageBlocking? PlanFor(CdInfo? song) => _floor == null ? null : song is { Bpm: >= 1f } ? SourceOf(song) : Blocking;

    /// <summary>The ground the lead has: the deck, the catwalk, and the others to walk round.</summary>
    private StageFloor FloorOf()
    {
        var e = _plan.Event;
        var areas = new List<StageArea>();
        for (int i = 1; i < _people.Count; i++)
        {
            var p = _people[i];
            if (p.Instrument is JazzInstruments.Kind.Kit) areas.Add(new StageArea(p.MarkX, p.MarkZ, 1.2f, 1.2f, false));
            else areas.Add(new StageArea(p.MarkX, p.MarkZ, p.Roam, p.Roam * 0.55f, true));
        }
        var home = _people[Singer];
        return StageFloor.Of(e, areas.ToArray(), home.MarkX, home.MarkZ, _plan.SafeZones);
    }

    private ShowBlocking PlanOf(CdInfo cd)
    {
        var key = (cd.Id, cd.Analysis);
        if (_songs.TryGetValue(key, out var plan)) return plan;
        return _songs[key] = new ShowBlocking(_floor!, SongOf(cd));
    }

    /// <summary>A CD's song as the blocking and the duet read it: bars, sections, what is sung, the drops, on its own grid.</summary>
    private StageSong SongOf(CdInfo cd)
    {
        double per = 60.0 / cd.Bpm, first = cd.BeatOffset + (cd.Analysis?.Downbeat ?? 0) * per;
        int bars = Math.Max(4, (int)((cd.Duration - first) / (4 * per)));
        var kinds = new ShowSection[bars];
        var sung = new float[bars];
        var vocal = VocalMaps.For(cd);
        for (int b = 0; b < bars; b++)
        {
            double t = first + b * 4 * per;
            kinds[b] = CdAnalysisRuntime.SectionAt(cd, t + per, out _) switch
            {
                SectionKind.Calm => ShowSection.Calm, SectionKind.Peak => ShowSection.Peak, SectionKind.Chorus => ShowSection.Chorus, _ => ShowSection.Groove,
            };
            sung[b] = vocal.Share(t, t + 4 * per);
        }
        var drops = cd.Analysis?.Drops ?? Array.Empty<float>();
        var at = new double[drops.Length];
        for (int i = 0; i < drops.Length; i++) at[i] = Math.Round((drops[i] - first) / per);
        return new StageSong(cd.Bpm, kinds, sung, at, _plan.Event.Genre == Genre.Ballad, cd.Style == MusicStyle.HipHop,
            SeedOf(Singer) ^ (uint)cd.Id * 2654435761u, cd.Hard ? HardDance.Tempo(cd) : cd.Bpm);
    }

    /// <summary>The desk's made-up song <paramref name="n"/> (no CD anywhere): its sections are all there is to plan from.</summary>
    private StageSong DeskSong(int n)
    {
        var kinds = new ShowSection[LightDesk.SongBars];
        var drops = new List<double>();
        for (int b = 0; b < kinds.Length; b++)
        {
            kinds[b] = LightDesk.FormSection(_plan.Event.Seed, n, b);
            if (kinds[b] == ShowSection.Peak && (b == 0 || kinds[b - 1] != ShowSection.Peak)) drops.Add(b * 4.0);
        }
        return new StageSong(_plan.Event.Bpm, kinds, new float[kinds.Length], drops.ToArray(), _plan.Event.Genre == Genre.Ballad,
            _plan.Event.Genre == Genre.HipHop, SeedOf(Singer) ^ (uint)n * 2654435761u);
    }

    /// <summary>
    /// The lead for this frame: whose plan and which beat of it, where they are on it (walking there when the plan has moved under
    /// them: a seek, a song cut, a late look), and the node put there, turned the way the body faces.
    /// </summary>
    private void StepLead(CdInfo? cd, double gridBeats, bool dancing, float dt)
    {
        IStageBlocking source;
        double beat;
        float bpm;
        if (cd != null)
        {
            source = SourceOf(cd);
            beat = gridBeats;
            bpm = cd.Bpm;
        }
        else if (dancing && _desk.Music == null)
        {
            source = _desked ??= new DeskBlocking(_floor!, LightDesk.SongBars, DeskSong);
            beat = _desk.Beat;
            bpm = _plan.Event.Bpm;
        }
        else
        {
            bpm = _plan.Event.Bpm;
            source = _rest ??= new StageRest(_floor!.HomeX, _floor.HomeZ, bpm);
            beat = Net.ClockSync.ServerNow % 86400.0 * bpm / 60.0;
        }

        _planNow = source.At(beat);
        // beside a duet partner (#2888), walked to and from as any change of plan
        if (_place != null && dancing) source = _place;
        if (_held != null) source = _held;

        // parted from the plan: another plan, or a beat the clock does not account for (a seek, a song cut). A stalled frame or a
        // stretch with the rig not stepped is neither: walking it off would take this peer's lead off everyone else's for bars
        double at = Net.ClockSync.ServerNow;
        bool moved = source != _source || Math.Abs(beat - _lastBeat - (at - _lastAt) * bpm / 60.0) > 2.0;
        _lastAt = at;
        var now = Blocking;
        if (moved)
        {
            _source = source;
            now = source;
            var there = source.At(beat);
            if (_placed && (new Vector2(there.X - _shown.X, there.Z - _shown.Z).Length() > 0.3f))
            {
                var way = new StageCatchUp(_shown, beat, source, bpm, _floor!);
                // to or from a tracked place somebody's mark can be in the way of: they step aside
                if (way.Until <= beat && (source as TrackedBlocking ?? _tracked) is { } t) way = t.Walk(_shown, beat, source) ?? way;
                now = way;
            }
        }
        else if (now is StageCatchUp walk && beat >= walk.Until) now = source;
        Blocking = now;
        _lastBeat = beat;
        _shown = now!.At(beat);
        _placed = true;

        // down on the catwalk and in the air off it
        bool air = false;
        var tracked = source as TrackedBlocking;
        float height = source switch
        {
            TrackedBlocking t when now == source && t.OnPlan(beat) => ((ShowBlocking)t.Plan).HeightAt(beat, out air),
            ShowBlocking s when now == source => s.HeightAt(beat, out air),
            DeskBlocking d when now == source => d.PlanAt(beat, out double local).HeightAt(local, out air),
            _ => !_floor!.Round && _shown.Z > 0f ? -_floor.CatwalkDrop : 0f,
        };
        _lift = now == source && (tracked == null || tracked.OnPlan(beat)) ? height : Mathf.MoveToward(_lift, height, dt * 1.5f);
        _air = air;
        // the bounce off the shared plan; held to a body's speed, so a seek or a new song never snaps it
        float dip = 0f;
        if (Singing && dancing && !air)
        {
            if (source is DuetPlace duet) dip = duet.Dip(beat);
            else if ((tracked?.Plan ?? source) is ShowBlocking song) dip = song.BounceAt(beat) * song.DipAt(beat);
            else if (source is DeskBlocking desk)
            {
                var plan = desk.PlanAt(beat, out double local);
                dip = plan.BounceAt(local) * plan.DipAt(local);
            }
        }
        _dip = Mathf.MoveToward(_dip, dip, dt * 0.6f);
        var lead = _people[Singer].Node;
        lead.Position = _plan.StagePoint(_shown.X, _plan.Event.DeckHeight + _lift, _shown.Z);
        var face = _plan.StagePoint(Mathf.Sin(_shown.Yaw), 0f, Mathf.Cos(_shown.Yaw)) - _plan.StagePoint(0f, 0f, 0f);
        _leadRest = new Basis(Vector3.Up, Mathf.Atan2(-face.X, -face.Z));
        _beat = beat;
        _bpm = bpm;
    }

    /// <summary>The beat of the plan the lead is at, for the checks.</summary>
    internal double Beat => _beat;
    private double _beat;
    private float _bpm, _dip;
    private bool _air;

    /// <summary>The lead's legs at this beat: the planted feet, stepping as long as there is walking just before or after.</summary>
    private HumanMeshBuilder.StageStep LeadStep()
    {
        var plan = Blocking!;
        double stepBeats = Math.Clamp(_bpm / 60.0 / _shown.StepsPerSecond, 0.5, 2.0);
        // the body as turned to a guest or a lens (positive left, a stage yaw positive right), so the feet stay where they are planted
        var step = HumanMeshBuilder.StageStep.From(StageFeet.At(plan, _beat, stepBeats), _shown with { Yaw = _shown.Yaw - _turned });
        float speed = Math.Max(_shown.Speed, Math.Max(plan.At(_beat - stepBeats).Speed, plan.At(_beat + stepBeats).Speed));
        step = step with { Moving = Mathf.Clamp(speed / 0.25f, 0f, 1f) };
        if (!_air) return step;
        // off the ground: the legs drawn up under the body
        return step with
        {
            AnkleL = new Vector3(-0.1f, 0.22f, 0.02f), ToeL = new Vector3(-0.1f, 0.17f, 0.16f),
            AnkleR = new Vector3(0.1f, 0.26f, -0.04f), ToeR = new Vector3(0.1f, 0.2f, 0.1f), Moving = 1f,
        };
    }

    /// <summary>How far the body is turned off the crowd where the lead stands, rad: the head turns back by as much.</summary>
    private float LeadOffCrowd()
    {
        if (_floor == null) return 0f;
        float crowd = _floor.Round ? Mathf.Atan2(_shown.X, _shown.Z) : 0f;
        return StageFeet.Wrap(_shown.Yaw - crowd);
    }

    // ---- the moves and the microphone ------------------------------------------------------------------

    private int _songMove, _songPrev = -1;
    private double _songFrom;
    private float _micLow = 1f;
    private MicModel? _mic;
    private HeadsetMic? _headset;
    /// <summary>How far the microphone is in the hand (<see cref="DanceParams.Mic"/>), 0 with the headset on; below 0 before the first frame.</summary>
    private float _handMic = -1f;
    private bool _wears;
    /// <summary>The tracked video shows a hand microphone: it is in that hand, and the tracked arm carries it (#3058).</summary>
    private bool _micSeen;
    /// <summary>The microphone is in the rig's right hand.</summary>
    private bool _micOther;
    /// <summary>How far the hands are together in front of the chest, changing it over.</summary>
    private float _micPass;

    /// <summary>The lead's dance as drawn and where their microphone was put, null without one in the hand: for the checks.</summary>
    internal DanceParams? LeadDrawn { get; private set; }
    internal Transform3D? MicNow => _mic is { Visible: true } ? _mic.Transform : null;

    /// <summary>The lead sings into the headset microphone (they change over with the hand at the hip).</summary>
    internal bool HeadsetOn => Singing && _handMic is >= 0f and < HumanMeshBuilder.MicInHand;
    /// <summary>A check has the headset on (or off) whatever is tracked.</summary>
    internal bool? WearHeadset { get; set; }

    /// <summary>
    /// A song whose tracked dance the show uses is sung as its video was: with the microphone in the hand it was seen in, else with a headset, all
    /// of it, so both arms are the video's; between songs the lead keeps what they had. Hand in hand with a duet's partner, and for any other
    /// song, the microphone is in the hand, the rig's left. A change of hands goes by both hands in front of the chest.
    /// </summary>
    private void StepHeadset(CdInfo? cd, double heardT, float dt)
    {
        bool other = _micOther;
        if ((Use & MotionUse.Dance) == 0 || Partner != 0) (_wears, _micSeen, other) = (false, false, false);
        else if (cd != null)
        {
            var track = cd.Motion is { Dance: > 0f } ? ConcertMotion.For(cd) : null;
            _micSeen = Singing && track is { HandMic: true };
            _wears = track is { HandMic: false };
            other = _micSeen && track!.MicHandAt(heardT) == 1;
        }
        float want = WearHeadset ?? _wears ? 0f : 1f;
        bool first = _handMic < 0f;
        _handMic = first ? want : Mathf.MoveToward(_handMic, want, dt * 2f);
        // changed over while the hands are together; at once when it is not in them
        if (first || (other != _micOther && _handMic < HumanMeshBuilder.MicInHand)) (_micOther, _micPass) = (other, 0f);
        else
        {
            _micPass = Mathf.MoveToward(_micPass, other != _micOther ? 1f : 0f, dt * 4f);
            if (_micPass >= 1f) _micOther = other;
        }
    }

    private FigureSkin? _micSkin;
    private Vector3 _micAim;

    /// <summary>
    /// The lead's move this frame: the plan's stage move, timed from where it began, or the song's own dance where the plan says so (a
    /// move that fights the microphone swapped for one that takes it, as for a player who sings).
    /// </summary>
    private void LeadMove(bool dancing, ref int move, ref float beatPhase, ref float barPhase, ref int bar)
    {
        if (move >= 0 && !HumanMeshBuilder.SingFits(_style, move)) move = HumanMeshBuilder.SingFallback(bar);
        int song = Math.Max(move, 0);
        if (song != _songMove) (_songPrev, _songFrom) = (_flash == null ? _songMove : -1, _beat);
        _songMove = song;
        if (!dancing || _shown.Move == StageMove.Dance) return;
        move = HumanMeshBuilder.StageMoveIndex(_shown.Move);
        float beats = MathF.Max(0f, _shown.MoveBeats);
        bar = (int)(beats / 4f);
        barPhase = beats / 4f - bar;
        beatPhase = beats - MathF.Floor(beats);
    }

    /// <summary>
    /// The lead's dance with the microphone (the Sing emote's own arm): at the mouth while the CD's vocal is sung, lower otherwise, crossfaded
    /// out of the move before over a beat. Between songs they keep it low and nod along.
    /// </summary>
    private DanceParams LeadDance(MusicStyle style, int move, float beatPhase, float barPhase, int bar, DanceParams? dancing, CdInfo? song, double heardT, float dt)
    {
        bool sung = dancing != null && song != null && heardT >= 0 && VocalMaps.For(song).SungAt(heardT + CdAnalysisRuntime.LipLead);
        _micLow = Mathf.MoveToward(_micLow, sung ? 0f : 1f, dt * 3f);
        var skin = _people[Singer].Node.Skin;
        if (skin != _micSkin) { _micSkin = skin; _micAim = HumanMeshBuilder.MicAtFor(skin); }
        var dance = dancing ?? new DanceParams(style, HumanMeshBuilder.StageMoveIndex(StageMove.HeadNodGroove),
            (float)(_beat - Math.Floor(_beat)), (float)(_beat / 4 - Math.Floor(_beat / 4)), 0, 1f, Level: 0.5f);
        int prev = -1;
        float blend = 1f;
        if (dancing != null && _shown.MoveBeats < 1f && Blocking != null)
        {
            var before = Blocking.At(_beat - _shown.MoveBeats - 0.05).Move;
            // (the song's next move is picked on the same beat: out of the one they were in, which a microphone in the hand hides)
            int own = _handMic < 1f && _songPrev >= 0 && _songFrom >= _beat - _shown.MoveBeats - 0.1 ? _songPrev : _songMove;
            prev = before == StageMove.Dance ? own : HumanMeshBuilder.StageMoveIndex(before);
            blend = Math.Max(0f, _shown.MoveBeats);
        }
        // the song's own dance from one move to the next: with nothing in the hands to hide it, over a beat too
        else if (dancing != null && _handMic < 1f && _songPrev >= 0 && _flash == null && _shown.Move == StageMove.Dance && _beat - _songFrom is >= 0 and < 1)
        {
            prev = _songPrev;
            blend = (float)(_beat - _songFrom);
        }
        return dance with { Bounce = _dip, Mic = _handMic, MicLow = _micLow, MicAt = _micAim, PrevMove = prev, MoveBlend = blend,
            MicOther = _micOther, MicPass = _micPass, MicSeen = _micSeen };
    }

    /// <summary>The microphone node in the lead's fist, placed from the hand's grip frame at this pose, or the headset on their head.</summary>
    private void PlaceMic(SkinnedFigure lead, DanceParams? dance, HumanMeshBuilder.StageStep? step)
    {
        LeadDrawn = dance;
        if (!Singing) return;
        bool worn = HeadsetOn;
        if (worn && _headset == null) lead.AddChild(_headset = new HeadsetMic());
        if (_headset != null) _headset.Visible = worn;
        if (_mic != null) _mic.Visible = !worn;
        if (worn) { _headset!.Wear(lead); return; }
        if (_mic == null) lead.AddChild(_mic = new MicModel());
        _mic.Transform = HumanMeshBuilder.MicNodeAt(HumanMeshBuilder.MountsFor(0f, 0f, ItemArmPose.None, 0f, dance, step: step, tracked: _pose), _micOther);
    }
}
