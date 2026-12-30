using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Styles;
using UnitSport.Terrain;

namespace UnitSport.World.Ropeways;

/// <summary>
/// The magic carpets near (#3383): each one's belt laid over the ground from its foot to its top, its ribs running up it by the shared
/// clock, a drive and stop posts beside it, and all of it solid, with a slope to the snow on both sides so that nobody trips over its
/// edge. What carries people is <see cref="LiftCarpet"/> through <c>FootPlayer.Carpet.cs</c>. The meshes are built once a carpet; only the
/// ribs move, as instances.
/// </summary>
public partial class MagicCarpets : Node3D, IOriginShiftAware
{
    /// <summary>How near an eye a carpet is laid, and how far it stays; the same where it is only solid; how near its ribs run, m.</summary>
    private const float NearM = 500, DropM = 600, SolidM = 80, RibsM = 120;
    /// <summary>Heights asked for in one frame.</summary>
    private const int Asks = 60;
    /// <summary>To the right of the middle, m: the snow beside it, the belt's edges, its middle.</summary>
    private static readonly float[] Lanes = [-Foot, -Edge, 0, Edge, Foot];
    /// <summary>Half the belt with its rails, and where the slope beside it meets the snow, m.</summary>
    private const float Edge = LiftCarpet.HalfWidth + 0.12f, Foot = 1.3f;
    /// <summary>How far the ground may move under one before it is laid again, m.</summary>
    private const float Moved = 0.05f;

    private sealed class Carpet
    {
        public required RopewayLine Line;
        /// <summary>Metres up the line, and the ground there in each lane: world heights.</summary>
        public required float[] S;
        public required float[] Ground;
        public int Asked;
        public Task<ArrayMesh?>? Mesh;
        public Vector3 At;
        public Vector3[] Path = [];
        /// <summary>What is solid of the belt: triangles, from <see cref="At"/>.</summary>
        public Vector3[] Skin = [];
        public Node3D? Root;
        public MultiMesh? Ribs;
        public float[] Buffer = [];
        public float Long;
        /// <summary>A carpet for the ground as it is now, until it is ready.</summary>
        public Carpet? Next;
    }

    private readonly RopewayService _service;
    private readonly IWorldGround _ground;
    private readonly Action<List<Vector3>> _eyes;
    private readonly bool _solidOnly;
    private readonly Material? _material;
    private readonly Dictionary<long, Carpet> _carpets = new();
    private readonly HashSet<long> _want = new();
    private readonly List<long> _gone = new();
    private readonly List<Vector3> _at = new();
    private double _sincePoll = double.MaxValue;
    private int _rebuilt;
    private long _version = -1;

    /// <param name="eyes">Adds where the camera and the bodies are that need them, in this frame.</param>
    public MagicCarpets(RopewayService service, IWorldGround ground, Action<List<Vector3>> eyes, bool solidOnly)
    {
        Name = "MagicCarpets";
        (_service, _ground, _eyes, _solidOnly) = (service, ground, eyes, solidOnly);
        if (!solidOnly) _material = StyleKit.Material(MaterialRole.Ropeway);
    }

    public override void _Process(double delta)
    {
        if (_ground.Origin is not { } origin) return;
        Position = Vector3.Zero;
        _sincePoll += delta;
        if (_sincePoll >= 1)
        {
            _sincePoll = 0;
            Poll(origin);
        }
        if (_carpets.Count == 0) return;
        double time = RopewayService.Sim;
        var camera = _solidOnly ? null : GetViewport()?.GetCamera3D();
        foreach (var (_, c) in _carpets)
        {
            if (c.Root == null) Lay(c, origin);
            else if (c.Next is { } next)
            {
                Lay(next, origin);
                if (next.Root != null) Take(c, next);
            }
            if (c.Ribs != null && camera != null && Near(c, camera.GlobalPosition)) Run(c, time);
        }
    }

    /// <summary>The new one's parts in place of the old one's.</summary>
    private static void Take(Carpet c, Carpet next)
    {
        c.Root!.QueueFree();
        (c.Root, c.Ribs, c.Buffer, c.Path, c.Long, c.At, c.Ground) = (next.Root, next.Ribs, next.Buffer, next.Path, next.Long, next.At, next.Ground);
        c.Next = null;
    }

    private void Poll(WorldOrigin origin)
    {
        if (_service.Rebuilt != _rebuilt)
        {
            _rebuilt = _service.Rebuilt;
            Clear();
        }
        _at.Clear();
        _eyes(_at);
        _want.Clear();
        foreach (var eye in _at)
        {
            var (e, n) = origin.ToLv95(eye);
            // a server's bots load no lifts by walking about: LiftWorks asks for those near them already
            foreach (var line in _service.CarpetsNear(e, n, load: !_solidOnly))
            {
                bool stands = _carpets.ContainsKey(line.Key);
                float near = _solidOnly ? SolidM : NearM, drop = _solidOnly ? SolidM * 1.5f : DropM;
                if (LiftCarpet.Distance(line, e, n) > (stands ? drop : near)) continue;
                _want.Add(line.Key);
                if (!stands) _carpets[line.Key] = Plan(line);
            }
        }
        _gone.Clear();
        foreach (var (key, _) in _carpets) if (!_want.Contains(key)) _gone.Add(key);
        foreach (long key in _gone)
        {
            Free(_carpets[key]);
            _carpets.Remove(key);
        }
        if (_ground.Version == _version) return;
        _version = _ground.Version;
        foreach (var (_, c) in _carpets)
            if (c.Root != null && c.Next == null && HasMoved(c, origin)) c.Next = Plan(c.Line);
    }

    private bool HasMoved(Carpet c, WorldOrigin origin)
    {
        for (int i = 0; i < c.S.Length; i += 8)
            if (_ground.TryGetHeight(Place(c.Line, c.S[i], 0, origin), out float h) && Math.Abs(h - c.Ground[i * Lanes.Length + 2]) > Moved) return true;
        return false;
    }

    private void Clear()
    {
        foreach (var (_, c) in _carpets) Free(c);
        _carpets.Clear();
    }

    private static void Free(Carpet c)
    {
        c.Root?.QueueFree();
        c.Next?.Root?.QueueFree();
    }

    public void OnOriginShifted(OriginShift shift)
    {
        Position = Vector3.Zero;
        Clear();
        _sincePoll = double.MaxValue;
    }

    /// <summary>A metre apart, and at each bend of its line.</summary>
    private static Carpet Plan(RopewayLine line)
    {
        var s = new SortedSet<float>(line.Arc);
        for (float x = 1; x < line.Length - 0.5f; x++) s.Add(x);
        return new Carpet { Line = line, S = [.. s], Ground = new float[s.Count * Lanes.Length] };
    }

    /// <summary>A place on the ground beside or on a carpet, its height left at 0; past an end, straight on.</summary>
    private static Vector3 Place(RopewayLine line, float s, float right, WorldOrigin origin)
    {
        var (e, n, _, de, dn) = line.At(s);
        float past = s - Math.Clamp(s, 0, line.Length);
        return origin.ToWorld(e + de * past + dn * right, n + dn * past - de * right, 0) with { Y = 0 };
    }

    /// <summary>One more step of it: some heights, then its mesh on a worker, then all of it at once.</summary>
    private void Lay(Carpet c, WorldOrigin origin)
    {
        int lanes = Lanes.Length;
        for (int k = 0; k < Asks && c.Asked < c.Ground.Length; k++)
        {
            if (!_ground.TryGetHeight(Place(c.Line, c.S[c.Asked / lanes], Lanes[c.Asked % lanes], origin), out float h)) return;   // not loaded yet
            c.Ground[c.Asked++] = h;
        }
        if (c.Asked < c.Ground.Length) return;
        if (c.Path.Length == 0) Shape(c, origin);
        if (!_solidOnly)
        {
            var path = c.Path;
            float right = c.Ground[^1] - c.At.Y, left = c.Ground[lanes - 1] - c.At.Y;
            c.Mesh ??= Task.Run(() => LiftMesh.Build(Parts(path, left, right)));
            if (!c.Mesh.IsCompleted) return;
        }
        Stand(c);
    }

    private readonly List<Vector3> _skin = new();

    /// <summary>Where its belt goes: the corners it needs, from its foot.</summary>
    private void Shape(Carpet c, WorldOrigin origin)
    {
        int lanes = Lanes.Length, count = c.S.Length;
        var ground = new float[count];
        for (int i = 0; i < count; i++) ground[i] = Math.Max(c.Ground[i * lanes + 2], Math.Max(c.Ground[i * lanes + 1], c.Ground[i * lanes + 3]));
        var laid = LiftCarpet.Lay(ground);
        var keep = new SortedSet<int>(LiftCarpet.Corners(c.S, laid, 0.015f));
        for (int i = 0; i < count; i++) if (Array.BinarySearch(c.Line.Arc, c.S[i]) >= 0) keep.Add(i);
        c.At = Place(c.Line, 0, 0, origin) with { Y = laid[0] };
        var path = new List<Vector3>();
        // what one walks on: over the belt, down to the snow on both sides and at both ends
        var rows = new List<Vector3[]>();
        Vector3[] Row(int i, float s, float drop)
        {
            var row = new Vector3[4];
            for (int k = 0; k < 4; k++)
            {
                float y = k is 0 or 3 ? c.Ground[i * lanes + (k == 0 ? 0 : 4)] - 0.05f : laid[i] + LiftCarpet.High;
                row[k] = Place(c.Line, s, k switch { 0 => -Foot, 1 => -Edge, 2 => Edge, _ => Foot }, origin) with { Y = Math.Min(y, laid[i] + LiftCarpet.High) - drop } - c.At;
            }
            return row;
        }
        float slope0 = (laid[1] - laid[0]) / (c.S[1] - c.S[0]), slope1 = (laid[^1] - laid[^2]) / (c.S[^1] - c.S[^2]);
        const float ramp = 0.6f;
        rows.Add(Row(0, -ramp, LiftCarpet.High + 0.05f + slope0 * ramp));
        foreach (int i in keep)
        {
            path.Add(Place(c.Line, c.S[i], 0, origin) with { Y = laid[i] + LiftCarpet.High } - c.At);
            rows.Add(Row(i, c.S[i], 0));
        }
        rows.Add(Row(count - 1, c.Line.Length + ramp, LiftCarpet.High + 0.05f - slope1 * ramp));
        c.Path = [.. path];
        _skin.Clear();
        for (int r = 0; r + 1 < rows.Count; r++)
            for (int k = 0; k < 3; k++)
            {
                Vector3 a = rows[r][k], b = rows[r][k + 1], d = rows[r + 1][k], e = rows[r + 1][k + 1];
                _skin.AddRange([a, b, e, a, e, d]);
            }
        c.Skin = [.. _skin];
    }

    private void Stand(Carpet c)
    {
        var root = new Node3D { Name = $"Carpet_{c.Line.Id}", Position = c.At };
        var body = new StaticBody3D { Name = "Solid" };
        body.AddChild(new CollisionShape3D { Shape = new ConcavePolygonShape3D { Data = c.Skin, BackfaceCollision = true } });
        int lanes = Lanes.Length;
        foreach (var part in Beside(c.Path, c.Ground[lanes - 1] - c.At.Y, c.Ground[^1] - c.At.Y)) LiftMesh.Solid(part, body);
        root.AddChild(body);
        if (c.Mesh?.Result is { } mesh)
        {
            root.AddChild(new MeshInstance3D { Name = "Mesh", Mesh = mesh, MaterialOverride = _material });
            c.Long = LengthOf(c.Path);
            var box = new Aabb(Vector3.Zero, Vector3.Zero);
            foreach (var p in c.Path) box = box.Expand(p);
            c.Ribs = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = Rib(), InstanceCount = Math.Max(1, (int)(c.Long / LiftCarpet.RibPitch)), CustomAabb = box.Grow(1),
            };
            c.Buffer = new float[c.Ribs.InstanceCount * 12];
            root.AddChild(new MultiMeshInstance3D { Name = "Ribs", Multimesh = c.Ribs, MaterialOverride = _material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            Run(c, RopewayService.Sim);
        }
        AddChild(root);
        c.Root = root;
    }

    private static float LengthOf(Vector3[] path)
    {
        float sum = 0;
        for (int i = 1; i < path.Length; i++) sum += path[i].DistanceTo(path[i - 1]);
        return sum;
    }

    private static bool Near(Carpet c, Vector3 eye)
    {
        var at = eye - c.At;
        for (int i = 1; i < c.Path.Length; i++)
            if (Geometry3D.GetClosestPointToSegment(at, c.Path[i - 1], c.Path[i]).DistanceSquaredTo(at) < RibsM * RibsM) return true;
        return false;
    }

    /// <summary>Each rib where the belt has brought it by now.</summary>
    private static void Run(Carpet c, double time)
    {
        Ribs(c.Path, c.Long, TerminalMotion.Phase(time, LiftCarpet.RibPitch, c.Line.Speed) * LiftCarpet.RibPitch, c.Buffer);
        RenderingServer.MultimeshSetBuffer(c.Ribs!.GetRid(), c.Buffer);
    }

    private static void Ribs(Vector3[] path, float length, float phase, float[] buffer)
    {
        int seg = 1;
        float before = 0, here = path[1].DistanceTo(path[0]);
        for (int i = 0; i * 12 < buffer.Length; i++)
        {
            float d = i * LiftCarpet.RibPitch + phase;
            while (d > before + here && seg < path.Length - 1)
            {
                before += here;
                seg++;
                here = path[seg].DistanceTo(path[seg - 1]);
            }
            var along = (path[seg] - path[seg - 1]) / Math.Max(1e-4f, here);
            // one over the end is on its way back under the belt
            var basis = d < length - 0.03f ? Basis.LookingAt(along, Vector3.Up) : new Basis(Vector3.Zero, Vector3.Zero, Vector3.Zero);
            var at = path[seg - 1] + along * (d - before);
            int k = i * 12;
            for (int row = 0; row < 3; row++)
            {
                buffer[k++] = basis.X[row];
                buffer[k++] = basis.Y[row];
                buffer[k++] = basis.Z[row];
                buffer[k++] = at[row];
            }
        }
    }

    // ---- what it is made of ----

    private static readonly Color Rubber = new(0.13f, 0.14f, 0.16f), Rail = new(0.55f, 0.57f, 0.60f), Yellow = new(0.95f, 0.75f, 0.12f),
        Red = new(0.80f, 0.13f, 0.11f), Cover = new(0.20f, 0.23f, 0.27f);

    private static ArrayMesh? _rib;

    /// <summary>One rib across the belt.</summary>
    private static ArrayMesh Rib() => _rib ??= LiftMesh.Build([new LiftPart(LiftShape.Box, new Transform3D(Basis.Identity, new Vector3(0, 0.004f, 0)),
        new Vector3(LiftCarpet.HalfWidth * 2 - 0.06f, 0.014f, 0.05f), LiftSurface.Belt, new Color(0.32f, 0.34f, 0.37f), false) { Along = 2 }])!;

    /// <summary>The belt along its corners between its rails, a yellow plate down to the snow at each end, and what stands beside it. Any thread.</summary>
    private static List<LiftPart> Parts(Vector3[] path, float left, float right)
    {
        var m = new LiftParts();
        void Along(Vector3 a, Vector3 b, float across, float wide, float top, LiftSurface surface, Color colour)
        {
            float length = a.DistanceTo(b);
            var basis = Basis.LookingAt((b - a) / length, Vector3.Up);
            const float deep = 0.3f;
            m.All.Add(new LiftPart(LiftShape.Box, new Transform3D(basis, (a + b) / 2 + basis * new Vector3(across, top - deep / 2, 0)), new Vector3(wide, deep, length + 0.01f), surface, colour, false) { Along = 2 });
        }
        for (int i = 1; i < path.Length; i++)
        {
            Along(path[i - 1], path[i], 0, LiftCarpet.HalfWidth * 2, 0, LiftSurface.Belt, Rubber);
            foreach (float s in new[] { -1f, 1f }) Along(path[i - 1], path[i], s * (LiftCarpet.HalfWidth + 0.06f), 0.12f, 0.015f, LiftSurface.Galvanised, Rail);
        }
        m.Ramp(path[0] + Vector3.Up * 0.012f, ((path[0] - path[1]) with { Y = 0 }).Normalized(), Edge * 2, 0.2f, 0.6f, LiftSurface.Painted, Yellow);
        m.Ramp(path[^1] + Vector3.Up * 0.012f, ((path[^1] - path[^2]) with { Y = 0 }).Normalized(), Edge * 2, 0.2f, 0.6f, LiftSurface.Painted, Yellow);
        m.All.AddRange(Beside(path, left, right));
        return m.All;
    }

    /// <summary>The drive's cover at the top and a post with a red stop button at each end, to the right on the snow; <paramref name="foot"/> and <paramref name="top"/> how high that is there.</summary>
    private static List<LiftPart> Beside(Vector3[] path, float foot, float top)
    {
        var m = new LiftParts();
        void Post(Vector3 end, Vector3 along, float ground)
        {
            var at = end + along * 0.2f + along.Cross(Vector3.Up).Normalized() * 1.05f;
            at.Y = ground - 0.2f;
            m.Post(at, 1.25f, 0.035f, LiftSurface.Galvanised, Rail);
            m.Box(at + Vector3.Up * 1.27f, new Vector3(0.16f, 0.20f, 0.13f), LiftSurface.Painted, Yellow, yaw: Mathf.Atan2(-along.X, -along.Z));
            m.Post(at + Vector3.Up * 1.37f, 0.05f, 0.045f, LiftSurface.Painted, Red);
        }
        Vector3 first = (path[1] - path[0]).Normalized(), last = (path[^1] - path[^2]).Normalized();
        Post(path[0], first, foot);
        Post(path[^1], -last with { Y = 0 }, top);
        var drive = path[^1] - last * 1.6f + last.Cross(Vector3.Up).Normalized() * 1.0f;
        m.Box(drive + Vector3.Up * 0.08f, new Vector3(0.55f, 0.7f, 1.1f), LiftSurface.Moulded, Cover, yaw: Mathf.Atan2(-last.X, -last.Z));
        return m.All;
    }

    [Showcase("World", "Ropeways")]
    private static IEnumerable<(string Name, Func<Node3D> Make)> Showcase()
    {
        yield return ("Magic carpet", () =>
        {
            Vector3[] path = [new(0, 0.07f, 0), new(0, 0.25f, -4), new(0, 1.05f, -9), new(0, 1.35f, -12)];
            var material = StyleKit.Material(MaterialRole.Ropeway);
            var root = new Node3D();
            root.AddChild(new MeshInstance3D { Mesh = LiftMesh.Build(Parts(path, 0, 1.25f)), MaterialOverride = material });
            float length = LengthOf(path);
            var ribs = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = Rib(), InstanceCount = (int)(length / LiftCarpet.RibPitch) };
            var buffer = new float[ribs.InstanceCount * 12];
            Ribs(path, length, 0.2f, buffer);
            ribs.Buffer = buffer;
            root.AddChild(new MultiMeshInstance3D { Multimesh = ribs, MaterialOverride = material });
            return root;
        });
    }
}
