using System;
using System.Collections.Generic;

namespace UnitSport.World.Ropeways;

/// <summary>
/// In which order what the lifts stand on is built, and what becomes of what stands when the lines are read again (#3383):
/// <see cref="LiftWorks"/>'s rules, without the engine.
/// </summary>
public static class LiftBuildQueue
{
    /// <summary>Somebody this near a station that is not there yet waits for the ground under their feet, m.</summary>
    public const double StandsBy = 30;
    /// <summary>Stations this near come before cables and pylons, m.</summary>
    public const double Around = 100;
    private const double Rank = 1e6;

    /// <summary>The place in the queue, the lowest first: stations somebody is at, each eye's nearest one and those round it, then everything by distance.</summary>
    /// <param name="stands">Something stands there already, to be replaced.</param>
    /// <param name="nearest">No station is nearer to one of the eyes.</param>
    /// <param name="away">From the nearest eye, m.</param>
    public static double Key(bool station, bool stands, bool nearest, double away) =>
        (station && !stands && away <= StandsBy ? 0 : station && (nearest || away <= Around) ? Rank : 2 * Rank) + Math.Min(away, Rank / 2);

    /// <summary>Whether a key is of a station somebody is at: it goes first even when enough else is under way.</summary>
    public static bool Urgent(double key) => key < Rank;

    /// <summary>What becomes of a line's works.</summary>
    public enum Fate { Stay, Swap, Go }

    /// <param name="found">The lines round somebody have it.</param>
    /// <param name="loaded">Those lines are read; while they are not, nobody knows whether it is still one of them.</param>
    /// <param name="older">It was built for the lines as they were before they were read again.</param>
    public static Fate Of(bool found, bool loaded, bool older) => found ? older ? Fate.Swap : Fate.Stay : loaded ? Fate.Go : Fate.Stay;

    /// <summary>
    /// For each piece of a line read again, the old one that stands until it is built, or -1. The two stations (0 and 1) are what they
    /// were; a pylon is the one within a metre of its place along the line. An old piece nobody takes has no place in the new line.
    /// </summary>
    public static int[] Kept(IReadOnlyList<float> before, IReadOnlyList<float> now)
    {
        var kept = new int[now.Count];
        var taken = new bool[before.Count];
        for (int i = 0; i < kept.Length; i++)
        {
            int best = i < 2 ? i : -1;
            float off = 1;
            for (int k = 2; i >= 2 && k < before.Count; k++)
                if (!taken[k] && Math.Abs(before[k] - now[i]) is var d && d < off) (best, off) = (k, d);
            if (best >= 0) taken[best] = true;
            kept[i] = best;
        }
        return kept;
    }
}
