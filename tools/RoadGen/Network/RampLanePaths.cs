using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;

namespace UnitSport.Tools.RoadGen.Network;

/// <summary>
/// The junction paths at a ramp's node moved onto its added lane (#2451): the core planner laid them for the carriageway before
/// the lane was its own (<see cref="RampPlanner.Widening.Transitions"/>), so an exit's path into the ramp left from the through
/// lane beside it and an entrance's ended there (the user: "the vehicle paths don't match the visual"). A path from a
/// carriageway piece carrying an added lane into a ramp now starts on the added lane at the mouth; a path from a ramp onto one
/// ends on it; its line eases from the new end to where it went before over its length.
/// </summary>
public static class RampLanePaths
{
    /// <summary>How near a path's end must lie to a road's end to be on it, m.</summary>
    private const double Near = 1.5;

    public static int Retarget(IReadOnlyList<RoadTransition> lanes, IReadOnlyList<RoadSegment> segments, Dictionary<TileId, List<RoadJunctionPath>> pathsOf)
    {
        if (lanes.Count == 0) return 0;
        // every ramp end, in absolute LV95 metres (the lines' frame)
        var lines = BlockFrame.Lines;
        (double E, double N) Abs(TileId id, double x, double z) => (Plane.West(id) + x, Plane.North(id) - z);
        var rampEnds = new List<(double E, double N)>();
        foreach (var s in segments)
        {
            if (s.Class != RoadClass.Ramp || s.PointCount < 2) continue;
            rampEnds.Add(Abs(lines, s.Points[0], s.Points[2]));
            rampEnds.Add(Abs(lines, s.Points[^3], s.Points[^1]));
        }
        bool OnRamp((double E, double N) p) => rampEnds.Any(r => Math.Abs(r.E - p.E) < Near && Math.Abs(r.N - p.N) < Near);
        // each lane piece's ends: where its travel ends (an exit's mouth) and starts (an entrance's), the added lane's centre right
        // of a driver travelling it there, and that driver's right in the plane (x east, z south)
        var ends = new List<(double E, double N, bool TravelEnd, double Lane, double Rx, double Rz)>();
        foreach (var t in lanes)
        {
            var s = t.Segment;
            bool forward = s.Attributes.OneWay >= 0;
            int added = -1;
            for (int k = 0; k < t.Strips.Count; k++)
                if (t.Strips[k].Kind == StripKind.CarLane && (added < 0 || t.Strips[k].Id > t.Strips[added].Id)) added = k;
            if (added < 0) continue;
            foreach (bool travelEnd in (ReadOnlySpan<bool>)[true, false])
            {
                bool last = travelEnd == forward;   // the drawing's last point
                double station = last ? t.Stations[^1] : 0;
                if (t.WidthAt(added, station) < 1.5f) continue;
                var (from, to) = t.SpanAt(added, station);
                double centre = (from + to) * 0.5, right = forward ? centre : -centre;
                int i = last ? s.PointCount - 1 : 0, j = last ? s.PointCount - 2 : 1;
                double fx = s.Points[i * 3] - s.Points[j * 3], fz = s.Points[i * 3 + 2] - s.Points[j * 3 + 2];
                if (!last) (fx, fz) = (-fx, -fz);   // the drawing's direction at that end
                if (!forward) (fx, fz) = (-fx, -fz);   // the travel's
                double l = Math.Sqrt(fx * fx + fz * fz);
                if (l < 1e-6) continue;
                var (e, n) = Abs(lines, s.Points[i * 3], s.Points[i * 3 + 2]);
                ends.Add((e, n, travelEnd, right, -fz / l, fx / l));
            }
        }
        int moved = 0;
        foreach (var (tile, list) in pathsOf)
            for (int i = 0; i < list.Count; i++)
            {
                var p = list[i];
                if (p.Kind != JunctionPathKind.Car || p.PointCount < 2) continue;
                var from = Abs(tile, p.From.X, p.From.Z);
                var to = Abs(tile, p.To.X, p.To.Z);
                foreach (var end in ends)
                {
                    // an exit: from the lane piece's travel end into a ramp; an entrance: from a ramp onto its travel start
                    bool exit = end.TravelEnd && Math.Abs(end.E - from.E) < Near && Math.Abs(end.N - from.N) < Near && OnRamp(to);
                    bool entrance = !end.TravelEnd && Math.Abs(end.E - to.E) < Near && Math.Abs(end.N - to.N) < Near && OnRamp(from);
                    if (!exit && !entrance) continue;
                    // the offset now and before, right of the driver travelling the piece (an exit's To is right of one arriving)
                    double before = exit ? p.From.Offset : -p.To.Offset;
                    double shift = end.Lane - before;
                    var pts = (float[])p.Points.Clone();
                    double total = 0;
                    var run = new double[p.PointCount];
                    for (int k = 1; k < p.PointCount; k++)
                        run[k] = total += Math.Sqrt(Math.Pow(pts[k * 3] - pts[k * 3 - 3], 2) + Math.Pow(pts[k * 3 + 2] - pts[k * 3 - 1], 2));
                    for (int k = 0; k < p.PointCount; k++)
                    {
                        double u = total < 1e-6 ? 0 : run[k] / total, w = exit ? 1 - u : u;
                        pts[k * 3] += (float)(end.Rx * shift * w);
                        pts[k * 3 + 2] += (float)(end.Rz * shift * w);
                    }
                    list[i] = new RoadJunctionPath
                    {
                        Junction = p.Junction, Move = p.Move, Kind = p.Kind, Signal = p.Signal, Group = p.Group, Width = p.Width, ToWidth = p.ToWidth,
                        From = exit ? p.From with { Offset = (float)end.Lane } : p.From,
                        To = entrance ? p.To with { Offset = (float)-end.Lane } : p.To,
                        Points = pts,
                    };
                    moved++;
                    break;
                }
            }
        return moved;
    }
}
