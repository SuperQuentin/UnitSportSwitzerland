using System;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Avatar;

namespace UnitSport.Concert;

/// <summary>
/// The cameras know the duet (#2888): which rigs can film the two of them, the director's cuts (<see cref="DuetShots"/>) and the
/// two-shot's framing. From the duet's places and the choreography: nothing on the wire.
/// </summary>
public partial class ConcertCameras
{
    /// <summary>The furthest off square to the line between the two a two-shot is taken from, rad.</summary>
    private const float PairOff = 45f * MathF.PI / 180f;
    /// <summary>How many beats a cut lasts at most in a duet, bars: a cell of the choreography.</summary>
    private const int DuetBars = 2;

    /// <summary>A check measuring what the director did before it knew the duet.</summary>
    internal static bool DuetBlind;
    /// <summary>The cut on air, for the checks; -1 when nobody cuts.</summary>
    internal int OnAirCut { get; private set; } = -1;

    private ConcertPerformers.DuetPairing? _pairing;
    private bool[] _pairWhole = Array.Empty<bool>(), _pairClose = Array.Empty<bool>();
    private (object? Place, int Operated) _pairFor;
    private Vector3 _pairFront;
    /// <summary>The same, only the rigs that stand still: what the duet starts on, so the first picture is not a camera on its way.</summary>
    private bool[] _stillWhole = Array.Empty<bool>(), _stillClose = Array.Empty<bool>();
    private double _pairSince = double.NaN;
    /// <summary>How long after the duet starts, beats, a cut is still a standing camera's.</summary>
    private const double SettleBeats = 8;
    /// <summary>A moving rig stands this far round from square, rad: never in the line of the lenses at front of house.</summary>
    private const float Aside = 25f * MathF.PI / 180f;

    private Vector3 MoverDir(CameraRig r) => _pairFront.Rotated(Vector3.Up, r.Kind == RigKind.Wire ? -Aside : Aside);
    private static readonly int[] PairFallbacks = { 7, 8, 9 };

    /// <summary>This frame's duet, its rigs judged once per place; returns the bars a cut lasts.</summary>
    private int SeeDuet(int bars)
    {
        _pairing = DuetBlind ? null : Performers?.Pairing;
        if (_pairing is not { } pair)
        {
            _pairSince = double.NaN;
            return bars;
        }
        if (double.IsNaN(_pairSince)) _pairSince = _desk.Beat;
        JudgePair(pair);
        return Math.Min(bars, DuetBars);
    }

    private Shot PickDuetCut(int cut, int bars, uint seed, ShowSection section, SongFeel feel)
    {
        var pair = _pairing!.Value;
        double from = PlanBeat(cut * bars * 4.0);
        bool starting = cut * bars * 4.0 < _pairSince + SettleBeats;
        if (DuetShots.Pick(cut, seed, from - pair.Offset, from - pair.Offset + bars * 4.0, pair.Duet, _shotRigs,
                starting ? _stillWhole : _pairWhole, starting ? _stillClose : _pairClose) is { } two) return two;
        // the lead's own shot, sung or not, from where they stand in the duet
        Judge(from, bars * 4.0);
        return ShotPicker.Pick(cut, seed, section, true, feel, 0f, _shotRigs);
    }

    /// <summary>Two people in the picture: held still; the lead alone: nothing that goes round behind.</summary>
    private static Technique ForTwo(in Shot shot, Technique how) =>
        shot.Kind is ShotKind.Pair or ShotKind.PairClose or ShotKind.Guest || ShotGrammar.Exempt(how) ? Technique.LockedOn : how;

    /// <summary>
    /// Which rigs can film the two: from where they would stand, within <see cref="PairOff"/> of square, both at about the same depth
    /// (<see cref="PairFraming.Level"/>), nothing in the way, and a lens that fits them. Of those, the squarer ones.
    /// </summary>
    private void JudgePair(in ConcertPerformers.DuetPairing pair)
    {
        int n = _rigs.Count, operated = 0;
        for (int i = 0; i < n; i++) if (_rigs[i].Operator != 0) operated |= 1 << i;
        if (_pairFor == (pair.Place, operated)) return;
        _pairFor = (pair.Place, operated);
        if (_pairWhole.Length != n) (_pairWhole, _pairClose, _stillWhole, _stillClose) = (new bool[n], new bool[n], new bool[n], new bool[n]);

        float deck = _plan.Event.DeckHeight;
        var lead = _plan.StagePoint(pair.LeadX, deck, pair.LeadZ);
        var other = _plan.StagePoint(pair.X, deck, pair.Z);
        var mid = (lead + other) * 0.5f;
        var outward = mid - _plan.StagePoint(0f, deck, 0f);
        _pairFront = _plan.Round && outward.LengthSquared() > 0.25f ? outward.Normalized() : _leadFace0;

        // what stands in the way and stays there: the fixtures and the other artists
        _balls.RemoveRange(_fixtureBalls, _balls.Count - _fixtureBalls);
        var marks = Marks();
        for (int k = 1; k < marks.Count; k++)
        {
            // one in the two's way is stepping aside: not what stands there for this place
            var at = OnDeck(marks[k]);
            if (ConcertPerformers.InDuetsWay(at.X, at.Y, 0.5f, pair.LeadX, pair.LeadZ, pair.X)) continue;
            foreach (float y in new[] { 0.5f, 1f, 1.55f })
                _balls.Add(new((marks[k] + new Vector3(0, y, 0)).ToNumerics(), 0.3f));
        }

        Span<float> off = stackalloc float[n];
        float best = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            var r = _rigs[i];
            _pairWhole[i] = _pairClose[i] = false;
            off[i] = float.MaxValue;
            if (!r.OnArtist || r.Operator != 0 || r.Kind is RigKind.Steadicam or RigKind.Head or RigKind.Drone) continue;
            var aim = mid + Vector3.Up * 1.4f;
            var lens = Where(r, aim, MoverDir(r));
            var to = new Vector3(lens.X - mid.X, 0f, lens.Z - mid.Z);
            float far = to.Length();
            if (far < 1.2f || r.ArmInView(lens, aim)) continue;
            float a = MathF.Acos(Math.Clamp(to.Dot(_pairFront) / far, -1f, 1f));
            var cam = lens.ToNumerics();
            var look = aim.ToNumerics();
            if (a > PairOff || !PairFraming.Level(PairFraming.DepthOf(cam, look, (lead + Vector3.Up * 1.3f).ToNumerics()),
                    PairFraming.DepthOf(cam, look, (other + Vector3.Up * 1.3f).ToNumerics()), false)) continue;
            if (Hidden(lens, lead + Vector3.Up * 1.65f) || Hidden(lens, other + Vector3.Up * 1.65f)
                || Hidden(lens, lead + Vector3.Up * 1.1f) || Hidden(lens, other + Vector3.Up * 1.1f)) continue;
            bool feet = !Hidden(lens, lead + Vector3.Up * 0.15f) && !Hidden(lens, other + Vector3.Up * 0.15f);
            bool Fits(float view) => 2f * far * MathF.Tan(Mathf.DegToRad(r.ShotTight) / 2f) <= view * Looser
                && 2f * far * MathF.Tan(Mathf.DegToRad(r.FovWide) / 2f) >= view;
            _pairWhole[i] = feet && Fits(DuetShots.WholeView);
            _pairClose[i] = Fits(DuetShots.CloseView);
            off[i] = a;
            if (_pairWhole[i]) best = MathF.Min(best, a);
        }
        for (int i = 0; i < n; i++)
        {
            if (off[i] > best + Mathf.DegToRad(30f)) _pairWhole[i] = _pairClose[i] = false;
            bool still = _rigs[i].Kind == RigKind.Fixed;
            (_stillWhole[i], _stillClose[i]) = (still && _pairWhole[i], still && _pairClose[i]);
        }
    }

    /// <summary>The two where they are now: the lead's feet and the partner's (rig frame); false once the duet is over.</summary>
    private bool PairNow(out Vector3 lead, out Vector3 other)
    {
        lead = other = default;
        var marks = Marks();
        if (_pairing is not { } pair || marks.Count == 0 || !IsInstanceValid(pair.Partner)) return false;
        lead = marks[0];
        other = ToLocal(pair.Partner.GlobalPosition);
        return true;
    }

    /// <summary>A two-shot: aimed between the two at a height that does not bob with their moves, the same all through the cut.</summary>
    private bool FramePair(CameraRig r, ShotKind kind)
    {
        if (!PairNow(out var lead, out var other)) return false;
        bool close = kind == ShotKind.PairClose;
        var at = (lead + other) * 0.5f;
        at.Y = MathF.Min(lead.Y, other.Y) + (close ? 1.5f : 1.4f);
        r.ShotAt = at;
        // never narrower than the two of them and an arm's length
        r.ShotView = MathF.Max(close ? DuetShots.CloseView : DuetShots.WholeView, (Flat(lead, other) + 1.3f) / 1.78f);
        r.ShotBlend = 1f;
        r.ShotPair = 0f;
        r.PairState = default;
        r.TwoLevel = false;
        r.ShotMove = r.Kind is RigKind.Rail or RigKind.Jib or RigKind.Wire;
        if (r.ShotMove) Stand(r, at, MoverDir(r));
        return true;
    }

    private bool PairHidden(Vector3 lens) =>
        PairNow(out var lead, out var other) && (Hidden(lens, lead + Vector3.Up * 1.65f) || Hidden(lens, other + Vector3.Up * 1.65f)
            || Hidden(lens, (lead + other) * 0.5f + Vector3.Up * 1.1f));

    /// <summary>What the program shows of the two: both heads inside, both whole (deck to hands), one not hiding the other or hidden.</summary>
    internal readonly record struct DuetReading(bool Heads, bool Whole, bool Clear);

    /// <summary>Reads the camera on air against the duet, for <c>--stageduetcheck</c>: the figures' own bones projected into its picture.</summary>
    internal bool ReadDuet(SkinnedFigure partner, out DuetReading reading)
    {
        reading = default;
        if (Performers?.Lead is not { HasHead: true } lead || !partner.HasHead) return false;
        int cam = OnAir;
        var r = _rigs[cam];
        var into = new Transform3D(r.Basis, r.Position).AffineInverse();
        var back = GlobalTransform.AffineInverse();
        float tall = MathF.Tan(Mathf.DegToRad(r.Fov) / 2f), wide = tall * 16f / 9f;
        bool In(Vector3 p)
        {
            var l = into * p;
            return l.Z < -CameraSight.Near && MathF.Abs(l.X) <= -l.Z * wide && MathF.Abs(l.Y) <= -l.Z * tall;
        }
        bool heads = true, whole = true, clear = true;
        Span<Vector3> face = stackalloc Vector3[2];
        Balls(cam);
        for (int i = 0; i < 2; i++)
        {
            var f = i == 0 ? lead : partner;
            var to = back * f.GlobalTransform;
            var head = to * f.HeadPose;
            var up = head.Basis.Y.Normalized();
            float len = head.Basis.Y.Length();
            face[i] = head.Origin + up * (len * 0.55f);
            heads &= In(face[i]) && In(head.Origin + up * (len * 0.95f));
            whole &= In(to * f.BoneAt(HumanMeshBuilder.BoneHandL)) && In(to * f.BoneAt(HumanMeshBuilder.BoneHandR))
                && In(to * f.BoneAt(HumanMeshBuilder.BoneFootL)) && In(to * f.BoneAt(HumanMeshBuilder.BoneFootR)) && In(to.Origin);
            clear &= !Hidden(r.Position, face[i]);
        }
        // nothing stands between them either (a crew, a camera)
        if (PairNow(out var one, out var two)) clear &= !Hidden(r.Position, (one + two) * 0.5f + Vector3.Up * 1.1f);
        Vector3 a = into * face[0], b = into * face[1];
        // one head across the other's: nearer together on the picture than a head is wide
        clear &= new Vector2(a.X / -a.Z - b.X / -b.Z, a.Y / -a.Z - b.Y / -b.Z).Length() > 0.25f / MathF.Max(1f, -a.Z);
        reading = new DuetReading(heads, whole && heads, clear);
        return true;
    }
}
