using System.Collections.Concurrent;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Streams terrain chunks in LOD rings around registered anchors. Workers (Task.Run) do
/// file IO, decoding and array building; the main thread commits a budgeted number of
/// Godot resources per frame to avoid hitches. With BuildMeshes=false (dedicated server)
/// only ChunkGrid data is loaded, which is all height queries need.
///
/// <para>
/// The flat world's <see cref="IWorldGround"/> (#1532), served through <see cref="Ground"/>: gameplay asks
/// that, never this class, and cannot pass this class where the ground is wanted.
/// </para>
/// </summary>
public partial class ChunkManager : Node3D, IOriginContainer, IOriginShiftAware
{
    /// <summary>
    /// Ground by settlement class (#2388): a village's town paving as yards and verges (<see cref="VillageGround"/>) and town
    /// streets' level forecourts (<see cref="TerrainMeshBuilder.ForecourtM"/>). <c>--no-groundbyclass</c>: neither, the "before".
    /// </summary>
    public static readonly bool GroundByClass = !CmdArgs.Has("--no-groundbyclass");

    /// <summary>Ticks whenever a tile's ground is drawn, rebuilt or dropped (<see cref="IWorldGround.Version"/>, #2031).</summary>
    public int GroundVersion { get; private set; }

    /// <summary>The ground gameplay asks (#1532): this streamer's tiles, in the flat world.</summary>
    public IWorldGround Ground => _ground ??= new FlatGround(this);

    private FlatGround? _ground;

    [Export] public bool BuildMeshes { get; set; } = true;
    [Export] public bool BuildCollision { get; set; } = true;

    private const double PlayEvalInterval = 0.1;

    /// <summary>
    /// Loads as fast as the machine allows, for an offline render that owns the clock.
    ///
    /// <para>
    /// Every throttle below exists for somebody watching: the commit budget keeps a tile's
    /// ArrayMesh from hitching a live frame, and the build cap keeps a streaming client from
    /// flooding the server. A video export has neither problem — nobody is watching, and the
    /// frame is only captured once the world has settled, so a hitch costs exactly nothing while
    /// the wait for it costs the whole export.
    /// </para>
    /// </summary>
    public bool OfflineMode { get; set; }

    private double EvalInterval => OfflineMode ? 0 : PlayEvalInterval;

    /// <summary>
    /// Main-thread milliseconds a frame may spend turning finished builds into Godot meshes.
    /// A budget in time rather than a count of meshes: a stride-50 horizon tile is 441
    /// vertices and a stride-1 one is a million, and "two per frame" was sized for the latter,
    /// so a teleport spent seconds committing far tiles one pair at a time.
    /// </summary>
    public double CommitBudgetMs { get; set; } = 4;
    private const double VrCommitBudgetMs = 2;

    /// <summary>
    /// Multiplies the per-frame commit slice while the loading screen caps the frame rate (#1381):
    /// 30 fps with a doubled slice commits as much per second as 60 fps did.
    /// </summary>
    public static double CommitBudgetScale { get; set; } = 1;

    public LodPolicy Lod { get; set; } = new();

    /// <summary>
    /// Where the player is looking, unit length, or zero for no preference. Tiles outside the
    /// camera's view cone are queued later than tiles inside it - never skipped, just
    /// deferred - so what is on screen does not wait on the ground behind your back.
    /// Set by <see cref="SetView"/>.
    /// </summary>
    public Vector3 ViewDirection { get; private set; }

    /// <summary>Where the view cone starts: the live camera's global position.</summary>
    public Vector3 ViewPosition { get; private set; }

    /// <summary>Half the camera's horizontal field of view, in degrees.</summary>
    public double ViewHalfFovDeg { get; private set; } = 55;

    /// <summary>
    /// How much later a tile straight behind the camera is queued: its ring distance is
    /// multiplied by this, so at 4 a tile four rings behind waits for the sixteenth ring in
    /// front. The weight climbs from 1 at the edge of the view cone over
    /// <see cref="ViewRampDeg"/>, so the sides wait less than the back.
    /// </summary>
    public double ViewBehindWeight { get; set; } = 4;

    /// <summary>Degrees past the cone's edge over which the weight climbs to <see cref="ViewBehindWeight"/>.</summary>
    public double ViewRampDeg { get; set; } = 60;

    /// <summary>
    /// Degrees added to the cone: covers the 16-sector rounding of the view direction (up to
    /// 11.25°) and a little turning, so the tile at the edge of the screen is not the one
    /// left waiting.
    /// </summary>
    private const double ViewMarginDeg = 15;

    /// <summary>
    /// Rings that ignore the view altogether: the ground underfoot, its collision, and what a
    /// turn of the head shows first. A third-person camera can sit across a tile boundary from
    /// its player, and none of these may wait on which way it points.
    /// </summary>
    private const int ViewExemptRings = 2;

    /// <summary>Points the loader's view cone along <paramref name="camera"/>. Main thread, every frame.</summary>
    public void SetView(Camera3D camera)
    {
        ViewPosition = camera.GlobalPosition;
        ViewDirection = -camera.GlobalTransform.Basis.Z;
        var size = camera.GetViewport().GetVisibleRect().Size;
        double aspect = size.Y > 0 ? size.X / size.Y : 16.0 / 9.0;
        double half = Mathf.DegToRad(Core.CameraLens.FovOf(camera)) / 2;
        // Fov is the vertical angle unless the camera keeps its width
        if (camera.KeepAspect == Camera3D.KeepAspectEnum.Height)
            half = Math.Atan(Math.Tan(half) * aspect);
        ViewHalfFovDeg = Mathf.RadToDeg(half);
    }

    /// <summary>
    /// Whether tiles are coming over the network right now. Decides the auto build cap: six
    /// chains is what a streaming server can feed, but local disk takes a core each.
    /// </summary>
    public Func<bool>? Streaming { get; set; }

    /// <summary>Explicit cap on builds in flight; 0 = decide from <see cref="Streaming"/>.</summary>
    public int MaxConcurrentBuildsOverride { get; set; }

    /// <summary>The 100 m far-horizon lattice drawn past the last ring. Null on a server.</summary>
    public HorizonLayer? Horizon { get; private set; }

    /// <summary>Whether <see cref="Initialize"/> builds the far horizon; off under earth, whose globe is its far ground (#1699).</summary>
    public bool WithHorizon { get; init; } = true;

    private IChunkSource? _source;

    /// <summary>
    /// Where tiles come from. Exposed so features that need the underlying data rather than the
    /// rendered world — GPX road matching reads <c>.road</c> tiles the streaming rings may never
    /// have loaded — can ask for it directly, and get the same shipped/cache/server tiering.
    /// </summary>
    public IChunkSource? Source => _source;
    /// <summary>The LV95 origin of world space, once initialised.</summary>
    public WorldOrigin? Origin => _origin;
    private WorldOrigin? _origin;
    private Material? _material;
    private static readonly StringName FlatEdgeParam = "flat_edge";
    private HashSet<TileId> _available = new();

    /// <summary>
    /// A phone (#63): half its cores, 2 to 4. They are big.LITTLE: more builds than big cores
    /// only heat it and starve the main thread, and every build holds megabytes of grids.
    /// <b>First of these fields</b> (#1032): static initializers run in the order they are
    /// written, and declared below <see cref="PlayMaxConcurrentBuilds"/> it was still 0 there, so
    /// a phone streaming from a server had no build slot at all and never got its ground.
    /// </summary>
    private static readonly int MobileMaxConcurrentBuilds = Math.Clamp(System.Environment.ProcessorCount / 2, 2, 4);

    /// <summary>
    /// Desktop ceiling on builds outside video export (#1381): two cores stay free for the OS and the
    /// main thread. Unbounded on a phone, which has its own cap above. Read by the caps below.
    /// </summary>
    private static readonly int DesktopBuildCeiling = Platform.IsMobile ? int.MaxValue
        : BuildPolicy.Ceiling(System.Environment.ProcessorCount);

    /// <summary>The BelowNormal threads builds run on (desktop, not video export); made on first use.</summary>
    private static readonly Lazy<BuildScheduler> BuildThreads = new(() => new BuildScheduler(DesktopBuildCeiling));
    private bool _capLogged;

    /// <summary>
    /// Tile builds allowed to run concurrently. Local disk could take far more, but the
    /// per-frame commit budget is the real limiter there, so a small number costs nothing
    /// locally and is what makes streaming usable.
    /// </summary>
    private static readonly int PlayMaxConcurrentBuilds = Platform.IsMobile ? MobileMaxConcurrentBuilds : 6;

    /// <summary>
    /// Offline the disk and the CPU are the only limits, so use the cores that are there.
    /// Two per core because each build is IO then CPU, and the halves interleave.
    /// </summary>
    private static readonly int OfflineMaxConcurrentBuilds = Platform.IsMobile ? MobileMaxConcurrentBuilds
        : Math.Max(PlayMaxConcurrentBuilds, System.Environment.ProcessorCount * 2);

    private static readonly int LocalMaxConcurrentBuilds = Platform.IsMobile ? MobileMaxConcurrentBuilds
        : Math.Max(PlayMaxConcurrentBuilds, System.Environment.ProcessorCount);

    /// <summary>Never below one: with no slot, nothing is ever built or even fetched.</summary>
    private int MaxConcurrentBuilds
    {
        get
        {
            if (OfflineMode) return Math.Max(1, OfflineMaxConcurrentBuilds);
            int cap = MaxConcurrentBuildsOverride > 0 ? MaxConcurrentBuildsOverride
                : Streaming?.Invoke() == true ? PlayMaxConcurrentBuilds
                : LocalMaxConcurrentBuilds;
            cap = BuildPolicy.Clamp(cap, DesktopBuildCeiling, out bool clamped);
            if (clamped && MaxConcurrentBuildsOverride > 0 && !_capLogged)
            {
                _capLogged = true;
                GD.Print($"[terrain] {MaxConcurrentBuildsOverride} parallel builds asked, held to {cap} to keep the PC responsive");
            }
            return Math.Max(1, cap);
        }
    }

    private int _buildsInFlight;

    /// <summary>
    /// Builds finer than the coarse stride, counted apart from the total. A stride-1 build holds
    /// ~300 MB while it runs (the surface, its road-blended copy, and the native copies handed to
    /// the RenderingServer), against a few MB for a far tile. Flying fast keeps every slot busy
    /// with fine tiles, and 32 of them at once exhausted memory and crashed the process in the
    /// native allocator. Capping only these keeps the far rings loading at full parallelism.
    /// </summary>
    private int _fineBuildsInFlight;
    private const int MaxFineBuilds = 6;
    private int _cancelledBuilds;

    /// <summary>Builds abandoned mid-flight because their tile stopped being wanted.</summary>
    public int CancelledBuilds => Volatile.Read(ref _cancelledBuilds);
    private int _fullLoads;
    private int _coarseLoads;

    /// <summary>
    /// Worker milliseconds spent in each stage of a tile build, summed across threads.
    ///
    /// <para>
    /// Here because the answer was not what arithmetic predicted. Reading a tile is obviously the
    /// expensive part right up until you time it, and a load path tuned against a guess is tuned
    /// against nothing — so the export prints this and the next change is aimed at whichever line
    /// is actually largest.
    /// </para>
    /// </summary>
    private readonly long[] _stageMs = new long[StageNames.Length];

    /// <summary>Build stages in the order a worker runs them; indexes into every stage array.</summary>
    public static readonly string[] StageNames =
    {
        "chunk", "holes+cover", "surface", "collision", "road-read", "road-mesh",
        "trees", "water", "bldg-read", "bldg-mesh", "blend+tail",
        // split out of road-mesh and bldg-mesh (#2405): the road stage's buildings read (settlement map, floor lift), the
        // street lights' and clutter's plans, the village dressing
        "road-places", "street", "village",
    };
    private const int StChunk = 0, StAux = 1, StSurface = 2, StCollision = 3, StRoadLoad = 4,
        StRoadMesh = 5, StTrees = 6, StWater = 7, StBldgLoad = 8, StBldgMesh = 9, StTail = 10,
        StRoadPlaces = 11, StStreet = 12, StVillage = 13;

    /// <summary>One finished tile build, for the session recorder.</summary>
    public readonly record struct BuildLog(TileId Id, int Stride, int Dist, double GroundMs,
        double CompleteMs, bool Collision, bool Roads, bool Buildings, long[] StageMs);

    /// <summary>Raised on the main thread when a build's last result is committed.</summary>
    public event Action<BuildLog>? BuildLogged;

    /// <summary>
    /// Raised on the main thread for every commit: tile, stride, kind, ms. Kind is "ground" (an
    /// interim result), "tail", or one collision piece: "coll-height", "coll-road", "coll-bldg".
    /// </summary>
    public event Action<TileId, int, string, double>? CommitLogged;

    /// <summary>The current cap on builds in flight, so a saturated loader can be recognised.</summary>
    public int BuildCap => MaxConcurrentBuilds;
    private readonly (string, double)[] _stageAvgScratch = new (string, double)[StageNames.Length];

    private int _completedBuilds;
    private double _lastCommitMs;
    private int _lastCommits;
    private readonly LatencyWindow _groundLatency = new(128);
    private readonly LatencyWindow _completeLatency = new(128);

    /// <summary>
    /// Build start -> first visible surface ("ground") and -> last result committed ("complete"),
    /// both measured on the main thread, so they include queueing behind the commit budget.
    /// </summary>
    private void RecordLatency(ChunkState state, BuildResult result)
    {
        if (state.BuildStartedTicks == 0) return;
        double ms = System.Diagnostics.Stopwatch.GetElapsedTime(state.BuildStartedTicks).TotalMilliseconds;
        if (!state.GroundRecorded && result.Mesh != null)
        {
            _groundLatency.Add(ms);
            state.GroundRecorded = true;
            state.GroundMs = ms;
        }
        if (result.Interim) return;
        _completeLatency.Add(ms);
        _completedBuilds++;
        state.BuildStartedTicks = 0;

        if (BuildLogged != null)
        {
            int dist = int.MaxValue;
            foreach (var anchor in _anchors)
                dist = Math.Min(dist, LodPolicy.Distance(result.Id, _origin!.TileAt(anchor.GlobalPosition)));
            BuildLogged(new BuildLog(result.Id, result.Stride, dist,
                state.GroundRecorded ? state.GroundMs : double.NaN, ms,
                result.CollisionMap != null, result.RoadsRequested, result.BuildingsRequested,
                result.StageMs ?? new long[StageNames.Length]));
        }
    }

    /// <summary>A snapshot of the loader for the performance overlay. Main thread only.</summary>
    public PerfStats GetPerfStats()
    {
        int pending = 0;
        foreach (var state in _chunks.Values) if (state.PendingStride >= 0) pending++;
        int builds = Math.Max(1, _completedBuilds);
        // reused, so the recorder can ask every frame without making garbage
        var stages = _stageAvgScratch;
        for (int i = 0; i < StageNames.Length; i++)
            stages[i] = (StageNames[i], Volatile.Read(ref _stageMs[i]) / (double)builds);
        return new PerfStats(
            Loaded: _chunks.Count, Desired: _desired.Count, Pending: pending,
            InFlight: Volatile.Read(ref _buildsInFlight), ReadyQueue: _ready.Count,
            Cancelled: CancelledBuilds, Completed: _completedBuilds,
            FullLoads: Volatile.Read(ref _fullLoads), CoarseLoads: Volatile.Read(ref _coarseLoads),
            HorizonBlocks: Horizon?.BlockCount ?? 0,
            GroundP50: _groundLatency.Percentile(0.5), GroundP95: _groundLatency.Percentile(0.95),
            CompleteP50: _completeLatency.Percentile(0.5), CompleteP95: _completeLatency.Percentile(0.95),
            LastCommitMs: _lastCommitMs, LastCommits: _lastCommits,
            StageAvgMs: stages);
    }

    /// <summary>The last N samples, for percentiles that follow what is loading now.</summary>
    private sealed class LatencyWindow(int size)
    {
        private readonly double[] _values = new double[size];
        private readonly double[] _scratch = new double[size];
        private int _count, _next;

        public void Add(double v)
        {
            _values[_next] = v;
            _next = (_next + 1) % _values.Length;
            _count = Math.Min(_count + 1, _values.Length);
        }

        public double Percentile(double p)
        {
            if (_count == 0) return double.NaN;
            Array.Copy(_values, _scratch, _count);
            Array.Sort(_scratch, 0, _count);
            return _scratch[Math.Min(_count - 1, (int)(p * _count))];
        }
    }

    /// <summary>Where the worker time went, longest first. Empty before anything has been built.</summary>
    public string BuildTimeReport()
    {
        var stages = StageNames.Select((name, i) => (Name: name, Ms: Volatile.Read(ref _stageMs[i]))).ToArray();

        long total = stages.Sum(x => x.Ms);
        if (total == 0) return "no builds";

        return string.Join(", ", stages
            .Where(x => x.Ms > 0)
            .OrderByDescending(x => x.Ms)
            .Select(x => $"{x.Name} {x.Ms / 1000.0:F1}s ({x.Ms * 100.0 / total:F0}%)"));
    }

    /// <summary>
    /// Tiles read at full and at coarse resolution since boot, and the bytes that implies.
    /// Reported by the video exporter, because "how much did we actually read" is the number
    /// this whole load path is optimised against.
    /// </summary>
    public (int Full, int Coarse, long Bytes) LoadStats
    {
        get
        {
            int full = Volatile.Read(ref _fullLoads);
            int coarse = Volatile.Read(ref _coarseLoads);
            const long fullBytes = ChunkFormat.GridSize * ChunkFormat.GridSize * 2L
                + ChunkFormat.HeaderSize;
            long coarseSide = (ChunkFormat.GridSize - 1) / ChunkFormat.CoarseStride + 1;
            long coarseBytes = coarseSide * coarseSide * 2L + ChunkFormat.HeaderSize;
            return (full, coarse, full * fullBytes + coarse * coarseBytes);
        }
    }
    private readonly List<Node3D> _anchors = new();
    private readonly Dictionary<TileId, ChunkState> _chunks = new();
    private readonly ConcurrentQueue<BuildResult> _ready = new();

    /// <summary>
    /// Tiles whose build threw or found nothing. Without this a failure left
    /// <c>PendingStride</c> set for ever and the tile was never retried or replaced — one
    /// exception on a worker permanently deleted that piece of the world.
    /// </summary>
    private readonly ConcurrentQueue<TileId> _failedBuilds = new();
    private double _sinceEval = double.MaxValue;

    /// <summary>
    /// Tiles the last ring evaluation asked for. Kept so <see cref="SettledNear"/> can tell
    /// "this tile is finished" from "this tile has not been queued yet" — the two look identical
    /// from <see cref="_chunks"/> alone.
    /// </summary>
    private readonly HashSet<TileId> _desired = new();

    private sealed class ChunkState
    {
        public int ActiveStride = -1;   // stride of the committed mesh (0 = grid-only), -1 = none
        public int PendingStride = -1;  // stride currently being built, -1 = idle
        public bool HasCollision;
        public bool PendingCollision;
        public bool HasRoads;
        public bool PendingRoads;
        public bool HasBuildings;
        public bool PendingBuildings;
        /// <summary>Its buildings were built as cells with occluders (#553), not as one mesh; and what the build in flight asked for.</summary>
        public bool BuildingCells, PendingCells;
        public bool HasBuildingCollision;

        // Collision waiting for its frame, one piece at a time (see CommitCollisionPieces).
        // Height cells are bits in ChunkNode.CollisionCell order; Done bits are never cleared,
        // so a rebuild keeps the old cell standing until its replacement lands.
        public float[]? QueuedHeight;
        public int HeightCellsQueued, HeightCellsDone;
        public Vector3[][]? QueuedRoadCells, QueuedBuildingCells;
        public int RoadCellsQueued, RoadCellsDone, BuildingCellsQueued;
        public bool CollisionQueued =>
            HeightCellsQueued != 0 || RoadCellsQueued != 0 || BuildingCellsQueued != 0;

        public ChunkGrid? Grid;
        public HashSet<int>? Holes;   // tunnel portals; null until the tile is first loaded
        /// <summary>The tile's tunnel bores (#119), with its collision: a body inside one is not under the ground.</summary>
        public List<(float[] Points, int Count, float Half, float Height)>? Bores;
        public bool HolesLoaded;
        /// <summary>
        /// The pits the tile's building sites are dug into (#619), tile-local; null until a build has
        /// planned its sites. Kept so a surface rebuilt without the buildings (a finer or coarser
        /// LOD) is cut the same, and for <see cref="IWorldGround.InPit"/>.
        /// </summary>
        public List<Construction.PitCut>? Pits;
        public byte[]? Cover;
        public bool CoverLoaded;
        /// <summary>
        /// The tile's still water (#299; null: none, or not kept). Kept where the cover is (tiles
        /// drawn finer than the coarse stride) and on a server; see <see cref="IWorldGround.TryGetWaterLevel"/>.
        /// </summary>
        public WaterLayer? Water;
        public ChunkNode? Node;

        /// <summary>Cancels the build in flight, if any. Bumping Generation orphans its results.</summary>
        public CancellationTokenSource? Cts;
        public int Generation;

        /// <summary>Stopwatch timestamp of the build in flight, 0 when idle; for the perf overlay.</summary>
        public long BuildStartedTicks;
        public bool GroundRecorded;
        public double GroundMs;

        public void CancelPending()
        {
            if (Cts == null) return;
            Cts.Cancel();
            Cts = null;
            Generation++;
            PendingStride = -1;
            PendingCollision = false;
            PendingRoads = false;
            PendingBuildings = false;
        }
    }

    // Meshes arrive as ready ArrayMesh resources: the worker builds them (RenderingServer is
    // thread-safe), so the main thread's share of a commit is assigning them to nodes.
    private readonly record struct BuildResult(
        TileId Id, int Stride, int Generation, ChunkGrid Grid, bool Interim,
        ArrayMesh? Mesh, float[]? CollisionMap,
        ArrayMesh? Roads, bool RoadsRequested,
        HashSet<int>? Holes, byte[]? Cover,
        ArrayMesh? Buildings, Vector3[][]? BuildingFaces, bool BuildingsRequested,
        ChunkNode.TreeMeshes? Trees, ArrayMesh? Water,
        Vector3[][]? RoadCollisionFaces = null, long[]? StageMs = null,
        Interiors.DoorSpot[]? Doors = null,
        List<(float[] Points, int Count, float Half, float Height)>? Bores = null,
        WaterLayer? WaterLayer = null, SignalBuilder.Lamps? Lamps = null,
        ArrayMesh?[]? BuildingCells = null, Vector3[]? OccluderVertices = null, int[]? OccluderIndices = null,
        ArrayMesh? Sites = null, Construction.CraneRig[]? Cranes = null,
        List<Construction.PitCut>? Pits = null, RoadSignBuilder.Label[]? SignNames = null,
        ArrayMesh?[]? BuildingProxies = null, ArrayMesh?[]? RoadCells = null, ArrayMesh?[]? RoadPaintCells = null,
        StopBuilder.Spot[]? StopSpots = null, ArrayMesh?[]? StreetLightCells = null, ArrayMesh?[]? Village = null,
        ArrayMesh?[]? ClutterCells = null, StreetLife? StreetLife = null,
        ArrayMesh?[]? VineyardWalls = null, ArrayMesh?[]? VineyardStones = null, Vineyard.VineyardBuilder.VineCell?[]? VineRows = null);

    private Material? _roadMaterial;
    private Material? _buildingMaterial;
    private Material? _treeMaterial;
    private Material? _waterMaterial;

    public void Initialize(IChunkSource source, WorldOrigin origin, TerrainManifest manifest,
        Material? material, Material? roadMaterial = null, Material? buildingMaterial = null,
        Material? treeMaterial = null, Material? waterMaterial = null)
    {
        _source = source;
        _origin = origin;
        _material = material;
        // the tiles' square dissolves into the globe at its edge while the globe is drawn (#1528, World/Globe)
        (material as ShaderMaterial)?.SetShaderParameter(FlatEdgeParam, 1);
        _roadMaterial = roadMaterial;
        _buildingMaterial = buildingMaterial;
        _treeMaterial = treeMaterial;
        _waterMaterial = waterMaterial;
        _available = manifest.Tiles.Select(t => t.Id).ToHashSet();

        if (BuildMeshes && WithHorizon && material is ShaderMaterial)
        {
            // its own material instance: the discard rectangle must not touch the tiles
            var horizonMaterial = Styles.StyleKit.Material(Styles.MaterialRole.Terrain);
            // and the horizon blocks' circle at theirs
            horizonMaterial.SetShaderParameter(FlatEdgeParam, 2);
            Horizon = new HorizonLayer { Name = "Horizon" };
            Horizon.Initialize(source, origin, horizonMaterial,
                () => _anchors.Select(a => a.GlobalPosition));
            AddChild(Horizon);
            FitHorizonCoverage();
        }

        // A server only holds grids for height queries around players, so the player's
        // render distance means nothing to it: it keeps a small fixed radius of tiles, and only
        // the 5 KB coarse companions — nothing on the server builds on the ground (no meshes,
        // no collision, players are proxies), and 2 MB full grids made its memory grow ~50 MB
        // per player spread out across the country.
        if (BuildMeshes) ApplySettings(GameSettings.Current);
        else Lod = new LodPolicy { Rings = new LodPolicy.Ring[] { new(ServerGridRadius, ChunkFormat.CoarseStride) } };
    }

    /// <summary>Tiles of height data a server keeps around each player (coarse, 5 KB each).</summary>
    private const int ServerGridRadius = 2;

    /// <summary>
    /// Takes the player's settings: ring table, budgets, horizon reach. Safe to call at any
    /// time — the next evaluation rebuilds tiles whose stride changed and unloads the rest
    /// through the ordinary hysteresis.
    /// </summary>
    private static readonly StringName BuildingBoxFromParam = "world_building_box_from";

    public void ApplySettings(GameSettings s)
    {
        var was = Lod;
        Lod = LodPolicy.FromSettings(s);
        // the preset's far-box and paint distances on the tiles already drawn (#1216): ranges, nothing to rebuild;
        // the windows fade before the boxes take over (building.gdshaderinc)
        RenderingServer.GlobalShaderParameterSet(BuildingBoxFromParam, Lod.BuildingBoxFromM);
        if (was.BuildingBoxFromM != Lod.BuildingBoxFromM || was.RoadPaintToM != Lod.RoadPaintToM)
            foreach (var state in _chunks.Values)
                state.Node?.SetRanges(Lod.BuildingBoxFromM, Lod.RoadPaintToM);
        if (Styles.StyleKit.Detail != Detail)
        {
            Detail = Styles.StyleKit.Detail;
            RebuildVisuals();
        }
        // a headset frame is 11 ms at 90 Hz, and a missed one is warped and smeared over Link (#244)
        CommitBudgetMs = XR.XrSession.Active ? Math.Min(s.CommitBudgetMs, VrCommitBudgetMs) : s.CommitBudgetMs;
        MaxConcurrentBuildsOverride = s.MaxConcurrentBuilds;
        if (Horizon != null)
        {
            Horizon.DistanceM = s.HorizonKm * 1000.0;
            FogUniforms.Apply(Horizon.Material);
        }
        ApplyOcclusion();
        _sinceEval = double.MaxValue;
    }

    /// <summary>
    /// How finely the tile meshes are built: the visual style's (<see cref="Styles.StyleKit.Detail"/>),
    /// taken by <see cref="ApplySettings"/>. Each build reads it once, when it starts.
    /// </summary>
    public Styles.MeshDetail Detail { get; private set; } = Styles.MeshDetail.Low;

    /// <summary>
    /// Material of the piers and jetties (#377), a <see cref="Styles.MaterialRole.Prop"/> one; null:
    /// they are not drawn (their collision still is).
    /// </summary>
    public Material? PierMaterial { get; set; }

    /// <summary>The street lights' body and lamp material (Prop role, lit lenses) and their pools of light (#2252); null: none drawn.</summary>
    public (Material Lamp, Material Pool)? StreetLightMaterials { get; set; }

    /// <summary>The materials a tile's furniture is drawn with: the earth world draws its leaves' with the same (#1510).</summary>
    public (Material? Road, Material? Building, Material? Tree, Material? Water, Material? Prop) FurnishMaterials =>
        (_roadMaterial, _buildingMaterial, _treeMaterial, _waterMaterial, PierMaterial);

    /// <summary>
    /// The landings changed (#377: <c>landings.json</c> streamed in after the tiles round the player
    /// were built): the tiles <paramref name="affected"/> selects build their roads (the piers' mesh)
    /// and their collision (the piers' faces) again. The old ones stay until the new ones land.
    /// </summary>
    public void RebuildPiers(Func<TileId, bool> affected)
    {
        int tiles = 0;
        foreach (var (id, state) in _chunks)
        {
            if (!affected(id)) continue;
            state.HasRoads = false;
            state.HasCollision = false;
            tiles++;
        }
        _sinceEval = double.MaxValue;
        if (tiles > 0) GD.Print($"[terrain] {tiles} tiles build their piers");
    }

    /// <summary>
    /// Builds every tile's meshes again, in place: ground, roads, buildings, trees and water, for
    /// a style with another <see cref="Detail"/> (or <c>/style rebuild</c>). The old meshes stay
    /// drawn until each tile's new ones commit, and its collision is left alone, so the player,
    /// physics and the network session carry on through it. Builds in flight are cancelled: they
    /// would commit the old detail. Main thread.
    /// </summary>
    public void RebuildVisuals()
    {
        if (!BuildMeshes) return;
        int tiles = 0;
        foreach (var state in _chunks.Values)
        {
            if (state.Cts != null)
            {
                state.CancelPending();
                Interlocked.Increment(ref _cancelledBuilds);
            }
            if (state.ActiveStride < 0 && !state.HasRoads && !state.HasBuildings) continue;
            state.ActiveStride = -1;
            state.HasRoads = false;
            state.HasBuildings = false;
            tiles++;
        }
        _sinceEval = double.MaxValue;
        GD.Print($"[terrain] rebuilding {tiles} tiles at {Detail} detail");
    }

    /// <summary>
    /// One tile's meshes built again, in place, as <see cref="RebuildVisuals"/> does every tile's: its doors changed
    /// (<see cref="Interiors.DoorWarden"/> found some with no doorway inside, #1766). Its collision is left alone. Main thread.
    /// </summary>
    public void RebuildTile(TileId id)
    {
        if (!BuildMeshes || !_chunks.TryGetValue(id, out var state)) return;
        if (state.ActiveStride < 0 && !state.HasRoads && !state.HasBuildings) return;
        if (state.Cts != null)
        {
            state.CancelPending();
            Interlocked.Increment(ref _cancelledBuilds);
        }
        state.ActiveStride = -1;
        state.HasRoads = false;
        state.HasBuildings = false;
        _sinceEval = double.MaxValue;
    }

    /// <summary>
    /// Dissolves world geometry lying on the segment between two points - used to clear the line
    /// between a camera and what it is filming.
    ///
    /// <para>
    /// It lives here because the five world materials are shared by every tile: one uniform write
    /// reaches the whole streamed world, whatever has loaded since. The alternative, per-instance
    /// transparency, is not available - the trees are a MultiMesh sharing a single material, and
    /// every one of these shaders is <c>unshaded</c> with no alpha blend at all.
    /// </para>
    ///
    /// <para>
    /// A radius of 0 disables it, and the shaders branch on that before touching anything, so
    /// modes that never call this render exactly as they did before.
    /// </para>
    ///
    /// <para>
    /// Buildings and trees only - deliberately NOT the terrain. Dissolving ground opens a hole
    /// straight through to the sky, which looks far more broken than the hillside it was hiding;
    /// a camera behind a ridge is already rejected outright by <c>ShotContext.CanSee</c> before
    /// the shot is ever committed. Roads are excluded for the simpler reason that a ribbon lying
    /// flat on the ground never occludes anything.
    /// </para>
    /// </summary>
    public void SetSightlineCut(Vector3 from, Vector3 to, float radius)
    {
        // the cut dissolves the buildings between the camera and its subject; their occluders
        // would still hide it (#553)
        bool cut = radius > 0f;
        if (cut != _cutting) { _cutting = cut; ApplyOcclusion(); }
        foreach (var m in new[] { _buildingMaterial, _treeMaterial })
        {
            if (m is not ShaderMaterial shader) continue;
            shader.SetShaderParameter("cut_from", from);
            shader.SetShaderParameter("cut_to", to);
            shader.SetShaderParameter("cut_radius", radius);
        }
    }

    /// <summary>A loaded tile's building collision body, if it has one.</summary>
    public StaticBody3D? BuildingBodyAt(TileId id) =>
        _chunks.TryGetValue(id, out var state) ? state.Node?.BuildingBody : null;

    private MeshInstance3D? GroundMeshAt(GroundTile tile) => GroundMeshAt(tile.FlatId);

    /// <summary>
    /// A loaded LV95 tile's ground mesh, for the flat world's per-tile shader parameters (<see cref="PhotoLayer"/>, the ski
    /// slopes' layer, #887): the flat streamer's own, as <see cref="RoadsAt"/> (#1684).
    /// </summary>
    public MeshInstance3D? GroundMeshAt(TileId id) =>
        _chunks.TryGetValue(id, out var state) ? state.Node?.Ground : null;

    /// <summary>A loaded tile's road mesh, for per-tile shader parameters (the ski slopes, #887).</summary>
    public MeshInstance3D? RoadsAt(TileId id) =>
        _chunks.TryGetValue(id, out var state) ? state.Node?.RoadMesh : null;

    /// <summary>
    /// The buildings with players inside, for the facade shader's occupancy cues (more lit
    /// windows, figures behind the glass). Each box is (world x, world z, half width along the
    /// axis, half depth across it); each axis (cos, sin, how busy 0..1, 0). At most 8.
    /// </summary>
    public void SetOccupancy(Vector4[] boxes, Vector4[] axes, int count)
    {
        _occupancy = (boxes, axes, count);
        if (_buildingMaterial is not ShaderMaterial shader) return;
        shader.SetShaderParameter("occupied_box", boxes);
        shader.SetShaderParameter("occupied_axis", axes);
        shader.SetShaderParameter("occupied_count", Math.Min(count, 8));
    }

    /// <summary>
    /// Open doors whose portal shows (<c>Interiors.DoorPortals.OpenDoors</c>): the building shader
    /// leaves out their baked closed leaf and handle.
    /// </summary>
    public void SetOpenDoors(Vector4[] boxes, Vector4[] axes, int count)
    {
        _openDoors = (boxes, axes, count);
        if (_buildingMaterial is not ShaderMaterial shader) return;
        shader.SetShaderParameter("open_door_box", boxes);
        shader.SetShaderParameter("open_door_axis", axes);
        shader.SetShaderParameter("open_door_count", Math.Min(count, Interiors.DoorPortals.MaxOpenDoors));
    }

    private (Vector4[] Boxes, Vector4[] Axes, int Count)? _occupancy, _openDoors;

    /// <summary>
    /// The origin moved (#185). The tiles are children and have moved already; what remains is
    /// what this keeps in world space elsewhere: the view, the door index, and the boxes the
    /// building shader was handed, which their owners only push again when they change.
    /// </summary>
    public void OnOriginShifted(OriginShift shift)
    {
        ViewPosition = shift.Point(ViewPosition);
        ViewDirection = shift.Direction(ViewDirection);
        Interiors.DoorIndex.Shift(shift);
        if (_occupancy is { } o) SetOccupancy(ShiftBoxes(o.Boxes, shift), ShiftAxes(o.Axes, shift), o.Count);
        if (_openDoors is { } d) SetOpenDoors(ShiftDoors(d.Boxes, shift), ShiftAxes(d.Axes, shift), d.Count);
    }

    /// <summary>Boxes of (world x, world z, half width, half depth), moved by a shift.</summary>
    private static Vector4[] ShiftBoxes(Vector4[] boxes, OriginShift shift) =>
        boxes.Select(b =>
        {
            var p = shift.Point(new Vector3(b.X, 0, b.Y));
            return new Vector4(p.X, p.Z, b.Z, b.W);
        }).ToArray();

    /// <summary>Open doors' boxes of (world x, y, z, half width), moved by a shift (#2342): read as the ones above, a shift put every open door's baked leaf back.</summary>
    private static Vector4[] ShiftDoors(Vector4[] boxes, OriginShift shift) =>
        boxes.Select(b =>
        {
            var p = shift.Point(new Vector3(b.X, b.Y, b.Z));
            return new Vector4(p.X, p.Y, p.Z, b.W);
        }).ToArray();

    /// <summary>Axes of (cos, sin, ...) in the XZ plane, turned by a shift.</summary>
    private static Vector4[] ShiftAxes(Vector4[] axes, OriginShift shift) =>
        axes.Select(a =>
        {
            var v = shift.Direction(new Vector3(a.X, 0, a.Y));
            return new Vector4(v.X, v.Z, a.Z, a.W);
        }).ToArray();

    /// <summary>
    /// Adds tiles the client did not know about, so they become streamable.
    ///
    /// A client with a partial copy of the world has a manifest listing only what it shipped
    /// with. Merging the server's list is what turns "there is nothing there" into "ask the
    /// server for it"; without it the streamer would never even try, because the LOD rings
    /// skip any tile that is not in <c>_available</c>.
    ///
    /// <para>
    /// With a generated fill, the new tiles stop being generated and the generated tiles round
    /// them blend differently, so those are unloaded — not rebuilt in place: a commit whose roads,
    /// buildings or trees are null leaves the old ones standing, which would put generated houses
    /// on real ground — their cached assets dropped, and <see cref="TerrainReplaced"/> raised
    /// for them. Main thread only.
    /// </para>
    /// </summary>
    /// <returns>How many tiles were new.</returns>
    public int MergeAvailableTiles(IEnumerable<TileId> tiles)
    {
        var added = new HashSet<TileId>();
        foreach (var id in tiles)
            if (_available.Add(id)) added.Add(id);
        if (added.Count == 0) return 0;

        if (_fallback != null)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            _fallback.SetReal(_available);
            // a tile whose blend window holds a new real tile: ProceduralWorld.BlendWindow's reach
            bool Affected(TileId id)
            {
                if (added.Contains(id)) return true;
                if (_available.Contains(id)) return false;   // real before, and unchanged
                for (int dz = -BlendReachTiles; dz <= BlendReachTiles; dz++)
                    for (int dx = -BlendReachTiles; dx <= BlendReachTiles; dx++)
                        if (added.Contains(id.Neighbour(dx, dz))) return true;
                return false;
            }
            ReplaceTiles(Affected);
            GD.Print($"[terrain] {added.Count} real tile(s) merged into the generated fill "
                + $"in {clock.Elapsed.TotalMilliseconds:F0} ms");
        }
        else
        {
            _worldVersion++;
            FitHorizonCoverage();
        }
        return added.Count;
    }

    // ---- the generated fill ------------------------------------------------------------------

    /// <summary>Tiles either side a generated tile's blend looks at (<see cref="ProceduralWorld.BlendWindow"/>).</summary>
    private const int BlendReachTiles = 4;

    private FallbackChunkSource? _fallback;
    private Action<Func<TileId, bool>?>? _invalidate;

    /// <summary>Bumped whenever the set of tiles that exist changes; part of the ring evaluator's key.</summary>
    private long _worldVersion;

    /// <summary>The generated fill, when there is one (<c>--generated off</c> leaves it null).</summary>
    public FallbackChunkSource? Fallback => _fallback;

    /// <summary>Whether a tile is drawn from generated rather than real data, as of now.</summary>
    public bool IsGenerated(TileId id) => _fallback?.Covers(id) == true;

    // The tile events of IWorldGround (#1532), raised with the flat world's GroundTile (FlatGround subscribes to them).

    /// <summary>
    /// Raised on the main thread after tiles were unloaded because the world under them changed,
    /// for anything that cached what it read from them (road surfaces, streams, trees to gather,
    /// lane graphs). The argument selects the affected tiles; null means all of them.
    /// </summary>
    private Action<Func<GroundTile, bool>?>? _terrainReplaced;


    /// <summary>
    /// Main thread: a tile's buildings, doors and trees have just committed, for systems that
    /// dress a tile (occasion decorations). The node is the tile's own, so anything parented to it
    /// unloads with it. Doors are tile-local, like <see cref="Interiors.DoorSpot.Position"/>.
    /// </summary>
    private Action<GroundTile, ChunkNode, Interiors.DoorSpot[]>? _tileFurnished;


    /// <summary>
    /// Main thread: a tile has left the building ring and shed its buildings (#553). Whatever
    /// the furnished event hung on them (signs, decorations) goes too; they come back with the
    /// next one if the tile comes near again.
    /// </summary>
    private Action<GroundTile, ChunkNode>? _tileUnfurnished;


    /// <summary>
    /// Buildings round the camera drawn in cells with occluders, for occlusion culling (#553). On:
    /// measured three times each way, it shortened the frame at street level (p50 4.4 to 4.1 ms,
    /// p99 5.6 to 5.0 ms, GPU -8 %) and from the air (mean -4 %, GPU -5 %).
    /// <c>--occlusion off</c> turns it off, for comparisons.
    /// </summary>
    public static bool OcclusionCells { get; set; } = Core.CmdArgs.Value("--occlusion", notFlag: true) != "off";

    /// <summary>
    /// Detail chosen by the distance from the eye, height included (LodPolicy.WithAltitude, #1112; every device
    /// since #1216, <c>--noverticallod</c> to measure without). Below 150 m above the ground nothing changes.
    /// </summary>
    public static bool VerticalLod { get; } = !Core.CmdArgs.Has("--noverticallod");

    /// <summary>Tiles within this many of an anchor's draw their buildings in cells.</summary>
    public const int CellRings = 1;

    private bool _cutting;

    /// <summary>An anchor this close above the ground is at street level: building cells round it (#553).</summary>
    public const float StreetEnterM = 40f;

    /// <summary>...and back to one mesh a tile once every anchor is this high (slack, so a hop does not rebuild).</summary>
    public const float StreetLeaveM = 120f;

    private bool _street;

    /// <summary>True while some anchor is near the ground, with hysteresis: where buildings hide things.</summary>
    private bool StreetLevel()
    {
        float lowest = float.MaxValue;
        foreach (var anchor in _anchors)
            if (IsInstanceValid(anchor) && HeightAt(anchor.GlobalPosition, out float ground))
                lowest = Math.Min(lowest, anchor.GlobalPosition.Y - ground);
        if (lowest == float.MaxValue) return _street;
        if (_street && lowest > StreetLeaveM) _street = false;
        else if (!_street && lowest < StreetEnterM) _street = true;
        return _street;
    }

    /// <summary>
    /// Occlusion culling on the main view (#553) while the buildings are occluders: off in VR (two
    /// eyes, one occlusion buffer) and while a sightline cut dissolves the buildings in the way.
    /// Except on a standalone headset (#1112), where it goes on the headset's own viewport: culled
    /// from between the eyes, an edge seen by one eye only may pop a few centimetres early, and a
    /// street's façades hide a city a Quest 2 could not draw. The portal cameras' viewports never
    /// cull: they stand inside the walls.
    /// </summary>
    public void ApplyOcclusion()
    {
        if (!IsInsideTree()) return;
        bool standaloneVr = XR.XrSession.Active && Platform.IsStandaloneVr && XR.XrSession.Rig != null;
        bool on = OcclusionCells && !_cutting && (!XR.XrSession.Active || standaloneVr);
        if (on) ProjectSettings.SetSetting("rendering/occlusion_culling/use_occlusion_culling", true);
        if (standaloneVr) XR.XrSession.Rig!.HeadsetView.UseOcclusionCulling = on;
        else GetViewport().UseOcclusionCulling = on;
    }

    /// <summary>Main thread: a tile has just come into the streamed rings (nothing is built yet).</summary>
    private Action<GroundTile>? _tileEntered;


    /// <summary>Main thread: a tile has been unloaded and its node freed.</summary>
    private Action<GroundTile>? _tileUnloaded;


    /// <summary>
    /// Generates every tile the real set does not have, inside the fallback's domain.
    /// <paramref name="invalidate"/> drops the selected tiles (all when null) from whatever cache
    /// sits above the source, since this class does not know the chain it was handed.
    /// </summary>
    public void UseFallback(FallbackChunkSource fallback, Action<Func<TileId, bool>?> invalidate)
    {
        _fallback = fallback;
        _invalidate = invalidate;
        var snap = fallback.SetReal(_available);
        _worldVersion++;
        _sinceEval = double.MaxValue;
        FitHorizonCoverage();
        // Initialize only deferred the horizon's first read: this is it, now with the fill
        Horizon?.Reload();
        GD.Print($"[terrain] generated fill {(snap.Enabled ? "on" : "off")}: "
            + $"{_available.Count} real tiles, domain {snap.Bounds}");
    }

    /// <summary>
    /// The dedicated server's mode (#937): the generated fill's domain grows round every anchor that
    /// stands outside it (<see cref="FallbackChunkSource.Reach"/>). A client fills round its own start, so
    /// a player who started 170 km from the server's spawn (<c>--at</c>), and the Battle Royale opened
    /// where they stand, had ground on their side and none on the server's: no heights, no road points,
    /// and a bot dropped there sank through the world. Off on clients.
    /// </summary>
    public bool FillFollowsAnchors { get; set; }

    /// <summary>Grows the fill round the anchors outside it, and drops the void tiles it now covers.</summary>
    private void ReachFill()
    {
        if (_fallback is not { Current.Enabled: true } fallback) return;
        foreach (var anchor in _anchors)
        {
            if (!GodotObject.IsInstanceValid(anchor)) continue;
            if (fallback.Reach(_origin!.TileAt(anchor.GlobalPosition)) is not { } box) continue;
            ReplaceTiles(id => box.Contains(id) && !_available.Contains(id));
            GD.Print($"[terrain] generated fill reaches {box} round {anchor.Name}");
        }
    }

    /// <summary>
    /// Switches the generated fill on or off while running: every generated tile is unloaded (or
    /// every missing one starts generating) and the horizon is rebuilt.
    /// </summary>
    public void SetFallbackEnabled(bool enabled)
    {
        if (_fallback == null || _fallback.Current.Enabled == enabled) return;
        _fallback.SetReal(_available, enabled);
        ReplaceTiles(id => !_available.Contains(id));
        GD.Print($"[terrain] generated fill {(enabled ? "on" : "off")}");
    }

    /// <summary>Unloads, uncaches and re-announces the tiles <paramref name="affected"/> selects.</summary>
    private void ReplaceTiles(Func<TileId, bool> affected)
    {
        foreach (var id in _chunks.Keys.Where(affected).ToList()) UnloadTile(id);
        _invalidate?.Invoke(affected);
        _worldVersion++;
        _sinceEval = double.MaxValue;
        FitHorizonCoverage();
        Horizon?.Reload();
        GroundVersion++;
        _terrainReplaced?.Invoke(tile => affected(tile.FlatId));
    }

    /// <summary>
    /// Sizes the horizon's coverage texture to every tile that can be drawn: the real set and the
    /// generated fill's domain.
    /// </summary>
    private void FitHorizonCoverage()
    {
        if (Horizon == null) return;
        var cover = TileRect.Bounding(_available);
        if (_fallback?.Current is { Enabled: true } snap)
            cover = cover is { } real ? real.Union(snap.Bounds) : snap.Bounds;
        if (cover is { } box) Horizon.EnsureCoverage(box);
    }

    // ---- debug menu (#339) -------------------------------------------------------------

    /// <summary>The tile layers the debug menu hid on every tile; none in play.</summary>
    public TileLayers HiddenLayers { get; private set; }

    private bool _hideReal, _hideGenerated;

    /// <summary>
    /// Hides tile layers, and whole tiles by where their data comes from, on every loaded tile and
    /// every tile built later. The horizon and the near trees are the caller's: they are nodes of
    /// their own. Main thread.
    /// </summary>
    public void SetDebugHidden(TileLayers layers, bool real, bool generated)
    {
        HiddenLayers = layers;
        _hideReal = real;
        _hideGenerated = generated;
        foreach (var (id, state) in _chunks)
            if (state.Node != null) ApplyDebugHidden(id, state.Node);
    }

    private void ApplyDebugHidden(TileId id, ChunkNode node)
    {
        node.HideLayers(HiddenLayers);
        node.Visible = !(IsGenerated(id) ? _hideGenerated : _hideReal);
    }

    /// <summary>
    /// Stops the rings following the anchors: what is loaded stays loaded, at the stride it has,
    /// so the camera can leave and look at it from outside. Builds already queued still commit.
    /// </summary>
    public bool FreezeRings
    {
        get => _freezeRings;
        set
        {
            _freezeRings = value;
            _sinceEval = double.MaxValue;
        }
    }

    private bool _freezeRings;

    /// <summary>Every loaded tile and the stride its ground is drawn at (-1: not built yet), for the debug overlay.</summary>
    public void ListTiles(List<(TileId Id, int Stride)> into)
    {
        into.Clear();
        foreach (var (id, state) in _chunks) into.Add((id, state.ActiveStride));
    }

    /// <summary>The stride a loaded tile's ground is drawn at; -1 when it is not loaded or not built yet.</summary>
    public int StrideAt(TileId id) => _chunks.TryGetValue(id, out var state) ? state.ActiveStride : -1;

    /// <summary>Real or generated: whether the rings may ask for a tile.</summary>
    private bool IsAvailable(TileId id) => _available.Contains(id) || _fallback?.Covers(id) == true;

    /// <summary>
    /// Real tiles this client believes exist, from local data plus anything merged in. Generated
    /// ones are not counted: this answers "does this client have a world of its own?".
    /// </summary>
    public int AvailableTileCount => _available.Count;

    /// <summary>
    /// Real tiles known to exist. Passed to a corridor survey so it never requests one that does not:
    /// a missing asset costs 7.3 s of retries over the network source before it gives up.
    /// </summary>
    public IReadOnlySet<TileId> AvailableTiles => _available;

    /// <summary>
    /// Registers a streaming anchor. Collision is built only around anchors that ask for it -
    /// by default any physics body, since a fly camera or a replay ghost never touches the
    /// ground and a 1001^2 HeightMapShape3D is the most expensive thing a frame can commit.
    /// </summary>
    public void AddAnchor(Node3D anchor, bool? collision = null)
    {
        if (!_anchors.Contains(anchor)) _anchors.Add(anchor);
        if (collision ?? anchor is PhysicsBody3D) _collisionAnchors.Add(anchor);
    }

    public void RemoveAnchor(Node3D anchor)
    {
        _anchors.Remove(anchor);
        _collisionAnchors.Remove(anchor);
    }

    private readonly HashSet<Node3D> _collisionAnchors = new();

    /// <summary>
    /// The dedicated server's mode (#837): a collision anchor (a server-run bot) wants collision on the
    /// tiles within <see cref="CollisionReach.RadiusM"/> of it or of its look-ahead point, not the
    /// client's ring of <see cref="LodPolicy.CollisionMaxDist"/> tiles, none high in the air, and a
    /// tile every such anchor has left by <see cref="CollisionReach.ReleaseM"/> is freed back to its
    /// coarse grid. Off on clients.
    /// </summary>
    public bool CollisionByRadius { get; set; }

    /// <summary>Where a radius-mode anchor is and where it is heading (LV95), and whether it is high in the air.</summary>
    private (double E, double N, double AheadE, double AheadN, bool Airborne) ReachOf(Node3D anchor)
    {
        var pos = anchor.GlobalPosition;
        var (e, n) = _origin!.ToLv95(pos);
        var v = anchor is CharacterBody3D body ? body.Velocity : Vector3.Zero;
        var ahead = CollisionReach.Ahead(e, n, pos.Y, v.X, -v.Z, v.Y);
        bool airborne = HeightAt(pos, out float ground)
            && pos.Y - ground > CollisionReach.AirGapM && ahead.Alt - ground > CollisionReach.AirGapM;
        return (e, n, ahead.E, ahead.N, airborne);
    }

    /// <summary>The ring key's part for a radius-mode anchor: its 250 m cell, its look-ahead's, airborne.</summary>
    private long ReachKey(Node3D anchor)
    {
        if (!CollisionByRadius || !_collisionAnchors.Contains(anchor)) return 0;
        var r = ReachOf(anchor);
        return CollisionReach.CellKey(r.E, r.N) * 31 ^ CollisionReach.CellKey(r.AheadE, r.AheadN) ^ (r.Airborne ? 1 : 0);
    }

    /// <summary>The anchors that want collision around them (<see cref="World.TreeColliders"/> follows them too).</summary>
    public IEnumerable<Node3D> CollisionAnchors => _collisionAnchors.Where(GodotObject.IsInstanceValid);

    public bool HasAnchor(Node3D anchor) => _anchors.Contains(anchor);

    /// <summary>Every streaming anchor, with or without collision. Check each with <c>IsInstanceValid</c>.</summary>
    public IReadOnlyList<Node3D> Anchors => _anchors;

    public int ActiveChunkCount => _chunks.Count;

    /// <summary>Bilinear terrain height at a world position, if that chunk's data is loaded.</summary>
    /// <summary>
    /// True when nothing is loading, building or waiting to be committed.
    ///
    /// <para>
    /// The video exporter waits on this before capturing each frame. Streaming is asynchronous
    /// and deliberately budgeted — a couple of meshes per frame — so a camera that has just
    /// jumped somewhere new renders a hole for a second or two. That is invisible in play and
    /// permanent in a recording.
    /// </para>
    /// </summary>
    public bool Settled
    {
        get
        {
            if (!_ready.IsEmpty) return false;
            if (Interlocked.CompareExchange(ref _buildsInFlight, 0, 0) > 0) return false;
            foreach (var state in _chunks.Values)
                if (state.PendingStride >= 0) return false;
            return true;
        }
    }

    /// <summary>
    /// True when nothing within <paramref name="rings"/> tiles of <paramref name="eye"/> is still
    /// loading, ignoring the rest of the world.
    ///
    /// <para>
    /// <see cref="Settled"/> answers "is anything, anywhere, still loading", which is a far
    /// stronger question than a frame needs: it stalls on tiles nine rings out and behind the
    /// camera. Distance makes the difference small: past the rings the 100 m horizon lattice
    /// is drawn anyway, so a far tile that has not arrived shows the same ridge at a coarser
    /// pitch rather than a hole. (With fog on, the old argument still holds too: the terrain
    /// shader's <c>fog_color</c> and the environment background are the same colour.)
    /// </para>
    /// </summary>
    public bool SettledNear(Vector3 eye, int rings)
    {
        if (_origin == null) return Settled;
        if (!_ready.IsEmpty) return false;

        var centre = _origin.TileAt(eye);
        foreach (var id in _desired)
        {
            if (LodPolicy.Distance(id, centre) > rings) continue;

            // Not started at all. This is the case that matters: EvaluateRings breaks out of its
            // loop when the build cap is reached, so tiles further down the nearest-first order
            // have no state yet — and testing only the states that exist would report a world as
            // settled before most of it had been asked for.
            if (!_chunks.TryGetValue(id, out var state)) return false;

            // Mid-build. StartBuild sets PendingStride on the main thread before the worker
            // starts, so every in-flight build is covered here and _buildsInFlight need not be.
            if (state.PendingStride >= 0) return false;

            if (BuildMeshes && state.ActiveStride < 0) return false;
        }

        return true;
    }

    /// <summary>
    /// True when every tile within <paramref name="rings"/> of <paramref name="eye"/> is finished as
    /// the last ring evaluation wants it: its mesh at the wanted stride (not a coarse one standing in
    /// for the fine one still to come), its roads, buildings and collision built and committed.
    /// <see cref="SettledNear"/> is true as soon as each tile has some mesh, enough for a frame in
    /// play; a film shot (the trailer, #706) waits for this instead, or the ground beside the camera
    /// is still the coarse one when the actors arrive.
    /// </summary>
    public bool CompleteNear(Vector3 eye, int rings)
    {
        if (_origin == null) return Settled;
        if (!_ready.IsEmpty) return false;
        var centre = _origin.TileAt(eye);
        foreach (var (id, want) in _ordered)
        {
            if (LodPolicy.Distance(id, centre) > rings) continue;
            if (!_chunks.TryGetValue(id, out var state) || state.PendingStride >= 0 || state.Grid == null) return false;
            if (BuildMeshes && state.ActiveStride != want.Stride) return false;
            if (want.Roads && (!state.HasRoads || state.PendingRoads || state.QueuedRoadCells != null)) return false;
            if (want.Buildings && (!state.HasBuildings || state.PendingBuildings || state.QueuedBuildingCells != null)) return false;
            if (want.Collision && (!state.HasCollision || !state.HasBuildingCollision || state.PendingCollision || state.CollisionQueued))
                return false;
        }
        return true;
    }

    /// <summary>
    /// How many of the tiles within <paramref name="rings"/> of <paramref name="eye"/> are built,
    /// of how many are wanted there: the loading screen's progress bar. Counted the way
    /// <see cref="SettledNear"/> decides, so done == total is the same moment it turns true.
    /// </summary>
    public (int Done, int Total) ProgressNear(Vector3 eye, int rings)
    {
        if (_origin == null) return (0, 0);
        var centre = _origin.TileAt(eye);
        int done = 0, total = 0;
        foreach (var id in _desired)
        {
            if (LodPolicy.Distance(id, centre) > rings) continue;
            total++;
            if (_chunks.TryGetValue(id, out var state) && state.PendingStride < 0
                && (!BuildMeshes || state.ActiveStride >= 0))
                done++;
        }
        return (done, total);
    }

    /// <summary>
    /// How many of the tiles within <paramref name="rings"/> of <paramref name="eye"/> are
    /// playable, of how many are wanted there: the loading screen's bar. Far weaker than
    /// <see cref="ProgressNear"/> on purpose: a tile counts once any mesh is drawn (an interim or
    /// coarse one will do; refinement, roads and buildings stream in while you play), and a tile
    /// a body stands on also needs its collision. The fly camera wants none, so it never waits on it.
    /// </summary>
    public (int Done, int Total) PlayableNear(Vector3 eye, int rings)
    {
        if (_origin == null) return (0, 0);
        var centre = _origin.TileAt(eye);
        int done = 0, total = 0;
        foreach (var (id, want) in _wanted)
        {
            if (LodPolicy.Distance(id, centre) > rings) continue;
            total++;
            if (!_chunks.TryGetValue(id, out var state)) continue;
            if (BuildMeshes && state.ActiveStride < 0) continue;
            if (want.Collision && !state.HasCollision) continue;
            done++;
        }
        return (done, total);
    }

    /// <summary>Why <see cref="Settled"/> is false, for diagnosing a stalled export.</summary>
    public string SettleReport()
    {
        int pending = 0;
        foreach (var state in _chunks.Values) if (state.PendingStride >= 0) pending++;
        return $"tiles={_chunks.Count} ready={_ready.Count} "
            + $"inFlight={Interlocked.CompareExchange(ref _buildsInFlight, 0, 0)} pending={pending} "
            + $"cancelled={CancelledBuilds} horizonBlocks={Horizon?.BlockCount ?? 0}";
    }

    /// <summary>
    /// The same report plus what the nearest unfinished tile is, so a stalled export says which
    /// tile it is waiting for instead of only that it is waiting.
    /// </summary>
    public string SettleReport(Vector3 eye)
    {
        if (_origin == null) return SettleReport();

        var centre = _origin.TileAt(eye);
        int nearest = int.MaxValue;
        TileId worst = centre;
        foreach (var (id, state) in _chunks)
        {
            if (state.PendingStride < 0) continue;
            int d = LodPolicy.Distance(id, centre);
            if (d < nearest) { nearest = d; worst = id; }
        }

        return nearest == int.MaxValue
            ? $"{SettleReport()} nearestPending=none"
            : $"{SettleReport()} nearestPending={worst}@ring{nearest}";
    }

    /// <summary>
    /// The land-cover class under a point, for tiles loaded at a fine stride (the ones around a
    /// player — far tiles drop their cover once meshed). False when that is not known.
    /// </summary>
    private bool CoverAt(Vector3 worldPos, out CoverClass cover)
    {
        cover = CoverClass.Open;
        if (_origin == null) return false;
        var (e, n) = _origin.ToLv95(worldPos);
        var id = TileId.FromLv95(e, n);
        if (!_chunks.TryGetValue(id, out var state) || state.Cover is not { } raster) return false;
        var (x, z) = id.Local(e, n);
        int col = (int)Math.Round(x), row = (int)Math.Round(z);
        if ((uint)col >= ChunkFormat.GridSize || (uint)row >= ChunkFormat.GridSize) return false;
        int i = row * ChunkFormat.GridSize + col;
        if (i >= raster.Length) return false;
        cover = (CoverClass)raster[i];
        return true;
    }

    /// <summary>
    /// The still water level at a point (#299): the altitude of the water surface at rest, without
    /// waves (<see cref="World.WaterField.TryLevelAt"/> adds them). False where there is no water, or
    /// the tile's water is not loaded (far tiles drop it with their cover; a server has it only from
    /// a source layer, never the legacy one, which needs the cover). On a legacy tile (#298 not
    /// there yet) the level is the terrain + 0.12 m, so the water there is 0.12 m deep.
    /// </summary>
    /// <para>
    /// With the wave scale there, 0..1 (fetch x depth), the factor the water mesh bakes into its
    /// vertices: what <see cref="World.WaterField"/> multiplies the waves by.
    /// </para>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private bool WaterAt(Vector3 worldPos, out float stillLevel, out float waveScale)
    {
        stillLevel = 0f;
        waveScale = 0f;
        if (_origin == null) return false;
        var (e, n) = _origin.ToLv95(worldPos);
        var id = TileId.FromLv95(e, n);
        var (x, z) = id.Local(e, n);
        return _chunks.TryGetValue(id, out var state) && state.Water is { } water
            && water.TrySample(x, z, out stillLevel, out waveScale);
    }

    /// <summary>
    /// Where something put down here rests (#299): the ground, or the still water surface where
    /// there is water over it. <see cref="IWorldGround.TryGetHeight"/> is the terrain, which under a lake is now
    /// its bed: spawns, respawns, drops, birds and the void rescue want this one.
    /// </summary>
    private bool SurfaceAt(Vector3 worldPos, out float height)
    {
        if (!HeightAt(worldPos, out height)) return false;
        if (WaterAt(worldPos, out float still, out _) && still > height) height = still;
        return true;
    }

    /// <summary>
    /// The height grid a tile is drawn from now (full or decimated, roads blended), null when not
    /// loaded. Main thread; the grid itself is never changed after it is published (a rebuild swaps
    /// in a new one), so a worker may sample it (farm crops draped on the ground, #494).
    /// </summary>
    public ChunkGrid? GridAt(TileId id) => _chunks.TryGetValue(id, out var state) ? state.Grid : null;

    /// <summary>
    /// <see cref="IWorldGround.TryGetHeight"/>'s own path, for the streamer itself and the interface's
    /// benchmark (<c>--worldgroundcheck</c>'s direct leg); gameplay asks <see cref="Ground"/>.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal bool HeightAt(Vector3 worldPos, out float height)
    {
        height = 0f;
        if (_origin == null) return false;
        var (e, n) = _origin.ToLv95(worldPos);
        if (!_chunks.TryGetValue(TileId.FromLv95(e, n), out var state) || state.Grid == null)
            return false;
        // SampleMeshHeight, not SampleHeight: every runtime caller of this - the avatar, the GPX
        // ribbon, the cinema camera's ground and CanSee checks - wants the height of the surface
        // actually on screen, and that surface is flat-shaded triangles, not a bilinear blend of
        // all four quad corners. The two agree to within centimetres at full resolution and
        // diverge by metres on the coarse LOD rings most of a streamed world renders at, which is
        // what put a GPX route's ribbon visibly under the ground the player could see.
        height = (float)state.Grid.SampleMeshHeight(e, n);
        return true;
    }

    /// <summary>
    /// Whether a body at <paramref name="worldPos"/> has collision under it within
    /// <paramref name="depth"/> metres (excluding <paramref name="self"/>): the road blend cuts
    /// ramps and streets metres under the raw terrain the safety nets compare against (#119), and a
    /// body standing on that is not under the world.
    /// </summary>
    /// <summary>The ray <see cref="IWorldGround.FloorBelow"/> casts, any world's (the earth ground's too, #1510).</summary>
    internal static bool RayFloorBelow(Node3D body, Vector3 worldPos, Rid self, float depth) => FloorBelow(body, worldPos, self, depth);

    private static bool FloorBelow(Node3D body, Vector3 worldPos, Rid self, float depth)
    {
        var q = PhysicsRayQueryParameters3D.Create(worldPos + Vector3.Up * 0.5f, worldPos - Vector3.Up * depth);
        q.Exclude = new Godot.Collections.Array<Rid> { self };
        // a body's own space: on the server a body in a region of its own is not in the viewport's (#1456)
        var space = body is Player.FootPlayer player ? player.Space : body.GetWorld3D().DirectSpaceState;
        return space.IntersectRay(q).Count > 0;
    }

    /// <summary>
    /// Whether a world position lies inside a tunnel bore of a tile whose collision is built (#119):
    /// there a body is legitimately under the terrain surface, and no safety net may lift it out.
    /// </summary>
    private bool InTunnelAt(Vector3 worldPos)
    {
        if (_origin == null) return false;
        var (e, n) = _origin.ToLv95(worldPos);
        var id = TileId.FromLv95(e, n);
        var (x, z) = id.Local(e, n);
        return _chunks.TryGetValue(id, out var state) && state.Bores is { Count: > 0 } bores
            && RoadTunnels.Inside(bores, x, worldPos.Y, z);
    }

    /// <summary>
    /// Whether a world position is down in a building site's pit (#619): under the ground the height
    /// queries answer, over the pit's floor. A body there is not under the ground.
    /// </summary>
    private bool InPitAt(Vector3 worldPos)
    {
        if (_origin == null) return false;
        var (e, n) = _origin.ToLv95(worldPos);
        var id = TileId.FromLv95(e, n);
        if (!_chunks.TryGetValue(id, out var state) || state.Pits is not { Count: > 0 } pits) return false;
        var (x, z) = id.Local(e, n);
        var at = new Vector2((float)x, (float)z);
        foreach (var pit in pits)
            if (pit.Rect.Contains(at, 0.5f) && worldPos.Y > pit.Floor - 1.5f) return true;
        return false;
    }

    /// <summary>
    /// Whether the tile under a world position has its collision shape committed. A body
    /// placed before that falls through the ground it can see.
    /// </summary>
    private bool CollisionAt(Vector3 worldPos)
    {
        if (_origin == null) return false;
        var (e, n) = _origin.ToLv95(worldPos);
        var id = TileId.FromLv95(e, n);
        if (!_chunks.TryGetValue(id, out var state)) return false;
        // the cell under the point, not the whole tile: cells land one per frame, nearest first,
        // so a body waits only for its own; and a bridge is ground too
        var (x, z) = id.Local(e, n);
        int cell = ChunkNode.CollisionCell((int)x, (int)z);
        return (state.HeightCellsDone & (1 << cell)) != 0
            && ((state.RoadCellsQueued & (1 << cell)) == 0 || (state.RoadCellsDone & (1 << cell)) != 0);
    }

    /// <summary>
    /// Whether the tile under a world position has every cell of its buildings' collision
    /// committed: until then a spot can look free and be inside a house (#517, the on-foot start).
    /// </summary>
    private bool BuildingCollisionAt(Vector3 worldPos)
    {
        if (_origin == null) return false;
        var (e, n) = _origin.ToLv95(worldPos);
        return _chunks.TryGetValue(TileId.FromLv95(e, n), out var state)
            && state.HasBuildingCollision && state.BuildingCellsQueued == 0;
    }

    private long _allocatedAtLastCollect;
    // #2334: --gcevery <MB> to measure other steps; 0 turns it off
    private static readonly long CollectEveryBytes = (long)(UnitSport.Core.CmdArgs.Int("--gcevery") ?? 1024) << 20;

    /// <summary>
    /// Every tile build throws away multi-MB arrays, which live on the large-object heap and are
    /// only reclaimed by a gen-2 collection - and the GC, seeing no pressure, deferred that for a
    /// whole 40 s flight while the dead arrays piled up from 1 to 4.4 GB (8.3 GB process peak at
    /// 300 m/s, and an out-of-memory crash in the native allocator on a smaller machine budget).
    /// A background gen-2 per GB allocated keeps the heap near its live size; it runs concurrently
    /// with the game, so the main-thread pause is the short marking phases only.
    /// </summary>
    private void CollectBuildGarbage()
    {
        long allocated = GC.GetTotalAllocatedBytes();
        if (CollectEveryBytes <= 0 || allocated - _allocatedAtLastCollect < CollectEveryBytes) return;
        _allocatedAtLastCollect = allocated;
        GC.Collect(2, GCCollectionMode.Forced, blocking: false);
    }

    public override void _Process(double delta)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        ProcessTerrain(delta);
        // the server's share of a frame (#837: collision round the bots); a client is timed by its own tools
        if (!BuildMeshes) Net.ServerStats.Ran("terrain", t0);
    }

    private void ProcessTerrain(double delta)
    {
        if (_source == null || _origin == null) return;
        CollectBuildGarbage();

        while (_failedBuilds.TryDequeue(out var failedId))
            if (_chunks.TryGetValue(failedId, out var failed))
            {
                failed.PendingStride = -1;
                failed.PendingCollision = false;
                failed.PendingRoads = false;
                failed.PendingBuildings = false;
            }

        int committed = CommitReadyResults();

        // Re-evaluate the moment a build slot frees, not on the next tick. Builds routinely
        // finish in well under the evaluation interval, so waiting for it left the worker slots
        // idle and capped the whole loader at MaxConcurrentBuilds per interval — 24 tiles a
        // second however fast the disk actually is.
        _sinceEval += delta;
        if (!_freezeRings && (_sinceEval >= EvalInterval || committed > 0))
        {
            _sinceEval = 0;
            EvaluateRings();
        }
    }

    /// <summary>
    /// Set by <see cref="ReleaseWorkers"/>: the world is being left in place and the engine lives
    /// on, so <see cref="_ExitTree"/> does not wait for the workers.
    /// </summary>
    private bool _workersReleased;

    /// <summary>
    /// Leaving a world in place (<c>GameShell.Teardown</c>, #807): cancels every build and lets the
    /// workers wind down on their own instead of holding the main thread for them in
    /// <see cref="_ExitTree"/>. Safe because a worker only touches its own C# state (the
    /// <c>_ready</c>/<c>_failedBuilds</c> queues of this manager, which nobody reads any more) and
    /// Godot resources it made itself, never a node; the engine stays up, so an ArrayMesh made after
    /// the cancel is just garbage. A next world has its own manager, queues and generations: no
    /// result of this one can reach it.
    /// </summary>
    public void ReleaseWorkers()
    {
        _workersReleased = true;
        foreach (var state in _chunks.Values) state.CancelPending();
    }

    /// <summary>
    /// Cancels every build, and on quit waits, briefly, for the workers to let go.
    ///
    /// <para>
    /// A worker makes Godot objects as it goes (the ArrayMeshes and MultiMeshes it hands to the
    /// main thread), and one that does so after the engine has begun tearing down is an access
    /// violation in <c>ArrayMesh..ctor</c>, not an exception — the process dies on quit. It took
    /// something always building at the moment of quitting to show it, which the generated
    /// fallback world is. Each worker checks its token right before it touches Godot, so after
    /// the cancel it either stops at that check or is already inside the call, and this wait
    /// lets that finish while the engine is still alive.
    /// </para>
    /// <para>
    /// Leaving to the menu is not quitting (<see cref="ReleaseWorkers"/>): that wait held the main
    /// thread up to 3 s, the freeze on "Leave to main menu" (#807).
    /// </para>
    /// </summary>
    public override void _ExitTree()
    {
        foreach (var state in _chunks.Values) state.CancelPending();
        int inFlight = Volatile.Read(ref _buildsInFlight);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        if (!_workersReleased)
            // the gate open meanwhile: a worker waiting for it would hold the drain up (#2274)
            Core.RenderGate.WhileOpen(() =>
            {
                while (Volatile.Read(ref _buildsInFlight) > 0 && clock.ElapsedMilliseconds < 3000)
                    Thread.Sleep(5);
            });
        // finished results nobody will commit: their meshes go now rather than with the GC
        while (_ready.TryDequeue(out var r)) Release(r);
        GD.Print($"[terrain] exit: {inFlight} builds in flight, waited {clock.ElapsedMilliseconds} ms");
    }

    /// <summary>Returns how many results were committed, so the caller knows a slot freed.</summary>
    private int CommitReadyResults()
    {
        int committed = 0;
        int meshCommits = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();

        // Peek before dequeuing, and stop only on the budget this particular result actually
        // needs. The previous form required *both* budgets to be positive, so the single
        // allowed collision commit ended the whole loop for that frame — leaving the mesh
        // budget untouched and everything behind it waiting, which throttled the queue to
        // roughly one tile per frame exactly when tiles were arriving fastest.
        // Meshes are budgeted by time, at least one a frame. Collision is not committed here at
        // all, only queued: see CommitCollisionPieces.
        while (_ready.TryPeek(out var next))
        {
            // every result counts against the time budget - a tail with buildings and 60k
            // trees is as expensive as a surface, and letting those through unbudgeted
            // stacked five of them into one 120 ms frame
            bool overBudget = !OfflineMode && meshCommits > 0
                && clock.Elapsed.TotalMilliseconds >= CommitBudgetMs * CommitBudgetScale;
            if (overBudget) break;
            if (!_ready.TryDequeue(out var result)) break;

            if (!_chunks.TryGetValue(result.Id, out var state)
                || result.Generation != state.Generation)
            {
                // unloaded while building, or a cancelled build's stale output. Free its
                // resources now: their memory is native, invisible to the GC, and would
                // otherwise sit there until a finalizer got round to it.
                Release(result);
                continue;
            }

            committed++;
            double t0 = clock.Elapsed.TotalMilliseconds;
            state.Grid = result.Grid;
            state.Holes = result.Holes;
            state.HolesLoaded = true;
            // The cover raster is 1001^2 bytes whatever the stride, so keeping it on every tile
            // cost 1 MB per tile - ~1 GB at 15 rings, 6.5 GB at 40 - for tiles drawn one vertex
            // in ten or fifty. Only tiles rendered finer than the coarse stride keep it; a far
            // tile that comes back closer gets it from CachingChunkSource or disk (~2 KB deflated).
            bool keepCover = result.Stride > 0 && result.Stride < ChunkFormat.CoarseStride;
            state.Cover = keepCover ? result.Cover : null;
            state.CoverLoaded = keepCover;
            // a server keeps every tile's water (it holds only the tiles round players); a client the fine ones
            state.Water = keepCover || !BuildMeshes ? result.WaterLayer : null;

            // An interim result is the terrain half of a build whose roads and buildings are
            // still being assembled on the worker. The tile must stay marked pending, or the
            // ring evaluator would start a second build for it while the first is mid-flight.
            if (!result.Interim) { state.PendingStride = -1; state.Cts = null; }
            RecordLatency(state, result);

            meshCommits++;
            if (result.Mesh != null)
            {
                EnsureNode(result.Id, state).SetMesh(result.Mesh, (float)(Math.Max(result.Stride, 1) * ChunkFormat.SpacingM));
                GroundVersion++;
                Horizon?.SetCovered(result.Id, true);
            }
            // collision is only queued here; a newer piece replaces a queued older one
            if (result.CollisionMap != null)
            {
                state.QueuedHeight = result.CollisionMap;
                state.HeightCellsQueued = ChunkNode.AllCollisionCells;
                state.PendingCollision = false;
            }
            if (result.BuildingFaces != null)
            {
                // every cell, empty ones too: an empty one clears what a rebuild replaces
                state.QueuedBuildingCells = result.BuildingFaces;
                state.BuildingCellsQueued = ChunkNode.AllCollisionCells;
                state.HasBuildingCollision = true;
            }
            if (result.RoadCollisionFaces != null)
            {
                state.QueuedRoadCells = result.RoadCollisionFaces;
                state.RoadCellsQueued = ChunkNode.AllCollisionCells;
            }
            if (result.Bores != null) state.Bores = result.Bores;
            if (result.Pits != null) state.Pits = result.Pits;
            if (state.CollisionQueued)
            {
                EnsureNode(result.Id, state);
                _collisionQueue.Add(result.Id);
            }
            if (result.RoadsRequested)
            {
                if (result.Roads != null)
                {
                    var node = EnsureNode(result.Id, state);
                    node.SetRoads(result.Roads);
                    node.SetRoadCells(result.RoadCells, result.RoadPaintCells, Lod.RoadPaintToM);
                    node.SetSignalLamps(result.Lamps);
                    node.SetSignNames(result.SignNames);
                    node.SetStops(result.StopSpots, result.Id);
                }
                // tiles with no road data still count as done, so we stop re-requesting
                state.HasRoads = true;
                state.PendingRoads = false;
            }
            if (result.BuildingsRequested)
            {
                if (result.BuildingCells != null)
                    EnsureNode(result.Id, state).SetBuildingCells(result.BuildingCells, result.OccluderVertices, result.OccluderIndices, result.BuildingProxies, Lod.BuildingBoxFromM);
                else if (result.Buildings != null)
                    EnsureNode(result.Id, state).SetBuildings(result.Buildings);
                // the building sites' shells (#608), or none: a rebuild without them clears them
                if (result.Sites != null || state.HasBuildings)
                    EnsureNode(result.Id, state).SetSites(result.Sites, result.Cranes, PierMaterial);
                // the street lights (#2252) ride with the building cells, or are cleared with them
                if (result.StreetLightCells != null || state.HasBuildings)
                    EnsureNode(result.Id, state).SetStreetLights(result.StreetLightCells, Lod.StreetLightsToM);
                // the sidewalk clutter (#2297), likewise
                if (result.ClutterCells != null || state.HasBuildings)
                    EnsureNode(result.Id, state).SetStreetClutter(result.ClutterCells, Lod.StreetClutterToM);
                // and what the street's stationary people read (#2318), before the furnished event that places them
                if (result.StreetLife != null || state.HasBuildings)
                    EnsureNode(result.Id, state).StreetLife = result.StreetLife;
                // the village dressing (#2267), or none, likewise
                if (result.Village != null || state.HasBuildings)
                    EnsureNode(result.Id, state).SetVillage(result.Village);
                // the vineyards' walls and rows (#2530), or none, likewise
                if (result.VineyardWalls != null || result.VineRows != null || state.HasBuildings)
                    EnsureNode(result.Id, state).SetVineyard(result.VineyardWalls, result.VineyardStones, result.VineRows, PierMaterial);
                // what was asked for, not what came back: a tile with no buildings at all (the lake)
                // has no cells to show, and recording that as "not cells" rebuilt it forever
                state.BuildingCells = state.PendingCells;
                if (result.Doors != null)
                    Interiors.DoorIndex.SetTile(result.Id, _origin!.TileTransform(result.Id).Origin, result.Doors);
                _tileFurnished?.Invoke(GroundTile.Flat(result.Id), EnsureNode(result.Id, state), result.Doors ?? []);
                if (result.Trees != null)
                {
                    var node = EnsureNode(result.Id, state);
                    node.SetTrees(result.Trees);
                    int dist = int.MaxValue;
                    foreach (var anchor in _anchors)
                        dist = Math.Min(dist, LodPolicy.Distance(result.Id, _origin!.TileAt(anchor.GlobalPosition)));
                    node.SetTreeDensity(Lod.TreeDensity(dist));
                }
                state.HasBuildings = true;
                state.PendingBuildings = false;
            }
            // near tiles' water comes with their buildings, far tiles' (flat, #299) on its own
            if (result.Water != null)
                EnsureNode(result.Id, state).SetWater(result.Water);
            // not from an interim whose surface was held back for the tail: the old stride is
            // still what is drawn, and a cancelled tail must leave the tile wanting the new one
            if (!result.Interim || result.Mesh != null || result.Stride == 0)
                state.ActiveStride = result.Stride;
            // a single commit past a frame is worth knowing about: it is what a hitch IS
            double took = clock.Elapsed.TotalMilliseconds - t0;
            CommitLogged?.Invoke(result.Id, result.Stride, result.Interim ? "ground" : "tail", took);
            if (took > 33)
                GD.Print($"[commit] {result.Id} stride {result.Stride} {(result.Interim ? "interim" : "tail")} took {took:F0} ms");
        }

        committed += CommitCollisionPieces(clock);
        _lastCommitMs = clock.Elapsed.TotalMilliseconds;
        _lastCommits = committed;
        return committed;
    }

    /// <summary>Tiles with collision pieces waiting; see <see cref="CommitCollisionPieces"/>.</summary>
    private readonly HashSet<TileId> _collisionQueue = new();
    private readonly List<Vector3> _anchorScratch = new();
    private readonly List<TileId> _staleScratch = new();

    // piece ids: 0-15 height cells, 16-31 road cells, 32-47 building cells
    private const int PieceRoads = ChunkNode.CollisionCellCount, PieceBuildings = 2 * ChunkNode.CollisionCellCount;
    private static readonly string[] PieceKinds = ["coll-height", "coll-road", "coll-bldg"];

    /// <summary>
    /// Commits queued collision one piece per frame (more while the frame's commit budget
    /// lasts), the piece nearest a collision anchor first. A tile's collision used to land in
    /// one frame: a 1001² HeightMapShape3D (~80 ms), the buildings' BVH (up to 80 ms) and the
    /// bridges together. Now the height field is 16 cells of 251², the bridges and buildings
    /// are a piece each, and the cell a body stands in goes first, then its bridge, so
    /// <see cref="IWorldGround.HasCollisionAt"/> turns true as early as it can.
    /// </summary>
    private int CommitCollisionPieces(System.Diagnostics.Stopwatch clock)
    {
        if (_collisionQueue.Count == 0) return 0;
        _anchorScratch.Clear();
        foreach (var anchor in _collisionAnchors)
            if (GodotObject.IsInstanceValid(anchor)) _anchorScratch.Add(anchor.GlobalPosition);

        int done = 0;
        while (done == 0 || OfflineMode || clock.Elapsed.TotalMilliseconds < CommitBudgetMs * CommitBudgetScale)
        {
            TileId bestId = default;
            ChunkState? best = null;
            int bestPiece = -1;
            float bestKey = float.MaxValue;
            _staleScratch.Clear();
            foreach (var id in _collisionQueue)
            {
                if (!_chunks.TryGetValue(id, out var s) || s.Node == null || !s.CollisionQueued)
                {
                    _staleScratch.Add(id);
                    continue;
                }
                var corner = s.Node.GlobalPosition;
                // the kind breaks a tie in distance: the ground under a body, then the road
                // collision on it (bridge decks), then the buildings
                for (int cell = 0; cell < ChunkNode.CollisionCellCount; cell++)
                {
                    var rect = ChunkNode.CollisionCellRect(cell);
                    if ((s.HeightCellsQueued & (1 << cell)) != 0) Consider(s, id, cell, rect, corner, 0f);
                    if ((s.RoadCellsQueued & (1 << cell)) != 0) Consider(s, id, PieceRoads + cell, rect, corner, 0.5f);
                    if ((s.BuildingCellsQueued & (1 << cell)) != 0) Consider(s, id, PieceBuildings + cell, rect, corner, 1f);
                }
            }
            foreach (var id in _staleScratch) _collisionQueue.Remove(id);
            if (best == null) break;

            double t0 = clock.Elapsed.TotalMilliseconds;
            var node = best.Node!;
            int kind;
            if (bestPiece >= PieceRoads && bestPiece < PieceBuildings)
            {
                int cell = bestPiece - PieceRoads;
                node.SetRoadCell(best.QueuedRoadCells![cell], cell);
                best.RoadCellsQueued &= ~(1 << cell);
                best.RoadCellsDone |= 1 << cell;
                if (best.RoadCellsQueued == 0) best.QueuedRoadCells = null;
                kind = 1;
            }
            else if (bestPiece >= PieceBuildings)
            {
                int cell = bestPiece - PieceBuildings;
                node.SetBuildingCell(best.QueuedBuildingCells![cell], cell);
                best.BuildingCellsQueued &= ~(1 << cell);
                if (best.BuildingCellsQueued == 0) best.QueuedBuildingCells = null;
                kind = 2;
            }
            else
            {
                node.SetCollisionCell(best.QueuedHeight!, bestPiece);
                best.HeightCellsQueued &= ~(1 << bestPiece);
                best.HeightCellsDone |= 1 << bestPiece;
                if (best.HeightCellsQueued == 0) best.QueuedHeight = null;
                if (best.HeightCellsDone == ChunkNode.AllCollisionCells) best.HasCollision = true;
                kind = 0;
            }
            done++;
            double took = clock.Elapsed.TotalMilliseconds - t0;
            CommitLogged?.Invoke(bestId, best.ActiveStride, PieceKinds[kind], took);
            if (took > 33)
                GD.Print($"[commit] {bestId} {PieceKinds[kind]} {bestPiece} took {took:F0} ms");

            void Consider(ChunkState s, TileId id, int piece, Rect2 rect, Vector3 corner, float tie)
            {
                // tile-local metres from the NW corner (EnsureNode's position): x east, z south
                float dist = 0f;
                if (_anchorScratch.Count > 0)
                {
                    dist = float.MaxValue;
                    foreach (var a in _anchorScratch)
                    {
                        float x = a.X - corner.X, z = a.Z - corner.Z;
                        float dx = Math.Max(Math.Max(rect.Position.X - x, x - rect.End.X), 0f);
                        float dz = Math.Max(Math.Max(rect.Position.Y - z, z - rect.End.Y), 0f);
                        dist = Math.Min(dist, MathF.Sqrt(dx * dx + dz * dz));
                    }
                }
                float key = dist + tie;
                if (key >= bestKey) return;
                (bestKey, best, bestId, bestPiece) = (key, s, id, piece);
            }
        }
        return done;
    }

    private ChunkNode EnsureNode(TileId id, ChunkState state)
    {
        if (state.Node == null)
        {
            state.Node = new ChunkNode
            {
                Name = $"Chunk_{id}",
                // its NW corner, turned with the world in a Space frame (#1480): a tile streamed after a turning
                // shift lies as the ones the shift turned (the plain corner in a ground frame, to the bit)
                Transform = _origin!.TileTransform(id),
            };
            ApplyDebugHidden(id, state.Node);
            AddChild(state.Node);
        }
        return state.Node;
    }

    private readonly record struct Want(int Stride, bool Collision, bool Roads, bool Buildings, int Dist);

    /// <summary>
    /// The ring evaluation's expensive half - the square scan and the unload pass - is only
    /// redone when something it depends on has changed: an anchor's tile, the ring table, the
    /// set of known tiles. The sort is redone on those too, and on its own when the view turns
    /// to another sector or the camera crosses into another tile; that is one key per tile and
    /// an array sort. Between those it walks the cached order, which at 40 rings is 6,561
    /// dictionary lookups rather than a 6,561-entry scan and sort every 0.1 s and again after
    /// every commit - measured as a 51 ms frame at the largest render distance.
    /// </summary>
    private KeyValuePair<TileId, Want>[] _wanted = [];
    private KeyValuePair<TileId, Want>[] _ordered = [];
    private double[] _orderKeys = [];
    /// <summary>
    /// What the desired set was computed from: each anchor's tile and whether it wants collision,
    /// the LOD policy, the world version and <see cref="BuildMeshes"/>. Compared field by field at
    /// 10 Hz, with nothing allocated (it was a string built every evaluation, #221).
    /// </summary>
    private readonly List<(TileId Tile, bool Collision, long Reach)> _desiredKey = new(), _keyNow = new();
    private (LodPolicy? Lod, long Version, bool Meshes, int Zoom, ZoomView ZoomView) _desiredKeyRest;

    private bool RingKeyChanged()
    {
        _keyNow.Clear();
        foreach (var anchor in _anchors)
            _keyNow.Add((_origin!.TileAt(anchor.GlobalPosition), _collisionAnchors.Contains(anchor), ReachKey(anchor)));
        // zoomed, the detail depends on where the camera points too (ZoomedDist): its tile and heading
        // (not from inside a building: it stands far under the world, and a zoom in a room rebuilt the landscape's tiles, #2342)
        int zoom = BuildMeshes && !Interiors.InteriorManager.InInteriorSpace(ViewPosition) ? Styles.LodScale.StepIndex : 0;
        (LodPolicy? Lod, long Version, bool Meshes, int Zoom, ZoomView ZoomView) rest
            = (Lod, _worldVersion, BuildMeshes, zoom, zoom > 0 ? CurrentZoomView() : default);
        if (rest == _desiredKeyRest   // the policy by reference: a new one is a new key
            && System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_keyNow).SequenceEqual(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_desiredKey)))
            return false;
        _desiredKeyRest = rest;
        _desiredKey.Clear();
        _desiredKey.AddRange(_keyNow);
        return true;
    }
    private ViewCone? _orderedView;

    /// <summary>
    /// The view as the sort sees it: the camera's tile, its heading rounded to one of
    /// <see cref="ViewSectors"/>, and its half field of view rounded to 5°. Coarse on purpose -
    /// it only changes, and the queue is only re-sorted, when one of those does.
    /// <c>Sector</c> is -1 for no preference.
    /// </summary>
    private readonly record struct ViewCone(TileId Tile, int Sector, int HalfFovDeg);

    private const int ViewSectors = 16;

    /// <summary>Half a tile's diagonal, in tiles: how far from its centre a tile still reaches.</summary>
    private const double TileHalfDiagonal = 0.7071;

    private ViewCone CurrentView()
    {
        // LV95 east and north; world -Z is north
        double e = ViewDirection.X, n = -ViewDirection.Z;
        // Nearly straight down (or up) there is no "in front": every heading is as visible as the next.
        if (e * e + n * n < 0.04)
        {
            var primary = _anchors.Count > 0 ? _origin!.TileAt(_anchors[0].GlobalPosition) : default;
            return new ViewCone(primary, -1, 0);
        }
        double step = 2 * Math.PI / ViewSectors;
        int sector = ((int)Math.Round(Math.Atan2(n, e) / step) % ViewSectors + ViewSectors) % ViewSectors;
        return new ViewCone(_origin!.TileAt(ViewPosition), sector, (int)Math.Round(ViewHalfFovDeg / 5) * 5);
    }

    private void EvaluateRings()
    {
        if (FillFollowsAnchors) ReachFill();
        if (RingKeyChanged())
        {
            _orderedView = null;
            RecomputeDesired();
        }

        var view = CurrentView();
        if (_orderedView != view)
        {
            _orderedView = view;
            SortByView(view);
        }

        bool street = OcclusionCells && StreetLevel();
        foreach (var (id, want) in _ordered)
        {
            if (!_chunks.TryGetValue(id, out var state))
            {
                _chunks[id] = state = new ChunkState();
                _tileEntered?.Invoke(GroundTile.Flat(id));
            }

            bool needMesh = BuildMeshes && state.ActiveStride != want.Stride;
            bool needCollision = want.Collision && !state.PendingCollision && !state.CollisionQueued
                && (!state.HasCollision || !state.HasBuildingCollision);
            bool needRoads = want.Roads && !state.HasRoads && !state.PendingRoads;
            // A tile round the camera draws its buildings in cells with occluders, one farther out
            // as one mesh (#553), and only near the ground: from the air a building hides next to
            // nothing, and flying across a city rebuilt three tiles a crossing for no gain. Rebuilt
            // (buildings only) when it crosses, with a ring of slack so it does not flap.
            // Since #1216 at every height, out to the tiles a building turns into its box in (LodPolicy.CellRings):
            // each cell picks its own mesh or its boxes by its distance from the eye (BuildingBoxFromM), whatever
            // tile it is in. A tile beyond is one mesh of boxes: cells there were thousands of draws on a desktop.
            int cellRings = Lod.CellRings;
            bool wantCells = OcclusionCells && want.Buildings && want.Dist <= cellRings;
            bool cellSwitch = state.HasBuildings && state.BuildingCells != wantCells
                && (wantCells || want.Dist > cellRings + 1);
            bool needBuildings = want.Buildings && !state.PendingBuildings && (!state.HasBuildings || cellSwitch);
            bool needGrid = state.Grid == null;

            // A fine build for a tile that is now far away is work the player has left behind:
            // a stride-1 tile with roads and buildings takes a second, and its result would be
            // replaced by a 441-vertex one on the next pass anyway. Drop it and start coarse.
            if (state.PendingStride > 0 && state.PendingStride < want.Stride
                && want.Dist > Lod.RoadMaxDist)
            {
                state.CancelPending();
                Interlocked.Increment(ref _cancelledBuilds);
            }

            if ((needMesh || needCollision || needRoads || needBuildings || needGrid)
                && state.PendingStride == -1)
            {
                // Cap how many tiles are being built at once. Every tile's load is a chain —
                // chunk, then holes, then cover, then roads — and when that data is streaming,
                // starting all 361 of them means every chain's first request goes out before
                // any chain's second one. The result is a client that downloads 361 height
                // grids and renders none of them, because not one tile has its cover yet.
                // Letting a few tiles finish completely is what puts ground under your feet.
                if (Interlocked.CompareExchange(ref _buildsInFlight, 0, 0) >= MaxConcurrentBuilds)
                    break;
                // skip, not break: coarse tiles further down the order still fit
                bool fine = want.Stride > 0 && want.Stride < ChunkFormat.CoarseStride;
                if (fine && !OfflineMode && Volatile.Read(ref _fineBuildsInFlight) >= MaxFineBuilds)
                    continue;

                Interlocked.Increment(ref _buildsInFlight);
                // Ground rebuilt under roads that are already drawn still needs the road tile:
                // collision blends its floor toward them, and a near-field mesh is lowered under
                // them. The usual ways to get here are flying over an area (roads, no collision)
                // and then dropping on foot, and flying away and back: the tile coarsens with its
                // roads kept (out to RoadMaxDist), and refined without the road tile its stride-1
                // ground came back unblended, burying the roads it had been lowered under.
                // Not only when the stride changes: every build redraws the surface, and the
                // switch to building cells when the camera comes down to the street (#553, a
                // buildings-only build) drew the bare ground over every road and car park round
                // it (#603).
                bool nearMesh = BuildMeshes && want.Stride > 0 && want.Stride <= TerrainMeshBuilder.MaxHoleStride;
                StartBuild(id, state, want.Stride, needCollision, needRoads, needBuildings,
                    // a server builds no roads to draw, but a bot's collision needs the road tile: decks,
                    // kerbs, walls and tunnel bores are cut from it (#837)
                    roadsForBlend: (needCollision || nearMesh) && (want.Roads || !BuildMeshes), fine: fine, cells: wantCells,
                    boxes: OcclusionCells && !wantCells,
                    buildingsOnly: needBuildings && cellSwitch);
            }
        }
    }

    /// <summary>
    /// What the zoomed detail is keyed on: the camera's tile and its heading in
    /// <see cref="ZoomHeadingDeg"/> steps (<see cref="int.MinValue"/>: looking straight down or up,
    /// every heading). Much finer than the load order's 16 sectors: a 200 mm view is 12° wide, and
    /// a sector's rounding alone would refine five times what is on screen.
    /// </summary>
    private readonly record struct ZoomView(TileId Tile, int Heading);

    private const double ZoomHeadingDeg = 2.5;

    private ZoomView CurrentZoomView()
    {
        double e = ViewDirection.X, n = -ViewDirection.Z;
        if (e * e + n * n < 0.04) return new ZoomView(_origin!.TileAt(ViewPosition), int.MinValue);
        return new ZoomView(_origin!.TileAt(ViewPosition), (int)Math.Round(Mathf.RadToDeg(Math.Atan2(n, e)) / ZoomHeadingDeg));
    }

    /// <summary>
    /// The ring a tile's detail is picked by while the camera zooms (#1433): inside the view cone a
    /// tile at ring d is as big on screen as one at d / zoom walking, so it gets that ring's
    /// stride, roads, buildings and trees (<see cref="Styles.ZoomRule.Ring"/>). Collision and
    /// unloading stay by the ring. The angle is taken from the camera (<paramref name="camE"/>,
    /// <paramref name="camN"/>, in km) to the tile's nearest edge, as the load order does.
    /// </summary>
    private static int ZoomedDist(TileId id, int dist, ZoomView view, double camE, double camN, float step, double coneHalfDeg)
    {
        if (dist <= 0) return dist;
        if (view.Heading != int.MinValue)
        {
            double heading = Mathf.DegToRad(view.Heading * ZoomHeadingDeg);
            double de = id.E + 0.5 - camE, dn = id.N + 0.5 - camN;
            double r = Math.Sqrt(de * de + dn * dn);
            if (r > TileHalfDiagonal)
            {
                double off = Mathf.RadToDeg(Math.Acos(Math.Clamp((de * Math.Cos(heading) + dn * Math.Sin(heading)) / r, -1, 1))
                    - Math.Asin(TileHalfDiagonal / r));
                // the heading is rounded to its step: half a step more
                if (off > coneHalfDeg + ZoomHeadingDeg / 2) return dist;
            }
        }
        return Styles.ZoomRule.Ring(dist, step);
    }

    private void RecomputeDesired()
    {
        // desired stride per tile = finest over all anchors (0 = grid-only when meshes are off)
        var desired = new Dictionary<TileId, Want>();
        var zoomView = _desiredKeyRest.ZoomView;
        float zoomStep = _desiredKeyRest.Zoom > 0 ? Styles.LodScale.Step : 1f;
        double coneHalf = Styles.LodScale.ConeHalfDeg;
        var (camE, camN) = _origin!.ToLv95(ViewPosition);
        camE /= ChunkFormat.TileSizeM;
        camN /= ChunkFormat.TileSizeM;
        foreach (var anchor in _anchors)
        {
            var center = _origin!.TileAt(anchor.GlobalPosition);
            int radius = Lod.MaxDist;
            bool byRadius = CollisionByRadius && _collisionAnchors.Contains(anchor);
            var reach = byRadius ? ReachOf(anchor) : default;
            // how high the anchor is above its ground, for the vertical LOD (LodPolicy.WithAltitude)
            float agl = VerticalLod && HeightAt(anchor.GlobalPosition, out float under) ? anchor.GlobalPosition.Y - under : 0f;
            // dz runs from south to north, the order the tiles were always visited in
            for (int dx = -radius; dx <= radius; dx++)
                for (int dz = radius; dz >= -radius; dz--)
                {
                    var id = center.Neighbour(dx, dz);
                    if (!IsAvailable(id)) continue;
                    int ring = center.RingDistance(id);
                    // the ring the detail is chosen by: further out the higher the anchor flies, never
                    // past the last ring (a tile under a high flight stays loaded at the coarsest stride)
                    int dist = VerticalLod ? Math.Min(LodPolicy.WithAltitude(ring, agl), Lod.MaxDist) : ring;
                    if (zoomStep > 1f) dist = ZoomedDist(id, dist, zoomView, camE, camN, zoomStep, coneHalf);
                    int stride = BuildMeshes ? Lod.StrideFor(dist) : 0;
                    if (stride < 0) continue;
                    // Only a body needs ground to stand on. The fly camera and a replay's ghosts
                    // are the fast movers, and a 1001^2 HeightMapShape3D costs ~80 ms to commit -
                    // building nine of them under a camera nothing collides with was the single
                    // biggest hitch in a flight.
                    bool collision = BuildCollision && _collisionAnchors.Contains(anchor)
                        && (byRadius
                            ? CollisionReach.Wants(id, reach.E, reach.N, reach.AheadE, reach.AheadN, reach.Airborne)
                            : ring <= Lod.CollisionMaxDist);   // the ground a body may land on: by the ring only
                    bool roads = BuildMeshes && dist <= Lod.RoadMaxDist;
                    bool buildings = BuildMeshes && dist <= Lod.BuildingMaxDist;
                    // strides are all 0 when meshes are off, otherwise all > 0: min = finest
                    if (desired.TryGetValue(id, out var cur))
                        desired[id] = new Want(Math.Min(cur.Stride, stride), cur.Collision || collision,
                            cur.Roads || roads, cur.Buildings || buildings, Math.Min(cur.Dist, dist));
                    else
                        desired[id] = new Want(stride, collision, roads, buildings, dist);
                }
        }

        _wanted = desired.ToArray();
        _desired.Clear();
        foreach (var (id, _) in _wanted) _desired.Add(id);
        // a tile's ring changed: so does how many of its trees are drawn
        foreach (var (id, want) in _wanted)
            if (_chunks.TryGetValue(id, out var loaded) && loaded.Node != null)
                loaded.Node.SetTreeDensity(Lod.TreeDensity(want.Dist));

        // A tile past the building or the road ring (and the slack) sheds them (#553). Both used to
        // stay until the tile itself unloaded, 16 rings out at render distance 15: every building
        // and street a flight had passed stayed drawn, and lowering the detail kept them all.
        foreach (var (id, want) in _wanted)
        {
            if (!_chunks.TryGetValue(id, out var shed) || shed.Node is not { } shedNode) continue;
            if (shed.HasBuildings && !shed.PendingBuildings && want.Dist > Lod.BuildingMaxDist + Lod.UnloadSlack)
            {
                shedNode.ClearBuildings();
                shed.HasBuildings = false;
                Interiors.DoorIndex.ClearTile(id);
                _tileUnfurnished?.Invoke(GroundTile.Flat(id), shedNode);
            }
            if (shed.HasRoads && !shed.PendingRoads && want.Dist > Lod.RoadMaxDist + Lod.UnloadSlack)
            {
                shedNode.ClearRoads();
                shed.HasRoads = false;
            }
        }

        // unload with hysteresis
        var toRemove = new List<TileId>();
        // A server-run bot's collision is freed once every bot has left the tile by the release
        // radius (#837): the tile goes back to its 5 KB coarse grid on the next evaluation, or every
        // tile a bot ever walked past would keep its 2 MB grid and its bodies.
        if (CollisionByRadius)
            foreach (var (id, want) in _wanted)
                if (!want.Collision && _chunks.TryGetValue(id, out var held)
                    && (held.HasCollision || held.PendingCollision || held.CollisionQueued) && !CollisionHeld(id))
                    toRemove.Add(id);
        foreach (var (id, state) in _chunks)
        {
            if (desired.ContainsKey(id)) continue;
            int minDist = int.MaxValue;
            foreach (var anchor in _anchors)
                minDist = Math.Min(minDist, LodPolicy.Distance(id, _origin!.TileAt(anchor.GlobalPosition)));
            if (minDist > Lod.MaxDist + Lod.UnloadSlack)
                toRemove.Add(id);
        }
        foreach (var id in toRemove) UnloadTile(id);
    }

    /// <summary>Whether some radius-mode anchor is still within the release radius of a tile.</summary>
    private bool CollisionHeld(TileId id)
    {
        foreach (var anchor in _collisionAnchors)
        {
            if (!GodotObject.IsInstanceValid(anchor)) continue;
            var r = ReachOf(anchor);
            if (CollisionReach.Wants(id, r.E, r.N, r.AheadE, r.AheadN, r.Airborne, holding: true)) return true;
        }
        return false;
    }

    /// <summary>
    /// Orders the wanted tiles: nearest ring first, and tiles off screen later.
    ///
    /// <para>
    /// With everything on local disk the order barely matters, but when the data is streaming it
    /// decides what the player sees: unordered, the tile underfoot queues behind up to 360
    /// others nine rings out, and you stand in a hole for a minute while the horizon fills in.
    /// The same goes for direction - what is in front of you is what you are waiting for, and
    /// the ground behind your back is already drawn by the horizon lattice. So a tile's ring
    /// distance is multiplied by a weight: 1 while any of it is inside the camera's view cone
    /// (horizontal field of view plus <see cref="ViewMarginDeg"/>), climbing to
    /// <see cref="ViewBehindWeight"/> over <see cref="ViewRampDeg"/> past its edge. The angle
    /// is taken from the camera, not the player, which a third-person or fly camera can be far
    /// from, and the innermost <see cref="ViewExemptRings"/> rings are never weighted.
    /// </para>
    /// </summary>
    private void SortByView(ViewCone view)
    {
        double step = 2 * Math.PI / ViewSectors;
        double dirE = Math.Cos(view.Sector * step), dirN = Math.Sin(view.Sector * step);
        double camE = view.Tile.E + 0.5, camN = view.Tile.N + 0.5;
        double edge = view.HalfFovDeg + ViewMarginDeg;

        if (_orderKeys.Length != _wanted.Length) _orderKeys = new double[_wanted.Length];
        var ordered = (KeyValuePair<TileId, Want>[])_wanted.Clone();
        for (int i = 0; i < ordered.Length; i++)
        {
            var (id, want) = ordered[i];
            double de = id.E + 0.5 - camE, dn = id.N + 0.5 - camN;
            double r = Math.Sqrt(de * de + dn * dn);
            double weight = 1;
            if (view.Sector >= 0 && want.Dist > ViewExemptRings && r > TileHalfDiagonal)
            {
                // the angle to the tile's nearest edge, not its centre: a tile half on screen is on screen
                double off = Mathf.RadToDeg(Math.Acos(Math.Clamp((de * dirE + dn * dirN) / r, -1, 1))
                    - Math.Asin(TileHalfDiagonal / r)) - edge;
                if (off > 0) weight = 1 + (ViewBehindWeight - 1) * Math.Min(1, off / ViewRampDeg);
            }
            // nearest first among equals, so a re-sort does not reshuffle them
            _orderKeys[i] = want.Dist * weight + r * 1e-3;
        }
        Array.Sort(_orderKeys, ordered);
        _ordered = ordered;
    }

    private void UnloadTile(TileId id)
    {
        var gone = _chunks[id];
        // free the worker slot now, not when the chain it is reading finishes
        if (gone.Cts != null)
        {
            gone.CancelPending();
            Interlocked.Increment(ref _cancelledBuilds);
        }
        gone.Node?.ReleaseResources();
        gone.Node?.QueueFree();
        _chunks.Remove(id);
        Horizon?.SetCovered(id, false);
        Interiors.DoorIndex.ClearTile(id);
        GroundVersion++;
        _tileUnloaded?.Invoke(GroundTile.Flat(id));
    }

    /// <summary>
    /// Charges the time since the last lap to one stage — in the session totals and in this
    /// build's own breakdown — and restarts the clock.
    /// </summary>
    private void Lap(int stage, long[] build, System.Diagnostics.Stopwatch clock)
    {
        long ms = clock.ElapsedMilliseconds;
        Interlocked.Add(ref _stageMs[stage], ms);
        build[stage] += ms;
        clock.Restart();
    }

    /// <summary>
    /// A tile's still water (#299): the source's water layer when it has one (fixture courses, #298's
    /// file), else the legacy layer derived from the cover raster, which needs the full grid. Null
    /// when the tile has no water, or when only a coarse grid and no source layer is at hand.
    /// </summary>
    public static async Task<WaterLayer?> LoadWaterLayerAsync(IChunkSource source, TileId id, ChunkGrid grid,
        byte[]? cover, CancellationToken ct)
    {
        if (await source.LoadWaterAsync(id, ct) is { } tile) return WaterLayer.Create(tile, grid);
        return cover != null && grid.Stride == 1 ? WaterLayer.FromCover(grid, cover) : null;
    }

    private static void Release(BuildResult r)
    {
        using var gate = Core.RenderGate.Hold();   // freed off the main thread too: the dummy renderer's store (#2274)
        r.Mesh?.Dispose();
        r.Roads?.Dispose();
        r.Buildings?.Dispose();
        r.Sites?.Dispose();
        if (r.Village != null)
            foreach (var cell in r.Village) cell?.Dispose();
        if (r.VineyardWalls != null)
            foreach (var cell in r.VineyardWalls) cell?.Dispose();
        if (r.VineyardStones != null)
            foreach (var cell in r.VineyardStones) cell?.Dispose();

        if (r.Cranes != null)
            foreach (var crane in r.Cranes) crane.Dispose();
        if (r.BuildingCells != null)
            foreach (var cell in r.BuildingCells) cell?.Dispose();
        if (r.StreetLightCells != null)
            foreach (var cell in r.StreetLightCells) cell?.Dispose();
        if (r.ClutterCells != null)
            foreach (var cell in r.ClutterCells) cell?.Dispose();
        r.Water?.Dispose();
        r.Trees?.Dispose();
    }

    private void StartBuild(TileId id, ChunkState state, int stride, bool wantCollision,
        bool wantRoads, bool wantBuildings, bool roadsForBlend = false, bool fine = false, bool cells = false,
        bool buildingsOnly = false, bool boxes = false)
    {
        // Very low's roads in the buildings' cells (#1112): what is behind the eye or a block is culled. Elsewhere one
        // mesh a tile (#1216): a road tile is not rebuilt as the player nears it, and cells everywhere cost a desktop
        // more draws than they saved. Read here, on the main thread, for the build.
        bool roadCells = GameSettings.Lean;
        if (fine) Interlocked.Increment(ref _fineBuildsInFlight);
        state.PendingStride = stride;
        state.BuildStartedTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        state.GroundRecorded = false;
        state.PendingCollision = wantCollision;
        state.PendingRoads = wantRoads;
        state.PendingBuildings = wantBuildings;
        if (wantBuildings) state.PendingCells = cells;
        var cts = state.Cts = new CancellationTokenSource();
        var ct = cts.Token;
        int generation = state.Generation;
        // What has to come off disk depends on what is built on top of the ground, not on how
        // finely the ground itself is drawn: collision, roads, watercourses and building
        // footings all sample the heightfield directly and would be laid onto a 20 m
        // approximation of it. Everything else — the horizon rings, which are 280 of the 361
        // tiles an anchor wants — renders one vertex in ten or twenty and can read the 5 KB
        // companion tile instead of the 490 KB original.
        // A server (no meshes) builds at stride 0 and only answers height queries: the coarse
        // companion does, real or generated. Reading full grids there cost 2 MB per tile held.
        bool needsFullGrid = wantCollision || wantRoads || wantBuildings
            || (BuildMeshes && stride < ChunkFormat.CoarseStride);

        var cachedGrid = state.Grid;
        if (cachedGrid != null && needsFullGrid && cachedGrid.Stride != 1) cachedGrid = null;
        // ...and the other way: a tile that has drifted out of the full-grid rings swaps its
        // 2 MB grid for the 5 KB companion, or every tile the player has ever walked past keeps
        // one. SampleMeshHeight on the coarse grid matches what is now drawn there anyway.
        if (cachedGrid != null && !needsFullGrid && cachedGrid.Stride == 1) cachedGrid = null;

        var cachedHoles = state.Holes;
        bool holesLoaded = state.HolesLoaded;
        var cachedPits = state.Pits;
        var cachedCover = state.Cover;
        bool coverLoaded = state.CoverLoaded;
        var cachedWater = state.Water;
        // a coarser mesh is on screen: the new one can wait for its road blend (see the interim publish)
        bool groundShown = state.ActiveStride > 0 && state.Node != null;
        // whether its water is drawn already (see the interim publish)
        bool waterShown = state.Node?.HasWater == true;
        var source = _source!;
        bool buildMesh = BuildMeshes && stride > 0;
        bool streaming = Streaming?.Invoke() == true;
        var terrainMaterial = _material;
        var roadMaterial = _roadMaterial;
        var buildingMaterial = _buildingMaterial;
        var waterMaterial = _waterMaterial;
        var treeMaterial = _treeMaterial;
        var pierMaterial = PierMaterial;
        // none drawn on a preset with no street-light range (Very low)
        var lightMaterials = Lod.StreetLightsToM > 0 ? StreetLightMaterials : null;
        // and no clutter on one with no clutter range (Very low, #2297)
        bool clutterDrawn = Lod.StreetClutterToM > 0;
        // the landings as of now (#377): their piers ride in the roads mesh and the road collision
        var landings = World.Landings.Current;
        var detail = Detail;

        // BelowNormal dedicated threads on a desktop (#1381); the pool for video export and phones
        bool onBuildThreads = !OfflineMode && !Platform.IsMobile;
        Func<Task> work = async () =>
        {
            if (onBuildThreads) BuildScheduler.Ambient.Value = BuildThreads.Value;
            try
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var stageMs = new long[StageNames.Length];

                var grid = cachedGrid;
                if (grid == null && !needsFullGrid)
                {
                    grid = await source.LoadCoarseChunkAsync(id, ct);
                    if (grid != null) Interlocked.Increment(ref _coarseLoads);
                }
                if (grid == null)
                {
                    // Also the path for a region built before .terrc existed, which is why the
                    // absence of a coarse tile is a fallback and not an error.
                    grid = await source.LoadChunkAsync(id, ct);
                    if (grid != null) Interlocked.Increment(ref _fullLoads);
                }
                Lap(StChunk, stageMs, clock);

                // file missing despite the manifest — release the tile so it is not stuck pending
                if (grid == null) { _failedBuilds.Enqueue(id); return; }
                ct.ThrowIfCancellationRequested();

                // a headless server draws nothing: the 1 MB cover raster is for meshes, and holes only
                // matter under a bot's collision (tunnel mouths, #837)
                var holes = holesLoaded || (!BuildMeshes && !wantCollision) ? cachedHoles : await source.LoadHolesAsync(id, ct);
                var cover = coverLoaded || !BuildMeshes ? cachedCover : await source.LoadCoverAsync(id, ct);
                // a village's town paving becomes yards and verges (#2388, S1's settlement map; the buildings are read again,
                // cached, by the building stage); a cached cover is the remapped one already
                if (GroundByClass && !coverLoaded && cover != null && Array.IndexOf(cover, (byte)CoverClass.TownPaving) >= 0)
                    cover = VillageGround.Apply(cover, await source.LoadBuildingsAsync(id, ct), id, grid);
                // still water (#299): the source's layer, else the legacy one from the cover
                var waterLayer = cachedWater ?? await LoadWaterLayerAsync(source, id, grid, cover, ct);
                Lap(StAux, stageMs, clock);
                ct.ThrowIfCancellationRequested();

                // the core (grid + skirts, no cut walls) is kept: the road-blended tail patches a
                // copy of it rather than building a million vertices again
                ArrayMesh? mesh = null;
                TerrainMeshBuilder.MeshData? surfaceCore = null;
                if (buildMesh && terrainMaterial != null)
                {
                    surfaceCore = TerrainMeshBuilder.BuildSurfaceCore(grid, stride, holes, cover, detail: detail);
                    // checked right before every Godot object this worker makes: see _ExitTree
                    ct.ThrowIfCancellationRequested();
                    // the pits already known (#619) are cut now: a new LOD of a tile whose site
                    // stands must not draw the ground over its pit until the tail
                    var drawn = cachedPits is { Count: > 0 } ? TerrainMeshBuilder.CutPits(surfaceCore, stride, cachedPits) : surfaceCore;
                    mesh = ChunkNode.ToArrayMesh(
                        TerrainMeshBuilder.FinishSurface(drawn, grid, stride, holes, null), terrainMaterial);
                }
                Lap(StSurface, stageMs, clock);

                // The collision map is dequantised here in any case, but whether it is published
                // NOW or only once the road tile has been blended in is the difference between
                // one 80 ms HeightMapShape3D commit per tile and two. From local disk the road
                // tile is milliseconds behind, so the ground waits for it; over the network it
                // may be seconds, and a player standing over a hole is worse than a hitch.
                // Only built here when it is published now; otherwise the tail builds the blended
                // one directly, and a bare map made here would be thrown away unused.
                // A tile whose roads are drawn already still blends its floor toward them: waiting
                // for the (cached) road tile beats publishing bare terrain, which sits the whole
                // drape offset - 0.35 m plus - under every road and path, so the player walked
                // around sunk to the ankles in them.
                bool blendsRoads = wantRoads || roadsForBlend;
                bool publishInterimCollision = wantCollision && (!blendsRoads || streaming);
                var collision = publishInterimCollision ? TerrainMeshBuilder.BuildCollisionMap(grid, holes) : null;
                Lap(StCollision, stageMs, clock);
                ct.ThrowIfCancellationRequested();

                // Publish the ground the moment it exists, before the roads and buildings that
                // sit on it have been fetched and meshed.
                //
                // The tile load is a chain — chunk, holes, cover, roads, buildings — and holding
                // every part of it back until the last link finished is what made a streaming
                // client stand over a hole. Splitting the commit costs nothing: the same files
                // are fetched in the same order on the same worker. The terrain simply stops
                // waiting for the tail. Trying instead to render a *coarse* tile from the height
                // grid alone was measurably worse — it adds a second serialised stage per tile
                // and both stages compete for the same six streaming slots.
                // Except when the tile already shows ground and this one will be lowered under
                // its roads in the tail: refining it here drew the bare surface over the roads
                // for half a second on the way back to an area, and the coarser mesh it replaces
                // is no hole. It is held back and goes out with the tail instead.
                bool nearField = stride <= TerrainMeshBuilder.MaxHoleStride;
                var heldMesh = groundShown && blendsRoads && nearField ? mesh : null;
                var interimMesh = heldMesh == null ? mesh : null;
                // A lake over its bed (#298) is a pit until its water comes, and this commit turns the
                // horizon's block off under the tile: with no water drawn there yet, its flat surface goes
                // out with the ground, and the tail's (streams included) replaces it. A climb's new tiles
                // showed Lake Geneva's floor, 300 m down, for a second before (#1430).
                var interimWater = interimMesh != null && !waterShown && waterMaterial != null && waterLayer is { Legacy: false }
                    && WaterMeshBuilder.Build(waterLayer, null, stride, detail) is { } flatWater
                    ? ChunkNode.ToArrayMesh(flatWater, waterMaterial) : null;
                if (interimMesh != null || publishInterimCollision)
                    _ready.Enqueue(new BuildResult(id, stride, generation, grid, Interim: true,
                        interimMesh, publishInterimCollision ? collision : null, null, false, holes, cover,
                        null, null, false, null, interimWater, WaterLayer: waterLayer));

                ArrayMesh? roads = null;
                ArrayMesh?[]? roadCellMeshes = null, roadPaintCells = null;
                SignalBuilder.Lamps? lamps = null;   // traffic-light lenses (#350)
                RoadSignBuilder.Label[]? signNames = null;   // canton signs' names (#1038)
                StopBuilder.Spot[]? stopSpots = null;   // the stops' totems (#2071)
                RoadTile? roadTile = null;
                if (wantRoads)
                {
                    roadTile = await source.LoadRoadsAsync(id, ct);
                    ct.ThrowIfCancellationRequested();
                    Lap(StRoadLoad, stageMs, clock);

                    // the grid lets bridge piers and cableway pylons find their footing.
                    // Build returns null for a tile whose road segments are all watercourses
                    // (meshed separately, below) or aerial-only with nothing left to draw.
                    // the street ground's old town (S1's settlement map, #2296): the tile's buildings, read here before the
                    // building stage (the caching source keeps the decoded tile for it; the map is cached per tile too)
                    var places = roadTile != null && roadMaterial != null && roadTile.Segments.Count > 0
                        ? SettlementMap.For(await source.LoadBuildingsAsync(id, ct), id) : null;
                    ct.ThrowIfCancellationRequested();
                    Lap(StRoadPlaces, stageMs, clock);
                    if (roadTile != null && roadMaterial != null
                        && RoadMeshBuilder.Build(roadTile, grid, detail, places: places) is { } roadData)
                    {
                        ct.ThrowIfCancellationRequested();
                        var paintData = RoadPaintBuilder.Build(roadTile);
                        // the paint stops at the preset's distance (LodPolicy.RoadPaintToM): in each cell, or the tile's
                        // as one more mesh (a "cell" of the whole tile, ChunkNode.SetRoadCells)
                        if (roadCells)
                        {
                            roadCellMeshes = ChunkNode.ToArrayMeshes(ChunkNode.SplitByCell(roadData), roadMaterial);
                            if (paintData != null) roadPaintCells = ChunkNode.ToArrayMeshes(ChunkNode.SplitByCell(paintData), roadMaterial);
                            using (Core.RenderGate.Hold()) roads = new ArrayMesh();   // #2274
                        }
                        else
                        {
                            roads = ChunkNode.ToArrayMesh(roadData, roadMaterial);
                            if (paintData != null) roadPaintCells = [ChunkNode.ToArrayMesh(paintData, roadMaterial)];
                        }
                        lamps = SignalBuilder.BuildLamps(roadTile);
                        signNames = RoadSignBuilder.Labels(roadTile);
                        if (RoadSignBuilder.GantryLabels(roadTile) is { } gantryNames) signNames = [.. signNames ?? [], .. gantryNames];   // #1110
                        stopSpots = StopBuilder.Spots(roadTile);
                    }
                    // the piers and jetties standing in the tile (#377): one more surface
                    if (pierMaterial != null && PierMeshBuilder.Build(landings, id, grid, mesh: true, collision: false) is { Mesh: { } pierData })
                        roads = ChunkNode.WithPiers(roads, pierData, pierMaterial);
                    Lap(StRoadMesh, stageMs, clock);
                }
                else if (roadsForBlend)
                {
                    // only for the collision and mesh blends below; the roads already drawn stay as they
                    // are, since the result says it did not request them
                    roadTile = await source.LoadRoadsAsync(id, ct);
                    ct.ThrowIfCancellationRequested();
                    Lap(StRoadLoad, stageMs, clock);
                }

                ChunkNode.TreeMeshes? trees = null;
                List<TreeInstance>? treeList = null;
                ArrayMesh? water = null;
                // a switch to or from building cells (#553) redoes the buildings, not the trees and
                // the water committed with them, which stay where they are
                if (wantBuildings && !buildingsOnly)
                {
                    // built once the sites are planned, below: a tree does not stand in a pit (#619)
                    treeList = await source.LoadTreesAsync(id, ct);
                    ct.ThrowIfCancellationRequested();
                    Lap(StTrees, stageMs, clock);

                    // watercourses ride in the road tile but are meshed here, so a stream gets
                    // the water material instead of being drawn as a narrow blue road
                    if (waterMaterial != null
                        && WaterMeshBuilder.Build(waterLayer, roadTile, stride, detail) is { } waterData)
                    {
                        ct.ThrowIfCancellationRequested();
                        water = ChunkNode.ToArrayMesh(waterData, waterMaterial);
                    }
                    Lap(StWater, stageMs, clock);
                }
                else if (buildMesh && waterMaterial != null && waterLayer is { Legacy: false }
                    && WaterMeshBuilder.Build(waterLayer, null, stride, detail) is { } farWater)
                {
                    // a far tile with a source water layer (#298's lakes over their beds): a flat
                    // surface at the still level as coarse as its ground, or the lake is a pit
                    ct.ThrowIfCancellationRequested();
                    water = ChunkNode.ToArrayMesh(farWater, waterMaterial);
                    Lap(StWater, stageMs, clock);
                }

                // Building collision goes with the terrain's, not with the building meshes: a
                // ConcavePolygonShape3D is a BVH build on the main thread (up to 80 ms for a
                // town tile), and only the tile a body stands on needs one. Empty faces still
                // mark the tile done, so it is not asked again.
                ArrayMesh? buildings = null;
                ArrayMesh?[]? buildingCells = null, buildingProxies = null;
                (Vector3[] Vertices, int[] Indices)? occluders = null;
                Vector3[][]? buildingFaces = null;
                Interiors.DoorSpot[]? doors = null;
                ArrayMesh? siteMesh = null;
                ArrayMesh?[]? villageMesh = null;
                ArrayMesh?[]? vineyardWalls = null, vineyardStones = null;
                Vineyard.VineyardBuilder.VineCell?[]? vineRows = null;
                Construction.CraneRig[]? craneRigs = null;
                Vector3[]? siteFaces = null;
                Vector3[]? officeFaces = null;
                ArrayMesh?[]? streetLightCells = null;
                Vector3[]? streetLightFaces = null;
                ArrayMesh?[]? clutterCells = null;
                StreetLife? streetLife = null;
                Vector3[]? clutterFaces = null;
                List<StreetTree>? streetTrees = null;
                List<Construction.ConstructionSite>? sites = null;
                // the pits (#619): planned again whenever the buildings are read, else as last known
                List<Construction.PitCut>? plannedPits = null;
                if (wantBuildings || wantCollision)
                {
                    var bTile = await source.LoadBuildingsAsync(id, ct);
                    ct.ThrowIfCancellationRequested();
                    Lap(StBldgLoad, stageMs, clock);
                    plannedPits = new();

                    // the building sites (#605): planned from the tile and its roads, the same on
                    // every peer, their shells drawn in place of their solids (#608)
                    if (bTile != null && Construction.SitePlans.HasSite(bTile))
                    {
                        var siteRoads = roadTile ?? await source.LoadRoadsAsync(id, ct);
                        ct.ThrowIfCancellationRequested();
                        sites = Construction.SitePlans.For(bTile, siteRoads);
                        bool siteMeshWanted = wantBuildings && pierMaterial != null;
                        if (Construction.SiteShellBuilder.Build(bTile, sites, grid, siteMeshWanted, wantCollision) is { } shells)
                        {
                            ct.ThrowIfCancellationRequested();
                            if (shells.Mesh is { } shellData) siteMesh = ChunkNode.ToPropMesh(shellData, pierMaterial!);
                            siteFaces = shells.Faces;
                            // the site offices' walls are a building's (#822): let through at an open door
                            officeFaces = shells.OfficeFaces;
                            plannedPits = shells.Pits;
                            // what the cranes slew (#610): meshes made here, nodes on the main thread
                            if (siteMeshWanted && shells.Cranes.Count > 0)
                                craneRigs = shells.Cranes.Select(c => Construction.CraneRig.Make(c, pierMaterial!)).ToArray();
                        }
                        else plannedPits = Construction.SiteShellBuilder.Pits(bTile, sites, grid);
                    }

                    // a stadium (#885) is built by the tile holding its centre spot, drawn and
                    // collided like a site's shell: one more prop mesh, both-sided faces
                    bool stadiumMeshWanted = wantBuildings && pierMaterial != null;
                    if (Stadiums.StadiumBuilder.Build(id, grid, stadiumMeshWanted, wantCollision) is { } stadium)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (stadium.Mesh is { } stadiumData)
                        {
                            if (siteMesh == null) siteMesh = ChunkNode.ToPropMesh(stadiumData, pierMaterial!);
                            else ChunkNode.WithPiers(siteMesh, stadiumData, pierMaterial!);
                        }
                        siteFaces = siteFaces is { Length: > 0 } ? [.. siteFaces, .. stadium.Faces] : stadium.Faces;
                    }

                    if (wantBuildings && bTile != null && buildingMaterial != null)
                    {
                        // Doors face the street, so they need the road tile even when the roads
                        // themselves are already drawn; it is cached, and without it the door
                        // choice would depend on load order and disagree between peers.
                        var doorRoads = roadTile ?? await source.LoadRoadsAsync(id, ct);
                        ct.ThrowIfCancellationRequested();
                        // a door its plan has no doorway for is not drawn (#1766)
                        var rawDoors = Interiors.BuildingFootprint.ComputeDoors(bTile, doorRoads, grid.Stride == 1 ? grid : null, sites);
                        doors = Interiors.DoorWarden.Openable(bTile, rawDoors);
                        Lap(StBldgMesh, stageMs, clock);
                        // the street lights (#2252) and trees (#2289): from the doors before the warden's filter and the tile's
                        // own trees, the same on every peer
                        var planTrees = treeList ?? await source.LoadTreesAsync(id, ct);
                        ct.ThrowIfCancellationRequested();
                        var lightPlan = StreetLightPlan.For(doorRoads, bTile, rawDoors, planTrees);
                        // the lamps by the tile's street look, Ontario's cobra heads lit (#2470)
                        var tileLights = StreetLightPlan.Lit(lightPlan, doorRoads);
                        var planStreetTrees = lightPlan?.Trees ?? [];
                        if (tileLights.Count > 0 || planStreetTrees.Count > 0)
                        {
                            streetTrees = planStreetTrees;
                            if (cells && lightMaterials is { } lm && StreetLights.Build(tileLights, planStreetTrees) is { } lightCells)
                            {
                                streetLightCells = new ArrayMesh?[lightCells.Lights.Length];
                                for (int c = 0; c < streetLightCells.Length; c++)
                                    streetLightCells[c] = StreetLights.CellMesh(lightCells.Lights[c], lightCells.Pools[c], lm.Lamp, lm.Pool);
                            }
                            if (wantCollision) streetLightFaces = [.. StreetLights.CollisionFaces(tileLights), .. StreetLights.TrunkFaces(planStreetTrees)];
                        }
                        // the sidewalk clutter (#2297): on the kerb slots the lights left, from the same raw doors
                        if (StreetClutterPlan.For(doorRoads, bTile, rawDoors, planTrees) is { } clutter)
                        {
                            bool clutterMesh = cells && pierMaterial != null && clutterDrawn;
                            var built = StreetClutterPlan.Build(clutter, clutterMesh, wantCollision);
                            if (built.Cells is { } clutterData)
                                clutterCells = clutterData.Select(c => c is { } d ? ChunkNode.ToPropMesh(d, pierMaterial!) : null).ToArray();
                            if (wantCollision) clutterFaces = built.Faces;
                        }
                        // what the street's stationary people (#2318) stand by: the benches, the place's class, the stops
                        if (cells) streetLife = new StreetLife(StreetClutterPlan.For(doorRoads, bTile, rawDoors, planTrees), SettlementMap.For(bTile, id), doorRoads);
                        Lap(StStreet, stageMs, clock);
                        // a tile beyond the cells' rings draws its boxes alone (#1216): its full mesh (overhangs, balconies)
                        // was built and thrown away until #2283
                        var farBoxes = !cells && boxes ? BuildingMeshBuilder.BuildProxies(bTile) : null;
                        if (farBoxes != null) buildings = ChunkNode.ToArrayMesh(farBoxes, buildingMaterial);
                        else if (BuildingMeshBuilder.Build(bTile, doors, detail, grid, stride) is { } buildingData)
                        {
                            ct.ThrowIfCancellationRequested();
                            if (cells)
                            {
                                var parts = BuildingOcclusion.SplitByCell(buildingData);
                                buildingCells = new ArrayMesh?[parts.Length];
                                for (int c = 0; c < parts.Length; c++)
                                    if (parts[c] is { } part) buildingCells[c] = ChunkNode.ToArrayMesh(part, buildingMaterial);
                                occluders = BuildingOcclusion.Occluders(bTile);
                                // the far stand-ins, cut into the same cells (#1112, every device since #1216)
                                if (BuildingMeshBuilder.BuildProxies(bTile) is { } proxyData)
                                {
                                    var proxyParts = BuildingOcclusion.SplitByCell(proxyData);
                                    buildingProxies = new ArrayMesh?[proxyParts.Length];
                                    for (int c = 0; c < proxyParts.Length; c++)
                                        if (proxyParts[c] is { } part) buildingProxies[c] = ChunkNode.ToArrayMesh(part, buildingMaterial);
                                }
                            }
                            // a tile beyond the cells' rings is past every building's box distance: its boxes alone (#1216)
                            else buildings = ChunkNode.ToArrayMesh(buildingData, buildingMaterial);
                        }
                    }
                    Interiors.DoorSpot[]? villageDoors = null;
                    if (wantCollision)
                    {
                        // a garage door's access road is drivable ground (#558): the tile's doors
                        // say whether it has one, so a collision-only build computes them too
                        var linkDoors = doors;
                        if (linkDoors == null && bTile != null)
                        {
                            var linkRoads = roadTile ?? await source.LoadRoadsAsync(id, ct);
                            ct.ThrowIfCancellationRequested();
                            var rawLinks = Interiors.BuildingFootprint.ComputeDoors(bTile, linkRoads, grid.Stride == 1 ? grid : null, sites);
                            linkDoors = Interiors.DoorWarden.Openable(bTile, rawLinks);
                            // the street lights' poles and the street trees' trunks collide on the server too (#2252, #2289)
                            var linkTrees = await source.LoadTreesAsync(id, ct);
                            ct.ThrowIfCancellationRequested();
                            if (StreetLightPlan.For(linkRoads, bTile, rawLinks, linkTrees) is { } linkPlan)
                                streetLightFaces = [.. StreetLights.CollisionFaces(StreetLightPlan.Lit(linkPlan, linkRoads)), .. StreetLights.TrunkFaces(linkPlan.Trees)];
                            // and the solid clutter (#2297)
                            if (StreetClutterPlan.For(linkRoads, bTile, rawLinks, linkTrees) is { } linkClutter)
                                clutterFaces = StreetClutterPlan.CollisionFaces(linkClutter);
                        }
                        villageDoors = linkDoors;
                        buildingFaces = ChunkNode.SplitByCell(bTile != null
                            ? [.. BuildingMeshBuilder.BuildCollisionFaces(bTile, grid), .. BuildingMeshBuilder.LinkFaces(linkDoors), .. BuildingMeshBuilder.StoopFaces(linkDoors), .. BuildingMeshBuilder.PorchFaces(bTile, linkDoors), .. officeFaces ?? []] : []);
                    }

                    // a village's dressing (#2267): gardens, fences, woodpiles, farmyards, the church square's fountain, planned
                    // from the tile's own buildings, doors and roads, the same on every peer; drawn near, collided wherever
                    // collision is built (the server's round bots too)
                    Lap(StBldgMesh, stageMs, clock);
                    bool villageMeshWanted = wantBuildings && pierMaterial != null && nearField;
                    if (bTile != null && (villageMeshWanted || wantCollision) && (doors ?? villageDoors) is { } dressDoors)
                    {
                        var villageRoads = roadTile ?? await source.LoadRoadsAsync(id, ct);
                        ct.ThrowIfCancellationRequested();
                        if (Village.VillageBuilder.Build(id, bTile, villageRoads, grid, dressDoors, villageMeshWanted, wantCollision) is { } village)
                        {
                            ct.ThrowIfCancellationRequested();
                            if (village.Cells is { } villageCells)
                                villageMesh = villageCells.Select(c => c is { } d ? ChunkNode.ToPropMesh(d, pierMaterial!) : null).ToArray();
                            if (wantCollision && village.Faces.Length > 0)
                                siteFaces = siteFaces is { Length: > 0 } ? [.. siteFaces, .. village.Faces] : village.Faces;
                            // the villagers stay by its benches, fountain and linden (S32, #2571)
                            if (streetLife != null) streetLife = streetLife with { Village = village.Items };
                        }
                    }

                    // the vineyards (#2530): terrace walls traced off the lattice's risers, the steps up their steep paths and the
                    // vine rows along the contour, from the land cover; the walls collide wherever collision is built (the server
                    // reads the cover for them), the rows are scenery drawn near
                    bool vineyardMeshWanted = wantBuildings && pierMaterial != null && nearField && grid.Stride == 1;
                    if ((vineyardMeshWanted || wantCollision) && grid.Stride == 1)
                    {
                        var vineCover = cover ?? (wantCollision ? await source.LoadCoverAsync(id, ct) : null);
                        if (Vineyard.VineyardBuilder.HasVineyard(vineCover))
                        {
                            var vineRoads = roadTile ?? await source.LoadRoadsAsync(id, ct);
                            ct.ThrowIfCancellationRequested();
                            if (Vineyard.VineyardBuilder.Build(id, grid, vineCover, vineRoads, bTile, vineyardMeshWanted, wantCollision) is { } vineyard)
                            {
                                ct.ThrowIfCancellationRequested();
                                if (vineyard.WallCells is { } wallData)
                                    vineyardWalls = wallData.Select(c => c is { } d ? ChunkNode.ToPropMesh(d, pierMaterial!) : null).ToArray();
                                if (vineyard.StoneCells is { } stoneData)
                                    vineyardStones = stoneData.Select(c => c is { } d ? ChunkNode.ToPropMesh(d, pierMaterial!) : null).ToArray();
                                vineRows = vineyard.Vines;
                                if (wantCollision && vineyard.Faces.Length > 0)
                                    siteFaces = siteFaces is { Length: > 0 } ? [.. siteFaces, .. vineyard.Faces] : vineyard.Faces;
                            }
                        }
                    }
                    Lap(StVillage, stageMs, clock);
                }
                var pits = plannedPits ?? cachedPits;

                // the street trees the plan draws (#2289): OSM's and the kerb fill, a tree kind each species
                if (treeList != null && streetTrees is { Count: > 0 })
                {
                    var withStreet = new List<TreeInstance>(treeList.Count + streetTrees.Count);
                    withStreet.AddRange(treeList);
                    foreach (var t in streetTrees)
                    {
                        if (!t.Draw) continue;
                        float y = t.Y;
                        if (float.IsNaN(y)) { var (e, n) = id.Global(t.X, t.Z); y = (float)grid.SampleMeshHeight(e, n); }
                        withStreet.Add(new TreeInstance(t.X, y, t.Z, t.Height, StreetTreeLayout.KindOf(t.Species)));
                    }
                    treeList = withStreet;
                }
                if (treeList is { Count: > 0 } && treeMaterial != null)
                {
                    if (pits is { Count: > 0 })
                        treeList = treeList.Where(t => !pits.Any(p => p.Rect.Contains(new Vector2(t.X, t.Z), 1f))).ToList();
                    // a tile's trees lie within its square; the height range is the
                    // terrain's plus the tallest tree, generously
                    var bounds = new Aabb(new Vector3(0, grid.MinHeight - 10, 0),
                        new Vector3(1000, grid.MaxHeight - grid.MinHeight + 80, 1000));
                    var buffers = ChunkNode.BuildTreeBuffers(treeList);
                    ct.ThrowIfCancellationRequested();
                    trees = ChunkNode.BuildTreeMeshes(buffers, treeMaterial, bounds, detail);
                    Lap(StTrees, stageMs, clock);
                }

                // The bare-terrain collision already went out above so the ground never waits on
                // roads to load. Now that the road tile is here, replace it with one blended
                // toward each at-grade corridor's own surveyed height - the "seamless" collision
                // fix - and, when the render stride is fine enough to matter (see
                // TerrainMeshBuilder.MaxHoleStride), rebuild the VISUAL mesh with the same blend
                // at a small clearance below it (see TerrainMeshBuilder.VisualBlendClearance),
                // so the ground a player sees now matches the ground they stand on too, instead
                // of only the physics floor knowing about the road. Two clearances but ONE
                // corridor pass: the blend is a sparse list of (cell, weight, road height) and
                // each consumer applies its own clearance - 0 for collision, 0.35 m for the mesh,
                // or the mesh z-fights the road ribbon. The mesh is patched, not rebuilt: only
                // the vertices under corridors move (measured ~33% of all worker time when it
                // rebuilt every vertex of a stride-1 tile a second time).
                bool visualBlend = surfaceCore != null && roadTile != null && nearField;

                // one corridor pass, applied twice at different clearances
                var blend = roadTile != null && (wantCollision || visualBlend)
                    ? TerrainMeshBuilder.ComputeRoadBlend(roadTile) : null;

                float[]? blendedCollision = null;
                Vector3[][]? bridgeCollision = null;
                List<(float[] Points, int Count, float Half, float Height)>? bores = null;
                // the pits (#619): their quads out of the height map, the ground round them back as faces
                HashSet<int>? pitHoles = wantCollision && pits is { Count: > 0 } ? Construction.PitTerrain.Holes(pits) : null;
                var groundHoles = holes;
                if (pitHoles != null)
                {
                    groundHoles = new HashSet<int>(pitHoles);
                    if (holes != null) groundHoles.UnionWith(holes);
                }
                if (wantCollision && roadTile != null)
                {
                    blendedCollision = TerrainMeshBuilder.BuildCollisionMap(grid, groundHoles, blend);
                    // A heightfield cannot hold a deck floating above the terrain it crosses, so
                    // bridges get their own small collision body alongside the blended ground.
                    // and retaining walls (#125): a heightfield cannot stand a vertical face either,
                    // nor a railing (#126), nor a kerb (#119)
                    bridgeCollision = ChunkNode.SplitByCell([.. RoadMeshBuilder.BuildBridgeCollisionFaces(roadTile),
                        .. RoadWallBuilder.BuildCollisionFaces(roadTile), .. RailingBuilder.BuildCollisionFaces(roadTile),
                        .. IslandBuilder.BuildCollisionFaces(roadTile),   // roundabout islands (#122)
                        .. RoadSignBuilder.BuildCollisionFaces(roadTile),   // sign poles (#121)
                        .. CatenaryBuilder.BuildCollisionFaces(roadTile),   // overhead line masts (#1052)
                        .. ParkingBuilder.BuildCollisionFaces(roadTile),   // car park props (#499)
                        .. StopBuilder.BuildCollisionFaces(roadTile),   // stop totems and furniture (#2071)
                        .. Rail.RailPlatformBuilder.BuildCollisionFaces(roadTile),   // railway platforms (#2087)
                        .. SignalBuilder.BuildCollisionFaces(roadTile),     // traffic-light poles (#350)
                        .. RoadStreetBuilder.BuildCollisionFaces(roadTile)]);   // sidewalks and kerbs (#119)
                    bores = RoadTunnels.Bores(roadTile);
                }
                else if (wantCollision && (!publishInterimCollision || pitHoles != null))
                    blendedCollision = TerrainMeshBuilder.BuildCollisionMap(grid, groundHoles); // no road tile after all
                if (pitHoles != null)
                {
                    var cells = ChunkNode.SplitByCell([.. Construction.PitTerrain.CollisionFaces(pits!, pitHoles,
                        TerrainMeshBuilder.GroundHeights(grid, roadTile != null ? blend : null, 0.0))]);
                    if (bridgeCollision == null) bridgeCollision = cells;
                    else
                        for (int c = 0; c < cells.Length; c++)
                            if (cells[c].Length > 0) bridgeCollision[c] = [.. bridgeCollision[c], .. cells[c]];
                }
                // piers and jetties (#377) are walked on like a bridge deck and stop a boat
                if (wantCollision && PierMeshBuilder.Build(landings, id, grid, mesh: false, collision: true) is { Faces.Length: > 0 } piers)
                {
                    var cells = ChunkNode.SplitByCell(piers.Faces);
                    if (bridgeCollision == null) bridgeCollision = cells;
                    else
                        for (int c = 0; c < cells.Length; c++)
                            if (cells[c].Length > 0) bridgeCollision[c] = [.. bridgeCollision[c], .. cells[c]];
                }
                // the street lights' poles (#2252)
                if (wantCollision && streetLightFaces is { Length: > 0 })
                    siteFaces = siteFaces is { Length: > 0 } ? [.. siteFaces, .. streetLightFaces] : streetLightFaces;
                // the solid clutter: benches, racks, bollards, columns (#2297)
                if (wantCollision && clutterFaces is { Length: > 0 })
                    siteFaces = siteFaces is { Length: > 0 } ? [.. siteFaces, .. clutterFaces] : clutterFaces;
                // and so are the building sites' slabs, flights and scaffold lifts (#608)
                if (wantCollision && siteFaces is { Length: > 0 })
                {
                    var cells = ChunkNode.SplitByCell(siteFaces);
                    if (bridgeCollision == null) bridgeCollision = cells;
                    else
                        for (int c = 0; c < cells.Length; c++)
                            if (cells[c].Length > 0) bridgeCollision[c] = [.. bridgeCollision[c], .. cells[c]];
                }

                ArrayMesh? tailMesh = null;
                // the pits are cut after the road blend: the cut takes the ground as drawn (#619)
                bool pitCut = surfaceCore != null && pits is { Count: > 0 };
                if (visualBlend)
                {
                    // Tunnel portal walls close the mouth from the same hole mask the carve
                    // used, so they need the tile's tunnel geometry - computed once here from
                    // the same source RoadMeshBuilder's own bore extrusion uses, so both agree.
                    var portals = RoadMeshBuilder.ComputeTunnelPortals(roadTile!, grid);
                    bool hasCorridors = blend!.Cells.Length > 0;
                    bool hasPortalWalls = holes is { Count: > 0 } && portals.Count > 0;
                    // Nothing to change on a tile with no at-grade road, no portal and no pit: the
                    // surface already committed is the final one.
                    if (hasCorridors || hasPortalWalls || pitCut)
                    {
                        var core = hasCorridors
                            ? TerrainMeshBuilder.PatchSurface(surfaceCore!, grid, stride, cover, blend,
                                TerrainMeshBuilder.VisualBlendClearance)
                            : surfaceCore!;
                        if (pitCut) core = TerrainMeshBuilder.CutPits(core, stride, pits!);
                        ct.ThrowIfCancellationRequested();
                        tailMesh = ChunkNode.ToArrayMesh(
                            TerrainMeshBuilder.FinishSurface(core, grid, stride, holes, portals), terrainMaterial!);
                    }
                }
                else if (pitCut && terrainMaterial != null)
                {
                    var core = TerrainMeshBuilder.CutPits(surfaceCore!, stride, pits!);
                    ct.ThrowIfCancellationRequested();
                    tailMesh = ChunkNode.ToArrayMesh(TerrainMeshBuilder.FinishSurface(core, grid, stride, holes, null), terrainMaterial);
                }

                // a held-back surface goes out now: as it is when the tail found nothing to blend
                if (heldMesh != null)
                {
                    if (tailMesh == null) tailMesh = heldMesh;
                    else using (Core.RenderGate.Hold()) heldMesh.Dispose();   // #2274
                }

                Lap(StTail, stageMs, clock);
                ct.ThrowIfCancellationRequested();
                _ready.Enqueue(new BuildResult(id, stride, generation, grid, Interim: false,
                    tailMesh, blendedCollision, roads, wantRoads,
                    holes, cover, buildings, buildingFaces, wantBuildings, trees, water,
                    bridgeCollision, stageMs, doors, bores, waterLayer, lamps,
                    buildingCells, occluders?.Vertices, occluders?.Indices, siteMesh, craneRigs, plannedPits, signNames,
                    BuildingProxies: buildingProxies, RoadCells: roadCellMeshes, RoadPaintCells: roadPaintCells, StopSpots: stopSpots,
                    StreetLightCells: streetLightCells, Village: villageMesh, ClutterCells: clutterCells, StreetLife: streetLife,
                    VineyardWalls: vineyardWalls, VineyardStones: vineyardStones, VineRows: vineRows));
            }
            catch (OperationCanceledException)
            {
                // Not a failure: the tile was cancelled on the main thread, which already reset
                // its pending flags and orphaned this generation's results.
            }
            catch (Exception e)
            {
                _failedBuilds.Enqueue(id);
                GD.PushError($"Chunk build failed for {id}: {e}");
            }
            finally
            {
                // Released whatever happened, or the cap would leak slots on the first
                // failed tile and streaming would stop dead.
                Interlocked.Decrement(ref _buildsInFlight);
                if (fine) Interlocked.Decrement(ref _fineBuildsInFlight);
            }
        };
        if (!onBuildThreads) Task.Run(work);
        else Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.DenyChildAttach, BuildThreads.Value);
    }
}
