using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using UnitSport.World.Rules;

namespace UnitSport.Airports.Landside;

/// <summary>
/// The street sides of the airports' terminals in the world (#2633): the marked ways on foot from the car parks and stops to the
/// doors with their fingerposts, and the kerb's stopping places. One node a copy of the game: on a client it draws what is near
/// the camera, cell by cell, one a frame; on a server it only gives <see cref="LandsideStore"/> the leaves its bots' ways are
/// planned from. Nothing is sent. See <c>docs/notes/world/airport-landside.md</c>.
/// </summary>
public partial class AirportLandside : Node3D, IOriginContainer, IOriginShiftAware
{
    /// <summary>A cell's side; it is drawn while the camera is within the first of it and goes past the second, metres.</summary>
    private const float Cell = 48, Near = 260, Drop = 320;
    private const double CheckSeconds = 0.4;
    /// <summary>Paving and paint lie this far over what they are on.</summary>
    private const float PathLift = 0.05f, PaintLift = 0.035f;
    private static readonly Color Asphalt = new(0.36f, 0.36f, 0.37f), WhitePaint = new(0.93f, 0.93f, 0.92f);

    private readonly IWorldGround _ground;
    private readonly WorldOrigin _origin;
    private readonly bool _drawn;
    private readonly Dictionary<TerminalPlace, Street> _streets = [];
    private double _wait;
    private AirportRoadSigns? _signs;
    private readonly Func<CubeKey, RoadTile?>? _roadsOf;

    public static AirportLandside? Instance { get; private set; }

    /// <param name="roadsOf">A leaf's roads alone, for the road signs; null where nothing is drawn.</param>
    public AirportLandside(IWorldGround ground, WorldOrigin origin, bool drawn, Func<CubeKey, RoadTile?>? roadsOf = null)
    {
        Name = "AirportLandside";
        (_ground, _origin, _drawn, _roadsOf) = (ground, origin, drawn, roadsOf);
    }

    public AirportLandside() : this(null!, null!, false) { }

    /// <summary>A flat quad in a terminal's frame (x east, z south), at the height of what is under it.</summary>
    private readonly record struct Flat(Vector2 A, Vector2 B, Vector2 C, Vector2 D, Color Colour, float Lift);
    private sealed record Stand(Vector2 At, Func<Node3D> Make, float Height, float Turn);
    private sealed record Writing(Vector2 At, Vector2 Ahead, string Text, float Width);

    private sealed class Patch
    {
        public readonly List<Flat> Flats = [];
        public readonly List<Stand> Posts = [];
        /// <summary>The fingerposts: those depend on the airport's other terminals that stand (<see cref="Signpost"/>).</summary>
        public readonly List<Stand> Fingerposts = [];
        public readonly List<Writing> Words = [];
        public Node3D? Node;
        /// <summary>The ground's version it was last compared at, and the heights it was built on, at its first points.</summary>
        public int Version;
        public readonly List<(Vector2 At, float Y)> Built = [];
    }

    private sealed class Street
    {
        public required LandsideReady Ready;
        public required Node3D Root;
        public required LandsideLook Look;
        public readonly Dictionary<(int, int), Patch> Cells = [];

        public Patch At(Vector2 p)
        {
            var key = ((int)MathF.Floor(p.X / Cell), (int)MathF.Floor(p.Y / Cell));
            return Cells.TryGetValue(key, out var c) ? c : Cells[key] = new Patch();
        }
    }

    /// <summary>The road signs of an airport, null while they are planned.</summary>
    public List<(RouteSign Sign, Vector3 At, Vector3 Ahead)>? RoadSigns(AirportSite site) => _signs?.Of(site);

    /// <summary>Where a driver reads each of those road signs from: for pictures.</summary>
    public List<Vector3?>? SignDrivers(AirportSite site) => _signs?.Drivers(site);

    /// <summary>The ways in from the large roads that they lead along, null while they are planned.</summary>
    public List<List<GlobalPos>>? RoadWays(AirportSite site) => _signs?.Ways(site);

    /// <summary>Whether everything near a point of this world is drawn: for pictures.</summary>
    public bool Settled(Vector3 at) => _streets.Count > 0 && _streets.Values.All(s => s.Cells.All(c => c.Value.Node != null || Far(s, c.Key, at) > Near - 20));

    public override void _EnterTree()
    {
        Instance = this;
        LandsideStore.Use(_ground?.Content);
        if (_drawn && _signs == null && _roadsOf is { } roadsOf) AddChild(_signs = new AirportRoadSigns(_ground!, _origin, roadsOf));
    }

    public override void _ExitTree()
    {
        if (Instance != this) return;
        Instance = null;
        LandsideStore.Use(null);
    }

    public void OnOriginShifted(OriginShift shift)
    {
        foreach (var (place, s) in _streets) s.Root.GlobalTransform = AirportTerminals.Instance!.Transform(place);
    }

    public override void _Process(double delta)
    {
        if (!_drawn || (_wait -= delta) > 0 || AirportTerminals.Instance is not { } terminals) return;
        if (terminals.Standing.Count == 0 && _streets.Count == 0 || GetViewport()?.GetCamera3D() is not { } camera) return;
        _wait = CheckSeconds;
        foreach (var place in AirportTerminals.Known)
            if (!_streets.ContainsKey(place) && terminals.Standing.TryGetValue(place.Key, out var building) && LandsideStore.Of(place, building.Shape.Plan) is { } ready)
            {
                _streets[place] = Laid(place, ready, terminals);
                Signpost(place.Site);
            }
        foreach (var place in _streets.Keys)
            if (!terminals.Standing.ContainsKey(place.Key) || !Known(place))
            {
                _streets[place].Root.QueueFree();
                _streets.Remove(place);
                Signpost(place.Site);
            }
        var eye = camera.GlobalPosition;
        foreach (var s in _streets.Values)
            foreach (var (key, cell) in s.Cells)
            {
                float far = Far(s, key, eye);
                if (cell.Node != null && (far > Drop || Moved(s, cell))) { cell.Node.QueueFree(); cell.Node = null; }
                if (cell.Node != null || far > Near || !Raise(s, cell)) continue;
                // one a frame
                _wait = 0;
                return;
            }
    }

    private static bool Known(TerminalPlace place)
    {
        foreach (var p in AirportTerminals.Known) if (p == place) return true;
        return false;
    }

    private static float Far(Street s, (int X, int Z) key, Vector3 at)
    {
        var p = s.Root.GlobalTransform.AffineInverse() * at;
        return new Vector2(p.X - (key.X + 0.5f) * Cell, p.Z - (key.Z + 0.5f) * Cell).Length() - Cell * 0.7f;
    }

    // ---- what lies where ------------------------------------------------------------------------

    private Street Laid(TerminalPlace place, LandsideReady ready, AirportTerminals terminals)
    {
        var there = GlobalPos.FromEcef(place.Frame.Origin);
        var look = LandsideLook.Of(PlaceRules.At(there), PlaceRules.LanguageAt(there));
        var s = new Street { Ready = ready, Look = look, Root = new Node3D { Name = place.Key } };
        AddChild(s.Root);
        s.Root.GlobalTransform = terminals.Transform(place);
        var plan = ready.Plan;
        Patch At(Vector2 p) => s.At(p);
        void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color colour, float lift) => At((a + c) / 2).Flats.Add(new Flat(a, b, c, d, colour, lift));
        // a painted line, in pieces short enough to follow the ground
        void Line(Vector2 a, Vector2 b, float width, Color colour)
        {
            var d = b - a;
            float len = d.Length();
            if (len < 0.05f) return;
            var n = d.Orthogonal() / len * (width / 2);
            int k = Math.Max(1, (int)MathF.Ceiling(len / 2));
            for (int i = 0; i < k; i++)
            {
                var (p, q) = (a + d * i / k, a + d * (i + 1) / k);
                Quad(p + n, q + n, q - n, p - n, colour, PaintLift);
            }
        }

        foreach (var w in plan.Walks.Walks)
        {
            // a metre at a time, the corners themselves among the points; a bridge is paved already
            foreach (var stretch in w.OnGround()) Paved(stretch);
        }
        void Paved(IReadOnlyList<SitePoint> stretch)
        {
            var line = LandsideRules.Every(stretch, 1).ToList();
            float marks = 0;
            for (int i = 1; i < line.Count; i++)
            {
                var (a, b) = (place.In(line[i - 1]), place.In(line[i]));
                if (a.DistanceTo(b) < 0.02f) continue;
                Vector2 Side(int k)
                {
                    var d = place.In(line[Math.Min(line.Count - 1, k + 1)]) - place.In(line[Math.Max(0, k - 1)]);
                    return d.LengthSquared() > 1e-6f ? d.Normalized().Orthogonal() : (b - a).Normalized().Orthogonal();
                }
                var (na, nb) = (Side(i - 1), Side(i));
                var on = plan.Ground.At((line[i - 1] + line[i]) * 0.5);
                if (on is AccessSurface.Open or AccessSurface.Bank) Quad(a + na, b + nb, b - nb, a - na, Asphalt, PathLift);
                else if (on == AccessSurface.Parking)
                {
                    foreach (int k in (ReadOnlySpan<int>)[1, -1])
                        Quad(a + na * (k * 0.9f + 0.06f), b + nb * (k * 0.9f + 0.06f), b + nb * (k * 0.9f - 0.06f), a + na * (k * 0.9f - 0.06f), look.Zebra, PaintLift);
                    // two footprints every few steps, the way to the terminal
                    if ((marks += a.DistanceTo(b)) < 9) continue;
                    marks = 0;
                    var d = (b - a).Normalized();
                    foreach (int k in (ReadOnlySpan<int>)[1, -1])
                        Line(a + na * (k * 0.17f) + d * (k * 0.16f), a + na * (k * 0.17f) + d * (k * 0.16f + 0.32f), 0.13f, look.Zebra);
                }
            }
        }
        foreach (var c in plan.Walks.Crossings)
        {
            // bars along the road, half a metre each and as much between
            var (a, b) = (place.In(c.From), place.In(c.To));
            float len = a.DistanceTo(b);
            var d = (b - a) / len;
            int bars = Math.Max(1, (int)MathF.Round((len - 0.4f) / 1f));
            float first = (len - (bars - 0.5f)) / 2;
            for (int i = 0; i < bars; i++)
            {
                var m = a + d * (first + i + 0.25f);
                Line(m - d.Orthogonal() * 1.5f, m + d.Orthogonal() * 1.5f, 0.5f, look.Zebra);
            }
        }
        foreach (var bay in plan.Bays)
        {
            var edge = bay.Edge.ConvertAll(place.In);
            var ahead = place.In(bay.Post + SitePoint.Dir(bay.Drives)) - place.In(bay.Post);
            if (bay.Depth > 0)
            {
                float into = bay.TerminalOnRight ? -1 : 1;
                // (to the right of the way driven: x east, z south)
                Vector2 Off(int i, double by)
                {
                    var d = (edge[Math.Min(edge.Count - 1, i + 1)] - edge[Math.Max(0, i - 1)]).Normalized();
                    return edge[i] + new Vector2(-d.Y, d.X) * (into * (float)by);
                }
                var paint = bay.Use == KerbUse.DropOff ? WhitePaint : look.Bay;
                for (int i = 1; i < edge.Count; i++)
                    if (bay.Use != KerbUse.DropOff || i % 2 == 1) Line(Off(i - 1, bay.Depth), Off(i, bay.Depth), 0.12f, paint);
                Line(Off(0, 0.1), Off(0, bay.Depth), 0.12f, paint);
                Line(Off(edge.Count - 1, 0.1), Off(edge.Count - 1, bay.Depth), 0.12f, paint);
                int at = Math.Min(edge.Count - 1, 2);
                At(Off(at, bay.Depth / 2)).Words.Add(new Writing(Off(at, bay.Depth / 2), ahead.Normalized(), look.Word(bay.Use), (float)bay.Depth - LandsideMesh.WordMargin));
            }
            // a stop that has its pole already keeps it
            if (bay.Use == KerbUse.Bus && ready.StopPoles.Any(p => p.DistanceTo(bay.Post) < 25)) continue;
            var post = place.In(bay.Post);
            At(post).Posts.Add(new Stand(post, () => LandsideMesh.KerbPost(bay.Use, look), 2.8f, MathF.Atan2(-ahead.X, -ahead.Y)));
        }
        // a stop with no pole of its own gets one (a station's entrance its board: Signpost)
        foreach (var w in plan.Walks.Walks)
        {
            var p = plan.Walks.Places[w.Place];
            if (p.Shared || p.Kind is not (AccessPlaceKind.Bus or AccessPlaceKind.Tram)) continue;
            if (ready.StopPoles.Any(o => o.DistanceTo(p.At) < 25) || plan.Bays.Any(b => b.Use == KerbUse.Bus && b.Post.DistanceTo(p.At) < 25)) continue;
            // beside the way, clear of who walks it
            var line = plan.Walks.Whole(w);
            if (line.Count < 2) continue;
            double heading = line[0].HeadingTo(line[1]);
            var foot = place.In(line[0] + SitePoint.Dir(heading + 90) * 1.7);
            var ahead = place.In(line[0] + SitePoint.Dir(heading)) - place.In(line[0]);
            At(foot).Posts.Add(new Stand(foot, () => StopFurniture.Node(p.Kind == AccessPlaceKind.Tram ? StopPiece.TramPole : StopPiece.BusPole), 2.8f, MathF.Atan2(ahead.X, ahead.Y)));
        }
        return s;
    }

    /// <summary>Puts up the fingerposts of an airport's terminals that stand, one where several come together, and the station's board clear of them; when one of them comes or goes.</summary>
    private void Signpost(AirportSite site)
    {
        var streets = _streets.Where(s => s.Key.Site == site).OrderBy(s => s.Key.Key, StringComparer.Ordinal).ToList();
        foreach (var (_, s) in streets)
            foreach (var cell in s.Cells.Values)
            {
                if (cell.Fingerposts.Count > 0) { cell.Node?.QueueFree(); cell.Node = null; }
                cell.Fingerposts.Clear();
            }
        void Put(Street s, Stand stand)
        {
            var patch = s.At(stand.At);
            patch.Node?.QueueFree();
            patch.Node = null;
            patch.Fingerposts.Add(stand);
        }
        var posts = SharedPosts.Of(streets.ConvertAll(s => s.Value.Ready.Plan.Walks));
        foreach (var post in posts)
        {
            var (place, s) = streets[post.Plan];
            var on = place.In(post.At.On);
            var fingers = post.Fingers.ConvertAll(o =>
            {
                var to = place.In(post.At.On + SitePoint.Dir(o.Finger.Heading) * 5) - on;
                var (whose, street) = streets[o.Plan];
                var back = o.Finger.Place < 0 ? null : street.Ready.Plan.Walks.Places[o.Finger.Place];
                return new LandsideMesh.Finger($"{(back == null ? s.Look.Word(site, whose.Terminal) : s.Look.Word(back))}  {o.Finger.Minutes} min", MathF.Atan2(-to.Y, to.X), back == null, back?.Kind == AccessPlaceKind.Station);
            });
            var (at, look) = (place.In(post.At.At), s.Look);
            Put(s, new Stand(at, () => LandsideMesh.Fingerpost(fingers, look), LandsideMesh.HeightOf(fingers.Count), 0));
        }
        foreach (var (place, s) in streets)
        {
            var (plan, look) = (s.Ready.Plan, s.Look);
            foreach (var w in plan.Walks.Walks)
            {
                var p = plan.Walks.Places[w.Place];
                var line = plan.Walks.Whole(w);
                if (p.Shared || p.Kind != AccessPlaceKind.Station || line.Count < 2) continue;
                string word = look.Word(p);
                var foot = SharedPosts.Board(line, LandsideMesh.BoardWidth(word), posts, o => plan.Ground.At(o) is not (AccessSurface.Carriageway or AccessSurface.Zebra or AccessSurface.Blocked));
                var ahead = place.In(line[0] + SitePoint.Dir(line[0].HeadingTo(line[1]))) - place.In(line[0]);
                Put(s, new Stand(place.In(foot), () => LandsideMesh.StationBoard(word, look), 3.6f, MathF.Atan2(ahead.X, ahead.Y)));
            }
        }
    }

    // ---- into the world -------------------------------------------------------------------------

    /// <summary>The height of what is under a point, in the terminal's frame.</summary>
    private bool Height(Street s, Vector2 p, out float y)
    {
        y = s.Ready.Heights.At(p);
        if (!float.IsNaN(y)) return true;
        var at = s.Root.GlobalTransform * new Vector3(p.X, 0, p.Y);
        if (!_ground.TryGetHeight(at, out float h)) return false;
        y = (s.Root.GlobalTransform.AffineInverse() * (at with { Y = h })).Y;
        return true;
    }

    private bool Raise(Street s, Patch cell)
    {
        var b = new LandsideMesh.Build();
        cell.Built.Clear();
        cell.Version = _ground.Version;
        bool all = true;
        Vector3 Up(Vector2 p, float lift)
        {
            all &= Height(s, p, out float y);
            if (cell.Built.Count < 12) cell.Built.Add((p, y));
            return new Vector3(p.X, y + lift, p.Y);
        }
        foreach (var f in cell.Flats)
        {
            b.Polygon([Up(f.A, f.Lift), Up(f.B, f.Lift), Up(f.C, f.Lift), Up(f.D, f.Lift)], Vector3.Up, f.Colour);
            if (!all) return false;
        }
        List<Stand> posts = [.. cell.Posts, .. cell.Fingerposts];
        var stands = posts.ConvertAll(p => Up(p.At, 0));
        var words = cell.Words.ConvertAll(w => Up(w.At, PaintLift + 0.01f));
        if (!all) return false;
        var node = new Node3D { Name = "Cell" };
        if (!b.Empty)
        {
            var flats = b.Node("Flats");
            flats.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            node.AddChild(flats);
        }
        for (int i = 0; i < stands.Count; i++)
        {
            var post = posts[i].Make();
            post.Transform = new Transform3D(new Basis(Vector3.Up, posts[i].Turn), stands[i]);
            float height = posts[i].Height;
            var body = new StaticBody3D { Name = "Solid", CollisionLayer = UnitSport.World.TreeColliders.Layer, CollisionMask = 0 };
            body.AddChild(new CollisionShape3D { Shape = new CylinderShape3D { Radius = 0.07f, Height = height }, Position = Vector3.Up * (height / 2) });
            post.AddChild(body);
            node.AddChild(post);
        }
        for (int i = 0; i < words.Count; i++)
            node.AddChild(LandsideMesh.OnRoad(cell.Words[i].Text, words[i], new Vector3(cell.Words[i].Ahead.X, 0, cell.Words[i].Ahead.Y), WhitePaint, cell.Words[i].Width));
        s.Root.AddChild(node);
        cell.Node = node;
        return true;
    }

    /// <summary>Whether the ground under a drawn cell has changed since (a finer leaf came).</summary>
    private bool Moved(Street s, Patch cell)
    {
        if (cell.Version == _ground.Version) return false;
        cell.Version = _ground.Version;
        foreach (var (at, y) in cell.Built)
            if (Height(s, at, out float now) && MathF.Abs(now - y) > 0.02f) return true;
        return false;
    }
}
