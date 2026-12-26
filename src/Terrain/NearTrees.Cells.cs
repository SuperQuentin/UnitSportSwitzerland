using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// The near trees of the styles that draw every species from a model of thousands of triangles (#2734). What
/// <see cref="NearTrees"/> does for Cartoon in one MultiMesh a kind is too dear here: such a set has no bounds, so the depth
/// pass, the colour pass and each of the sun's four shadow cascades drew every tree round the camera, those behind it too
/// (a forest path: 58 M triangles a frame). So:
///
/// <list type="bullet">
/// <item>the trees stand in square cells, each a MultiMesh with its own bounds, and Godot leaves out the cells a pass does not see;</item>
/// <item>from <see cref="Styles.StyleKit.TreeMid"/> on a tree is its model's middle mesh, a quarter of the triangles;</item>
/// <item>neither casts a shadow: meshes of plain triangles without a picture do, twig by twig round the camera and coarser from
/// <see cref="Styles.StyleKit.TreeShadeNear"/> on. Leaf cards were 23 of a wood's 26 ms, their
/// many layers read texel by texel in each shadow map;</item>
/// <item>a tree is in reach by its distance through the air, as the shader has it: above a forest none is.</item>
/// </list>
/// </summary>
public partial class NearTrees
{
    /// <summary>A cell's side in metres, times the zoom: some seven cells across, whatever the lens.</summary>
    private const float CellM = 40f;

    /// <summary>The trees of one mesh in one cell. A cell whose trees are the same after a refill is not sent again.</summary>
    private sealed class Batch
    {
        public readonly MultiMesh Multi = new() { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true };
        public readonly MultiMeshInstance3D Node;
        public float[] Sent = [], Next = [];
        public int SentCount, Count;
        public Vector3 Min, Max;
        public bool Used;

        public Batch() => Node = new MultiMeshInstance3D { Multimesh = Multi };

        public void Begin(Mesh mesh, bool shade)
        {
            if (Multi.Mesh != mesh) Multi.Mesh = mesh;
            Node.CastShadow = shade ? GeometryInstance3D.ShadowCastingSetting.ShadowsOnly : GeometryInstance3D.ShadowCastingSetting.Off;
            Used = true;
            Count = 0;
            Min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Max = -Min;
        }

        /// <summary>A copy of the instance at <paramref name="s"/> in <paramref name="src"/>, standing at x, y, z.</summary>
        public void Add(float[] src, int s, float x, float y, float z)
        {
            int d = Count++ * FloatsPerInstance;
            if (d == Next.Length) Array.Resize(ref Next, Math.Max(16 * FloatsPerInstance, d * 2));
            Array.Copy(src, s, Next, d, FloatsPerInstance);
            Next[d + 3] = x;
            Next[d + 7] = y;
            Next[d + 11] = z;
            // its height is the second column's length: upright trees, a hair off on the round earth
            float h = Mathf.Sqrt(src[s + 1] * src[s + 1] + src[s + 5] * src[s + 5] + src[s + 9] * src[s + 9]);
            Min = Min.Min(new Vector3(x - h, y - 1f, z - h));
            Max = Max.Max(new Vector3(x + h, y + h * 1.25f, z + h));   // tree_size (shaders/body/tree_real) makes some taller
        }

        public void Send()
        {
            Node.Visible = true;
            int n = Count * FloatsPerInstance;
            if (Count == SentCount && Next.AsSpan(0, n).SequenceEqual(Sent.AsSpan(0, n))) return;
            if (Multi.InstanceCount * FloatsPerInstance != Next.Length) Multi.InstanceCount = Next.Length / FloatsPerInstance;
            Multi.CustomAabb = new Aabb(Min, Max - Min);
            Multi.Buffer = Next;
            Multi.VisibleInstanceCount = Count;
            (Sent, Next, SentCount) = (Next, Sent, Count);
        }

        public void Hide()
        {
            Node.Visible = false;
            Used = false;
            SentCount = 0;
        }
    }

    /// <summary>The full meshes, the middle ones, the shadow casters and the finer ones, <see cref="TreeKinds.Count"/> each; null for the styles of two trees.</summary>
    private readonly Mesh[]? _meshes;
    private const int MidMesh = TreeKinds.Count, ShadeMesh = 2 * TreeKinds.Count, DappleMesh = 3 * TreeKinds.Count, MeshCount = 4 * TreeKinds.Count;
    private readonly float _midFrom, _midTo, _shadeNear;
    private bool _shadows = true;
    private readonly Dictionary<(int X, int Z, int Mesh), Batch> _batches = new();
    private readonly Stack<Batch> _spare = new();
    private readonly List<(int X, int Z, int Mesh)> _gone = new();
    /// <summary>This refill's batches, by the cell's place in the square round the camera and the mesh: a dictionary look-up a tree is too slow.</summary>
    private Batch?[] _grid = [];
    private int _gridX, _gridZ, _gridSide;
    private float _cell = CellM;

    /// <param name="full">A mesh for each tree of <see cref="TreeKinds"/>, in its order.</param>
    /// <param name="mid">The same trees' middle meshes.</param>
    /// <param name="shade">What casts the shadow of both.</param>
    /// <param name="dapple">What casts it nearer than <paramref name="shadeNear"/>.</param>
    /// <param name="range">The 3D range plus its crossfade.</param>
    /// <param name="midFrom">Where the middle meshes come in, and <paramref name="midTo"/> where the full ones have gone.</param>
    public NearTrees(Mesh[] full, Mesh[] mid, Mesh[] shade, Mesh[] dapple, float range, float midFrom, float midTo, float shadeNear)
    {
        Name = "NearTrees";
        (_range, _meshes, _midFrom, _midTo, _shadeNear) = (range, [.. full, .. mid, .. shade, .. dapple], midFrom, midTo, shadeNear);
        _slots = [];
    }

    /// <summary>The zoom has changed (<see cref="Styles.CameraGlobal"/>, before the frame is drawn): the trees the shader now wants 3D are gathered for this very frame.</summary>
    public static void OnZoomStep()
    {
        if (Instance is { _meshes: not null } near && near.IsInsideTree()) near.Refill(force: true);
    }

    private void Refill(bool force)
    {
        if (GetViewport()?.GetCamera3D() is not { } cam) return;
        // where the shader measures from: through the door of the building the camera is in
        var at = cam.GlobalPosition;
        if (Interiors.InteriorManager.Instance is { } interiors) at = interiors.ThroughNearestDoor(at);
        var dir = Styles.LodScale.ViewDirection;
        float zoom = Styles.LodScale.Step, moved = at.DistanceTo(_lastAt);
        bool turned = zoom > 1f && dir.Dot(_lastDir) < 0.996f;
        if (!force && !(_lastAt.X == float.MaxValue || moved > _slack || (_sinceUpdate >= 0.2 && (moved > 4f || _tilesChanged || turned)))) return;
        // how far the camera goes until the next refill, at the speed it has: what comes in reach by then is gathered now
        _slack = _sinceUpdate > 0 && moved < 1000f ? Mathf.Clamp(moved / (float)_sinceUpdate * 0.25f + 4.5f, 6f, 25f) : 6f;
        _sinceUpdate = 0;
        _lastAt = at;
        _lastDir = dir;
        _tilesChanged = false;

        float near = _range + _slack, far = _range * zoom + _slack;
        var cone = new Cone(near, far / near, at, dir, Styles.LodScale.ConeHalfDeg);
        GlobalTransform = Transform3D.Identity;   // see _Process: the trees are placed in the world
        _cell = CellM * zoom;
        _gridSide = 2 * Mathf.CeilToInt(far / _cell) + 1;
        _gridX = Mathf.FloorToInt(at.X / _cell) - _gridSide / 2;
        _gridZ = Mathf.FloorToInt(at.Z / _cell) - _gridSide / 2;
        int size = _gridSide * _gridSide * MeshCount;
        if (_grid.Length < size) _grid = new Batch?[size];
        Array.Clear(_grid);
        foreach (var b in _batches.Values) b.Used = false;
        foreach (var (tile, b) in Tiles)
        {
            if (!IsInstanceValid(tile) || !tile.IsInsideTree() || !tile.IsVisibleInTree()) continue;
            var o = tile.GlobalPosition;
            float dx = Mathf.Max(0, Mathf.Max(o.X - at.X, at.X - (o.X + 1000f)));
            float dz = Mathf.Max(0, Mathf.Max(o.Z - at.Z, at.Z - (o.Z + 1000f)));
            float d2 = dx * dx + dz * dz;
            if (d2 > cone.Near2 && (d2 > cone.Far2 || !Styles.LodScale.InCone(o + TileCentre, TileHalfDiagonal))) continue;
            var basis = tile.GlobalBasis;
            Basis? turn = basis.IsEqualApprox(Basis.Identity) ? null : basis;
            Gather(b.Conifers, b.ConiferCount, o, turn, cone, zoom);
            Gather(b.Broadleaves, b.BroadleafCount, o, turn, cone, zoom);
        }
        _gone.Clear();
        foreach (var (key, b) in _batches)
            if (b.Used) b.Send();
            else _gone.Add(key);
        foreach (var key in _gone)
        {
            _batches.Remove(key, out var b);
            b!.Hide();
            _spare.Push(b);
        }
    }

    /// <summary>How far past their range trees are gathered, metres: the camera moves on before the next refill.</summary>
    private float _slack = 6f;

    private void Gather(float[] src, int count, Vector3 tile, Basis? turn, in Cone cone, float zoom)
    {
        var at = cone.At;
        float midFrom = Mathf.Max(0f, _midFrom * zoom - _slack), midTo = _midTo * zoom + _slack;
        float midFrom2 = midFrom * midFrom, midTo2 = midTo * midTo;
        // not times the zoom: at 2.4 times it is six times the trees, most of 92 M primitives at the Aletschwald
        float dapple = _shadeNear + _slack, shade = Mathf.Max(0f, _shadeNear - _slack);
        float dapple2 = dapple * dapple, shade2 = shade * shade;
        for (int i = 0; i < count; i++)
        {
            int s = i * FloatsPerInstance;
            float x, y, z;
            if (turn is { } t)
            {
                var p = tile + t * new Vector3(src[s + 3], src[s + 7], src[s + 11]);
                (x, y, z) = (p.X, p.Y, p.Z);
            }
            else (x, y, z) = (src[s + 3] + tile.X, src[s + 7] + tile.Y, src[s + 11] + tile.Z);
            float dx = x - at.X, dy = y - at.Y, dz = z - at.Z, d2 = dx * dx + dy * dy + dz * dz;
            if (d2 > cone.Far2 || !cone.Takes(dx, dz)) continue;
            int tree = TreeKinds.Tree(src[s + 15]);
            if (d2 < midTo2) In(x, z, tree).Add(src, s, x, y, z);
            if (d2 > midFrom2) In(x, z, MidMesh + tree).Add(src, s, x, y, z);
            if (!_shadows) continue;
            if (d2 > shade2) In(x, z, ShadeMesh + tree).Add(src, s, x, y, z);
            if (d2 < dapple2) In(x, z, DappleMesh + tree).Add(src, s, x, y, z);
        }
    }

    private Batch In(float x, float z, int mesh)
    {
        int cx = Mathf.FloorToInt(x / _cell), cz = Mathf.FloorToInt(z / _cell);
        ref var slot = ref _grid[((cz - _gridZ) * _gridSide + cx - _gridX) * MeshCount + mesh];
        if (slot != null) return slot;
        if (!_batches.TryGetValue((cx, cz, mesh), out var batch))
        {
            if (!_spare.TryPop(out batch)) AddChild((batch = new Batch()).Node);
            _batches[(cx, cz, mesh)] = batch;
        }
        batch.Begin(_meshes![mesh], mesh >= ShadeMesh);
        return slot = batch;
    }
}
