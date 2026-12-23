using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Airfield;

/// <summary>
/// A stand's paint by Annex 14, 5.2.13 and 5.2.14: its number on the lead-in line, the stop bar at the nose wheel, and the red line
/// round the space its largest aircraft needs, which vehicles stay out of.
/// </summary>
public static class ApronMarkings
{
    /// <summary>The largest aircraft of a code letter: length, and how far its nose goes past the nose wheel.</summary>
    public static (double Length, double Nose) Aircraft(AircraftCode code) => code switch
    {
        AircraftCode.A => (12, 1.5), AircraftCode.B => (25, 2.5), AircraftCode.C => (40, 5), AircraftCode.D => (55, 6), AircraftCode.E => (70, 6), _ => (75, 5),
    };

    public static void Add(AirfieldPlan plan, AirfieldGround ground)
    {
        if (!ground.Marked) return;
        var stands = ground.Site.Stands;
        var numbers = new List<(SitePoint At, double Radius)>();
        foreach (var s in stands)
        {
            var (length, nose) = Aircraft(s.Size);
            var u = SitePoint.Dir(s.Heading);
            var right = new SitePoint(u.Y, -u.X);
            bool small = s.Size <= AircraftCode.B;
            var leads = plan.Paint.Where(l => l.Part == PaintPart.StandLead && l.Of == s.Id).ToList();
            if (leads.Count == 0)
            {
                var line = new PaintLine(PaintPart.StandLead, PaintColour.Yellow, [s.At - u * length, s.At], AirfieldNorms.TaxiLine, s.Id, Provenance.Inferred);
                plan.Paint.Add(line);
                leads.Add(line);
            }
            double bar = small ? 1 : 3;
            plan.Paint.Add(new(PaintPart.StandStop, PaintColour.Yellow, [s.At - right * bar, s.At + right * bar], 2 * AirfieldNorms.TaxiLine, s.Id, s.Provenance));

            string number = SignText.Painted(s.Ref);
            if (number.Length > 0)
            {
                // behind the parked aircraft's tail, where the next pilot reads it turning in; nearer when the line is short
                double height = small ? 1.2 : 2.5, width = height * 0.45, half = PaintFont.WidthOfText(number, width, width * 0.35) / 2;
                double radius = Math.Max(half, height / 2);
                var spots = new List<(SitePoint At, double Heading, double Off)>();
                double reach = SiteGeometry.Length(leads.MaxBy(l => l.Length)!.Points);
                foreach (var lead in leads.OrderByDescending(l => l.Length))
                    for (double d = 2 + height; d < lead.Length - 2 - height; d += 2)
                    {
                        var (at, heading) = PathLine.Walk(lead.Points, d);
                        if (SiteGeometry.AngleBetween(heading, s.Heading) > 90) heading = SiteGeometry.Normalize(heading + 180);
                        spots.Add((at, heading, Math.Abs(at.DistanceTo(s.At) - (length + 4))));
                    }
                foreach (var (at, heading, _) in spots.OrderBy(x => x.Off).Take(12))
                {
                    if (numbers.Any(o => o.At.DistanceTo(at) < o.Radius + radius + 0.5)) continue;
                    numbers.Add((at, radius));
                    var up = SitePoint.Dir(heading);
                    var across = new SitePoint(up.Y, -up.X);
                    foreach (var (x0, y0, x1, y1, w) in PaintFont.Lay(number, height, width, width * 0.35, height * 0.13, height * 0.13))
                        plan.Paint.Add(new(PaintPart.StandNumber, PaintColour.Yellow,
                            [at + across * x0 + up * (y0 - height / 2), at + across * x1 + up * (y1 - height / 2)], w, s.Id, s.Provenance));
                    // the line stops round it
                    for (int i = plan.Paint.Count - 1; i >= 0; i--)
                    {
                        var l = plan.Paint[i];
                        if (l.Part != PaintPart.StandLead || l.Points.Min(p => p.DistanceTo(at)) > radius + l.Length) continue;
                        if (SiteGeometry.NearestOnLine(l.Points, at).Distance > radius + 0.4) continue;
                        plan.Paint.RemoveAt(i);
                        foreach (var piece in PathLine.Where(l.Points, p => Math.Abs(SiteGeometry.Dot(p - at, up)) > height / 2 + 0.4 || Math.Abs(SiteGeometry.Dot(p - at, across)) > half + 0.4, 0.5))
                            plan.Paint.Add(l with { Points = piece });
                    }
                    break;
                }
            }
            if (!Yields(s, stands)) Envelope(plan, ground, s, stands);
        }
        PaintCut.Room(plan, [PaintPart.StandSafety], [PaintPart.StandLead, PaintPart.StandNumber, PaintPart.StandStop, PaintPart.TaxiCentre, PaintPart.TaxiEdge, PaintPart.LeadOn]);
    }

    /// <summary>Of positions that overlap, only the largest one's space is drawn.</summary>
    private static bool Yields(SiteStand s, IReadOnlyList<SiteStand> all) =>
        s.Excludes != null && all.Any(o => s.Excludes.Contains(o.Id) && (o.Size > s.Size || (o.Size == s.Size && string.CompareOrdinal(o.Id, s.Id) < 0)));

    private static void Envelope(AirfieldPlan plan, AirfieldGround ground, SiteStand s, IReadOnlyList<SiteStand> stands)
    {
        var (length, nose) = Aircraft(s.Size);
        var (span, clear) = StandRules.Of(s.Size);
        var u = SitePoint.Dir(s.Heading);
        var right = new SitePoint(u.Y, -u.X);
        double left = span / 2 + clear, rightHalf = left;
        foreach (var o in stands)
        {
            if (o == s || o.At.DistanceTo(s.At) > 110 || s.Excludes?.Contains(o.Id) == true) continue;
            double turn = SiteGeometry.AngleBetween(o.Heading, s.Heading);
            if (turn > 45) continue;
            var d = o.At - s.At;
            double side = SiteGeometry.Dot(d, right), ahead = SiteGeometry.Dot(d, u);
            if (Math.Abs(ahead) > length || Math.Abs(side) < 3) continue;
            var (os, oc) = StandRules.Of(o.Size);
            double share = Math.Abs(side) * left0(span, clear) / (left0(span, clear) + left0(os, oc)) - 0.3;
            if (side < 0) left = Math.Min(left, share); else rightHalf = Math.Min(rightHalf, share);
        }
        static double left0(double span, double clear) => span / 2 + clear;
        double tip = Math.Min(Math.Min(left, rightHalf), nose + clear), front = nose + clear, back = -(length - nose) - clear;
        SitePoint P(double ahead, double side) => s.At + u * ahead + right * side;
        double tail = Math.Min(Math.Min(left, rightHalf), span * 0.22 + clear);
        SitePoint[] ring = [P(front, -tip), P(front, tip), P(-0.2 * length, rightHalf), P(-0.7 * length, rightHalf), P(back, tail), P(back, -tail), P(-0.7 * length, -left), P(-0.2 * length, -left), P(front, -tip)];
        for (int i = 1; i < ring.Length; i++)
            foreach (var part in PathLine.Where([ring[i - 1], ring[i]], p => !ground.InBuilding(p, 0.3) && !ground.OnRunway(p), 1, 1))
                plan.Paint.Add(new(PaintPart.StandSafety, PaintColour.Red, part, 0.2, s.Id, s.IsInferred(nameof(SiteStand.Size)) ? Provenance.Inferred : s.Provenance));
    }
}
