using System;
using System.Collections.Generic;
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
    /// <summary>The rigs that can film the two at one station (a cell's end), judged once each.</summary>
    private readonly Dictionary<long, (bool[] Whole, bool[] Close)> _stations = new();
    /// <summary>The cut's own: the rigs that see the two at every station it passes.</summary>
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

    /// <summary>How high over the deck a whole two-shot is aimed, between their feet and their raised hands: on a drop (the jump), else.</summary>
    private const float DropAim = 1.3f, PairAim = 1.05f;
    /// <summary>A hand's fingers past its bone at the wrist, m.</summary>
    private const float Fingers = 0.18f;
    private int _wasOnAir = -1;
    private ShotKind _wasKind;

    /// <summary>The margin an operator leaves beside the two, m.</summary>
    private const float SightMargin = 0.5f;
    private readonly (System.Numerics.Vector2 Lens, System.Numerics.Vector2 Subject, float Half)[] _sights = new (System.Numerics.Vector2, System.Numerics.Vector2, float)[2];
    private readonly Keepout[] _still = new Keepout[SteadicamWalker.MaxKeepouts * 2];

    /// <summary>
    /// The sight lines a walking operator keeps out of (#2888), deck frame: from the duet rig on air and the next one to the two (or the
    /// partner alone), with half the picture's width there. None for the one filming.
    /// </summary>
    private int Sights(int self)
    {
        if (self == OnAir || !PairNow(out var lead, out var other)) return 0;
        int n = 0;
        for (int i = 0; i < 2; i++)
        {
            var shot = i == 0 ? _cue.Now : _cue.Next;
            if (shot.Kind is not (ShotKind.Pair or ShotKind.PairClose or ShotKind.Guest) || shot.Cam < 0 || shot.Cam >= _rigs.Count || shot.Cam == self
                || _rigs[shot.Cam].Kind is RigKind.Steadicam or RigKind.Head) continue;
            bool single = shot.Kind == ShotKind.Guest;
            var subject = OnDeck(single ? other : (lead + other) * 0.5f);
            float both = single ? SightMargin : System.Numerics.Vector2.Distance(OnDeck(lead), OnDeck(other)) / 2f + SightMargin;
            float view = shot.Kind == ShotKind.Pair ? DuetShots.WholeView : DuetShots.CloseView;
            _sights[n++] = (OnDeck(_rigs[shot.Cam].Position), subject, MathF.Max(both, view * 8f / 9f));
        }
        return n;
    }

    /// <summary>A sight line as keep-outs on the deck, from the subject towards the lens.</summary>
    private void Block(int sight, Keepout[] into, ref int n, System.Numerics.Vector2 from)
    {
        var (lens, subject, _) = _sights[sight];
        var way = lens - subject;
        float far = way.Length();
        if (far < 1f) return;
        way /= far;
        float radius = System.Numerics.Vector2.Distance(subject, lens) < 8f ? 0.8f : 1.2f;
        for (float d = 0.8f; d < MathF.Min(far, 6f); d += radius)
        {
            var at = subject + way * d;
            if (at.X < _whole.X0 || at.X > _whole.X1 || at.Y < _whole.Z0 || at.Y > _whole.Z1) break;
            if (into == _keep) SteadicamWalker.Near(_keep, ref n, new Keepout(at, radius), from);
            else if (n < into.Length) into[n++] = new Keepout(Flat(FromDeck(at, 0f)), radius - SteadicamPlan.Rigged + StageZones.Body);
        }
    }

    /// <summary>A dolly with no cut waits at its track's end away from the two: its rider rode across the two-shot's line.</summary>
    private void Park(CameraRig r)
    {
        if (!PairNow(out var lead, out var other)) return;
        var mid = (lead + other) * 0.5f;
        r.ShotS = Flat(r.A, mid) > Flat(r.B, mid) ? 0f : 1f;
        (r.ShotBlend, r.ShotView, r.ShotMove) = (1f, 0f, true);
    }

    private Vector3 MoverDir(CameraRig r) => MoverDir(r, _pairFront);
    private static Vector3 MoverDir(CameraRig r, Vector3 front) => front.Rotated(Vector3.Up, r.Kind == RigKind.Wire ? -Aside : Aside);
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
        int n = _rigs.Count, operated = 0;
        for (int i = 0; i < n; i++) if (_rigs[i].Operator != 0) operated |= 1 << i;
        if (_pairFor != (pair.Lead, operated))
        {
            _pairFor = (pair.Lead, operated);
            _stations.Clear();
            if (_pairWhole.Length != n) (_pairWhole, _pairClose, _stillWhole, _stillClose) = (new bool[n], new bool[n], new bool[n], new bool[n]);
        }
        _pairFront = PairSide(Middle(pair, _desk.Beat));
        return Math.Min(bars, DuetBars);
    }

    private Shot PickDuetCut(int cut, int bars, uint seed, ShowSection section, SongFeel feel)
    {
        var pair = _pairing!.Value;
        double from = PlanBeat(cut * bars * 4.0);
        bool starting = cut * bars * 4.0 < _pairSince + SettleBeats;
        SeePair(pair, from - pair.Offset, from - pair.Offset + bars * 4.0);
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
    /// The rigs for a cut over the song's beats <paramref name="from"/>..<paramref name="to"/>: those that see the two at every station
    /// they stand at or walk between in it (#3058); over a drop's sequence, where they stand for it.
    /// </summary>
    private void SeePair(in ConcertPerformers.DuetPairing pair, double from, double to)
    {
        long first = Math.Max(0, (long)(from / StageDuet.Cell)), last = Math.Max(first, (long)((to - 0.01) / StageDuet.Cell));
        int drop = pair.Duet.DropOver(from, to);
        if (drop >= 0) first = last = (long)(pair.Duet.DropAt(drop).At / StageDuet.Cell);
        else if (pair.Duet.Travels(first) && first > 0) first--;
        for (long k = first; k <= last; k++)
        {
            if (!_stations.TryGetValue(k, out var fit)) _stations[k] = fit = JudgePair(pair, (k + 1) * StageDuet.Cell - 0.1 + pair.Offset);
            for (int i = 0; i < _pairWhole.Length; i++)
            {
                _pairWhole[i] = fit.Whole[i] && (k == first || _pairWhole[i]);
                _pairClose[i] = fit.Close[i] && (k == first || _pairClose[i]);
            }
        }
        for (int i = 0; i < _pairWhole.Length; i++)
        {
            bool still = _rigs[i].Kind == RigKind.Fixed;
            (_stillWhole[i], _stillClose[i]) = (still && _pairWhole[i], still && _pairClose[i]);
        }
    }

    /// <summary>The two's middle on the deck at a plan beat, rig frame.</summary>
    private Vector3 Middle(in ConcertPerformers.DuetPairing pair, double deskBeat)
    {
        double beat = PlanBeat(deskBeat);
        StageState a = pair.Lead.At(beat), b = pair.Other.At(beat);
        return _plan.StagePoint((a.X + b.X) / 2f, _plan.Event.DeckHeight, (a.Z + b.Z) / 2f);
    }

    /// <summary>The way a two-shot is taken from: the front, or in the round, outwards.</summary>
    private Vector3 PairSide(Vector3 mid)
    {
        var outward = mid - _plan.StagePoint(0f, _plan.Event.DeckHeight, 0f);
        return _plan.Round && outward.LengthSquared() > 0.25f ? outward.Normalized() : _leadFace0;
    }

    /// <summary>
    /// Which rigs can film the two where they are at plan beat <paramref name="beat"/>: from where they would stand, within
    /// <see cref="PairOff"/> of square, both at about the same depth (<see cref="PairFraming.Level"/>), nothing in the way, and a lens
    /// that fits them. Of those, the squarer ones.
    /// </summary>
    private (bool[] Whole, bool[] Close) JudgePair(in ConcertPerformers.DuetPairing pair, double beat)
    {
        int n = _rigs.Count;
        var (whole, close) = (new bool[n], new bool[n]);
        StageState a0 = pair.Lead.At(beat), b0 = pair.Other.At(beat);

        float deck = _plan.Event.DeckHeight;
        var lead = _plan.StagePoint(a0.X, deck, a0.Z);
        var other = _plan.StagePoint(b0.X, deck, b0.Z);
        var mid = (lead + other) * 0.5f;
        var front = PairSide(mid);

        // what stands in the way and stays there: the fixtures and the other artists
        _balls.RemoveRange(_fixtureBalls, _balls.Count - _fixtureBalls);
        var marks = Marks();
        for (int k = 1; k < marks.Count; k++)
        {
            // one in the two's way is stepping aside: not what stands there for this place
            var at = OnDeck(marks[k]);
            if (ConcertPerformers.InDuetsWay(at.X, at.Y, 0.5f, a0.X, a0.Z, b0.X)) continue;
            foreach (float y in new[] { 0.5f, 1f, 1.55f })
                _balls.Add(new((marks[k] + new Vector3(0, y, 0)).ToNumerics(), 0.3f));
        }

        Span<float> off = stackalloc float[n];
        Span<int> rank = stackalloc int[n];
        float best = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            var r = _rigs[i];
            off[i] = float.MaxValue;
            if (!r.OnArtist || r.Operator != 0 || r.Kind is RigKind.Steadicam or RigKind.Head or RigKind.Drone) continue;
            var aim = mid + Vector3.Up * DropAim;
            var lens = Where(r, aim, MoverDir(r, front));
            var to = new Vector3(lens.X - mid.X, 0f, lens.Z - mid.Z);
            float far = to.Length();
            if (far < 1.2f || r.ArmInView(lens, aim)) continue;
            float a = MathF.Acos(Math.Clamp(to.Dot(front) / far, -1f, 1f));
            var cam = lens.ToNumerics();
            var look = aim.ToNumerics();
            if (a > PairOff || !PairFraming.Level(PairFraming.DepthOf(cam, look, (lead + Vector3.Up * 1.3f).ToNumerics()),
                    PairFraming.DepthOf(cam, look, (other + Vector3.Up * 1.3f).ToNumerics()), false)) continue;
            if (Hidden(lens, lead + Vector3.Up * 1.65f) || Hidden(lens, other + Vector3.Up * 1.65f)
                || Hidden(lens, lead + Vector3.Up * 1.1f) || Hidden(lens, other + Vector3.Up * 1.1f)) continue;
            bool feet = !Hidden(lens, lead + Vector3.Up * 0.15f) && !Hidden(lens, other + Vector3.Up * 0.15f);
            bool Fits(float view) => 2f * far * MathF.Tan(Mathf.DegToRad(r.ShotTight) / 2f) <= view * Looser
                && 2f * far * MathF.Tan(Mathf.DegToRad(r.FovWide) / 2f) >= view;
            // no camera operator on a fixed post in front of either of them, head to feet
            bool posts = true;
            foreach (var who in new[] { lead, other })
                foreach (float y in new[] { 0.15f, 0.95f, 1.3f, 1.65f })
                    posts &= Covering(lens, i, who + Vector3.Up * y, true) < 0;
            whole[i] = Fits(DuetShots.DropView) && Fits(DuetShots.WholeView);
            // the tight ones from a standing camera only: one still on its way shows them far too small
            close[i] = r.Kind == RigKind.Fixed && Fits(DuetShots.CloseView);
            off[i] = a;
            rank[i] = (posts ? 2 : 0) + (feet ? 1 : 0);
        }
        // the rigs no operator stands in front of, if any; a fixture across a foot only breaks the tie
        int top = 0, topClose = 0;
        for (int i = 0; i < n; i++)
        {
            if (whole[i]) top = Math.Max(top, rank[i]);
            if (close[i]) topClose = Math.Max(topClose, rank[i]);
        }
        for (int i = 0; i < n; i++)
        {
            whole[i] &= rank[i] == top;
            close[i] &= (rank[i] & 2) == (topClose & 2);
            if (whole[i]) best = MathF.Min(best, off[i]);
        }
        for (int i = 0; i < n; i++)
            if (off[i] > best + Mathf.DegToRad(30f)) whole[i] = close[i] = false;
        return (whole, close);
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
    private bool FramePair(CameraRig r, in Shot shot)
    {
        if (!PairNow(out var lead, out var other)) return false;
        bool close = shot.Kind == ShotKind.PairClose;
        var at = (lead + other) * 0.5f;
        at.Y = MathF.Min(lead.Y, other.Y) + (close ? 1.5f : shot.Side == DuetShots.OnDrop ? DropAim : PairAim);
        r.ShotAt = at;
        // never narrower than the two of them and an arm's length
        float view = close ? DuetShots.CloseView : shot.Side == DuetShots.OnDrop ? DuetShots.DropView : DuetShots.WholeView;
        r.ShotView = MathF.Max(view, (Flat(lead, other) + 1.3f) / 1.78f);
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

    private static readonly float[] BodyHeights = { 0.3f, 0.75f, 1.2f, 1.62f };
    private readonly List<CameraSight.Ball> _body = new();

    /// <summary>
    /// The camera operator or camera body standing on the line from rig <paramref name="cam"/>'s lens to <paramref name="point"/>: the
    /// rig it belongs to, or -1. Only those of <paramref name="postsOnly"/>'s kind: the ones that stay where they are.
    /// </summary>
    private int Covering(Vector3 lens, int cam, Vector3 point, bool postsOnly)
    {
        for (int j = 0; j < _rigs.Count; j++)
        {
            var r = _rigs[j];
            if (j == cam || r.Hidden || postsOnly && r.Kind != RigKind.Fixed) continue;
            _body.Clear();
            if (r.Kind == RigKind.Steadicam) CameraSight.Steadicam(r.Position.ToNumerics(), BodyYaw(j), _deckOrigin.Y, _body);
            else
            {
                _body.Add(new(r.Position.ToNumerics(), 0.3f));
                if (r.Crewed > 0f)
                {
                    var feet = ConcertCrew.OperatorAt(r, r.Position).Feet;
                    foreach (float y in BodyHeights) _body.Add(new((feet + Vector3.Up * y).ToNumerics(), 0.28f));
                }
            }
            if (CameraSight.Hides(lens.ToNumerics(), point.ToNumerics(), _body)) return j;
        }
        return -1;
    }

    /// <summary>
    /// What the program shows of the two: both heads inside, both whole (deck to hands), one not hiding the other or hidden;
    /// the camera whose operator or body covers any of either's head, chest, hips or feet (-1 none), and how much of the
    /// picture's height the two fill, feet to the highest hand or head.
    /// </summary>
    internal readonly record struct DuetReading(bool Heads, bool Whole, bool Clear, int Covered, float Fill);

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
        int covered = -1;
        float low = float.MaxValue, high = float.MinValue;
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
            Vector3 handL = to * f.BoneAt(HumanMeshBuilder.BoneHandL), handR = to * f.BoneAt(HumanMeshBuilder.BoneHandR);
            var tip = Vector3.Up * Fingers;
            whole &= In(handL) && In(handR) && (handL.Y < head.Origin.Y || In(handL + tip)) && (handR.Y < head.Origin.Y || In(handR + tip))
                && In(to * f.BoneAt(HumanMeshBuilder.BoneFootL)) && In(to * f.BoneAt(HumanMeshBuilder.BoneFootR)) && In(to.Origin);
            clear &= !Hidden(r.Position, face[i]);
            Vector3 left = to * f.BoneAt(HumanMeshBuilder.BoneFootL), right = to * f.BoneAt(HumanMeshBuilder.BoneFootR);
            var feet = (left + right) * 0.5f;
            foreach (var point in new[] { face[i], feet.Lerp(face[i], 0.75f), feet.Lerp(face[i], 0.5f), left, right })
                if (covered < 0) covered = Covering(r.Position, cam, point, false);
            foreach (var point in new[] { left, right, head.Origin + up * (len * 0.95f), handL, handR, handL.Y > head.Origin.Y ? handL + tip : handL, handR.Y > head.Origin.Y ? handR + tip : handR })
            {
                var l = into * point;
                float y = l.Y / (MathF.Max(0.1f, -l.Z) * tall);
                (low, high) = (MathF.Min(low, y), MathF.Max(high, y));
            }
        }
        // nothing stands between them either (a crew, a camera)
        if (PairNow(out var one, out var two)) clear &= !Hidden(r.Position, (one + two) * 0.5f + Vector3.Up * 1.1f);
        Vector3 a = into * face[0], b = into * face[1];
        // one head across the other's: nearer together on the picture than a head is wide
        clear &= new Vector2(a.X / -a.Z - b.X / -b.Z, a.Y / -a.Z - b.Y / -b.Z).Length() > 0.25f / MathF.Max(1f, -a.Z);
        reading = new DuetReading(heads, whole && heads, clear, covered, (high - low) / 2f);
        return true;
    }
}
