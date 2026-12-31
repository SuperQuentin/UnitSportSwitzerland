using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Core;

namespace UnitSport.World;

// --carcount (#2717): how deep two cars' bodies go into each other, per contact from its first tick to its last, how far from
// the view, and in which case: the bar is no more contacts than main and none deeper than 0.2 m within 60 m of the view
public partial class Traffic
{
    /// <summary>A car's body for the overlap probe (m): half its length and half its width, a little inside the drawn model.</summary>
    private const float BodyHalfLength = 2.2f, BodyHalfWidth = 0.85f;

    // following (the two going one way, dirdot over 0.3: the contact line's case, main's bar) and crossing or oncoming
    private readonly List<float> _overlapDepths = new(), _crossDepths = new();
    private int _overlapsNear, _crossNear, _overlapsLogged;

    /// <summary>A contact not seen for this long has ended (s): a far car is stepped only every few ticks (<see cref="ThinStepFrom"/>).</summary>
    private const double OverlapGone = 0.3;

    /// <summary>One contact under way: the deepest it went, when it began, and what the car behind was doing just before.</summary>
    private sealed class Overlap
    {
        public float Depth, Distance = float.MaxValue;
        public double Since, Seen;
        public bool Following;
        public string Case = "";
    }

    private readonly Dictionary<(Vehicle Behind, Vehicle Ahead), Overlap> _overlaps = new();
    private readonly List<(Vehicle, Vehicle)> _overlapsEnded = new();

    /// <summary>
    /// How deep two bodies are in each other (m; 0 apart): of the four axes of the two boxes (each car's heading and its side),
    /// the least overlap, which is how far one would have to move to come clear.
    /// </summary>
    internal static float BodyDepth(Vector3 a, Vector3 aDir, float aFront, float aBack, Vector3 b, Vector3 bDir, float bFront, float bBack)
    {
        Vector2 pa = new(a.X, a.Z), pb = new(b.X, b.Z);
        Vector2 fa = new Vector2(aDir.X, aDir.Z).Normalized(), fb = new Vector2(bDir.X, bDir.Z).Normalized();
        if (!fa.IsFinite() || !fb.IsFinite()) return 0f;
        Vector2 sa = new(-fa.Y, fa.X), sb = new(-fb.Y, fb.X);
        // each box by its middle: a car's head is BodyHalfLength from its front and from its back, plus a bus's extra length
        Vector2 ma = pa + fa * (aFront - aBack) * 0.5f, mb = pb + fb * (bFront - bBack) * 0.5f;
        float ha = BodyHalfLength + (aFront + aBack) * 0.5f, hb = BodyHalfLength + (bFront + bBack) * 0.5f;
        float depth = float.MaxValue;
        Span<Vector2> axes = stackalloc Vector2[] { fa, sa, fb, sb };
        foreach (var axis in axes)
        {
            float ra = ha * Mathf.Abs(fa.Dot(axis)) + BodyHalfWidth * Mathf.Abs(sa.Dot(axis));
            float rb = hb * Mathf.Abs(fb.Dot(axis)) + BodyHalfWidth * Mathf.Abs(sb.Dot(axis));
            float gap = ra + rb - Mathf.Abs((mb - ma).Dot(axis));
            if (gap <= 0f) return 0f;
            depth = Mathf.Min(depth, gap);
        }
        return depth;
    }

    /// <summary>In the pair loop (--carcount): a car and one near it; noted when their bodies touch, by the one further back.</summary>
    private void NoteBodies(Vehicle car, Vehicle other, Vector3 dir, Vector3 d)
    {
        if (!CarCountOn || d.Dot(dir) < 0f || MathX.Flat(d).LengthSquared() > 49f || Mathf.Abs(d.Y) > 3f) return;
        var oDir = other.Route.At(0).Dir;
        float depth = BodyDepth(car.Head, dir, car.Extra, car.ExtraBack, other.Head, oDir, other.Extra, other.ExtraBack);
        if (depth <= 0.02f) return;
        bool following = oDir.Dot(dir) > 0.3f;
        // two meeting each see the other ahead: one of them notes it
        if (!following && car.Habit > other.Habit) return;
        if (!_overlaps.TryGetValue((car, other), out var o) && !_overlaps.TryGetValue((other, car), out o))
        {
            static string Kind(Vehicle v) => v.Route.Edge.Path is not null ? "path" : v.Route.Edge.Transition is not null ? "trans" : "way";
            bool sameEdge = car.Route.Edge == other.Route.Edge;
            string followed = car.LimitOtherPrev == other ? $"followed it ({car.LimitPrev})" : car.LimitOtherPrev is null ? $"not following ({car.LimitPrev})" : $"following another ({car.LimitPrev})";
            o = new Overlap
            {
                Since = GameClock.Now, Following = following,
                Case = FormattableString.Invariant($"{(sameEdge ? "same edge" : "other edge")} {Kind(car)}/{Kind(other)}, behind {followed}, v {car.Speed:F1}/{other.Speed:F1}, dirdot {oDir.Dot(dir):F2}, across {d.Dot(new Vector3(-dir.Z, 0f, dir.X).Normalized()):F2}, idx {car.LaneIndex}/{other.LaneIndex}, turn {car.Turn}/{other.Turn}"),
            };
            _overlaps[(car, other)] = o;
        }
        o.Depth = Mathf.Max(o.Depth, depth);
        o.Seen = GameClock.Now;
        foreach (var f in _foci) o.Distance = Mathf.Min(o.Distance, MathX.Flat(car.Head - f).Length());
    }

    /// <summary>Once a tick (--carcount): the contacts not seen this tick have ended; each is counted with the deepest it went.</summary>
    private void EndOverlaps()
    {
        if (!CarCountOn) return;
        _overlapsEnded.Clear();
        double now = GameClock.Now;
        foreach (var (pair, o) in _overlaps)
        {
            bool gone = !_cars.Contains(pair.Behind) || !_cars.Contains(pair.Ahead);
            if (now - o.Seen < OverlapGone && !gone) continue;
            _overlapsEnded.Add(pair);
            (o.Following ? _overlapDepths : _crossDepths).Add(o.Depth);
            bool near = o.Distance <= 60f && o.Depth > 0.2f;
            if (near && o.Following) _overlapsNear++;
            else if (near) _crossNear++;
            if (near || _overlapsLogged < 40)
            {
                _overlapsLogged++;
                var (e, n) = _origin.ToLv95(pair.Behind.Head);
                GD.Print(FormattableString.Invariant($"[traffic] overlap {o.Depth:F2} m deep for {o.Seen - o.Since:F1} s, {o.Distance:F0} m from the view, at {e:F0},{n:F0}, {(o.Following ? "following" : "crossing or meeting")}: {o.Case}"));
            }
        }
        foreach (var pair in _overlapsEnded) _overlaps.Remove(pair);
    }

    /// <summary>For the minute line (--carcount): the contacts so far, following and crossing or meeting, their median and deepest, and those deeper than 0.2 m within 60 m.</summary>
    private string OverlapSummary() => $"overlaps following: {Depths(_overlapDepths, _overlapsNear)}; crossing or meeting: {Depths(_crossDepths, _crossNear)}";

    private static string Depths(List<float> depths, int near)
    {
        if (depths.Count == 0) return "0";
        var s = depths.ToArray();
        Array.Sort(s);
        return FormattableString.Invariant($"{s.Length}, depth median {s[s.Length / 2]:F2} m, deepest {s[^1]:F2} m, {near} deeper than 0.2 m within 60 m");
    }
}
