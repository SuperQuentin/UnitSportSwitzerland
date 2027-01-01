using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Landside;

/// <summary>
/// The posts of an airport's terminals together (#3322): each terminal's street side is planned alone, and where two of them lead to one
/// station their posts come to stand in one another. There one post carries the fingers of all. A pure function of the plans, in their order.
/// </summary>
public static class SharedPosts
{
    /// <summary>Posts this near to one another are one, metres (a terminal's own are never nearer than 5).</summary>
    public const double Together = 4;

    /// <param name="Plan">Whose it is; its fingers' plans are told each by each.</param>
    public sealed record Post(int Plan, AccessPost At, List<(int Plan, AccessFinger Finger)> Fingers);

    public static List<Post> Of(IReadOnlyList<AccessWalks> plans)
    {
        var all = new List<Post>();
        for (int i = 0; i < plans.Count; i++)
        {
            int known = all.Count;
            foreach (var p in plans[i].Posts)
            {
                var host = all.Take(known).Where(o => o.At.At.DistanceTo(p.At) < Together).MinBy(o => o.At.At.DistanceTo(p.At));
                if (host == null) { all.Add(new Post(i, p, p.Fingers.ConvertAll(f => (i, f)))); continue; }
                // (a place both lead to is named once)
                foreach (var f in p.Fingers)
                    if (f.Place < 0 || host.Fingers.All(o => o.Finger.Place < 0 || plans[o.Plan].Places[o.Finger.Place].Id != plans[i].Places[f.Place].Id)) host.Fingers.Add((i, f));
            }
        }
        return all;
    }

    /// <summary>A station's board keeps its near leg this far from the middle of the way, and its panel this far from a post's fingers, metres.</summary>
    public const double BesideWay = 1.0, OffFingers = 2.6;

    /// <summary>Where a station's board stands: across the way that begins there, beside it, clear of the posts. The first place that is, else the clearest.</summary>
    /// <param name="line">The way, from the station's entrance.</param>
    /// <param name="width">The board's, metres.</param>
    /// <param name="free">Whether a leg can stand there.</param>
    public static SitePoint Board(IReadOnlyList<SitePoint> line, double width, IReadOnlyList<Post> posts, Func<SitePoint, bool> free)
    {
        double heading = line[0].HeadingTo(line[1]);
        var (best, most) = (line[0] + SitePoint.Dir(heading + 90) * (width / 2 + BesideWay), double.MinValue);
        foreach (double along in new[] { 0.0, 2, 4, 6, 8 })
            foreach (int side in new[] { 90, -90 })
            {
                var across = SitePoint.Dir(heading + side);
                var at = line[0] + SitePoint.Dir(heading) * along + across * (width / 2 + BesideWay);
                SitePoint[] panel = [at - across * (width / 2), at + across * (width / 2)];
                if (!panel.All(free)) continue;
                double clear = posts.Select(p => SiteGeometry.NearestOnLine(panel, p.At.At).Distance).DefaultIfEmpty(1000).Min();
                if (clear >= OffFingers) return at;
                if (clear > most) (best, most) = (at, clear);
            }
        return best;
    }
}
