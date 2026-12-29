using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Core;
using UnitSport.Styles;
using UnitSport.Terrain;

namespace UnitSport.World.Ropeways;

/// <summary>
/// What the lifts stand on near an eye (#3383, R3): each line's two stations (<see cref="LiftStationParts"/>), its pylons
/// (<see cref="LiftPylon"/>), the cables hanging between them and the turning bull wheels, solid where a body may meet them.
/// One piece is built a frame; past <see cref="NearM"/> the tiles' own baked cable is drawn (<c>world_lifts_near</c>). On a
/// server only what its bots can touch, undrawn. Its children hold world positions and are moved with the origin.
/// </summary>
public partial class LiftWorks : Node3D, IOriginContainer
{
    /// <summary>Drawn within the first of an eye and let go past the second, m.</summary>
    public const float NearM = 1200, DropM = 1450;
    /// <summary>What is thinner than a hand is not drawn further than this, m.</summary>
    private const float DetailM = 260;
    /// <summary>Bodies alone (a server): what is within this of a bot, m.</summary>
    private const float SolidM = 200;
    /// <summary>The terrain under a piece moved by more than this since it was built: it is built again, m.</summary>
    private const float Moved = 0.25f;
    private static readonly StringName NearGlobal = "world_lifts_near";

    private readonly RopewayService _service;
    private readonly IWorldGround _ground;
    private readonly Action<List<Vector3>> _eyes;
    private readonly bool _solidOnly;
    private readonly ShaderMaterial? _material, _rope;
    private readonly Dictionary<long, Works> _works = new();
    private readonly List<Vector3> _at = new();
    private readonly List<long> _gone = new();
    private readonly HashSet<long> _want = new();
    private double _wait;
    private int _rebuilt, _version;
    /// <summary><c>--no-liftworks blink</c>: there every other half second, so that one <c>--perflog</c> has both, whatever else the machine does.</summary>
    private static readonly bool Blink = CmdArgs.Value("--no-liftworks") == "blink";
    private int _clocked, _buildFrames;
    private double _clockedMs, _clockedWorst, _buildMs, _buildWorst;
    /// <summary>Something may be left to build; otherwise nothing is asked again before the next poll.</summary>
    private bool _building;

    /// <summary>This client's.</summary>
    public static LiftWorks? Instance { get; private set; }

    /// <summary>One piece: a station (0 the bottom's, 1 the top's) or a pylon (2 and on), and the terrain it was built for.</summary>
    private sealed class Piece
    {
        public required int Index;
        /// <summary>Metres up the line.</summary>
        public required float S;
        public Node3D? Node;
        /// <summary>The terrain it was built on, m in the world's frame then, and where it was asked, in the piece's own axes.</summary>
        public float Ground;
        public bool Stale = true;
    }

    private sealed class Works
    {
        public required RopewayLine Line;
        public required Piece[] Pieces;
        public MeshInstance3D? Cable;
        public readonly List<Node3D> Wheels = new();
        public double Nearest;
    }

    /// <param name="eyes">Adds where the camera and the bodies are that need them, in this frame.</param>
    public LiftWorks(RopewayService service, IWorldGround ground, Action<List<Vector3>> eyes, bool solidOnly)
    {
        Name = "LiftWorks";
        (_service, _ground, _eyes, _solidOnly) = (service, ground, eyes, solidOnly);
        if (solidOnly) return;
        _material = StyleKit.Material(MaterialRole.Ropeway);
        _rope = StyleKit.Material(MaterialRole.RopewayCable);
    }

    public LiftWorks() : this(null!, null!, _ => { }, true) { }

    public override void _EnterTree()
    {
        if (_solidOnly) return;
        Instance = this;
        RenderingServer.GlobalShaderParameterSet(NearGlobal, NearM);
    }

    public override void _ExitTree()
    {
        if (Instance != this) return;
        Instance = null;
        RenderingServer.GlobalShaderParameterSet(NearGlobal, 0f);
    }

    /// <summary>A line's station as it stands, null while it does not.</summary>
    public Node3D? Station(long line, bool top) => _works.TryGetValue(line, out var w) ? w.Pieces[top ? 1 : 0].Node : null;

    /// <summary>For the checks: every piece near is built.</summary>
    public bool Whole => _works.Count > 0 && _works.Values.All(w => w.Pieces.All(p => !p.Stale || w.Line.Goods && p.Index < 2));

    public override void _Process(double delta)
    {
        if (_ground?.Origin is not { } origin) return;
        if (Blink)
        {
            Visible = Time.GetTicksMsec() / 500 % 2 == 0;
            if (!Visible) return;
            long from = System.Diagnostics.Stopwatch.GetTimestamp();
            Work(delta, origin);
            Clocked(System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds);
            return;
        }
        Work(delta, origin);
    }

    /// <summary>For the blinking run: what this script took a frame, said every 1,000 frames it was there; those it built in apart.</summary>
    private void Clocked(double ms)
    {
        if (_building) { _buildFrames++; _buildMs += ms; _buildWorst = Math.Max(_buildWorst, ms); return; }
        (_clocked, _clockedMs, _clockedWorst) = (_clocked + 1, _clockedMs + ms, Math.Max(_clockedWorst, ms));
        if (_clocked < 1000) return;
        GD.Print(FormattableString.Invariant($"[liftworks] {_works.Count} lines: {_clockedMs / _clocked:0.0000} ms a frame, worst {_clockedWorst:0.000}; {_buildFrames} frames building or looking, {_buildMs:0.0} ms in all, worst {_buildWorst:0.0}"));
        (_clocked, _clockedMs, _clockedWorst) = (0, 0, 0);
    }

    private void Work(double delta, WorldOrigin origin)
    {
        if ((_wait -= delta) <= 0)
        {
            _wait = 0.5;
            Poll(origin);
            _building = true;
        }
        if (_building) _building = BuildOne(origin);
        foreach (var (_, w) in _works)
        {
            if (w.Wheels.Count == 0 || w.Nearest > 400) continue;
            // the rope's own way: a detachable carrier is slow in the station, the wheel is not
            double turn = RopewayService.TimeOf(w.Line) * w.Line.Speed / Math.Max(0.3, w.Line.Side / 2) % Math.Tau;
            foreach (var wheel in w.Wheels) wheel.Rotation = new Vector3(0, (float)turn, 0);
        }
    }

    private void Poll(WorldOrigin origin)
    {
        if (_service.Rebuilt != _rebuilt)
        {
            _rebuilt = _service.Rebuilt;
            foreach (var (_, w) in _works) Free(w);
            _works.Clear();
        }
        _at.Clear();
        _eyes(_at);
        _want.Clear();
        float near = _solidOnly ? SolidM : NearM, drop = _solidOnly ? SolidM * 1.5f : DropM;
        foreach (var eye in _at)
        {
            var (e, n) = origin.ToLv95(eye);
            foreach (var line in _service.Near(e, n))
            {
                double d = Distance(line, e, n);
                bool stands = _works.TryGetValue(line.Key, out var w);
                if (d > (stands ? drop : near)) continue;
                if (!stands) _works[line.Key] = w = Plan(line);
                w!.Nearest = _want.Add(line.Key) ? d : Math.Min(w.Nearest, d);
            }
        }
        _gone.Clear();
        foreach (var (key, _) in _works) if (!_want.Contains(key)) _gone.Add(key);
        foreach (long key in _gone)
        {
            Free(_works[key]);
            _works.Remove(key);
        }
        if (_ground.Version == _version) return;
        _version = _ground.Version;
        foreach (var (_, w) in _works)
            foreach (var p in w.Pieces)
                if (p.Node != null && !p.Stale && _ground.TryGetHeight(p.Node.GlobalPosition, out float h) && Math.Abs(h - p.Node.GlobalPosition.Y - p.Ground) > Moved)
                    p.Stale = true;
    }

    /// <summary>From a point to the line on the map, m.</summary>
    private static double Distance(RopewayLine line, double e, double n)
    {
        double best = double.MaxValue;
        var (e0, n0, _, _, _) = line.At(0);
        foreach (float s in line.Arc)
        {
            var (e1, n1, _, _, _) = line.At(s);
            double ax = e0 - e, ay = n0 - n, dx = e1 - e0, dy = n1 - n0;
            (e0, n0) = (e1, n1);
            double t = Math.Clamp(-(ax * dx + ay * dy) / Math.Max(1e-9, dx * dx + dy * dy), 0, 1);
            double x = ax + dx * t, y = ay + dy * t;
            best = Math.Min(best, x * x + y * y);
        }
        return Math.Sqrt(best);
    }

    private static Works Plan(RopewayLine line)
    {
        var pieces = new List<Piece> { new() { Index = 0, S = 0 }, new() { Index = 1, S = line.Length } };
        var supports = line.Supports;
        for (int i = 2; i < supports.Count - 2; i++) pieces.Add(new Piece { Index = i, S = supports[i].S });
        return new Works { Line = line, Pieces = [.. pieces] };
    }

    private static void Free(Works w)
    {
        w.Cable?.QueueFree();
        foreach (var p in w.Pieces) p.Node?.QueueFree();
    }

    /// <summary>Builds the first piece that is missing or stale and has its terrain; false when there is none.</summary>
    private bool BuildOne(WorldOrigin origin)
    {
        foreach (var (_, w) in _works)
        {
            if (w.Cable == null && !_solidOnly)
            {
                AddChild(w.Cable = Cable(w.Line, origin));
                return true;
            }
            foreach (var p in w.Pieces)
            {
                if (!p.Stale || p.Index < 2 && w.Line.Goods) continue;
                var (e, n, alt, de, dn) = w.Line.At(p.S);
                var at = origin.ToWorld(e, n, alt);
                if (!_ground.TryGetHeight(at, out float ground)) continue;   // not loaded yet
                if (p.Node != null)
                {
                    w.Wheels.RemoveAll(x => p.Node.IsAncestorOf(x));
                    p.Node.QueueFree();
                }
                p.Stale = false;
                p.Node = p.Index < 2 ? Station(w, p.Index == 1, origin) : Pylon(w.Line, at, ground, origin.ToWorld(e + de * 10, n + dn * 10, alt));
                if (p.Node == null) continue;
                p.Ground = _ground.TryGetHeight(p.Node.Position, out float h) ? h - p.Node.Position.Y : 0;
                AddChild(p.Node);
                return true;
            }
        }
        return false;
    }

    private Node3D Station(Works w, bool top, WorldOrigin origin)
    {
        var plan = LiftStationPlan.Of(w.Line, top);
        var frame = plan.Frame(origin, _ground);
        float Ground(float right, float up) => _ground.TryGetHeight(frame * new Vector3(right, 0, -up), out float h) ? h - frame.Origin.Y : 0;
        var node = Assemble($"Station_{w.Line.Key}_{(top ? "top" : "bottom")}", LiftStationParts.Build(plan, Ground, covered: w.Line.Closed(top)), frame);
        if (_solidOnly || plan.WheelRadius <= 0) return node;
        var wheel = new MeshInstance3D { Name = "Wheel", Mesh = LiftMesh.Build(LiftStationParts.Wheel(plan.WheelRadius)), MaterialOverride = _material, Position = plan.Wheel.Local() };
        node.AddChild(wheel);
        w.Wheels.Add(wheel);
        return node;
    }

    private Node3D? Pylon(RopewayLine line, Vector3 at, float ground, Vector3 on)
    {
        float drop = at.Y - ground;
        if (drop < LiftPylon.Least) return null;
        var up = (on - at) with { Y = 0 };
        up = up.LengthSquared() < 1e-6f ? Vector3.Forward : up.Normalized();
        return Assemble("Pylon", LiftPylon.Build(line, drop), new Transform3D(new Basis(up.Cross(Vector3.Up), Vector3.Up, -up), at));
    }

    /// <summary>A node of these parts: the large ones and, near by, the thin ones, and a body for the solid ones.</summary>
    private Node3D Assemble(string name, List<LiftPart> parts, Transform3D at)
    {
        var node = new Node3D { Name = name, Transform = at };
        if (!_solidOnly) Draw(node, parts, _material!, NearM);
        var body = new StaticBody3D { Name = "Solid" };
        LiftMesh.Solids(parts, body);
        node.AddChild(body);
        return node;
    }

    private static readonly Lazy<StandardMaterial3D> Panes = new(() => StyleKit.Glass(new StandardMaterial3D
    {
        AlbedoColor = new Color(0.10f, 0.14f, 0.17f, 0.35f), Roughness = 0.08f, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
    }));

    private static void Draw(Node3D node, List<LiftPart> parts, Material material, float far)
    {
        static bool Thin(LiftPart p) => p.Surface != LiftSurface.Glass && (p.Shape == LiftShape.Tube ? Math.Max(p.Size.X, p.Size.Z) < 0.045f : p.Size[(int)p.Size.MinAxisIndex()] < 0.06f && p.Surface is LiftSurface.Grating or LiftSurface.Rubber);
        if (LiftMesh.Build(parts.Where(p => !Thin(p) && p.Surface != LiftSurface.Glass)) is { } mesh)
            node.AddChild(new MeshInstance3D { Name = "Mesh", Mesh = mesh, MaterialOverride = material, VisibilityRangeEnd = far });
        // panes one sees through near by, and as dark as they are from further off
        if (LiftMesh.Build(parts.Where(p => p.Surface == LiftSurface.Glass)) is { } panes)
        {
            node.AddChild(new MeshInstance3D { Name = "Glass", Mesh = panes, MaterialOverride = Panes.Value, VisibilityRangeEnd = DetailM, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            if (far > 0) node.AddChild(new MeshInstance3D { Name = "GlassFar", Mesh = panes, MaterialOverride = material, VisibilityRangeBegin = DetailM, VisibilityRangeEnd = far, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
        if (LiftMesh.Build(parts.Where(Thin)) is { } thin)
            node.AddChild(new MeshInstance3D { Name = "Detail", Mesh = thin, MaterialOverride = material, VisibilityRangeEnd = DetailM, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        ZoomRanges.TrackTree(node);   // a zoomed view sees them further
    }

    // ---- the cables -----------------------------------------------------------------------------

    private MeshInstance3D Cable(RopewayLine line, WorldOrigin origin)
    {
        var (e0, n0, alt0, _, _) = line.At(0);
        var first = origin.ToWorld(e0, n0, alt0);
        var mesh = CableMesh(line, (s, side) =>
        {
            var (e, n, _, de, dn) = line.At(s);
            return origin.ToWorld(e - dn * side, n + de * side, line.Rail(s)) - first;   // where the grips run
        });
        return new MeshInstance3D { Name = $"Cable_{line.Key}", Mesh = mesh, MaterialOverride = _rope, Position = first, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    /// <summary>
    /// A line's cables as strips the shader turns to the eye: the way up, the way down and round the wheels. A cable car's: two track
    /// cables a side and the rope that hauls between them.
    /// </summary>
    /// <param name="at">A place at metres up the line and metres to the left.</param>
    internal static ArrayMesh CableMesh(RopewayLine line, Func<float, float, Vector3> at)
    {
        var (v, along, uv, idx) = (new List<Vector3>(), new List<Vector3>(), new List<Vector2>(), new List<int>());
        void Strip(List<Vector3> p, float radius)
        {
            int start = v.Count;
            for (int i = 0; i < p.Count; i++)
            {
                var way = (p[Math.Min(i + 1, p.Count - 1)] - p[Math.Max(i - 1, 0)]).Normalized();
                foreach (float side in new[] { -1f, 1f })
                {
                    v.Add(p[i]);
                    along.Add(way);
                    uv.Add(new Vector2(side, radius));
                }
                if (i > 0) idx.AddRange([start + 2 * i - 2, start + 2 * i - 1, start + 2 * i, start + 2 * i - 1, start + 2 * i + 1, start + 2 * i]);
            }
        }
        var stops = new List<float>();
        var supports = line.Supports;
        for (int i = 1; i < supports.Count; i++)
        {
            float a = supports[i - 1].S, b = supports[i].S;
            int n = Math.Clamp((int)MathF.Ceiling((b - a) / 12), 1, 24);
            for (int k = 0; k < n; k++) stops.Add(Mathf.Lerp(a, b, k / (float)n));
        }
        // finer where the way bends out of a station
        for (float s = 2; s < 30 && s < line.Length / 2; s += 2) stops.AddRange([s, line.Length - s]);
        stops.Add(line.Length);
        stops.Sort();
        List<Vector3> Way(float side, float down) => stops.ConvertAll(s => at(s, side) - new Vector3(0, down, 0));
        if (line.Shuttle)
            foreach (float side in new[] { 0f, line.Side })
            {
                Strip(Way(side - 0.35f, 0), 0.028f);
                Strip(Way(side + 0.35f, 0), 0.028f);
                Strip(Way(side, 0.35f), 0.015f);
            }
        else if (line.Goods) Strip(Way(0, 0), 0.012f);
        else
        {
            float radius = line.Kind switch { RopewayKind.Gondola => 0.026f, RopewayKind.Chair => 0.022f, _ => 0.009f };
            Strip(Way(0, 0), radius);
            Strip(Way(line.Side, 0), radius);
            foreach (bool top in new[] { false, true })
            {
                float s = top ? line.Length : 0;
                Vector3 a = at(s, 0), b = at(s, line.Side), mid = (a + b) / 2, half = a - mid;
                var on = (top ? at(s, 0) - at(s - 1, 0) : at(0, 0) - at(1, 0)) with { Y = 0 };
                on = on.Normalized() * half.Length();
                var round = new List<Vector3>();
                for (int k = 0; k <= 16; k++) round.Add(mid + half * Mathf.Cos(Mathf.Pi * k / 16) + on * Mathf.Sin(Mathf.Pi * k / 16));
                Strip(round, radius);
            }
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = v.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = along.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uv.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = idx.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    // ---- the model viewer -------------------------------------------------------------------------

    /// <summary>A line up an even slope, for the viewer.</summary>
    private static RopewayLine Sample(RopewayKind kind, int seats, bool? detachable = null)
    {
        var line = new RopewayLine(kind == RopewayKind.CableCar ? RopewayKind.Gondola : kind, [2600000, 2600000, 2600000, 2600000], [1130000, 1130120, 1130280, 1130400], [1500, 1516, 1534, 1550]);
        string osm = kind switch
        {
            RopewayKind.CableCar => "cable_car", RopewayKind.Gondola => "gondola", RopewayKind.Chair => "chair_lift", RopewayKind.TBar => "t-bar", _ => "rope_tow",
        };
        line.Apply(new Terrain.Format.RopewayInfo(2600000, 1130000, 2600000, 1130400, osm, 0, seats, detachable, "") { Ground0 = 1495, Ground1 = 1545 });
        return line;
    }

    [Showcase("World", "Lift stations")]
    private static IEnumerable<(string Name, Func<Node3D> Make)> Showcase()
    {
        foreach (var (name, kind, seats, detachable) in new (string, RopewayKind, int, bool?)[]
        {
            ("chairlift, 2 seats", RopewayKind.Chair, 2, false), ("chairlift, 6 seats, detachable", RopewayKind.Chair, 6, true),
            ("gondola", RopewayKind.Gondola, 8, null), ("cable car", RopewayKind.CableCar, 80, null), ("T-bar", RopewayKind.TBar, 2, null), ("rope tow", RopewayKind.RopeTow, 1, null),
        })
        {
            foreach (bool top in new[] { false, true })
                yield return ($"{name}, {(top ? "top" : "bottom")} station", () =>
                {
                    var plan = LiftStationPlan.Of(Sample(kind, seats, detachable), top);
                    var node = new Node3D();
                    var material = StyleKit.Material(MaterialRole.Ropeway);
                    Draw(node, LiftStationParts.Build(plan, (_, _) => 0), material, 0);
                    if (plan.WheelRadius > 0) node.AddChild(new MeshInstance3D { Mesh = LiftMesh.Build(LiftStationParts.Wheel(plan.WheelRadius)), MaterialOverride = material, Position = plan.Wheel.Local() });
                    return node;
                });
            yield return ($"{name}, pylon", () =>
            {
                var node = new Node3D();
                Draw(node, LiftPylon.Build(Sample(kind, seats, detachable), 12), StyleKit.Material(MaterialRole.Ropeway), 0);
                foreach (var part in node.GetChildren()) ((Node3D)part).Position += Vector3.Up * 12;
                return node;
            });
        }
        // the cable cars short of room: one platform between the tracks, one cabin alone
        foreach (var (name, island, only) in new (string, bool, int?)[] { ("cable car, one platform between", true, null), ("cable car, one cabin served", false, 0) })
            yield return ($"{name}, bottom station", () =>
            {
                var line = Sample(RopewayKind.CableCar, 80);
                line.Apply(new Terrain.Format.RopewayInfo(2600000, 1130000, 2600000, 1130400, "cable_car", 0, 80, null, "") { Ground0 = 1495, Ground1 = 1545, Island = island, Only = only });
                var node = new Node3D();
                Draw(node, LiftStationParts.Build(LiftStationPlan.Of(line, false), (_, _) => 0), StyleKit.Material(MaterialRole.Ropeway), 0);
                return node;
            });
    }
}
