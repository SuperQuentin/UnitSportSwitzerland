using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Airfield;

/// <summary>An apron laid in concrete slabs.</summary>
/// <param name="Axis">The heading its slabs lie along, 0 to 90 degrees: most of its stands'.</param>
/// <param name="Not">What cuts it out: buildings, runways, the aprons laid before it.</param>
public sealed record SlabField(SiteArea Area, double Axis, int Seed, IReadOnlyList<SiteArea> Not);

/// <summary>What wheels and aircraft leave on the ground; the numbers are <c>real_apron_wear.gdshader</c>'s.</summary>
public enum WearKind { Rolled = 0, Touchdown = 1, Stand = 2 }

/// <param name="Line">The way it runs; a stand's from the nose wheel back.</param>
/// <param name="Track">Between the main wheels, m.</param>
/// <param name="Strength">How much of it there is, to 1.</param>
public sealed record WearBand(WearKind Kind, SitePoint[] Line, double Width, double Track, double Strength);

/// <summary>
/// What an airport's paved ground is made of and how worn, for the realistic styles (#3366): by rule from its network, no airport named.
/// Aprons where airliners stand are concrete slabs, all else stays the ground's asphalt. Rubber lies where they roll and touch down.
/// </summary>
public static class ApronSurface
{
    /// <summary>Between the main wheels of the largest aircraft of a code letter, m.</summary>
    public static double TrackOf(AircraftCode size) => size switch
    {
        AircraftCode.A => 3, AircraftCode.B => 4.5, AircraftCode.C => 7.6, AircraftCode.D => 9.3, AircraftCode.E => 10.7, _ => 12.5,
    };

    public static List<SlabField> Slabs(AirportSite site)
    {
        var fields = new List<SlabField>();
        var cut = site.Terminals.Select(t => t.Outline).Concat(site.Buildings.Select(b => b.Outline)).Where(o => o.Outer.Count >= 3).ToList();
        cut.AddRange(site.Runways.Where(r => r.Length > 50 && r.Width > 5).Select(r => Strip(r.A.At, r.B.At, r.Width)));
        foreach (var apron in site.Aprons.Where(a => a.Area.Outer.Count >= 3).OrderByDescending(a => SiteGeometry.AreaOf(a.Area)).ThenBy(a => a.Id, StringComparer.Ordinal))
        {
            var stands = site.Stands.Where(s => s.Size >= AircraftCode.C && s.Use is ApronUse.Passenger or ApronUse.Cargo && s.Apron == apron.Id).ToList();
            if (stands.Count == 0) continue;
            // the mean of what repeats every quarter turn
            double x = 0, y = 0;
            foreach (var s in stands) { double a = s.Heading * Math.PI / 45; x += Math.Cos(a); y += Math.Sin(a); }
            double axis = Math.Sqrt(x * x + y * y) < 1e-6 ? 0 : (Math.Atan2(y, x) * 45 / Math.PI + 90) % 90;
            fields.Add(new(apron.Area, axis, fields.Count, cut.ToList()));
            cut.Add(apron.Area);
        }
        return fields;
    }

    public static List<WearBand> Wear(AirportSite site)
    {
        var bands = new List<WearBand>();
        var nodes = site.Taxi.Nodes;
        foreach (var e in site.Taxi.Edges)
        {
            if (e.Kind == TaxiEdgeKind.Runway || e.Code < AircraftCode.B) continue;
            var line = PathLine.Clean([nodes[e.A].At, .. e.Via, nodes[e.B].At]);
            if (line.Length < 2) continue;
            // most of what rolls anywhere is a code C, whatever the pavement would take
            double track = TrackOf(e.Code > AircraftCode.C ? AircraftCode.C : e.Code);
            bands.Add(new(WearKind.Rolled, line, track + 5, track, e.Kind switch { TaxiEdgeKind.LeadIn => 1, TaxiEdgeKind.Taxilane => 0.8, _ => 0.6 }));
        }
        foreach (var r in site.Runways.Where(r => r is { Surface: SiteSurface.Paved, CodeNumber: >= 3 } && r.Length > 1200))
            foreach (var (end, other) in new[] { (r.A, r.B), (r.B, r.A) })
            {
                var way = (other.At - end.At) * (1 / r.Length);
                double run = Math.Min(1000, end.Threshold.DistanceTo(other.Threshold) * 0.45);
                bands.Add(new(WearKind.Touchdown, [end.Threshold + way * 60, end.Threshold + way * run], Math.Min(r.Width - 4, 30), TrackOf(AircraftCode.C), r.CodeNumber == 4 ? 1 : 0.6));
            }
        foreach (var s in site.Stands.Where(s => s.Size >= AircraftCode.C && s.Use != ApronUse.General))
        {
            double k = TrackOf(s.Size) / TrackOf(AircraftCode.C);
            var back = SitePoint.Dir(s.Heading) * -1;
            bands.Add(new(WearKind.Stand, [s.At + back * (-3 * k), s.At + back * (24 * k)], 22 * k, TrackOf(s.Size), 1));
        }
        return bands;
    }

    private static SiteArea Strip(SitePoint a, SitePoint b, double width)
    {
        var way = (b - a) * (1 / a.DistanceTo(b));
        var side = new SitePoint(way.Y, -way.X) * (width / 2);
        return new() { Outer = [a + side, b + side, b - side, a - side] };
    }

    /// <summary>Metres from a point to an area's edge, positive inside it.</summary>
    public static double Inside(SiteArea area, SitePoint p)
    {
        double d = SiteGeometry.NearestOnRing(area.Outer, p).Distance;
        foreach (var hole in area.Holes) if (hole.Count >= 3) d = Math.Min(d, SiteGeometry.NearestOnRing(hole, p).Distance);
        return SiteGeometry.Contains(area, p) ? d : -d;
    }
}
