// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, TrackedBlockingTests).

using System;
using System.Collections.Generic;
using UnitSport.Audio.Cd.Motion;

namespace UnitSport.Concert;

/// <summary>
/// The lead's blocking with the place on the stage of a song's tracked performance (<see cref="MotionTrack"/>) wherever it was seen, and
/// the show's own <see cref="Plan"/> in between. Made once for a song and a pure function of the beat like every blocking, so the feet
/// step under it, the cameras read it ahead and every peer with the file has the same one.
///
/// <para>
/// The track is laid on the free band of the deck in front of the band: scaled down when it is wider or deeper, smoothed, and held to a
/// speed the steps of the music can cover. Where a gap starts the lead walks to the plan (<see cref="StageCatchUp"/>), and back so as to
/// be in place when the track comes in again; a gap too short for both walks is spent where they are. A performer who hardly moves in the
/// video (<see cref="MotionTrack.StaysPut"/>) holds the last place seen through every gap instead, facing the audience, and never goes to the plan.
/// </para>
/// </summary>
public sealed class TrackedBlocking : IStageBlocking
{
    private const int Hz = 20;
    /// <summary>A place seen for less than this is not worth walking to, s.</summary>
    private const float Shortest = 1.5f;
    /// <summary>A step covers this much at most on a tracked path, m.</summary>
    private const float Step = 0.6f;

    /// <summary>A stretch of the song: the plan (no walk), a walk, or the track itself.</summary>
    private readonly record struct Stretch(double From, IStageBlocking? Walk, bool Plan);

    private readonly List<Stretch> _stretches = new();
    private readonly float[] _x, _z, _yaw;
    private readonly double _first, _per;
    private readonly float _bpm;
    private readonly StageFloor[] _floors;

    /// <summary>The show's own blocking: where the lead is in a long gap.</summary>
    public IStageBlocking Plan { get; }
    /// <summary>How far to either side of the middle the lead goes, m: the others on the deck stand clear of it.</summary>
    public float Reach { get; }
    /// <summary>Whether any of the track is used.</summary>
    public bool Any { get; }

    /// <param name="firstBeat">Seconds into the song of the plan's beat 0.</param>
    public TrackedBlocking(IStageBlocking plan, MotionTrack track, StageFloor floor, float bpm, double firstBeat)
    {
        Plan = plan;
        _bpm = bpm;
        _per = 60.0 / bpm;
        _first = firstBeat;
        int n = Math.Max(1, (int)(track.Duration * Hz));
        (_x, _z, _yaw) = (new float[n], new float[n], new float[n]);
        var seen = new bool[n];
        // the track's x is as the audience reads it, the deck's as the artists do (their own right): the other way round
        for (int i = 0; i < n; i++)
            if (track.SampleStage(i / (double)Hz, out var s) > 0f) (seen[i], _x[i], _z[i], _yaw[i]) = (true, -s.X, s.Z, -s.Yaw);
        var runs = Runs(seen);
        Any = runs.Count > 0;
        if (!Any)
        {
            _floors = new[] { floor };
            _stretches.Add(new Stretch(double.NegativeInfinity, null, true));
            return;
        }
        // a stray moment left out of the runs is as good as unseen
        int k = 0;
        for (int i = 0; i < n; i++)
        {
            while (k < runs.Count && runs[k].To < i) k++;
            seen[i] &= k < runs.Count && i >= runs[k].From;
        }
        Fill(seen);
        if (track.StaysPut) Hold(seen);
        foreach (var v in new[] { _x, _z }) { Smooth(v, 5); Smooth(v, 5); }
        Smooth(_yaw, 3);
        Reach = Lay(floor, seen);
        _floors = FloorsOf(floor, Reach);
        LimitSpeed(MathF.Max(1f, plan.At(0).StepsPerSecond) * Step);
        if (track.StaysPut) _stretches.Add(new Stretch(double.NegativeInfinity, null, false));
        else Join(runs);
    }

    // ---- making it -----------------------------------------------------------------------------------

    private static List<(int From, int To)> Runs(bool[] seen)
    {
        var runs = new List<(int From, int To)>();
        for (int i = 0; i < seen.Length; i++)
        {
            if (!seen[i]) continue;
            int from = i;
            while (i + 1 < seen.Length && seen[i + 1]) i++;
            // a blink of the tracker is no gap
            if (runs.Count > 0 && from - runs[^1].To < Hz / 2) runs[^1] = (runs[^1].From, i);
            else runs.Add((from, i));
        }
        runs.RemoveAll(r => r.To - r.From < Shortest * Hz && !(r.From == 0 && r.To == seen.Length - 1));
        return runs;
    }

    /// <summary>What was not seen, on the line from the last seen place to the next (the turn the short way), then all of it smoothed.</summary>
    private void Fill(bool[] seen)
    {
        int last = -1;
        for (int i = 0; i < seen.Length; i++)
        {
            if (!seen[i]) continue;
            if (last < 0)
                for (int j = 0; j < i; j++) (_x[j], _z[j], _yaw[j]) = (_x[i], _z[i], _yaw[i]);
            else
            {
                _yaw[i] = _yaw[last] + StageFeet.Wrap(_yaw[i] - _yaw[last]);
                for (int j = last + 1; j < i; j++)
                {
                    float t = (j - last) / (float)(i - last);
                    _x[j] = _x[last] + (_x[i] - _x[last]) * t;
                    _z[j] = _z[last] + (_z[i] - _z[last]) * t;
                    _yaw[j] = _yaw[last] + (_yaw[i] - _yaw[last]) * t;
                }
            }
            last = i;
        }
        for (int j = last + 1; j < seen.Length; j++) (_x[j], _z[j], _yaw[j]) = (_x[last], _z[last], _yaw[last]);
    }

    /// <summary>
    /// The gaps of a lead who stays put: standing where they were last seen, turned to the audience, and off to the next place only just in time
    /// for it (<see cref="Fill"/>'s even drift would have them creep there for minutes).
    /// </summary>
    private void Hold(bool[] seen)
    {
        const float pace = 0.6f, turn = 1f;   // m/s, and s to turn to the audience or back
        int n = seen.Length;
        for (int a = 0; a < n; a++)
        {
            if (seen[a]) continue;
            int b = a;
            while (b < n && !seen[b]) b++;
            int from = a > 0 ? a - 1 : b, to = b < n ? b : from;
            float dx = _x[to] - _x[from], dz = _z[to] - _z[from], x = _x[from], z = _z[from], yaw0 = _yaw[from], yaw1 = _yaw[to];
            float front = MathF.Round(yaw0 / MathF.Tau) * MathF.Tau, ahead = MathF.Round(yaw1 / MathF.Tau) * MathF.Tau;
            float walk = Math.Clamp(MathF.Sqrt(dx * dx + dz * dz) / pace * Hz, 1f, Math.Max(1f, b - a));
            for (int i = a; i < b; i++)
            {
                float k = Math.Clamp(1f - (to - i) / walk, 0f, 1f);
                (_x[i], _z[i]) = (x + dx * k, z + dz * k);
                float leave = a > 0 ? Math.Clamp(1f - (i - a) / (turn * Hz), 0f, 1f) : 0f, come = b < n ? Math.Clamp(1f - (b - i) / (turn * Hz), 0f, 1f) : 0f;
                float mid = leave > 0f ? front + (yaw0 - front) * leave : ahead;
                _yaw[i] = mid + (yaw1 - mid) * come;
            }
            a = b;
        }
    }

    /// <summary>Each sample the mean of those within <paramref name="r"/> of it.</summary>
    private static void Smooth(float[] v, int r)
    {
        var sum = new double[v.Length + 1];
        for (int i = 0; i < v.Length; i++) sum[i + 1] = sum[i] + v[i];
        for (int i = 0; i < v.Length; i++)
        {
            int k = Math.Min(r, Math.Min(i, v.Length - 1 - i));
            v[i] = (float)((sum[i + k + 1] - sum[i - k]) / (2 * k + 1));
        }
    }

    /// <summary>The track's space onto the deck: its middle in the middle of the free band before the band, scaled down where it does not fit. Returns how far to a side it goes.</summary>
    private float Lay(StageFloor f, bool[] seen)
    {
        float hw = f.Width / 2f, side = f.Round ? f.Rim : hw - 0.6f, roam = 0f;
        float back = Math.Max(f.Round ? -f.Rim : -f.Depth + 0.8f, f.HomeZ - 1f), front = f.Round ? Math.Min(f.Rim, f.HomeZ + 2.5f) : f.Front;
        foreach (var a in f.Areas)
        {
            if (a.Visit) roam = Math.Max(roam, a.Rx);
            else back = Math.Max(back, a.Z + a.Rz + StageFloor.Keep + 0.05f);
        }
        if (roam > 0f) side = Math.Min(side, Math.Max(2.5f, hw - 1f - 2f * roam - StageFloor.Keep));
        back = Math.Min(back, front - 0.3f);
        float mid = (back + front) / 2f, half = (front - back) / 2f;
        float ex = Most(_x, seen), ez = Most(_z, seen), kx = Math.Min(1f, side / ex), kz = Math.Min(1f, half / ez), reach = 0f;
        for (int i = 0; i < _x.Length; i++)
        {
            _x[i] = Math.Clamp(_x[i] * kx, -side, side);
            _z[i] = mid + Math.Clamp(_z[i] * kz, -half, half);
            reach = Math.Max(reach, MathF.Abs(_x[i]));
        }
        return reach;
    }

    /// <summary>How far from 0 nearly all (98 %) of the seen values are: one stray place does not shrink the rest.</summary>
    private static float Most(float[] v, bool[] seen)
    {
        var far = new List<float>();
        for (int i = 0; i < v.Length; i++) if (seen[i]) far.Add(MathF.Abs(v[i]));
        far.Sort();
        return Math.Max(0.1f, far[(int)((far.Count - 1) * 0.98f)]);
    }

    /// <summary>How far aside an artist roaming <paramref name="roam"/> about <paramref name="x"/> stands to leave the lead <paramref name="reach"/> to that side.</summary>
    public static float Aside(float x, float roam, float reach) =>
        roam <= 0f ? 0f : (x < 0f ? -1f : 1f) * Math.Max(0f, reach + StageFloor.Keep + roam + 0.05f - MathF.Abs(x));

    /// <summary>The floors a walk is tried on: with the others stepped aside, where they always are, and with only what cannot move.</summary>
    private static StageFloor[] FloorsOf(StageFloor f, float reach)
    {
        var aside = new StageArea[f.Areas.Length];
        for (int i = 0; i < aside.Length; i++)
        {
            var a = f.Areas[i];
            if (a.Visit)
            {
                a = a with { X = Math.Clamp(a.X + Aside(a.X, a.Rx, reach), -f.Width / 2f + 1f, f.Width / 2f - 1f) };
                a = a with { Rx = Math.Clamp(MathF.Abs(a.X) - reach - StageFloor.Keep - 0.02f, 0.1f, a.Rx) };
            }
            aside[i] = a;
        }
        return new[] { f with { Areas = aside }, f, f with { Areas = Array.FindAll(f.Areas, a => !a.Visit) } };
    }

    /// <summary>No faster than the steps can carry: held forwards and backwards in time and the middle taken, so it neither trails nor leads.</summary>
    private void LimitSpeed(float speed)
    {
        float most = speed / Hz;
        int n = _x.Length;
        float[] fx = (float[])_x.Clone(), fz = (float[])_z.Clone();
        for (int i = 1; i < n; i++) Hold(fx, fz, i, i - 1, most);
        for (int i = n - 2; i >= 0; i--) Hold(_x, _z, i, i + 1, most);
        for (int i = 0; i < n; i++) { _x[i] = (_x[i] + fx[i]) / 2f; _z[i] = (_z[i] + fz[i]) / 2f; }
    }

    private static void Hold(float[] x, float[] z, int i, int from, float most)
    {
        float dx = x[i] - x[from], dz = z[i] - z[from], d = MathF.Sqrt(dx * dx + dz * dz);
        if (d <= most) return;
        x[i] = x[from] + dx / d * most;
        z[i] = z[from] + dz / d * most;
    }

    private double BeatOf(int sample) => (sample / (double)Hz - _first) / _per;

    /// <summary>The song cut into the track, the walks to and from the plan, and the plan.</summary>
    private void Join(List<(int From, int To)> runs)
    {
        for (int k = 0; k <= runs.Count; k++)
        {
            double a = k == 0 ? BeatOf(0) : BeatOf(runs[k - 1].To), b = k == runs.Count ? double.PositiveInfinity : BeatOf(runs[k].From);
            StageCatchUp? there = null, back = null;
            double left = a;
            if (k > 0)
            {
                // setting off as soon as there is a way: at once, or once the plan has them somewhere they can walk to
                for (double at = a; at < a + 32 && at < b && there == null; at += 1.0)
                    if ((there = Walk(OnTrack(at), at, Plan)) != null) left = at;
                if (there == null) continue;
            }
            double free = there?.Until ?? a;
            if (k < runs.Count)
            {
                var here = OnTrack(b);
                var stand = new Stand(Plan, here.X, here.Z, here.Yaw);
                for (double at = b - 4; at >= Math.Max(free, b - 64) && back == null; at -= 1.0)
                    if (Walk(Plan.At(at), at, stand) is { } way && way.Until <= b + 1e-6)
                    {
                        back = way;
                        // a gap too short for both: neither
                        if (k == 0) Add(double.NegativeInfinity, null, true);
                        else { Add(left, there, false); Add(free, null, true); }
                        Add(at, back, false);
                        Add(b, null, false);
                    }
                if (back == null && k == 0) Add(double.NegativeInfinity, null, false);
            }
            else
            {
                Add(left, there, false);
                Add(free, null, true);
            }
        }
    }

    private void Add(double from, IStageBlocking? walk, bool plan)
    {
        if (_stretches.Count > 0 && _stretches[^1].From >= from - 1e-9) _stretches.RemoveAt(_stretches.Count - 1);
        _stretches.Add(new Stretch(_stretches.Count == 0 ? double.NegativeInfinity : from, walk, plan));
    }

    /// <summary>A walk to or from the track, with room made by the others; null when there is no way over the deck.</summary>
    public StageCatchUp? Walk(in StageState from, double beat, IStageBlocking to)
    {
        foreach (var floor in _floors)
            if (new StageCatchUp(from, beat, to, _bpm, floor) is { } way && way.Until > beat) return way;
        return null;
    }

    /// <summary>Waiting in place for the track to come in, doing what the plan does there.</summary>
    private sealed class Stand : IStageBlocking
    {
        private readonly IStageBlocking _plan;
        private readonly float _x, _z, _yaw;
        public Stand(IStageBlocking plan, float x, float z, float yaw) => (_plan, _x, _z, _yaw) = (plan, x, z, yaw);
        public StageState At(double beat) => _plan.At(beat) with { X = _x, Z = _z, Vx = 0f, Vz = 0f, Yaw = _yaw, ToCamera = 0f };
    }

    // ---- reading it ----------------------------------------------------------------------------------

    private Stretch StretchAt(double beat)
    {
        int i = _stretches.Count - 1;
        while (i > 0 && _stretches[i].From > beat) i--;
        return _stretches[i];
    }

    /// <summary>Whether the show's own plan has the lead at this beat, untouched.</summary>
    public bool OnPlan(double beat) => StretchAt(beat).Plan;

    /// <summary>Whether the lead is on the track (or waits on it through a short gap), not on a walk or the plan.</summary>
    public bool OnTrackAt(double beat) => StretchAt(beat) is { Plan: false, Walk: null };

    public StageState At(double beat)
    {
        var s = StretchAt(beat);
        return s.Plan ? Plan.At(beat) : s.Walk?.At(beat) ?? OnTrack(beat);
    }

    private StageState OnTrack(double beat)
    {
        double at = (_first + beat * _per) * Hz;
        int last = _x.Length - 1;
        double c = Math.Clamp(at, 0.0, last);
        int i = Math.Min((int)c, Math.Max(0, last - 1)), j = Math.Min(i + 1, last);
        float f = (float)(c - i);
        bool still = at <= 0 || at >= last;
        return Plan.At(beat) with
        {
            X = _x[i] + (_x[j] - _x[i]) * f, Z = _z[i] + (_z[j] - _z[i]) * f, Yaw = StageFeet.Wrap(_yaw[i] + (_yaw[j] - _yaw[i]) * f),
            Vx = still ? 0f : (_x[j] - _x[i]) * Hz, Vz = still ? 0f : (_z[j] - _z[i]) * Hz, ToCamera = 0f,
        };
    }
}
