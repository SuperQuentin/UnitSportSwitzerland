using System;

namespace UnitSport.Audio.Cd.Lyrics;

/// <summary>
/// What the words of a song lean to at a moment (#2552): per axis of <see cref="LyricConfig.AxisNames"/> a signed
/// strength -1..1, from the events sounding then, eased in and out inside each. Allocates nothing. The overload
/// on a <c>CdInfo</c> is beside it. Pure.
/// </summary>
public static partial class LyricMoodRuntime
{
    /// <summary>Seconds an event takes to arrive, and to leave.</summary>
    public const float Ease = 0.4f;

    public static void Sample(LyricTimeline? timeline, double songT, Span<float> axes)
    {
        axes.Clear();
        if (timeline?.Events is not { Length: > 0 } events || !double.IsFinite(songT)) return;
        float t = (float)songT, longest = timeline.Longest;
        // events ascend by start: from the last one begun, back while one could still be sounding
        int lo = 0, hi = events.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (events[mid].T0 <= t) lo = mid + 1; else hi = mid;
        }
        for (int i = lo - 1; i >= 0 && t - events[i].T0 <= longest; i--)
        {
            var e = events[i];
            if (t > e.T1 || e.Axis >= axes.Length) continue;
            float k = Math.Clamp(Math.Min(t - e.T0, e.T1 - t) / Ease, 0f, 1f);
            float s = (e.Positive ? 1f : -1f) * e.Intensity / 255f * k * k * (3f - 2f * k);
            if (Math.Abs(s) > Math.Abs(axes[e.Axis])) axes[e.Axis] = s;
        }
    }
}
