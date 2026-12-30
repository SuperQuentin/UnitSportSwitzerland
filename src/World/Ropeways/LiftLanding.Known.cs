using System.Collections.Generic;
using System.Linq;
using UnitSport.Terrain.Format;

namespace UnitSport.World.Ropeways;

/// <summary>By the lifts built into the game, so the server, a client and a bot have the same place before anything of it is loaded.</summary>
public static partial class LiftLanding
{
    /// <summary>A travel point is the end of a line on the map, and so is a lift's; two cables drawn side by side are one lift, m.</summary>
    private const double Same = 0.5, Twin = 12;

    /// <summary>The LV95 place for the travel point there and the flat way to look (a unit vector); null where no lift of the data ends.</summary>
    public static (double E, double N, double FaceE, double FaceN)? Of(double e, double n, bool top)
    {
        if (End(KnownLifts.All, e, n, top) is not { } end || LiftLeaves.Line(end.Lift) is not { } line) return null;
        var plan = new LiftStationPlan(line, end.Top);
        var places = Places(plan);
        if (places.Count == 0) return null;
        int which = (end.Top ? end.Lift.Land1 : end.Lift.Land0) ?? 0;
        var (atE, atN, _, faceE, faceN) = plan.InWorld(places[which < places.Count ? which : 0]);
        return (atE, atN, faceE, faceN);
    }

    /// <summary>The lift end a travel point is: the nearest, of two in one place the one on the same side of its lift.</summary>
    public static (RopewayInfo Lift, bool Top)? End(IEnumerable<RopewayInfo> lifts, double e, double n, bool top) =>
        lifts.Where(l => l.Type is "gondola" or "cable_car" or "mixed_lift")
            .SelectMany(l => new[] { (Lift: l, Top: false, Off: double.Hypot(l.E0 - e, l.N0 - n)), (Lift: l, Top: true, Off: double.Hypot(l.E1 - e, l.N1 - n)) })
            .Where(o => o.Off <= Twin).OrderBy(o => o.Off <= Same ? 0 : o.Off).ThenBy(o => o.Top == top ? 0 : 1)
            .Select(o => ((RopewayInfo, bool)?)(o.Lift, o.Top)).FirstOrDefault();
}
