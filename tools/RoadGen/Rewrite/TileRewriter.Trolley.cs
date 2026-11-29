namespace UnitSport.Tools.RoadGen.Rewrite;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Network;

public static partial class TileRewriter
{
    // ---- trolleybus wires (#1107) --------------------------------------------------------------

    /// <summary>
    /// A street piece under trolleybus wire (#1107, the OSM overlay's <c>trolley</c> column, v6) as a catenary piece: a pair of wires
    /// over the rightmost lane of each wired direction (<see cref="TrolleyWires.PairOffset"/>, the lanes and width the cross-section
    /// planner settled), their offsets right of the plan, the road's heights; null for a street with none.
    /// </summary>
    private static CatenaryPlanner.Rail? TrolleyRail(Source source, IReadOnlyList<Vec2> plan)
    {
        if (plan.Count < 2 || source.Line.Osm is not { Trolley: not 0 } row) return null;
        var line = source.Line;
        // the plan runs the way TLM draws the line, or against it
        bool withTlm = source.AlongOf(plan[^1]) >= source.AlongOf(plan[0]);
        var pairs = new List<(float Centre, int Travel)>();
        int lanes = line.OneWay != 0 ? Math.Max(1, line.LanesOneWay) : Math.Max(2, line.LanesFwd + line.LanesBwd);
        float centre = TrolleyWires.PairOffset(line.Width, lanes);
        foreach (var (bit, tlmWay) in new[] { (OsmOverlayReader.Row.TrolleyFwd, 1), (OsmOverlayReader.Row.TrolleyBwd, -1) })
        {
            if ((row.Trolley & bit) == 0) continue;
            // a one-way street's wires go its way only
            if (line.OneWay != 0 && line.OneWay != tlmWay) continue;
            int travel = withTlm ? tlmWay : -tlmWay;
            // the pair over the rightmost lane looking along its travel: right of the plan when it runs with the plan
            pairs.Add((travel * centre, travel));
        }
        if (pairs.Count == 0) return null;
        var wires = pairs.SelectMany(p => new[] { p.Centre - TrolleyWires.Half, p.Centre + TrolleyWires.Half }).ToArray();
        double fromM = source.Key is { } key ? key.FromM : 0;
        return new CatenaryPlanner.Rail(plan.ToArray(), plan.Select(source.SampleHeight).ToArray(), source.Segment.Flags, Street: true, Embedded: false,
            fromM + source.AlongOf(plan[0]), source.Tile, wires, pairs.ToArray());
    }
}
