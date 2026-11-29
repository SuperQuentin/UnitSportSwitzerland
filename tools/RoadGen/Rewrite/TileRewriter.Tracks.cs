namespace UnitSport.Tools.RoadGen.Rewrite;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Network;

/// <summary>Separate tracks (#2063 phase 2): every rail line one track, before anything reads the lines (<see cref="RailTracks"/>).</summary>
public static partial class TileRewriter
{
    /// <summary>
    /// Replaces each planned rail line's segment by its decision (flags, width, <see cref="RoadSegment.Rail"/>) and appends the
    /// generated partners as lines of their own. The lines are on <see cref="BlockFrame.Lines"/>; only samples on the
    /// <paramref name="context"/> tiles count.
    /// </summary>
    private static void PlanTracks(List<CrossSectionPlanner.Line> lines, HashSet<TileId> context, RailTracks.Stats stats)
    {
        var index = new List<int>();
        var inputs = new List<RailTracks.Input>();
        for (int k = 0; k < lines.Count; k++)
        {
            var line = lines[k];
            if (!RailTracks.Handles(line.Segment) || line.Segment.PointCount < 2) continue;
            index.Add(k);
            inputs.Add(new RailTracks.Input(line.Segment, PlanOf(line.Segment, line.Tile), line.Write));
        }
        if (inputs.Count == 0) return;

        var (decisions, generated) = RailTracks.Plan(inputs, p => context.Contains(Plane.TileAt(p.X, p.Y)), stats);
        for (int n = 0; n < index.Count; n++)
        {
            var line = lines[index[n]];
            var seg = line.Segment;
            var d = decisions[n];
            lines[index[n]] = new CrossSectionPlanner.Line
            {
                Tile = line.Tile, Key = line.Key, Write = line.Write,
                Segment = new RoadSegment
                {
                    Class = seg.Class, Surface = seg.Surface, Flags = d.Flags, Width = d.Width, Points = seg.Points,
                    Attributes = seg.Attributes, Rail = d.Rail,
                },
            };
        }
        foreach (var g in generated)
        {
            var axis = lines[index[g.Of]];
            var from = axis.Segment;
            var points = new float[g.Plan.Count * 3];
            double west = Plane.West(axis.Tile), north = Plane.North(axis.Tile);
            for (int i = 0; i < g.Plan.Count; i++)
            {
                points[i * 3] = (float)(g.Plan[i].X - west);
                points[i * 3 + 1] = from.Points[Math.Min(i, from.PointCount - 1) * 3 + 1];   // the axis' height beside it
                points[i * 3 + 2] = (float)(north - g.Plan[i].Y);
            }
            lines.Add(new CrossSectionPlanner.Line
            {
                Tile = axis.Tile, Key = null, Write = axis.Write,
                Segment = new RoadSegment
                {
                    Class = from.Class, Surface = from.Surface, Flags = g.Flags, Width = g.Width, Points = points,
                    Attributes = from.Attributes, Rail = g.Rail,
                },
            });
        }
    }

    /// <summary>A segment's points on the plane (tile-local x, z to east, north).</summary>
    private static List<Vec2> PlanOf(RoadSegment seg, TileId tile)
    {
        double west = Plane.West(tile), north = Plane.North(tile);
        var plan = new List<Vec2>(seg.PointCount);
        for (int i = 0; i < seg.PointCount; i++) plan.Add(new Vec2(west + seg.Points[i * 3], north - seg.Points[i * 3 + 2]));
        return plan;
    }
}
