using System;
using System.Collections.Generic;
using System.Linq;

namespace UnitSport.Audio.Cd.Lyrics;

/// <summary>What <c>--lyrictable</c> measures when it compares two scorers (#2552). Pure.</summary>
public static class LyricMetrics
{
    /// <summary>Whether a line's scores reach one side of an axis.</summary>
    public static bool Fires(float[] scores, int axis, bool positive, LyricThreshold[] on) =>
        positive ? scores[axis] >= on[axis].Positive : -scores[axis] >= on[axis].Negative;

    /// <summary>
    /// The classifier for the sides it has labels for, the embedder for the others (calm, boredom). Where an
    /// axis takes a side from each, the one further past its own threshold wins the line.
    /// </summary>
    public static (float[][] Scores, LyricThreshold[] On) Combine(float[][] classifier, LyricThreshold[] classifierOn,
        float[][] embedder, LyricThreshold[] embedderOn)
    {
        var on = classifierOn.Select((t, a) => new LyricThreshold(
            EmotionMap.Covers(a, true) ? t.Positive : embedderOn[a].Positive,
            EmotionMap.Covers(a, false) ? t.Negative : embedderOn[a].Negative)).ToArray();
        var scores = classifier.Select((row, w) => row.Select((c, a) =>
        {
            float positive = Math.Max(0f, EmotionMap.Covers(a, true) ? c : embedder[w][a]);
            float negative = Math.Max(0f, -(EmotionMap.Covers(a, false) ? c : embedder[w][a]));
            return positive / on[a].Positive >= negative / on[a].Negative ? positive : -negative;
        }).ToArray()).ToArray();
        return (scores, on);
    }

    /// <summary>Pearson correlation; null when either side never moves.</summary>
    public static double? Correlation(IReadOnlyList<float> x, IReadOnlyList<float> y)
    {
        if (x.Count < 2) return null;
        double mx = x.Average(), my = y.Average(), xy = 0, xx = 0, yy = 0;
        for (int i = 0; i < x.Count; i++)
        {
            double a = x[i] - mx, b = y[i] - my;
            xy += a * b;
            xx += a * a;
            yy += b * b;
        }
        return xx < 1e-12 || yy < 1e-12 ? null : xy / Math.Sqrt(xx * yy);
    }

    /// <summary>Seconds under at least one of the events.</summary>
    public static float Covered(IEnumerable<LyricEvent> events)
    {
        float total = 0f, end = float.MinValue;
        foreach (var e in events.OrderBy(e => e.T0))
        {
            total += Math.Max(0f, e.T1 - Math.Max(e.T0, end));
            end = Math.Max(end, e.T1);
        }
        return total;
    }

    /// <summary>Of the pairs of events of one axis that overlap in time, how many point the same way.</summary>
    public static (int Same, int Total) Agreement(IReadOnlyList<LyricEvent> a, IReadOnlyList<LyricEvent> b)
    {
        var pairs = a.SelectMany(x => b.Where(y => y.Axis == x.Axis && y.T0 < x.T1 && x.T0 < y.T1),
            (x, y) => x.Positive == y.Positive).ToArray();
        return (pairs.Count(same => same), pairs.Length);
    }
}
