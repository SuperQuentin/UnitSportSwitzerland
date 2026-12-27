namespace UnitSport.Tools.Preprocessor;

/// <summary>A building footprint (swissTLM3D <c>tlm_bauten_gebaeude_footprint</c>): the exterior ring, counter-clockwise, no repeated last vertex, LV95.</summary>
public sealed class RangeBuilding
{
    public string Id { get; }
    public string Kind { get; }
    /// <summary><c>nutzung</c> says Schiessstand: swissTLM3D itself maps it as a shooting building.</summary>
    public bool Range { get; }
    public string Name { get; }
    public double[] E { get; }
    public double[] N { get; }
    public double[] Z { get; }
    public double MinE { get; }
    public double MaxE { get; }
    public double MinN { get; }
    public double MaxN { get; }

    public RangeBuilding(string id, string kind, bool range, string name, double[] e, double[] n, double[] z)
    {
        // an open ring, counter-clockwise: the outward normal of an edge is then on its right
        int count = e.Length > 1 && e[0] == e[^1] && n[0] == n[^1] ? e.Length - 1 : e.Length;
        double area = 0;
        for (int i = 0; i < count; i++)
        {
            int j = (i + 1) % count;
            area += e[i] * n[j] - e[j] * n[i];
        }
        (Id, Kind, Range, Name) = (id, kind, range, name);
        var order = Enumerable.Range(0, count);
        if (area < 0) order = order.Reverse();
        var idx = order.ToArray();
        E = idx.Select(i => e[i]).ToArray();
        N = idx.Select(i => n[i]).ToArray();
        Z = idx.Select(i => z[i]).ToArray();
        MinE = E.Min(); MaxE = E.Max(); MinN = N.Min(); MaxN = N.Max();
    }

    /// <summary>A building a firing line can be the front of: a house, an open hall, a roof on posts.</summary>
    public bool CanFire => Kind is "Gebaeude" or "Offenes Gebaeude" or "Flugdach" or "Historische Baute";

    public int Count => E.Length;
}

/// <summary>A target line: its two ends (LV95 E, N, LHN95 height).</summary>
public readonly record struct RangeLine(string Id, double AE, double AN, double AH, double BE, double BN, double BH)
{
    public double Length => Math.Sqrt((BE - AE) * (BE - AE) + (BN - AN) * (BN - AN));

    /// <summary>The same line turned by <paramref name="degrees"/> about its middle.</summary>
    public RangeLine Rotated(double degrees)
    {
        double me = (AE + BE) / 2, mn = (AN + BN) / 2, c = Math.Cos(degrees * Math.PI / 180), s = Math.Sin(degrees * Math.PI / 180);
        double hE = (BE - AE) / 2, hN = (BN - AN) / 2;
        return this with { AE = me - (hE * c - hN * s), AN = mn - (hE * s + hN * c), BE = me + (hE * c - hN * s), BN = mn + (hE * s + hN * c) };
    }
}

/// <summary>
/// A building's front edge facing a target line: <see cref="Side"/> +1 left of the line (first end to second), -1 right;
/// <see cref="Distance"/> the perpendicular distance of the edge from the line's middle of the overlap; the overlap runs
/// from <see cref="U0"/> to <see cref="U1"/> along the line (metres from its first end).
/// </summary>
public sealed record FiringCandidate(int Side, double Distance, double Overlap, double AngleDeg, RangeBuilding Building,
    double U0, double U1, double V0, double V1, double Z);

/// <summary>
/// Finds the firing house of a target line (#2407). swissTLM3D draws the targets and not where the shooters stand, so a
/// firing line is a building edge that <b>faces</b> the targets: its outward side looks at the line, it is parallel to it
/// within <see cref="MaxAngleDeg"/>, it overlaps the line's span by a real length, and nothing else stands between the
/// edge and the targets. Pure geometry, no I/O: the stage adds the evidence (a building mapped as a shooting range, OSM).
/// </summary>
public static class ShootingRangeMatcher
{
    public const double MaxAngleDeg = 15;

    /// <summary>The nearest a front edge may be to the line, m: the targets' own sheds and butts are nearer than this and never the firing house.</summary>
    public const double MinDistance = 5;

    /// <summary>The line of fire starts this far from the targets, so their butt and shelter do not block it.</summary>
    private const double ButtM = 3;

    /// <summary>The distances every Swiss range has, m; a site's name can list more (30, 100, 150...), which the stage then allows for its lines.</summary>
    public static readonly int[] Standard = [25, 50, 300];

    /// <summary>How far from a distance a front edge may lie, m: the covered firing positions' edge sits 1-2 m in front of the line (measured: note).</summary>
    public static double Tolerance(int distanceM) => distanceM <= 100 ? 4 : 12;

    /// <summary>
    /// Every front edge of <paramref name="near"/> facing the line on either side within <paramref name="maxDistance"/>, with a
    /// clear line of fire at the two ends and the middle of its overlap. Buildings that only block (tanks and the like are
    /// not passed in by the stage) still stop a line of fire.
    /// </summary>
    public static List<FiringCandidate> Candidates(RangeLine line, IReadOnlyList<RangeBuilding> near, double maxDistance = 420, double maxAngleDeg = MaxAngleDeg)
    {
        var found = new List<FiringCandidate>();
        double len = line.Length;
        if (len < 1) return found;
        double dE = (line.BE - line.AE) / len, dN = (line.BN - line.AN) / len;
        double cosMax = Math.Cos(maxAngleDeg * Math.PI / 180);
        foreach (int side in new[] { 1, -1 })
        {
            double mE = -dN * side, mN = dE * side;   // toward the firing side
            foreach (var b in near)
            {
                if (!b.CanFire) continue;
                for (int i = 0; i < b.Count; i++)
                {
                    int j = (i + 1) % b.Count;
                    double ex = b.E[j] - b.E[i], ey = b.N[j] - b.N[i], el = Math.Sqrt(ex * ex + ey * ey);
                    if (el < 1.5) continue;
                    double cosA = (ex * dE + ey * dN) / el;
                    if (Math.Abs(cosA) < cosMax) continue;
                    // the outward side (right of a counter-clockwise edge) must look at the line
                    if (-(ey * mE - ex * mN) / el < cosMax) continue;
                    double u1 = (b.E[i] - line.AE) * dE + (b.N[i] - line.AN) * dN, v1 = (b.E[i] - line.AE) * mE + (b.N[i] - line.AN) * mN;
                    double u2 = (b.E[j] - line.AE) * dE + (b.N[j] - line.AN) * dN, v2 = (b.E[j] - line.AE) * mE + (b.N[j] - line.AN) * mN;
                    double lo = Math.Max(0, Math.Min(u1, u2)), hi = Math.Min(len, Math.Max(u1, u2));
                    double overlap = hi - lo;
                    if (overlap < Math.Max(1.5, 0.5 * Math.Min(len, el))) continue;
                    double V(double u) => v1 + (v2 - v1) * (u - u1) / (u2 - u1);
                    double v0 = V(lo), v1e = V(hi);
                    double dist = (v0 + v1e) / 2;
                    if (dist < MinDistance || dist > maxDistance) continue;
                    if (Blocked(line, near, b, dE, dN, mE, mN, lo, hi, V)) continue;
                    found.Add(new FiringCandidate(side, dist, overlap, Math.Acos(Math.Min(1, Math.Abs(cosA))) * 180 / Math.PI, b, lo, hi, v0, v1e,
                        (b.Z[i] + b.Z[j]) / 2));
                }
            }
        }
        return found;
    }

    /// <summary>The best candidate for a distance: the closest edge within its tolerance, then the longest overlap.</summary>
    public static FiringCandidate? Best(IEnumerable<FiringCandidate> candidates, int distanceM) =>
        candidates.Where(c => Math.Abs(c.Distance - distanceM) <= Tolerance(distanceM))
            .OrderBy(c => Math.Abs(c.Distance - distanceM) / Tolerance(distanceM)).ThenByDescending(c => c.Overlap)
            .ThenBy(c => c.Building.Id, StringComparer.Ordinal).FirstOrDefault();

    /// <summary>How far from the picked edge's distance another edge of the facade may lie to belong to it, m: a stepped front (a porch, a recessed door) stays within 2-3 m.</summary>
    public const double FacadeDepth = 3;

    /// <summary>The gap between two pieces of facade that still makes them one, m: a doorway or a post between two bays; also the gap between two adjoining shooting buildings.</summary>
    public const double FacadeGap = 2;

    /// <summary>
    /// The stretch of the target line (metres from its first end) the picked building's front faces: the picked edge is one piece of a facade that real
    /// footprints split (steps, corners, a row of bays), so the union of every edge of the building (and of an adjoining shooting building of the facility)
    /// that faces the line the same way and lies within <see cref="FacadeDepth"/> of the picked edge's distance, grown from the picked edge across gaps
    /// of at most <see cref="FacadeGap"/>, clipped to the line. The cause of the short firing lines before: <see cref="Candidates"/> is per edge and
    /// the stage stored one edge's overlap (median 4.1 m at 300 m against a real 13.0 m).
    /// </summary>
    public static (double U0, double U1) Facade(RangeLine line, FiringCandidate c, IReadOnlyList<RangeBuilding> near, double maxAngleDeg = MaxAngleDeg)
    {
        double len = line.Length;
        double dE = (line.BE - line.AE) / len, dN = (line.BN - line.AN) / len;
        double mE = -dN * c.Side, mN = dE * c.Side;
        double cosMax = Math.Cos(maxAngleDeg * Math.PI / 180);
        var pieces = new List<(double Lo, double Hi)>();
        foreach (var b in near)
        {
            if (!b.CanFire) continue;
            if (!ReferenceEquals(b, c.Building) && !(b.Range && c.Building.Range && Gap(b, c.Building) <= FacadeGap)) continue;
            for (int i = 0; i < b.Count; i++)
            {
                int j = (i + 1) % b.Count;
                double ex = b.E[j] - b.E[i], ey = b.N[j] - b.N[i], el = Math.Sqrt(ex * ex + ey * ey);
                if (el < 0.3 || Math.Abs((ex * dE + ey * dN) / el) < cosMax || -(ey * mE - ex * mN) / el < cosMax) continue;
                double u1 = (b.E[i] - line.AE) * dE + (b.N[i] - line.AN) * dN, v1 = (b.E[i] - line.AE) * mE + (b.N[i] - line.AN) * mN;
                double u2 = (b.E[j] - line.AE) * dE + (b.N[j] - line.AN) * dN, v2 = (b.E[j] - line.AE) * mE + (b.N[j] - line.AN) * mN;
                double lo = Math.Max(0, Math.Min(u1, u2)), hi = Math.Min(len, Math.Max(u1, u2));
                if (hi <= lo || Math.Abs(u2 - u1) < 1e-9) continue;
                double v = v1 + (v2 - v1) * ((lo + hi) / 2 - u1) / (u2 - u1);
                if (Math.Abs(v - c.Distance) <= FacadeDepth) pieces.Add((lo, hi));
            }
        }
        double a = c.U0, z = c.U1;
        for (bool grew = true; grew;)
        {
            grew = false;
            foreach (var (lo, hi) in pieces)
                if (lo <= z + FacadeGap && hi >= a - FacadeGap && (lo < a || hi > z)) { a = Math.Min(a, lo); z = Math.Max(z, hi); grew = true; }
        }
        return (a, z);
    }

    /// <summary>The ends of the firing line at the nominal distance, on the side of the candidate: the overlap's two ends.</summary>
    public static ((double E, double N) A, (double E, double N) B) FiringEnds(RangeLine line, FiringCandidate c, int distanceM)
    {
        double len = line.Length, dE = (line.BE - line.AE) / len, dN = (line.BN - line.AN) / len;
        double mE = -dN * c.Side, mN = dE * c.Side;
        (double, double) At(double u) => (line.AE + u * dE + distanceM * mE, line.AN + u * dN + distanceM * mN);
        return (At(c.U0), At(c.U1));
    }

    private static bool Blocked(RangeLine line, IReadOnlyList<RangeBuilding> near, RangeBuilding front, double dE, double dN,
        double mE, double mN, double lo, double hi, Func<double, double> edgeV)
    {
        foreach (double u in new[] { lo, (lo + hi) / 2, hi })
        {
            double e0 = line.AE + u * dE + ButtM * mE, n0 = line.AN + u * dN + ButtM * mN;
            double vEnd = edgeV(u) - 0.3;
            if (vEnd <= ButtM) continue;
            double e1 = line.AE + u * dE + vEnd * mE, n1 = line.AN + u * dN + vEnd * mN;
            foreach (var b in near)
            {
                if (ReferenceEquals(b, front)) continue;
                if (b.MaxE < Math.Min(e0, e1) || b.MinE > Math.Max(e0, e1) || b.MaxN < Math.Min(n0, n1) || b.MinN > Math.Max(n0, n1)) continue;
                if (HitsPolygon(b, e0, n0, e1, n1) && Gap(front, b) > 0.5) return true;
            }
        }
        return false;
    }

    private static bool HitsPolygon(RangeBuilding b, double e0, double n0, double e1, double n1)
    {
        if (Inside(b, e0, n0)) return true;
        for (int i = 0; i < b.Count; i++)
        {
            int j = (i + 1) % b.Count;
            if (Cross(e0, n0, e1, n1, b.E[i], b.N[i], b.E[j], b.N[j])) return true;
        }
        return false;
    }

    private static bool Cross(double ax, double ay, double bx, double by, double cx, double cy, double dx, double dy)
    {
        double d1 = Orient(ax, ay, bx, by, cx, cy), d2 = Orient(ax, ay, bx, by, dx, dy);
        double d3 = Orient(cx, cy, dx, dy, ax, ay), d4 = Orient(cx, cy, dx, dy, bx, by);
        return d1 * d2 < 0 && d3 * d4 < 0;
    }

    private static double Orient(double ax, double ay, double bx, double by, double px, double py) =>
        (bx - ax) * (py - ay) - (by - ay) * (px - ax);

    /// <summary>Whether a point lies inside a footprint.</summary>
    public static bool Inside(RangeBuilding b, double e, double n)
    {
        bool inside = false;
        for (int i = 0, j = b.Count - 1; i < b.Count; j = i++)
            if ((b.N[i] > n) != (b.N[j] > n) && e < (b.E[j] - b.E[i]) * (n - b.N[i]) / (b.N[j] - b.N[i]) + b.E[i])
                inside = !inside;
        return inside;
    }

    /// <summary>The smallest distance between two footprints' outlines (0 when they touch or overlap), m.</summary>
    public static double Gap(RangeBuilding a, RangeBuilding b)
    {
        if (a.MinE > b.MaxE + 50 || b.MinE > a.MaxE + 50 || a.MinN > b.MaxN + 50 || b.MinN > a.MaxN + 50) return double.MaxValue;
        double best = double.MaxValue;
        for (int i = 0; i < a.Count; i++)
            best = Math.Min(best, PointToOutline(b, a.E[i], a.N[i]));
        for (int i = 0; i < b.Count; i++)
            best = Math.Min(best, PointToOutline(a, b.E[i], b.N[i]));
        return best;
    }

    /// <summary>A point's distance to a footprint's outline, m.</summary>
    public static double PointToOutline(RangeBuilding b, double e, double n)
    {
        double best = double.MaxValue;
        for (int i = 0; i < b.Count; i++)
        {
            int j = (i + 1) % b.Count;
            best = Math.Min(best, PointToSegment(e, n, b.E[i], b.N[i], b.E[j], b.N[j]));
        }
        return best;
    }

    public static double PointToSegment(double px, double py, double ax, double ay, double bx, double by)
    {
        double dx = bx - ax, dy = by - ay, l2 = dx * dx + dy * dy;
        double u = l2 < 1e-9 ? 0 : Math.Clamp(((px - ax) * dx + (py - ay) * dy) / l2, 0, 1);
        double ex = ax + u * dx - px, ey = ay + u * dy - py;
        return Math.Sqrt(ex * ex + ey * ey);
    }

    /// <summary>The distances (metres) a swissTLM3D site name lists: <c>Frauenfeld Schollenholz 300/50/25m</c> gives 300, 50, 25.</summary>
    public static IEnumerable<int> ListedDistances(string name)
    {
        var m = System.Text.RegularExpressions.Regex.Match(name ?? "", @"(\d+(?:/\d+)*)\s*m\b");
        if (!m.Success) yield break;
        foreach (var part in m.Groups[1].Value.Split('/'))
            if (int.TryParse(part, out int d) && d is >= 5 and <= 1000) yield return d;
    }
}
