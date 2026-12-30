using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Terrain.Format;

namespace UnitSport.World.Ropeways;

/// <summary>
/// Where one who travels to a cable car or a gondola arrives (#1226, #3383): in front of the way in, looking at it. From the lifts built into the
/// game and the station's own plan, so the server, a client and a bot have the same place before anything of it is loaded.
/// </summary>
public static class LiftLanding
{
    /// <summary>So far before the door, or behind the end of the queue, m.</summary>
    public const float Before = 2f;
    /// <summary>A travel point is the end of a line on the map, and so is a lift's; two cables drawn side by side are one lift, m.</summary>
    private const double Same = 0.5, Twin = 12;

    /// <summary>The LV95 place for the travel point there and the flat way to look (a unit vector); null where no lift of the data ends.</summary>
    public static (double E, double N, double FaceE, double FaceN)? Of(double e, double n, bool top) =>
        End(KnownLifts.All, e, n, top) is { } end && LiftLeaves.Line(end.Lift) is { } line ? Of(new LiftStationPlan(line, end.Top)) : null;

    /// <summary>The lift end a travel point is: the nearest, of two in one place the one on the same side of its lift.</summary>
    public static (RopewayInfo Lift, bool Top)? End(IEnumerable<RopewayInfo> lifts, double e, double n, bool top) =>
        lifts.Where(l => l.Type is "gondola" or "cable_car" or "mixed_lift")
            .SelectMany(l => new[] { (Lift: l, Top: false, Off: double.Hypot(l.E0 - e, l.N0 - n)), (Lift: l, Top: true, Off: double.Hypot(l.E1 - e, l.N1 - n)) })
            .Where(o => o.Off <= Twin).OrderBy(o => o.Off <= Same ? 0 : o.Off).ThenBy(o => o.Top == top ? 0 : 1)
            .Select(o => ((RopewayInfo, bool)?)(o.Lift, o.Top)).FirstOrDefault();

    /// <summary>The same at a station: before its hall's first door, or behind its queue; beside the queue's end where a neighbour's hall stands behind it.</summary>
    public static (double E, double N, double FaceE, double FaceN)? Of(LiftStationPlan plan)
    {
        (double, double, double, double) World(in LiftSpot s) => plan.InWorld(s) is var w ? (w.E, w.N, w.DirE, w.DirN) : default;
        if (plan.Hall is { Doors.Count: > 0 } hall)
        {
            var sill = hall.Doors[0].Sill;
            return World(sill.Moved(sill.FaceRight * Before, sill.FaceUp * Before) with { FaceRight = -sill.FaceRight, FaceUp = -sill.FaceUp });
        }
        if (plan.Queue is not { } queue) return null;
        var behind = queue.Back(queue.Length + Before);
        var (e, n, _, _, _) = plan.InWorld(behind);
        var halls = Halls(e, n).ToList();
        bool Free(LiftSpot s) => plan.InWorld(s) is var w && !halls.Exists(h => h.FromWorld(w.E, w.N) is var p && h.Hall!.Area.Contains(p.Right, p.Up, 0.5f));
        float beside = queue.Width / 2 + 1;
        return World(new[] { behind, queue.Back(queue.Length, beside), queue.Back(queue.Length, -beside), queue.Back(queue.Length - 2, beside), queue.Back(queue.Length - 2, -beside) }
            .Where(Free).DefaultIfEmpty(behind).First());
    }

    /// <summary>The stations with a hall round a place.</summary>
    private static IEnumerable<LiftStationPlan> Halls(double e, double n)
    {
        const double reach = 60;
        foreach (var l in KnownLifts.All)
            foreach (bool top in new[] { false, true })
                if ((top ? l.Hall1 : l.Hall0) != null && double.Hypot((top ? l.E1 : l.E0) - e, (top ? l.N1 : l.N0) - n) < reach && LiftLeaves.Line(l) is { } line
                    && new LiftStationPlan(line, top) is { Hall: not null } plan) yield return plan;
    }
}
