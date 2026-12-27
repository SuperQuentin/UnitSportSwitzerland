using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Airfield;

/// <summary>
/// A paved runway's white paint by Annex 14, 5.2.2 to 5.2.7: threshold, designator, centre line, sides, aiming points, touchdown
/// zone, and the arrows before a displaced threshold. Where two runways cross, the more important one's runs through.
/// </summary>
public static class RunwayMarkings
{
    public static void Add(AirfieldPlan plan, AirfieldGround ground)
    {
        for (int i = 0; i < ground.Runways.Count; i++)
        {
            var r = ground.Runways[i];
            if (r.Surface != SiteSurface.Paved) continue;   // a grass runway is marked by its edge markers
            var over = ground.Runways.Take(i).ToList();
            foreach (var line in Of(r))
            {
                if (over.Count == 0 || !line.Points.Any(p => over.Any(o => AirfieldGround.InRunway(o, p, line.Length)))) { plan.Paint.Add(line); continue; }
                // a figure or a bar half on the other runway would be a scrap: it goes whole
                bool whole = line.Part is not (PaintPart.SideStripe or PaintPart.CentreLine);
                if (whole && line.Points.Any(p => over.Any(o => AirfieldGround.InRunway(o, p)))) continue;
                foreach (var piece in PathLine.Where(line.Points, p => !over.Any(o => AirfieldGround.InRunway(o, p)), 2, 1))
                    plan.Paint.Add(line with { Points = piece });
            }
        }
        PaintCut.Room(plan, [PaintPart.SideStripe], [PaintPart.LeadOn, PaintPart.TaxiCentre]);
    }

    /// <summary>One runway's paint, as if it were alone.</summary>
    public static IEnumerable<PaintLine> Of(SiteRunway r)
    {
        var widthFrom = r.IsInferred(nameof(SiteRunway.Width)) ? Provenance.Inferred : Provenance.Mapped;
        PaintLine Line(PaintPart part, SitePoint a, SitePoint b, double width) => new(part, PaintColour.White, [a, b], width, r.Id, widthFrom);

        double stripe = AirfieldNorms.SideStripeWidth(r.Width), side = Math.Min(r.Width / 2, 30) - stripe / 2;
        foreach (int s in (int[])[-1, 1])
            yield return Line(PaintPart.SideStripe, Frame(r.A).At(0, s * side), Frame(r.A).At(r.Length, s * side), stripe);

        double from = 0, to = 0;
        foreach (var (end, far) in new[] { (r.A, r.B), (r.B, r.A) })
        {
            var f = Frame(end);
            double landing = AirfieldNorms.Landing(end, far), displaced = end.At.DistanceTo(end.Threshold);
            double middle = displaced + end.Threshold.DistanceTo(far.Threshold) / 2;   // nothing of this end past the middle of the runway

            // the threshold: stripes either side of the centre line, the space at it twice the others
            int half = AirfieldNorms.ThresholdStripes(r.Width) / 2;
            double reach = AirfieldNorms.StripesReach(r.Width), space = (reach - half * AirfieldNorms.StripeWidth) / half;
            double s0 = displaced + AirfieldNorms.StripesAt, s1 = s0 + AirfieldNorms.StripeLength;
            for (int k = 0; k < half; k++)
                foreach (int s in (int[])[-1, 1])
                {
                    double x = s * (space + AirfieldNorms.StripeWidth / 2 + k * (AirfieldNorms.StripeWidth + space));
                    yield return Line(PaintPart.ThresholdStripe, f.At(s0, x), f.At(s1, x), AirfieldNorms.StripeWidth);
                }
            if (displaced > 1)
            {
                double bar = Math.Min(r.Width / 2 - stripe, 30);
                yield return Line(PaintPart.ThresholdBar, f.At(displaced - AirfieldNorms.ThresholdBar / 2, -bar), f.At(displaced - AirfieldNorms.ThresholdBar / 2, bar), AirfieldNorms.ThresholdBar);
                // arrows up the centre line to the threshold, a 30 m one every 50 m
                for (double tip = displaced - 20; tip - 30 > 2; tip -= 50)
                {
                    yield return Line(PaintPart.DisplacedArrow, f.At(tip - 30, 0), f.At(tip - 5, 0), AirfieldNorms.CentreLineWidth(r));
                    foreach (int s in (int[])[-1, 1])
                        yield return Line(PaintPart.DisplacedArrow, f.At(tip - 10, s * 1.7), f.At(tip, s * 0.3), 0.9);
                }
            }

            // the designator: read from the approach, its figures 9 m high, L C R below them (nearer the threshold comes the letter)
            double foot = s1 + AirfieldNorms.FigureGap;
            string number = end.Designator.TrimEnd('L', 'C', 'R'), letter = end.Designator[number.Length..];
            foreach (var text in new[] { letter, number })
            {
                if (text.Length == 0) continue;
                foreach (var (x0, y0, x1, y1, w) in PaintFont.Lay(text, AirfieldNorms.FigureHeight, AirfieldNorms.FigureWidth, 2.2, 0.8, 1.5))
                    yield return Line(PaintPart.Designator, f.At(foot + y0, x0), f.At(foot + y1, x1), w);
                foot += AirfieldNorms.FigureHeight + AirfieldNorms.LetterGap;
            }
            double first = foot - AirfieldNorms.LetterGap + AirfieldNorms.FigureGap;
            if (ReferenceEquals(end, r.A)) from = first; else to = r.Length - first;

            if (r.CodeNumber < 2) continue;
            // the aiming point, its beginning where the PAPI's glide path meets the runway
            var aim = AirfieldNorms.AimingPoint(landing, r.Width);
            bool aimed = displaced + aim.At + aim.Length < middle;
            if (aimed)
                foreach (int s in (int[])[-1, 1])
                    yield return Line(PaintPart.AimingPoint, f.At(displaced + aim.At, s * (aim.Space + aim.Width) / 2),
                        f.At(displaced + aim.At + aim.Length, s * (aim.Space + aim.Width) / 2), aim.Width);
            if (r.Approach != RunwayApproach.Precision) continue;
            int pairs = AirfieldNorms.TouchdownPairs(landing);
            for (int k = 0; k < pairs; k++)
            {
                double at = AirfieldNorms.TouchdownEvery * (k + 1);
                bool byAim = aimed && at + AirfieldNorms.TouchdownLength > aim.At - AirfieldNorms.TouchdownClear && at < aim.At + aim.Length + AirfieldNorms.TouchdownClear;
                if (byAim || displaced + at + AirfieldNorms.TouchdownLength > middle) continue;
                for (int b = 0; b < AirfieldNorms.TouchdownBars(k, pairs); b++)
                {
                    double x = aim.Space / 2 + AirfieldNorms.TouchdownWidth / 2 + b * (AirfieldNorms.TouchdownWidth + AirfieldNorms.TouchdownSpace);
                    if (x + 1 > AirfieldNorms.StripesReach(r.Width)) break;
                    foreach (int s in (int[])[-1, 1])
                        yield return Line(PaintPart.Touchdown, f.At(displaced + at, s * x), f.At(displaced + at + AirfieldNorms.TouchdownLength, s * x), AirfieldNorms.TouchdownWidth);
                }
            }
        }

        // the centre line between the two designators: 30 m stripes and 20 m gaps, stretched a little to end on a stripe
        double run = to - from;
        if (run > 60)
        {
            int n = Math.Max(1, (int)Math.Floor((run + 20) / 50));
            double k = run / (n * 50 - 20);
            for (int i = 0; i < n; i++)
                yield return Line(PaintPart.CentreLine, Frame(r.A).At(from + i * 50 * k, 0), Frame(r.A).At(from + (i * 50 + 30) * k, 0), AirfieldNorms.CentreLineWidth(r));
        }
    }

    /// <summary>A runway end's own axes: metres in from the end of the pavement, and to the right.</summary>
    public readonly record struct EndFrame(SitePoint Origin, SitePoint Ahead)
    {
        public SitePoint At(double ahead, double right) => Origin + Ahead * ahead + new SitePoint(Ahead.Y, -Ahead.X) * right;
    }

    public static EndFrame Frame(RunwayEnd end) => new(end.At, SitePoint.Dir(end.Heading));
}
