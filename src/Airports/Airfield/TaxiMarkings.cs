using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Airfield;

/// <summary>
/// The yellow lines of the taxiways by Annex 14, 5.2.8 to 5.2.11: centre lines with their turns, the lines onto and off the
/// runways, the pavement's edges, and the holding positions. A turn already mapped as its own way is not drawn twice.
/// </summary>
public static class TaxiMarkings
{
    public static void Add(AirfieldPlan plan, AirfieldGround ground)
    {
        if (!ground.Marked) return;
        var (nodes, edges) = (ground.Site.Taxi.Nodes, ground.Site.Taxi.Edges);
        var cuts = new List<(double From, double To)>[edges.Count];
        var lengths = new double[edges.Count];
        for (int i = 0; i < edges.Count; i++) { cuts[i] = new(); lengths[i] = SiteGeometry.Length(ground.Lines[i]); }
        void Cut(int edge, int node, double from, double to)
        {
            if (edges[edge].A == node) cuts[edge].Add((from, to));
            else cuts[edge].Add((lengths[edge] - to, lengths[edge] - from));
        }

        var at = new List<int>[nodes.Count];
        for (int i = 0; i < nodes.Count; i++) at[i] = new();
        for (int i = 0; i < edges.Count; i++)
        {
            if (edges[i].Kind == TaxiEdgeKind.Runway || lengths[i] < 0.1 || edges[i].A == edges[i].B) continue;
            at[edges[i].A].Add(i);
            at[edges[i].B].Add(i);
        }

        for (int n = 0; n < nodes.Count; n++)
        {
            if (nodes[n].Kind == TaxiNodeKind.Runway) OntoRunway(plan, ground, n, at, lengths, Cut);
            else if (at[n].Count > 1) Turns(plan, ground, n, at[n], lengths, Cut);
        }
        foreach (var h in ground.Holds)
        {
            Hold(plan, h);
            double clear = h.Kind == TaxiNodeKind.HoldTaxi ? AirfieldNorms.HoldLine / 2 + 0.9 : AirfieldNorms.HoldLine * 3.5 + 0.9;
            foreach (int e in at[h.Node]) Cut(e, h.Node, 0, clear);
        }

        for (int i = 0; i < edges.Count; i++)
        {
            var e = edges[i];
            if (e.Kind == TaxiEdgeKind.Runway) continue;
            bool leadIn = e.Kind == TaxiEdgeKind.LeadIn;
            string of = leadIn ? nodes[e.A].Stand ?? nodes[e.B].Stand ?? "" : "";
            bool onto = nodes[e.A].Kind == TaxiNodeKind.Runway || nodes[e.B].Kind == TaxiNodeKind.Runway;
            foreach (var piece in PathLine.Without(ground.Lines[i], cuts[i]))
                foreach (var part in onto ? [piece] : PathLine.Where(piece, p => !ground.OnRunway(p), 5))
                    plan.Paint.Add(new(leadIn ? PaintPart.StandLead : PaintPart.TaxiCentre, PaintColour.Yellow, part, AirfieldNorms.TaxiLine, of, e.Provenance));
            if (e.Kind != TaxiEdgeKind.Taxiway) continue;
            foreach (int s in (int[])[-1, 1])
                foreach (double inside in (double[])[AirfieldNorms.TaxiLine / 2, AirfieldNorms.TaxiLine * 2.5])
                    foreach (var part in PathLine.Where(PathLine.Shift(ground.Lines[i], s * (e.Width / 2 - inside)), p => IsEdge(ground, p, i), 2, 2))
                        plan.Paint.Add(new(PaintPart.TaxiEdge, PaintColour.Yellow, part, AirfieldNorms.TaxiLine, "", e.WidthInferred ? Provenance.Inferred : e.Provenance));
        }
    }

    /// <summary>Whether the side of a taxiway is the pavement's edge here: not over an apron, a runway or another taxiway.</summary>
    public static bool IsEdge(AirfieldGround ground, SitePoint p, int edge) =>
        !ground.OnTaxiway(p, edge, -0.6) && !ground.OnRunway(p, 1) && !ground.OnApron(p);

    /// <summary>The radius that keeps a turn's line on the corner of two pavements this wide.</summary>
    private static double TurnRadius(double width) => Math.Clamp((width / 2 * Math.Sqrt(2) - 3) / 0.414, 8, 40);

    private static void Turns(AirfieldPlan plan, AirfieldGround ground, int n, List<int> edges, double[] lengths, Action<int, int, double, double> cut)
    {
        var at = ground.Site.Taxi.Nodes[n].At;
        var all = ground.Site.Taxi.Edges;
        var outward = edges.Select(e => ground.HeadingFrom(e, n)).ToArray();
        var trimmed = new double[edges.Count];
        var straight = new bool[edges.Count];
        for (int i = 0; i < edges.Count; i++)
            for (int j = i + 1; j < edges.Count; j++)
            {
                double turn = 180 - SiteGeometry.AngleBetween(outward[i], outward[j]);
                if (turn < 20) straight[i] = straight[j] = true;
                if (turn is < 8 or > 135) continue;
                double t = TurnRadius(Math.Min(all[edges[i]].Width, all[edges[j]].Width)) * Math.Tan(turn / 2 * Math.PI / 180);
                t = Math.Min(t, 0.48 * Math.Min(lengths[edges[i]], lengths[edges[j]]));
                if (t < 1.5) continue;
                var bend = PathLine.Bend(PathLine.Walk(ground.LineFrom(edges[i], n), t).At, at, PathLine.Walk(ground.LineFrom(edges[j], n), t).At);
                var mid = bend[bend.Length / 2];
                if (turn >= 20 && ground.LineBeside(mid, bend[bend.Length / 2 - 1].HeadingTo(bend[bend.Length / 2 + 1]), 6, edges[i], edges[j])) continue;
                bool leadIn = all[edges[i]].Kind == TaxiEdgeKind.LeadIn || all[edges[j]].Kind == TaxiEdgeKind.LeadIn;
                plan.Paint.Add(new(leadIn ? PaintPart.StandLead : PaintPart.TaxiCentre, PaintColour.Yellow, bend, AirfieldNorms.TaxiLine));
                trimmed[i] = trimmed[i] == 0 ? t : Math.Min(trimmed[i], t);
                trimmed[j] = trimmed[j] == 0 ? t : Math.Min(trimmed[j], t);
            }
        for (int i = 0; i < edges.Count; i++)
            if (!straight[i] && trimmed[i] > 0) cut(edges[i], n, 0, trimmed[i]);
    }

    /// <summary>
    /// A taxiway's line onto a runway: it curves to run beside the centre line for 60 m, each way there is runway to use. Broken
    /// where the runway's own threshold stripes and figures are.
    /// </summary>
    private static void OntoRunway(AirfieldPlan plan, AirfieldGround ground, int n, List<int>[] at, double[] lengths, Action<int, int, double, double> cut)
    {
        var all = ground.Site.Taxi.Edges;
        var node = ground.Site.Taxi.Nodes[n];
        var r = ground.Runways.FirstOrDefault(r => r.Id == node.Runway);
        if (r == null) return;
        double along = AirfieldGround.On(r, node.At).Along;
        foreach (int first in at[n])
        {
            // the taxiway's line outward, over nodes it goes straight through, until it is long enough to bend
            var chain = new List<(int Edge, int From, double Start)>();
            var line = new List<SitePoint> { node.At };
            double length = 0;
            for (int e = first, from = n; length < 110;)
            {
                chain.Add((e, from, length));
                line.AddRange(ground.LineFrom(e, from).Skip(1));
                length += lengths[e];
                int to = all[e].A == from ? all[e].B : all[e].A;
                double came = SiteGeometry.Normalize(ground.HeadingFrom(e, to) + 180);
                int next = at[to].Where(o => o != e && !chain.Any(c => c.Edge == o) && SiteGeometry.AngleBetween(ground.HeadingFrom(o, to), came) < 15).DefaultIfEmpty(-1).First();
                if (next < 0) break;
                (e, from) = (next, to);
            }
            // where it comes within a line's breadth of the centre line
            double s0 = 0;
            while (s0 < length && Math.Abs(AirfieldGround.On(r, PathLine.Walk(line, s0).At).Across) < AirfieldNorms.LeadOnOffset) s0 += 0.25;
            if (s0 >= length - 3) continue;   // a line along the runway: nothing leaves it
            var corner = PathLine.Walk(line, s0).At;
            double inward = SiteGeometry.Normalize(line[0].HeadingTo(PathLine.Walk(line, Math.Min(s0 + 6, length)).At) + 180);
            double stem = double.MaxValue;
            foreach (var (end, room) in new[] { (r.A, r.Length - along), (r.B, along) })
            {
                double turn = SiteGeometry.AngleBetween(inward, end.Heading);
                if (turn > 100 || room < 120) continue;
                var u = SitePoint.Dir(end.Heading);
                SitePoint[] bend;
                double t = 0;
                if (turn < 8) bend = [corner];
                else
                {
                    double radius = turn < 60 ? 120 : r.Width >= 40 ? 45 : r.Width >= 28 ? 30 : 20;
                    t = Math.Min(radius * Math.Tan(turn / 2 * Math.PI / 180), 0.9 * (length - s0));
                    if (t < 5) continue;
                    bend = PathLine.Bend(PathLine.Walk(line, s0 + t).At, corner, corner + u * t);
                    var mid = bend[bend.Length / 2];
                    if (chain.Count > 0 && ground.LineBeside(mid, bend[bend.Length / 2 - 1].HeadingTo(bend[bend.Length / 2 + 1]), 8, first, chain[^1].Edge)) continue;
                }
                stem = Math.Min(stem, s0 + t);
                double run = Math.Min(AirfieldNorms.LeadOnLength(r.CodeNumber), room - t);
                foreach (var part in PathLine.Where([.. bend, bend[^1] + u * run], p => !OnFigures(r, p), 1, 1))
                    plan.Paint.Add(new(PaintPart.LeadOn, PaintColour.Yellow, part, AirfieldNorms.TaxiLine, r.Id, node.Provenance));
            }
            // the stem ends where its curves begin, or beside the centre line
            double until = stem == double.MaxValue ? s0 : stem;
            foreach (var (e, from, start) in chain)
                if (start < until) cut(e, from, 0, Math.Min(until - start, lengths[e]));
        }
    }

    /// <summary>Whether a point is over an end's threshold stripes or figures, or within 1.5 m of them.</summary>
    private static bool OnFigures(SiteRunway r, SitePoint p)
    {
        if (r.Surface != SiteSurface.Paved) return false;
        var (along, across) = AirfieldGround.On(r, p);
        if (Math.Abs(across) > AirfieldNorms.StripesReach(r.Width) + 1.5) return false;
        foreach (var (end, x) in new[] { (r.A, along), (r.B, r.Length - along) })
        {
            double from = end.At.DistanceTo(end.Threshold) + AirfieldNorms.StripesAt;
            double figures = AirfieldNorms.FigureHeight + (end.Designator.Length > 2 ? AirfieldNorms.FigureHeight + AirfieldNorms.LetterGap : 0);
            if (x > from - 1.5 && x < from + AirfieldNorms.StripeLength + AirfieldNorms.FigureGap + figures + 1.5) return true;
        }
        return false;
    }

    private static void Hold(AirfieldPlan plan, HoldSpot h)
    {
        var u = SitePoint.Dir(h.Heading);
        var right = new SitePoint(u.Y, -u.X);
        double half = h.Width / 2, line = AirfieldNorms.HoldLine;
        string of = h.Runway?.Id ?? "";
        void Across(PaintPart part, double ahead, double from, double to) =>
            plan.Paint.Add(new(part, PaintColour.Yellow, [h.At + u * ahead + right * from, h.At + u * ahead + right * to], line, of, h.Provenance));
        void Dashed(PaintPart part, double ahead)
        {
            int n = Math.Max(1, (int)Math.Round((h.Width / AirfieldNorms.HoldDash + 1) / 2));   // begins and ends on a dash
            double dash = h.Width / (2 * n - 1);
            for (int i = 0; i < n; i++) Across(part, ahead, -half + 2 * i * dash, -half + (2 * i + 1) * dash);
        }
        switch (h.Kind)
        {
            case TaxiNodeKind.Hold:   // two full lines on the side one waits at, two broken ones toward the runway
                Across(PaintPart.RunwayHold, -3 * line, -half, half);
                Across(PaintPart.RunwayHold, -line, -half, half);
                Dashed(PaintPart.RunwayHold, line);
                Dashed(PaintPart.RunwayHold, 3 * line);
                break;
            case TaxiNodeKind.HoldIls:   // a ladder
                double rail = (AirfieldNorms.HoldLadder + line) / 2;
                Across(PaintPart.IlsHold, -rail, -half, half);
                Across(PaintPart.IlsHold, rail, -half, half);
                for (double x = -half + 1.5; x < half - 1; x += AirfieldNorms.HoldRungs)
                    foreach (double dx in (double[])[-line, line])
                        plan.Paint.Add(new(PaintPart.IlsHold, PaintColour.Yellow,
                            [h.At + right * (x + dx) - u * (rail - line / 2), h.At + right * (x + dx) + u * (rail - line / 2)], line, of, h.Provenance));
                break;
            default:
                Dashed(PaintPart.TaxiHold, 0);
                break;
        }
    }
}
