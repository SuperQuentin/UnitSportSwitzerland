using Godot;
using UnitSport.Core;

namespace UnitSport.Terrain.Vineyard;

/// <summary>
/// The vine rows around the camera (#2530), culled per module on the CPU, like <see cref="NearTrees"/>: the tiles keep their rows'
/// instance buffers (by 50 m cell, in the tile's frame) and hand them here; one MultiMesh holds just the modules within
/// <see cref="VineyardBuilder.VinesToM"/> of the camera, refilled whenever it has moved a few metres.
///
/// <para>
/// A MultiMesh per cell drew whole cells to about 100 m and held some 130 MB of Godot's memory over Lavaux (its rendering server
/// keeps CPU copies of every instance buffer); this pool holds a few thousand modules.
/// </para>
///
/// <para>
/// A child of the terrain (an origin container), so the floating origin moves it with the tiles; refilled in world space, its own
/// transform back to the identity, as the trees' is. An earth leaf's node is turned by its place on the globe (#2676): the camera
/// goes into the tile's frame, its modules come out through the tile's whole transform.
/// </para>
/// </summary>
public partial class NearVines : Node3D, IOriginShiftAware
{
    private const int StartCapacity = 4096, MaxCapacity = 65536, FloatsPerInstance = 16;

    private static readonly Dictionary<ChunkNode, VineyardBuilder.VineCell?[]> Tiles = new();
    private static bool _tilesChanged;

    /// <summary>The live pool, made by the first tile that has rows (under that tile's parent, the terrain).</summary>
    public static NearVines? Instance { get; private set; }

    /// <summary>A tile's rows came (main thread): the pool is made under its parent the first time.</summary>
    public static void Register(ChunkNode tile, VineyardBuilder.VineCell?[] cells, Material material)
    {
        Tiles[tile] = cells;
        _tilesChanged = true;
        if (Instance == null && tile.GetParent() is { } terrain)
            terrain.AddChild(new NearVines(VineyardBuilder.ModuleMesh(material)));
    }

    public static void Unregister(ChunkNode tile) => _tilesChanged |= Tiles.Remove(tile);

    /// <summary>A tile's layers were shown or hidden: refill even if the camera has not moved.</summary>
    public static void Touch() => _tilesChanged = true;

    /// <summary>The world is closing: the tiles' buffers go too.</summary>
    public static void Forget() => Tiles.Clear();

    /// <summary>The modules drawn now. For the probes and the frame-time notes.</summary>
    public int Drawn => _multi.VisibleInstanceCount;

    private readonly MultiMesh _multi;
    private float[] _buf = new float[StartCapacity * FloatsPerInstance];
    private int _capacity = StartCapacity;
    private Vector3 _lastAt = new(float.MaxValue, 0, 0);
    private double _sinceUpdate;

    private NearVines(Mesh module)
    {
        Name = "NearVines";
        _multi = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = module,
            InstanceCount = StartCapacity,
            VisibleInstanceCount = 0,
            // modules anywhere around the camera: never cull the whole set
            CustomAabb = new Aabb(new Vector3(-1e6f, -1e4f, -1e6f), new Vector3(2e6f, 2e4f, 2e6f)),
        };
        // a vine's shade under its row is the cel light's: casting into the sun's cascades doubled what the rows cost
        AddChild(new MultiMeshInstance3D { Name = "Vines", Multimesh = _multi, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
    }

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    /// <summary>An instance's transform (three rows of basis x, y, z and origin) turned by its tile's basis, in place.</summary>
    private void Turn(in Basis basis, int d)
    {
        for (int k = 0; k < 4; k++)
        {
            var v = basis * new Vector3(_buf[d + k], _buf[d + 4 + k], _buf[d + 8 + k]);
            (_buf[d + k], _buf[d + 4 + k], _buf[d + 8 + k]) = (v.X, v.Y, v.Z);
        }
    }

    public void OnOriginShifted(OriginShift shift) => _lastAt = new Vector3(float.MaxValue, 0, 0);

    public override void _Process(double delta)
    {
        _sinceUpdate += delta;
        if (GetViewport()?.GetCamera3D() is not { } cam) return;
        var at = cam.GlobalPosition;
        bool forced = _lastAt.X == float.MaxValue;
        if (!forced && (_sinceUpdate < 0.2 || (at.DistanceSquaredTo(_lastAt) < 9f && !_tilesChanged))) return;
        _sinceUpdate = 0;
        _lastAt = at;
        _tilesChanged = false;
        GlobalTransform = Transform3D.Identity;

        const float range = VineyardBuilder.VinesToM;
        // a module is taken by its middle: half a module more, so every vine within the range is drawn
        const float reach = range + VineyardPlan.ModuleM * 0.75f, reach2 = reach * reach;
        const float cell = VineyardBuilder.VineCellM;
        int n = 0;
        foreach (var (tile, cells) in Tiles)
        {
            if (!IsInstanceValid(tile) || !tile.IsInsideTree() || !tile.IsVisibleInTree() || !tile.ShowsTrees) continue;
            var place = tile.GlobalTransform;
            var (o, basis) = (place.Origin, place.Basis);
            bool turned = basis != Basis.Identity;
            var local = turned ? place.AffineInverse() * at : at - o;
            float lx = local.X, lz = local.Z;
            if (lx < -reach || lz < -reach || lx > 1000f + reach || lz > 1000f + reach) continue;
            int c0 = Math.Max(0, (int)((lx - reach) / cell)), c1 = Math.Min(VineyardBuilder.VineCells - 1, (int)((lx + reach) / cell));
            int r0 = Math.Max(0, (int)((lz - reach) / cell)), r1 = Math.Min(VineyardBuilder.VineCells - 1, (int)((lz + reach) / cell));
            for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++)
                {
                    if (cells[r * VineyardBuilder.VineCells + c] is not { } vc) continue;
                    var src = vc.Buffer;
                    for (int i = 0; i < vc.Count && n < _capacity; i++)
                    {
                        int s = i * FloatsPerInstance;
                        // the module's middle: its origin plus half its x column
                        float mx = src[s + 3] + src[s] * 0.5f - lx, mz = src[s + 11] + src[s + 8] * 0.5f - lz;
                        if (mx * mx + mz * mz > reach2) continue;
                        int d = n * FloatsPerInstance;
                        Array.Copy(src, s, _buf, d, FloatsPerInstance);
                        if (turned) Turn(basis, d);
                        _buf[d + 3] += o.X;
                        _buf[d + 7] += o.Y;
                        _buf[d + 11] += o.Z;
                        n++;
                    }
                }
        }
        if (n >= _capacity && _capacity < MaxCapacity)
        {
            _capacity = Math.Min(MaxCapacity, _capacity * 2);
            _buf = new float[_capacity * FloatsPerInstance];
            _multi.InstanceCount = _capacity;
            _lastAt = new Vector3(float.MaxValue, 0, 0);
            return;
        }
        _multi.Buffer = _buf;
        _multi.VisibleInstanceCount = n;
    }
}
