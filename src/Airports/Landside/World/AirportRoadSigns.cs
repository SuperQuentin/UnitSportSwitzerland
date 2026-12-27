using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using UnitSport.World.Rules;

namespace UnitSport.Airports.Landside;

/// <summary>
/// The road signs that lead to the airports (#2633): planned once per airport as the camera comes within <see cref="PlanM"/>, on a
/// worker, from the leaves' roads (<see cref="AccessRoutes"/>), each stood while the camera is near it. Clients only.
/// </summary>
public partial class AirportRoadSigns : Node3D, IOriginContainer
{
    private const float PlanM = 9000, Near = 700, Drop = 850;
    /// <summary>How far round the kerb the roads are read: the second only when no motorway came within the first, metres.</summary>
    private const double Reach = 3000, Further = 5500;

    private sealed record Standing(AirportSite Site, RouteSign Sign, GlobalPos At, GlobalPos Ahead)
    {
        public Node3D? Node;
        public int Version;
        public float Y;
    }

    /// <summary>An airport's signs, and the ways in they are for, each from a large road to the kerb.</summary>
    private sealed record Planned(List<Standing> Signs, List<List<GlobalPos>> Ways);

    private readonly IWorldGround _ground;
    private readonly WorldOrigin _origin;
    private readonly Func<CubeKey, RoadTile?> _roadsOf;
    private readonly Dictionary<AirportSite, Task<Planned>> _sites = [];
    private double _wait;

    public AirportRoadSigns(IWorldGround ground, WorldOrigin origin, Func<CubeKey, RoadTile?> roadsOf)
    {
        Name = "RoadSigns";
        (_ground, _origin, _roadsOf) = (ground, origin, roadsOf);
    }

    public AirportRoadSigns() : this(null!, null!, null!) { }

    /// <summary>The signs of an airport and where they stand in this world: for pictures. Null while they are planned.</summary>
    public List<(RouteSign Sign, Vector3 At, Vector3 Ahead)>? Of(AirportSite site) => _sites.TryGetValue(site, out var job) && job.IsCompletedSuccessfully
        ? job.Result.Signs.ConvertAll(s => (s.Sign, _origin.ToWorld(s.At), (_origin.ToWorld(s.Ahead) - _origin.ToWorld(s.At)).Normalized())) : null;

    /// <summary>The ways in that the signs of an airport lead along, null while they are planned: for checks.</summary>
    public List<List<GlobalPos>>? Ways(AirportSite site) => _sites.TryGetValue(site, out var job) && job.IsCompletedSuccessfully ? job.Result.Ways : null;

    public override void _Process(double delta)
    {
        if ((_wait -= delta) > 0 || GetViewport()?.GetCamera3D() is not { } camera) return;
        _wait = 0.5;
        var eye = camera.GlobalPosition;
        foreach (var place in AirportTerminals.Known)
            if (!_sites.ContainsKey(place.Site) && _origin.ToWorld(GlobalPos.FromEcef(place.Frame.Origin)).DistanceTo(eye) < PlanM)
                _sites[place.Site] = PlanAsync(place.Site, _roadsOf);
        foreach (var (site, job) in _sites)
        {
            bool known = false;
            foreach (var p in AirportTerminals.Known) known |= p.Site == site;
            if (!known && job.IsCompleted)
            {
                foreach (var s in job.Result.Signs) s.Node?.QueueFree();
                _sites.Remove(site);
                continue;
            }
            if (!job.IsCompletedSuccessfully) continue;
            foreach (var s in job.Result.Signs)
            {
                var at = _origin.ToWorld(s.At);
                float far = new Vector2(at.X - eye.X, at.Z - eye.Z).Length();
                if (s.Node != null && far > Drop) { s.Node.QueueFree(); s.Node = null; }
                if (far > Near || s.Node != null && s.Version == _ground.Version || !_ground.TryGetHeight(at, out float y)) continue;
                s.Version = _ground.Version;
                if (s.Node != null) { if (MathF.Abs(s.Y - y) > 0.02f) s.Node.GlobalPosition += Vector3.Up * (y - s.Y); s.Y = y; continue; }
                s.Y = y;
                s.Node = Made(s, at with { Y = y });
                // one a frame
                _wait = 0;
                return;
            }
        }
    }

    private Node3D Made(Standing s, Vector3 at)
    {
        var look = LandsideLook.Of(PlaceRules.At(s.At), PlaceRules.LanguageAt(s.At));
        var node = LandsideMesh.RoadSign(s.Sign, look.Word(s.Site, s.Sign), look);
        // (a board over others: their post is the solid one)
        if (s.Sign.Over == 0)
        {
            var body = new StaticBody3D { Name = "Solid", CollisionLayer = UnitSport.World.TreeColliders.Layer, CollisionMask = 0 };
            body.AddChild(new CollisionShape3D { Shape = new CylinderShape3D { Radius = 0.08f, Height = 3 }, Position = Vector3.Up * 1.5f });
            node.AddChild(body);
        }
        AddChild(node);
        // its face to who comes
        var ahead = _origin.ToWorld(s.Ahead) - _origin.ToWorld(s.At);
        node.GlobalTransform = new Transform3D(new Basis(Vector3.Up, MathF.Atan2(-ahead.X, -ahead.Z)), at);
        return node;
    }

    /// <summary>As <see cref="LandsideStore"/>: read on the shared pool, planned on a thread of the terminals' own.</summary>
    private static async Task<Planned> PlanAsync(AirportSite site, Func<CubeKey, RoadTile?> roadsOf)
    {
        try
        {
            var routes = await PlanAsync(site, roadsOf, work => TerminalBuilding.Aside(work), s => GD.Print(s)).ConfigureAwait(false);
            if (routes == null) return new([], []);
            GlobalPos At(SitePoint p) { var g = site.ToGeo(p, site.Origin.H); return GlobalPos.FromEcef(g.ToEcef()); }
            return new(routes.Signs.ConvertAll(s => new Standing(site, s, At(s.At), At(s.At + SitePoint.Dir(s.Drives) * 10))), routes.Routes.ConvertAll(r => r.ConvertAll(At)));
        }
        catch (Exception e) { GD.PushError($"[roadsigns] {site.Code}: {e}"); return new([], []); }
    }

    /// <summary>The same at once, on this thread, without the engine: for <see cref="LandsideCheck"/>.</summary>
    public static AccessRoutes? Plan(AirportSite site, Func<CubeKey, RoadTile?> roadsOf, Action<string> say) =>
        PlanAsync(site, roadsOf, work => Task.FromResult(work()), say).GetAwaiter().GetResult();

    private static async Task<AccessRoutes?> PlanAsync(AirportSite site, Func<CubeKey, RoadTile?> roadsOf, Func<Func<AccessRoutes>, Task<AccessRoutes>> aside, Action<string> say)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // the longest kerb, one on the ground before one above it; another only where no road leads to that
        var kerbs = site.Landside.Kerbs.Where(k => k.Line.Count > 1).OrderBy(k => Math.Abs(k.Layer)).ThenByDescending(k => SiteGeometry.Length(k.Line)).Take(4).ToList();
        if (kerbs.Count == 0) return null;
        var kerb = kerbs[0];
        var middle = AccessWalks.Along(kerb.Line, SiteGeometry.Length(kerb.Line) / 2).At;
        var read = new HashSet<CubeKey>();
        var (roads, junctions, posts) = await Task.Run(() => LandsideReader.ReadRoads(site, middle, Reach, roadsOf, read)).ConfigureAwait(false);
        long came = clock.ElapsedMilliseconds;
        var all = roads;
        roads = roads.Where(r => !AccessRoutes.Walled(r, site.Terminals)).ToList();
        var routes = await aside(() => new AccessRoutes(roads, junctions, kerb, posts, RouteGoal.Of(site, kerb))).ConfigureAwait(false);
        foreach (var other in kerbs.Skip(1))
        {
            if (routes.Routes.Count > 0) break;
            var next = await aside(() => new AccessRoutes(roads, junctions, other, posts, RouteGoal.Of(site, other))).ConfigureAwait(false);
            if (next.Routes.Count > 0) (kerb, routes) = (other, next);
        }
        // (nothing but a way through a building: signed all the same)
        if (routes.Routes.Count == 0 && all.Count > roads.Count)
        {
            var next = await aside(() => new AccessRoutes(all, junctions, kerb, posts, RouteGoal.Of(site, kerb))).ConfigureAwait(false);
            if (next.Routes.Count > 0) (roads, routes) = (all, next);
        }
        if (!routes.Signs.Any(s => s.Motorway))
        {
            var (r, j, p) = await Task.Run(() => LandsideReader.Follow(site, middle, Further, roadsOf, read, all)).ConfigureAwait(false);
            if (r.Any(x => x.Class is RoadClass.Motorway or RoadClass.Expressway))
                routes = await aside(() => new AccessRoutes([.. roads, .. r], [.. junctions, .. j], kerb, [.. posts, .. p], RouteGoal.Of(site, kerb))).ConfigureAwait(false);
        }
        var lost = Enumerable.Range(0, routes.Routes.Count).Where(i => routes.DriveBySigns(i) > 0).ToList();
        say($"[roadsigns] {site.Code}: {routes.Signs.Count} signs on {routes.Routes.Count} ways in from {read.Count} leaves ({roads.Count} roads), {routes.Signs.Count(s => s.Motorway)} on motorways, "
            + $"{lost.Count} ways lost by the signs alone, {clock.ElapsedMilliseconds} ms, the first {came} of them reading");
        foreach (string note in routes.Notes) say($"[roadsigns] {site.Code}: {note}");
        foreach (int i in lost) say($"[roadsigns] {site.Code}: lost from {routes.Routes[i][0]}, {SiteGeometry.Length(routes.Routes[i]):F0} m");
        return routes;
    }
}
