using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Core;

namespace UnitSport.World;

// --carcount (#2717): every 10 s, the cars round the view, to compare a street's traffic before and after a change
public partial class Traffic
{
    private static readonly bool CarCountOn = CmdArgs.Has("--carcount");
    private double _carCountAt;

    /// <summary>Town cars placed, or taken away, where a focus could see them (#2717: both should stay 0).</summary>
    private int AppearedInView, VanishedInView;

    /// <summary>The longest spawn step (ms) since the last count (#2717: a town's burst must not make a tick jump).</summary>
    private double SpawnStepMs;

    /// <summary>Cars on the player's street within 150 m, every 2 s over the last 2 min (#2717, the count's median).</summary>
    private readonly int[] _onStreet = new int[60];
    private int _onStreetN;
    private double _onStreetAt, _passAt, _minuteAt;

    /// <summary>Of the 2 s samples, those with more than <see cref="QueueCount"/> cars standing within 150 m (#2717).</summary>
    private int _queueSamples, _samples, _standingMax;
    private const int QueueCount = 5;

    /// <summary>
    /// Cars coming past the focus (within <see cref="PassNear"/> m, once a second): whether each is near now and when it came
    /// past (#2717: a third time within <see cref="CircleWindow"/> s is a car circling the block).
    /// </summary>
    private readonly Dictionary<Vehicle, (bool Near, double First, double Second)> _passes = new();
    private readonly List<Vehicle> _passGone = new();
    private int _circling;
    private const float PassNear = 40f;
    private const double CircleWindow = 120.0;

    /// <summary>
    /// The cars on the street the focus stands on (#2717): within 150 m ahead or behind, at most 12 m off the line of the
    /// nearest road and driving along it. -1 off any road.
    /// </summary>
    private int OnStreet(Vector3 focus)
    {
        if (_roads is null) return -1;
        var f = MathX.Flat(focus);
        float best = 25f;
        Vector3 at = default, along = default;
        foreach (var e in _roads.Edges)
        {
            if (CarWeight(e) <= 0f || e.Path is not null) continue;
            for (int k = 1; k < e.Points.Length; k++)
            {
                var a = MathX.Flat(e.Points[k - 1]); var b = MathX.Flat(e.Points[k]);
                var ab = b - a; float len2 = ab.LengthSquared();
                if (len2 < 0.01f || (a - f).Length() > 600f) continue;
                float t = Mathf.Clamp((f - a).Dot(ab) / len2, 0f, 1f);
                float d = (a + ab * t - f).Length();
                if (d < best) (best, at, along) = (d, a + ab * t, ab.Normalized());
            }
        }
        if (best >= 25f) return -1;
        int n = 0;
        foreach (var v in _cars)
        {
            var (head, dir) = v.Route.At(0);
            var off = MathX.Flat(head) - at;
            float ahead = off.Dot(along);
            if (Mathf.Abs(ahead) > 150f || (off - along * ahead).Length() > 12f) continue;
            if (Mathf.Abs(MathX.Flat(dir).Normalized().Dot(along)) < 0.7f) continue;
            n++;
        }
        return n;
    }

    /// <summary>Once a second (#2717): which cars came past the focus, and which came past a third time within the window.</summary>
    private void CountPasses(Vector3 focus)
    {
        double now = GameClock.Now;
        foreach (var v in _cars)
        {
            bool near = MathX.Flat(v.Head - focus).Length() <= PassNear;
            _passes.TryGetValue(v, out var p);
            if (near && !p.Near)
            {
                // it comes past: a third time within the window is a car circling the block
                if (p.First > 0 && p.Second > 0 && now - p.First <= CircleWindow) _circling++;
                p = p.First <= 0 ? (true, now, 0.0) : p.Second <= 0 ? (true, p.First, now) : (true, p.Second, now);
            }
            p.Near = near;
            _passes[v] = p;
        }
        _passGone.Clear();
        foreach (var v in _passes.Keys) if (!_cars.Contains(v)) _passGone.Add(v);
        foreach (var v in _passGone) _passes.Remove(v);
    }

    private void PrintCarCount(Vector3 focus)
    {
        if (!CarCountOn) return;
        if (GameClock.Now >= _passAt)
        {
            _passAt = GameClock.Now + 1.0;
            CountPasses(focus);
        }
        if (GameClock.Now >= _onStreetAt)
        {
            _onStreetAt = GameClock.Now + 2.0;
            int n = OnStreet(focus);
            if (n >= 0) _onStreet[_onStreetN++ % _onStreet.Length] = n;
            int standing = 0;
            foreach (var v in _cars)
                if (v.Speed < 0.5f && MathX.Flat(v.Head - focus).Length() <= 150f) standing++;
            _samples++;
            if (standing > QueueCount) _queueSamples++;
            _standingMax = Math.Max(_standingMax, standing);
        }
        if (GameClock.Now >= _minuteAt)
        {
            if (_minuteAt > 0)
                GD.Print($"[traffic] in the last minute: {CountMinute()}, {_queueSamples} of {_samples} looks with more than {QueueCount} cars standing within 150 m (at most {_standingMax}), {_circling} cars past a third time within {CircleWindow:F0} s");
            _queueSamples = _samples = _standingMax = _circling = 0;
            _minuteAt = GameClock.Now + 60.0;
        }
        if (GameClock.Now < _carCountAt) return;
        _carCountAt = GameClock.Now + 10.0;
        int have = Math.Min(_onStreetN, _onStreet.Length);
        var sorted = _onStreet[..have];
        Array.Sort(sorted);
        int street = sorted.Length > 0 ? _onStreet[(_onStreetN - 1) % _onStreet.Length] : -1;
        int median = sorted.Length > 0 ? sorted[sorted.Length / 2] : -1;
        int near = 0, near150 = 0, moving150 = 0, mid = 0;
        foreach (var v in _cars)
        {
            float d = MathX.Flat(v.Route.At(0).Pos - focus).Length();
            if (d <= 100f) near++;
            if (d <= 150f) { near150++; if (v.Speed > 1f) moving150++; }
            if (d <= 300f) mid++;
        }
        GD.Print($"[traffic] cars round the view at {GameClock.Now:F0} s: {near} within 100 m, {near150} within 150 m ({moving150} moving), {mid} within 300 m, {street} on the street (median {median} over {have * 2} s), {_cars.Count} in all{CountTown()}");
    }

    // ---- the branch's own part (#2717): the base tree's copy has these two as stubs ----

    private string CountMinute()
    {
        string s = $"{Removed[0]} cars taken away past the range, {Removed[1]} stuck, {Removed[2]} too many";
        Array.Clear(Removed);
        return s;
    }

    private string CountTown()
    {
        string s = $", x{PlaceFactor:F2}{(InTown ? $", town, {TownCulled} thinned, {AppearedInView} appeared and {VanishedInView} vanished in view" : "")}, longest spawn step {SpawnStepMs:F2} ms";
        SpawnStepMs = 0;
        return s;
    }
}
