using Godot;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Airfield;

/// <summary>Where an apron's floodlights stand and their colour, by rule: plain .NET, for the tests. The rest is in Look.</summary>
public static partial class ApronFloods
{
    /// <summary>As a camera set for daylight has them (Zurich's night photos): sodium lamps, and LEDs of 3000 to 4000 K.</summary>
    public static readonly Color Sodium = new(1f, 0.72f, 0.40f), Led = new(1f, 0.82f, 0.62f);
    /// <summary>
    /// Whether an airport's lamps are LEDs of 4000 K by now, by whether it takes wide-bodies: Zurich changed its stands' lamps to them by 2025 (the
    /// photos of 2018 are orange still). The smaller ones keep sodium.
    /// </summary>
    public static bool Changed(AirportSite site) => site.Stands.Any(s => s.Size >= AircraftCode.E && (s.Use is ApronUse.Passenger or ApronUse.Cargo));
    public static Color ColourOf(AirportSite site) => Changed(site) ? Led : Sodium;

    private const double Ahead = 48, Apart = 40, Reach = 50, RoofPost = 5, Lowest = 13;

    /// <summary>Roof posts for the stands no mast stands before: the place in the wall, the heading they light toward, the building's outline and height.</summary>
    public static List<(SitePoint At, double Heading, SiteArea Building, double Height)> Roofs(AirportSite site, IReadOnlyList<FloodMast> masts)
    {
        var roofs = new List<(SitePoint At, double Heading, SiteArea Building, double Height)>();
        var buildings = site.Terminals.Select(t => (t.Outline, t.Height)).Concat(site.Buildings.Where(b => b.Role != BuildingRole.Tower).Select(b => (b.Outline, b.Height)))
            .Where(b => b.Outline.Outer.Count >= 3).ToList();
        foreach (var s in site.Stands)
        {
            if (s.Size < AircraftCode.C || s.Use is not (ApronUse.Passenger or ApronUse.Cargo)) continue;
            var u = SitePoint.Dir(s.Heading);
            var nose = s.At + u * ApronMarkings.Aircraft(s.Size).Nose;
            if (masts.Any(m => m.At.DistanceTo(nose) < Reach)) continue;
            for (double d = 0; d <= Ahead; d++)
            {
                var p = nose + u * d;
                int at = buildings.FindIndex(b => SiteGeometry.Contains(b.Outline, p));
                if (at < 0) continue;
                p += u * 1.2;   // on the roof, not on its edge
                if (!roofs.Exists(r => r.At.DistanceTo(p) < Apart))
                    roofs.Add((p, SiteGeometry.Normalize(s.Heading + 180), buildings[at].Outline, buildings[at].Height > 3 ? buildings[at].Height : 8));
                break;
            }
        }
        return roofs;
    }
}
