namespace UnitSport.Tools.RoadGen.Network;

using UnitSport.Terrain.Format;

/// <summary>
/// Bus lanes on a road's pieces (#1107), after the OSM row put them on its sides (<c>OsmOverlayReader.Apply</c>). OSM's lane
/// counts include the bus lanes (<c>lanes=3</c> with <c>lanes:psv:forward=1</c>: two car lanes and a bus lane), so where the line
/// has OSM lane data a direction's car lanes are the rest, at least one; without it the line was widened by a lane per bus lane
/// (<see cref="CrossSectionPlanner"/>). A bus lane that would leave a car lane under <see cref="BikePlanner.MinCarLane"/> is dropped,
/// and counted: the paint and the traffic share one layout, so a squeezed lane would put cars on the yellow line.
/// </summary>
public static class BusLanePlanner
{
    private static int _pieces, _dropped, _busOnly;

    /// <summary>Pieces given a bus lane, bus lanes dropped for room, pieces of a road for buses only, since the last <see cref="Report"/>.</summary>
    public static (int Pieces, int Dropped, int BusOnly) Counts => (_pieces, _dropped, _busOnly);

    /// <summary>The pieces' bus lanes fitted to <paramref name="line"/>'s lanes and width.</summary>
    public static RoadAttributes Fit(RoadAttributes a, CrossSectionPlanner.Line line)
    {
        if (a.Has(RoadAttrFlags.BusOnly)) Interlocked.Increment(ref _busOnly);
        if (!a.Left.HasBusLane && !a.Right.HasBusLane) return a;
        int fwd = a.LanesForward, bwd = a.LanesBackward;
        if (line.OsmLanes)
            foreach (var side in (ReadOnlySpan<RoadSide>)[a.Left, a.Right])
            {
                if (!side.HasBusLane) continue;
                if (side.BusTravel > 0 && fwd > 1) fwd--;
                else if (side.BusTravel < 0 && bwd > 1) bwd--;
            }
        int cars = a.OneWay != 0 ? Math.Max(1, Math.Max(fwd, bwd)) : Math.Max(1, fwd) + Math.Max(1, bwd);
        float room = (line.Width - a.Left.EdgeLanes - a.Right.EdgeLanes) / cars;
        if (room < BikePlanner.MinCarLane)
        {
            Interlocked.Add(ref _dropped, (a.Left.HasBusLane ? 1 : 0) + (a.Right.HasBusLane ? 1 : 0));
            return a with { Left = a.Left with { BusDm = 0, BusTravel = 0 }, Right = a.Right with { BusDm = 0, BusTravel = 0 } };
        }
        Interlocked.Increment(ref _pieces);
        return a with { LanesForward = (byte)fwd, LanesBackward = (byte)bwd };
    }

    /// <summary>The bus lane line of the rewrite's report, the counts then set back to zero.</summary>
    public static string Report()
    {
        var (pieces, dropped, only) = (Interlocked.Exchange(ref _pieces, 0), Interlocked.Exchange(ref _dropped, 0), Interlocked.Exchange(ref _busOnly, 0));
        return $"    bus lanes (#1107): {pieces:N0} pieces with a bus lane, {dropped:N0} bus lanes dropped (no room for the car lanes), {only:N0} pieces of a road for buses only";
    }
}
