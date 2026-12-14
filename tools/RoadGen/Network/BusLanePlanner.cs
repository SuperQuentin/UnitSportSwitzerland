namespace UnitSport.Tools.RoadGen.Network;

using UnitSport.Terrain.Format;

/// <summary>
/// Bus lanes on a road's pieces (#1107), after the OSM row put them on its sides (<c>OsmOverlayReader.Apply</c>). OSM's lane
/// counts include the bus lanes (<c>lanes=3</c> with <c>lanes:psv:forward=1</c>: two car lanes and a bus lane), so where the line
/// has OSM lane data a direction's car lanes are the rest, at least one; without it the line was widened by a lane per bus lane
/// (<see cref="CrossSectionPlanner"/>). A bus lane narrows to <see cref="MinBusLane"/> for its car lanes to keep <see cref="MinCarLaneBesideBus"/>; one that cannot is dropped,
/// and counted: the paint and the traffic share one layout, so a squeezed lane would put cars on the yellow line.
/// </summary>
public static class BusLanePlanner
{
    /// <summary>
    /// A bus lane is this narrow at least, a car lane beside one this (m): town lanes (VSS SN 640 201's 2.75 m for a bus, the
    /// cars' 2.50 m in a 50 zone; the norm itself was not reachable, the values are the ones Geneva's and Lausanne's widths
    /// need: at 3.0 / 2.75 the Geneva copy dropped 116 of 260 bus lanes, most on 8-10 m streets of three lanes).
    /// </summary>
    public const float MinBusLane = 2.75f, MinCarLaneBesideBus = 2.50f;

    /// <summary>The width the overlay gives a bus lane (dm): narrowed here to fit.</summary>
    private const byte OsmBusDm = 30;

    private static int _pieces, _dropped, _busOnly, _droppedDivided;
    private static readonly System.Collections.Concurrent.ConcurrentQueue<string> _droppedAt = new();

    /// <summary>Pieces given a bus lane, bus lanes dropped for room, pieces of a road for buses only, since the last <see cref="Report"/>.</summary>
    public static (int Pieces, int Dropped, int BusOnly) Counts => (_pieces, _dropped, _busOnly);

    /// <summary>
    /// The pieces' bus lanes fitted to <paramref name="line"/>'s lanes and width. Counted for the report only with
    /// <paramref name="count"/>: once per piece written (the rewrite asks for a line's attributes many times over: its junctions'
    /// arms, wishes, priorities).
    /// </summary>
    public static RoadAttributes Fit(RoadAttributes a, CrossSectionPlanner.Line line, bool count = false)
    {
        if (count && a.Has(RoadAttrFlags.BusOnly)) Interlocked.Increment(ref _busOnly);
        if (!a.Left.HasBusLane && !a.Right.HasBusLane) return a;
        int fwd = a.LanesForward, bwd = a.LanesBackward;
        if (line.OsmLanes)
            foreach (var side in (ReadOnlySpan<RoadSide>)[a.Left, a.Right])
            {
                if (!side.HasBusLane) continue;
                if (side.BusTravel > 0 && fwd > 1) fwd--;
                else if (side.BusTravel < 0 && bwd > 1) bwd--;
                // (a one-way's contraflow lane: OSM's lanes count it, the flow's lanes hold it where no lane goes back, #1107 J24)
                else if (side.BusTravel < 0 && a.OneWay > 0 && bwd == 0 && fwd > 1) fwd--;
                else if (side.BusTravel > 0 && a.OneWay < 0 && fwd == 0 && bwd > 1) bwd--;
            }
        // lanes one way only (a one-way in the making) count those alone, not a phantom lane the other way
        int cars = a.OneWay != 0 || (fwd == 0) != (bwd == 0) ? Math.Max(1, Math.Max(fwd, bwd)) : Math.Max(1, fwd) + Math.Max(1, bwd);
        int buses = (a.Left.HasBusLane ? 1 : 0) + (a.Right.HasBusLane ? 1 : 0);
        float bikes = (a.Left.HasLane ? a.Left.BikeDm / 10f : 0f) + (a.Right.HasLane ? a.Right.BikeDm / 10f : 0f);
        // the bus lanes as wide as fits between MinBusLane and their 3 m, the car lanes keeping MinCarLaneBesideBus
        float bus = Math.Min(OsmBusDm / 10f, (line.Width - bikes - cars * MinCarLaneBesideBus) / buses);
        if (bus >= MinBusLane)
        {
            byte dm = (byte)Math.Floor(bus * 10 + 1e-3);
            if (count) Interlocked.Increment(ref _pieces);
            return a with
            {
                LanesForward = (byte)fwd, LanesBackward = (byte)bwd,
                Left = a.Left.HasBusLane ? a.Left with { BusDm = Math.Min(a.Left.BusDm, dm) } : a.Left,
                Right = a.Right.HasBusLane ? a.Right with { BusDm = Math.Min(a.Right.BusDm, dm) } : a.Right,
            };
        }
        if (count)
        {
            int n = (a.Left.HasBusLane ? 1 : 0) + (a.Right.HasBusLane ? 1 : 0);
            Interlocked.Add(ref _dropped, n);
            bool divided = (line.Segment.Flags & RoadFlags.Divided) != 0;
            if (divided) Interlocked.Add(ref _droppedDivided, n);
            if (_droppedAt.Count < 12 && line.Plan.Length > 0)
                _droppedAt.Enqueue(System.FormattableString.Invariant(
                    $"{line.Plan[0].X:F0},{line.Plan[0].Y:F0} {line.Segment.Class} {(divided ? "divided " : "")}w {line.Width:F1} lanes {fwd}+{bwd} one-way {a.OneWay}{(line.OsmLanes ? " osm" : "")}"));
        }
        return a with { Left = a.Left with { BusDm = 0, BusTravel = 0 }, Right = a.Right with { BusDm = 0, BusTravel = 0 } };
    }

    /// <summary>The bus lane line of the rewrite's report, the counts then set back to zero.</summary>
    public static string Report()
    {
        var (pieces, dropped, only, divided) = (Interlocked.Exchange(ref _pieces, 0), Interlocked.Exchange(ref _dropped, 0), Interlocked.Exchange(ref _busOnly, 0), Interlocked.Exchange(ref _droppedDivided, 0));
        var at = new List<string>();
        while (_droppedAt.TryDequeue(out var x)) at.Add(x);
        return $"    bus lanes (#1107): {pieces:N0} pieces with a bus lane, {dropped:N0} bus lanes dropped (no room for the car lanes; {divided:N0} on a divided carriageway), {only:N0} pieces of a road for buses only"
            + (at.Count > 0 ? "\n      dropped at: " + string.Join("; ", at) : "");
    }
}
