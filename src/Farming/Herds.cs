using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Farming;

/// <summary>
/// The cows on the pastures (#863, docs/notes/farming/cows.md), at <c>World/Herds</c> on the server
/// and on every client (RPCs route by path). Each peer puts the herds of the field tiles it holds
/// (<see cref="FarmField.TileReady"/>, <see cref="HerdPlan"/>), on the earth world those of its leaves (<see cref="LeafHerds"/>), and works every cow out for itself
/// from the shared simulation clock (<see cref="CowMotion"/>): nothing crosses the wire for a grazing
/// herd. A tractor beam is what changes that: the cows are the server's (the game's offline), so
/// only the authority registers them with <see cref="TractorBeams"/>, moves a lifted one and sends
/// where it is (<see cref="CowAir"/>, ~10 a second) and where it was let down (<see cref="CowDown"/>);
/// a cow let down walks back to its herd (or, set down far away, stays and grazes there). A
/// joining peer gets those overrides (<see cref="SendTo"/>). Drawn as two MultiMeshes a herd (bodies,
/// heads) by the client, in <c>Herds.Draw.cs</c>.
/// </summary>
public partial class Herds : Node3D, IOriginContainer
{
    public const string NodeName = "Herds";

    /// <summary>A cow set down further than this from its herd stays where it is, m.</summary>
    public const float LostBeyond = 150f;

    public static Herds? Instance { get; private set; }

    private readonly IWorldGround? _terrain;
    private readonly WorldOrigin _origin;
    private readonly bool _dedicated;

    /// <summary>Every herd this peer holds, by tile.</summary>
    private readonly Dictionary<TileId, List<Live>> _byTile = new();
    private readonly List<Live> _all = new();
    /// <summary>Cows a beam moved, by <see cref="Key"/>: kept apart from the herds, so a herd that loads after the news still has it.</summary>
    private readonly Dictionary<long, Override> _over = new();
    private readonly List<long> _settled = new();
    private int _staged;
    private double _sendIn;

    /// <summary>A cow's state away from its pure walk: in the air (held or let down), or set down at a point at a time.</summary>
    private struct Override
    {
        public bool Air;
        public double E, N;
        public float Alt, Yaw;
        public double Since;
        public float Distance;
        public bool Dirty;
    }

    /// <summary>One herd on this peer, its cows and (on a client) its drawing.</summary>
    private sealed class Live
    {
        public required Herd Plan;
        public required Cow[] Cows;
        public MultiMeshInstance3D? Bodies, Heads;
        public float[] Ground = [];
        public Vector2[] GroundAt = [];
        public float[] HeadPitch = [], HeadYaw = [];
        /// <summary>The bodies' and heads' instance transforms, 12 floats each, sent in one call a pose.</summary>
        public float[] BodyBuffer = [], HeadBuffer = [];
        public bool[] WasAir = [];
        /// <summary>Where a cow in the air is drawn: eased toward the server's ~10 updates a second.</summary>
        public Vector3[] AirAt = [];
        public float AnchorGround = float.NaN;
        /// <summary>The ground's version its heights were read at (<see cref="IWorldGround.Version"/>, #2031).</summary>
        public int GroundVersion = -1;
        /// <summary>The time its cows' walk is read from (<see cref="CowMotion.At"/> at now minus this): 0, or a staged herd's go (<see cref="Rewind"/>).</summary>
        public double Epoch;
    }

    public Herds(IWorldGround? chunks, WorldOrigin origin, bool dedicated)
    {
        Name = NodeName;
        _terrain = chunks;
        _origin = origin;
        _dedicated = dedicated;
    }

    public Herds() : this(null, WorldOrigin.SwissDefault(), false) { }

    public static Herds Create(Node world, IWorldGround? chunks, WorldOrigin origin, bool dedicated)
    {
        var herds = new Herds(chunks, origin, dedicated);
        world.AddChild(herds);
        return herds;
    }

    public override void _EnterTree()
    {
        Instance = this;
        FarmField.TileReady += OnTileReady;
        FarmField.TileNoFields += OnTileNoFields;
        FarmField.TileGone += OnFieldGone;
        if (_terrain == null) return;
        _terrain.TileEntered += OnGroundEntered;
        _terrain.TileUnloaded += OnGroundUnloaded;
        _terrain.TerrainReplaced += OnGroundReplaced;
    }

    public override void _ExitTree()
    {
        World.AirportSites.Came -= OnAirportsCame;
        FarmField.TileReady -= OnTileReady;
        FarmField.TileNoFields -= OnTileNoFields;
        FarmField.TileGone -= OnFieldGone;
        if (_terrain != null)
        {
            _terrain.TileEntered -= OnGroundEntered;
            _terrain.TileUnloaded -= OnGroundUnloaded;
            _terrain.TerrainReplaced -= OnGroundReplaced;
        }
        foreach (var h in _all) foreach (var c in h.Cows) TractorBeams.Unregister(c);
        if (Instance == this) Instance = null;
    }

    public override void _Ready()
    {
        // the tiles the farm already held before this node was there
        if (FarmField.Instance is { } farm)
            foreach (var tile in farm.LoadedData) OnTileReady(tile);
        // and the earth leaves the ground already held
        if (_terrain != null)
            foreach (var tile in _terrain.LoadedLeaves) OnGroundEntered(tile);
        if (!_dedicated) ReadyDraw();
        World.AirportSites.Came += OnAirportsCame;
        LoadAirfields();
    }

    // ---- no herd inside an aerodrome's fence (#2607) ---------------------------------------------

    private List<(AirportSite Site, EnuFrame Frame)> _airfields = [];

    /// <summary>A client's networks come from its server, maybe after its herds; raised on any thread.</summary>
    private void OnAirportsCame(IReadOnlyList<AirportSite> sites) => Callable.From(LoadAirfields).CallDeferred();

    private async void LoadAirfields()
    {
        var source = _terrain?.Content;
        var sites = await Task.Run(() => World.AirportSites.LoadAsync(source));
        if (!IsInstanceValid(this) || !IsInsideTree()) return;
        _airfields = sites.Where(s => s.Boundary.Outer.Count > 2).Select(s => (s, s.Frame())).ToList();
        if (_airfields.Count == 0) return;
        // the herds that were there before the networks came
        foreach (var list in _byTile.Values)
            for (int i = list.Count - 1; i >= 0; i--)
                if (OnAirfield(list[i].Plan)) { Remove(list[i]); list.RemoveAt(i); }
    }

    /// <summary>The middle of a herd's ground, at a height.</summary>
    private static GlobalPos PlaceOf(Herd plan, double alt) => GlobalPos.FromLv95(plan.E, plan.N, alt);

    /// <summary>A herd on an airport's own ground. Staged ones are the director's; the others keep their numbers, which name the cows on the wire.</summary>
    private bool OnAirfield(Herd plan)
    {
        if (_airfields.Count == 0 || plan.Staged) return false;
        var at = PlaceOf(plan, 0).ToEcef();
        foreach (var (site, frame) in _airfields)
        {
            var (x, y, z) = frame.ToLocal(at);
            // the other side of the world is no neighbour: its flat place would be anywhere
            if (Math.Abs(y) < 5000 && SiteGeometry.Contains(site.Boundary, new SitePoint(x, -z))) return true;
        }
        return false;
    }

    // ---- who decides -----------------------------------------------------------------------------

    /// <summary>This peer moves the cows: the server, or the game offline.</summary>
    public bool Authority => _dedicated || !NetLink.Online(this);

    /// <summary>The shared simulation clock, seconds: what every peer walks the cows by.</summary>
    public static double Now => SimClock.SimAt(ClockSync.ServerNow);

    /// <summary>A staged herd's cow: negative, so it never names a cow on the wire.</summary>
    private static long StagedKey(int handle, int cow) => long.MinValue + ((long)handle << 8) + cow;

    // ---- herds in and out ------------------------------------------------------------------------

    /// <summary>
    /// The earth world: herds are planned leaf by leaf from what the leaf itself holds (<see cref="LeafHerds"/>, #3279), never
    /// from the farm's LV95 tiles. Those lie elsewhere than the leaves' data, and outside Switzerland they are generated land.
    /// </summary>
    private bool OnLeaves => _terrain?.Content is Terrain.Leaves.StandInChunkSource;

    private void OnTileReady(FieldTile tile) => PlanTile(tile.Id, tile);

    /// <summary>A tile with no farm layer: its herds from the land cover (<see cref="HerdPlan.FromLand"/>).</summary>
    private void OnTileNoFields(TileId id) => PlanTile(id, null);

    private void PlanTile(TileId id, FieldTile? fields)
    {
        if (OnLeaves || _terrain?.Content is not { } source) return;
        Plan(id, async () =>
        {
            var cover = await source.LoadCoverAsync(id).ConfigureAwait(false);
            var buildings = await source.LoadBuildingsAsync(id).ConfigureAwait(false);
            var roads = await source.LoadRoadsAsync(id).ConfigureAwait(false);
            var grid = fields == null ? await source.LoadChunkAsync(id).ConfigureAwait(false) : null;
            return HerdPlan.OnTile(id, fields, cover, buildings, roads, grid is { Stride: 1 } ? grid : null);
        });
    }

    private void OnGroundEntered(GroundTile tile)
    {
        if (!tile.IsLeaf || _terrain?.Content is not Terrain.Leaves.StandInChunkSource source) return;
        var id = _terrain.ContentName(tile);
        Plan(id, async () => await source.LeafAsync(id).ConfigureAwait(false) is var (leaf, stand) ? LeafHerds.For(leaf, stand) : []);
    }

    private void OnGroundUnloaded(GroundTile tile)
    {
        if (tile.IsLeaf && _terrain != null) OnTileGone(_terrain.ContentName(tile));
    }

    /// <summary>Leaves read again (the region's in place of the fill): their herds are planned again.</summary>
    private void OnGroundReplaced(Func<GroundTile, bool>? which)
    {
        if (_terrain == null || !OnLeaves) return;
        foreach (var tile in _terrain.LoadedLeaves.Where(t => which == null || which(t)).ToList())
        {
            OnTileGone(_terrain.ContentName(tile));
            OnGroundEntered(tile);
        }
    }

    private void OnFieldGone(TileId id)
    {
        if (!OnLeaves) OnTileGone(id);
    }

    /// <summary>Plans a tile's herds on a worker; <see cref="TakePlanned"/> puts them in.</summary>
    private void Plan(TileId id, Func<Task<List<Herd>>> plan)
    {
        if (_byTile.ContainsKey(id) || _pending.ContainsKey(id)) return;
        int ticket = ++_ticket;
        _pending[id] = ticket;
        Task.Run(async () =>
        {
            List<Herd> herds = [];
            try { herds = await plan().ConfigureAwait(false); }
            catch (Exception e) { GD.PushWarning($"[herds] {id}: {e.Message}"); }
            _planned.Enqueue((id, ticket, herds));
        });
    }

    /// <summary>The tiles being planned, each with the ticket of the plan awaited: one that left and came back takes its last plan only.</summary>
    private readonly Dictionary<TileId, int> _pending = new();
    private int _ticket;
    private readonly System.Collections.Concurrent.ConcurrentQueue<(TileId Id, int Ticket, List<Herd> Herds)> _planned = new();

    /// <summary>Main thread: the herds worked out, put in if their tile is still held.</summary>
    private void TakePlanned()
    {
        while (_planned.TryDequeue(out var done))
        {
            if (!_pending.TryGetValue(done.Id, out int ticket) || ticket != done.Ticket) continue;
            _pending.Remove(done.Id);
            var list = new List<Live>();
            foreach (var plan in done.Herds)
                if (!OnAirfield(plan)) list.Add(Add(plan));
            _byTile[done.Id] = list;
            if (list.Count > 0) GD.Print($"[herds] {Terrain.Leaves.LeafTileName.FileStem(done.Id)}: {list.Count} herd(s)");
        }
    }

    private void OnTileGone(TileId id)
    {
        _pending.Remove(id);
        if (!_byTile.Remove(id, out var list)) return;
        foreach (var h in list) Remove(h);
    }

    private Live Add(Herd plan)
    {
        var live = new Live { Plan = plan, Cows = new Cow[plan.Count] };
        for (int i = 0; i < plan.Count; i++)
        {
            live.Cows[i] = new Cow(this, live, i, plan.Staged ? StagedKey(-plan.Index - 1, i) : HerdPlan.Key(plan.Tile, plan.Index, i));
            if (Authority) TractorBeams.Register(live.Cows[i]);
        }
        _all.Add(live);
        return live;
    }

    private void Remove(Live h)
    {
        foreach (var c in h.Cows)
        {
            TractorBeams.Unregister(c);
            // one held when its herd goes: it is set down where it is, not left hanging
            if (Authority && _over.TryGetValue(c.Key, out var o) && o.Air) Settle(c, o);
        }
        _all.Remove(h);
        h.Bodies?.QueueFree();
        h.Heads?.QueueFree();
    }

    /// <summary>
    /// The trailer director's herd (#866): <paramref name="count"/> cows of <paramref name="breed"/>
    /// grazing round an LV95 point, on this peer only, until <see cref="Unstage"/>. Returns its handle.
    /// <paramref name="seed"/> places and moves its cows; by default the run's staging count's, so a
    /// film passes one of its own (the shot's, #924): the same herd whatever was staged before.
    /// </summary>
    public int Stage(double e, double n, int count, CowBreed breed = CowBreed.Brown, float radius = 18f, uint? seed = null)
    {
        int index = _staged++;
        var plan = HerdPlan.Staged(index, e, n, Math.Clamp(count, 1, 40), breed, radius, seed ?? (uint)(index * 7 + 3));
        var id = StagedKey(index);
        _byTile[id] = new List<Live> { Add(plan) };
        return index;
    }

    /// <summary>
    /// A staged herd's walk from its start again, from now (#924): the cows stand where they stood at
    /// time 0 whatever the clock read when it was staged, so a film's shot shows the same grazing
    /// however long its ground took to stream in. The director calls it as its actors are let go.
    /// </summary>
    public void Rewind(int handle)
    {
        if (_byTile.TryGetValue(StagedKey(handle), out var list))
            foreach (var h in list) h.Epoch = Now;
    }

    /// <summary>The cows within <paramref name="radius"/> of a world point, into a reused list (the camera's fauna page, #1227).</summary>
    public void CowsNear(Vector3 at, float radius, List<Vector3> into)
    {
        into.Clear();
        foreach (var live in _all)
            foreach (var cow in live.Cows)
            {
                var p = cow.BeamPosition;
                if (p.DistanceSquaredTo(at) <= radius * radius) into.Add(p);
            }
    }

    /// <summary>A staged herd's cows where they are now, LV95 and compass yaw (rad), for the director's track dump.</summary>
    public IEnumerable<(double E, double N, float Alt, float Yaw)> StagedCows(int handle)
    {
        if (!_byTile.TryGetValue(StagedKey(handle), out var list)) yield break;
        double now = Now;
        foreach (var h in list)
            for (int i = 0; i < h.Cows.Length; i++)
            {
                var (e, n, alt, yaw, _, _) = Where(h, i, now);
                yield return (e, n, alt, yaw);
            }
    }

    /// <summary>The key a staged herd is filed under: a tile no map has (never a neighbour of a real one).</summary>
    private static TileId StagedKey(int handle)
    {
        int e = int.MinValue + handle;
        return new TileId(e, 0);
    }

    /// <summary>Takes a staged herd away again.</summary>
    public void Unstage(int handle) => OnTileGone(StagedKey(handle));

    /// <summary>Every herd's anchor and count, for probes and bots (LV95).</summary>
    public IEnumerable<Herd> All => _all.Select(h => h.Plan);

    // ---- where a cow is --------------------------------------------------------------------------

    /// <summary>
    /// One cow now: LV95 E/N, its height above the sea if it is off the ground (NaN on it), the Godot
    /// yaw it faces, its head (0 up .. 1 grazing) and gait. Every peer the same, from the clock and
    /// the overrides it was told.
    /// </summary>
    private (double E, double N, float Alt, float Yaw, float Head, float Gait) Where(Live h, int i, double now)
    {
        var plan = h.Plan;
        var pure = CowMotion.At(plan, i, now - h.Epoch);
        double pe = plan.E + pure.Offset.X, pn = plan.N + pure.Offset.Y;
        long key = h.Cows[i].Key;
        if (!_over.TryGetValue(key, out var o)) return (pe, pn, float.NaN, pure.Yaw, pure.Head, pure.Gait);
        if (o.Air) return (o.E, o.N, o.Alt, o.Yaw, 0f, 0f);
        // set down: walks back to where its herd would have it, or (far away) grazes where it is
        if (o.Distance > LostBeyond) return (o.E, o.N, float.NaN, o.Yaw, 1f, 0f);
        float w = Mathf.Clamp((float)((now - o.Since) * CowMotion.WalkSpeed / Math.Max(o.Distance, 0.5f)), 0f, 1f);
        double e = o.E + (pe - o.E) * w, n = o.N + (pn - o.N) * w;
        float yaw = w < 1f ? CowMotion.YawOf(new Vector2((float)(pe - o.E), (float)(pn - o.N))) : pure.Yaw;
        return (e, n, float.NaN, yaw, w < 1f ? 0.15f : pure.Head, w < 1f ? 1f : pure.Gait);
    }

    /// <summary>The ground's version (<see cref="IWorldGround.Version"/>): a cached height is read again once it moves (#2031).</summary>
    private int GroundVersion => _terrain?.Version ?? 0;

    /// <summary>The terrain's height at an LV95 point on this peer, NaN where it is not loaded.</summary>
    /// <summary>The ground under a herd's place, or <paramref name="offset"/> metres from it (east, north on its tile's grid).</summary>
    private float GroundAt(Herd plan, Vector2 offset = default) => GroundAt(plan.E + offset.X, plan.N + offset.Y);

    private float GroundAt(double e, double n)
    {
        if (_terrain == null) return float.NaN;
        var at = _origin.ToWorld(e, n, 0);
        if (!_dedicated && _terrain.TryGetSurface(at, out float s)) return s;
        return _terrain.TryGetHeight(at, out float h) ? h : float.NaN;
    }

    // ---- the authority: beams, and what it sends -------------------------------------------------

    /// <summary>One cow as the tractor beam sees it (registered on the authority only).</summary>
    private sealed class Cow : IBeamable
    {
        private readonly Herds _owner;
        private readonly Live _herd;
        private readonly int _index;
        public readonly long Key;
        private float _ground = float.NaN;
        private double _groundE = double.NaN, _groundN;
        private int _groundVersion = -1;

        public Cow(Herds owner, Live herd, int index, long key)
        {
            _owner = owner;
            _herd = herd;
            _index = index;
            Key = key;
        }

        public int Index => _index;
        public Live Herd => _herd;

        private float Ground(double e, double n)
        {
            int version = _owner.GroundVersion;
            if (Math.Abs(e - _groundE) > 0.5 || Math.Abs(n - _groundN) > 0.5 || float.IsNaN(_ground) || version != _groundVersion)
            {
                _groundVersion = version;
                _ground = _owner.GroundAt(e, n);
                _groundE = e;
                _groundN = n;
            }
            return _ground;
        }

        public Vector3 BeamPosition
        {
            get
            {
                var (e, n, alt, _, _, _) = _owner.Where(_herd, _index, Now);
                if (float.IsNaN(alt)) alt = Ground(e, n);
                if (float.IsNaN(alt)) return new Vector3(0, -1e6f, 0);   // no ground here yet: out of every beam
                return _owner._origin.ToWorld(e, n, alt + 1.0f);
            }
        }

        public bool BeamMovable => _owner.Authority && _owner.IsInsideTree();

        public bool BeamGrounded
        {
            get
            {
                if (!_owner._over.TryGetValue(Key, out var o) || !o.Air) return true;
                float g = Ground(o.E, o.N);
                return float.IsNaN(g) || o.Alt <= g + 0.02f;
            }
        }

        public void BeamMove(Vector3 velocity, float dt)
        {
            if (!_owner._over.TryGetValue(Key, out var o) || !o.Air)
            {
                var (e, n, alt, yaw, _, _) = _owner.Where(_herd, _index, Now);
                if (float.IsNaN(alt)) alt = Ground(e, n);
                o = new Override { Air = true, E = e, N = n, Alt = alt, Yaw = yaw, Since = Now };
                GD.Print($"[herds] cow {_herd.Plan.Tile}/{_herd.Plan.Index}/{_index} lifted at LV95 {e:F1}/{n:F1}");
            }
            // the beam pulls in the world's axes; the record is on the LV95 grid, turned against them far from Switzerland
            var pull = _owner._origin.Frame.GridOfWorld(BeamPosition, velocity);
            o.E += pull.X * dt;
            o.N -= pull.Z * dt;
            o.Alt += velocity.Y * dt;
            float g = Ground(o.E, o.N);
            if (!float.IsNaN(g) && o.Alt < g) o.Alt = g;
            // it turns slowly as it rises, the way things do in a beam
            o.Yaw += 0.8f * dt;
            o.Dirty = true;
            _owner._over[Key] = o;
        }

        public void BeamRelease()
        {
            if (_owner._over.TryGetValue(Key, out var o) && o.Air) _owner.Settle(this, o);
        }
    }

    /// <summary>Authority: a cow let down at its override's point; every peer told.</summary>
    private void Settle(Cow cow, Override o)
    {
        var plan = cow.Herd.Plan;
        double now = Now;
        var pure = CowMotion.At(plan, cow.Index, now - cow.Herd.Epoch);
        var down = new Override
        {
            Air = false, E = o.E, N = o.N, Alt = o.Alt, Yaw = o.Yaw, Since = now,
            Distance = (float)GlobalPos.HorizontalDistance(plan.E + pure.Offset.X, plan.N + pure.Offset.Y, o.E, o.N),
        };
        _over[cow.Key] = down;
        GD.Print($"[herds] cow {plan.Tile}/{plan.Index}/{cow.Index} set down at LV95 {o.E:F1}/{o.N:F1}, {down.Distance:F0} m from its herd");
        if (!plan.Staged && NetLink.Online(this) && Multiplayer.IsServer())
        {
            var (x, y, z, trueYaw) = WireOf(o);
            Rpc(MethodName.CowDown, cow.Key, x, y, z, trueYaw, now, down.Distance);
        }
    }

    /// <summary>A cow's override on the wire (#1503): ECEF and a heading from true north at the place (the record's yaw is grid north).</summary>
    private static (double X, double Y, double Z, float Yaw) WireOf(Override o)
    {
        var at = GlobalPos.FromLv95(o.E, o.N, o.Alt);
        var (x, y, z) = at.ToWire();
        return (x, y, z, Lv95Grid.TrueYaw(at, o.Yaw));
    }

    // ---- --herdlog (tools/herdnetcheck.sh) ---------------------------------------------------------

    /// <summary><c>--herdlog</c>: every 5 s of the shared clock, where the first cow of each herd held stands right now and its breed, to compare between peers.</summary>
    private static readonly bool Log = CmdArgs.Has("--herdlog");
    private long _logged;

    private void LogHerds()
    {
        double now = Now;
        long tick = (long)(now / 5);
        if (tick == _logged) return;
        _logged = tick;
        foreach (var h in _all)
        {
            var (e, n, _, _, _, _) = Where(h, 0, now);
            var g = GlobalPos.FromLv95(e, n, 0).Geodetic;
            GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"[herdlog] {tick * 5} {h.Cows[0].Key:X} {h.Cows.Length} {g.LatDeg:F7} {g.LonDeg:F7} {h.Plan.Breed}"));
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!_planned.IsEmpty) TakePlanned();
        if (Log) LogHerds();
        // a cow back with its herd needs no override any more (both sides drop it by the same rule)
        if (_over.Count == 0) return;
        double now = Now;
        _settled.Clear();
        foreach (var (key, o) in _over)
            if (!o.Air && o.Distance <= LostBeyond && (now - o.Since) * CowMotion.WalkSpeed > o.Distance + 1f) _settled.Add(key);
        foreach (var key in _settled) _over.Remove(key);

        if (!Authority || !NetLink.Online(this) || !Multiplayer.IsServer()) return;
        _sendIn -= delta;
        if (_sendIn > 0) return;
        _sendIn = 0.1;
        _settled.Clear();
        foreach (var (key, o) in _over)
            if (o.Air && o.Dirty && key >= 0) _settled.Add(key);
        foreach (var key in _settled)
        {
            var o = _over[key];
            o.Dirty = false;
            _over[key] = o;
            var (x, y, z, trueYaw) = WireOf(o);
            Rpc(MethodName.CowAir, key, x, y, z, trueYaw);
        }
    }

    // ---- the wire --------------------------------------------------------------------------------

    /// <summary>Server: a joining peer gets every cow a beam has moved and that is not home yet.</summary>
    public void SendTo(long peer)
    {
        if (!NetLink.Online(this) || !Multiplayer.IsServer()) return;
        foreach (var (key, o) in _over)
        {
            if (key < 0) continue;
            var (x, y, z, trueYaw) = WireOf(o);
            if (o.Air) RpcId(peer, MethodName.CowAirSync, key, x, y, z, trueYaw);
            else RpcId(peer, MethodName.CowDown, key, x, y, z, trueYaw, o.Since, o.Distance);
        }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered)]
    private void CowAir(long key, double x, double y, double z, float trueYaw) => TakeAir(key, x, y, z, trueYaw);

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void CowAirSync(long key, double x, double y, double z, float trueYaw) => TakeAir(key, x, y, z, trueYaw);

    private void TakeAir(long key, double x, double y, double z, float trueYaw)
    {
        if (Authority) return;
        var at = GlobalPos.FromWire(x, y, z);
        _over.TryGetValue(key, out var o);
        if (!o.Air) GD.Print($"[herds] server: cow {key:X} in a beam");
        _over[key] = new Override { Air = true, E = at.Lv95.E, N = at.Lv95.N, Alt = (float)at.Alt, Yaw = Lv95Grid.GridYaw(at, trueYaw), Since = o.Air ? o.Since : Now };
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void CowDown(long key, double x, double y, double z, float trueYaw, double since, float distance)
    {
        if (Authority) return;
        var at = GlobalPos.FromWire(x, y, z);
        GD.Print($"[herds] server: cow {key:X} set down at LV95 {at.Lv95.E:F1}/{at.Lv95.N:F1}");
        _over[key] = new Override { Air = false, E = at.Lv95.E, N = at.Lv95.N, Alt = (float)at.Alt, Yaw = Lv95Grid.GridYaw(at, trueYaw), Since = since, Distance = distance };
    }

    // ---- probes ------------------------------------------------------------------------------------

    /// <summary>Cows off the ground now on this peer (held or being let down).</summary>
    public int InAir => _over.Values.Count(o => o.Air);

    /// <summary>The cow highest above its ground on this peer now: its key and that height (probes), or null.</summary>
    public (long Key, float Lift)? Lifted()
    {
        (long, float)? best = null;
        foreach (var (key, o) in _over)
            if (o.Air && GroundAt(o.E, o.N) is var g && !float.IsNaN(g) && (best == null || o.Alt - g > best.Value.Item2))
                best = (key, o.Alt - g);
        return best;
    }

    /// <summary>Probes: the cow nearest a world point as the beam sees it, and whether this peer moves it.</summary>
    public string Describe(Vector3 near)
    {
        Cow? best = null;
        float d = float.MaxValue;
        foreach (var h in _all)
            foreach (var c in h.Cows)
                if (c.BeamPosition.DistanceTo(near) is var dd && dd < d) { d = dd; best = c; }
        return best == null ? "no cow" : FormattableString.Invariant(
            $"cow at {best.BeamPosition} ({d:F1} m off), movable {best.BeamMovable}, authority {Authority}, herds {_all.Count}");
    }

    /// <summary>The highest a cow is above its ground on this peer, m (0 if none is up).</summary>
    public float HighestLift()
    {
        float best = 0f;
        foreach (var o in _over.Values)
            if (o.Air && GroundAt(o.E, o.N) is var g && !float.IsNaN(g)) best = Mathf.Max(best, o.Alt - g);
        return best;
    }

    /// <summary>
    /// The cow of a non-staged herd nearest an LV95 point within <paramref name="within"/> m, at the
    /// moment <paramref name="at"/> (the sightings aim an abduction at it): its LV95 point then.
    /// </summary>
    public (double E, double N, float Ground)? CowNear(double e, double n, float within, double at) =>
        CowNear(GlobalPos.FromLv95(e, n, 0), within, at);

    /// <summary><see cref="CowNear(double, double, float, double)"/> from a position.</summary>
    public (double E, double N, float Ground)? CowNear(GlobalPos near, float within, double at)
    {
        (double E, double N, float Ground)? best = null;
        double bestD = within * within;
        foreach (var h in _all)
        {
            if (h.Plan.Staged) continue;
            var (he, hn, _) = near.OffsetTo(PlaceOf(h.Plan, near.Alt));
            if (he * he + hn * hn > (within + 60) * (within + 60)) continue;
            for (int i = 0; i < h.Cows.Length; i++)
            {
                if (_over.ContainsKey(h.Cows[i].Key)) continue;
                var (ce, cn, _, _, _, _) = Where(h, i, at);
                double d = near.HorizontalDistanceSquaredTo(GlobalPos.FromLv95(ce, cn, near.Alt));
                if (d >= bestD) continue;
                float g = GroundAt(ce, cn);
                if (float.IsNaN(g)) continue;
                bestD = d;
                best = (ce, cn, g);
            }
        }
        return best;
    }
}
