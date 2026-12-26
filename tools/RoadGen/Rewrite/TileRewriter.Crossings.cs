namespace UnitSport.Tools.RoadGen.Rewrite;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Junctions;
using UnitSport.Tools.RoadGen.Meshing;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// Pedestrian crossings at traffic lights (#682, #292): the yellow bars of the Fussgängerstreifen
/// (SSV 6.17) across each signalised arm just behind the junction side of its stop line, over the
/// carriageway and on over the verge and separated path beside it, with a yellow stop line across
/// the approach's path before them.
/// </summary>
public static partial class TileRewriter
{
    /// <summary>Bars 0.50 m wide at 0.50 m gaps, along the arm 3 m deep, a stop line's width clear of the cars' line.</summary>
    private const double ZebraDepth = 3.0, ZebraClear = 0.3;

    /// <summary>A crossing beside a tight corner turns at most this far from square to the arm (#700, the user's cap), radians.</summary>
    private const double MaxCrossingSkew = Math.PI / 6;

    /// <summary>
    /// The crossing of one arm. <paramref name="mid"/> is the middle of its mouth, <paramref name="u"/> its outward direction,
    /// <paramref name="right"/> the approaching driver's right; <paramref name="stopAt"/> the cars' stop line's distance out
    /// from the mouth; the carriageway runs from <paramref name="lo"/> to <paramref name="hi"/> across it (negative to the left);
    /// <paramref name="gap"/>: across offsets with no bars (a refuge island, #700).
    /// </summary>
    private static void EmitCrossing(Dictionary<TileId, List<RoadPaint>> paint, Source source, Vec2 mid, Vec2 u, Vec2 right,
        double stopAt, double lo, double hi, RoadSide rightSide, RoadSide leftSide, SignalStats stats,
        double insetLeft = 0, double insetRight = 0, (double From, double To)? gap = null, int linkId = -1, double? riderStop = null)
    {
        static double Strip(RoadSide s) => s.HasTrack ? (s.VergeDm + s.BikeDm + s.BufferDm) / 10.0 : 0;
        double pathR = Strip(rightSide), pathL = Strip(leftSide);
        double s1 = stopAt - ZebraClear, s0 = s1 - ZebraDepth;
        if (s0 < 0.2) return;
        // the bars and gaps of the tile's marking rules (#2242: Ontario's ladder 0.6 / 0.6 m, the Swiss zebra 0.5 / 0.5 m)
        var marking = MarkingRules.For(source.Tile);
        double bar = marking.CrossingBar, barGap = marking.CrossingGap;
        var verts = new List<float>();
        var index = new List<ushort>();
        void Quad(double a0, double a1, double l0, double l1, float lift)
        {
            Vec2 P(double s, double l) => mid + u * s + right * l;
            var corners = Local(source.Tile, [P(a0, l0), P(a1, l0), P(a1, l1), P(a0, l1)], source.SampleHeight, lift);
            ushort first = (ushort)(verts.Count / 3);
            verts.AddRange(corners);
            foreach (int k in (ReadOnlySpan<int>)[0, 1, 2, 0, 2, 3]) index.Add((ushort)(first + k));
        }
        // bars from the left end to the right end; one on a path or verge stands at its height
        double start = lo - pathL, end = hi + pathR;
        // beside a tight corner (#700) the kerb ends inside the mouth: the bars there move in with it, the band runs from kerb end
        // to kerb end (diagonal), each bar still along the road
        // never more than 30 degrees from square (the user's cap): past that the band stops short of the tight kerb end
        double most = Math.Tan(MaxCrossingSkew) * (hi - lo);
        if (insetRight > insetLeft + most) insetRight = insetLeft + most;
        if (insetLeft > insetRight + most) insetLeft = insetRight + most;
        double Shift(double l) => insetLeft + (insetRight - insetLeft) * Math.Clamp((l - lo) / Math.Max(0.01, hi - lo), 0, 1);
        // bars only where the walkers cross traffic (#700, the user's rule): the carriageway and a path, not a verge or buffer
        // (grass, or its paved cut) nor a refuge island (gap)
        static bool OnPath(RoadSide s, double d) => d >= s.VergeDm / 10.0 && d <= (s.VergeDm + s.BikeDm) / 10.0;
        for (double l = start; l + bar <= end + 1e-6; l += bar + barGap)
        {
            double centre = l + bar * 0.5;
            if (centre > hi && !OnPath(rightSide, centre - hi) || centre < lo && !OnPath(leftSide, lo - centre)) continue;
            if (gap is { } g && centre > g.From && centre < g.To) continue;
            float lift = centre > hi ? RoadStreetSection.HeightAt(rightSide, (float)(centre - hi))
                : centre < lo ? RoadStreetSection.HeightAt(leftSide, (float)(lo - centre)) : 0f;
            double shift = Shift(centre);
            Quad(s0 - shift, s1 - shift, l, l + bar, lift);
        }
        if (verts.Count == 0) return;
        // the kerbs either side are sloped where the walkers cross (#711): the bars' stretch of the street, and the mouth when they
        // start near it, half a metre on either way
        if (linkId >= 0)
        {
            var at = new List<Vec2>();
            for (int k = 0; k + 2 < verts.Count; k += 3) at.Add(new Vec2(Plane.West(source.Tile) + verts[k], Plane.North(source.Tile) - verts[k + 2]));
            if (s0 < 1.5) at.Add(mid);
            (_ramps ??= []).Add(new KerbRamp(linkId, at, 0.6));
        }
        Get(paint, source.Tile).Add(new RoadPaint
        {
            Shape = PaintShape.Triangles, Type = PaintType.YellowSolid, Rgba = PaintEmitter.Yellow, Vertices = verts.ToArray(), Indices = index.ToArray(),
        });
        stats.Crossings++;
        // the approach's path stops before the bars: a yellow line across it, the cars' line's distance out
        if (rightSide.HasTrack && pathR > 0)
        {
            double along = (riderStop ?? stopAt) + BikeStopLine * 0.5;   // behind the pole where it stands at the crosswalk (#711)
            double from = hi + rightSide.VergeDm / 10.0, to = hi + (rightSide.VergeDm + rightSide.BikeDm) / 10.0;
            float lift = RoadStreetSection.TrackHeight(rightSide);   // the path's own height (#711: 0.1 m in, a path with no verge read its sloped kerb)
            // (#711) level across, as the street's side stands, and clear of the sloped kerb where a crossing lowers it; once the
            // street's pieces are final it takes their height (they are draped on their own: on the line's own it lay 4 cm under the path)
            float axisY = source.SampleHeight(mid + u * along);
            double lineFrom = Math.Max(from + 0.1, hi + RoadStreetSection.SlopedKerbRun + 0.05);
            var line = new RoadPaint
            {
                Shape = PaintShape.Polyline, Type = PaintType.StopLine, Rgba = PaintEmitter.Yellow, Width = BikeStopLine,
                Vertices = Local(source.Tile, [mid + u * along + right * lineFrom, mid + u * along + right * (to - 0.1)], _ => axisY, lift),
            };
            Get(paint, source.Tile).Add(line);
            if (linkId >= 0) (_pathLines ??= []).Add((line, linkId, mid + u * along, lift));
            stats.PathStopLines++;
        }
    }
}
