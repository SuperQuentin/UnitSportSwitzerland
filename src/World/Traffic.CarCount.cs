using System;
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
    private double _onStreetAt, _removedAt;

    /// <summary>
    /// The cars on the street the focus stands on (#2717): within 150 m ahead or behind, at most 12 m off the line of the
    /// nearest road and driving along it. -1 off any road.
    /// </summary>
    private int OnStreet(Vector3 focus)
    {
        if (_roads is null) return -1;
        float best = 25f;
        Vector3 at = default, along = default;
        foreach (var e in _roads.Edges)
        {
            if (CarWeight(e) <= 0f || e.Path is not null || !NearAny(e, 25f)) continue;
            for (int k = 1; k < e.Points.Length; k++)
            {
                var a = MathX.Flat(e.Points[k - 1]); var b = MathX.Flat(e.Points[k]); var f = MathX.Flat(focus);
                var ab = b - a; float len2 = ab.LengthSquared();
                if (len2 < 0.01f) continue;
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

    private void PrintCarCount(Vector3 focus)
    {
        if (!CarCountOn) return;
        if (GameClock.Now >= _onStreetAt)
        {
            _onStreetAt = GameClock.Now + 2.0;
            int n = OnStreet(focus);
            if (n >= 0) _onStreet[_onStreetN++ % _onStreet.Length] = n;
        }
        if (GameClock.Now >= _removedAt)
        {
            if (_removedAt > 0)
                GD.Print($"[traffic] cars taken away in the last minute: {Removed[0]} past the range, {Removed[1]} stuck, {Removed[2]} too many");
            Array.Clear(Removed);
            _removedAt = GameClock.Now + 60.0;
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
        GD.Print($"[traffic] cars round the view at {GameClock.Now:F0} s: {near} within 100 m, {near150} within 150 m ({moving150} moving), {mid} within 300 m, {street} on the street (median {median} over {have * 2} s), {_cars.Count} in all, x{PlaceFactor:F2}{(InTown ? $", town, {TownCulled} thinned, {AppearedInView} appeared and {VanishedInView} vanished in view" : "")}, longest spawn step {SpawnStepMs:F2} ms"); SpawnStepMs = 0;
    }
}
