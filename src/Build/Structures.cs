using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;

namespace UnitSport.Build;

/// <summary>
/// One structure: a grid with an LV95 origin (the corner of cell 0,0,0) and a yaw, and the pieces
/// on it. LV95 + altitude, like <see cref="PlacedObject"/>, so it survives a rebase and a restart.
/// <see cref="Match"/>: built during a Battle Royale match, kept in memory only and cleared after it.
/// </summary>
public sealed class Structure
{
    public long Id;
    public double E, N, Altitude;
    public float Yaw;
    public string Owner = "";
    /// <summary>The owner's name when it was last seen (#1359): only a fallback for an id that no longer resolves.</summary>
    public string OwnerName = "";
    public bool Match;
    public readonly Dictionary<Slot, Placed> Pieces = new();

    /// <summary>Where it stands in <paramref name="origin"/>'s world; <see cref="Yaw"/> is a record's (GlobalPos's axes, as saved; the world's in a flat frame).</summary>
    public Transform3D WorldTransform(WorldOrigin origin) => new(new Basis(Vector3.Up, origin.Frame.WorldYawOfGrid(At, Yaw)), origin.ToWorld(At));

    /// <summary>Where its corner is, as a place: what is saved and sent (#1503).</summary>
    public GlobalPos At => GlobalPos.FromLv95(E, N, Altitude);

    /// <summary>
    /// Changes (to a number nobody else has) whenever a piece is added or taken: what a cache of anything computed
    /// from the pieces keys on (the hammer's ghost, #2429). Only <c>Structures</c> changes <see cref="Pieces"/>.
    /// </summary>
    public int Rev { get; private set; } = Fresh();
    private static int _rev;
    private static int Fresh() => System.Threading.Interlocked.Increment(ref _rev);
    public void Touch() => Rev = Fresh();

    private IReadOnlyCollection<Piece>? _grid;
    private int _gridRev = -1;

    /// <summary>The pieces as a list, built again only when they changed (aim reads it every frame).</summary>
    public IReadOnlyCollection<Piece> Grid
    {
        get
        {
            if (_gridRev != Rev || _grid == null) { _grid = Pieces.Values.Select(p => p.Piece).ToList(); _gridRev = Rev; }
            return _grid;
        }
    }
}

/// <summary>A piece as placed: who built it, the damage it has taken, and when (server clock) it went up.</summary>
public sealed class Placed
{
    public Piece Piece;
    public string Owner = "";
    public string OwnerName = "";
    public float Damage;
    public double BuiltAt;

    public float Hp(double now) => BuildGrid.GrownHp(Piece.Kind, Piece.Material, now - BuiltAt) - Damage;
}

/// <summary>
/// Player-built structures (#274) at <c>World/Structures</c> on the server and every client (RPCs
/// route by path), on the <see cref="PlacedObjects"/> model: the server owns the list and checks
/// every request (reach, slot free, it stands up: <see cref="BuildGrid"/>), then tells every peer.
/// A joining peer gets everything. Free-roam structures are saved to <c>user://structures/server.json</c>
/// (offline: <c>offline.json</c>); match ones are kept in memory and cleared when the match is over.
///
/// <para>
/// Damage: a shooter's own trace finds a piece first (<see cref="BuildTool.TryHit"/>) and sends the
/// damage; the server caps it, checks who may damage what (the owner in free roam, anyone with
/// <c>/pvp on</c> or in a match), and on a broken piece removes it and everything it held up.
/// Docs: <c>docs/notes/build/building.md</c>.
/// </para>
/// </summary>
public partial class Structures : Node
{
    public const string NodeName = "Structures";
    public const string StructureMeta = "structure_id", SlotMeta = "structure_slot";

    /// <summary>How far from the builder's body a piece's centre may be (server check; the client aims within less).</summary>
    public const float Reach = 9f;
    /// <summary>Grid cells a structure may reach from its origin, either way, and storeys up and down.</summary>
    private const int MaxCells = 48, MinStorey = -4, MaxStorey = 24;

    public static Structures? Instance { get; private set; }

    /// <summary>Server: the display name of a peer (set from the chat); only the fallback when no <see cref="PlayerIds"/> runs (#1359).</summary>
    public Func<long, string>? NameOf { get; set; }
    /// <summary>Server: whether a peer is a living entrant of a running match (BrManager.Playing).</summary>
    public Func<long, bool>? InMatch { get; set; }
    /// <summary>Server: whether a match is running, so its structures stay (BrState.Running).</summary>
    public Func<bool>? MatchRunning { get; set; }
    /// <summary>Server: the terrain height under a world point, when this server holds that terrain.</summary>
    public Func<Vector3, float?>? GroundAt { get; set; }
    /// <summary>
    /// Server: a match piece broke (or fell): where, and the share of its materials left in the rubble
    /// (<see cref="RubbleShare"/>). The Battle Royale turns it into a pile to loot (#276).
    /// </summary>
    public Action<Vector3, List<ItemStack>>? Rubble { get; set; }
    public const float RubbleShare = 0.4f;

    /// <summary>
    /// Client: the name the server calls this player, which is what the pieces carry as their owner (the server deduplicates and
    /// sanitises the name asked for), or "local" offline, where every piece is. Null while it is not known yet: take-back mode (#2434)
    /// then leaves the decision to the server.
    /// </summary>
    public string? MyName =>
        !Online ? "local" : GetParent()?.GetNodeOrNull<ChatManager>(ChatManager.NodeName) is { } chat
        && chat.TagNames.TryGetValue(Multiplayer.GetUniqueId(), out var name) ? name : null;

    public IReadOnlyDictionary<long, Structure> All => _structures;
    /// <summary>What is drawn of them (null on a server).</summary>
    public StructureVisuals? Visuals => _visuals;
    public WorldOrigin Origin => _origin;

    /// <summary>A piece went up, came down or changed (client): the build tool redraws its ghost from this.</summary>
    public event Action? Changed;

    private bool _server, _networked;
    private WorldOrigin _origin = null!;
    private string _storePath = "";
    private long _nextId = 1;
    private readonly Dictionary<long, Structure> _structures = new();
    private readonly Dictionary<int, Action<string?>> _pending = new();
    private int _nextRequest = 1;
    private StructureVisuals? _visuals;
    private double _sinceSweep;

    /// <summary>
    /// What the town paving's grade (#2673) moved the ground under a place (null: no leaf there, nothing moved); null in the
    /// flat world. A save from before the grade is moved with it once, on load (<see cref="FollowGrade"/>).
    /// </summary>
    private Func<GlobalPos, float?>? _pavingLift;

    /// <summary>Whether the structures as held stand on the graded paving (#2673): saved, so a save is moved with it once.</summary>
    private bool _pavingGraded;

    public static Structures Create(Node world, WorldOrigin origin, bool server, bool networked = false, Func<GlobalPos, float?>? pavingLift = null)
    {
        var s = new Structures { Name = NodeName, _server = server, _origin = origin, _networked = networked, _pavingLift = pavingLift, _pavingGraded = PavingSaves.GradedAfter(false, pavingLift != null) };
        world.AddChild(s);
        if (!server) Instance = s;
        return s;
    }

    public override void _Ready()
    {
        if (!_server)
        {
            _visuals = new StructureVisuals(this) { Name = "Visuals" };
            AddChild(_visuals);
            Multiplayer.ServerDisconnected += FailPending;
        }
        if (_server) Load("user://structures/server.json");
        else if (!_networked) Load("user://structures/offline.json");
    }

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
        if (_claim != null && PlayerIds.Server is { } ids) ids.Identified -= _claim;
        _claim = null;
    }

    private bool Online => Multiplayer.MultiplayerPeer is { } peer and not OfflineMultiplayerPeer
        && peer.GetConnectionStatus() == MultiplayerPeer.ConnectionStatus.Connected;

    /// <summary>
    /// Simulation time (#579): a piece gains its strength over <c>BuildGrid.Spec(m).Seconds</c>,
    /// which is 2 s for wood — a gameplay beat, not a world duration, so it belongs to the
    /// simulation and not to environment time, where 2 s would be 0.03 real seconds at the default
    /// day length. <c>SimClock.SimAt</c> rather than <c>GameClock.Now</c> because <c>BuiltAt</c>
    /// crosses the wire and every peer has to agree about a piece's age.
    /// </summary>
    private static double Now => Core.SimClock.SimAt(ClockSync.ServerNow);

    // ---- geometry -------------------------------------------------------------------------------

    /// <summary>A piece's transform inside its structure: where its mesh's origin goes, turned its way.</summary>
    public static Transform3D LocalTransform(Piece p)
    {
        const float S = BuildGrid.Cell, H = BuildGrid.Storey;
        var (x, y, z) = (p.Slot.X, p.Slot.Y, p.Slot.Z);
        return p.Slot.Class switch
        {
            SlotClass.Floor => new(Basis.Identity, new Vector3((x + 0.5f) * S, y * H, (z + 0.5f) * S)),
            SlotClass.Edge when p.Slot.Side == 3 => new(new Basis(Vector3.Up, Mathf.Pi / 2), new Vector3(x * S, y * H, (z + 0.5f) * S)),
            SlotClass.Edge => new(Basis.Identity, new Vector3((x + 0.5f) * S, y * H, z * S)),
            _ => new(new Basis(Vector3.Up, DirYaw(p.Kind == PieceKind.Pillar ? 2 : p.Dir)), new Vector3((x + 0.5f) * S, y * H, (z + 0.5f) * S)),
        };
    }

    /// <summary>The yaw that turns a piece authored facing +Z toward <paramref name="dir"/> (0 −Z, 1 +X, 2 +Z, 3 −X).</summary>
    public static float DirYaw(int dir) => (dir & 3) switch { 0 => Mathf.Pi, 1 => Mathf.Pi / 2, 2 => 0f, _ => -Mathf.Pi / 2 };

    /// <summary>The middle of a piece in this peer's world space (a client's ghost and rubble).</summary>
    public Vector3 Centre(Structure s, Piece p) =>
        s.WorldTransform(_origin) * (LocalTransform(p) * new Vector3(0, BuildGrid.Storey * 0.5f, 0));

    /// <summary>
    /// How far <paramref name="from"/> is from the nearest of a piece's cells, in this peer's world: corner stairs are three
    /// cells, any of which may be the one looked at.
    /// </summary>
    public float DistanceTo(Structure s, Piece p, Vector3 from)
    {
        var frame = s.WorldTransform(_origin);
        float best = (frame * (LocalTransform(p) * new Vector3(0, BuildGrid.Storey * 0.5f, 0))).DistanceTo(from);
        if (!BuildGrid.IsCorner(p.Kind)) return best;
        Span<Slot> slots = stackalloc Slot[BuildGrid.MaxSlots];
        BuildGrid.Slots(p, slots);
        for (int i = 1; i < 3; i++) best = Mathf.Min(best, (frame * CellMiddle(slots[i])).DistanceTo(from));
        return best;
    }

    /// <summary>The middle of a cell in its structure's own space.</summary>
    private static Vector3 CellMiddle(Slot c) =>
        new((c.X + 0.5f) * BuildGrid.Cell, (c.Y + 0.5f) * BuildGrid.Storey, (c.Z + 0.5f) * BuildGrid.Cell);

    /// <summary>
    /// The middle of a piece in LV95: what the server measures reach to, against the position the
    /// player published (#185: the server's own world floats mean little far from its origin).
    /// </summary>
    public static GlobalPos CentreGlobal(Structure s, Piece p) =>
        Global(s, LocalTransform(p) * new Vector3(0, BuildGrid.Storey * 0.5f, 0));

    private static GlobalPos Global(Structure s, Vector3 inStructure)
    {
        var local = new Basis(Vector3.Up, s.Yaw) * inStructure;
        return GlobalPos.FromLv95(s.E + local.X, s.N - local.Z, s.Altitude + local.Y);   // world Z points south
    }

    // ---- client API -----------------------------------------------------------------------------

    /// <summary>
    /// Asks to build <paramref name="piece"/> on structure <paramref name="structure"/>, or on a new
    /// structure at <paramref name="newAt"/> (origin corner, yaw in its basis) when it is 0.
    /// <paramref name="done"/> gets null when built, else why not (also when the connection drops):
    /// pay back the materials then.
    /// </summary>
    public void RequestBuild(long structure, Transform3D newAt, Piece piece, Action<string?> done)
    {
        var g = _origin.ToGlobal(newAt.Origin);
        float yaw = newAt.Basis.GetEuler().Y;   // a world yaw here
        int req = Track(done);
        int[] packed = Pack(piece);
        // ECEF and a heading from true north at the corner (#1503); offline the record's own axes
        if (Online)
        {
            var (x, y, z) = g.ToWire();
            RpcId(1, MethodName.AskBuild, req, structure, x, y, z, _origin.TrueYaw(newAt.Origin, yaw), packed);
        }
        else ServeBuild(1, req, structure, g.Lv95.E, g.Lv95.N, g.Alt, _origin.Frame.GridYawOf(newAt.Origin, yaw), packed);
    }

    /// <summary>Asks to take back a piece you built. <paramref name="done"/> gets null when it is yours again.</summary>
    public void RequestRemove(long structure, Slot slot, Action<string?> done)
    {
        int req = Track(done);
        if (Online) RpcId(1, MethodName.AskRemove, req, structure, PackSlot(slot));
        else ServeRemove(1, req, structure, PackSlot(slot));
    }

    /// <summary>Reports damage this peer's shot did to a piece (its own trace found it first).</summary>
    public void SendHit(long structure, Slot slot, float damage, ItemId weapon)
    {
        if (Online) RpcId(1, MethodName.AskHit, structure, PackSlot(slot), damage, (int)weapon);
        else ServeHit(1, structure, PackSlot(slot), damage, (int)weapon);
    }

    /// <summary>The structure and slot a collider (or any node under a piece) belongs to.</summary>
    public static (long Structure, Slot Slot)? PieceOf(Node? node)
    {
        for (; node != null; node = node.GetParent())
            if (node.HasMeta(SlotMeta) && node.HasMeta(StructureMeta))
                return (node.GetMeta(StructureMeta).AsInt64(), UnpackSlot(node.GetMeta(SlotMeta).AsInt32Array()));
        return null;
    }

    private int Track(Action<string?> done)
    {
        int req = _nextRequest++;
        _pending[req] = done;
        return req;
    }

    private void FailPending()
    {
        var pending = _pending.Values.ToList();
        _pending.Clear();
        foreach (var done in pending) done("Disconnected from the server.");
    }

    // ---- packing --------------------------------------------------------------------------------

    private static int[] PackSlot(Slot s) => new[] { s.X, s.Y, s.Z, (int)s.Class, s.Side };

    private static Slot UnpackSlot(int[] a) =>
        a.Length >= 5 ? new Slot(a[0], a[1], a[2], (SlotClass)a[3], a[4]) : default;

    private static int[] Pack(Piece p) =>
        new[] { p.Slot.X, p.Slot.Y, p.Slot.Z, (int)p.Slot.Class, p.Slot.Side, (int)p.Kind, p.Dir, (int)p.Material, p.Grounded ? 1 : 0 };

    private static Piece? Unpack(int[] a)
    {
        if (a.Length != 9 || !Enum.IsDefined((SlotClass)a[3]) || !Enum.IsDefined((PieceKind)a[5])
            || !Enum.IsDefined((BuildMaterial)a[7]) || a[4] is not (0 or 3) || a[6] is < 0 or > 3)
            return null;
        return new Piece(new Slot(a[0], a[1], a[2], (SlotClass)a[3], a[4]), (PieceKind)a[5], a[6], (BuildMaterial)a[7], a[8] == 1);
    }

    // ---- client: from the server ----------------------------------------------------------------

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AddStructure(long id, double x, double y, double z, float trueYaw, string owner, bool match)
    {
        // ECEF and a heading from true north, as the record keeps them (#1503)
        var at = GlobalPos.FromWire(x, y, z);
        PutStructure(new Structure { Id = id, E = at.Lv95.E, N = at.Lv95.N, Altitude = at.Alt, Yaw = Lv95Grid.GridYaw(at, trueYaw), Owner = owner, Match = match });
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AddPiece(long structure, int[] packed, string owner, float damage, double builtAt, bool live)
    {
        if (!_structures.TryGetValue(structure, out var s) || Unpack(packed) is not { } piece) return;
        PutPiece(s, new Placed { Piece = piece, Owner = owner, Damage = damage, BuiltAt = builtAt }, live);
    }

    /// <summary>Many pieces at once, grown (a prefab at the start of a match): 9 ints per piece.</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AddPieces(long structure, int[] packed, string owner, double builtAt)
    {
        if (!_structures.TryGetValue(structure, out var s)) return;
        for (int i = 0; i + 8 < packed.Length; i += 9)
            if (Unpack(packed[i..(i + 9)]) is { } piece)
                PutPiece(s, new Placed { Piece = piece, Owner = owner, BuiltAt = builtAt }, false);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void SetDamage(long structure, int[] slot, float damage)
    {
        if (!_structures.TryGetValue(structure, out var s) || !s.Pieces.TryGetValue(UnpackSlot(slot), out var p)) return;
        p.Damage = damage;
        _visuals?.Damaged(s, p);
    }

    /// <summary>Pieces gone: <paramref name="broken"/> = destroyed or fallen (debris), else picked up.</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RemovePieces(long structure, int[] slots, bool broken)
    {
        if (!_structures.TryGetValue(structure, out var s)) return;
        for (int i = 0; i + 4 < slots.Length; i += 5) DropPiece(s, UnpackSlot(slots[i..(i + 5)]), broken);
        if (s.Pieces.Count == 0) DropStructure(s.Id);
        Changed?.Invoke();
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RemoveStructure(long id)
    {
        DropStructure(id);
        Changed?.Invoke();
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Clear()
    {
        foreach (long id in _structures.Keys.ToList()) DropStructure(id);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Answer(int req, string refused)
    {
        if (_pending.Remove(req, out var done)) done(refused.Length > 0 ? refused : null);
    }

    private void PutStructure(Structure s)
    {
        if (_structures.ContainsKey(s.Id)) DropStructure(s.Id);
        _structures[s.Id] = s;
        _visuals?.AddStructure(s);
    }

    /// <summary>Client: counts every piece that went up or came down here (the hammer's held aim is dropped on a change).</summary>
    public int Revision { get; private set; }

    private void PutPiece(Structure s, Placed p, bool live)
    {
        s.Pieces[p.Piece.Slot] = p;
        s.Touch();
        Revision++;
        _visuals?.AddPiece(s, p, live);
        Changed?.Invoke();
    }

    private void DropPiece(Structure s, Slot slot, bool broken)
    {
        if (!s.Pieces.Remove(slot, out var p)) return;
        s.Touch();
        Revision++;
        _visuals?.RemovePiece(s, p, broken);
    }

    private void DropStructure(long id)
    {
        if (!_structures.Remove(id, out var s)) return;
        _visuals?.RemoveStructure(s);
    }

    // ---- server ---------------------------------------------------------------------------------

    // ---- interest (#359): a peer has only the structures near it --------------------------------

    /// <summary>A structure this close to a player (horizontally, from its origin) is sent to it; past <see cref="LeaveRange"/> it is taken back.</summary>
    public const double EnterRange = 1200, LeaveRange = 1500;

    /// <summary>Server: which structures each peer has been sent.</summary>
    private readonly Dictionary<long, HashSet<long>> _known = new();

    /// <summary>Server: a joining peer starts with nothing, then gets what is near it.</summary>
    public void SendTo(long peer)
    {
        RpcId(peer, MethodName.Clear);
        _known[peer] = new HashSet<long>();
        UpdateInterest(peer);
    }

    /// <summary>Server: one structure, whole, to one peer.</summary>
    private void SendWhole(long peer, Structure s)
    {
        if (!_known.TryGetValue(peer, out var known)) _known[peer] = known = new HashSet<long>();
        known.Add(s.Id);
        var corner = s.At;
        var (x, y, z) = corner.ToWire();
        RpcId(peer, MethodName.AddStructure, s.Id, x, y, z, Lv95Grid.TrueYaw(corner, s.Yaw), DisplayOwner(s.Owner, s.OwnerName), s.Match);
        // undamaged pieces of one owner in one go (a prefab is dozens); the rest one by one
        foreach (var group in s.Pieces.Values.Where(p => p.Damage == 0).GroupBy(p => (p.Owner, p.OwnerName)))
            RpcId(peer, MethodName.AddPieces, s.Id, group.SelectMany(p => Pack(p.Piece)).ToArray(), DisplayOwner(group.Key.Owner, group.Key.OwnerName), group.Min(p => p.BuiltAt));
        foreach (var p in s.Pieces.Values.Where(p => p.Damage != 0))
            RpcId(peer, MethodName.AddPiece, s.Id, Pack(p.Piece), DisplayOwner(p.Owner, p.OwnerName), p.Damage, p.BuiltAt, false);
    }

    /// <summary>Where a peer's body is, in LV95 (what it published), or null if it has none.</summary>
    private GlobalPos? BodyOf(long peer) => GetNodeOrNull<Player.FootPlayer>("../Players/" + peer) is { } body ? body.Global : null;

    private static double Distance(Structure s, GlobalPos at) => GlobalPos.FromLv95(s.E, s.N, at.Alt).HorizontalDistanceTo(at);

    /// <summary>Server: sends a peer what came into range, takes back what went out of it.</summary>
    private void UpdateInterest(long peer)
    {
        if (BodyOf(peer) is not { } at) return;
        if (!_known.TryGetValue(peer, out var known)) _known[peer] = known = new HashSet<long>();
        foreach (var s in _structures.Values)
        {
            double d = Distance(s, at);
            if (!known.Contains(s.Id) && d < EnterRange) SendWhole(peer, s);
            else if (known.Contains(s.Id) && d > LeaveRange)
            {
                known.Remove(s.Id);
                RpcId(peer, MethodName.RemoveStructure, s.Id);
            }
        }
    }

    /// <summary>Server: a new structure goes to the peers near it (the builder among them, being within reach).</summary>
    private void Introduce(Structure s)
    {
        if (!Online) return;
        foreach (int peer in Multiplayer.GetPeers())
            if (BodyOf(peer) is { } at && Distance(s, at) < EnterRange) SendWhole(peer, s);
    }

    /// <summary>Server: a change to one structure, to the peers that have it.</summary>
    private void ToKnowers(long structure, StringName method, params Variant[] args)
    {
        if (!Online) return;
        foreach (var (peer, known) in _known)
            if (known.Contains(structure)) RpcId(peer, method, args);
    }

    /// <summary>Server: a structure is gone: told to those that had it, and forgotten.</summary>
    private void Gone(long structure)
    {
        ToKnowers(structure, MethodName.RemoveStructure, structure);
        foreach (var known in _known.Values) known.Remove(structure);
    }

    /// <summary>
    /// Server: puts up a ready-made structure for the running match (#276): owned by nobody, so any
    /// entrant may break it and nobody can take it; grown at once; cleared with the match.
    /// </summary>
    public Structure SpawnPrefab(IEnumerable<Piece> pieces, double e, double n, double alt, float yaw)
    {
        var s = new Structure { Id = _nextId++, E = e, N = n, Altitude = alt, Yaw = yaw, Owner = "", Match = true };
        PutStructure(s);
        double grown = Now - 1000;
        foreach (var piece in pieces) PutPiece(s, new Placed { Piece = piece, Owner = "", BuiltAt = grown }, false);
        Introduce(s);
        return s;
    }

    public override void _Process(double delta)
    {
        if (!_server) return;
        _sinceSweep += delta;
        if (_sinceSweep < 2) return;
        _sinceSweep = 0;
        if (Online)
        {
            foreach (long peer in _known.Keys.Where(p => !Multiplayer.GetPeers().Contains((int)p)).ToList()) _known.Remove(peer);
            foreach (int peer in Multiplayer.GetPeers()) UpdateInterest(peer);
        }
        // a match is over: its structures go with it
        if (MatchRunning?.Invoke() == true) return;
        ClearMatch();
    }

    /// <summary>Server (or offline): every structure of a match goes, for everyone.</summary>
    public void ClearMatch()
    {
        foreach (var s in _structures.Values.Where(s => s.Match).ToList())
        {
            DropStructure(s.Id);
            Gone(s.Id);
        }
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskBuild(int req, long structure, double x, double y, double z, float trueYaw, int[] packed)
    {
        // ECEF and a heading from true north -> the record's LV95 and GlobalPos axes; a non-finite claim stays NaN for ServeBuild to refuse (#1503)
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(z) || !float.IsFinite(trueYaw))
        {
            ServeBuild(Multiplayer.GetRemoteSenderId(), req, structure, double.NaN, double.NaN, double.NaN, float.NaN, packed);
            return;
        }
        var at = GlobalPos.FromWire(x, y, z);
        ServeBuild(Multiplayer.GetRemoteSenderId(), req, structure, at.Lv95.E, at.Lv95.N, at.Alt, Lv95Grid.GridYaw(at, trueYaw), packed);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskRemove(int req, long structure, int[] slot) =>
        ServeRemove(Multiplayer.GetRemoteSenderId(), req, structure, slot);

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskHit(long structure, int[] slot, float damage, int weapon) =>
        ServeHit(Multiplayer.GetRemoteSenderId(), structure, slot, damage, weapon);

    /// <summary>
    /// What a peer's pieces are saved under (#1359): its player id, "local" offline, null while an online player is not
    /// proven yet (it builds and removes nothing then).
    /// </summary>
    private string? OwnerId(long peer) =>
        !Online ? "local"
        : PlayerIds.Server is { } ids ? ids.IdOf(peer)
        : NameOf?.Invoke(peer) ?? $"Rider{peer}";

    /// <summary>The owner to show a client: the name as it is now, resolved at send time (an old name key stays as it is).</summary>
    private string DisplayOwner(string owner, string backup) =>
        Online && PlayerIds.Server is { } ids && PlayerIds.IsId(owner) ? ids.NameOfId(owner, backup) : owner;

    private const string UnprovenMessage = "Your identity is not confirmed yet, try again in a moment.";

    /// <summary>The name to keep beside an owner id as a fallback: the peer's own now.</summary>
    private string NameNow(long peer, string id) => !Online ? id : PlayerIds.Server is { } ids ? ids.NameOfId(id) : NameOf?.Invoke(peer) ?? id;

    private Action<long, string, string>? _claim;

    public override void _EnterTree()
    {
        if (!_server || PlayerIds.Server is not { } ids) return;
        _claim = ClaimLegacy;
        ids.Identified += _claim;
    }

    /// <summary>
    /// Server: a peer has its id and name. Every structure and piece still saved under that name (before #1359) is
    /// theirs now, on the id, and saved so.
    /// </summary>
    private void ClaimLegacy(long peer, string id, string name)
    {
        int pieces = 0;
        foreach (var s in _structures.Values)
        {
            if (s.Owner.Equals(name, StringComparison.OrdinalIgnoreCase)) { s.Owner = id; s.OwnerName = name; }
            foreach (var p in s.Pieces.Values)
                if (p.Owner.Equals(name, StringComparison.OrdinalIgnoreCase)) { p.Owner = id; p.OwnerName = name; pieces++; }
        }
        if (pieces == 0) return;
        GD.Print($"[build] {name} claimed {pieces} legacy piece(s) as {id}");
        Save();
    }
    private bool PeerInMatch(long peer) => Online && InMatch?.Invoke(peer) == true;

    private void ServeBuild(long peer, int req, long structure, double e, double n, double alt, float yaw, int[] packed)
    {
        string? owner = OwnerId(peer);
        if (owner == null) { Reply(peer, req, UnprovenMessage); return; }
        string ownerName = NameNow(peer, owner);
        bool match = PeerInMatch(peer);
        var piece = Unpack(packed);
        Structure? s = null;
        string? refused =
            piece is not { } p ? "Unknown piece."
            : OutOfGrid(p) ? "Too far from the rest of it."
            : structure != 0 && !_structures.TryGetValue(structure, out s) ? "That structure is gone."
            : structure == 0 && (!double.IsFinite(e) || !double.IsFinite(n) || !double.IsFinite(alt) || !float.IsFinite(yaw)) ? "Bad position."
            : s != null && s.Match != match ? (match ? "Not on something built outside the match." : "Not on something built in a match.")
            : null;
        if (refused == null)
        {
            var probe = s ?? new Structure { E = e, N = n, Altitude = alt, Yaw = yaw };
            int mine = _structures.Values.Sum(x => x.Pieces.Values.Count(q => q.Owner == owner && x.Match == match));
            var centre = CentreGlobal(probe, piece!.Value);
            refused = !InReach(peer, centre) ? "Too far away."
                : mine >= (match ? BuildGrid.MaxPiecesMatch : BuildGrid.MaxPiecesFree) ? "You have built as much as you may."
                : piece.Value.Grounded && !GroundOk(probe, piece.Value) ? "Not on the ground there."
                : BuildGrid.CannotPlace(probe.Grid, piece.Value);
        }
        if (refused != null)
        {
            Reply(peer, req, refused);
            return;
        }

        if (s == null)
        {
            s = new Structure { Id = _nextId++, E = e, N = n, Altitude = alt, Yaw = yaw, Owner = owner, OwnerName = ownerName, Match = match };
            PutStructure(s);
            Introduce(s);
        }
        var placed = new Placed { Piece = piece!.Value, Owner = owner, OwnerName = ownerName, BuiltAt = Now };
        if (s.Owner == owner) s.OwnerName = ownerName;
        foreach (var q in s.Pieces.Values) if (q.Owner == owner) q.OwnerName = ownerName;   // refreshed whenever they build
        PutPiece(s, placed, live: true);
        ToKnowers(s.Id, MethodName.AddPiece, s.Id, Pack(placed.Piece), DisplayOwner(placed.Owner, placed.OwnerName), 0f, placed.BuiltAt, true);
        // a structure of ten pieces (#1266): the Adventure's build milestone (mentors), raised once per structure
        if (!s.Match && s.Pieces.Count == StructureBuilt.Pieces && Adventure.AdventureService.Instance is { } adventure
            && adventure.Progress(Online ? peer : Adventure.AdventureService.LocalPeer) is { } progress)
            adventure.Events.Raise(new StructureBuilt(Online ? peer : Adventure.AdventureService.LocalPeer, progress.Key, s.Id, s.Pieces.Count));
        if (!s.Match) Save();
        Reply(peer, req, "");
    }

    private void ServeRemove(long peer, int req, long structure, int[] slotArr)
    {
        var slot = UnpackSlot(slotArr);
        Placed? p = null;
        string? refused = !_structures.TryGetValue(structure, out var s) || !s.Pieces.TryGetValue(slot, out p) ? "It is not there any more."
            : OwnerId(peer) is not { } me ? UnprovenMessage
            : p.Owner != me ? "That is not yours."
            : !InReach(peer, s, p.Piece) ? "Too far away."
            : null;
        if (refused != null)
        {
            Reply(peer, req, refused);
            return;
        }
        Break(s!, slot, pickedUp: true);
        Reply(peer, req, "");
    }

    private void ServeHit(long peer, long structure, int[] slotArr, float damage, int weapon)
    {
        var slot = UnpackSlot(slotArr);
        if (!_structures.TryGetValue(structure, out var s) || !s.Pieces.TryGetValue(slot, out var p)) return;
        var def = Weapons.Get((ItemId)weapon);
        if (def == null || !float.IsFinite(damage) || damage <= 0 || damage > def.MaxHit) return;
        // offline there is no match: whoever plays alone may break a match structure (the prefab probe)
        bool may = s.Match ? !Online || PeerInMatch(peer) : (OwnerId(peer) is { } me && p.Owner == me) || Combat.PvpRules.Enabled;
        if (!may || !InReach(peer, s, p.Piece, def.Range + 8f)) return;

        p.Damage += damage;
        if (p.Hp(Now) > 0)
        {
            _visuals?.Damaged(s, p);
            ToKnowers(s.Id, MethodName.SetDamage, s.Id, PackSlot(slot), p.Damage);
            return;
        }
        Break(s, slot, pickedUp: false);
    }

    /// <summary>Server: takes a piece away, then everything it alone held up, and tells everyone.</summary>
    private void Break(Structure s, Slot slot, bool pickedUp)
    {
        var lost = new List<Piece>();
        if (s.Pieces.TryGetValue(slot, out var first) && !pickedUp) lost.Add(first.Piece);
        DropPiece(s, slot, broken: !pickedUp);
        var gone = new List<int>(PackSlot(slot));
        var fallen = BuildGrid.Fallen(s.Grid);
        foreach (var f in fallen)
        {
            DropPiece(s, f.Slot, broken: true);
            gone.AddRange(PackSlot(f.Slot));
            lost.Add(f);
        }
        // in a match what comes down leaves some of what it was made of (#276)
        if (s.Match && lost.Count > 0 && Rubble != null)
        {
            var stacks = lost.SelectMany(p => BuildGrid.Cost(p.Kind, p.Material))
                .GroupBy(c => c.Id)
                .Select(g => new ItemStack(g.Key, (int)Math.Floor(g.Sum(c => c.Count) * RubbleShare)))
                .Where(st => st.Count > 0).ToList();
            if (stacks.Count > 0) Rubble(Centre(s, lost[0]), stacks);
        }
        // a pick-up names the one piece first (no debris for it); the rest fell
        if (pickedUp) ToKnowers(s.Id, MethodName.RemovePieces, s.Id, PackSlot(slot), false);
        var debris = pickedUp ? gone.Skip(5).ToArray() : gone.ToArray();
        if (debris.Length > 0) ToKnowers(s.Id, MethodName.RemovePieces, s.Id, debris, true);
        if (s.Pieces.Count == 0)
        {
            DropStructure(s.Id);
            Gone(s.Id);
        }
        Changed?.Invoke();
        if (!s.Match) Save();
        GD.Print($"[build] {(pickedUp ? "picked up" : "broke")} {slot} on #{s.Id}, {fallen.Count} fell");
    }

    /// <summary>Any cell of the piece past the grid's limits: every one it takes, not only its own.</summary>
    private static bool OutOfGrid(Piece p)
    {
        Span<Slot> slots = stackalloc Slot[BuildGrid.MaxSlots];
        int n = BuildGrid.Slots(p, slots);
        foreach (var c in slots[..n])
            if (Math.Abs(c.X) > MaxCells || Math.Abs(c.Z) > MaxCells || c.Y < MinStorey || c.Y > MaxStorey) return true;
        return false;
    }

    /// <summary>A grounded piece's foot is near the terrain, where this server has it; elsewhere the builder is trusted.</summary>
    private bool GroundOk(Structure s, Piece p)
    {
        var frame = s.WorldTransform(_origin);
        if (!FootOk(frame * LocalTransform(p).Origin)) return false;
        if (!BuildGrid.IsCorner(p.Kind)) return true;
        Span<Slot> slots = stackalloc Slot[BuildGrid.MaxSlots];
        BuildGrid.Slots(p, slots);
        for (int i = 1; i < 3; i++)
            if (!FootOk(frame * (CellMiddle(slots[i]) - new Vector3(0, BuildGrid.Storey * 0.5f, 0)))) return false;
        return true;
    }

    private bool FootOk(Vector3 foot)
    {
        if (GroundAt?.Invoke(foot) is not { } ground) return true;
        float gap = foot.Y - ground;
        return gap > -BuildGrid.Storey && gap < BuildGrid.StiltMax + 1f;
    }

    private void Reply(long peer, int req, string refused)
    {
        if (Online && peer != 1) RpcId(peer, MethodName.Answer, req, refused);
        else Answer(req, refused);
    }

    private bool InReach(long peer, GlobalPos at, float reach = Reach)
    {
        if (!Online) return true;
        if (GetNodeOrNull<Player.FootPlayer>("../Players/" + peer) is not { } body) return false;
        return body.Global.DistanceTo(at) <= reach;
    }

    /// <summary>Within reach of the nearest cell of a piece that stands (taking it back, hitting it).</summary>
    private bool InReach(long peer, Structure s, Piece p, float reach = Reach)
    {
        if (InReach(peer, CentreGlobal(s, p), reach)) return true;
        if (!BuildGrid.IsCorner(p.Kind)) return false;
        Span<Slot> slots = stackalloc Slot[BuildGrid.MaxSlots];
        BuildGrid.Slots(p, slots);
        return InReach(peer, Global(s, CellMiddle(slots[1])), reach) || InReach(peer, Global(s, CellMiddle(slots[2])), reach);
    }

    // ---- persistence (free roam only) -----------------------------------------------------------

    /// <summary>The file (#1503, G2 A2b): each structure's corner an Earth place, its heading from true north there; an older one goes through <see cref="EarthSaves.Structures"/> first.</summary>
    private sealed class Store
    {
        [System.Text.Json.Serialization.JsonPropertyName("version")] public int Version { get; set; } = EarthSaves.Current;
        public long Next { get; set; } = 1;
        /// <summary>The structures stand on the graded town paving (#2673); false in a file from before it.</summary>
        [System.Text.Json.Serialization.JsonPropertyName("pavingGraded")] public bool PavingGraded { get; set; }
        public List<SavedStructure> Structures { get; set; } = new();
    }

    private sealed class SavedStructure
    {
        public long Id { get; set; }
        [System.Text.Json.Serialization.JsonPropertyName("at")] public GlobalPos At { get; set; }
        [System.Text.Json.Serialization.JsonPropertyName("yawTrue")] public float YawTrue { get; set; }
        public string Owner { get; set; } = "";
        public string OwnerName { get; set; } = "";
        public List<SavedPiece> Pieces { get; set; } = new();
    }

    private sealed class SavedPiece
    {
        public int[] Slot { get; set; } = Array.Empty<int>();
        public string Kind { get; set; } = "";
        public int Dir { get; set; }
        public string Material { get; set; } = "";
        public bool Grounded { get; set; }
        public string Owner { get; set; } = "";
        public string OwnerName { get; set; } = "";
        public float Damage { get; set; }
    }

    /// <summary>A save older than #1359 has no backup name: its owner key is the name.</summary>
    private static string BackupOf(string owner, string saved) => saved.Length > 0 ? saved : PlayerIds.IsId(owner) ? "" : owner;

    private void Load(string path)
    {
        _storePath = ProjectSettings.GlobalizePath(Core.WorldChoice.SavePath(path));
        SaveQueue.Flush();   // a world left and loaded again in one run: its last save first
        JsonStore.Read(_storePath, json =>
        {
            var root = System.Text.Json.Nodes.JsonNode.Parse(json) as System.Text.Json.Nodes.JsonObject ?? throw new System.Text.Json.JsonException("not an object");
            // a file from before G2 A2b (LV95, grid north): converted in place, written back below (#1503)
            bool migrated = EarthSaves.Structures(root);
            var store = System.Text.Json.JsonSerializer.Deserialize<Store>(root) ?? new Store();
            // a save from before the town paving's grade (#2673), under the earth frame: each structure moved with it, once
            // (the untouched file kept as .pregrade first; no copy, no move)
            bool follow = PavingSaves.MustFollow(store.PavingGraded, _pavingLift != null) && PavingSaves.KeepOriginal(_storePath);
            _pavingGraded = follow || store.PavingGraded;
            int moved = 0;
            float most = 0;
            foreach (var ss in store.Structures)
            {
                var (ce, cn, ch) = ss.At.Lv95;
                var s = new Structure { Id = ss.Id, E = ce, N = cn, Altitude = ch, Yaw = Lv95Grid.GridYaw(ss.At, ss.YawTrue), Owner = ss.Owner, OwnerName = BackupOf(ss.Owner, ss.OwnerName) };
                var pieces = new List<Placed>();
                foreach (var sp in ss.Pieces)
                {
                    // kinds and materials by name, so a reordered enum cannot turn wood into metal
                    if (sp.Slot.Length != 5 || !Enum.TryParse<PieceKind>(sp.Kind, out var kind)
                        || !Enum.TryParse<BuildMaterial>(sp.Material, out var mat)) continue;
                    var piece = new Piece(UnpackSlot(sp.Slot), kind, sp.Dir, mat, sp.Grounded);
                    // built long ago: grown
                    pieces.Add(new Placed { Piece = piece, Owner = sp.Owner, OwnerName = BackupOf(sp.Owner, sp.OwnerName), Damage = sp.Damage, BuiltAt = double.MinValue / 4 });
                }
                if (follow && FollowGrade(s, pieces) is { } d)
                {
                    moved++;
                    most = Math.Max(most, Math.Abs(d));
                }
                PutStructure(s);
                foreach (var placed in pieces) PutPiece(s, placed, false);
                if (s.Pieces.Count == 0) DropStructure(s.Id);
            }
            if (follow) GD.Print($"[build] {PavingSaves.Report("structure(s)", moved, store.Structures.Count, most, true, _storePath)}");
            _nextId = Math.Max(store.Next, _structures.Count > 0 ? _structures.Keys.Max() + 1 : 1);
            GD.Print($"[build] loaded {_structures.Count} structure(s) from {_storePath}{(migrated ? " (LV95: written back in Earth places)" : "")}");
            if (migrated || follow) Save();
        });
    }

    /// <summary>
    /// A structure saved before the town paving's grade (#2673) moved with the ground under its grounded pieces: by the most
    /// any of their feet rose (or the least they sank), so no foot is buried deeper than it was built and the legs
    /// (<c>StructureVisuals.Legs</c>) reach down where the ground went lower. A structure with no grounded piece stays.
    /// </summary>
    private float? FollowGrade(Structure s, List<Placed> pieces)
    {
        if (_pavingLift is not { } lift) return null;
        var at = s.WorldTransform(_origin);
        float? move = null;
        foreach (var p in pieces)
        {
            if (!p.Piece.Grounded) continue;
            if (lift(_origin.ToGlobal(at * LocalTransform(p.Piece).Origin)) is not { } dy) continue;
            move = move is { } m ? Math.Max(m, dy) : dy;
        }
        if (move is not { } d || d == 0) return null;
        s.Altitude += d;
        return d;
    }

    private void Save()
    {
        if (_storePath.Length == 0) _storePath = ProjectSettings.GlobalizePath(Core.WorldChoice.SavePath("user://structures/offline.json"));
        try
        {
            var store = new Store
            {
                Next = _nextId,
                PavingGraded = _pavingGraded,
                Structures = _structures.Values.Where(s => !s.Match).OrderBy(s => s.Id).Select(s => new SavedStructure
                {
                    Id = s.Id, At = s.At, YawTrue = Lv95Grid.TrueYaw(s.At, s.Yaw),
                    Owner = s.Owner, OwnerName = s.OwnerName,
                    Pieces = s.Pieces.Values.Select(p => new SavedPiece
                    {
                        Slot = PackSlot(p.Piece.Slot), Kind = p.Piece.Kind.ToString(), Dir = p.Piece.Dir,
                        Material = p.Piece.Material.ToString(), Grounded = p.Piece.Grounded, Owner = p.Owner, OwnerName = p.OwnerName, Damage = p.Damage,
                    }).ToList(),
                }).ToList(),
            };
            // written by the background writer: a busy disk held a frame for seconds (#3110). Flushed on quit (Main).
            JsonStore.SaveAsync(_storePath, store, JsonStore.Indented, e => GD.PushError($"[build] saving: {e.Message}"));
        }
        catch (Exception ex) { GD.PushError($"[build] saving: {ex.Message}"); }
    }
}

/// <summary>A player's structure reached <see cref="Pieces"/> pieces (#1266): the Adventure's build milestone, for the mentors and quests.</summary>
public sealed record StructureBuilt(long Peer, string Key, long StructureId, int PieceCount) : Adventure.AdventureEvent(Peer, Key)
{
    public const int Pieces = 10;
}
