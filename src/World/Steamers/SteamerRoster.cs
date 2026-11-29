using UnitSport.Terrain.Format;

namespace UnitSport.World.Steamers;

/// <summary>
/// Which runs a boat line's steamers make and when (#379). Pure, on the timetable's clock (the simulation clock's seconds,
/// as the buses, #2064): a steamer works the line's trips of one period in turn (a shuttle: out, back, out...), every
/// period; with more steamers than the timetable needs (<see cref="VesselsNeeded"/>), each runs the same round shifted by a
/// share of the period. The service day (<see cref="TransitLine.ServiceFromS"/>) is on the sky's clock and only says whether
/// a steamer may leave its terminus.
/// </summary>
public static class SteamerRoster
{
    /// <summary>The shortest stay at a landing (s) when late; and the least turnaround at a terminus the roster allows.</summary>
    public const double MinDwell = 30;

    /// <summary>The trips one steamer works in a period, in order of their starts.</summary>
    public static List<TransitTrip> Round(TransitLine line) => line.Trips.OrderBy(t => t.StartS).ThenBy(t => t.Pattern).ToList();

    /// <summary>
    /// How many steamers the timetable needs: one if a single boat can work every trip of a period in turn (each starting where
    /// the last one ended, after it arrives) and be back for the next period's first; else one a trip.
    /// </summary>
    public static int VesselsNeeded(TransitLine line)
    {
        var round = Round(line);
        if (round.Count == 0) return 0;
        for (int i = 0; i < round.Count; i++)
        {
            var a = round[i];
            var b = round[(i + 1) % round.Count];
            double end = a.StartS + a.ArriveS[^1] + MinDwell;
            double next = b.StartS + (i + 1 == round.Count ? line.PeriodS : 0);
            if (end > next) return round.Count;
            // the next trip must leave from where this one ends
            var last = line.Patterns[a.Pattern].Stops[^1];
            var first = line.Patterns[b.Pattern].Stops[0];
            if (last.Id != first.Id) return round.Count;
        }
        return 1;
    }

    /// <summary>A run of a trip: which trip of the round, and its start on the timetable's clock (s).</summary>
    public readonly record struct Run(int Trip, double Start)
    {
        public double DepartAt(TransitTrip t, int stop) => Start + t.DepartS[stop];
        public double ArriveAt(TransitTrip t, int stop) => Start + t.ArriveS[stop];
    }

    /// <summary>
    /// The run a steamer is on at <paramref name="now"/>, or the next it will make when between runs: the steamer
    /// <paramref name="vessel"/> of <paramref name="vessels"/>, each shifted by its share of the period. With one steamer
    /// per trip (<paramref name="perTrip"/>), steamer k works trip k only.
    /// </summary>
    public static Run At(TransitLine line, IReadOnlyList<TransitTrip> round, int vessel, int vessels, bool perTrip, double now)
    {
        double p = line.PeriodS;
        double shift = perTrip ? 0 : p * vessel / Math.Max(1, vessels);
        Run best = default;
        double bestKey = double.MaxValue;
        for (int i = 0; i < round.Count; i++)
        {
            if (perTrip && i != vessel % round.Count) continue;
            var t = round[i];
            double start0 = t.StartS + shift;
            double k = Math.Floor((now - start0) / p);
            foreach (double kk in (ReadOnlySpan<double>)[k, k + 1])
            {
                double start = start0 + kk * p;
                double end = start + t.ArriveS[^1];
                // under way now: that run; else the next to start
                double key = now >= start && now <= end ? -1 : start >= now ? start - now : double.MaxValue;
                if (key < bestKey) (bestKey, best) = (key, new Run(i, start));
            }
        }
        return best;
    }

    /// <summary>Whether the sky's <paramref name="secondsOfDay"/> lies in the line's service day (any hour without one).</summary>
    public static bool InService(TransitLine line, double secondsOfDay)
    {
        if (line.ServiceFromS == 0 && line.ServiceToS == 0) return true;
        double s = secondsOfDay;
        if (line.ServiceToS > 86400 && s < line.ServiceToS - 86400) s += 86400;
        return s >= line.ServiceFromS && s <= line.ServiceToS;
    }
}
