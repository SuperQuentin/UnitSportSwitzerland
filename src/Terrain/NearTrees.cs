using System.Collections.Generic;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// The 3D trees around the camera, culled per tree on the CPU, for styles whose trees are too
/// heavy to leave per tile (<see cref="Styles.MeshDetail.High"/>: Cartoon's ~50-120 triangles,
/// later the realistic ones' thousands).
///
/// <para>
/// A tile's trees are one MultiMesh: the shader can collapse the far ones, but the GPU still runs
/// every vertex of every instance, and with heavier trees and up to 60k a tile that is most of
/// the frame (the prototype, #181: Cartoon 66-90 ms per tile, 22-25 ms with this). So the tiles
/// draw only billboards and hand their instance buffers here; one MultiMesh per kind holds just
/// the trees within the 3D range and its crossfade, refilled whenever the camera has moved a few
/// metres. The tree shader's own LOD fade does the rest, against the billboards.
/// </para>
///
/// <para>
/// A child of the terrain (an <see cref="IOriginContainer"/>), so the floating origin moves it
/// with the tiles; instances are placed relative to it, and a shift refills them at once.
/// </para>
///
/// <para>
/// Zoomed (#1433), the trees inside the view cone are gathered out to the range times the zoom
/// step and a step more (<see cref="Styles.LodScale"/>: the shader takes the new step a frame
/// before this refills), the rest out to the range; a step change or a turn of the camera
/// refills. A cone that holds more trees than the buffers grows them.
/// </para>
/// </summary>
public partial class NearTrees : Node3D, IOriginShiftAware
{
    /// <summary>Trees per kind at first: a dense forest within ~260 m holds ~10k. Grown while zoomed.</summary>
    private const int StartCapacity = 16000;

    /// <summary>Trees per species at first, of the many a realistic style draws.</summary>
    private const int StartCapacityOfMany = 1024;

    /// <summary>Trees per kind at most, however far a zoomed cone reaches.</summary>
    private const int MaxCapacity = 65536;
    private const int FloatsPerInstance = 16;

    /// <summary>Tiles' instance buffers, registered when their trees commit. Main thread.</summary>
    private static readonly Dictionary<ChunkNode, ChunkNode.TreeBuffers> Tiles = new();

    public static void Register(ChunkNode tile, ChunkNode.TreeBuffers buffers)
    {
        Tiles[tile] = buffers;
        _tilesChanged = true;
    }

    public static void Unregister(ChunkNode tile) => _tilesChanged |= Tiles.Remove(tile);

    /// <summary>A tile's trees came or went: refill even if the camera has not moved.</summary>
    private static bool _tilesChanged;

    private float _range;

    /// <summary>The 3D range plus its crossfade, changed live (#2791): the trees are gathered again.</summary>
    public float Range
    {
        set
        {
            _range = value;
            _lastAt = new Vector3(float.MaxValue, 0, 0);
        }
    }

    /// <summary>Whether the 3D trees cast shadows: the largest part of what they cost.</summary>
    public void CastShadows(bool on)
    {
        foreach (var node in GetChildren())
            if (node is MultiMeshInstance3D trees)
                trees.CastShadow = on ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
    }

    /// <summary>One mesh and the trees gathered for it.</summary>
    private sealed class Slot
    {
        public readonly MultiMesh Multi;
        public float[] Buffer;
        public int Count, Capacity;

        public Slot(Mesh mesh, int capacity)
        {
            Capacity = capacity;
            Buffer = new float[capacity * FloatsPerInstance];
            Multi = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                Mesh = mesh,
                InstanceCount = capacity,
                VisibleInstanceCount = 0,
                // instances anywhere around the camera: never cull the whole set
                CustomAabb = new Aabb(new Vector3(-1e6f, -1e4f, -1e6f), new Vector3(2e6f, 2e4f, 2e6f)),
            };
        }

        public bool Full => Count >= Capacity;

        /// <summary>Twice the trees; the caller gathers again.</summary>
        public void Grow()
        {
            Capacity = Mathf.Min(MaxCapacity, Capacity * 2);
            Buffer = new float[Capacity * FloatsPerInstance];
            Multi.InstanceCount = Capacity;
        }

        public void Upload()
        {
            // a species that grows nowhere near costs nothing
            if (Count > 0) Multi.Buffer = Buffer;
            Multi.VisibleInstanceCount = Count;
        }
    }

    // conifers and broadleaves, or a slot for each tree of TreeKinds, picked by the instance's code
    private readonly Slot[] _slots;
    private readonly bool _bySpecies;
    private Vector3 _lastAt = new(float.MaxValue, 0, 0);
    private Vector3 _lastDir;
    private int _lastZoom;
    private double _sinceUpdate;

    /// <param name="range">The 3D range plus its crossfade (<see cref="Styles.StyleKit.TreeNear"/>).</param>
    public NearTrees(Mesh conifer, Mesh broadleaf, float range)
    {
        Name = "NearTrees";
        _range = range;
        _slots = [new Slot(conifer, StartCapacity), new Slot(broadleaf, StartCapacity)];
        AddChild(new MultiMeshInstance3D { Name = "Conifers", Multimesh = _slots[0].Multi });
        AddChild(new MultiMeshInstance3D { Name = "Broadleaves", Multimesh = _slots[1].Multi });
    }

    /// <param name="trees">A mesh for each tree of <see cref="TreeKinds"/>, in its order.</param>
    /// <param name="range">The 3D range plus its crossfade.</param>
    public NearTrees(Mesh[] trees, float range)
    {
        Name = "NearTrees";
        _range = range;
        _bySpecies = true;
        _slots = new Slot[trees.Length];
        for (int i = 0; i < trees.Length; i++)
        {
            _slots[i] = new Slot(trees[i], StartCapacityOfMany);
            AddChild(new MultiMeshInstance3D { Name = TreeKinds.Name(i), Multimesh = _slots[i].Multi });
        }
    }

    public void OnOriginShifted(OriginShift shift) => _lastAt = new Vector3(float.MaxValue, 0, 0);

    /// <summary>
    /// The world is closing: the tiles' buffers go too. Not on this node's own exit: a restyle
    /// replaces it while the tiles stay registered.
    /// </summary>
    public static void Forget() => Tiles.Clear();

    public override void _Ready() => _tilesChanged = true;

    /// <summary>The live set, for the probes (<c>--treeseatcheck</c>); null when the style draws its trees per tile.</summary>
    public static NearTrees? Instance { get; private set; }

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    /// <summary>The registered tiles' trees, as their buffers hold them (each in its tile's frame). For the probes.</summary>
    public static IEnumerable<KeyValuePair<ChunkNode, ChunkNode.TreeBuffers>> Registered => Tiles;

    /// <summary>Where each drawn tree's base is in the world, as the renderer places it. For the probes.</summary>
    public void DrawnBases(List<Vector3> into)
    {
        var g = GlobalTransform;
        foreach (var slot in _slots)
            for (int i = 0, n = slot.Multi.VisibleInstanceCount; i < n; i++)
            {
                var buf = slot.Buffer;
                int s = i * FloatsPerInstance;
                into.Add(g * new Vector3(buf[s + 3], buf[s + 7], buf[s + 11]));
            }
    }

    public override void _Process(double delta)
    {
        _sinceUpdate += delta;
        if (GetViewport()?.GetCamera3D() is not { } cam) return;
        var at = cam.GlobalPosition;
        int zoom = Styles.LodScale.StepIndex;
        var dir = Styles.LodScale.ViewDirection;
        bool forced = _lastAt.X == float.MaxValue || zoom != _lastZoom;
        // zoomed, the far trees are only gathered in the cone: a turn moves it
        bool turned = zoom > 0 && dir.Dot(_lastDir) < 0.996f;   // ~5 degrees
        if (!forced && (_sinceUpdate < 0.2 || (at.DistanceSquaredTo(_lastAt) < 16f && !_tilesChanged && !turned))) return;
        _sinceUpdate = 0;
        _lastAt = at;
        _lastDir = dir;
        _lastZoom = zoom;
        _tilesChanged = false;

        var cone = new Cone(_range, zoom > 0 ? Styles.LodScale.Step * Styles.LodScale.StepRatio : 1f, at, dir, Styles.LodScale.ConeHalfDeg);
        foreach (var slot in _slots) slot.Count = 0;
        // the instances are refilled in world space, so the node goes back to the identity: a shift moved it with the
        // tiles, and the earth world's turning re-anchor turned it too (#1776). Placed relative to its position alone,
        // every tree was drawn turned about it by the turns since it was made: metres up or down once the camera was
        // a few km from where that was (four re-anchors from Geneva, trees floating over the leaves)
        GlobalTransform = Transform3D.Identity;
        var self = Vector3.Zero;
        foreach (var (tile, b) in Tiles)
        {
            if (!IsInstanceValid(tile) || !tile.IsInsideTree() || !tile.IsVisibleInTree()) continue;
            var o = tile.GlobalPosition;
            // the camera's distance to the tile's square
            float dx = Mathf.Max(0, Mathf.Max(o.X - at.X, at.X - (o.X + 1000f)));
            float dz = Mathf.Max(0, Mathf.Max(o.Z - at.Z, at.Z - (o.Z + 1000f)));
            float d2 = dx * dx + dz * dz;
            if (d2 > cone.Near2 && (d2 > cone.Far2 || !Styles.LodScale.InCone(o + TileCentre, TileHalfDiagonal))) continue;
            // an earth world's leaf (#1510) is turned a little in the world: its trees through its whole transform
            var basis = tile.GlobalBasis;
            Basis? turn = basis.IsEqualApprox(Basis.Identity) ? null : basis;
            Gather(b.Conifers, b.ConiferCount, o, turn, self, cone, 0);
            Gather(b.Broadleaves, b.BroadleafCount, o, turn, self, cone, 1);
        }
        // a zoomed cone over a forest holds more than the buffers: grow them, and refill next frame
        bool grew = false;
        foreach (var slot in _slots)
            if (slot.Full && slot.Capacity < MaxCapacity)
            {
                slot.Grow();
                grew = true;
            }
        if (grew)
        {
            _lastAt = new Vector3(float.MaxValue, 0, 0);
            return;
        }
        foreach (var slot in _slots) slot.Upload();
    }

    private static readonly Vector3 TileCentre = new(500f, 0f, 500f);
    private const float TileHalfDiagonal = 708f;

    /// <summary>
    /// Which trees are gathered: all within the range, and those inside the horizontal view cone
    /// within the range times the zoom.
    /// </summary>
    private readonly struct Cone
    {
        public readonly float Near2, Far2, CosHalf;
        public readonly Vector3 At;
        public readonly float DirX, DirZ;
        public readonly bool All;

        public Cone(float range, float zoom, Vector3 at, Vector3 dir, float halfDeg)
        {
            Near2 = range * range;
            Far2 = Near2 * zoom * zoom;
            At = at;
            float l = Mathf.Sqrt(dir.X * dir.X + dir.Z * dir.Z);
            // nearly straight down or up (or no cone): every heading counts
            All = l < 0.2f || halfDeg >= 180f;
            DirX = l > 0f ? dir.X / l : 0f;
            DirZ = l > 0f ? dir.Z / l : 0f;
            CosHalf = Mathf.Cos(Mathf.DegToRad(Mathf.Min(halfDeg, 180f)));
        }

        public bool Takes(float dx, float dz)
        {
            float d2 = dx * dx + dz * dz;
            if (d2 <= Near2) return true;
            if (d2 > Far2) return false;
            if (All) return true;
            // the angle off the heading within the half angle: dot >= |d| cos(half), squared with the signs kept
            float dot = dx * DirX + dz * DirZ;
            return CosHalf >= 0f
                ? dot >= 0f && dot * dot >= d2 * CosHalf * CosHalf
                : dot >= 0f || dot * dot <= d2 * CosHalf * CosHalf;
        }
    }

    /// <summary>Copies a tile's trees within reach, placed relative to this node, to <paramref name="into"/> or each to its species' slot.</summary>
    private void Gather(float[] src, int count, Vector3 tile, Basis? turn, Vector3 self, in Cone cone, int into)
    {
        var at = cone.At;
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
            if (!cone.Takes(x - at.X, z - at.Z)) continue;
            var slot = _slots[_bySpecies ? TreeKinds.Tree(src[s + 15]) : into];
            if (slot.Full) continue;
            var dst = slot.Buffer;
            int d = slot.Count++ * FloatsPerInstance;
            System.Array.Copy(src, s, dst, d, FloatsPerInstance);
            dst[d + 3] = x - self.X;
            dst[d + 7] = y - self.Y;
            dst[d + 11] = z - self.Z;
        }
    }
}
