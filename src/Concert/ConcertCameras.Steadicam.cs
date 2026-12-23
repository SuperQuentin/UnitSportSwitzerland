using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Concert;

/// <summary>
/// The Steadicams on the deck (#2597): each walked by an operator who knows the cuts ahead (<see cref="SteadicamPlan"/>) and goes to the
/// next one's mark in time, waits low in a downstage corner otherwise, and the lens the lead may play to (<see cref="ConcertPerformers.LensAt"/>).
/// All from the shared clock and the artists as this peer poses them: nothing on the wire.
/// </summary>
public partial class ConcertCameras
{
    private sealed class Carried
    {
        public required int Rig { get; init; }
        /// <summary>-1 works from stage left, 1 from stage right.</summary>
        public required float Side { get; init; }
        public required SteadicamOperator Figure { get; init; }
        public readonly SteadicamWalker Walker = new();
        public bool Placed, Held;
        public System.Numerics.Vector2 Mark, Last;
    }

    private readonly List<Carried> _carried = new();
    private readonly Keepout[] _keep = new Keepout[SteadicamWalker.MaxKeepouts];
    /// <summary>How much further than a person each artist's instrument reaches, m (by their place in <see cref="Marks"/>).</summary>
    private readonly List<float> _reach = new();
    private DeckRect _deck, _whole;
    private Keepout[] _zoned = Array.Empty<Keepout>();
    private Vector3 _deckOrigin, _deckX, _deckZ;
    private (Shot Now, Technique How, float Progress, Shot Next, Technique HowNext, Shot After, Technique HowAfter) _cue;
    private float _cutSeconds = 8f;

    private void BuildSteadicams()
    {
        var e = _plan.Event;
        float hw = e.Width / 2f;
        _whole = new DeckRect(-hw, hw, _plan.Round ? -hw : -e.Depth, _plan.Round ? hw : 0f);
        // the safe zones (#2597): a nearer edge for the strips, circles for what stands further in
        _deck = SteadicamPlan.Behind(_whole, _plan.SafeZones, _plan.Round);
        var zoned = new Keepout[SteadicamWalker.MaxKeepouts];
        _zoned = zoned[..SteadicamPlan.Around(_deck, _plan.SafeZones, zoned)];
        _deckOrigin = _plan.StagePoint(0, e.DeckHeight, 0);
        _deckX = _plan.StagePoint(1, e.DeckHeight, 0) - _deckOrigin;
        _deckZ = _plan.StagePoint(0, e.DeckHeight, 1) - _deckOrigin;
        for (int i = 0; i < _rigs.Count; i++)
        {
            if (_rigs[i].Kind != RigKind.Steadicam) continue;
            var figure = SteadicamOperator.Build(_carried.Count + 1);
            AddChild(figure);
            _carried.Add(new Carried { Rig = i, Side = _carried.Count == 0 ? 1f : -1f, Figure = figure });
        }
    }

    private System.Numerics.Vector2 OnDeck(Vector3 p) => new((p - _deckOrigin).Dot(_deckX), (p - _deckOrigin).Dot(_deckZ));

    private Vector3 FromDeck(System.Numerics.Vector2 p, float height) => _deckOrigin + _deckX * p.X + _deckZ * p.Y + Vector3.Up * height;

    /// <summary>
    /// A cut in which the lead plays to a lens (<see cref="StageState.ToCamera"/> over a half) is a Steadicam's, when one is free to take it.
    /// </summary>
    private Shot ToLens(Shot shot, int cut, int bars)
    {
        if (!PlaysToLens(shot, cut, bars)) return shot;
        // the operator on the singer's side of the deck first; near the middle they take turns
        float x = _planned!.At(PlanBeat((cut + 0.5) * bars * 4)).X;
        int first = MathF.Abs(x) > 3f ? (x > 0f ? 0 : 1) : cut & 1;
        for (int k = 0; k < _carried.Count; k++)
        {
            var c = _carried[(first + k) % _carried.Count];
            // only where its operator can stand in front of them
            if (_rigs[c.Rig].Operator == 0 && _shotRigs.Sees(c.Rig, shot.Kind)) return shot with { Cam = c.Rig };
        }
        return shot;
    }

    /// <summary>How far ahead, s, an operator standing by looks for where the singer is going.</summary>
    private const double StandByAhead = 4.0;

    private bool PlaysToLens(Shot shot, int cut, int bars) =>
        shot.OnLead && _planned is { } plan && plan.At(PlanBeat((cut + 0.5) * bars * 4)).ToCamera > 0.5f;

    /// <summary>Where the artists and their instruments are now, as things to walk round; the other operator too.</summary>
    private int Keepouts(Carried self)
    {
        var marks = Marks();
        while (_reach.Count < marks.Count)
        {
            // an instrument stands or hangs out from its player: as far as its meshes go, once
            float reach = 0f;
            var artist = _artists[_reach.Count];
            for (int k = 0; k < artist.GetChildCount(); k++)
                if (artist.GetChild(k) is MeshInstance3D { Mesh: { } mesh } m and not Avatar.SkinnedFigure)
                {
                    var box = m.Transform * mesh.GetAabb();
                    reach = MathF.Max(reach, MathF.Max(MathF.Max(-box.Position.X, box.End.X), MathF.Max(-box.Position.Z, box.End.Z)));
                }
            _reach.Add(Math.Clamp(reach - 0.3f, 0f, 1f));
        }
        int n = 0;
        // an end stage's four roof towers stand on the deck (StagePlan.BuildEnd)
        if (!_plan.Round)
            for (int i = 0; i < 4; i++)
                _keep[n++] = new Keepout(new System.Numerics.Vector2(i < 2 ? _whole.X0 + 0.5f : _whole.X1 - 0.5f, i % 2 == 0 ? -1f : _whole.Z0 + 0.8f), 0.8f);
        foreach (var z in _zoned)
            if (n < _keep.Length) _keep[n++] = z;
        for (int i = 0; i < marks.Count && n < _keep.Length; i++)
            _keep[n++] = new Keepout(OnDeck(marks[i]), SteadicamPlan.Clear + _reach[i]);
        foreach (var other in _carried)
            if (other != self && other.Placed && n < _keep.Length) _keep[n++] = new Keepout(other.Walker.At, SteadicamPlan.Clear);
        return n;
    }

    /// <summary>A rig another's hands moved this frame: the walker is where it now is, so letting go is no step back.</summary>
    private void Keep(Carried c, float dt)
    {
        var r = _rigs[c.Rig];
        var now = OnDeck(r.Position);
        var pace = c.Held && dt > 0f ? (now - c.Last) / dt : default;
        c.Walker.Reset(now, r.Position.Y - _deckOrigin.Y, pace);
        c.Last = now;
        c.Placed = c.Held = true;
    }

    private void WalkSteadicams(float dt, bool snap)
    {
        foreach (var c in _carried)
        {
            var r = _rigs[c.Rig];
            if (r.Operator != 0)
            {
                // somebody's hands: the walk goes on from where they leave it (Keep, once the rig has moved)
                r.Carried = null;
                r.Walking = false;
                continue;
            }
            c.Held = false;
            // the first of the cuts ahead that is this camera's
            var (shot, how, progress, due) = _cue.Now.Cam == c.Rig ? (_cue.Now, _cue.How, _cue.Progress, 0f)
                : _cue.Next.Cam == c.Rig ? (_cue.Next, _cue.HowNext, 0f, (1f - _cue.Progress) * _cutSeconds)
                : _cue.After.Cam == c.Rig ? (_cue.After, _cue.HowAfter, 0f, (2f - _cue.Progress) * _cutSeconds)
                : (new Shot(-1, ShotKind.Default, 0f), Technique.LockedOn, 0f, float.PositiveInfinity);
            var mark = SteadicamPlan.StandBy(_deck, c.Side, LeadOnDeck(StandByAhead).At);
            System.Numerics.Vector2? coming = null;
            if (shot.Cam >= 0)
            {
                float side = shot.Side != 0f ? shot.Side : c.Side;
                // round where the lead will be: a moment ahead on air (an operator walks before the singer gets there), at the cut before it
                double ahead = due > 0f ? due + 1.0 : Anticipate;
                SteadicamMark At(double seconds)
                {
                    var (at, face) = LeadOnDeck(seconds);
                    return SteadicamPlan.Mark(how, shot.Kind, progress, side, at, face);
                }
                var wanted = At(ahead);
                if (due <= 0f) coming = (At(ahead + 0.1).At - wanted.At) / 0.1f;
                if (due <= 0f || snap) mark = wanted;
                else
                {
                    int k = Keepouts(c);
                    var way = c.Walker.Route(wanted.At, _deck, _keep.AsSpan(0, k)).Length;
                    if (SteadicamPlan.Departs(way, due)) mark = wanted;
                }
            }
            // off air, they stand out of the picture of a face or a bust of the singer, and get out of it at once
            bool inTheWay = false;
            if (CloseElsewhere(c.Rig))
            {
                var on = _rigs[OnAir];
                var from = snap || !c.Placed ? mark.At : c.Walker.At;
                var clear = SteadicamPlan.OutOfView(mark.At, from, OnDeck(on.Position), OnDeck(LeadAt), on.ShotView * 8f / 9f);
                inTheWay = clear != mark.At;
                mark = mark with { At = clear };
            }
            int n = Keepouts(c);
            var keep = _keep.AsSpan(0, n);
            if (snap || !c.Placed)
            {
                c.Walker.Reset(SteadicamWalker.PushedOut(mark.At, _deck, keep), mark.Height);
                c.Placed = true;
            }
            // a mark that moves with its subject is walked along with
            var ride = coming ?? (dt > 0f ? (mark.At - c.Mark) / dt : default);
            if (ride.Length() > SteadicamPlan.Hurry) ride = default;
            c.Mark = mark.At;
            c.Walker.Step(mark, inTheWay ? 0.5f : due <= 0f ? 2f : due, _deck, keep, dt, ride);
            r.Carried = FromDeck(c.Walker.At, c.Walker.Height);
            r.Walking = c.Walker.Left > 0.6f;
        }
    }

    /// <summary>The ankles of each operator the show walks (a player's is where the player takes it), rig frame: for the checks.</summary>
    internal IEnumerable<(int Operator, Vector3 L, Vector3 R)> OperatorAnkles()
    {
        for (int i = 0; i < _carried.Count; i++)
        {
            var c = _carried[i];
            if (!c.Placed || _rigs[c.Rig].Operator != 0 || !c.Figure.IsVisibleInTree()) continue;
            var (l, r) = c.Figure.Ankles;
            var to = GlobalTransform.AffineInverse();
            yield return (i, to * l, to * r);
        }
    }

    /// <summary>Whether a face or a bust of the singer is on air from a camera other than rig <paramref name="rig"/>.</summary>
    private bool CloseElsewhere(int rig) => OnAir != rig && OnAirShot.OnLead && OnAirShot.Kind is ShotKind.Face or ShotKind.Bust;

    /// <summary>How near the singer, m, a lens is too near to be played to.</summary>
    private const float TooNear = 1.2f;

    /// <summary>The operators behind their lenses, and the lens in front of the lead they may play to.</summary>
    private void PlaceSteadicams(float dt)
    {
        Vector3? lens = null;
        float near = 6f;
        foreach (var c in _carried)
        {
            var r = _rigs[c.Rig];
            if (r.Operator != 0) Keep(c, dt);
            // the figure is only where its camera is: posing it can wait until somebody looks
            if (Watched) c.Figure.Step(r.Position, r.Yaw, _deckOrigin.Y, dt);
            // never to one off air during a close shot from elsewhere: it would film the back of a head turned away
            if (r.Operator != 0 || CloseElsewhere(c.Rig)) continue;
            var to = (r.Position - LeadAt) with { Y = 0 };
            float d = to.Length();
            if (d > TooNear && d < near && to.Dot(_leadFace) > 0f) { near = d; lens = r.Position; }
        }
        if (Performers != null) Performers.LensAt = lens;
    }
}
