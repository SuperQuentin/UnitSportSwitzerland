using Godot;
using UnitSport.Audio.Cd;

namespace UnitSport.Concert;

/// <summary>
/// The auto-director reads the lead's plan ahead (#2597): a cut's cameras are chosen by where the singer will be and which way they will face while it is
/// on air, so a close shot sees their face, and the rigs set off for that place. From the song's own blocking and grid: the same on every peer.
/// </summary>
public partial class ConcertCameras
{
    /// <summary>How far ahead, s, a camera on air walks: its own lag and the singer's walk.</summary>
    private const double Anticipate = 0.6;
    /// <summary>...and aims: the smoothing of the lead's place and of the pan.</summary>
    private const double AimAhead = 0.4;
    /// <summary>A shot may come out this much looser than asked before the rig is too far for it.</summary>
    private const float Looser = 1.35f;

    private IStageBlocking? _planned;
    private CdInfo? _plannedSong;
    private double _plannedSongT, _plannedBeat;
    private Vector3 _shotLead, _shotFace;

    private void PlanFor(CdInfo? song, double songT, double beat)
    {
        _planned = Performers?.PlanFor(song);
        // this peer's lead walking to the plan (a seek, a late join) is where the cameras must look until they are on it
        if (Performers?.Blocking is StageCatchUp walk && walk.Plan == _planned) _planned = walk;
        // in a duet the lead is beside their partner, not where the show's plan has them (#2888)
        if (!DuetBlind && Performers?.DuetPlaceNow is { } duet) _planned = duet;
        _plannedSong = song is { Bpm: >= 1f } && songT >= 0 ? song : null;
        _plannedSongT = songT;
        _plannedBeat = beat;
    }

    /// <summary>The beat of the lead's plan at a beat of the desk's: a CD's plan counts on its own grid.</summary>
    private double PlanBeat(double deskBeat) => _plannedSong is { } song
        ? ConcertPerformers.GridBeats(song, _plannedSongT + (deskBeat - _plannedBeat) * 60.0 / song.Bpm)
        : deskBeat;

    /// <summary>How far off the way the lead's body faces a close shot's camera may come to stand before the shot gives way.</summary>
    private const float MostOff = 75f * MathF.PI / 180f;

    /// <summary>How far from the lead, m, a Steadicam still counts as with them.</summary>
    private const float StillAway = 6f;

    /// <summary>
    /// Whether a close shot meant to see the face has its camera round the singer's side or back where it stands now (a Steadicam's operator who could not
    /// get there, a lead gone where the plan did not say). The body's facing, not the head's: a spin is not a reason to leave.
    /// </summary>
    private bool Behind(in Shot shot, Technique how)
    {
        if (!shot.OnLead || Performers?.Ahead(0) is not { } here) return false;
        var r = _rigs[Math.Clamp(shot.Cam, 0, _rigs.Count - 1)];
        // an operator still crossing the deck: their wide hand-held lens has nobody in it
        if (r.Kind == RigKind.Steadicam && Flat(r.Position, LeadAt) > StillAway) return true;
        // a jib with the lead past its pivot would film its own arm
        if (r.ArmInView(r.Position, LeadAt)) return true;
        if (ShotGrammar.Exempt(how)) return false;
        var (_, face) = Planned(here);
        return AngleOff(LeadAt, face, r.Position) > MostOff;
    }

    /// <summary>
    /// Whether a face or a bust has lost its head out of the frame: a camera that has not caught up with the singer (a whip pan is away for a moment
    /// by design). Only given way to after the grace: at a cut a camera still travelling has a moment to arrive.
    /// </summary>
    private bool HeadGone(in Shot shot, Technique how)
    {
        if (!shot.OnLead || shot.Kind is not (ShotKind.Face or ShotKind.Bust) || how == Technique.WhipPan) return false;
        int cam = Math.Clamp(shot.Cam, 0, _rigs.Count - 1);
        var r = _rigs[cam];
        // out of the frame, behind somebody (an operator held up or giving way) or turned away
        return r.Kind != RigKind.Head && LostBy(cam) != null;
    }

    /// <summary>The shot of a cut: every rig judged by what it would see of the lead through it, then <see cref="ShotPicker"/>.</summary>
    private Shot PickCut(int cut, int bars, uint seed, ShowSection section, bool led, SongFeel feel, float guest)
    {
        if (_pairing != null) return PickDuetCut(cut, bars, seed, section, feel);
        if (led) Judge(PlanBeat(cut * bars * 4.0), bars * 4.0);
        return ToLens(ShotPicker.Pick(cut, seed, section, led, feel, guest, _shotRigs, CrowdEvent(cut, bars)), cut, bars);
    }

    /// <summary>
    /// Whether something happens in the crowd during a cut short enough for a crowd camera (#3058): a drop lands (they jump) or the
    /// lead plays to them for half of it. From the song's analysis and the shared plan (not this peer's catch-up walk): the same on every peer.
    /// </summary>
    private bool CrowdEvent(int cut, int bars)
    {
        if (bars > ShotPicker.CrowdBars) return false;
        double from = PlanBeat(cut * bars * 4.0), to = PlanBeat((cut + 1) * bars * 4.0);
        if (_plannedSong is { } song)
        {
            if (song.Analysis?.Drops is { } drops)
                foreach (float d in drops)
                    if (ShotPicker.DropLands(Math.Round(ConcertPerformers.GridBeats(song, d)), from, to)) return true;
        }
        else if (DeskDrop(from, to)) return true;
        var plan = _plannedSong != null ? Performers?.PlanFor(_plannedSong)
            : Performers?.Blocking is StageCatchUp walk ? walk.Plan : Performers?.Blocking;
        if (plan == null) return false;
        int played = 0;
        for (int k = 0; k < 4; k++)
            if (ShotPicker.PlaysToCrowd(plan.At(from + (to - from) * (0.1 + 0.27 * k)))) played++;
        return played >= 2;
    }

    /// <summary>A drop of the desk's made-up songs (no CD): the bar a peak begins. A jazz night has none.</summary>
    private bool DeskDrop(double from, double to)
    {
        if (_desk.Music != null || _plan.Event.Genre == Genre.Jazz) return false;
        int seed = _plan.Event.Seed;
        for (int b = Math.Max(0, (int)Math.Ceiling((from - 1.0) / 4.0)); ShotPicker.DropLands(b * 4.0, from, to); b++)
        {
            int song = b / LightDesk.SongBars, bar = b % LightDesk.SongBars;
            if (LightDesk.FormSection(seed, song, bar) == ShowSection.Peak && (bar == 0 || LightDesk.FormSection(seed, song, bar - 1) != ShowSection.Peak))
                return true;
        }
        return false;
    }

    /// <summary>A place of the lead's plan and the way they face there, in the rig's frame: their chest.</summary>
    private (Vector3 At, Vector3 Face) Planned(in StageState s)
    {
        float drop = !_plan.Round && s.Z > 0f ? 0.6f : 0f;
        var at = _plan.StagePoint(s.X, _plan.Event.DeckHeight - drop + 1.35f, s.Z);
        var face = _plan.StagePoint(MathF.Sin(s.Yaw), 0f, MathF.Cos(s.Yaw)) - _plan.StagePoint(0f, 0f, 0f);
        return (at, face.Normalized());
    }

    /// <summary>
    /// Fills <see cref="ShotRigs.Off"/> for a cut of <paramref name="beats"/> from <paramref name="from"/> (the plan's beats): for every rig on the artist, at
    /// four moments of it, where it would stand and how far off the face that is; the worst of the four.
    /// </summary>
    private void Judge(double from, double beats)
    {
        Array.Clear(_shotRigs.Off);
        if (_planned is not { } plan) return;
        for (int k = 0; k < 4; k++)
        {
            var state = plan.At(from + beats * (0.1 + 0.27 * k));
            var (at, face) = Planned(state);
            var front = Front(face);
            for (int i = 0; i < _rigs.Count; i++)
            {
                var r = _rigs[i];
                if (!r.OnArtist) continue;
                var stood = r.Kind == RigKind.Steadicam ? default : Where(r, at, front);
                for (var kind = ShotKind.Face; kind <= ShotKind.Full; kind++)
                {
                    var lens = r.Kind == RigKind.Steadicam ? Carry(state, kind) : stood;
                    var to = new Vector3(lens.X - at.X, 0f, lens.Z - at.Z);
                    float far = to.Length(), view = new Shot(i, kind, 0f).View;
                    float off = far < 1.2f || 2f * far * MathF.Tan(Mathf.DegToRad(r.ShotTight) / 2f) > view * Looser || r.ArmInView(lens, at)
                        ? float.PositiveInfinity
                        : MathF.Acos(Math.Clamp(to.Dot(face) / far, -1f, 1f));
                    ref float worst = ref _shotRigs.Off[i * 3 + (int)kind - (int)ShotKind.Face];
                    worst = MathF.Max(worst, off);
                }
            }
        }
    }

    /// <summary>Where a rig would stand for a shot of <paramref name="at"/> from <paramref name="dir"/>; the rig is left as it was.</summary>
    private static Vector3 Where(CameraRig r, Vector3 at, Vector3 dir)
    {
        if (r.Kind is not (RigKind.Rail or RigKind.Jib or RigKind.Wire)) return r.Position;
        var (s, boom, p, shotS, shotBoom, shotP) = (r.S, r.Boom, r.P, r.ShotS, r.ShotBoom, r.ShotP);
        Stand(r, at, dir);
        if (r.Kind == RigKind.Wire) r.P = r.ShotP;
        else
        {
            r.S = r.ShotS;
            if (r.Kind == RigKind.Jib) r.Boom = r.ShotBoom;
        }
        var where = r.Position;
        (r.S, r.Boom, r.P, r.ShotS, r.ShotBoom, r.ShotP) = (s, boom, p, shotS, shotBoom, shotP);
        return where;
    }

    /// <summary>Where a Steadicam's operator would be for a shot of the lead: in front of them, as far as the deck has room.</summary>
    private Vector3 Carry(in StageState s, ShotKind kind)
    {
        var mark = SteadicamPlan.Mark(Technique.CentralFraming, kind, 0.5f, 1f, new(s.X, s.Z), new(MathF.Sin(s.Yaw), MathF.Cos(s.Yaw)));
        // at the front edge or out on the catwalk there is no deck in front of them: kept at its edge
        return FromDeck(_deck.Inside(mark.At, SteadicamPlan.Edge), mark.Height);
    }

    /// <summary>Where the lead will be <paramref name="seconds"/> from now and the way they face, deck frame.</summary>
    private (System.Numerics.Vector2 At, System.Numerics.Vector2 Face) LeadOnDeck(double seconds)
    {
        if (Performers?.Ahead(seconds) is { } s) return (new(s.X, s.Z), new(MathF.Sin(s.Yaw), MathF.Cos(s.Yaw)));
        return (OnDeck(LeadAt), System.Numerics.Vector2.Normalize(OnDeck(_deckOrigin + _leadFace)));
    }

    /// <summary>
    /// The lead a shot framed now is built round, <paramref name="due"/> s before it is on air (0: it is): where the singer is, carried on by their
    /// plan to then, facing the way they will.
    /// </summary>
    private void Foresee(float due)
    {
        _shotLead = LeadAt;
        _shotFace = _leadFace;
        if (Performers?.Ahead(0) is not { } here || Performers.Ahead(due > 0f ? due + 1.0 : AimAhead) is not { } then) return;
        var (a, _) = Planned(here);
        var (b, face) = Planned(then);
        _shotLead += b - a;
        if (due > 0f) _shotFace = face;
    }
}
