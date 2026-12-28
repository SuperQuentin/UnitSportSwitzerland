using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Airports.Traffic;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>Outings put into the time a runway is lent for (#3006).</summary>
public static class RunwayWindow
{
    /// <summary>Kept at either end of it, s; and after the word until somebody leaves.</summary>
    private const double Spare = 10, Turnout = 20;

    /// <summary>
    /// The outings, planned from nought, at the moment when the first of them comes onto the runway as it is lent, and later while they would meet somebody;
    /// null: they cannot be off it in time, or drive over another runway, which is nobody's to drive on.
    /// </summary>
    public static List<ServiceRun>? Put(IReadOnlyList<ServiceRun> runs, RunwayWork w, string runway, ServiceRoads roads, IReadOnlyList<ServiceRun> others, out string why)
    {
        why = "";
        double on = double.PositiveInfinity, off = 0;
        foreach (var r in runs)
            foreach (var (id, from, to) in r.OnRunways(roads))
            {
                if (id != runway) { why = $"over runway {id}"; return null; }
                (on, off) = (Math.Min(on, from), Math.Max(off, to));
            }
        if (double.IsInfinity(on)) { why = "it never gets there"; return null; }
        var plan = new ServicePlan();
        plan.Runs.AddRange(others);
        double first = Math.Max(w.Said + Turnout - runs.Min(r => r.Begins), w.From + Spare - on), last = w.Until - Spare - off;
        if (first > last) { why = FormattableString.Invariant($"{on:0} s to the runway and {off - on:0} s on it"); return null; }
        for (double by = first; by <= last; by += 10)
        {
            var at = runs.Select(r => r.Later(by)).ToList();
            if (at.All(plan.Fits)) return at;
        }
        why = "somebody else is in the way";
        return null;
    }
}
