namespace UnitSport.Tools.RoadGen.Meshing;

using UnitSport.Terrain.Format;

/// <summary>
/// A pedestrian crossover's paint and signs (#2223, from #2231's <see cref="PointPropType.Pxo"/> props): the ladder crosswalk
/// <see cref="PxoRules.CrosswalkM"/> wide along the road (its bars as a zebra's, so <see cref="MarkingRules.Finish"/> whitens them
/// and draws the ladder's two lines, and walkers and the checks find them), a yield line of shark teeth
/// <see cref="PxoRules.YieldLineM"/> before it across each approach's half (OTM Book 15 s. 6.2.4.3), and a sign assembly on both
/// sides of each approach (OTM Book 5 s. 4.2: Ra-4 for Level 1, Ra-5R/L for Level 2, each over its Ra-4t tab, within 2 m upstream).
/// Every piece lies in the prop's tile frame, flat at its height: a crossover is short and its road nearly level.
/// </summary>
public static class PxoMarkings
{
    /// <summary>Ladder bars 0.6 m wide with 0.6 m gaps (OTM Book 15 s. 6.2.4.5, as <see cref="MarkingRules.Ontario"/>), kept this far in from each road edge, m.</summary>
    public const float Bar = 0.6f, Gap = 0.6f, EdgeMargin = 0.3f;

    /// <summary>The yield line starts this far right of the road's middle (the centre line's room) and stops this far in from its edge, m.</summary>
    public const float TeethFromMiddle = 0.15f, TeethFromEdge = 0.3f;

    /// <summary>The prop's frame: its middle, along the walk line (<c>w</c>), along the road (<c>r</c>, whose drivers have <c>-w</c> on their right).</summary>
    private static ((float X, float Y, float Z) C, (float X, float Z) W, (float X, float Z) R) Frame(RoadPointProp p)
    {
        float s = MathF.Sin(p.Heading), c = MathF.Cos(p.Heading);
        return ((p.X, p.Y, p.Z), (-s, -c), (c, -s));
    }

    private static void Put(List<float> into, RoadPointProp p, float along, float across)
    {
        var (c, w, r) = Frame(p);
        into.Add(c.X + r.X * along + w.X * across);
        into.Add(c.Y);
        into.Add(c.Z + r.Z * along + w.Z * across);
    }

    /// <summary>The ladder's bars as one zebra (yellow triangles; <see cref="MarkingRules.Finish"/> recolours them and adds the side lines); null when the road is too narrow.</summary>
    public static RoadPaint? Bars(RoadPointProp pxo)
    {
        float span = pxo.Height - 2 * EdgeMargin;
        int n = (int)MathF.Floor((span + Gap) / (Bar + Gap));
        if (n < 1) return null;
        float start = -(n * Bar + (n - 1) * Gap) * 0.5f, half = (float)PxoRules.CrosswalkM * 0.5f;
        var verts = new List<float>();
        var index = new List<ushort>();
        for (int i = 0; i < n; i++)
        {
            // as a zebra's quad (TileRewriter.EmitCrossing): along the road, then to the drivers' right (-w): near end corners 0 and 3
            float l0 = start + i * (Bar + Gap), l1 = l0 + Bar;
            ushort first = (ushort)(verts.Count / 3);
            Put(verts, pxo, -half, -l0);
            Put(verts, pxo, half, -l0);
            Put(verts, pxo, half, -l1);
            Put(verts, pxo, -half, -l1);
            foreach (int k in (ReadOnlySpan<int>)[0, 1, 2, 0, 2, 3]) index.Add((ushort)(first + k));
        }
        return new RoadPaint
        {
            Shape = PaintShape.Triangles, Type = PaintType.YellowSolid, Rgba = PaintEmitter.Yellow, Vertices = [.. verts], Indices = [.. index],
        };
    }

    /// <summary>
    /// The two yield lines: for each way along the road, across its drivers' half <see cref="PxoRules.YieldLineM"/> before the crosswalk,
    /// left to right as they see it so the teeth point at them (as a give-way row, <c>RoadPaintGeometry.Teeth</c>). Painted after
    /// <see cref="MarkingRules.Finish"/>, which turns junction teeth into stop bars.
    /// </summary>
    public static List<RoadPaint> YieldLines(RoadPointProp pxo)
    {
        var lines = new List<RoadPaint>();
        // a one-way road's one line runs across its whole width (#2242, OTM Book 15 Fig. 11: every lane of the approach)
        bool oneWay = PxoVariant.IsOneWay(pxo.Variant);
        float from = oneWay ? -(pxo.Height * 0.5f - TeethFromEdge) : TeethFromMiddle, to = pxo.Height * 0.5f - TeethFromEdge;
        if (to - from < RoadSigns.ToothBase) return lines;
        float at = (float)(PxoRules.CrosswalkM * 0.5 + PxoRules.YieldLineM);
        foreach (float way in (ReadOnlySpan<float>)[1f, -1f])
        {
            if (!PxoVariant.Carries(pxo.Variant, (int)way)) continue;
            // drivers going +r come from -r and have -w on their right; those going -r the other way round
            var v = new List<float>();
            Put(v, pxo, -way * at, -way * from);
            Put(v, pxo, -way * at, -way * to);
            lines.Add(new RoadPaint
            {
                Shape = PaintShape.Polyline, Type = PaintType.SharkTooth, Rgba = PaintEmitter.White, Width = RoadSigns.ToothHeight,
                Dash = RoadSigns.ToothBase, Gap = RoadSigns.ToothGap, Vertices = [.. v],
            });
        }
        return lines;
    }

    /// <summary>
    /// The sign assemblies: for each way along the road one on its drivers' right and one on their left (the far kerb), each
    /// <see cref="OtmSigns.PxoUpstream"/> before the crosswalk and <see cref="OtmSigns.PxoOut"/> out from the road's edge, facing them.
    /// </summary>
    public static List<RoadPointProp> Signs(RoadPointProp pxo)
    {
        var signs = new List<RoadPointProp>();
        float along = (float)(PxoRules.CrosswalkM * 0.5) + OtmSigns.PxoUpstream, out_ = pxo.Height * 0.5f + OtmSigns.PxoOut;
        var (_, _, r) = Frame(pxo);
        foreach (float way in (ReadOnlySpan<float>)[1f, -1f])
        {
            if (!PxoVariant.Carries(pxo.Variant, (int)way)) continue;   // #2242: a one-way road's assemblies face its traffic only
            // facing the drivers going way * r: toward -way * r
            float fx = -way * r.X, fz = -way * r.Z;
            float heading = MathF.Atan2(-fx, -fz);
            foreach (bool right in (ReadOnlySpan<bool>)[true, false])
            {
                var at = new List<float>(3);
                Put(at, pxo, -way * along, (right ? -way : way) * out_);
                byte variant = (byte)OtmSigns.PxoSign(pxo.Variant, right);
                signs.Add(new RoadPointProp(PointPropType.OtmSign, variant, PropFlags.Solid, at[0], at[1], at[2], heading, OtmSigns.Height(variant)));
            }
        }
        return signs;
    }

    /// <summary>A tile's crossovers' bars, before <see cref="MarkingRules.Finish"/>.</summary>
    public static void AddBars(IEnumerable<RoadPointProp> props, List<RoadPaint> paint)
    {
        foreach (var p in props)
            if (p.Type == PointPropType.Pxo && Bars(p) is { } bars) paint.Add(bars);
    }

    /// <summary>A tile's crossovers' yield lines, after <see cref="MarkingRules.Finish"/>.</summary>
    public static void AddYieldLines(IEnumerable<RoadPointProp> props, List<RoadPaint> paint)
    {
        foreach (var p in props)
            if (p.Type == PointPropType.Pxo) paint.AddRange(YieldLines(p));
    }

    /// <summary>A tile's crossovers' sign assemblies, added to its props.</summary>
    public static void AddSigns(List<RoadPointProp> props)
    {
        int n = props.Count;
        for (int i = 0; i < n; i++)
            if (props[i].Type == PointPropType.Pxo) props.AddRange(Signs(props[i]));
    }
}
