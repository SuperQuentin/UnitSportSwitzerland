using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Terrain.Format;

namespace UnitSport.World.Ropeways;

/// <summary>By the lifts built into the game, so the server, a client and a bot have the same place before anything of it is loaded.</summary>
public static partial class LiftLanding
{
    /// <summary>A travel point is the end of a line on the map, and so is a lift's; two cables drawn side by side are one lift, m.</summary>
    private const double Same = 0.5, Twin = 12;

    /// <summary>
    /// A travel point's places in LV95: where one lands, the flat way to look from there (a unit vector), and its sign, which looks at whoever lands.
    /// </summary>
    public sealed record Stop(double E, double N, double FaceE, double FaceN, double SignE, double SignN)
    {
        /// <summary>The flat way from where one lands to the sign: it is read along it.</summary>
        public (double E, double N) SignWay => double.Hypot(SignE - E, SignN - N) is var d and > 0.1 ? ((SignE - E) / d, (SignN - N) / d) : (FaceE, FaceN);
    }

    private static readonly ConcurrentDictionary<(double, double, bool), Stop?> Known = new();

    /// <summary>The places for the travel point there; null where no lift of the data ends. Found once each. Any thread.</summary>
    public static Stop? Of(double e, double n, bool top) => Known.GetOrAdd((e, n, top), static k => Find(k.Item1, k.Item2, k.Item3));

    private static Stop? Find(double e, double n, bool top)
    {
        if (End(KnownLifts.All, e, n, top) is not { } end || LiftLeaves.Line(end.Lift) is not { } line) return null;
        var plan = new LiftStationPlan(line, end.Top);
        var places = Places(plan);
        if (places.Count == 0) return null;
        int which = (end.Top ? end.Lift.Land1 : end.Lift.Land0) ?? 0;
        var place = places[which < places.Count ? which : 0];
        var (atE, atN, _, faceE, faceN) = plan.InWorld(place);
        var signs = Signs(place);
        int sign = (end.Top ? end.Lift.Sign1 : end.Lift.Sign0) ?? 0;
        var post = signs[sign < signs.Count ? sign : 0];
        // a second cable drawn beside the first is a travel point of its own at the same lift: its sign a step behind the other's
        if (double.Hypot((end.Top ? end.Lift.E1 : end.Lift.E0) - e, (end.Top ? end.Lift.N1 : end.Lift.N0) - n) > Same) post = post.Moved(post.FaceRight * 1.4f, post.FaceUp * 1.4f);
        var (signE, signN, _, _, _) = plan.InWorld(post);
        return new Stop(atE, atN, faceE, faceN, signE, signN);
    }

    /// <summary>The lift end a travel point is: the nearest, of two in one place the one on the same side of its lift.</summary>
    public static (RopewayInfo Lift, bool Top)? End(IEnumerable<RopewayInfo> lifts, double e, double n, bool top) =>
        lifts.Where(l => l.Type is "gondola" or "cable_car" or "mixed_lift")
            .SelectMany(l => new[] { (Lift: l, Top: false, Off: double.Hypot(l.E0 - e, l.N0 - n)), (Lift: l, Top: true, Off: double.Hypot(l.E1 - e, l.N1 - n)) })
            .Where(o => o.Off <= Twin).OrderBy(o => o.Off <= Same ? 0 : o.Off).ThenBy(o => o.Top == top ? 0 : 1)
            .Select(o => ((RopewayInfo, bool)?)(o.Lift, o.Top)).FirstOrDefault();
}
