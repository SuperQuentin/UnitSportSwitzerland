using UnitSport.Airports.Landside;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Journey;

/// <summary>Somebody in the car park who has only the fingerposts (#3025): goes where the finger for the terminal points until the next post that has one.</summary>
public static class PostReader
{
    /// <summary>How far off a finger people look, degrees, and from where the door itself is seen, metres.</summary>
    private const double Aside = 25, DoorSeen = 45, AtDoor = 12;

    /// <summary>The way walked, from where they stood to the door; <paramref name="Why"/> says where they were lost, empty when they were not.</summary>
    public sealed record Trip(List<SitePoint> Way, int Posts, int? Minutes, string Why)
    {
        public bool Found => Why.Length == 0;
    }

    public static Trip ToTerminal(IReadOnlyList<AccessPost> posts, IReadOnlyList<SitePoint> doors, SitePoint from)
    {
        var way = new List<SitePoint> { from };
        AccessFinger? Finger(AccessPost p) => p.Fingers.Find(f => f.Place == -1);
        var post = posts.Where(p => Finger(p) != null && p.On.DistanceTo(from) <= AccessWalks.Reach).MinBy(p => p.On.DistanceTo(from));
        if (post == null) return new(way, 0, null, $"no fingerpost to the terminal within {AccessWalks.Reach:0} m of {from}");
        int? minutes = Finger(post)!.Minutes;
        var seen = new HashSet<AccessPost>();
        while (true)
        {
            if (!seen.Add(post)) return new(way, seen.Count, minutes, $"in a circle at {post.On}");
            way.Add(post.On);
            double heading = Finger(post)!.Heading;
            bool Ahead(SitePoint p, double far) => post.On.DistanceTo(p) <= far && SiteGeometry.AngleBetween(heading, post.On.HeadingTo(p)) < Aside;
            // (the door, unless another post comes before it)
            var next = posts.Where(p => !seen.Contains(p) && Finger(p) != null && Ahead(p.On, AccessWalks.Reach + AtDoor)).MinBy(p => p.On.DistanceTo(post.On));
            foreach (var d in doors.OrderBy(d => d.DistanceTo(post.On)))
                if (d.DistanceTo(post.On) <= AtDoor || Ahead(d, DoorSeen) && (next == null || d.DistanceTo(post.On) <= next.On.DistanceTo(post.On)))
                {
                    way.Add(d);
                    return new(way, seen.Count, minutes, "");
                }
            if (next == null) return new(way, seen.Count, minutes, $"lost at {post.On} after {seen.Count} posts");
            post = next;
        }
    }

    /// <summary>
    /// The marked way itself where the posts read all stand on it, for somebody who sees its paint: straight from post to post would cut its bends.
    /// </summary>
    public static List<SitePoint> Along(IReadOnlyList<SitePoint> marked, Trip trip)
    {
        var read = trip.Way.Skip(1).ToList();
        if (read.Count < 2 || read.Any(p => SiteGeometry.NearestOnLine(marked, p).Distance > 1.5)) return trip.Way;
        double s0 = KerbPlan.Project(marked, read[0], out _), s1 = KerbPlan.Project(marked, read[^1], out _);
        if (s1 <= s0) return trip.Way;
        var way = new List<SitePoint> { trip.Way[0], read[0] };
        double s = 0;
        for (int i = 1; i < marked.Count; i++)
        {
            s += marked[i].DistanceTo(marked[i - 1]);
            if (s > s0 + 0.5 && s < s1 - 0.5) way.Add(marked[i]);
        }
        way.Add(read[^1]);
        return way;
    }
}
