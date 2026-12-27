using Godot;

namespace UnitSport.World;

/// <summary>
/// Lanes along a transition with no junction ahead (#2451): a motorway's added lane at an exit or an entrance (2 + 1 lanes into 3,
/// 3 into 2 + 1), a lane dropping where two roads of different lane counts meet. A car keeps to one of the transition's own
/// lanes; where the transition's pieces end at a fork, the lanes there are shared out among the branches by side (the rightmost
/// branch takes the rightmost lanes, as many as it has), and a car moves over, one lane at a time and into a gap, to a lane of the
/// branch it takes; a lane that closes before the run ends is no one's, so its cars merge out of it. A car coming onto the
/// transition where two roads merge starts in the lanes its road brings (the ramp's at the right).
/// </summary>
public partial class Traffic
{
    /// <summary>How far ahead a car plans its way to find the lane its branch takes, m.</summary>
    private const float BranchLook = 400f;
    /// <summary>A car moves to its branch's lane only this close to where the lanes are shared out, m (an entrance's 225 m lane and taper).</summary>
    private const float BranchFrom = 320f;
    /// <summary>A merge or branch change spaced at least this far after the car's last lane change, m.</summary>
    private const float BranchSpacing = 30f;

    /// <summary>Lane changes made on a transition's own lanes for a branch ahead or a closing lane (#2451).</summary>
    public int BranchSteps { get; private set; }
    /// <summary>Cars put on the lanes their road brings where two roads merge onto a transition (#2451).</summary>
    public int MergeEntries { get; private set; }


    private static bool PathAhead(Vehicle car)
    {
        var legs = car.Route.Legs;
        for (int i = car.Route.Leg + 1; i < legs.Count; i++)
        {
            var (e, _) = legs[i];
            if (e.Path is not null) return true;
            if (e.Transition is null) break;
        }
        return false;
    }

    private void OwnLane(Vehicle car, LaneEdge edge, bool forward, bool count)
    {
        float arc = car.Route.Arc;
        var here = edge.CarLanesAt(forward, arc, 0.01f);
        if (here.Count == 0) { car.Strip = -1; return; }
        float at = Keep(car, edge, forward) + car.Lane;
        if (here.FindIndex(x => x.Id == car.Strip) < 0)
        {
            var mine = MergeLanes(car, edge, forward, here);
            car.Strip = Nearest(mine ?? edge.CarLanesAt(forward, arc), at) ?? Nearest(here, at) ?? -1;
            if (mine is not null && count) MergeEntries++;
        }
        if (car.Strip < 0) return;
        var allowed = BranchLanes(car, out float toEnd);
        if (allowed is null || allowed.Count == 0) return;
        StepToward(car, edge, forward, allowed, Mathf.Min(toEnd, ClosesIn(car)), count);
    }

    /// <summary>How far ahead the car's lane closes along its run of transition pieces, m (the run's end where it stays open).</summary>
    private static float ClosesIn(Vehicle car)
    {
        var legs = car.Route.Legs;
        float run = 0f;
        for (int k = car.Route.Leg; k < legs.Count; k++)
        {
            var (e, f) = legs[k];
            if (e.Transition is null || e.Path is not null || e.Connector) break;
            float arc = k == car.Route.Leg ? car.Route.Arc : f ? 0f : e.Length;
            float left = f ? e.Length - arc : arc;
            float open = e.OpenAhead(f, arc, car.Strip);
            if (open < left - 0.01f) return run + open;
            run += left;
        }
        return float.MaxValue;
    }

    /// <summary>
    /// Moves the car one lane toward the nearest of <paramref name="allowed"/> (lanes of its transition piece) once it is within
    /// <see cref="BranchFrom"/> of where it must be in one (<paramref name="toEnd"/>), its last change <see cref="BranchSpacing"/>
    /// behind, the lane open here and clear beside it.
    /// </summary>
    private void StepToward(Vehicle car, LaneEdge edge, bool forward, List<int> allowed, float toEnd, bool count)
    {
        if (allowed.Contains(car.Strip) || toEnd > BranchFrom || car.SinceStep < BranchSpacing) return;
        float arc = car.Route.Arc;
        float at = Keep(car, edge, forward) + car.Lane;
        var open = edge.CarLanesAt(forward, arc);
        int mineAt = open.FindIndex(x => x.Id == car.Strip);
        if (mineAt < 0) mineAt = Nearest(open, at) is { } n ? open.FindIndex(x => x.Id == n) : -1;
        if (mineAt < 0) return;
        int best = -1;
        for (int i = 0; i < open.Count; i++)
            if (allowed.Contains(open[i].Id) && (best < 0 || Mathf.Abs(i - mineAt) < Mathf.Abs(best - mineAt))) best = i;
        if (best < 0 || best == mineAt) return;
        int step = mineAt + Mathf.Sign(best - mineAt);
        var dir = car.Route.At(0).Dir;
        var rightOf = new Vector3(-dir.Z, 0f, dir.X).Normalized();
        if (!LaneClear(car, dir, rightOf, open[step].Centre - at)) return;
        car.Strip = open[step].Id;
        if (count) BranchSteps++;
    }

    private static int? Nearest(List<(int Id, float Centre)> lanes, float at)
    {
        int? best = null;
        float bestD = float.MaxValue;
        foreach (var (id, centre) in lanes)
            if (Mathf.Abs(centre - at) < bestD) (best, bestD) = (id, Mathf.Abs(centre - at));
        return best;
    }

    /// <summary>
    /// The lanes a car may be in where its run of transition pieces ends (<paramref name="toEnd"/> m ahead): those its branch takes
    /// at a fork there, else every lane still open there; null where its way is not planned that far.
    /// </summary>
    private List<int>? BranchLanes(Vehicle car, out float toEnd)
    {
        var legs = car.Route.Legs;
        int last = car.Route.Leg;
        toEnd = car.Route.Edge.Length - car.Route.Arc;
        while (last + 1 < legs.Count && legs[last + 1].Edge is { Transition: not null, Path: null, Connector: false } e)
        {
            toEnd += e.Length;
            last++;
        }
        var (end, endForward) = legs[last];
        var lanes = end.CarLanesAt(endForward, end.Length);
        if (lanes.Count == 0) return null;
        var ids = lanes.Select(x => x.Id).ToList();
        if (last + 1 >= legs.Count) return ids;
        long key = endForward ? end.KeyEnd : end.KeyStart;
        var options = _roads!.Leaving(key).Where(o => o.Edge != end).ToList();
        int mine = options.FindIndex(o => o.Edge == legs[last + 1].Edge && o.Forward == legs[last + 1].Forward);
        if (options.Count < 2 || mine < 0) return ids;
        var (p, t) = end.Sample(endForward ? end.Length : 0f);
        if (!endForward) t = -t;
        var right = new Vector3(-t.Z, 0f, t.X).Normalized();
        var order = Enumerable.Range(0, options.Count).OrderByDescending(i => Side(options[i], p, right, ahead: true)).ToList();
        return Share(ids, order.Select(i => LanesOf(options[i])).ToList(), order.IndexOf(mine));
    }

    /// <summary>
    /// The lanes a car coming onto <paramref name="edge"/> where two or more roads merge at its start takes: its road's share of the
    /// lanes there by side (<paramref name="here"/>, rightmost first); null where it came along the only road in.
    /// </summary>
    private List<(int Id, float Centre)>? MergeLanes(Vehicle car, LaneEdge edge, bool forward, List<(int Id, float Centre)> here)
    {
        if (car.Route.Leg < 1 || car.Route.Arc > 30f) return null;
        var came = car.Route.Legs[car.Route.Leg - 1];
        long key = forward ? edge.KeyStart : edge.KeyEnd;
        var options = _roads!.Entering(key).Where(o => o.Edge != edge).ToList();
        int mine = options.FindIndex(o => o.Edge == came.Edge && o.Forward == came.Forward);
        if (options.Count < 2 || mine < 0) return null;
        var (p, t) = edge.Sample(forward ? 0f : edge.Length);
        if (!forward) t = -t;
        var right = new Vector3(-t.Z, 0f, t.X).Normalized();
        var order = Enumerable.Range(0, options.Count).OrderByDescending(i => Side(options[i], p, right, ahead: false)).ToList();
        var ids = Share(here.Select(x => x.Id).ToList(), order.Select(i => LanesOf(options[i])).ToList(), order.IndexOf(mine));
        return here.Where(x => ids.Contains(x.Id)).ToList();
    }

    /// <summary>How far right of <paramref name="p"/> a road leaving (or arriving at) it lies 15 m along it.</summary>
    private static float Side((LaneEdge Edge, bool Forward) o, Vector3 p, Vector3 right, bool ahead)
    {
        float d = Mathf.Min(15f, o.Edge.Length);
        bool fromStart = o.Forward == ahead;   // leaving in drawing order, or arriving against it: measured from its start
        var q = o.Edge.Sample(fromStart ? d : o.Edge.Length - d).Pos;
        return (q - p).Dot(right);
    }

    /// <summary>The car lanes a road has, through a junction's link to the road beyond it.</summary>
    private int LanesOf((LaneEdge Edge, bool Forward) o)
    {
        if (!o.Edge.Connector) return Mathf.Max(1, o.Edge.OneWay != 0 ? o.Edge.OneWayLanes : o.Forward ? o.Edge.LanesFwd : o.Edge.LanesBwd);
        long key = o.Forward ? o.Edge.KeyEnd : o.Edge.KeyStart;
        foreach (var n in _roads!.Leaving(key))
            if (n.Edge != o.Edge && !n.Edge.Connector) return LanesOf(n);
        return 1;
    }

    /// <summary>
    /// <paramref name="lanes"/> (rightmost first) shared out among roads ordered rightmost first, each taking as many as it has from the
    /// right, the leftmost the rest; road <paramref name="mine"/>'s share (at least one lane).
    /// </summary>
    internal static List<int> Share(List<int> lanes, List<int> counts, int mine)
    {
        int from = 0;
        for (int r = 0; r < mine; r++) from += counts[r];
        from = Math.Min(from, lanes.Count - 1);
        int take = mine == counts.Count - 1 ? lanes.Count - from : Math.Max(1, Math.Min(counts[mine], lanes.Count - from));
        return lanes.GetRange(from, Math.Max(1, take));
    }
}
