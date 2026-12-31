using System;

namespace UnitSport.World.Ropeways;

/// <summary>What is heard of a lift (#3383) besides its drive.</summary>
public enum LiftSound : byte { DoorsOpen, DoorsShut, Bell, Sheaves }

/// <summary>
/// A sound of a lift: every carrier makes it <paramref name="T"/> s into its round trip, at <paramref name="S"/> m along the
/// line, on the return side or the second track (<paramref name="OnSide"/>) or on the way up's.
/// </summary>
public readonly record struct LiftCue(double T, LiftSound Sound, float S, bool OnSide);

/// <summary>
/// When a lift's sounds come, from its <see cref="LiftProfile"/> alone (#3383): every peer hears the same door at the same
/// moment, and a lift that is slowed or stopped slows or stops its sounds too. Pure.
/// </summary>
public static class LiftCues
{
    /// <summary>How long before it leaves a cable car's bell rings, s.</summary>
    public const double BellBefore = 5;
    /// <summary>A pylon nearer to an end than this is part of the station, m.</summary>
    private const float Clear = 15f;

    /// <summary>A line's cues: cabins' doors and bells at both ends, a rattle at each pylon on both sides.</summary>
    public static LiftCue[] Of(RopewayLine line)
    {
        var p = line.Profile;
        double length = p.Length;
        int pylons = 0;
        for (int i = 1; i < line.Arc.Length - 1; i++)
            if (IsPylon(line, i)) pylons++;
        var cues = new LiftCue[2 * pylons + (line.Shuttle ? 6 : line.Cabin ? 4 : 0)];
        int n = 0;
        for (int i = 1; i < line.Arc.Length - 1; i++)
        {
            if (!IsPylon(line, i)) continue;
            float s = line.Arc[i];
            cues[n++] = new LiftCue(p.TimeAt(s), LiftSound.Sheaves, s, false);
            // a cable car's cabin keeps its track both ways; which one it is on is the carrier's
            cues[n++] = new LiftCue(p.TimeAt(2 * length + p.Turn - s), LiftSound.Sheaves, s, !line.Shuttle);
        }
        if (line.Shuttle)
        {
            double up = p.RideTime, down = p.Period - RopewayMotion.Dwell;
            foreach (var (arrive, s) in new[] { (up, line.Length), (down, 0f) })
            {
                double leave = arrive + RopewayMotion.Dwell;
                cues[n++] = new LiftCue(arrive, LiftSound.DoorsOpen, s, false);
                cues[n++] = new LiftCue(leave - BellBefore, LiftSound.Bell, s, false);
                cues[n++] = new LiftCue(leave - LiftProfile.DoorTime, LiftSound.DoorsShut, s, false);
            }
        }
        else if (line.Cabin)
        {
            double platform = p.Platform;
            float near = (float)platform;
            cues[n++] = new LiftCue(p.TimeAt(length - platform), LiftSound.DoorsOpen, line.Length - near, false);
            cues[n++] = new LiftCue(p.TimeAt(length + p.Turn + platform) - LiftProfile.DoorTime, LiftSound.DoorsShut, line.Length - near, true);
            cues[n++] = new LiftCue(p.TimeAt(p.Round - p.Turn - platform), LiftSound.DoorsOpen, near, true);
            cues[n++] = new LiftCue(p.TimeAt(platform) - LiftProfile.DoorTime, LiftSound.DoorsShut, near, false);
        }
        return cues;
    }

    /// <summary>
    /// Whether the cable's survey point <paramref name="i"/> is a pylon: swissTLM3D draws the cable from support to support.
    /// </summary>
    private static bool IsPylon(RopewayLine line, int i) =>
        line.Arc[i] > Clear && line.Arc[i] < line.Length - Clear && line.Arc[i] - line.Arc[i - 1] > 1f;

    /// <summary>How many carriers have made a cue by a time of the lift: when it goes up, one just did.</summary>
    public static long Count(RopewayLine line, in LiftCue cue, double time) =>
        (long)Math.Floor((time - cue.T) / line.Profile.Interval);
}
