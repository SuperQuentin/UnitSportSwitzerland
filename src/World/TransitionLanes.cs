using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// Which of a transition's lanes a car rides and where its centre lies (#818 phase 5, #2451, #3004): the choices
/// <see cref="LaneEdge"/> makes for the traffic, on the stored <see cref="RoadTransition"/> alone. Offsets are metres right of a
/// driver travelling <c>forward</c> (along the piece's drawing) or against it. Plain C#: unit-tested.
/// </summary>
public static class TransitionLanes
{
    /// <summary>A transition's lane narrower than this is not open (a pocket's taper): no car is placed in it, m.</summary>
    public const float OpenLane = 1.5f;

    /// <summary>An opening lane is a car's own from this width on; narrower, the car is between it and the lane it branches from, m.</summary>
    public const float OwnLane = 2.5f;

    /// <summary>The station at a car's travel end (<paramref name="atTravelEnd"/>) or start, travelling <paramref name="forward"/>.</summary>
    public static double StationAtEnd(RoadTransition tr, bool forward, bool atTravelEnd) => forward == atTravelEnd ? tr.Stations[^1] : 0;

    /// <summary>
    /// The id of the car lane of a car travelling <paramref name="forward"/> whose centre lies nearest <paramref name="driverRight"/>
    /// at station <paramref name="s"/>; -1 for none. A bus (<paramref name="bus"/>, #1107) takes the bus lanes too.
    /// </summary>
    public static int StripAt(RoadTransition tr, bool forward, double s, float driverRight, bool bus = false)
    {
        float drawing = forward ? driverRight : -driverRight;
        int best = -1;
        float bestD = float.MaxValue;
        for (int k = 0; k < tr.Strips.Count; k++)
        {
            var x = tr.Strips[k];
            if (!(x.Kind == StripKind.CarLane || bus && x.Kind == StripKind.BusLane) || x.Travel != (forward ? 1 : -1) || tr.WidthAt(k, s) < OpenLane) continue;
            var (from, to) = tr.SpanAt(k, s);
            float d = MathF.Abs((from + to) * 0.5f - drawing);
            if (d < bestD) (best, bestD) = (x.Id, d);
        }
        return best;
    }

    /// <summary>
    /// Where lane <paramref name="id"/>'s centre lies at station <paramref name="s"/> (m right of a driver travelling
    /// <paramref name="forward"/>). A lane opening or closing (a pocket's taper, an exit's lane merging) takes the car from the
    /// nearest open lane of its direction over to its own as it widens: no jump where it opens. Null without the lane.
    /// </summary>
    public static float? LaneAt(RoadTransition tr, bool forward, double s, int id)
    {
        // (plain loops, no closure or LINQ: every car asks this every frame, #221)
        int at = -1;
        for (int k = 0; k < tr.Strips.Count && at < 0; k++) if (tr.Strips[k].Id == id) at = k;
        if (at < 0) return null;
        // (a lane only narrower than at its widest, as a 5 m lane easing to 3.5, is its own all along)
        float widest = 0f;
        foreach (float v in tr.Strips[at].Widths) widest = MathF.Max(widest, v);
        float w = tr.WidthAt(at, s), full = MathF.Min(widest, OwnLane);
        float centre = Centre(tr, at, s);
        if (full > 1e-3f && w < full - 0.01f)
        {
            int parent = -1;
            for (int k = 0; k < tr.Strips.Count; k++)
            {
                var x = tr.Strips[k];
                if (k == at || x.Kind != StripKind.CarLane || x.Travel != tr.Strips[at].Travel || tr.WidthAt(k, s) < OpenLane) continue;
                if (parent < 0 || Math.Abs(k - at) < Math.Abs(parent - at)) parent = k;
            }
            if (parent >= 0) { float p = Centre(tr, parent, s); centre = p + (centre - p) * (w / full); }
            else if (w < 1e-3f) return null;
        }
        return forward ? centre : -centre;
    }

    private static float Centre(RoadTransition tr, int k, double s) { var (from, to) = tr.SpanAt(k, s); return (from + to) * 0.5f; }

    /// <summary>
    /// The lane of the <paramref name="earlier"/> piece that leads into lane <paramref name="strip"/> of the <paramref name="later"/>
    /// one, by where the lane is (#3004): the earlier piece's lane going the same way whose centre at its travel end lies nearest
    /// the later lane's at its travel start; -1 for none. Not by its id: a piece the roads stage writes (an explicit cross-section's)
    /// numbers its strips from its own end, so the same id there can be another lane, even one of the other direction.
    /// </summary>
    public static int CarryBack(RoadTransition later, bool laterForward, RoadTransition earlier, bool earlierForward, int strip, bool bus = false) =>
        LaneAt(later, laterForward, StationAtEnd(later, laterForward, atTravelEnd: false), strip) is { } at
            ? StripAt(earlier, earlierForward, StationAtEnd(earlier, earlierForward, atTravelEnd: true), at, bus)
            : -1;

    /// <summary>A car's pieces in travel order, each with its transition (null for a plain street) and the way it is travelled.</summary>
    public interface IPieces
    {
        (RoadTransition? Transition, bool Forward) this[int k] { get; }
    }

    /// <summary>
    /// Lane <paramref name="strip"/> of the last of a car's <paramref name="count"/> pieces, carried back piece by piece onto the
    /// first (#3004); -1 where a lane or a piece's transition is missing on the way: an id is never kept across a piece that has
    /// none (it would be another piece's numbering). Generic over a struct: no boxing, no allocation per call.
    /// </summary>
    public static int CarryBackAll<T>(in T pieces, int count, int strip, bool bus = false) where T : struct, IPieces
    {
        for (int k = count - 1; k > 0 && strip >= 0; k--)
        {
            var (later, laterForward) = pieces[k];
            var (earlier, earlierForward) = pieces[k - 1];
            if (later is null || earlier is null) return -1;
            strip = CarryBack(later, laterForward, earlier, earlierForward, strip, bus);
        }
        return strip;
    }
}
