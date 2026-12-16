using System.Runtime.InteropServices;
using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// The traffic's debug drawing (#971, debug menu): each car's way ahead (a generated car's way to its destination in that
/// destination's colour, any other's planned legs in grey) and the traffic endpoints (a post, green a generator, red a
/// destination, yellow both, with an arrow along its heading). Lines through everything, redrawn five times a second.
/// </summary>
public partial class Traffic
{
    /// <summary>Draws every car's way ahead.</summary>
    public bool ShowPaths { get; set; }

    /// <summary>Draws the traffic endpoints.</summary>
    public bool ShowEndpoints { get; set; }

    /// <summary>The endpoints drawn while the traffic tool is in hand (#971), whatever <see cref="ShowEndpoints"/> says.</summary>
    public bool EndpointsHeld { get; set; }

    /// <summary>Draws the paths through lit junctions whose light is green (green) or amber (yellow) now; on red, none (#971).</summary>
    public bool ShowLights { get; set; }

    /// <summary>
    /// Draws, at each lit junction's phase changes, the movers its timing was worked out for (#979, the user): the ending group's
    /// last one (it crosses its line as its amber ends and clears at its clearing speed) and the starting group's first (it
    /// waits at its line, crosses it at green and enters at its entering speed), the pair that set that green's start, on the
    /// plan's own clock: the first reaches the conflict area just as the last has left it.
    /// </summary>
    public bool ShowMovers { get; set; }

    /// <summary>
    /// The timing's trails alone (#979, the user: simpler): each movement of the timing's pairs one trail through its green, grown
    /// from its line by its first mover from green, closed behind its last from its amber's end, in its group's light as it is
    /// now (green, yellow on amber, red), the same trail turning yellow and red when its green ends before it reaches its exit; no
    /// movers, lines or rings.
    /// </summary>
    public bool ShowTrails { get; set; }

    /// <summary>How far from the camera the lit paths are drawn (m).</summary>
    private const float LightsDrawn = 400f;

    private MeshInstance3D? _debugLines;
    private ArrayMesh? _debugMesh;
    private readonly LineBuffer _debugBuffer = new();
    private double _debugDue;

    /// <summary>The ways' stretches drawn this rebuild (#2436): a car's stretch another car already drew is left out.</summary>
    private readonly HashSet<long> _waysDrawn = [];
    private readonly List<(LaneEdge Edge, bool Forward)> _wayLegs = [];
    private int[] _wayStrips = new int[32];

    /// <summary>A stretch of a car's way as drawn, its key (#2436): a hash of its ends to 5 cm and its colour.</summary>
    private static long StretchKey(Vector3 a, Vector3 b, Color colour)
    {
        var (i, j) = ((Vector3I)(a * 20f).Round(), (Vector3I)(b * 20f).Round());
        ulong h = 1469598103934665603UL;
        foreach (int v in (ReadOnlySpan<int>)[i.X, i.Y, i.Z, j.X, j.Y, j.Z, (int)colour.ToRgba32()]) h = (h ^ (uint)v) * 1099511628211UL;
        return (long)h;
    }

    /// <summary>A car's way's width (m).</summary>
    private const float WayWidth = 0.6f;

    /// <summary>Spacing of a way's points along each edge (m), on a grid from the edge's start in its travel direction.</summary>
    private const float WayStep = 4f;

    /// <summary>Legs taken past the drawn way's end, for <see cref="StripOn"/>'s look ahead to the next junction path.</summary>
    private const int WayLegsPast = 8;

    // what the debug drawing costs (#2436, --trafficcheck --drawpaths): CPU µs a rebuild, rebuilds, the most vertices, stretches shared
    private double _drawUs, _drawMaxUs;
    private int _draws, _drawVertices;
    private long _waysShared, _waysOwn;

    /// <summary>The debug drawing's cost since the start (#2436): mean and worst CPU µs a rebuild, rebuilds, most vertices, the share of the ways' stretches left out as drawn by another car.</summary>
    public (double MeanUs, double MaxUs, int Draws, int Vertices, double Shared) DrawCost() =>
        (_draws > 0 ? _drawUs / _draws : 0, _drawMaxUs, _draws, _drawVertices, _waysShared / (double)Math.Max(1, _waysShared + _waysOwn));

    /// <summary>
    /// How far above the road the lines lie (m): on it, drawn over everything (no depth test). Higher, the tilted camera showed
    /// them shifted off their lanes toward it (the user, #971).
    /// </summary>
    private const float DrawLift = 0.1f;

    /// <summary>How far ahead a car's way is drawn (m): a generated car's to its destination at most this.</summary>
    private const float PathDrawn = 600f;

    private static readonly Color[] DestinationColours =
    [
        new(0.2f, 0.6f, 1f), new(1f, 0.55f, 0.1f), new(0.75f, 0.3f, 1f), new(0.1f, 0.9f, 0.8f),
        new(1f, 0.3f, 0.6f), new(0.6f, 1f, 0.2f), new(1f, 0.9f, 0.2f), new(0.5f, 0.5f, 1f),
    ];

    /// <summary>The colour a destination's cars are drawn in.</summary>
    public static Color DestinationColour(int id) => DestinationColours[(id % DestinationColours.Length + DestinationColours.Length) % DestinationColours.Length];

    /// <summary>The debug lines' node, for <c>--origincheck</c>.</summary>
    internal Node3D? DebugLines => _debugLines;

    /// <summary>Draws the debug lines now (<c>--origincheck</c>).</summary>
    internal void DrawDebugNow()
    {
        _debugDue = 0;
        StepDebugDraw(0);
    }

    private void StepDebugDraw(double dt)
    {
        if (!ShowPaths && !ShowEndpoints && !EndpointsHeld && !ShowLights && !ShowMovers && !ShowTrails && !ShowModeGraphs)
        {
            if (_debugLines is not null) _debugLines.Visible = false;
            return;
        }
        if ((_debugDue -= dt) > 0) return;
        // five times a second, every frame for the timing's trails and movers (moving at up to 11 m/s, the user)
        _debugDue = ShowMovers || ShowTrails ? 0 : 0.2;
        long started = Core.CpuClock.Now();
        if (_debugLines is null)
        {
            _debugMesh = new ArrayMesh();
            _debugLines = new MeshInstance3D
            {
                Mesh = _debugMesh,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, NoDepthTest = true,
                    CullMode = BaseMaterial3D.CullModeEnum.Disabled, RenderPriority = 10,
                    // (the trails see-through, the cars under them visible, the user)
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                },
            };
            AddChild(_debugLines);
        }
        _debugLines.Visible = true;
        // its vertices are in this frame's world space: an origin shift moved this child of the container with the frame
        // it was drawn in (#185), so it is back at the identity for the new one (else every line drawn a shift away)
        _debugLines.Transform = Transform3D.Identity;
        // gathered into arrays and handed over in one call (#2436): an ImmediateMesh took two engine calls a vertex
        var mesh = _debugBuffer;
        mesh.Clear();
        int lines = 0;
        if (ShowPaths)
        {
            _waysDrawn.Clear();
            foreach (var car in _cars) lines += DrawWay(mesh, car);
        }
        // the walkers', riders' and trams' ways and graphs (#1060)
        if ((ShowPaths || ShowModeGraphs) && Focus?.Invoke() is { } view) lines += DrawModes(mesh, view);
        if (ShowEndpoints || EndpointsHeld)
            foreach (var s in _endpoints.Values) lines += DrawEndpoint(mesh, s);
        if (ShowLights && _roads is not null && Focus?.Invoke() is { } focus)
        {
            foreach (var e in _roads.Edges)
                if (e.Path is { Site: { } site } path && new Vector2(e.Points[0].X - focus.X, e.Points[0].Z - focus.Z).Length() < LightsDrawn)
                    lines += DrawLit(mesh, e, site, path);
            // the riders' paths (thin) and the crossings (wide), by their own groups (the user, #971)
            foreach (var site in _roads.Signals)
            {
                if (site.Walks.Count + site.Rides.Count == 0) continue;
                var near = site.Walks.Count > 0 ? site.Walks[0].From : site.Rides[0].Points[0];
                if (new Vector2(near.X - focus.X, near.Z - focus.Z).Length() > LightsDrawn) continue;
                double now = Terrain.SignalLamps.Clock();
                foreach (var (points, group, move) in site.Rides)
                {
                    if (group >= site.Plan.Groups.Count || LitColour(site.Plan.State(group, now)) is not { } c) continue;
                    // a riders' right turn giving way to the crossing it crosses (their flasher on): dashed
                    bool yields = move == SignalMoves.Right && site.Plan.Groups.Select((g, k) => (g, k))
                        .Any(x => x.g.Kind == SignalGroupKind.Flasher && x.g.Qualifies == group && site.Plan.State(x.k, now) == SignalAspect.FlashingAmber);
                    for (int i = 0; i + 1 < points.Length; i++, lines++)
                        if (!yields || i % 2 == 0) Ribbon(mesh, points[i] + Vector3.Up * DrawLift, points[i + 1] + Vector3.Up * DrawLift, c, 0.35f);
                }
                foreach (var (from, to, _, group) in site.Walks)
                {
                    if (group >= 0 && LitColour(site.Plan.State(group, now)) is { } c)
                    {
                        Ribbon(mesh, from + Vector3.Up * DrawLift, to + Vector3.Up * DrawLift, c, 2.5f);
                        lines++;
                    }
                }
            }
        }
        // the movers last: drawn over the lit paths
        if ((ShowMovers || ShowTrails) && _roads is not null && Focus?.Invoke() is { } here)
            foreach (var site in _roads.Signals)
                if (site.Lines.Count > 0 && new Vector2(site.Lines[0].Points[0].X - here.X, site.Lines[0].Points[0].Z - here.Z).Length() < LightsDrawn)
                    lines += ShowMovers ? DrawMovers(mesh, site) : DrawTrails(mesh, site);
        mesh.Commit(_debugMesh!);
        double us = Core.CpuClock.Us(Core.CpuClock.Now() - started);
        _drawUs += us;
        _drawMaxUs = Math.Max(_drawMaxUs, us);
        _draws++;
        _drawVertices = Math.Max(_drawVertices, mesh.Count);
    }

    /// <summary>
    /// Debug lines as triangles in plain arrays, reused from one rebuild to the next and handed to an <see cref="ArrayMesh"/> in
    /// one call (#2436: an <see cref="ImmediateMesh"/> took two engine calls a vertex, half a million at 300 cars' ways).
    /// </summary>
    internal sealed class LineBuffer
    {
        private Vector3[] _vertices = new Vector3[6 * 1024];
        private Color[] _colours = new Color[6 * 1024];
        private readonly Godot.Collections.Array _arrays = [];

        /// <summary>The vertices gathered.</summary>
        public int Count { get; private set; }

        public void Clear() => Count = 0;

        /// <summary>Vertices all in one colour.</summary>
        public void Add(ReadOnlySpan<Vector3> vertices, Color colour)
        {
            while (Count + vertices.Length > _vertices.Length)
            {
                Array.Resize(ref _vertices, _vertices.Length * 2);
                Array.Resize(ref _colours, _colours.Length * 2);
            }
            vertices.CopyTo(_vertices.AsSpan(Count));
            _colours.AsSpan(Count, vertices.Length).Fill(colour);
            Count += vertices.Length;
        }

        /// <summary>The lines gathered become <paramref name="mesh"/>'s one surface (none when there are none).</summary>
        public void Commit(ArrayMesh mesh)
        {
            mesh.ClearSurfaces();
            if (Count == 0) return;
            if (_arrays.Count == 0) _arrays.Resize((int)Mesh.ArrayType.Max);
            _arrays[(int)Mesh.ArrayType.Vertex] = _vertices.AsSpan(0, Count).ToArray();
            _arrays[(int)Mesh.ArrayType.Color] = _colours.AsSpan(0, Count).ToArray();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, _arrays);
        }
    }

    /// <summary><see cref="Ribbon(ImmediateMesh, Vector3, Vector3, Color, float)"/> into a <see cref="LineBuffer"/>.</summary>
    internal static void Ribbon(LineBuffer mesh, Vector3 a, Vector3 b, Color colour, float width)
    {
        var across = RibbonAcross(a, b, width);
        mesh.Add([a - across, a + across, b + across, a - across, b + across, b - across], colour);
    }

    /// <summary>Half a ribbon's width across it on the ground; a post (straight up) across east-west.</summary>
    private static Vector3 RibbonAcross(Vector3 a, Vector3 b, float width)
    {
        var d = b - a;
        var across = new Vector3(-d.Z, 0f, d.X);
        return across.LengthSquared() > 1e-6f ? across.Normalized() * (width * 0.5f) : new Vector3(width * 0.5f, 0f, 0f);
    }

    /// <summary>A flat band <paramref name="width"/> m wide from <paramref name="a"/> to <paramref name="b"/> (a line is a pixel from above), seen from both sides.</summary>
    internal static void Ribbon(ImmediateMesh mesh, Vector3 a, Vector3 b, Color colour, float width)
    {
        var d = b - a;
        // across it on the ground; a post (straight up) across east-west
        var across = new Vector3(-d.Z, 0f, d.X);
        across = across.LengthSquared() > 1e-6f ? across.Normalized() * (width * 0.5f) : new Vector3(width * 0.5f, 0f, 0f);
        Vector3[] quad = [a - across, a + across, b + across, a - across, b + across, b - across];
        foreach (var v in quad)
        {
            mesh.SurfaceSetColor(colour);
            mesh.SurfaceAddVertex(v);
        }
    }

    /// <summary>
    /// A car's way ahead, each stretch drawn once whatever number of cars drive it (#2436: a queue drew its lane once a car,
    /// blended over itself), from its points as <see cref="SampleWay"/> last took them while it is on the same leg of the same way.
    /// </summary>
    private int DrawWay(LineBuffer mesh, Vehicle car)
    {
        var way = car.Way ??= new WayDrawing();
        var leg = car.Route.Legs[car.Route.Leg];
        if (way.Leg != leg || !ReferenceEquals(way.Plan, car.Planned) || way.ToId != car.ToId || way.PlanCount != (car.Planned?.Count ?? 0)
            || way.LastLeg != car.Route.Legs[^1] || way.Strip != car.Strip || way.Shift != _wayShifts)
            SampleWay(car, way);
        // (the points it has passed on its leg dropped)
        while (way.First < way.Points.Count && way.Along[way.First] <= car.Route.Arc) way.First++;
        if (way.First >= way.Points.Count) return 0;
        var colour = way.Colour;
        // from its front to its first point ahead its own, then each stretch's ribbon as sampled, unless another car drew it
        Ribbon(mesh, car.Head + Vector3.Up * DrawLift, way.Points[way.First], colour, WayWidth);
        int n = 1;
        var quads = CollectionsMarshal.AsSpan(way.Quads);
        for (int i = way.First + 1; i < way.Points.Count; i++)
        {
            if (_waysDrawn.Add(way.Keys[i]))
            {
                mesh.Add(quads.Slice(i * 6, 6), colour);
                n++;
                _waysOwn++;
            }
            else _waysShared++;
        }
        return n;
    }

    /// <summary>
    /// A car's way as last sampled (#2436): kept while it drives the same leg of the same way (300 cars' ways sampled anew five
    /// times a second cost 13 ms a rebuild), so it is a little short of <see cref="PathDrawn"/> by the end of a long leg.
    /// </summary>
    private sealed class WayDrawing
    {
        /// <summary>Its points ahead, lifted, in this frame's world space.</summary>
        public readonly List<Vector3> Points = [];
        /// <summary>Each point's arc along the leg it was sampled on, the car's then; past that leg <see cref="float.MaxValue"/>.</summary>
        public readonly List<float> Along = [];
        /// <summary>Each point's ribbon from the point before it (none for the first), six vertices a point.</summary>
        public readonly List<Vector3> Quads = [];
        /// <summary>Each point's stretch's <see cref="StretchKey"/>.</summary>
        public readonly List<long> Keys = [];
        public Color Colour;
        /// <summary>The first point still ahead of the car.</summary>
        public int First;
        public (LaneEdge, bool) Leg, LastLeg;
        public object? Plan;
        public int PlanCount, Strip, Shift, ToId;
    }

    /// <summary>Origin shifts so far (#185): a way sampled before the last one is sampled again.</summary>
    private int _wayShifts;

    /// <summary>Samples a car's way ahead into <paramref name="way"/>, on a grid fixed along each edge so that cars on one lane share points.</summary>
    private void SampleWay(Vehicle car, WayDrawing way)
    {
        way.Points.Clear();
        way.Along.Clear();
        way.Quads.Clear();
        way.Keys.Clear();
        way.ToId = car.ToId;
        way.Colour = car.Planned is { Count: > 0 } && car.ToId > 0 ? DestinationColour(car.ToId) : new Color(0.7f, 0.7f, 0.7f, 0.8f);
        way.First = 0;
        way.Leg = car.Route.Legs[car.Route.Leg];
        way.LastLeg = car.Route.Legs[^1];
        way.Plan = car.Planned;
        way.PlanCount = car.Planned?.Count ?? 0;
        way.Strip = car.Strip;
        way.Shift = _wayShifts;
        var up = Vector3.Up * DrawLift;
        // the legs from its own: its planned way to the destination, else the legs its route has planned ahead
        // (only as many as are drawn, and a few past them for the transition strips' look ahead, #2436: a planned way across a
        // town is hundreds of legs, copied and given strips for every car on every rebuild)
        var legs = _wayLegs;
        legs.Clear();
        var current = car.Route.Legs[car.Route.Leg];
        int k = car.Planned?.IndexOf(current) ?? -1;
        var source = k >= 0 ? car.Planned! : car.Route.Legs;
        float reach = -car.Route.Arc;
        int past = 0;
        for (int j = k >= 0 ? k : car.Route.Leg; j < source.Count && past < WayLegsPast; j++)
        {
            legs.Add(source[j]);
            reach += source[j].Item1.Length;
            if (reach > PathDrawn) past++;
        }
        // each leg's strip where a transition steers it, as FollowTransition and HandOver pick it: from the path ahead, else the path behind
        if (_wayStrips.Length < legs.Count) _wayStrips = new int[Math.Max(legs.Count, _wayStrips.Length * 2)];
        var strips = _wayStrips;
        for (int i = 0; i < legs.Count; i++) strips[i] = StripOn(legs, i, i == 0 ? car.Strip : -1);
        float drawn = 0f;
        for (int i = 0; i < legs.Count && drawn < PathDrawn; i++)
        {
            var (edge, forward) = legs[i];
            float from = i == 0 ? car.Route.Arc : 0f;
            for (float s = (Mathf.Floor(from / WayStep) + 1f) * WayStep; s < edge.Length + WayStep && drawn < PathDrawn; s += WayStep, drawn += WayStep)
            {
                float along = Mathf.Min(s, edge.Length);
                var (p, tangent) = edge.Sample(forward ? along : edge.Length - along);
                var dir = forward ? tangent : -tangent;
                var right = new Vector3(-dir.Z, 0f, dir.X).Normalized();
                p += right * LineAt(car, legs, i, along, strips[i]) + up;
                if (way.Points.Count == 0)
                {
                    way.Quads.AddRange((ReadOnlySpan<Vector3>)stackalloc Vector3[6]);
                    way.Keys.Add(0);
                }
                else
                {
                    var q = way.Points[^1];
                    var across = RibbonAcross(q, p, WayWidth);
                    way.Quads.AddRange((ReadOnlySpan<Vector3>)[q - across, q + across, p + across, q - across, p + across, p - across]);
                    way.Keys.Add(StretchKey(q, p, way.Colour));
                }
                way.Points.Add(p);
                way.Along.Add(i == 0 ? along : float.MaxValue);
                if (along >= edge.Length) break;
            }
        }
    }

    /// <summary>The transition strip a car drives on leg <paramref name="i"/> of <paramref name="legs"/>: the one leading to the path ahead, else the one the path behind ends on; -1 none.</summary>
    private static int StripOn(List<(LaneEdge Edge, bool Forward)> legs, int i, int current)
    {
        if (legs[i].Edge.Transition is null || legs[i].Edge.Path is not null) return -1;
        for (int j = i + 1; j < legs.Count; j++)
        {
            if (legs[j].Edge.Path is { } path) return legs[j - 1].Edge.StripAt(legs[j - 1].Forward, atTravelEnd: true, path.FromOffset);
            if (legs[j].Edge.Transition is null) break;
        }
        for (int j = i - 1; j >= 0; j--)
        {
            if (legs[j].Edge.Path is { } path) return legs[j + 1].Edge.StripAt(legs[j + 1].Forward, atTravelEnd: false, -path.ToOffset);
            if (legs[j].Edge.Transition is null) break;
        }
        return current;
    }

    /// <summary>
    /// Where a car drives across leg <paramref name="i"/>, <paramref name="along"/> m into it, right of the edge's line (m): a
    /// junction path's own line; a transition's strip; an approach's lane as its record lays it out, eased onto from its usual line;
    /// else its usual line. The drawing's copy of what <see cref="Approach"/> and <see cref="FollowTransition"/> steer to.
    /// </summary>
    private static float LineAt(Vehicle car, List<(LaneEdge Edge, bool Forward)> legs, int i, float along, int strip)
    {
        var (edge, forward) = legs[i];
        if (edge.Path is not null) return 0f;
        float usual = Keep(car, edge, forward);
        if (strip >= 0 && edge.LaneAt(forward, along, strip) is { } lane) return lane;
        if ((forward ? edge.ApproachAtEnd : edge.ApproachAtStart) is var (approach, back) && approach.MultiLane
            && i + 1 < legs.Count && legs[i + 1].Edge.Path is { } path)
        {
            float d = Mathf.Max(0f, edge.Length - along - back);
            float onto = Mathf.Clamp((approach.Reach + 15f - d) / 15f, 0f, 1f);
            return usual + (approach.LaneCentre - usual) * onto + approach.Lateral(approach.LaneNearest(path.FromOffset), d);
        }
        return usual;
    }

    /// <summary>
    /// A junction path in its light's colour: solid green on green with absolute priority, dashed green on green where it must
    /// yield (a flasher, oncoming traffic for a left from a shared lane, a crossing or bike lane green across it), yellow on amber
    /// or red-amber; nothing on red or off (the user, #971).
    /// </summary>
    private int DrawLit(LineBuffer mesh, LaneEdge e, SignalSite site, JunctionPathInfo path)
    {
        int from = ArmInto(e, site);
        int group = path.Group >= 0 ? path.Group : from >= 0 ? GroupFor(site, from, path.Move) : -1;
        if (group < 0 || group >= site.Plan.Groups.Count) return 0;
        double now = Terrain.SignalLamps.Clock();
        var plan = site.Plan;
        int to = from < 0 ? -1 : Enumerable.Range(0, plan.Arms.Count)
            .FirstOrDefault(k => k != from && plan.Arms[k].Out && SignalPlan.Turn(plan.Arms, from, k) == path.Move, -1);
        var aspect = plan.State(group, now);
        bool yields = aspect == SignalAspect.Green && to >= 0 && plan.YieldsAt(from, to, path.Move, group, now);
        var colour = aspect switch
        {
            SignalAspect.Green => new Color(0.1f, 0.9f, 0.2f),
            SignalAspect.Amber or SignalAspect.RedAmber or SignalAspect.FlashingAmber => new Color(1f, 0.85f, 0.1f),
            _ => (Color?)null,
        };
        if (colour is not { } c) return 0;
        var up = Vector3.Up * DrawLift;
        int n = 0;
        if (!yields)
            for (int i = 0; i + 1 < e.Points.Length; i++, n++) Ribbon(mesh, e.Points[i] + up, e.Points[i + 1] + up, c, 0.8f);
        else
            // dashed: 1.5 m drawn, 1.5 m left out, along the path
            for (float s = 0f; s < e.Length; s += 3f, n++)
            {
                var (a, _) = e.Sample(s);
                var (b, _) = e.Sample(Mathf.Min(s + 1.5f, e.Length));
                Ribbon(mesh, a + up, b + up, c, 0.8f);
            }
        // where its cars wait for a gap (#1046): a white bar across the path where a waiting car's front stops
        foreach (var y in path.Yields)
        {
            var (p, dir) = e.Sample(Mathf.Max(0f, y.At - GapMargin));
            var side = new Vector3(-dir.Z, 0f, dir.X).Normalized() * 1.4f;
            Ribbon(mesh, p - side + up, p + side + up, Colors.White, 0.35f);
            n++;
        }
        return n;
    }

    private static readonly Color EndingMover = new(0.95f, 0.1f, 0.1f), StartingMover = new(0.05f, 0.42f, 0.12f);

    /// <summary>The movers of each pair whose phase change is under way at a junction (see <see cref="ShowMovers"/>, <see cref="ShowTrails"/>).</summary>
    private int DrawMovers(LineBuffer mesh, SignalSite site)
    {
        var plan = site.Plan;
        if (plan.Cycle <= 0) return 0;
        double now = Terrain.SignalLamps.Clock();
        double u = ((now + plan.Offset) % plan.Cycle + plan.Cycle) % plan.Cycle;
        int n = 0;
        foreach (var (pair, ending, starting) in site.Pairs)
        {
            if (pair.Ending >= plan.Groups.Count || pair.Starting >= plan.Groups.Count) continue;
            var groups = plan.Groups;
            foreach (var green in groups[pair.Starting].Intervals.Where(v => v.Aspect == SignalAspect.Green))
            {
                if (green.From < 1e-3f && groups[pair.Starting].Intervals[^1].Aspect == SignalAspect.Green) continue;
                // the ending group's green end before this start, round the cycle
                var ends = groups[pair.Ending].Intervals.Where(v => v.Aspect == SignalAspect.Green).Select(v => (double)v.To).ToList();
                if (ends.Count == 0) continue;
                double start = green.From;
                double end = ends.Select(e => start - (((start - e) % plan.Cycle + plan.Cycle) % plan.Cycle)).Max();
                double crosses = end + pair.Amber;                          // the last one at its line
                // each one shown, and its line, only while it moves: the last one from a moment before its line (it comes on at its
                // clearing speed) until it has left its line's end, the first one from its line at green until it has left its end;
                // each window on its own, round the cycle, so neither is cut off mid-move by the other's
                double? last = Moving(u, plan.Cycle, crosses - Lead, Lead + (Length(ending) + Size(pair.EndingMover).Length) / Math.Max(0.1, pair.ClearSpeed));
                double? first = Moving(u, plan.Cycle, start, (Length(starting) + Size(pair.StartingMover).Length) / Math.Max(0.1, pair.EnterSpeed));
                if (last is null && first is null) continue;
                var up = Vector3.Up * DrawLift;
                // each green a trail (the user): the ending one's held ahead of its last mover to its line's end, the starting one's
                // from its line to its first mover; a crossing has no way, its walkers leave both kerbs at once
                if (last is { } tl)
                {
                    for (int i = 0; i + 1 < ending.Length; i++) Ribbon(mesh, ending[i] + up, ending[i + 1] + up, EndingMover with { A = 0.35f }, 0.25f);
                    float front = (float)((tl - crosses) * pair.ClearSpeed);
                    foreach (bool back in pair.EndingMover == ConflictMover.Walker ? Both : One)
                    {
                        Trail(mesh, ending, front - Size(pair.EndingMover).Length, float.MaxValue, Size(pair.EndingMover).Width, EndingMover with { A = 0.45f }, back);
                        Mover(mesh, ending, front, pair.EndingMover, EndingMover, back);
                    }
                }
                if (first is { } tf)
                {
                    for (int i = 0; i + 1 < starting.Length; i++) Ribbon(mesh, starting[i] + up, starting[i + 1] + up, StartingMover with { A = 0.35f }, 0.25f);
                    float front = (float)((tf - start) * pair.EnterSpeed);
                    foreach (bool back in pair.StartingMover == ConflictMover.Walker ? Both : One)
                    {
                        Trail(mesh, starting, 0, front, Size(pair.StartingMover).Width, StartingMover with { A = 0.45f }, back);
                        Mover(mesh, starting, front, pair.StartingMover, StartingMover, back);
                    }
                }
                // the binding point ringed while either moves: where the starting trail's head meets the ending one's tail
                var meet = (Along(starting, pair.Enter).Point + Along(ending, pair.Clear - 0.5f).Point) * 0.5f;
                for (int k = 0; k < 16; k++)
                {
                    float a = k * Mathf.Tau / 16, b = (k + 1) * Mathf.Tau / 16;
                    Ribbon(mesh, meet + up + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * 2.2f, meet + up + new Vector3(Mathf.Cos(b), 0, Mathf.Sin(b)) * 2.2f, Colors.White, 0.25f);
                }
                n += 3;
            }
        }
        return n;
    }

    /// <summary>A movement as the timing took it: its line (world), group, who moves, its clearing and entering speeds, its amber, its turn.</summary>
    private sealed record Stream(Vector3[] Line, int Group, ConflictMover Who, float Clear, float Enter, float Amber, float Length)
    {
        public SignalMoves Turn { get; } = TurnOf(Line);
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<SignalSite, List<Stream>> _streams = new();
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<SignalPlan, SignalPlan.Conflict[,]> _conflicts = new();

    /// <summary>Which way a line turns, from its first and last stretches: under 30 degrees straight on.</summary>
    private static SignalMoves TurnOf(Vector3[] line)
    {
        Vector3 first = Vector3.Zero, last = Vector3.Zero;
        for (int i = 0; i + 1 < line.Length && first == Vector3.Zero; i++)
            if (line[i].DistanceTo(line[i + 1]) > 0.3f) first = (line[i + 1] - line[i]) with { Y = 0 };
        for (int i = line.Length - 1; i > 0 && last == Vector3.Zero; i--)
            if (line[i].DistanceTo(line[i - 1]) > 0.3f) last = (line[i] - line[i - 1]) with { Y = 0 };
        if (first == Vector3.Zero || last == Vector3.Zero) return SignalMoves.Through;
        // (y of the cross: below 0 a turn right, north to east is -Z to +X)
        float cross = first.Z * last.X - first.X * last.Z;
        return Mathf.Abs(Mathf.Atan2(Mathf.Abs(cross), first.Dot(last))) < Mathf.DegToRad(30) ? SignalMoves.Through
            : cross < 0 ? SignalMoves.Right : SignalMoves.Left;
    }

    /// <summary>A site's movements, every one the timing took (<c>CPAR</c>'s lines).</summary>
    private static List<Stream> StreamsOf(SignalSite site) =>
        site.Lines.Where(l => l.Line.Group < site.Plan.Groups.Count && l.Line.ClearSpeed > 0 && l.Line.EnterSpeed > 0)
            .Select(l => new Stream(l.Points, l.Line.Group, l.Line.Mover, l.Line.ClearSpeed, l.Line.EnterSpeed, l.Line.Amber, Length(l.Points))).ToList();

    /// <summary>
    /// Whether arm <paramref name="arm"/>'s crossing has walkers on it at plan time <paramref name="u"/>: from its green until the
    /// last to step off as it ended has crossed (the longest of its walkers' lines at their clearing speed).
    /// </summary>
    private static bool Crossing(SignalPlan plan, List<Stream> streams, int arm, double u)
    {
        // (the half a car turning in crosses: the departing one of a two-stage crossing, #1030)
        int g = plan.Groups.FindIndex(x => x.Kind == SignalGroupKind.Pedestrian && x.Arm == arm && x.Half != CrossingHalf.Arriving);
        if (g < 0) return false;
        double walk = 0;
        foreach (var s in streams)
            if (s.Group == g) walk = Math.Max(walk, s.Length / s.Clear);
        if (walk <= 0) walk = plan.Arms[arm].CrossingM / 1.2;
        var v = plan.Groups[g].Intervals;
        for (int i = 0; i < v.Count; i++)
        {
            if (v[i].Aspect != SignalAspect.Green || (v[i].From < 1e-3f && v[^1].Aspect == SignalAspect.Green)) continue;
            double end = v[i].To >= plan.Cycle - 1e-3f && v[0].Aspect == SignalAspect.Green ? plan.Cycle + v[0].To : v[i].To;
            if (Moving(u, plan.Cycle, v[i].From, end - v[i].From + walk) is not null) return true;
        }
        return false;
    }

    /// <summary>
    /// Each movement's trail through its greens (see <see cref="ShowTrails"/>): its head at its entering speed from its line at
    /// green, its tail at its clearing speed from its line at the end of its amber, one trail from its green until its tail has
    /// left its line's end, coloured by its group's light now.
    /// </summary>
    private int DrawTrails(LineBuffer mesh, SignalSite site)
    {
        var plan = site.Plan;
        if (plan.Cycle <= 0) return 0;
        double now = Terrain.SignalLamps.Clock();
        double u = ((now + plan.Offset) % plan.Cycle + plan.Cycle) % plan.Cycle;
        var streams = _streams.GetValue(site, StreamsOf);
        int n = 0;
        foreach (var s in streams)
        {
            var v = plan.Groups[s.Group].Intervals;
            var aspect = plan.State(s.Group, now);
            // dashed where it must yield, as the green paths (the user: a riders' right turn across a green crossing, a flasher)
            int from = plan.Groups[s.Group].Arm;
            int to = s.Who == ConflictMover.Walker || from < 0 || from >= plan.Arms.Count ? -1 : Enumerable.Range(0, plan.Arms.Count)
                .FirstOrDefault(k => k != from && plan.Arms[k].Out && SignalPlan.Turn(plan.Arms, from, k) == s.Turn, -1);
            // (and, where the plan lets it go across that arm's crossing with the walkers, a permissive conflict, for as long as
            // their trail is on it: their yellow and the red after it too; a protected turn the conflict times keep apart never, the user)
            var conflicts = _conflicts.GetValue(plan, p => p.Conflicts());
            int walk = to < 0 ? -1 : plan.Groups.FindIndex(x => x.Kind == SignalGroupKind.Pedestrian && x.Arm == to && x.Half != CrossingHalf.Arriving);
            // (on its yellow and red too: its last ones on it still give way, the user)
            bool yields = to >= 0 && (plan.YieldsAt(from, to, s.Turn, s.Group, now)
                || walk >= 0 && conflicts[s.Group, walk] == SignalPlan.Conflict.Permissive && Crossing(plan, streams, to, u));
            var colour = aspect switch
            {
                SignalAspect.Green => Colors.LimeGreen,
                SignalAspect.Amber or SignalAspect.RedAmber or SignalAspect.FlashingAmber => Colors.Yellow,
                _ => EndingMover,
            };
            for (int i = 0; i < v.Count; i++)
            {
                // each green from its start (a green over the cycle's seam from its piece before the seam), to its end round the cycle
                if (v[i].Aspect != SignalAspect.Green || (v[i].From < 1e-3f && v[^1].Aspect == SignalAspect.Green)) continue;
                double start = v[i].From, end = v[i].To;
                if (end >= plan.Cycle - 1e-3f && v[0].Aspect == SignalAspect.Green) end = plan.Cycle + v[0].To;
                double crosses = end + s.Amber;
                double span = crosses - start + (s.Length + Size(s.Who).Length) / s.Clear;
                if (Moving(u, plan.Cycle, start, span) is not { } t) continue;
                float head = (float)((t - start) * s.Enter), tail = (float)((t - crosses) * s.Clear) - Size(s.Who).Length;
                foreach (bool back in s.Who == ConflictMover.Walker ? Both : One)
                {
                    float a = Mathf.Max(0, tail), b = Mathf.Min(head, s.Length);
                    if (!yields) Trail(mesh, s.Line, a, b, TrailWidth(s.Who), colour with { A = 0.45f }, back);
                    // 1.5 m drawn, 1.5 m left out, the dashes fixed along the line as its ends move
                    else for (float d = Mathf.Floor(a / 3f) * 3f; d < b; d += 3f)
                        if (Mathf.Min(d + 1.5f, b) > Mathf.Max(d, a))
                            Trail(mesh, s.Line, Mathf.Max(d, a), Mathf.Min(d + 1.5f, b), TrailWidth(s.Who), colour with { A = 0.45f }, back);
                }
                n++;
            }
        }
        return n;
    }

    private static readonly bool[] One = [false], Both = [false, true];

    /// <summary>A trail drawn alone a little wider than its mover, a walkers' one wide enough to see.</summary>
    private static float TrailWidth(ConflictMover who) => who == ConflictMover.Walker ? 1.2f : Size(who).Width + 0.4f;

    /// <summary>A trail along <paramref name="line"/> from <paramref name="from"/> to <paramref name="to"/> m (clamped to the line), from its far end when <paramref name="back"/>.</summary>
    private static void Trail(LineBuffer mesh, Vector3[] line, float from, float to, float width, Color colour, bool back)
    {
        float along = 0;
        var up = Vector3.Up * (DrawLift + 0.02f);
        for (int k = 0; k + 1 < line.Length; k++)
        {
            var (a, b) = back ? (line[line.Length - 1 - k], line[line.Length - 2 - k]) : (line[k], line[k + 1]);
            float len = a.DistanceTo(b);
            float s0 = Mathf.Max(from, along), s1 = Mathf.Min(to, along + len);
            if (s1 > s0 && len > 1e-4f) Ribbon(mesh, a.Lerp(b, (s0 - along) / len) + up, a.Lerp(b, (s1 - along) / len) + up, colour, width);
            along += len;
        }
    }

    /// <summary>The last mover comes on this long (s) before its line, so it is seen arriving at its clearing speed.</summary>
    private const double Lead = 1.5;

    /// <summary>The plan time in [<paramref name="from"/>, <paramref name="from"/> + <paramref name="span"/>] that is <paramref name="u"/> round the cycle; null outside.</summary>
    private static double? Moving(double u, double cycle, double from, double span)
    {
        double into = ((u - from) % cycle + cycle) % cycle;
        return into <= span ? from + into : null;
    }

    private static float Length(Vector3[] line)
    {
        float l = 0;
        for (int i = 0; i + 1 < line.Length; i++) l += line[i].DistanceTo(line[i + 1]);
        return l;
    }

    private static (float Length, float Width) Size(ConflictMover who) =>
        who switch { ConflictMover.Bike => (1.8f, 0.7f), ConflictMover.Walker => (0.7f, 0.7f), ConflictMover.Tram => (30f, 2.4f), _ => (4.5f, 1.9f) };

    /// <summary>
    /// A mover drawn as its footprint, its front <paramref name="along"/> m along <paramref name="line"/> (before its start: on back
    /// along the first stretch), or along it from its far end when <paramref name="back"/> (a crossing's other kerb).
    /// </summary>
    private static void Mover(LineBuffer mesh, Vector3[] line, float along, ConflictMover who, Color colour, bool back)
    {
        var (length, width) = Size(who);
        var (front, dir) = back && line.Length == 2 ? Along([line[1], line[0]], along) : Along(line, along);
        var rear = front - dir * length;
        var up = Vector3.Up * (DrawLift + 0.05f);
        // a white rim, to stand out on the lit paths and the asphalt
        Ribbon(mesh, rear - dir * 0.15f + up, front + dir * 0.15f + up, Colors.White, width + 0.3f);
        Ribbon(mesh, rear + up, front + up, colour, width);
    }

    /// <summary>The point <paramref name="s"/> m along a polyline and its direction there; before its start or past its end, on along its end stretch.</summary>
    private static (Vector3 Point, Vector3 Dir) Along(Vector3[] line, float s)
    {
        if (line.Length < 2) return (line.Length > 0 ? line[0] : Vector3.Zero, Vector3.Forward);
        if (s <= 0)
        {
            var d0 = (line[1] - line[0]).Normalized();
            return (line[0] + d0 * s, d0);
        }
        for (int i = 0; i + 1 < line.Length; i++)
        {
            float len = line[i].DistanceTo(line[i + 1]);
            var d = (line[i + 1] - line[i]) / Mathf.Max(len, 1e-4f);
            if (s <= len || i + 2 == line.Length) return (line[i] + d * s, d);
            s -= len;
        }
        return (line[^1], (line[^1] - line[^2]).Normalized());
    }

    /// <summary>A lit path's colour for an aspect: green, yellow on amber, none on red or off.</summary>
    private static Color? LitColour(SignalAspect aspect) => aspect switch
    {
        SignalAspect.Green => new Color(0.1f, 0.9f, 0.2f),
        SignalAspect.Amber or SignalAspect.RedAmber or SignalAspect.FlashingAmber => new Color(1f, 0.85f, 0.1f),
        _ => null,
    };

    /// <summary>The plan arm a path leaves from: its approach's (the road arriving at its start, or the short piece before that).</summary>
    private int ArmInto(LaneEdge e, SignalSite site)
    {
        foreach (var (into, forward) in _roads!.Entering(e.KeyStart))
        {
            if ((forward ? into.ApproachAtEnd : into.ApproachAtStart) is var (a, _) && a.Site == site) return a.Arm;
            if (into.Length > PathGap) continue;
            foreach (var (before, beforeForward) in _roads.Entering(forward ? into.KeyStart : into.KeyEnd))
                if ((beforeForward ? before.ApproachAtEnd : before.ApproachAtStart) is var (b, _) && b.Site == site) return b.Arm;
        }
        return -1;
    }

    private int DrawEndpoint(LineBuffer mesh, EndpointState s)
    {
        if (s.Edge is null) return 0;
        var (p, tangent) = s.Edge.Sample(s.Pos);
        var heading = s.Forward ? tangent : -tangent;
        var colour = s.Ep.Generates && s.Ep.Destination ? Colors.Yellow : s.Ep.Generates ? Colors.LimeGreen : Colors.Red;
        var top = p + Vector3.Up * 8f;
        var side = new Vector3(-heading.Z, 0f, heading.X);
        var tip = top + heading * 5f;
        Vector3[] segments =
        [
            p, top,
            top, tip,
            tip, tip - heading * 1.5f + side * 1f,
            tip, tip - heading * 1.5f - side * 1f,
        ];
        for (int i = 0; i + 1 < segments.Length; i += 2) Ribbon(mesh, segments[i], segments[i + 1], colour, 0.8f);
        // its colour as a destination: a ring at its foot
        if (s.Ep.Destination)
            for (int i = 0; i < 12; i++)
            {
                float a = i * Mathf.Tau / 12f, b = (i + 1) * Mathf.Tau / 12f;
                Ribbon(mesh, p + new Vector3(Mathf.Cos(a), 0.3f, Mathf.Sin(a)) * 4f, p + new Vector3(Mathf.Cos(b), 0.3f, Mathf.Sin(b)) * 4f,
                    DestinationColour(s.Ep.Id), 0.8f);
            }
        return 4;
    }
}
