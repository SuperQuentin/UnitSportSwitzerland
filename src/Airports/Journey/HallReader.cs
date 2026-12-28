using Godot;
using UnitSport.Airports.Info;
using UnitSport.Airports.Terminal;

namespace UnitSport.Airports.Journey;

/// <summary>
/// Somebody in a terminal who has only its signs, from wherever they stand (#3025): <see cref="WayReader"/> starts at a street door or a gate,
/// a traveller also in front of a desk with their back to every sign. Who sees none that names their place looks round, and walks up to the nearest that does.
/// </summary>
public static class HallReader
{
    /// <summary>The way walked, points of the plan; the signs read, in order; the minutes the first one gave; where they were lost, else empty.</summary>
    public sealed record Trip(List<(int Level, Vector2 At)> Way, List<int> Signs, int? Minutes, bool ToFurthest, bool LookedRound, string Why)
    {
        public bool Found => Why.Length == 0;
    }

    /// <summary>How far somebody walks to a sign they only see from behind or from the side, metres on foot.</summary>
    private const float Round = 45;

    public static Trip Find(WayPlan ways, int level, Vector2 at, int target)
    {
        var way = new List<(int Level, Vector2 At)> { (level, at) };
        var trip = WayReader.Find(ways, level, at, target);
        bool looked = false;
        string first = trip.Why;
        if (!trip.Found)
        {
            // every sign on this floor that names it, the nearest on foot first, read from before it
            var field = ways.Walk.From(level, at);
            foreach (var s in ways.Signs.Where(s => s.Level == level && s.Says(target)).Select(s => (Sign: s, Before: Before(ways, s)))
                         .Where(s => s.Before is { } b && field.To(level, b) <= Round).OrderBy(s => field.To(level, s.Before!.Value)))
            {
                var next = WayReader.Find(ways, level, s.Before!.Value, target);
                if (!next.Found) continue;
                way.AddRange(field.Path(level, s.Before.Value));
                (trip, looked, level, at) = (next, true, level, s.Before.Value);
                break;
            }
        }
        if (!trip.Found) return new(way, trip.Signs, null, false, looked, first);
        int? minutes = null;
        bool furthest = false;
        foreach (int id in trip.Signs)
        {
            var s = ways.Signs[id];
            if (minutes == null) (minutes, furthest) = MinutesOf(ways, s, target);
            if (!Go(level, s.At)) return new(way, trip.Signs, minutes, furthest, looked, $"no way on foot from {at} to sign {id} at {s.At} on level {level}");
            if (s.Link < 0) continue;
            var l = ways.Plan.Links[s.Link];
            // (over the stairs by the walk itself, which knows where to get on)
            var (to, end) = s.Up ? (l.UpperLevel, l.Upper) : (l.LowerLevel, l.Lower);
            if (!Go(to, end)) return new(way, trip.Signs, minutes, furthest, looked, $"no way on foot over the stairs of sign {id}");
        }
        var here = (Level: level, At: at);
        var last = ways.Walk.From(here.Level, here.At);
        var mark = ways.Targets[target].Marks.Where(m => m.Level == here.Level).MinBy(m => last.To(m.Level, m.At));
        return Go(mark.Level, mark.At) ? new(way, trip.Signs, minutes, furthest, looked, "") : new(way, trip.Signs, minutes, furthest, looked, $"no way on foot from {at} to the place itself at {mark.At}");

        bool Go(int toLevel, Vector2 to)
        {
            var path = ways.Walk.From(level, at).Path(toLevel, to);
            if (path.Count == 0) return level == toLevel && at.DistanceTo(to) < 1;
            way.AddRange(path);
            (level, at) = way[^1];
            return true;
        }
    }

    /// <summary>A place some metres before a sign's face, null where nobody can stand there.</summary>
    private static Vector2? Before(WayPlan ways, WaySign s)
    {
        for (float d = 5; d >= 1.5f; d -= 0.5f)
            if (s.At + s.Faces * d is var p && ways.Walk.Open(s.Level, p) && ways.Walk.Sees(s.Level, p, s.At)) return p;
        return null;
    }

    /// <summary>The minutes a sign gives for a place, in the row that points its way, and whether that row names others too.</summary>
    private static (int?, bool) MinutesOf(WayPlan ways, WaySign s, int target)
    {
        var kind = ways.Targets[target].Kind;
        return s.Rows.Find(r => r.Kind == kind && r.Arrow == s.Names[target]) is { } row
            ? (row.Minutes, s.Names.Count(n => n.Value == row.Arrow && ways.Targets[n.Key].Kind == kind) > 1) : (null, false);
    }

    public static double Metres(TerminalPlan plan, IReadOnlyList<(int Level, Vector2 At)> way)
    {
        double sum = 0;
        for (int i = 1; i < way.Count; i++)
        {
            float up = plan.Levels[way[i].Level].Y - plan.Levels[way[i - 1].Level].Y;
            sum += Math.Sqrt(way[i].At.DistanceSquaredTo(way[i - 1].At) + up * up);
        }
        return sum;
    }
}
