using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Airfield;

/// <summary>
/// The windsocks, the control tower's cab and the fire station's bays: on the mapped buildings, and by rule where none is mapped at an
/// airport with an instrument runway and a terminal.
/// </summary>
public static class AirfieldBuildings
{
    /// <summary>A mapped tower no lower than this is a tower; a lower one is the building a shaft stands on.</summary>
    public const double LowestTower = 12;
    /// <summary>A cab goes round a mapped top no wider than this, else it stands on its roof.</summary>
    public const double WidestCab = 14;

    public static void Add(AirfieldPlan plan, AirfieldGround ground)
    {
        Windsocks(plan, ground);
        var site = ground.Site;
        bool served = site.Terminals.Count > 0 && ground.Runways.Any(r => r.Surface == SiteSurface.Paved && r.Approach != RunwayApproach.Visual);
        for (int i = 0; i < site.Buildings.Count; i++)
        {
            var b = site.Buildings[i];
            if (b.Outline.Outer.Count < 3) continue;
            if (b.Role == BuildingRole.Tower) plan.Towers.Add(Tower(ground, b, i));
            else if (b.Role == BuildingRole.FireStation && Station(ground, b, i) is { } s) plan.FireStations.Add(s);
        }
        if (served && plan.FireStations.Count == 0 && FreeStation(plan, ground) is { } free) plan.FireStations.Add(free);
        if (served && plan.Towers.Count == 0 && FreeTower(plan, ground) is { } tower) plan.Towers.Add(tower);
    }

    /// <summary>The middle of the airport's main runway: what a tower and a fire station look at.</summary>
    private static SitePoint Middle(AirfieldGround ground, SitePoint otherwise) =>
        ground.Runways.Count == 0 ? otherwise : (ground.Runways[0].A.At + ground.Runways[0].B.At) * 0.5;

    // ---- windsocks ----

    private static void Windsocks(AirfieldPlan plan, AirfieldGround ground)
    {
        foreach (var r in ground.Runways)
            foreach (var (end, far) in new[] { (r.A, r.B), (r.B, r.A) })
            {
                var f = RunwayMarkings.Frame(end);
                double at = end.At.DistanceTo(end.Threshold) + Math.Min(AirfieldNorms.AimingPoint(AirfieldNorms.Landing(end, far), r.Width).At, r.Length * 0.25);
                double off = r.CodeNumber >= 3 ? 75 : 40;
                SitePoint? spot = null;
                foreach (double shift in (double[])[0, 60, -60, 120])
                    foreach (double extra in (double[])[0, 25])
                        foreach (int s in (int[])[1, -1])   // the PAPI is on the left
                        {
                            var p = f.At(at + shift, s * (r.Width / 2 + off + extra));
                            if (spot == null && !ground.Paved(p, 12) && !ground.InBuilding(p, 15) && ground.Runways.All(o => o == r || !AirfieldGround.InRunway(o, p, 40))) spot = p;
                        }
                if (spot is { } w && !plan.Windsocks.Any(o => o.At.DistanceTo(w) < 400)) plan.Windsocks.Add(new(w, plan.Windsocks.Count == 0));
            }
    }

    // ---- the tower ----

    /// <summary>The height an eye needs to look down on the farthest threshold at 0.8 degrees, and what a tower costs: 12 to 60 m.</summary>
    public static double EyeHeight(AirfieldGround ground, SitePoint at)
    {
        double farthest = ground.Runways.Where(r => r.Surface == SiteSurface.Paved).SelectMany(r => new[] { r.A.Threshold, r.B.Threshold }).Select(at.DistanceTo).DefaultIfEmpty(0).Max();
        return Math.Clamp(farthest * Math.Tan(0.8 * Math.PI / 180), 12, 60);
    }

    private static TowerPlan Tower(AirfieldGround ground, SiteBuilding b, int index)
    {
        var at = SiteGeometry.Centroid(b.Outline.Outer);
        double radius = b.Outline.Outer.Max(p => p.DistanceTo(at)), heading = at.HeadingTo(Middle(ground, at + new SitePoint(0, 1)));
        if (b.Height >= LowestTower && radius <= WidestCab)
            return new(at, heading, 0, b.Height, b.Height, Math.Max(radius + 0.4, 3.5), index, b.Provenance);   // on the mapped top: one can stand in it (#2642)
        // a point surely over the building, not in the hollow of an L
        if (!SiteGeometry.Contains(b.Outline, at)) at = b.Outline.Outer.Select(p => p + (at - p) * 0.05).FirstOrDefault(p => SiteGeometry.Contains(b.Outline, p), at);
        double room = SiteGeometry.NearestOnRing(b.Outline.Outer, at).Distance;
        double shaft = Math.Clamp(room * 0.7, 2.2, 3.5);
        return new(at, heading, shaft, b.Height, Math.Max(b.Height + 5, EyeHeight(ground, at) - 1.5), shaft + 1.8, index, Provenance.Inferred);
    }

    // ---- the fire station ----

    private static FireStationPlan? Station(AirfieldGround ground, SiteBuilding b, int index)
    {
        var ring = b.Outline.Outer;
        var middle = Middle(ground, SiteGeometry.Centroid(ring));
        var best = (Score: 0.0, At: default(SitePoint), Heading: 0.0, Length: 0.0);
        for (int i = 0; i < ring.Count; i++)
        {
            var (p, q) = (ring[i], ring[(i + 1) % ring.Count]);
            double length = p.DistanceTo(q), outward = SiteGeometry.OutwardHeading(ring, i);
            if (length < 6) continue;
            var at = (p + q) * 0.5;
            // the longest wall that looks at the runway, with room before it
            double score = Math.Min(length, 45) * (0.3 + Math.Cos(SiteGeometry.AngleBetween(outward, at.HeadingTo(middle)) * Math.PI / 180));
            if (ground.InBuilding(at + SitePoint.Dir(outward) * 6)) score *= 0.2;
            if (score > best.Score) best = (score, at, outward, length);
        }
        if (best.Score <= 0) return null;
        int bays = Math.Clamp((int)((best.Length - 1) / 5.2), 1, 6);
        return new(best.At, best.Heading, bays, best.Length, 0, b.Height, index, b.Provenance);
    }

    private const double StationWidth = 30, StationDepth = 16, StationHeight = 7.5;

    private static FireStationPlan? FreeStation(AirfieldPlan plan, AirfieldGround ground)
    {
        var best = Spots(plan, ground, StationWidth, StationDepth, 14);
        return best is { } s ? new(s.At, s.Heading, 4, StationWidth, StationDepth, StationHeight, -1, Provenance.Inferred) : null;
    }

    private static TowerPlan? FreeTower(AirfieldPlan plan, AirfieldGround ground)
    {
        if (Spots(plan, ground, 12, 12, 10) is not { } s) return null;
        var at = s.At - SitePoint.Dir(s.Heading) * 6;
        return new(at, s.Heading, 3.2, 0, EyeHeight(ground, at) - 1.5, 5, -1, Provenance.Inferred);
    }

    /// <summary>
    /// The free place for a building beside an apron, its front <paramref name="off"/> metres from the pavement, nearest the main runway's
    /// middle: the middle of its front, and the way it looks.
    /// </summary>
    private static (SitePoint At, double Heading)? Spots(AirfieldPlan plan, AirfieldGround ground, double width, double depth, double off)
    {
        var site = ground.Site;
        var middle = Middle(ground, default);
        (SitePoint, double)? best = null;
        double nearest = double.MaxValue;
        bool Clear(SitePoint p) => !ground.Paved(p, 6) && !ground.InBuilding(p, 8) && !ground.OnRunway(p, 130)
            && !site.Landside.CarParks.Any(c => c.Area.Outer.Count >= 3 && SiteGeometry.InRing(c.Area.Outer, p))
            && !site.Landside.Kerbs.Any(k => k.Line.Count > 1 && SiteGeometry.NearestOnLine(k.Line, p).Distance < 12)
            && !plan.Masts.Any(m => m.At.DistanceTo(p) < 6) && !plan.FireStations.Any(o => o.At.DistanceTo(p) < 40)
            && (site.Boundary.Outer.Count < 3 || SiteGeometry.InRing(site.Boundary.Outer, p));
        foreach (var apron in site.Aprons)
        {
            var ring = apron.Area.Outer;
            for (int i = 0; i < ring.Count; i++)
            {
                var (p, q) = (ring[i], ring[(i + 1) % ring.Count]);
                double length = p.DistanceTo(q), outward = SiteGeometry.OutwardHeading(ring, i);
                var (o, along) = (SitePoint.Dir(outward), (q - p) * (1 / Math.Max(length, 1e-6)));
                for (double d = width / 2; d <= length - width / 2; d += 10)
                {
                    var front = p + along * d + o * off;
                    if (front.DistanceTo(middle) >= nearest) continue;
                    bool free = true;
                    for (int x = -2; x <= 2 && free; x++)
                        for (int y = 0; y <= 2 && free; y++) free = Clear(front + along * (x * width / 4) + o * (y * depth / 2));
                    if (free) (best, nearest) = ((front, SiteGeometry.Normalize(outward + 180)), front.DistanceTo(middle));
                }
            }
        }
        return best;
    }
}
