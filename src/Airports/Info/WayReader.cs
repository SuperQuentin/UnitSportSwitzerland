using Godot;
using UnitSport.Airports.Terminal;

namespace UnitSport.Airports.Info;

/// <summary>
/// Somebody who does not know the terminal and has only its signs (#2608): sees what looks their way within reading
/// distance, on the side the last arrow sent them to, walks there, reads the next arrow. The check that the signs lead.
/// </summary>
public static class WayReader
{
    /// <summary>Cosines: how far off straight on a sign is still read, and how far off an arrow people look.</summary>
    public const float Aside = 0.35f, Cone = 0.5f;

    /// <summary>Whether a side is read from a point. A staircase or a door is known for what it is from close by, even from beside it.</summary>
    public static bool Faces(Vector2 sign, Vector2 faces, Vector2 at, bool thing) => WayPlan.Dir(at - sign).Dot(faces) >= (thing && at.DistanceTo(sign) < 8 ? -0.2f : Aside);

    /// <summary>The next sign that names a target: the nearest in sight, none of those already read.</summary>
    public static WaySign? Next(WayPlan plan, WaySign? from, int level, Vector2 at, int target, HashSet<int>? read)
    {
        WaySign? best = null;
        float bestD = WayPlan.Read;
        WayArrow? arrow = from != null && from.Link < 0 ? from.Names[target] : null;
        foreach (var s in plan.Signs)
        {
            if (s.Level != level || s == from || !s.Says(target) || (read?.Contains(s.Id) ?? false)) continue;
            float d = s.At.DistanceTo(at), under = s.Link >= 0 ? 2.5f : 1;
            if (d >= bestD || d > under && !Faces(s.At, s.Faces, at, s.Link >= 0)) continue;
            if (d > under && !WayPlan.InCone(arrow == null ? null : from, arrow, at, s.At)) continue;
            // (right at the stairs, round the edge of the door one was just sent through, is as good as seen)
            if (!plan.Walk.Sees(level, at, s.At) && !plan.ThroughGlass(level, at, s) && !(s.Link >= 0 && d <= under && plan.Walk.Between(level, at, s.At, 8) <= Beside)) continue;
            (best, bestD) = (s, d);
        }
        return best;
    }

    /// <summary>The most steps to a sign over stairs that is beside one, out of sight, metres.</summary>
    private const float Beside = 4;

    /// <summary>One walk: whether the place was found, the metres walked, the signs read in order, and where it ended or was lost.</summary>
    public sealed record Trip(bool Found, float Metres, List<int> Signs, string Why, int EndLevel, Vector2 End);

    public static Trip Find(WayPlan plan, int level, Vector2 at, int target)
    {
        var t = plan.Targets[target];
        var read = new HashSet<int>();
        var list = new List<int>();
        WaySign? last = null;
        float metres = 0;
        for (int step = 0; step < 200; step++)
        {
            WayArrow? arrow = last?.Names[target];
            if (plan.SeesMark(last, arrow, level, at, t))
            {
                float to = t.Marks.Where(m => m.Level == level).Min(m => plan.Walk.Between(level, at, m.At, 3 * WayPlan.Read));
                return new Trip(float.IsFinite(to), metres + to, list, float.IsFinite(to) ? "" : $"sees it from {at} but cannot walk there", level, at);
            }
            if (Next(plan, last, level, at, target, read) is not { } s) return new Trip(false, metres, list, $"lost at {at} on level {level} after sign {last?.Id ?? -1} ({arrow})", level, at);
            float d = plan.Walk.Between(level, at, s.At, 3 * WayPlan.Read);
            if (!float.IsFinite(d)) return new Trip(false, metres, list, $"cannot walk from {at} to sign {s.Id} at {s.At} on level {level}", level, at);
            metres += d;
            read.Add(s.Id);
            list.Add(s.Id);
            if (s.Link >= 0)
            {
                var l = plan.Plan.Links[s.Link];
                (level, at) = s.Up ? (l.UpperLevel, l.Upper) : (l.LowerLevel, l.Lower);
                metres += l.Run;
                last = null;
            }
            else (at, last) = (s.At, s);
        }
        return new Trip(false, metres, list, "walks in circles", level, at);
    }
}
