using Godot;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Airfield;

/// <summary>A floodlight of an apron in the realistic styles: its foot, its lamps toward <c>-Z</c> and <paramref name="Height"/> above it.</summary>
/// <param name="Roof">The roof it stands on above the foot, m; 0 for a mast of its own.</param>
public readonly record struct ApronFlood(Transform3D At, float Height, float Roof);

/// <summary>
/// An apron's light at night in the realistic styles (#3366): every airliner's stand is lit as the photos show, from the masts of
/// the plan and, where none has room before a terminal, from a post on its roof. <see cref="Pool"/> is their light on the ground far off, by the
/// very sum Godot's spot light makes, so that the few real lights near the eye (<see cref="AirfieldStanding"/>) take over from it unseen.
/// </summary>
public static class ApronFloods
{
    public const float Range = 110, Angle = 64, Tilt = 0.72f, Energy = 42, Decay = 1;
    public static readonly Color Sodium = new(1f, 0.80f, 0.50f), Led = new(1f, 0.93f, 0.82f);
    /// <summary>
    /// Whether an airport's lamps are LEDs of 4000 K by now, by whether it takes wide-bodies: Zurich changed its stands' lamps to them by 2025 (the
    /// photos of 2018 are orange still). The smaller ones keep sodium.
    /// </summary>
    public static bool Changed(AirportSite site) => site.Stands.Any(s => s.Size >= AircraftCode.E && (s.Use is ApronUse.Passenger or ApronUse.Cargo));
    public static Color ColourOf(AirportSite site) => Changed(site) ? Led : Sodium;

    /// <summary>Before the lamps, so that a mast does not stand in its own light.</summary>
    public static readonly Vector3 Out = new(0, 0, -0.9f);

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

    public static List<ApronFlood> Of(AirfieldMeshes made, AirfieldSurvey ground)
    {
        var all = made.Masts.Select(m => new ApronFlood(m.At, m.Height, 0)).ToList();
        foreach (var r in Roofs(made.Site, made.Plan.Masts))
        {
            // a building stands on the lowest ground round it
            var foot = ground.At(r.At) with { Y = r.Building.Outer.Min(p => ground.At(p).Y) };
            all.Add(new(PropBuilder.Stand(foot, r.Heading), (float)Math.Max(r.Height + RoofPost, Lowest), (float)r.Height));
        }
        return all;
    }

    // ---- far off ----

    private const int Across = 12, Deep = 11;
    private const double Wide = 84, Behind = 8, Far = 102;

    /// <summary>Their light on the ground. UV metres to the right and ahead of a lamp, UV2 the lamp's height above this ground and its number.</summary>
    public static ApronSheet.Data? Pool(IReadOnlyList<ApronFlood> floods, AirfieldSurvey ground)
    {
        if (floods.Count == 0) return null;
        var (v, uv, uv2, idx) = (new List<Vector3>(), new List<Vector2>(), new List<Vector2>(), new List<int>());
        for (int k = 0; k < floods.Count; k++)
        {
            var f = floods[k];
            // nothing of a roof's light falls under the roof
            double from = f.Roof > 0 ? 1.5 : -Behind;
            float lamp = f.At.Origin.Y + f.Height;
            int start = v.Count;
            for (int j = 0; j <= Deep; j++)
                for (int i = 0; i <= Across; i++)
                {
                    double x = Wide * (2.0 * i / Across - 1), y = from + (Far - from) * j / Deep;
                    var flat = f.At * new Vector3((float)x, 0, (float)-y);
                    var p = ground.At(new SitePoint(flat.X, -flat.Z), 0.05);
                    v.Add(p); uv.Add(new((float)x, (float)y)); uv2.Add(new(lamp - p.Y, k));
                }
            for (int j = 0; j < Deep; j++)
                for (int i = 0; i < Across; i++)
                {
                    int a = start + j * (Across + 1) + i;
                    idx.AddRange([a, a + Across + 1, a + Across + 2, a, a + Across + 2, a + 1]);
                }
        }
        return new(v.ToArray(), Enumerable.Repeat(Colors.White, v.Count).ToArray(), uv.ToArray(), uv2.ToArray(), idx.ToArray());
    }

    /// <summary>The lamps themselves as points seen from afar, as the airfield's other lights (<c>airfield_light.gdshader</c>).</summary>
    public static AirfieldMeshes.LightData Lamps(IReadOnlyList<ApronFlood> floods, Color colour)
    {
        var (v, n, c, uv, uv2, idx) = (new List<Vector3>(), new List<Vector3>(), new List<Color>(), new List<Vector2>(), new List<Vector2>(), new List<int>());
        foreach (var f in floods)
        {
            int k = v.Count;
            for (int i = 0; i < 4; i++)
            {
                v.Add(f.At * new Vector3(0, f.Height - 0.4f, -0.7f)); n.Add(f.At.Basis * new Vector3(0, -0.35f, -0.94f));
                c.Add(colour with { A = 0 }); uv2.Add(Vector2.Zero); uv.Add(new(i is 0 or 3 ? -1 : 1, i < 2 ? -1 : 1));
            }
            idx.AddRange([k, k + 1, k + 2, k, k + 2, k + 3]);
        }
        return new(v.ToArray(), n.ToArray(), c.ToArray(), uv.ToArray(), uv2.ToArray(), idx.ToArray());
    }
}
