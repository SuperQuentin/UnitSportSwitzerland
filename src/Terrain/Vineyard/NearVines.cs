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
/// The realistic styles (#2885) draw the same modules in three details (<see cref="Styles.RealPlants.Vines"/>), a pool each: every one
/// holds the modules from where it comes in to where it goes out, the shader dissolving one into the next by the camera's distance, and
/// the last goes on past <see cref="VineyardBuilder.VinesToM"/> until it sinks into the ground's painted rows.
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
            terrain.AddChild(new NearVines(material));
    }

    public static void Unregister(ChunkNode tile) => _tilesChanged |= Tiles.Remove(tile);

    /// <summary>A tile's layers were shown or hidden: refill even if the camera has not moved.</summary>
    public static void Touch() => _tilesChanged = true;

    /// <summary>The world is closing: the tiles' buffers go too.</summary>
    public static void Forget() => Tiles.Clear();

    /// <summary>The modules drawn now. For the probes and the frame-time notes.</summary>
    public int Drawn => _pools.Sum(p => p.Multi.VisibleInstanceCount);

    /// <summary>The modules drawn now in each detail, near to far.</summary>
    public IEnumerable<int> DrawnByLevel => _pools.Select(p => p.Multi.VisibleInstanceCount);

    /// <summary>One detail's modules around the camera.</summary>
    private sealed class Pool
    {
        public readonly MultiMesh Multi;
        public readonly MultiMeshInstance3D Node;
        /// <summary>The camera's distance to the modules it holds, m.</summary>
        public readonly float From, To;
        /// <summary>Refilled once the camera has moved this far, m; the modules it may need until then are held too.</summary>
        public readonly float StepM;
        public readonly bool Real;
        public float[] Buf = new float[StartCapacity * FloatsPerInstance];
        public int Capacity = StartCapacity;
        public Vector3 LastAt = Anywhere;
        public bool Stale = true;

        public Pool(Mesh module, float from, float to, float stepM, bool shadow, bool real)
        {
            (From, To, StepM, Real) = (from, to, stepM, real);
            Multi = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                Mesh = module,
                InstanceCount = StartCapacity,
                VisibleInstanceCount = 0,
                // modules anywhere around the camera: never cull the whole set
                CustomAabb = new Aabb(new Vector3(-1e6f, -1e4f, -1e6f), new Vector3(2e6f, 2e4f, 2e6f)),
            };
            Node = new MultiMeshInstance3D
            {
                Name = "Vines", Multimesh = Multi,
                CastShadow = shadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
            };
        }
    }

    private static readonly Vector3 Anywhere = new(float.MaxValue, 0, 0);

    private readonly Material _prop;
    private Pool[] _pools = [];
    private Styles.RealPlants.VineLevel[]? _levels;
    private double _sinceUpdate;

    private NearVines(Material prop)
    {
        Name = "NearVines";
        _prop = prop;
        MakePools();
    }

    /// <summary>The applied style's pools, in place of the last one's.</summary>
    private void MakePools()
    {
        foreach (var old in _pools) old.Node.QueueFree();
        _levels = Styles.RealPlants.Vines;
        _pools = _levels == null
            // a vine's shade under its row is the cel light's: casting into the sun's cascades doubled what the rows cost
            ? [new Pool(VineyardBuilder.ModuleMesh(_prop), 0f, VineyardBuilder.VinesToM, 3f, shadow: false, real: false)]
            : _levels.Select((l, i) => new Pool(l.Mesh, l.From, l.To, i == 0 ? 3f : i == 1 ? 6f : 14f, l.Shadow, real: true)).ToArray();
        foreach (var p in _pools) AddChild(p.Node);
    }

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    /// <summary>An instance's transform (three rows of basis x, y, z and origin) turned by its tile's basis, in place.</summary>
    private static void Turn(float[] buf, in Basis basis, int d)
    {
        for (int k = 0; k < 4; k++)
        {
            var v = basis * new Vector3(buf[d + k], buf[d + 4 + k], buf[d + 8 + k]);
            (buf[d + k], buf[d + 4 + k], buf[d + 8 + k]) = (v.X, v.Y, v.Z);
        }
    }

    public void OnOriginShifted(OriginShift shift)
    {
        foreach (var p in _pools) p.LastAt = Anywhere;
    }

    public override void _Process(double delta)
    {
        _sinceUpdate += delta;
        if (GetViewport()?.GetCamera3D() is not { } cam) return;
        if (_levels != Styles.RealPlants.Vines) MakePools();
        var at = cam.GlobalPosition;
        if (_tilesChanged)
        {
            foreach (var p in _pools) p.Stale = true;
            _tilesChanged = false;
        }
        // a shift moved this node with the tiles: every pool is filled again in the new world space, at once
        bool forced = false;
        foreach (var p in _pools) forced |= p.LastAt.X == float.MaxValue;
        if (!forced && _sinceUpdate < 0.2) return;
        bool filled = false;
        foreach (var p in _pools)
        {
            if (!forced && !p.Stale && at.DistanceSquaredTo(p.LastAt) < p.StepM * p.StepM) continue;
            if (!filled) GlobalTransform = Transform3D.Identity;
            filled = true;
            p.LastAt = at;
            p.Stale = false;
            Fill(p, at);
        }
        if (filled) _sinceUpdate = 0;
    }

    /// <summary>Gathers a pool's modules from the tiles.</summary>
    private static void Fill(Pool p, Vector3 at)
    {
        // a module is taken by its middle: half a module more, so every vine within the range is drawn. A realistic level is
        // cut to its distance by the shader, and holds what the camera may come to before the next fill
        float reach = p.To + (p.Real ? p.StepM + 1f : VineyardPlan.ModuleM * 0.75f), reach2 = reach * reach;
        float least = p.Real ? Math.Max(0f, p.From - p.StepM - 1f) : 0f, least2 = least * least;
        const float cell = VineyardBuilder.VineCellM;
        var buf = p.Buf;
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
                    for (int i = 0; i < vc.Count && n < p.Capacity; i++)
                    {
                        int s = i * FloatsPerInstance;
                        // the module's middle: its origin plus half its x column
                        float mx = src[s + 3] + src[s] * 0.5f - lx, mz = src[s + 11] + src[s + 8] * 0.5f - lz;
                        float d2 = mx * mx + mz * mz;
                        if (d2 > reach2) continue;
                        if (p.Real)
                        {
                            // as the shader measures it, height and all: seen from a balloon the near rows are the far level's
                            float my = src[s + 7] + src[s + 4] * 0.5f - local.Y;
                            d2 += my * my;
                            if (d2 > reach2 || d2 < least2) continue;
                        }
                        int d = n * FloatsPerInstance;
                        Array.Copy(src, s, buf, d, FloatsPerInstance);
                        if (turned) Turn(buf, basis, d);
                        buf[d + 3] += o.X;
                        buf[d + 7] += o.Y;
                        buf[d + 11] += o.Z;
                        n++;
                    }
                }
        }
        if (n >= p.Capacity && p.Capacity < MaxCapacity)
        {
            p.Capacity = Math.Min(MaxCapacity, p.Capacity * 2);
            p.Buf = new float[p.Capacity * FloatsPerInstance];
            p.Multi.InstanceCount = p.Capacity;
            p.LastAt = Anywhere;
            return;
        }
        p.Multi.Buffer = buf;
        p.Multi.VisibleInstanceCount = n;
    }
}
