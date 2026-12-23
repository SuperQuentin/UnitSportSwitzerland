using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;

namespace UnitSport.Audio.Cd.Lyrics;

/// <summary>A few consecutive words scored together, placed at their middle.</summary>
public readonly record struct LyricWindow(float T0, float T1, string Text)
{
    public float Time => 0.5f * (T0 + T1);
}

/// <summary>
/// An axis in embedding space: along positive centroid - negative centroid, zero where the neutral
/// sentences project (not the poles' midpoint: neutral text scored +0.43 with it). +1 and -1 are one
/// standard deviation past the mean of that pole's own anchors: at the centroid, any short sentence near
/// the average anchor saturated. Pure.
/// </summary>
public sealed class AxisProjection
{
    private const float Edge = 0.1f;   // neutral is kept this share of the centroids' distance inside them

    private readonly float[] _axis;
    private readonly float _zero, _up, _down;

    public AxisProjection(IReadOnlyList<float[]> positive, IReadOnlyList<float[]> negative, float[] neutral)
    {
        var pos = Centroid(positive);
        var neg = Centroid(negative);
        _axis = new float[pos.Length];
        double n = 0;
        for (int i = 0; i < _axis.Length; i++) { _axis[i] = pos[i] - neg[i]; n += _axis[i] * _axis[i]; }
        n = Math.Sqrt(n);
        if (n < 1e-6) { Array.Clear(_axis); return; }   // the poles are the same: everything is neutral
        for (int i = 0; i < _axis.Length; i++) _axis[i] /= (float)n;
        float a = Dot(pos), b = Dot(neg), margin = Edge * (a - b);
        _zero = Math.Clamp(Dot(neutral), b + margin, a - margin);
        _up = Reach(positive, 1f, margin);
        _down = Reach(negative, -1f, margin);
    }

    public static float[] Centroid(IReadOnlyList<float[]> vectors)
    {
        var mean = new float[vectors[0].Length];
        foreach (var v in vectors)
            for (int i = 0; i < mean.Length; i++) mean[i] += v[i] / vectors.Count;
        return mean;
    }

    public float Score(float[] v)
    {
        if (_up <= 0f) return 0f;
        float p = Dot(v) - _zero;
        return Math.Clamp(p >= 0f ? p / _up : p / _down, -1f, 1f);
    }

    /// <summary>Mean + standard deviation of a pole's anchors, measured from zero towards that pole.</summary>
    private float Reach(IReadOnlyList<float[]> anchors, float side, float least)
    {
        var p = anchors.Select(v => side * (Dot(v) - _zero)).ToArray();
        float mean = p.Average();
        float deviation = MathF.Sqrt(p.Sum(x => (x - mean) * (x - mean)) / p.Length);
        return Math.Max(mean + deviation, least);
    }

    private float Dot(float[] v)
    {
        float d = 0f;
        for (int i = 0; i < _axis.Length; i++) d += v[i] * _axis[i];
        return d;
    }
}

/// <summary>The scores that start an event on each side of an axis, both positive numbers.</summary>
public readonly record struct LyricThreshold(float Positive, float Negative);

/// <summary>A song's windows, their raw and smoothed scores (window x axis) and the events.</summary>
public sealed record LyricScores(LyricWindow[] Windows, float[][] Raw, float[][] Smoothed, LyricEvent[] Events, LyricThreshold[] On);

/// <summary>The pure maths from words to events (#2552): windows, smoothing, events.</summary>
public static class LyricScoring
{
    /// <summary>
    /// From every word: up to <paramref name="maxWords"/> words spanning at most <paramref name="maxSeconds"/>,
    /// never across a silence longer than that. The original text, as transcribed.
    /// </summary>
    public static LyricWindow[] Windows(IReadOnlyList<LyricWord> words, int maxWords, float maxSeconds)
    {
        var all = new LyricWindow[words.Count];
        var text = new StringBuilder();
        for (int i = 0; i < words.Count; i++)
        {
            text.Clear().Append(words[i].Text);
            float end = words[i].T1;
            for (int j = i + 1; j < words.Count && j - i < maxWords; j++)
            {
                if (words[j].T0 - words[j - 1].T1 > maxSeconds || words[j].T1 - words[i].T0 > maxSeconds) break;
                text.Append(' ').Append(words[j].Text);
                end = words[j].T1;
            }
            all[i] = new LyricWindow(words[i].T0, end, text.ToString());
        }
        return all;
    }

    /// <summary>
    /// A centred (no lag) triangular average over time, <paramref name="seconds"/> wide, of values at
    /// irregular ascending <paramref name="times"/>.
    /// </summary>
    public static float[] Smooth(IReadOnlyList<float> times, IReadOnlyList<float> values, float seconds)
    {
        var result = new float[values.Count];
        float half = 0.5f * seconds;
        for (int i = 0, from = 0; i < values.Count; i++)
        {
            if (half <= 0f) { result[i] = values[i]; continue; }
            while (times[i] - times[from] >= half) from++;
            float sum = 0f, weight = 0f;
            for (int j = from; j < values.Count && times[j] - times[i] < half; j++)
            {
                float w = 1f - Math.Abs(times[j] - times[i]) / half;
                sum += w * values[j];
                weight += w;
            }
            result[i] = sum / weight;
        }
        return result;
    }

    /// <summary>
    /// Per axis and side, the config's threshold raised to the 95th percentile of what the neutral anchors
    /// (window x axis) score on that side: what says nothing should rarely start an event.
    /// </summary>
    public static LyricThreshold[] Thresholds(LyricConfig config, IReadOnlyList<float[]> neutral) =>
        config.Axes.Select((axis, a) =>
        {
            float Floor(float side)
            {
                var sorted = neutral.Select(n => Math.Max(0f, side * n[a])).OrderBy(v => v).ToArray();
                return sorted.Length == 0 ? axis.On : Math.Max(axis.On, sorted[(int)Math.Ceiling(0.95 * sorted.Length) - 1]);
            }
            return new LyricThreshold(Floor(1f), Floor(-1f));
        }).ToArray();

    /// <summary>The effective thresholds of a scorer on this config's neutral anchors.</summary>
    public static LyricThreshold[] Thresholds(LyricConfig config, ILyricScorer scorer, CancellationToken ct) =>
        Thresholds(config, scorer.Score(LyricConfig.AnchorLanguages.SelectMany(l => config.Neutral[l]).ToArray(), ct));

    /// <summary>
    /// The events of one axis from its smoothed scores: on at its side of <paramref name="on"/>, off below
    /// <see cref="LyricConfig.OffRatio"/> of it (or across a silence); close events of the same pole merged,
    /// short ones dropped, and nothing within the cooldown after the one before. A side the axis has turned off
    /// (<see cref="LyricAxis.NegativeEvents"/>) never starts one, so it counts for none of these.
    /// </summary>
    public static List<LyricEvent> AxisEvents(IReadOnlyList<float> times, IReadOnlyList<float> scores,
        byte axis, LyricThreshold on, LyricConfig config)
    {
        var found = new List<(float T0, float T1, bool Positive, float Peak)>();
        bool active = false, positive = false, dips = config.Axes[axis].NegativeEvents;
        float t0 = 0f, t1 = 0f, peak = 0f;
        for (int i = 0; i < times.Count; i++)
        {
            float s = scores[i];
            if (active && ((positive ? s : -s) < config.OffRatio * (positive ? on.Positive : on.Negative) || times[i] - t1 > config.WindowSeconds))
            {
                found.Add((t0, t1, positive, peak));
                active = false;
            }
            if (!active && (s >= on.Positive || dips && -s >= on.Negative)) { active = true; positive = s > 0f; t0 = times[i]; peak = 0f; }
            if (active) { t1 = times[i]; peak = Math.Max(peak, Math.Abs(s)); }
        }
        if (active) found.Add((t0, t1, positive, peak));

        for (int i = 1; i < found.Count; i++)
        {
            var (a, b) = (found[i - 1], found[i]);
            if (a.Positive != b.Positive || b.T0 - a.T1 > config.MergeGapSeconds) continue;
            found[i - 1] = (a.T0, b.T1, a.Positive, Math.Max(a.Peak, b.Peak));
            found.RemoveAt(i--);
        }

        var events = new List<LyricEvent>();
        foreach (var e in found)
        {
            if (e.T1 - e.T0 < config.MinSeconds) continue;
            if (events.Count > 0 && e.T0 - events[^1].T1 < config.CooldownSeconds) continue;
            events.Add(new LyricEvent(e.T0, e.T1, axis, e.Positive, (byte)Math.Clamp(MathF.Round(e.Peak * 255f), 0f, 255f)));
        }
        return events;
    }

    /// <summary>Words to windows, scores, smoothed scores and events, in one go.</summary>
    public static LyricScores Run(IReadOnlyList<LyricWord> words, ILyricScorer scorer, LyricConfig config, CancellationToken ct)
    {
        var windows = Windows(words, config.WindowWords, config.WindowSeconds);
        var raw = scorer.Score(windows.Select(w => w.Text).ToArray(), ct);
        return Events(windows, raw, Thresholds(config, scorer, ct), config);
    }

    /// <summary>Scored windows (window x axis) to smoothed scores and events.</summary>
    public static LyricScores Events(LyricWindow[] windows, float[][] raw, LyricThreshold[] on, LyricConfig config)
    {
        var times = windows.Select(w => w.Time).ToArray();
        var smoothed = windows.Select(_ => new float[config.Axes.Length]).ToArray();
        var events = new List<LyricEvent>();
        for (int a = 0; a < config.Axes.Length; a++)
        {
            var s = Smooth(times, raw.Select(r => r[a]).ToArray(), config.SmoothingSeconds);
            for (int i = 0; i < s.Length; i++) smoothed[i][a] = s[i];
            events.AddRange(AxisEvents(times, s, (byte)a, on[a], config));
        }
        return new LyricScores(windows, raw, smoothed, events.OrderBy(e => e.T0).ThenBy(e => e.Axis).ToArray(), on);
    }
}
