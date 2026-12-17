using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Network;

namespace UnitSport.Tools.RoadGen.Rewrite;

/// <summary>
/// An Ontario freeway's ramp and guide signs (#2488), placed on a block under <see cref="SignSet.OntarioOtm"/> from what the
/// ramp planner built (<see cref="RampPlanner.ExitLane"/>) and from the ramps' ends at their crossroads. Sources: OTM Book 5
/// (Dec 2021) for the regulatory signs, Book 8 (May 2010) for the guide signs; docs/notes/tools/ontario-motorway.md.
/// <list type="bullet">
/// <item>at each exit: the advance guide sign (G100, Book 8 Fig 2.1 p. 13: 1 km before the painted gore, nearer where the
/// freeway is shorter), right of the shoulder; the EXIT sign (G121/G122, p. 35-37: 3 m past the physical gore, in it); on the
/// back of the EXIT's post, facing wrong-way traffic, DO NOT ENTER / WRONG WAY (Rb-20, Book 5 p. 100-101);</item>
/// <item>at each off-ramp's end at its crossroad: the oversize ONE WAY (Rb-21, p. 94-95), double-sided, on the ramp's right
/// facing the crossroad's two ways; DO NOT ENTER (Rb-19 900 mm, p. 97-98) on the ramp's left at its mouth facing the
/// crossroad, and again about 30 m inside.</item>
/// </list>
/// Not placed (the PR lists them): the ramp's advisory speed (Wa-32), the turn-off sign (G101), the crossroad's own guide signs,
/// the confirmation shield past an entrance.
/// </summary>
public static partial class TileRewriter
{
    /// <summary>The advance guide sign's distances before the painted gore, first that lands on the freeway (Book 8: 1 km).</summary>
    private static readonly double[] AdvanceAt = [1000, 800, 600, 400];

    /// <summary>The guide sign's clearance from the paved edge to its near post, and a ramp sign's from the ramp's edge (m).</summary>
    private const double GuideSignOut = 3.0, RampSignOut = 1.5;

    /// <summary>The EXIT sign past the physical gore (Book 8: 3 m), the second DO NOT ENTER inside an off-ramp (Book 5: about 30 m).</summary>
    private const double ExitPastGore = 3, DoNotEnterInside = 30, MouthIn = 4;

    /// <summary>A ramp end this near a high-speed line joins the freeway: no crossroad's signs there.</summary>
    private const double FreewayNear = 60;

    private static void PlaceOntarioRampSigns(List<RoadSegment> segments, List<RampPlanner.ExitLane> exits, List<RoadPointProp> props,
        List<string> names, StreetLookStats stats)
    {
        double west = Plane.West(BlockFrame.Lines);
        void Add(byte variant, PropFlags flags, double x, double y, double z, double fx, double fz) =>
            // heading about +Y, 0 = facing -Z: the front looks along (fx, fz) in the frame (x east, z south)
            props.Add(new RoadPointProp(PointPropType.OtmSign, variant, flags, (float)x, (float)y, (float)z, (float)Math.Atan2(-fx, -fz), OtmSigns.Height(variant)));

        var freeways = segments.Where(s => RoadCrossSection.IsHighSpeed(s.Class) && s.Class != RoadClass.Ramp && s.PointCount >= 2).ToList();   // (a ramp is high-speed too)
        foreach (var e in exits)
        {
            double fx = e.Fx, fz = e.Fz, nx = e.Nx, nz = e.Nz;
            // the EXIT sign in the gore, its back DO NOT ENTER / WRONG WAY
            double gx = e.P.X + fx * ExitPastGore, gz = e.P.Z + fz * ExitPastGore;
            double gy = SignNearest(segments, gx, gz).Y;
            Add((byte)OtmSignKind.ExitGore, PropFlags.Solid, gx, gy, gz, -fx, -fz);
            Add((byte)OtmSignKind.WrongWay, PropFlags.None, gx + fx * 0.12, gy, gz + fz * 0.12, fx, fz);
            stats.RampSigns += 2;

            // the advance guide sign, right of the carriageway the exit leaves
            int number = (int)Math.Round((west + e.G.X) / 1000.0) % 1000;
            foreach (double d in AdvanceAt)
            {
                double cx = e.G.X - fx * d, cz = e.G.Z - fz * d;
                var at = SignNearest(freeways, cx, cz, fx, fz);
                if (at.Segment is not { } seg || at.Dist > seg.Width * 0.5 + 1) continue;
                double off = seg.Width * 0.5 + GuideSignOut + OtmSigns.GuideWidth * 0.5;
                // the carriageway's right there: its own travel turned right
                double rx = -at.Dz, rz = at.Dx;
                names.Add(string.Create(CultureInfo.InvariantCulture, $"401\nEXIT {number}\nRegional Rd {number % 100}"));
                Add((byte)OtmSignKind.Guide400, OtmSigns.Named(PropFlags.Solid, names.Count - 1), at.X + rx * off, at.Y, at.Z + rz * off, -at.Dx, -at.Dz);
                stats.GuideSigns++;
                break;
            }
        }

        // the off-ramps' ends at their crossroads
        foreach (var ramp in segments)
        {
            if (ramp.Class != RoadClass.Ramp || ramp.Attributes.OneWay == 0 || ramp.PointCount < 2) continue;
            var pts = SignPoints(ramp);
            if (ramp.Attributes.OneWay < 0) pts.Reverse();
            var end = pts[^1];
            // a ramp going on (its next piece), or joining the freeway: not an end at a crossroad
            if (segments.Any(s => s != ramp && s.PointCount >= 2 && (SignNear(SignPoints(s)[0], end, 0.5) || SignNear(SignPoints(s)[^1], end, 0.5)))) continue;
            if (freeways.Any(s => SignNearest([s], end.X, end.Z).Dist < FreewayNear)) continue;
            if (!segments.Any(s => s.Class != RoadClass.Ramp && !RoadCrossSection.IsHighSpeed(s.Class) && SignNearest([s], end.X, end.Z).Dist < 40)) continue;
            var (dx, dz) = SignDirection(pts[^2], end);
            double rx = -dz, rz = dx, half = ramp.Width * 0.5;
            (double X, double Y, double Z) Back(double d, double side) => (end.X - dx * d + rx * side, end.Y, end.Z - dz * d + rz * side);
            var dne = (byte)OtmSignKind.DoNotEnter;
            var m = Back(MouthIn, -(half + RampSignOut));
            Add(dne, PropFlags.Solid, m.X, m.Y, m.Z, dx, dz);
            stats.RampSigns++;
            if (SignLength(pts) > DoNotEnterInside + 10)
            {
                var inside = Back(DoNotEnterInside, -(half + RampSignOut));
                Add(dne, PropFlags.Solid, inside.X, SignNearest([ramp], inside.X, inside.Z).Y, inside.Z, dx, dz);
                stats.RampSigns++;
            }
            // ONE WAY both ways along the crossroad, back to back on the ramp's right
            var o = Back(MouthIn, half + RampSignOut);
            foreach (int side in (ReadOnlySpan<int>)[1, -1])
            {
                double ffx = rx * side, ffz = rz * side;
                var v = (byte)OneWayArrow(ffx, ffz, dx, dz);
                Add(v, side == 1 ? PropFlags.Solid : PropFlags.None, o.X + ffx * 0.06, o.Y, o.Z + ffz * 0.06, ffx, ffz);
                stats.RampSigns++;
            }
        }
    }

    private static List<(double X, double Y, double Z)> SignPoints(RoadSegment s)
    {
        var list = new List<(double X, double Y, double Z)>(s.PointCount);
        for (int i = 0; i < s.PointCount; i++) list.Add((s.Points[3 * i], s.Points[3 * i + 1], s.Points[3 * i + 2]));
        return list;
    }

    private static bool SignNear((double X, double Y, double Z) a, (double X, double Y, double Z) b, double r) =>
        (a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z) < r * r;

    private static (double Dx, double Dz) SignDirection((double X, double Y, double Z) a, (double X, double Y, double Z) b)
    {
        double dx = b.X - a.X, dz = b.Z - a.Z, l = Math.Max(1e-9, Math.Sqrt(dx * dx + dz * dz));
        return (dx / l, dz / l);
    }

    private static double SignLength(List<(double X, double Y, double Z)> pts) =>
        pts.Zip(pts.Skip(1), (a, b) => Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z))).Sum();

    /// <summary>
    /// The nearest point on these lines to (x, z) in plan, its height, its line's travel there (along the drawing, turned for a
    /// one-way drawn against its traffic) and the line; with a wanted travel, only lines running within 30 degrees of it.
    /// </summary>
    private static (double X, double Y, double Z, double Dist, double Dx, double Dz, RoadSegment? Segment) SignNearest(IEnumerable<RoadSegment> lines,
        double x, double z, double wantX = 0, double wantZ = 0)
    {
        (double X, double Y, double Z, double Dist, double Dx, double Dz, RoadSegment? Segment) best = (x, 0, z, double.MaxValue, 0, 0, null);
        foreach (var s in lines)
        {
            var p = SignPoints(s);
            double sign = s.Attributes.OneWay < 0 ? -1 : 1;
            for (int i = 1; i < p.Count; i++)
            {
                var (a, b) = (p[i - 1], p[i]);
                double ex = b.X - a.X, ez = b.Z - a.Z, l2 = ex * ex + ez * ez;
                if (l2 < 1e-9) continue;
                double l = Math.Sqrt(l2), dx = ex / l * sign, dz = ez / l * sign;
                if ((wantX != 0 || wantZ != 0) && dx * wantX + dz * wantZ < 0.866) continue;
                double t = Math.Clamp(((x - a.X) * ex + (z - a.Z) * ez) / l2, 0, 1);
                double px = a.X + ex * t, pz = a.Z + ez * t, d = Math.Sqrt((x - px) * (x - px) + (z - pz) * (z - pz));
                if (d < best.Dist) best = (px, a.Y + (b.Y - a.Y) * t, pz, d, dx, dz, s);
            }
        }
        return best;
    }
}
