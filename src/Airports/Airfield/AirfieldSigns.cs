using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Airfield;

/// <summary>
/// The signs of the airfield by Annex 14, 5.4: red before a runway, black where one is, yellow the ways at a junction and the exits of a
/// runway. Beside the pavement, on the left first, and nowhere a wheel could go.
/// </summary>
public static class AirfieldSigns
{
    /// <summary>From the pavement's edge to a sign's middle, and how near two signs may stand.</summary>
    private const double Off = 11, Apart = 14;

    public static void Add(AirfieldPlan plan, AirfieldGround ground)
    {
        if (!ground.Marked) return;
        foreach (var h in ground.Holds) if (h.Runway is { Surface: SiteSurface.Paved } r) Hold(plan, ground, h, r);
        Exits(plan, ground);
        Junctions(plan, ground);
    }

    private static bool Place(AirfieldPlan plan, AirfieldGround ground, SitePoint edge, SitePoint outward, double heading, SignPanel[] panels, double height, Provenance from)
    {
        foreach (double off in (double[])[Off, 15, 8, 6])
        {
            var p = edge + outward * off;
            if (ground.Paved(p, 3) || ground.InBuilding(p, 3) || plan.Signs.Any(s => s.At.DistanceTo(p) < (SiteGeometry.AngleBetween(s.Heading, heading) < 60 ? Apart : 4))) continue;
            plan.Signs.Add(new(p, heading, panels, height, from));
            return true;
        }
        return false;
    }

    private static void Hold(AirfieldPlan plan, AirfieldGround ground, HoldSpot h, SiteRunway r)
    {
        var u = SitePoint.Dir(h.Heading);
        var right = new SitePoint(u.Y, -u.X);
        string runway = Designators(r, h.At, h.Heading);
        if (h.Kind == TaxiNodeKind.HoldIls) runway += " CAT";
        var red = new SignPanel(SignLook.Mandatory, runway);
        var here = new SignPanel(SignLook.Location, h.Taxiway);
        double height = r.CodeNumber >= 3 ? 0.9 : 0.6;
        // where one is stands on the outside, away from the taxiway
        Place(plan, ground, h.At - right * (h.Width / 2), right * -1, h.Heading, h.Taxiway == "" ? [red] : [here, red], height, h.Provenance);
        Place(plan, ground, h.At + right * (h.Width / 2), right, h.Heading, h.Taxiway == "" ? [red] : [red, here], height, h.Provenance);
    }

    /// <summary>What a holding position's sign says: both designators, the one on the left hand first; at a runway's end only the one to take off on.</summary>
    public static string Designators(SiteRunway r, SitePoint at, double heading)
    {
        double along = AirfieldGround.On(r, at).Along;
        if (along < 120) return r.A.Designator;
        if (along > r.Length - 120) return r.B.Designator;
        bool aLeft = SiteGeometry.Cross(SitePoint.Dir(heading), r.A.At - at) > 0;
        return aLeft ? $"{r.A.Designator}-{r.B.Designator}" : $"{r.B.Designator}-{r.A.Designator}";
    }

    /// <summary>The arrow for a way <paramref name="turn"/> degrees to the right of ahead.</summary>
    public static char Arrow(double turn)
    {
        turn = (SiteGeometry.Normalize(turn) + 180) % 360 - 180;
        return Math.Abs(turn) < 22 ? '^' : Math.Abs(turn) < 65 ? turn < 0 ? '{' : '}' : turn < 0 ? '<' : '>';
    }

    private static string WithArrow(string name, double turn) => Arrow(turn) is var a && a is '>' or '}' ? $"{name} {a}" : $"{a} {name}";

    /// <summary>A runway's exits, announced 60 m before them on their side.</summary>
    private static void Exits(AirfieldPlan plan, AirfieldGround ground)
    {
        var (nodes, edges) = (ground.Site.Taxi.Nodes, ground.Site.Taxi.Edges);
        for (int i = 0; i < edges.Count; i++)
        {
            if (edges[i].Kind != TaxiEdgeKind.Taxiway || !SignText.IsTaxiway(edges[i].Ref)) continue;
            foreach (int n in (int[])[edges[i].A, edges[i].B])
            {
                if (nodes[n].Kind != TaxiNodeKind.Runway) continue;
                var r = ground.Runways.FirstOrDefault(r => r.Id == nodes[n].Runway);
                if (r is not { Surface: SiteSurface.Paved }) continue;
                var line = ground.LineFrom(i, n);
                double outward = nodes[n].At.HeadingTo(PathLine.Walk(line, Math.Min(60, SiteGeometry.Length(line))).At);
                foreach (var end in new[] { r.A, r.B })
                {
                    double turn = (SiteGeometry.Normalize(outward - end.Heading) + 180) % 360 - 180;
                    if (Math.Abs(turn) is > 100 or < 5) continue;
                    var f = RunwayMarkings.Frame(end);
                    double along = SiteGeometry.Dot(nodes[n].At - end.At, f.Ahead) - 60;
                    if (along < 300) continue;   // nobody has landed and slowed down yet
                    int side = Math.Sign(turn);
                    Place(plan, ground, f.At(along, side * r.Width / 2), new SitePoint(f.Ahead.Y, -f.Ahead.X) * side, end.Heading,
                        [new(SignLook.Direction, WithArrow(edges[i].Ref, turn))], 0.9, edges[i].Provenance);
                }
            }
        }
    }

    /// <summary>Where taxiways of different names meet: the one rolled on in black, the others with their arrows, before the junction.</summary>
    private static void Junctions(AirfieldPlan plan, AirfieldGround ground)
    {
        var (nodes, edges) = (ground.Site.Taxi.Nodes, ground.Site.Taxi.Edges);
        var at = new List<int>[nodes.Count];
        for (int i = 0; i < nodes.Count; i++) at[i] = new();
        for (int i = 0; i < edges.Count; i++)
            if (edges[i].Kind is TaxiEdgeKind.Taxiway or TaxiEdgeKind.Taxilane && edges[i].A != edges[i].B) { at[edges[i].A].Add(i); at[edges[i].B].Add(i); }
        for (int n = 0; n < nodes.Count; n++)
        {
            if (nodes[n].Kind != TaxiNodeKind.Point || at[n].Count < 3) continue;
            foreach (int from in at[n])
            {
                var e = edges[from];
                double length = SiteGeometry.Length(ground.Lines[from]);
                if (e.Kind != TaxiEdgeKind.Taxiway || length < 35 || !SignText.IsTaxiway(e.Ref)) continue;
                double ahead = SiteGeometry.Normalize(ground.HeadingFrom(from, n) + 180);
                var ways = new List<(string Name, double Turn)>();
                foreach (int to in at[n])
                {
                    if (to == from || !SignText.IsTaxiway(edges[to].Ref)) continue;
                    double turn = (SiteGeometry.Normalize(ground.HeadingFrom(to, n) - ahead) + 180) % 360 - 180;
                    if (Math.Abs(turn) > 150 || (edges[to].Ref == e.Ref && Math.Abs(turn) < 30) || ways.Any(w => w.Name == edges[to].Ref && Arrow(w.Turn) == Arrow(turn))) continue;
                    ways.Add((edges[to].Ref, turn));
                }
                if (!ways.Any(w => w.Name != e.Ref)) continue;
                var here = new SignPanel(SignLook.Location, e.Ref);
                SignPanel[] panels = [.. ways.Where(w => w.Turn < 0).OrderBy(w => w.Turn).Select(w => new SignPanel(SignLook.Direction, WithArrow(w.Name, w.Turn))), here,
                    .. ways.Where(w => w.Turn >= 0).OrderBy(w => w.Turn).Select(w => new SignPanel(SignLook.Direction, WithArrow(w.Name, w.Turn)))];
                var (p, away) = PathLine.Walk(ground.LineFrom(from, n), Math.Min(length - 5, 40 + e.Width / 2));
                double heading = SiteGeometry.Normalize(away + 180);
                var u = SitePoint.Dir(heading);
                var left = new SitePoint(-u.Y, u.X);
                if (!Place(plan, ground, p + left * (e.Width / 2), left, heading, panels, 0.9, e.Provenance))
                    Place(plan, ground, p - left * (e.Width / 2), left * -1, heading, panels, 0.9, e.Provenance);
            }
        }
    }
}
