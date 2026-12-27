using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Net;

/// <summary>
/// Outcome of one asset request.
/// </summary>
/// <param name="Data">The raw file, or null when it did not arrive.</param>
/// <param name="PermanentlyMissing">
/// True only when the server said it does not have the file. A transfer refused for
/// backpressure, a timeout or a failed integrity check leaves this false, so the caller
/// asks again later instead of writing the tile off for the session — conflating the two
/// is how a busy server permanently blanks terrain it actually has.
/// </param>
public readonly record struct AssetResult(byte[]? Data, bool PermanentlyMissing);

/// <summary>
/// Streams generated terrain files from the server to clients that do not have them.
///
/// <para>
/// One class runs on both sides at <c>World/ChunkStream</c> — the path must match, because
/// Godot routes RPCs by node path — and branches on which half was constructed. The server
/// reads raw files and meters them out; the client asks for what it is missing and hands the
/// bytes to <see cref="Terrain.NetworkChunkSource"/>, which caches them under the ordinary
/// filename so the ordinary decoders read them back.
/// </para>
///
/// <para>
/// Transfers are metered rather than blasted. A single dense tile is ~2.6 MB, and a player
/// walking into unexplored terrain asks for several at once; sending them as fast as the
/// socket allows would bury position updates and make everyone rubber-band. The server sends
/// at most <see cref="BytesPerSecondPerPeer"/> to each client, on a channel of its own.
/// </para>
/// </summary>
public partial class ChunkStreamer : Node
{
    /// <summary>Node name, which must match on server and client for RPC routing.</summary>
    public const string NodeName = "ChunkStream";

    /// <summary>Set as the node leaves the tree; read by the worker threads. See FetchAsync.</summary>
    private volatile bool _shuttingDown;

    /// <summary>Server-side bandwidth ceiling per client.</summary>
    public int BytesPerSecondPerPeer { get; set; } = 3 * 1024 * 1024;

    /// <summary>
    /// Transfers one client may have queued. This is a memory safety valve, not the pacing
    /// mechanism — bandwidth is what actually meters delivery — so it is set well above what
    /// a client arriving in new terrain asks for in one burst.
    /// </summary>
    public int MaxQueuedPerPeer { get; set; } = 96;

    /// <summary>How long a client waits for a transfer before giving up on it.</summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(30);

    // ---- server state ----------------------------------------------------------------

    private string? _serveDirectory;
    private readonly Dictionary<long, PeerQueue> _queues = new();

    // ---- client state ----------------------------------------------------------------

    private readonly Dictionary<uint, PendingRequest> _pending = new();
    private uint _nextRequestId = 1;

    /// <summary>Bytes this client has received since it connected, over ENet and HTTP.</summary>
    public long BytesReceived => Interlocked.Read(ref _bytesReceived);
    private long _bytesReceived;

    /// <summary>Terrain bytes received since the game started, across every server joined (#63: Settings → Data, the perf overlay).</summary>
    public static long SessionBytes => Interlocked.Read(ref _sessionBytes);
    private static long _sessionBytes;
    private const long TenMb = 10L * 1024 * 1024;

    /// <summary>Files this client has received since it connected.</summary>
    public int FilesReceived => _filesReceived;
    private int _filesReceived;

    /// <summary>Raised on the client when a transfer completes, for progress display. Any thread.</summary>
    public event Action<AssetKind, TileId, int>? AssetReceived;

    /// <summary>
    /// Served in place of <c>manifest.json</c>, for a server with no terrain files of its own
    /// (<c>--generated-world</c>): an empty tile list, but the origin every client must adopt.
    /// </summary>
    public byte[]? ManifestOverride { get; set; }

    /// <summary>
    /// Served in place of <c>landings.json</c> (#377): the landings this server uses (its chunk
    /// source's, a fixture course's planned ones, or <c>--landings</c>), so a client builds the piers
    /// the server's steamer lies at. Null: the file in the chunk directory, if any.
    /// </summary>
    public byte[]? LandingsOverride { get; set; }

    /// <summary>
    /// Served in place of <c>places.json</c> (#2236): the chunk folder's places with those of every other region published
    /// beside the leaves (London's), so a client searches what <c>/city</c> resolves. Null: the file in the chunk directory.
    /// </summary>
    public byte[]? PlacesOverride { get; set; }

    /// <summary>
    /// The networks of the airports this server has (#2580, <see cref="AssetKind.AirportSites"/>), read off the main thread: a
    /// client asking meanwhile waits for them. Null, or a null result: none.
    /// </summary>
    public System.Threading.Tasks.Task<byte[]?>? AirportSites { get; set; }

    /// <summary>
    /// Server: the HTTP mirror of the chunk directory (<c>--tiles-url</c>, #651), handed to every
    /// client that asks for <see cref="AssetKind.HttpBase"/>. Null: tiles stream over ENet only.
    /// </summary>
    public string? TilesUrl { get; set; }

    /// <summary>
    /// Client: the HTTP mirror tried before the server for <see cref="AssetStream.ServedOverHttp"/>
    /// kinds (#651), set by <see cref="ClientTerrainSync"/> once the server named one that answers.
    /// </summary>
    public HttpAssetSource? Http { get; set; }

    /// <summary>
    /// Server: where burnt CDs live (<c>Audio/Cd</c>). <see cref="AssetKind.Cd"/> requests are
    /// served from here instead of the chunk directory; null means no CDs can be served.
    /// </summary>
    public string? CdDirectory { get; set; }

    /// <summary>Builds the server half, serving raw files out of a directory.</summary>
    public static ChunkStreamer CreateServer(string chunkDirectory) => new()
    {
        Name = NodeName,
        _serveDirectory = chunkDirectory,
    };

    /// <summary>Builds the client half.</summary>
    public static ChunkStreamer CreateClient() => new() { Name = NodeName };

    private bool IsServing => _serveDirectory is not null;

    // ---- client API -------------------------------------------------------------------

    /// <summary>
    /// Asks the server for one file. Returns its raw bytes, or null when the server does not
    /// have it either — which the caller treats exactly like a missing local file.
    ///
    /// <para>
    /// <b>Called from a worker thread.</b> <see cref="ChunkManager"/> loads and meshes tiles
    /// on the thread pool, so both the connectivity check and the RPC are deferred onto the
    /// main thread. Issuing an RPC from a worker does not throw — it simply never arrives,
    /// which is a genuinely difficult failure to spot, because the request just disappears
    /// and the tile stays blank forever.
    /// </para>
    /// </summary>
    /// <summary>
    /// Whether there is a server to ask at all, readable from a worker thread.
    ///
    /// <para>
    /// Connectivity itself is only knowable on the main thread, so this is a snapshot refreshed
    /// each frame. Being a frame stale is harmless in both directions: a stale <c>false</c> delays
    /// a fetch by one frame, and a stale <c>true</c> falls into the check inside
    /// <see cref="FetchAsync"/> that was doing the whole job before.
    /// </para>
    ///
    /// <para>
    /// It exists because "there is no server" was being reported as a <i>transient</i> failure —
    /// which it is, for a client whose connection dropped, and is not for a single-player game
    /// that never had one. See <c>NetworkChunkSource.ObtainAsync</c> for what that cost.
    /// </para>
    ///
    /// <para>
    /// The test is deliberately "is there a peer at all" and <b>not</b> "is it connected right
    /// now". A client mid-join has a peer whose status is still <c>Connecting</c>, and a fetch
    /// then has to fail <i>transiently</i> and retry — because a null reaching
    /// <see cref="ChunkManager"/> is recorded as "this tile has no roads" for the rest of the
    /// session. Narrowing this to the case that is unambiguous, no peer at all, keeps every
    /// networked path behaving exactly as it did.
    /// </para>
    /// </summary>
    public bool ServerReachable => _serverReachable;

    private volatile bool _serverReachable;

    private void RefreshReachability() =>
        _serverReachable = !IsServing
            && Multiplayer.HasMultiplayerPeer()
            // a dropped link: GetUniqueId would log an error every frame (NetLink)
            && Multiplayer.MultiplayerPeer.GetConnectionStatus() != MultiplayerPeer.ConnectionStatus.Disconnected
            && Multiplayer.GetUniqueId() != 1;

    public Task<AssetResult> FetchAsync(AssetKind kind, TileId id, CancellationToken ct = default)
    {
        if (IsServing) return Task.FromResult(new AssetResult(null, true));

        if (Http is { Usable: true } http && AssetStream.ServedOverHttp(kind))
            return FetchHttpFirstAsync(http, kind, id, ct);

        return FetchEnetAsync(kind, id, ct);
    }

    /// <summary>The HTTP mirror, then the game link when the mirror failed for a transient reason.</summary>
    private async Task<AssetResult> FetchHttpFirstAsync(HttpAssetSource http, AssetKind kind, TileId id, CancellationToken ct)
    {
        if (await http.FetchAsync(kind, id, ct).ConfigureAwait(false) is { } result
            && (result.Data is not null || result.PermanentlyMissing || ct.IsCancellationRequested))
        {
            if (result.Data is { } data) Received(kind, id, data.Length);
            return result;
        }
        return await FetchEnetAsync(kind, id, ct).ConfigureAwait(false);
    }

    private Task<AssetResult> FetchEnetAsync(AssetKind kind, TileId id, CancellationToken ct) =>
        SendAsync(kind, id, id.ToString(), requestId => RpcId(1, MethodName.RequestAsset, requestId, (int)kind, id.E, id.N), ct);

    /// <summary>
    /// Asks the server for a cube tile's asset by its key (#1655): a leaf's entry (<see cref="AssetKind.Leaf"/>), whole
    /// (<paramref name="section"/> 0) or holding one <see cref="LeafKind"/> section. The pyramid's tiles (#1656) take the
    /// same request with their own kind. Metered, answered and failed as <see cref="FetchAsync"/>; ENet only (the HTTP
    /// mirror holds files, not entries). <paramref name="body"/> (#1656, for H7): the Earth 0, the only one served today.
    /// Any thread.
    /// </summary>
    public Task<AssetResult> FetchCubeAsync(AssetKind kind, CubeKey key, int section, CancellationToken ct = default, int body = 0)
    {
        if (IsServing) return Task.FromResult(new AssetResult(null, true));
        int packed = AssetStream.CubeSection.Pack(body, section);
        return SendAsync(kind, default, (body != 0 ? $"body {body} " : "") + (section == 0 ? key.ToString() : $"{key} section {section}"),
            requestId => RpcId(1, MethodName.RequestCubeAsset, requestId, (int)kind, key.Face, key.Level, key.X, key.Y, packed), ct);
    }

    private Task<AssetResult> SendAsync(AssetKind kind, TileId id, string label, Action<uint> send, CancellationToken ct)
    {
        // Quitting while tiles are still in flight used to take the process down with an access
        // violation inside CallDeferred: the worker threads outlive the tree, and deferring onto
        // a freed native object is not a managed exception, it is a 0xC0000005. The flag is set
        // on the main thread as the node leaves the tree, so by the time Godot frees anything
        // the workers have stopped queueing work for it.
        if (_shuttingDown) return Task.FromResult(new AssetResult(null, false));

        uint requestId;
        PendingRequest pending;
        lock (_pending)
        {
            requestId = _nextRequestId++;
            pending = new PendingRequest(kind, id, label, DateTime.UtcNow);
            _pending[requestId] = pending;
        }

        // Cancellation and timeout both resolve the task rather than leaving a caller hanging
        // on a chunk the server silently dropped.
        ct.Register(() => Fail(requestId, "cancelled", permanent: false));

        Callable.From(() =>
        {
            // Connectivity is only knowable on the main thread, so it is checked here rather
            // than in the caller. Out of the tree (the world was just left) there is no
            // Multiplayer at all.
            if (!IsInsideTree() || !Multiplayer.HasMultiplayerPeer()
                || Multiplayer.MultiplayerPeer.GetConnectionStatus()
                   != MultiplayerPeer.ConnectionStatus.Connected
                || Multiplayer.GetUniqueId() == 1)
            {
                Fail(requestId, "not connected to a server", permanent: false);
                return;
            }

            // the clock starts now: the deferred call may have waited behind a slow frame
            lock (_pending) pending.StartedAt = DateTime.UtcNow;
            send(requestId);
        }).CallDeferred();

        return pending.Completion.Task;
    }

    public override void _ExitTree()
    {
        _shuttingDown = true;
        // Every request still waiting gets its answer now (#807): its deferred RPC may never run on
        // a freed node, and the pool threads blocked on it (the tile workers, DormantVehicles) would
        // otherwise hang until their own cancellation, or for good if they passed none.
        uint[] waiting;
        lock (_pending) waiting = _pending.Keys.ToArray();
        foreach (var id in waiting) Fail(id, "not connected: left the world", permanent: false);
    }

    private void Fail(uint requestId, string why, bool permanent)
    {
        PendingRequest? pending;
        lock (_pending)
        {
            if (!_pending.Remove(requestId, out pending)) return;
        }

        // "Not connected" is the ordinary state during startup and in single player — the LOD
        // rings ask for tiles before the link is up. Logging it would bury the failures that
        // actually mean something.
        if (!why.StartsWith("not connected", StringComparison.Ordinal))
            GD.Print($"[stream] request {requestId} {pending.Kind} {pending.Label} {why}");

        pending.Completion.TrySetResult(new AssetResult(null, permanent));
    }

    // ---- client -> server --------------------------------------------------------------

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false,
        TransferMode = MultiplayerPeer.TransferModeEnum.Reliable,
        TransferChannel = AssetStream.Channel)]
    private void RequestAsset(uint requestId, int kind, int tileE, int tileN)
    {
        if (!IsServing) return;

        long peer = Multiplayer.GetRemoteSenderId();
        var assetKind = (AssetKind)kind;
        var tile = new TileId(tileE, tileN);

        if (!Enum.IsDefined(assetKind))
        {
            RpcId(peer, MethodName.AssetMissing, requestId, true);
            return;
        }

        var queue = GetQueue(peer);
        if (queue.Transfers.Count + queue.Preparing >= MaxQueuedPerPeer)
        {
            // Refusing is better than growing an unbounded queue — but it must be refused as
            // "busy", not "absent", or the client writes the tile off for the whole session.
            RpcId(peer, MethodName.AssetBusy, requestId);
            return;
        }

        string directory = assetKind == AssetKind.Cd ? CdDirectory ?? "" : _serveDirectory!;
        string path = System.IO.Path.Combine(directory, AssetStream.FileNameFor(assetKind, tile));

        // Reading, checksumming and deflating half a megabyte is milliseconds of work, and on
        // the main thread it stalled every player's relay behind one client's download. A worker
        // prepares it; the RPCs go out from _Process, because an RPC sent off the main thread
        // never arrives (see the net notes).
        queue.Preparing++;
        var manifestOverride = assetKind switch   // read on the main thread
        {
            AssetKind.Landings => LandingsOverride,
            AssetKind.Places => PlacesOverride,
            AssetKind.HttpBase => TilesUrl is { } url ? System.Text.Encoding.UTF8.GetBytes(url) : null,
            // the Earth's leaves (a body other than 0 named by the tile's E, AssetStream.CubeSection: none served yet)
            AssetKind.LeafIndex => tile.E == 0 ? LeafIndexBytes : null,
            _ => ManifestOverride,
        };
        // the pyramid's index (#1656) is built off the main thread once (every heights entry read for its stamp): the
        // worker that prepares the answer waits for it
        // another body's (#1849) is asked with the body in the tile's E (AssetStream.CubeSection)
        var pyramidIndex = assetKind == AssetKind.PyramidIndex
            ? tile.E == 0 ? PyramidIndexTask : BodyIndexTask(tile.E) : null;
        var airports = AirportSites ?? System.Threading.Tasks.Task.FromResult<byte[]?>(null);
        if (assetKind == AssetKind.AirportSites) pyramidIndex = airports;
        var digestManifest = ManifestOverride;
        var digestLandings = LandingsOverride;
        var digestPlaces = PlacesOverride;
        System.Threading.Tasks.Task.Run(() => _prepared.Enqueue(assetKind == AssetKind.Digest
            ? PrepareDigest(peer, requestId, directory, digestManifest, digestLandings, digestPlaces, airports)
            : Prepare(peer, requestId, assetKind, path, pyramidIndex != null ? pyramidIndex.GetAwaiter().GetResult() : manifestOverride)));
    }

    /// <summary>
    /// Server, under <c>--frame earth</c> (#1655): the leaves it serves to clients that lack them (<see cref="AssetKind.Leaf"/>,
    /// <see cref="AssetKind.LeafIndex"/>), those on its own disk. Null: it serves none.
    /// </summary>
    public Terrain.Leaves.LeafStore? Leaves { get; set; }

    private byte[]? _leafIndexBytes;

    /// <summary>
    /// Server, under <c>--frame earth</c> (#1656): the globe's pyramid it serves (<see cref="AssetKind.Pyramid"/>,
    /// <see cref="AssetKind.PyramidIndex"/>), the tiles on its own disk only (every client has the shipped base). Null: none.
    /// Its index starts building as it is set.
    /// </summary>
    public Terrain.Leaves.PyramidSource? Pyramid
    {
        get => _pyramid;
        set
        {
            _pyramid = value;
            _pyramidIndex = value == null ? null : System.Threading.Tasks.Task.Run(() =>
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var index = Terrain.Leaves.PyramidIndex.Of(value);
                if (index.Count == 0) return null;
                var bytes = index.ToBytes();
                GD.Print($"[stream] pyramid index: {index.Count} tiles, {bytes.Length / 1024} KB, built in {clock.ElapsedMilliseconds} ms");
                return bytes;
            });
        }
    }

    private Terrain.Leaves.PyramidSource? _pyramid;
    private System.Threading.Tasks.Task<byte[]?>? _pyramidIndex;

    /// <summary>
    /// Server (#1849): another body's pyramid it serves, by the body's number (<c>BodyId</c>), the tiles on its own disk only
    /// (every client has the shipped base); its index starts building as it is set. The Earth's is <see cref="Pyramid"/>.
    /// </summary>
    public void ServeBody(int body, Terrain.Leaves.PyramidSource source)
    {
        lock (_bodies)
            _bodies[body] = (source, System.Threading.Tasks.Task.Run(() =>
            {
                var index = Terrain.Leaves.PyramidIndex.Of(source);
                // the tiles on this server's own disk: the shipped base every client has is not served
                if (index.Count == 0) return (byte[]?)null;
                var bytes = index.ToBytes();
                GD.Print($"[stream] body {body}'s pyramid index: {index.Count} tiles, {bytes.Length / 1024} KB");
                return bytes;
            }));
    }

    private readonly Dictionary<int, (Terrain.Leaves.PyramidSource Source, System.Threading.Tasks.Task<byte[]?> Index)> _bodies = new();

    private System.Threading.Tasks.Task<byte[]?> BodyIndexTask(int body)
    {
        lock (_bodies) return _bodies.TryGetValue(body, out var b) ? b.Index : System.Threading.Tasks.Task.FromResult<byte[]?>(null);
    }

    private Terrain.Leaves.PyramidSource? BodyPyramid(int body)
    {
        if (body == 0) return _pyramid;
        lock (_bodies) return _bodies.TryGetValue(body, out var b) ? b.Source : null;
    }
    private System.Threading.Tasks.Task<byte[]?> PyramidIndexTask => _pyramidIndex ?? System.Threading.Tasks.Task.FromResult<byte[]?>(null);

    /// <summary>The served leaves' index, built on the first ask; null with no leaves.</summary>
    private byte[]? LeafIndexBytes => Leaves is { Count: > 0 } leaves
        ? _leafIndexBytes ??= Terrain.Leaves.LeafIndex.Of(leaves).ToBytes()
        : null;

    /// <summary>
    /// A cube tile's asset by its key (#1655): a leaf's entry from the server's own bundles, whole (<paramref name="section"/>
    /// 0) or cut down to that one section. The pyramid's tiles (#1656) take the same request with their own kind; a kind
    /// this server does not serve by key is "missing". Metered and answered as <see cref="RequestAsset"/>.
    /// </summary>
    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false,
        TransferMode = MultiplayerPeer.TransferModeEnum.Reliable,
        TransferChannel = AssetStream.Channel)]
    private void RequestCubeAsset(uint requestId, int kind, int face, int level, int x, int y, int section)
    {
        if (!IsServing) return;

        long peer = Multiplayer.GetRemoteSenderId();
        var key = new CubeKey(face, level, x, y);
        var cubeKind = (AssetKind)kind;
        // the body rides in the section's high bits (AssetStream.CubeSection): the Earth's leaves, and every body's pyramid
        // this server has on its disk (#1849)
        (int body, section) = AssetStream.CubeSection.Unpack(section);
        var source = cubeKind == AssetKind.Pyramid ? BodyPyramid(body) : null;
        bool leaf = body == 0 && cubeKind == AssetKind.Leaf && key.IsValid && Leaves is { } l && l.IsLocal(key);
        bool pyramid = cubeKind == AssetKind.Pyramid && key.IsValid && section is >= 0 and <= Terrain.Leaves.PyramidSource.FeaturesSection && source != null && source.IsLocal(key);
        if (!leaf && !pyramid)
        {
            RpcId(peer, MethodName.AssetMissing, requestId, true);
            return;
        }

        var queue = GetQueue(peer);
        if (queue.Transfers.Count + queue.Preparing >= MaxQueuedPerPeer)
        {
            RpcId(peer, MethodName.AssetBusy, requestId);
            return;
        }

        queue.Preparing++;
        if (pyramid)
        {
            var served = source!;
            System.Threading.Tasks.Task.Run(() => _prepared.Enqueue(PreparePyramid(peer, requestId, served, key, section)));
        }
        else
        {
            var leaves = Leaves!;
            System.Threading.Tasks.Task.Run(() => _prepared.Enqueue(PrepareLeaf(peer, requestId, leaves, key, section)));
        }
    }

    /// <summary>A pyramid tile's heights (section 0), one month's colour (1-12) or its far features (13, #1657), as stored: all compressed already.</summary>
    private static Prepared PreparePyramid(long peer, uint requestId, Terrain.Leaves.PyramidSource source, CubeKey key, int section)
    {
        try
        {
            byte[]? payload = section switch
            {
                0 => source.HeightsBytes(key),
                Terrain.Leaves.PyramidSource.FeaturesSection => source.FeaturesEntry(key),
                _ => source.ColourEntry(key, section),
            };
            if (payload == null) return new Prepared(peer, requestId, null, 0, 0, false, Missing: true);
            return new Prepared(peer, requestId, payload, payload.Length, AssetStream.Crc32(payload), false, false);
        }
        catch (Exception e)
        {
            GD.PushWarning($"[stream] cannot read pyramid tile {key}: {e.Message}");
            return new Prepared(peer, requestId, null, 0, 0, false, Missing: false);
        }
    }

    /// <summary>A leaf's entry read off the bundle, cut to one section when asked, deflated as the files are.</summary>
    private static Prepared PrepareLeaf(long peer, uint requestId, Terrain.Leaves.LeafStore leaves, CubeKey key, int section)
    {
        try
        {
            if (leaves.LocalEntry(key) is not { } entry) return new Prepared(peer, requestId, null, 0, 0, false, Missing: true);
            byte[] payload = section == 0 ? entry : Terrain.Leaves.LeafStore.OneSection(entry, (LeafKind)section);
            uint crc = AssetStream.Crc32(payload);
            if (AssetStream.TryCompress(payload) is { } smaller)
                return new Prepared(peer, requestId, smaller, payload.Length, crc, true, false);
            return new Prepared(peer, requestId, payload, payload.Length, crc, false, false);
        }
        catch (Exception e)
        {
            GD.PushWarning($"[stream] cannot read leaf {key}: {e.Message}");
            return new Prepared(peer, requestId, null, 0, 0, false, Missing: false);
        }
    }

    private readonly System.Collections.Concurrent.ConcurrentQueue<Prepared> _prepared = new();

    private sealed record Prepared(long Peer, uint RequestId, byte[]? Wire, int RawLength, uint Crc, bool Compressed, bool Missing);

    /// <summary>The digest (#1380): hashes of the index as served and of every region file, small and never deflated.</summary>
    private static Prepared PrepareDigest(long peer, uint requestId, string directory, byte[]? manifestOverride, byte[]? landingsOverride,
        byte[]? placesOverride, System.Threading.Tasks.Task<byte[]?> airports)
    {
        try
        {
            int before = AssetDigest.Builds;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var built = AssetDigest.BuildCached(directory, manifestOverride, landingsOverride, placesOverride, airports.GetAwaiter().GetResult());
            if (AssetDigest.Builds != before) GD.Print($"[stream] join digest built in {clock.ElapsedMilliseconds} ms");
            else GD.Print($"[stream] join digest from the cache in {clock.Elapsed.TotalMilliseconds:F1} ms");
            if (built is not { } digest)
                return new Prepared(peer, requestId, null, 0, 0, false, Missing: true);
            byte[] payload = digest.ToBytes();
            return new Prepared(peer, requestId, payload, payload.Length, AssetStream.Crc32(payload), false, false);
        }
        catch (Exception e)
        {
            GD.PushWarning($"[stream] cannot hash {directory}: {e.Message}");
            return new Prepared(peer, requestId, null, 0, 0, false, Missing: false);
        }
    }

    private static Prepared Prepare(long peer, uint requestId, AssetKind kind, string path, byte[]? manifestOverride)
    {
        try
        {
            byte[] payload;
            if (kind is AssetKind.Manifest or AssetKind.Landings or AssetKind.Places or AssetKind.HttpBase or AssetKind.LeafIndex or AssetKind.PyramidIndex
                or AssetKind.AirportSites && manifestOverride is { } manifest)
                payload = manifest;
            else if (kind is AssetKind.HttpBase or AssetKind.LeafIndex or AssetKind.Leaf or AssetKind.PyramidIndex or AssetKind.Pyramid or AssetKind.AirportSites)
                return new Prepared(peer, requestId, null, 0, 0, false, Missing: true);
            else if (!System.IO.File.Exists(path))
                return new Prepared(peer, requestId, null, 0, 0, false, Missing: true);
            else payload = System.IO.File.ReadAllBytes(path);
            uint crc = AssetStream.Crc32(payload);
            if (!AssetStream.IsAlreadyCompressed(kind) && AssetStream.TryCompress(payload) is { } smaller)
                return new Prepared(peer, requestId, smaller, payload.Length, crc, true, false);
            return new Prepared(peer, requestId, payload, payload.Length, crc, false, false);
        }
        catch (Exception e)
        {
            GD.PushWarning($"[stream] cannot read {path}: {e.Message}");
            return new Prepared(peer, requestId, null, 0, 0, false, Missing: false);
        }
    }

    /// <summary>Main thread: announces what the workers finished and queues it for sending.</summary>
    private void DeliverPrepared()
    {
        while (_prepared.TryDequeue(out var p))
        {
            if (!_queues.TryGetValue(p.Peer, out var queue)) continue;   // left meanwhile
            queue.Preparing--;
            if (p.Wire == null)
            {
                if (p.Missing) RpcId(p.Peer, MethodName.AssetMissing, p.RequestId, true);
                else RpcId(p.Peer, MethodName.AssetBusy, p.RequestId);
                continue;
            }
            RpcId(p.Peer, MethodName.BeginAsset, p.RequestId, p.RawLength, p.Wire.Length, p.Crc, p.Compressed);
            queue.Transfers.Enqueue(new Transfer(p.RequestId, p.Wire));
        }
    }

    // ---- server -> client --------------------------------------------------------------

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false,
        TransferMode = MultiplayerPeer.TransferModeEnum.Reliable,
        TransferChannel = AssetStream.Channel)]
    private void BeginAsset(uint requestId, int rawLength, int wireLength, uint crc, bool compressed)
    {
        lock (_pending)
        {
            if (!_pending.TryGetValue(requestId, out var pending)) return;
            pending.Begin(rawLength, wireLength, crc, compressed);
        }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false,
        TransferMode = MultiplayerPeer.TransferModeEnum.Reliable,
        TransferChannel = AssetStream.Channel)]
    private void AssetFragment(uint requestId, byte[] data)
    {
        PendingRequest? pending;
        lock (_pending)
        {
            if (!_pending.TryGetValue(requestId, out pending)) return;
            if (!pending.Append(data)) return;      // not the last fragment yet
            _pending.Remove(requestId);
        }

        byte[]? result = pending.Finish();
        if (result is null)
        {
            GD.PushWarning(
                $"[stream] {pending.Kind} {pending.Label} failed its integrity check; discarded");
            // A corrupt payload is not the server saying "absent", so allow a retry.
            pending.Completion.TrySetResult(new AssetResult(null, false));
            return;
        }

        Received(pending.Kind, pending.Tile, result.Length);
        pending.Completion.TrySetResult(new AssetResult(result, false));
    }

    /// <summary>Counts a received file. Any thread: HTTP fetches complete on the pool.</summary>
    private void Received(AssetKind kind, TileId tile, int length)
    {
        Interlocked.Add(ref _bytesReceived, length);
        Interlocked.Increment(ref _filesReceived);
        long after = Interlocked.Add(ref _sessionBytes, length);
        if (after / TenMb != (after - length) / TenMb) GD.Print($"[stream] {after / (1024.0 * 1024):F0} MB received this session");
        AssetReceived?.Invoke(kind, tile, length);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false,
        TransferMode = MultiplayerPeer.TransferModeEnum.Reliable,
        TransferChannel = AssetStream.Channel)]
    private void AssetMissing(uint requestId, bool permanent) =>
        Fail(requestId, "not available on the server", permanent);

    /// <summary>The server has this file but is already saturated; ask again later.</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false,
        TransferMode = MultiplayerPeer.TransferModeEnum.Reliable,
        TransferChannel = AssetStream.Channel)]
    private void AssetBusy(uint requestId) =>
        Fail(requestId, "server busy, will retry", permanent: false);

    // ---- server pump --------------------------------------------------------------------

    private PeerQueue GetQueue(long peer)
    {
        if (!_queues.TryGetValue(peer, out var queue))
            _queues[peer] = queue = new PeerQueue();
        return queue;
    }

    /// <summary>Drops a disconnected peer's queued transfers.</summary>
    public void ForgetPeer(long peer) => _queues.Remove(peer);

    /// <summary>Transfers still queued for a peer, for the /stream diagnostic.</summary>
    public int QueuedTransfers(long peer) =>
        _queues.TryGetValue(peer, out var queue) ? queue.Transfers.Count : 0;

    public override void _Process(double delta)
    {
        RefreshReachability();

        if (IsServing)
        {
            DeliverPrepared();
            PumpServer(delta);
            return;
        }

        ExpireClientRequests();
    }

    private void PumpServer(double delta)
    {
        // Each peer gets its own budget, so one client pulling a city does not starve the
        // others. Budget carries over between frames but is capped, or a long pause would
        // bank enough credit to burst megabytes in a single frame.
        int perFrame = (int)(BytesPerSecondPerPeer * delta);

        foreach (var (peer, queue) in _queues)
        {
            queue.Budget = Math.Min(queue.Budget + perFrame, BytesPerSecondPerPeer / 2);

            while (queue.Budget > 0 && queue.Transfers.Count > 0)
            {
                var transfer = queue.Transfers.Peek();
                int remaining = transfer.Payload.Length - transfer.Offset;
                int size = Math.Min(AssetStream.FragmentBytes, remaining);

                // one reused buffer: the RPC marshals a copy synchronously, so nothing keeps it
                var slice = size == AssetStream.FragmentBytes ? (_fragment ??= new byte[size]) : new byte[size];
                Array.Copy(transfer.Payload, transfer.Offset, slice, 0, size);
                RpcId(peer, MethodName.AssetFragment, transfer.RequestId, slice);

                transfer.Offset += size;
                queue.Budget -= size;

                if (transfer.Offset >= transfer.Payload.Length) queue.Transfers.Dequeue();
            }
        }
    }

    /// <summary>Longer than any ordinary frame: a gap past it between two checks is a stall.</summary>
    private static readonly TimeSpan StallGap = TimeSpan.FromSeconds(1);
    private DateTime _lastExpiryCheck = DateTime.UtcNow;

    private void ExpireClientRequests()
    {
        // The request clock stops while this client's frames stall (#1032): replies that arrived
        // meanwhile wait in the queue until the next frame handles them (before this check), so
        // the stall is not the server's delay. A phone joining stalled for 18 and 65 s and wrote
        // off its terrain index, for the whole session.
        var now = DateTime.UtcNow;
        var gap = now - _lastExpiryCheck;
        _lastExpiryCheck = now;
        if (_pending.Count == 0) return;

        uint[] expired;
        lock (_pending)
        {
            if (gap > StallGap)
                foreach (var pending in _pending.Values) pending.StartedAt += gap;
            expired = _pending
                .Where(kv => now - kv.Value.StartedAt > RequestTimeout)
                .Select(kv => kv.Key)
                .ToArray();
        }

        foreach (uint id in expired) Fail(id, "timed out", permanent: false);
    }

    // ---- state holders --------------------------------------------------------------------

    private byte[]? _fragment;

    private sealed class PeerQueue
    {
        public Queue<Transfer> Transfers { get; } = new();
        public int Preparing { get; set; }
        public int Budget { get; set; }
    }

    private sealed class Transfer(uint requestId, byte[] payload)
    {
        public uint RequestId { get; } = requestId;
        public byte[] Payload { get; } = payload;
        public int Offset { get; set; }
    }

    private sealed class PendingRequest(AssetKind kind, TileId tile, string label, DateTime startedAt)
    {
        private byte[]? _buffer;
        private int _filled;
        private int _rawLength;
        private uint _crc;
        private bool _compressed;

        public AssetKind Kind { get; } = kind;
        public TileId Tile { get; } = tile;
        /// <summary>What was asked, for the log: a tile, or a cube key (#1655).</summary>
        public string Label { get; } = label;
        /// <summary>When the request went out (or was queued, until it does); moved on past a stall.</summary>
        public DateTime StartedAt { get; set; } = startedAt;

        public TaskCompletionSource<AssetResult> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Begin(int rawLength, int wireLength, uint crc, bool compressed)
        {
            _buffer = new byte[wireLength];
            _filled = 0;
            _rawLength = rawLength;
            _crc = crc;
            _compressed = compressed;
        }

        /// <summary>Appends a fragment. True once the last one has arrived.</summary>
        public bool Append(byte[] data)
        {
            // A fragment before its header means the two RPCs were reordered, which the
            // reliable ordered channel makes impossible — but treat it as fatal rather than
            // writing past the end of a null buffer.
            if (_buffer is null) return false;
            if (_filled + data.Length > _buffer.Length) return false;

            Array.Copy(data, 0, _buffer, _filled, data.Length);
            _filled += data.Length;
            return _filled >= _buffer.Length;
        }

        /// <summary>Decompresses and verifies. Null when the payload did not survive.</summary>
        public byte[]? Finish()
        {
            if (_buffer is null) return null;

            byte[] raw;
            try
            {
                raw = _compressed ? AssetStream.Decompress(_buffer, _rawLength) : _buffer;
            }
            catch (Exception e)
            {
                GD.PushWarning($"[stream] {Kind} {Label} failed to decompress: {e.Message}");
                return null;
            }

            if (raw.Length != _rawLength) return null;
            return AssetStream.Crc32(raw) == _crc ? raw : null;
        }
    }
}
