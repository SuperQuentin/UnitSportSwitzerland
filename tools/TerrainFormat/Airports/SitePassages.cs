namespace UnitSport.Terrain.Format.Airports;

/// <summary>
/// The room a terminal leaves to a street mapped through a corner of it (#2999): a wing's tip that stands on posts over the lane to the
/// kerb. Our terminals stand on the ground all round, so its wall closed the one way in; the tip goes instead.
/// </summary>
public static class SitePassages
{
    /// <summary>A wall stays this far from a street's middle, or this far from its edge, metres.</summary>
    private const double Least = 2.75, Clear = 1;
    /// <summary>What a street cuts off is a corner up to this part of the building; more is a street through the middle of it, and that stays closed.</summary>
    private const double Corner = 0.03;
    /// <summary>Pieces of one street end this near each other, metres.</summary>
    private const double Join = 3;

    /// <summary>A street on the ground.</summary>
    public readonly record struct Street(IReadOnlyList<SitePoint> Line, double Half);

    /// <summary>The outline without the corners those streets cut off; null where there is none.</summary>
    public static List<SitePoint>? Cut(IReadOnlyList<SitePoint> outline, IReadOnlyList<Street> streets)
    {
        var ring = outline.ToList();
        bool cut = false;
        foreach (var way in Joined(streets.Where(s => s.Line.Count > 1 && LandsideRules.Every(s.Line, 1).Any(p => SiteGeometry.InRing(outline, p) && SiteGeometry.NearestOnRing(outline, p).Distance > 1))))
        {
            if (Without(ring, way) is not { } left) continue;
            ring = left;
            cut = true;
        }
        return cut ? ring : null;
    }

    private static List<Street> Joined(IEnumerable<Street> pieces)
    {
        var ways = pieces.ToList();
        for (bool again = true; again;)
        {
            again = false;
            for (int i = 0; i < ways.Count && !again; i++)
                for (int j = i + 1; j < ways.Count && !again; j++)
                {
                    var (a, b) = (ways[i].Line, ways[j].Line);
                    IEnumerable<SitePoint>? whole = a[^1].DistanceTo(b[0]) < Join ? a.Concat(b.Skip(1)) : b[^1].DistanceTo(a[0]) < Join ? b.Concat(a.Skip(1))
                        : a[^1].DistanceTo(b[^1]) < Join ? a.Concat(b.Reverse().Skip(1)) : a[0].DistanceTo(b[0]) < Join ? a.Reverse().Concat(b.Skip(1)) : null;
                    if (whole == null) continue;
                    ways[i] = new(whole.ToList(), Math.Max(ways[i].Half, ways[j].Half));
                    ways.RemoveAt(j);
                    again = true;
                }
        }
        return ways;
    }

    /// <summary>The larger part of a building beside a street, when the other is no more than a corner.</summary>
    private static List<SitePoint>? Without(List<SitePoint> ring, Street way)
    {
        // on past its ends: a street begins behind the junction it comes from, which may be in the wall
        var line = StandRules.Simplify(way.Line.ToList(), 0.4);
        const double on = 12;
        line[0] += SitePoint.Dir(line[1].HeadingTo(line[0])) * on;
        line[^1] += SitePoint.Dir(line[^2].HeadingTo(line[^1])) * on;
        double whole = Math.Abs(SiteGeometry.SignedArea(ring)), off = Math.Max(Least, way.Half + Clear);
        List<SitePoint>? best = null;
        double most = (1 - Corner) * whole;
        foreach (int side in new[] { -1, 1 })
        {
            var wall = new List<SitePoint>();
            for (int i = 0; i < line.Count; i++)
            {
                double before = i > 0 ? line[i - 1].HeadingTo(line[i]) : line[0].HeadingTo(line[1]), after = i + 1 < line.Count ? line[i].HeadingTo(line[i + 1]) : before;
                double turn = SiteGeometry.Normalize(after - before + 180) - 180;
                wall.Add(line[i] + SitePoint.Dir(before + turn / 2 + 90 * side) * (off / Math.Max(0.5, Math.Cos(turn / 2 * Math.PI / 180))));
            }
            var hits = new List<(int Leg, double T, int Edge, SitePoint At)>();
            for (int i = 1; i < wall.Count; i++)
                for (int e = 0; e < ring.Count; e++)
                    if (SiteGeometry.Intersect(wall[i - 1], wall[i], ring[e], ring[(e + 1) % ring.Count]) is { } x) hits.Add((i, x.T, e, x.At));
            if (hits.Count != 2) continue;
            hits.Sort((a, b) => (a.Leg, a.T).CompareTo((b.Leg, b.T)));
            var (from, to) = (hits[0], hits[1]);
            var inside = new List<SitePoint> { from.At };
            for (int i = from.Leg; i < to.Leg; i++) inside.Add(wall[i]);
            inside.Add(to.At);
            foreach (bool back in new[] { false, true })
            {
                // along the new wall, then round the old ones to where it began
                var part = back ? inside.AsEnumerable().Reverse().ToList() : inside.ToList();
                var (end, start) = back ? (from.Edge, to.Edge) : (to.Edge, from.Edge);
                if (end == start && !Ahead(ring[end], part[^1], part[0])) continue;
                for (int e = end; ; )
                {
                    if (e == start && (end != start || part.Count > inside.Count)) break;
                    e = (e + 1) % ring.Count;
                    part.Add(ring[e]);
                    if (part.Count > ring.Count + inside.Count + 1) return null;
                }
                part = Tidy(part);
                double area = Math.Abs(SiteGeometry.SignedArea(part));
                if (part.Count >= 3 && area > most && area < whole && !LandsideRules.Every(line, 1).Any(p => SiteGeometry.InRing(part, p))) (best, most) = (part, area);
            }
        }
        if (best != null && Math.Sign(SiteGeometry.SignedArea(best)) != Math.Sign(SiteGeometry.SignedArea(ring))) best.Reverse();
        return best?.Select(p => new SitePoint(Math.Round(p.X, 2), Math.Round(p.Y, 2))).ToList();
    }

    /// <summary>Both cuts in one wall: the way round goes from the one nearer its end.</summary>
    private static bool Ahead(SitePoint corner, SitePoint from, SitePoint to) => corner.DistanceTo(from) >= corner.DistanceTo(to);

    private static List<SitePoint> Tidy(List<SitePoint> ring)
    {
        for (int i = ring.Count - 1; i >= 0 && ring.Count > 3; i--)
            if (ring[i].DistanceTo(ring[(i + 1) % ring.Count]) < 0.05) ring.RemoveAt(i);
        return ring;
    }
}
