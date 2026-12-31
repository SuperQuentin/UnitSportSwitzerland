using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Landside;

/// <summary>A piece of a carriageway beyond its road's plain width: an exit's lane, a turn lane (#3386).</summary>
public sealed record AccessPaving(int Layer, SitePoint[] Ring);

/// <summary>What the leaves hold of roads round an airport, on the site's plane: the roads, their junctions, where signs and poles stand, and what else is paved.</summary>
public sealed record AccessNetwork(List<AccessRoad> Roads, List<AccessJunction> Junctions, List<SitePoint> Posts, List<AccessPaving> Paving)
{
    /// <summary>What may hide a sign; nothing where it was not read.</summary>
    public AccessSight Sight { get; init; } = new([], []);
}

/// <summary>
/// An airport's road signs from the roads round it (#2633): which kerb "airport" means, how far out the roads are read, and which of them are
/// closed. The only copy, for the world, the checks and the tests. Pure.
/// </summary>
public static class RoadSignPlan
{
    /// <summary>How far round the kerb the roads are read: the second only when no motorway came within the first, metres.</summary>
    public const double Reach = 3000, Further = 5500;

    /// <param name="near">The roads within <see cref="Reach"/> of a point.</param>
    /// <param name="further">Those the large roads run on into, out to <see cref="Further"/> of it, given what is known; none of these.</param>
    /// <param name="aside">Runs the planning on a thread of its own.</param>
    /// <returns>Null where the airport has no kerb.</returns>
    public static async Task<AccessRoutes?> OfAsync(AirportSite site, Func<SitePoint, Task<AccessNetwork>> near, Func<SitePoint, IReadOnlyList<AccessRoad>, Task<AccessNetwork>> further,
        Func<Func<AccessRoutes>, Task<AccessRoutes>> aside, Action<string> say)
    {
        // the longest kerb, one on the ground before one above it; another only where no road leads to that
        var kerbs = site.Landside.Kerbs.Where(k => k.Line.Count > 1).OrderBy(k => Math.Abs(k.Layer)).ThenByDescending(k => SiteGeometry.Length(k.Line)).Take(4).ToList();
        if (kerbs.Count == 0) return null;
        var kerb = kerbs[0];
        var middle = AccessWalks.Along(kerb.Line, SiteGeometry.Length(kerb.Line) / 2).At;
        var known = await near(middle).ConfigureAwait(false);
        var (all, junctions, posts, paving) = known;
        var roads = all.Where(r => !AccessRoutes.Walled(r, site.Terminals)).ToList();
        var routes = await aside(() => new AccessRoutes(roads, junctions, kerb, posts, RouteGoal.Of(site, kerb), paving, site.Name, known.Sight)).ConfigureAwait(false);
        foreach (var other in kerbs.Skip(1))
        {
            if (routes.Routes.Count > 0) break;
            var next = await aside(() => new AccessRoutes(roads, junctions, other, posts, RouteGoal.Of(site, other), paving, site.Name, known.Sight)).ConfigureAwait(false);
            if (next.Routes.Count > 0) (kerb, routes) = (other, next);
        }
        // (nothing but a way through a building: signed all the same)
        if (routes.Routes.Count == 0 && all.Count > roads.Count)
        {
            var next = await aside(() => new AccessRoutes(all, junctions, kerb, posts, RouteGoal.Of(site, kerb), paving, site.Name, known.Sight)).ConfigureAwait(false);
            if (next.Routes.Count > 0) (roads, routes) = (all, next);
        }
        if (!routes.Signs.Any(s => s.Motorway))
        {
            var beyond = await further(middle, all).ConfigureAwait(false);
            var (r, j, p, more) = beyond;
            if (r.Any(x => x.Class is RoadClass.Motorway or RoadClass.Expressway))
                routes = await aside(() => new AccessRoutes([.. roads, .. r], [.. junctions, .. j], kerb, [.. posts, .. p], RouteGoal.Of(site, kerb), [.. paving, .. more], site.Name,
                    known.Sight.And(beyond.Sight))).ConfigureAwait(false);
        }
        var lost = Enumerable.Range(0, routes.Routes.Count).Where(i => routes.DriveBySigns(i) > 0).ToList();
        say($"{routes.Signs.Count} signs on {routes.Routes.Count} ways in ({roads.Count} roads), {routes.Signs.Count(s => s.Motorway)} on motorways, {lost.Count} ways lost by the signs alone");
        foreach (string note in routes.Notes) say(note);
        foreach (int i in lost) say($"lost from {routes.Routes[i][0]}, {SiteGeometry.Length(routes.Routes[i]):F0} m");
        return routes;
    }

    /// <summary>The same at once, from roads read before.</summary>
    public static AccessRoutes? Of(AirportSite site, AccessNetwork near, AccessNetwork further, Action<string> say) =>
        OfAsync(site, _ => Task.FromResult(near), (_, _) => Task.FromResult(further), work => Task.FromResult(work()), say).GetAwaiter().GetResult();
}
