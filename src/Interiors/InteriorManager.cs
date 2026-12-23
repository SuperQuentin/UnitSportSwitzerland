using Godot;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// Building interiors, at <c>World/Interiors</c> on the server and on every client — RPCs route by
/// node path, so the name has to match, as for <c>World/Vehicles</c>.
///
/// <para>
/// <b>An interior is an instance by position, not by world.</b> Each one is built directly under
/// its own building, <see cref="InteriorBaseY"/> below sea level, in the same <see cref="World3D"/>
/// as everything else. Real buildings do not overlap, so neither do their interiors; every peer
/// computes the same place from the plan alone, so nothing has to allocate slots; there is one
/// physics space for a hundred players; and the terrain keeps streaming around a player who is
/// inside. A client builds only the interiors it can see into: the one it is in, and those behind
/// open doors near it.
/// </para>
///
/// <para>
/// <b>Doors open, and you walk through them.</b> E at a front door asks the server to open it (or
/// shut it); the server plans the building if nobody has yet, and tells everyone. While a door
/// stands open, each nearby client builds the interior behind it, and the doorway on either side
/// shows the other (<see cref="DoorPortals"/>). Stepping over the sill carries the player across
/// by the door's map (<see cref="DoorLink"/>), with no fade and no pause. A door nobody is near
/// shuts by itself after a few seconds, so no portal renders for an empty doorway.
/// </para>
///
/// <para>
/// <b>The server generates and remembers.</b> The first door opened on a building makes the server
/// plan it (<see cref="InteriorGenerator"/>) and save the plan under <c>user://interiors/</c>;
/// everyone afterwards is sent that stored plan, so they all stand in the same house. Offline the
/// client plays the server's part for itself.
/// </para>
///
/// <para>
/// <b>Who is where</b> and <b>which doors are open</b> are server tables, broadcast to every client.
/// Clients hide remote players they cannot see, and each player's synchroniser only sends its
/// position to peers who can: the same space, or an interior and the outside while one of its
/// doors is open (<see cref="Linked"/>). The tables come from the server rather than from
/// replicated player state because a filter driven by replicated state stops the very update that
/// would lift it.
/// </para>
/// </summary>
public partial class InteriorManager : Node3D, Core.IOriginContainer, Core.IOriginShiftAware
{
    public const string NodeName = "Interiors";

    /// <summary>Where interiors live: far below the lowest ground in Switzerland (193 m).</summary>
    public const float InteriorBaseY = -3000f;

    /// <summary>
    /// A falling item or radio below this fell through everything and settles where it is: well
    /// under the interiors, so one thrown inside a room still flies (#388).
    /// </summary>
    public const float LostBelowY = InteriorBaseY - 2000f;

    private const float DoorReach = 1.6f;
    private const float ExitReach = 1.8f;
    /// <summary>Server-side check: generous, since the player's position is a relayed copy.</summary>
    private const float ServerDoorReach = 7f;
    /// <summary>A vehicle heading at a garage's or a barn's door this close opens it (<see cref="OpenForVehicle"/>)...</summary>
    private const float VehicleOpenReach = 10f;
    /// <summary>...and the server lets it, with the slack of a relayed copy moving at driving speed.</summary>
    private const float ServerVehicleDoorReach = 16f;
    /// <summary>At most this far off square to the door, radians: heading at it, not driving past.</summary>
    private const float VehicleOpenAngle = 0.6f;
    /// <summary>A client builds the interior behind an open door within this distance, to show it through the doorway.</summary>
    private const float BuildRange = 45f;
    /// <summary>A door with nobody this close to either side of it...</summary>
    private const float QuietRadius = 6f;
    /// <summary>...for this long shuts by itself: a minute, or the server's <c>--doorquiet s</c> (a check that parks behind a door, #1007).</summary>
    private static readonly double QuietSeconds = CmdArgs.Float("--doorquiet") ?? 60;

    // houses drawn by their owners and approved on the web (#1186): "--house-layouts <path>", else
    // UNITSPORT_HOUSE_LAYOUTS; whoever plans interiors reads it (the server, an offline game)
    static InteriorManager()
    {
        HouseLayouts.Warn = m => GD.PushWarning("[interior] " + m);
        HouseLayouts.Path = CmdArgs.Value("--house-layouts", notFlag: true)
            ?? (System.Environment.GetEnvironmentVariable("UNITSPORT_HOUSE_LAYOUTS") is { Length: > 0 } env ? env : null);
        // custom interiors (#2486): opened by name from the project's folder, or the pack's (res:// reads from a pack);
        // "--custom-interiors <dir>" points a check at a folder of its own
        HouseLayouts.CustomDir = CmdArgs.Value("--custom-interiors", notFlag: true) ?? "res://assets/custom_interiors";
        HouseLayouts.Read = p => p.StartsWith("res://", StringComparison.Ordinal)
            ? Godot.FileAccess.FileExists(p) ? Godot.FileAccess.GetFileAsString(p) : null
            : System.IO.File.Exists(p) ? System.IO.File.ReadAllText(p) : null;
    }

    public static InteriorManager? Instance { get; private set; }

    public IChunkSource? Source { get; set; }
    public WorldOrigin? Origin { get; set; }
    /// <summary>Server: the replicated player nodes, for checking a request comes from the doorstep.</summary>
    public Node3D? Players { get; set; }
    /// <summary>Client: the player this client controls, resolved when asked.</summary>
    public Func<FootPlayer?>? LocalPlayer { get; set; }
    /// <summary>
    /// Client: the building collision a player in an open doorway of a tile, at a world point, is let through, added to the
    /// list: a flat tile's one body, an earth leaf's buildings' bodies of the patches round the doorway (#1704).
    /// </summary>
    public Action<TileId, Vector3, List<StaticBody3D>>? BuildingBodies { get; set; }
    /// <summary>Client: where the facade shader's occupancy cues go (<c>ChunkManager.SetOccupancy</c>).</summary>
    public Action<Vector4[], Vector4[], int>? OccupancySink { get; set; }
    /// <summary>Client: where the facade shader's open doors go (<c>ChunkManager.SetOpenDoors</c>, see <see cref="DoorPortals.OpenDoors"/>).</summary>
    public Action<Vector4[], Vector4[], int>? OpenDoorsSink { get; set; }

    /// <summary>
    /// Raised on the client when the outside world has to be drawn (true) or may be hidden
    /// (false): hidden only while the local player is inside with every door of the building shut.
    /// </summary>
    public event Action<bool>? OutsideShownChanged;

    // server tables, mirrored on every client
    private readonly Dictionary<long, string> _spaces = new();
    /// <summary>Open doors: door key (the building the door is on) to the key its interior is planned under.</summary>
    private readonly Dictionary<string, string> _doors = new();
    /// <summary>Server: how long each open door has had nobody near it.</summary>
    private readonly Dictionary<string, double> _quiet = new();
    private double _serverTick;

    // plans
    private readonly Dictionary<string, InteriorLayout> _cache = new();
    /// <summary>Door key to the key its plan is stored under, once looked up.</summary>
    private readonly Dictionary<string, string> _planKeys = new();
    private readonly Dictionary<string, Task<InteriorLayout?>> _pending = new();
    private string _storeDir = "";

    // client state
    private bool _presenting;
    private InteriorLayout? _current;
    private readonly Dictionary<string, InteriorNode> _built = new();
    private readonly HashSet<string> _building = new();
    /// <summary>Plans whose interior threw while being built: not retried until a door to them opens again.</summary>
    private readonly HashSet<string> _failed = new();
    /// <summary>The door this client last asked open: the one to shut again when its interior cannot be built.</summary>
    private string? _openedHere;
    /// <summary>Doors whose plan has been asked of the server and not yet received.</summary>
    private readonly HashSet<string> _asked = new();
    private readonly Dictionary<string, DoorLink> _links = new();
    private DoorPortals? _portals;
    private BuildingSounds? _sounds;
    /// <summary>The building collision the local player is currently let through, standing in a doorway.</summary>
    private readonly List<StaticBody3D> _passing = new();
    /// <summary>This move's, to compare with <see cref="_passing"/> (kept: no list per frame).</summary>
    private readonly List<StaticBody3D> _pass = new();
    private bool _outsideShown = true;
    /// <summary>Whether the world outside is drawn: always from the street, from inside only through an open door.</summary>
    public bool OutsideShown => _outsideShown;
    private double _maintain;
    private string? _requestingDoor;
    private double _requestTimer;
    private double _vehicleCheck;
    /// <summary>Doors a vehicle asked open, and when: a refused or ignored door is not asked again at once.</summary>
    private readonly Dictionary<string, double> _vehicleAsked = new();
    private static ShaderMaterial? _material;

    // occupancy cues
    private readonly Dictionary<string, BuildingSounds.Occupied?> _boxes = new();
    private readonly List<BuildingSounds.Occupied> _occupied = new();
    private string _occupancyKey = "";

    // prompt
    private CanvasLayer? _ui;
    private Label? _prompt;
    private double _promptTimer;
    private bool _promptRaised;

    /// <summary>The floating line's top from the bottom of the view, px, and how far it steps up while a toast (its neighbour there) is on.</summary>
    private const float PromptY = -140, PromptStep = 34;
    private double _hintTimer;

    public static InteriorManager Create(Node world, IChunkSource source, WorldOrigin origin)
    {
        var m = new InteriorManager { Name = NodeName, Source = source, Origin = origin };
        world.AddChild(m);
        Instance = m;
        return m;
    }

    public override void _Ready()
    {
        // a cache: under earth (#1726, G2 D2) world-scoped at user://earth/interiors, by leaf and BuildingId (regenerated)
        _storeDir = ProjectSettings.GlobalizePath(GameSettings.Current.Frame == WorldFrame.Earth ? WorldChoice.StorePath("user://interiors") : "user://interiors");
        if (DisplayServer.GetName() == "headless" && Multiplayer.IsServer() && Online) return;
        _presenting = true;

        _ui = new CanvasLayer { Name = "InteriorUi", Layer = 9 };
        AddChild(_ui);
        _prompt = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
        };
        _prompt.AddThemeFontSizeOverride("font_size", 18);
        _prompt.AddThemeColorOverride("font_outline_color", Colors.Black);
        _prompt.AddThemeConstantOverride("outline_size", 6);
        _prompt.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _prompt.Position = new Vector2(-150, PromptY);
        _prompt.Size = new Vector2(300, 30);
        _ui.AddChild(_prompt);

        _portals = new DoorPortals(() => _links.Values, PlanAt)
        {
            Name = "Portals",
            OpenDoors = (boxes, axes, count) => OpenDoorsSink?.Invoke(boxes, axes, count),
        };
        AddChild(_portals);
        _sounds = new BuildingSounds { Name = "Sounds" };
        AddChild(_sounds);
        AddChild(new DoorwayGhosts(() => _links.Values, PlanAt) { Name = "Ghosts" });
        AddChild(new DoorLights(() => _links.Values) { Name = "DoorLights" });
    }

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
        Occasions.Festivals.Furcon.FurconInteriors.Clear();
        DoorIndex.Clear();
        // a box in world space hangs off the scene root: it must not outlive the world (#1286)
        PointOutline(null, Items.Outranking.None);
    }

    /// <summary>The interior the local player is in, and its node — for probes and tools.</summary>
    public InteriorLayout? Current => _current;
    public InteriorNode? CurrentNode => _current != null && _built.TryGetValue(_current.Key, out var n) ? n : null;
    /// <summary>The door links built on this client (for probes).</summary>
    public IReadOnlyDictionary<string, DoorLink> Links => _links;
    public DoorPortals? Portals => _portals;

    // ---- a camera with no player: the shot queue's "i" heights (#320) ---------------------------

    /// <summary>
    /// Opens the front door nearest <paramref name="at"/> (asked again while a request is pending
    /// is harmless), and returns its key; null while no door within <paramref name="reach"/> has
    /// streamed in. Offline only: online a door is the server's, for a player standing at it.
    /// </summary>
    /// <summary>As <see cref="OpenDoorForCamera(Vector3, float)"/>, through the door <paramref name="key"/> names (a shot's 8th field, #1250).</summary>
    public string? OpenDoorForCamera(string key)
    {
        if (Online) return null;
        var p = key.Split('_');
        if (p.Length is < 3 or > 4 || !int.TryParse(p[0], out int e) || !int.TryParse(p[1], out int n) || !int.TryParse(p[2], out int i))
            return null;
        var door = new DoorKey(e, n, i, p.Length == 4 && int.TryParse(p[3], out int s) ? s : 0);
        if (DoorIndex.Find(door) is null) return null;
        string k = door.ToString();
        if (!_doors.ContainsKey(k) && _requestingDoor == null) AskDoor(k, true);
        return k;
    }

    public string? OpenDoorForCamera(Vector3 at, float reach)
    {
        if (Online) return null;
        var door = DoorIndex.NearestEntrance(at, reach)?.Key.ToString();
        if (door != null && !_doors.ContainsKey(door) && _requestingDoor == null) AskDoor(door, true);
        return door;
    }

    /// <summary>A plan's interior node once it is built here, else null (the shot queue's "l" lines, #1306).</summary>
    public InteriorNode? BuiltNode(string plan) => _built.TryGetValue(plan, out var node) ? node : null;

    /// <summary>A door's link once its interior is built here, else null.</summary>
    public DoorLink? BuiltLink(string door) =>
        _links.TryGetValue(door, out var link) && _built.ContainsKey(link.Plan) ? link : null;

    /// <summary>
    /// The map of the built door a body went through from <paramref name="from"/> (world) to land within <paramref name="within"/> of
    /// <paramref name="to"/> on its other side (the street to an interior or back), nearest first; null when none here does. A remote
    /// copy's states are carried over by it, so it walks through the door as its owner did (#2342).
    /// </summary>
    public Transform3D? DoorBetween(Vector3 from, Vector3 to, float within)
    {
        bool inward = InInteriorSpace(to);
        if (InInteriorSpace(from) == inward) return null;
        Transform3D? best = null;
        float bestD = within;
        foreach (var link in _links.Values)
        {
            if (!_built.ContainsKey(link.Plan)) continue;
            var map = inward ? link.ToInside : link.ToOutside;
            float d = (map * from).DistanceTo(to);
            if (d < bestD) (best, bestD) = (map, d);
        }
        return best;
    }

    /// <summary>Client: whether a street door shows what is behind it: open, or its leaf still swinging shut.</summary>
    public bool StreetDoorOpen(string door) => _doors.ContainsKey(door) || _links.TryGetValue(door, out var link) && link.Swing > 0f;

    /// <summary>
    /// Client: whether a body in the building <paramref name="space"/> is in a room that is drawn here (#2342): behind a shut room door it is not, and need not
    /// be posed. Always in a building without room doors, or outdoors.
    /// </summary>
    public bool RoomShown(string space, Vector3 at) =>
        space.Length == 0 || !_built.TryGetValue(space, out var node) || node.Sight is not { } sight || !InInteriorSpace(at) || sight.Shows(at);

    /// <summary>
    /// The free camera stands in <paramref name="plan"/>'s rooms, or back outside (null): the
    /// building then stays built and shown, as for a player inside it. Offline, with no player.
    /// </summary>
    public void CameraInside(string? plan)
    {
        _current = plan != null && _cache.TryGetValue(plan, out var layout) ? layout : null;
        Maintain();
    }

    /// <summary>Whether a world point is down where the interiors are, not in the world above.</summary>
    public static bool InInteriorSpace(Vector3 at) => at.Y < InteriorBaseY + 1000f;

    /// <summary>
    /// The same point up in the world, for distances: an interior lies straight under its
    /// building, <see cref="InteriorBaseY"/> standing for the building's ground floor, which
    /// <paramref name="ground"/> gives (the terrain height there, when known).
    /// </summary>
    public static Vector3 SurfacePoint(Vector3 at, Func<Vector3, float?>? ground = null)
    {
        if (!InInteriorSpace(at)) return at;
        float floor = ground?.Invoke(at) ?? 0f;
        return at with { Y = floor + (at.Y - InteriorBaseY) };
    }

    /// <summary>
    /// A point in interior space carried up through the nearest interior doorway (that of the
    /// building it is in: interiors lie under their own buildings), exactly where a portal camera
    /// looking out would stand. Unchanged in the world, or with no doorway built. No allocation.
    /// </summary>
    public Vector3 ThroughNearestDoor(Vector3 at)
    {
        if (!InInteriorSpace(at)) return at;
        DoorLink? best = null;
        float bestD = float.MaxValue;
        foreach (var link in _links.Values)
        {
            float d = link.Inside.Origin.DistanceSquaredTo(at);
            if (d < bestD) { bestD = d; best = link; }
        }
        return best != null ? best.ToOutside * at : at;
    }

    /// <summary>The same in LV95 (#185): an interior differs from its building only in altitude.</summary>
    public static GlobalPos SurfacePoint(GlobalPos at, Func<GlobalPos, float?>? ground = null)
    {
        if (!(at.Alt < InteriorBaseY + 1000f)) return at;
        float floor = ground?.Invoke(at) ?? 0f;
        return at.WithAlt(floor + (at.Alt - InteriorBaseY));
    }

    /// <summary>The built interior whose plan holds a point far underground, if any (none on a dedicated server).</summary>
    public InteriorLayout? LayoutAt(Vector3 at) => InteriorNode.Containing(_built.Values, at)?.Layout;

    private bool Online => Multiplayer.MultiplayerPeer is { } peer and not OfflineMultiplayerPeer
        && peer.GetConnectionStatus() == MultiplayerPeer.ConnectionStatus.Connected;

    // not while the link is down: GetUniqueId on a dropped peer logs an error, and occupancy runs every frame
    private long MyId => Online ? Multiplayer.GetUniqueId() : 1;

    /// <summary>This peer keeps the tables: the server, or a client playing offline.</summary>
    private bool Authoritative => !Online || Multiplayer.IsServer();

    // ---- who is where ----------------------------------------------------------------------

    public string SpaceOf(long peer) => _spaces.TryGetValue(peer, out var k) ? k : "";

    public bool IsOpen(string door) => _doors.ContainsKey(door);

    /// <summary>
    /// Whether players in two spaces can see each other: the same space, or an interior and the
    /// outside while a door between them stands open.
    /// </summary>
    public bool Linked(string a, string b) =>
        a == b || (a.Length == 0 && _doors.ContainsValue(b)) || (b.Length == 0 && _doors.ContainsValue(a));

    /// <summary>Whether a remote peer is somewhere this client can see.</summary>
    public bool SameSpaceAsLocal(long peer) => Linked(SpaceOf(peer), SpaceOf(MyId));

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void SetPlayerSpace(long peer, string key)
    {
        if (key.Length == 0) _spaces.Remove(peer); else _spaces[peer] = key;
    }

    private void Broadcast(long peer, string key)
    {
        SetPlayerSpace(peer, key);
        if (Online) Rpc(MethodName.SetPlayerSpace, peer, key);
    }

    /// <summary>Server: tells a newly joined client who is already inside where, and which doors stand open.</summary>
    public void SendTableTo(long peer)
    {
        foreach (var (p, key) in _spaces) RpcId(peer, MethodName.SetPlayerSpace, p, key);
        foreach (var (door, plan) in _doors) RpcId(peer, MethodName.SetDoor, door, plan, true);
        foreach (var (key, door) in _innerOpen.Union(_innerUnlocked))
            RpcId(peer, MethodName.SetInnerDoor, key, door, _innerOpen.Contains((key, door)), _innerUnlocked.Contains((key, door)));
    }

    /// <summary>Server: a player left; they are no longer inside anything.</summary>
    public void ForgetPeer(long peer)
    {
        if (_spaces.ContainsKey(peer)) Broadcast(peer, "");
    }

    // ---- doors: the shared state -------------------------------------------------------------

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void SetDoor(string door, string plan, bool open)
    {
        bool was = _doors.ContainsKey(door);
        if (open) _doors[door] = plan; else _doors.Remove(door);
        if (open && !was) _openedAt[door] = Bots.BotDirector.Clock;
        // a door opening again gives an interior that failed to build another try
        if (open && !was) _failed.Remove(plan);
        _quiet.Remove(door);
        _planKeys[door] = plan;
        if (_requestingDoor == door) _requestingDoor = null;
        if (was != open && _presenting) DoorMoved(door, open);
    }

    private void BroadcastDoor(string door, string plan, bool open)
    {
        SetDoor(door, plan, open);
        if (Online) Rpc(MethodName.SetDoor, door, plan, open);
    }

    /// <summary>
    /// E at a door, from either side: opens it, or shuts it. False when there is no door in
    /// reach outside, so the caller can try other things; inside it always consumes the press.
    /// </summary>
    public bool TryDoor(FootPlayer player)
    {
        string? door;
        if (player.Indoors)
        {
            if (_current == null) return true;
            door = ExitAt(player)?.Door;
            if (door == null)
            {
                Hint(_current.HasRaisedEntrance() ? "The ways out are the doors."
                    : _current.AllEntrances().Count > 1
                    ? "The ways out are the doors, on the ground floor."
                    : "The way out is the front door, on the ground floor.");
                return true;
            }
        }
        else door = OutsideDoorInReach(player);
        if (door == null) return false;
        if (_requestingDoor != null) return true;
        AskDoor(door, !_doors.ContainsKey(door));
        return true;
    }

    /// <summary>How near the doorway a VR hand must be to work a door from outside, m (#243).</summary>
    private const float HandDoorReach = 0.7f;

    /// <summary>
    /// A VR hand gripping a door (#243): as <see cref="TryDoor"/>, but outside only the door the hand
    /// is at, between its sill and its lintel, and never a hint: a grip that finds no door is not a
    /// press of E. False when there is none, so the grip can do something else.
    /// </summary>
    public bool TryDoorByHand(FootPlayer player, Vector3 hand)
    {
        string? door;
        // an elevator's button or a flat's door in the hand comes first (#557)
        if (player.Indoors && TryInsideByHand(player, hand)) return true;
        if (player.Indoors) door = _current == null ? null : ExitAt(player)?.Door;
        else
        {
            // only the doors whose opening the hand is in: one stacked over another (#827) is not in reach of it
            static bool InOpening(DoorIndex.Entry d, Vector3 hand) => hand.Y > d.World.Y + 0.3f && hand.Y < d.World.Y + d.Height + 0.3f;
            var e = DoorIndex.NearestEntrance(hand, HandDoorReach, OpenReachOutside, d => InOpening(d, hand));
            door = e is { } d && InOpening(d, hand) ? d.Key.ToString() : null;
        }
        if (door == null) return false;
        if (_requestingDoor == null) AskDoor(door, !_doors.ContainsKey(door));
        return true;
    }

    private void AskDoor(string door, bool open)
    {
        _requestingDoor = door;
        _requestTimer = 3;
        if (open) _openedHere = door;
        if (Online) RpcId(1, MethodName.RequestDoor, door, open);
        else _ = ServeDoor(MyId, door, open);
    }

    /// <summary>
    /// A vehicle heading at a garage's or a barn's door, outside within <see cref="VehicleOpenReach"/>
    /// or inside toward its doorway, asks it open, as a car driving up to a garage would have it.
    /// Where it is going is where it moves, so reversing in opens the door behind.
    /// </summary>
    private void OpenForVehicle(double delta)
    {
        if ((_vehicleCheck -= delta) > 0) return;
        _vehicleCheck = 0.2;
        var p = LocalPlayer?.Invoke();
        if (p == null || !IsInstanceValid(p) || p.DoorwayBox == null || _requestingDoor != null) return;
        var velocity = p.Velocity with { Y = 0 };
        var heading = velocity.LengthSquared() > 1f ? velocity : -p.GlobalTransform.Basis.Z;

        string? door = null;
        if (!p.Indoors) door = DoorIndex.VehicleDoorAhead(p.GlobalPosition, heading, VehicleOpenReach, VehicleOpenAngle)?.Key.ToString();
        else if (_current != null)
        {
            // inside, the room is the approach: any way out it is heading at. Which ways out take
            // a vehicle is per door (#498), not per kind: a barn's pair does and its side door
            // does not, and a warehouse's loading bay will.
            float cos = Mathf.Cos(VehicleOpenAngle);
            foreach (var link in _links.Values)
            {
                if (link.Plan != _current.Key || !link.VehicleDoor) continue;
                var local = link.Inside.AffineInverse() * p.GlobalPosition;
                var towards = (link.Inside.Basis.Inverse() * heading).Normalized();
                if (local.Z < -VehicleOpenReach || towards.Z < cos || Math.Abs(local.X) > link.InsideWidth / 2 + 1f) continue;
                door = link.Door;
                break;
            }
        }
        if (door == null || _doors.ContainsKey(door)) return;
        double now = Time.GetTicksMsec() / 1000.0;
        if (_vehicleAsked.TryGetValue(door, out double asked) && now - asked < 4) return;
        _vehicleAsked[door] = now;
        AskDoor(door, true);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestDoor(string door, bool open)
    {
        if (!Multiplayer.IsServer()) return;
        _ = ServeDoor(Multiplayer.GetRemoteSenderId(), door, open);
    }

    /// <summary>Server (or offline): opens or shuts a door for a player standing at it.</summary>
    private async Task ServeDoor(long sender, string door, bool open)
    {
        try
        {
            var layout = DoorKey.TryParse(door, out _) ? await GetOrCreate(door) : null;
            // a facade door the plan could fit no doorway for (#498) has no entrance: it is locked
            var way = layout?.EntranceOf(door);
            if (layout == null || way == null || Origin == null)
            {
                // why, in the log: no plan, or a plan whose doorways are for other doors (#1766)
                GD.Print($"[interior] door {door} locked: " + (layout == null ? "no plan" : way == null
                    ? $"plan {layout.Key} has doorways for {string.Join(", ", layout.AllEntrances().Select(e => e.Door))}" : "no origin"));
                Refuse(sender, "This door is locked.");
                return;
            }
            // measured to the door's centre, so a wide door, and its open leaves, reach further; a
            // garage or a barn opens for a vehicle driving up to it (OpenForVehicle), further off still
            float reach = ServerDoorReach + way.Width;
            if (way.Vehicle) reach = Math.Max(reach, ServerVehicleDoorReach);
            if (!NearDoor(sender, layout, door, reach)) { Refuse(sender, "Too far from the door."); return; }
            // the plan first: the opener builds the interior while the door starts to swing
            if (open) SendPlan(sender, layout, door);
            if (_doors.ContainsKey(door) != open) BroadcastDoor(door, layout.Key, open);
            else if (sender == MyId) _requestingDoor = null;
            else RpcId(sender, MethodName.SetDoor, door, layout.Key, open);
        }
        catch (Exception e)
        {
            GD.PushError($"[interior] door {door} for peer {sender}: {e}");
            Refuse(sender, "This door is stuck.");
        }
    }

    private void Refuse(long sender, string why)
    {
        if (sender == MyId) Refused(why);
        else RpcId(sender, MethodName.DoorRefused, why);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void DoorRefused(string why) => Refused(why);

    private void Refused(string why)
    {
        GD.Print($"[interior] refused: {why}");
        _requestingDoor = null;
        Hint(why);
    }

    /// <summary>Server: whether a player is within reach of either side of a door.</summary>
    private bool NearDoor(long peer, InteriorLayout layout, string door, float reach)
    {
        var body = PlayerBody(peer);
        if (body == null || Origin == null) return true;
        var e = layout.EntranceFor(door);
        var at = WorldOf(body);
        return at.DistanceTo(OutsideDoorAt(layout, e)) <= reach || at.DistanceTo(InsideDoorAt(layout, e)) <= reach;
    }

    /// <summary>A body in this manager's frame, from its Earth position: on the server it may be in another region's (#1456).</summary>
    private Vector3 WorldOf(Node3D body) => body is Player.FootPlayer p && Origin != null ? Origin.ToWorld(p.Global) : body.GlobalPosition;

    private Node3D? PlayerBody(long peer) =>
        // a server-run bot's body is named npc_1_n, not by its id (#1330: the venues judge where a bot stands as a player's)
        (Net.PlayerReplication.IsBotId(peer) ? Bots.BotDirector.Instance?.Get(peer)?.Body : null)
        ?? Players?.GetNodeOrNull<Node3D>(peer.ToString()) ?? (peer == MyId && !Online ? LocalPlayer?.Invoke() : null);

    /// <summary>The door on the facade, world space.</summary>
    public Vector3 OutsideDoorAt(InteriorLayout l, EntrancePlan e)
    {
        DoorKey.TryParse(e.Door, out var k);
        return Origin!.TileTransform(k.Tile) * new Vector3(e.DoorX, e.DoorY, e.DoorZ);
    }

    /// <summary>The doorway in the interior's wall, world space.</summary>
    public Vector3 InsideDoorAt(InteriorLayout l, EntrancePlan e) => PlacementFor(l, Origin!) * new Vector3(e.X, l.EntranceY(e), e.Z);

    /// <summary>Server (or offline): shuts every door nobody has been near for a while.</summary>
    private void TickDoors(double delta)
    {
        _serverTick += delta;
        if (_serverTick < 0.5 || _doors.Count == 0 || Origin == null) return;
        double dt = _serverTick;
        _serverTick = 0;

        var bodies = new List<Vector3>();
        if (Players != null)
            foreach (var n in Players.GetChildren())
                if (n is Node3D body) bodies.Add(WorldOf(body));
        if (!Online && LocalPlayer?.Invoke() is { } me && IsInstanceValid(me)) bodies.Add(me.GlobalPosition);

        foreach (var (door, plan) in _doors.ToList())
        {
            if (!_cache.TryGetValue(plan, out var l)) continue;
            var e = l.EntranceFor(door);
            var outside = OutsideDoorAt(l, e);
            var inside = InsideDoorAt(l, e);
            bool near = bodies.Any(p => p.DistanceTo(outside) < QuietRadius || p.DistanceTo(inside) < QuietRadius);
            double quiet = near ? 0 : _quiet.GetValueOrDefault(door) + dt;
            _quiet[door] = quiet;
            if (quiet > QuietSeconds) BroadcastDoor(door, plan, false);
        }
    }

    // ---- plans for doors other players opened -----------------------------------------------------

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private async void RequestPlan(string door)
    {
        if (!Multiplayer.IsServer()) return;
        long sender = Multiplayer.GetRemoteSenderId();
        try
        {
            if (DoorKey.TryParse(door, out _) && await GetOrCreate(door) is { } layout)
                SendPlan(sender, layout, door);
        }
        catch (Exception e) { GD.PushError($"[interior] plan for {door}, peer {sender}: {e}"); }
    }

    private void SendPlan(long peer, InteriorLayout layout, string door)
    {
        if (peer == MyId) ReceivePlan(layout, door);
        else RpcId(peer, MethodName.PlanFor, layout.ToCompressed(), door);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void PlanFor(byte[] data, string door)
    {
        if (InteriorLayout.FromCompressed(data) is { } layout) ReceivePlan(layout, door);
    }

    private void ReceivePlan(InteriorLayout layout, string door)
    {
        _cache[layout.Key] = layout;
        Occasions.Festivals.Furcon.FurconInteriors.Planned(layout);   // the convention's rooms are places (#2342)
        _planKeys[door] = layout.Key;
        _planKeys[layout.Key] = layout.Key;
        foreach (var e in layout.AllEntrances()) _planKeys[e.Door] = layout.Key;
        _asked.Remove(door);
        if (_presenting) Maintain();
    }

    // ---- client: what this client builds and shows ----------------------------------------------

    /// <summary>A door opened or shut: its sound on both sides, and the interior behind it.</summary>
    private void DoorMoved(string door, bool open)
    {
        var listener = Audio.Ears.Of(this);
        if (_links.TryGetValue(door, out var link))
        {
            _sounds?.Door(link.Outside.Origin + link.Outside.Basis.Z * 0.3f, open);
            if (_current?.Key == link.Plan) _sounds?.Door(link.Inside.Origin - link.Inside.Basis.Z * 0.3f, open);
        }
        else if (listener is { } ear && DoorKey.TryParse(door, out var k) && DoorIndex.Find(k) is { } d
                 && d.World.DistanceTo(ear) < 60f)
            _sounds?.Door(d.World, open);
        Maintain();
    }

    /// <summary>
    /// Builds what can be seen: an interior and a link for every open door near the local
    /// player, every door of the building they are in, and, from inside, every open door near
    /// one of its open doors (seen through it, across the street). Drops what can no longer be.
    /// </summary>
    private void Maintain()
    {
        if (!_presenting || Origin == null) return;
        var player = LocalPlayer?.Invoke();
        if (player != null && !IsInstanceValid(player)) player = null;
        string? inside = _current?.Key;
        // where the outside is looked at from: the player, the free camera when there is none,
        // or from inside, the building's own open doorways
        var from = new List<Vector3>();
        if (inside == null)
        {
            if (player != null) from.Add(player.GlobalPosition);
            else if (GetViewport()?.GetCamera3D() is { } cam && cam.GlobalPosition.Y > InteriorBaseY + 1000f)
                from.Add(cam.GlobalPosition);
        }
        else
            foreach (var l in _links.Values)
                if (l.Plan == inside && l.Swing > 0f) from.Add(l.Outside.Origin);

        bool Wanted(string door, string plan)
        {
            if (plan == inside) return true;
            return DoorKey.TryParse(door, out var k) && DoorIndex.Find(k) is { } d
                && from.Any(at => d.World.DistanceTo(at) < BuildRange);
        }

        foreach (var (door, plan) in _doors)
            if (!_links.ContainsKey(door) && Wanted(door, plan)) EnsureLink(door, plan);

        foreach (var link in _links.Values.ToList())
        {
            link.Open = _doors.ContainsKey(link.Door);
            // a shut door of the building we are in stays linked: a leaf going solid on someone
            // standing in the doorway can push them out through the hole, and that is a way out
            bool gone = !link.Open && link.Swing <= 0f && link.Plan != inside;
            if (gone || !Wanted(link.Door, link.Plan)) DropLink(link);
        }

        foreach (var (plan, node) in _built.ToList())
            if (plan != inside && plan != _awaited && !_links.Values.Any(l => l.Plan == plan))
            {
                node.QueueFree();
                _built.Remove(plan);
            }

        bool shown = inside == null || _links.Values.Any(l => l.Plan == inside && (l.Open || l.Swing > 0f));
        if (shown != _outsideShown)
        {
            _outsideShown = shown;
            OutsideShownChanged?.Invoke(shown);
        }

        UpdateOccupancy();
    }

    private void EnsureLink(string door, string plan)
    {
        if (!_cache.TryGetValue(plan, out var layout))
        {
            if (!_asked.Add(door)) return;
            if (Online) RpcId(1, MethodName.RequestPlan, door);
            else LoadPlanOffline(door);
            return;
        }
        if (!_built.TryGetValue(plan, out var node))
        {
            if (!_failed.Contains(plan)) BuildInterior(layout);
            return;
        }
        var e = layout.EntranceFor(door);
        var spot = DoorKey.TryParse(door, out var k) ? DoorIndex.Find(k) : null;
        var link = DoorLink.Create(layout, e, Origin!, spot?.Width, spot?.Height);
        link.Open = _doors.ContainsKey(door);
        link.Leaf = node.Leaf(door);
        link.Shutter = node.Shutter(door);
        link.Shutter?.SetSwing(link.Swing);
        if (link.Leaf == null && DoorLeaf.OnFacade(link.Hang))
        {
            // a barn's pair or a garage's roll-up door hangs on the facade, and lives as long as the link
            link.Leaf = DoorLeaf.CreateOnFacade(door, link.Outside, link.OutsideWidth, link.OutsideHeight,
                link.Hang, layout.DressedKind(), _material!);
            AddChild(link.Leaf);
            link.Leaf.SetSwing(link.Swing);
        }
        _portals?.Attach(link);
        _links[door] = link;
    }

    private void DropLink(DoorLink link)
    {
        _portals?.Detach(link);
        if (link.Leaf is { Outward: true } pair) pair.QueueFree();
        else link.Leaf?.SetSwing(0);
        link.Shutter?.SetSwing(0);
        _links.Remove(link.Door);
    }

    private async void LoadPlanOffline(string door)
    {
        try
        {
            if (await GetOrCreate(door) is { } layout) ReceivePlan(layout, door);
        }
        catch (Exception e) { GD.PushError($"[interior] plan for {door}: {e}"); }
        finally { _asked.Remove(door); }
    }

    private async void BuildInterior(InteriorLayout layout)
    {
        if (!_building.Add(layout.Key) || Origin == null) return;
        try
        {
            // mesh arrays and the ArrayMesh off the main thread (RenderingServer calls are queued,
            // as for terrain tiles); a tall block is a few thousand boxes
            var material = _material ??= Styles.StyleKit.Material(Styles.MaterialRole.Interior);
            var (data, meshes) = await Task.Run(() =>
            {
                var d = InteriorMeshBuilder.Build(layout);
                return (d, InteriorNode.BuildMeshes(d, material));
            });
            if (!IsInsideTree() || _built.ContainsKey(layout.Key)) return;
            var node = InteriorNode.Create(layout, data, material, PlacementFor(layout, Origin), meshes, Origin);
            AddChild(node);
            _built[layout.Key] = node;
            // the collision BVH a frame later, so the two costs do not land on one frame (#221)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (IsInstanceValid(node)) node.AddBody(data.Collision);
        }
        catch (Exception e)
        {
            GD.PushError($"[interior] building {layout.Key} failed: {e}");
            BuildFailed(layout.Key);
        }
        finally { _building.Remove(layout.Key); }
        Maintain();
    }

    /// <summary>
    /// An interior that threw while being built: never a door left open onto nothing. What was made of it
    /// goes, the door this client opened to it shuts, and the player is told.
    /// </summary>
    private void BuildFailed(string plan)
    {
        _failed.Add(plan);
        if (_built.Remove(plan, out var half) && IsInstanceValid(half)) half.QueueFree();
        Hint("This building's inside could not be made: the door shuts.");
        if (_openedHere is { } door && _doors.GetValueOrDefault(door) == plan)
        {
            GD.Print($"[interior] shutting {door}: its inside could not be made");
            AskDoor(door, false);
        }
    }

    /// <summary>The built interior a point far underground is in (nearest by plan position), if any.</summary>
    public string? PlanAt(Vector3 at) => InteriorNode.PlanAt(_built.Values, at);

    // ---- client: walking through ------------------------------------------------------------------

    /// <summary>
    /// Before the local player moves: standing in an open doorway outside, they are let through
    /// the building's shell (which has no hole in it) so they can reach the sill. Mounted, only a
    /// garage's or a barn's doorway, and only a vehicle that fits it (<see cref="Fits"/>).
    /// </summary>
    public void BeforeMove(FootPlayer p)
    {
        // the state here (the bodies let through, the interior stood in) is the local player's: offline the bots' bodies move on
        // this peer too, and one in the doorway kept the player out of it (#2342). A bot goes through by BotPass
        if (p.Bot || p.Npc) return;
        // moved out by the game and not through a door (a reset, a placement): still "inside" 3 km up, no door let them in again (#2342)
        if (p.Indoors && !InInteriorSpace(p.GlobalPosition))
        {
            GD.Print($"[interior] the player was moved out of {p.InteriorKey}: outside again");
            Leave(p);
        }
        _pass.Clear();
        if (!p.Indoors)
            foreach (var link in _links.Values)
            {
                if (!link.Passable || !Fits(p, link)) continue;
                bool inDoorway = p.DoorwayBox is { } box
                    ? link.InOutsideDoorway(p.GlobalPosition, -p.GlobalTransform.Basis.Z, box.HalfWidth, box.HalfLength)
                    : link.InOutsideDoorway(p.GlobalPosition, 0.32f);
                if (!inDoorway) continue;
                BuildingBodies?.Invoke(link.Tile, p.GlobalPosition, _pass);
                break;
            }
        if (_pass.Count == 0 && _passing.Count == 0) return;
        foreach (var old in _passing)
            if (!_pass.Contains(old) && IsInstanceValid(old)) p.RemoveCollisionExceptionWith(old);
        foreach (var body in _pass)
            if (!_passing.Contains(body)) p.AddCollisionExceptionWith(body);
        _passing.Clear();
        _passing.AddRange(_pass);
    }

    /// <summary>How far from a street door's sill, along and across, a bot gives way to the local player, m.</summary>
    private const float GiveWayDeep = 3.5f, GiveWayAside = 1.5f;

    /// <summary>
    /// Client: whether a bot standing at <paramref name="bot"/> gives way to the local player, who walks through it (#2342): at a street door, on
    /// either side of the sill, and anywhere in a convention's building. By place alone, so it holds for the remote copy of a server's bot.
    /// </summary>
    public bool BotGivesWay(Vector3 bot)
    {
        bool inside = InInteriorSpace(bot);
        if (inside && _current is { } here && InteriorGenerator.IsCon(here.Type)) return true;
        foreach (var link in _links.Values)
        {
            var p = (inside ? link.Inside : link.Outside).AffineInverse() * bot;
            if (Mathf.Abs(p.X) < link.OutsideWidth / 2 + GiveWayAside && Mathf.Abs(p.Z) < GiveWayDeep && Mathf.Abs(p.Y) < 2f) return true;
        }
        return false;
    }

    /// <summary>
    /// Whether <paramref name="point"/> (a face a climbing ray hit) is on the facade inside an open or
    /// opening doorway, jambs and lintel included. The facade has no hole: the climb grabbed the shell a
    /// walker is let through (<see cref="BeforeMove"/> excepts the body for the move, not for rays).
    /// </summary>
    public bool InOpenDoorway(Vector3 point)
    {
        foreach (var link in _links.Values)
        {
            // swinging open counts too: the walker pushing into it waits for the leaf, not a climb
            if (!link.Open && link.Swing <= 0f) continue;
            var p = link.Outside.AffineInverse() * point;
            if (Math.Abs(p.X) < link.HalfPass + 0.4f && p.Y > -0.5f && p.Y < link.PassHeight + 0.5f && p.Z > -1f && p.Z < 0.5f)
                return true;
        }
        return false;
    }

    /// <summary>After the local player moved from <paramref name="before"/>: across a sill, into the other side.</summary>
    public void AfterMove(FootPlayer p, Vector3 before)
    {
        if (p.Bot) { StepBot(p, before); return; }   // over a sill, or let out of where it was stuck (#2342)
        if (p.Npc) return;   // as BeforeMove
        foreach (var link in _links.Values)
        {
            bool inside = p.Indoors;
            // Out is let through whatever the door is doing: swinging, its leaf is not solid yet
            // but the door is not passable, and a leaf going solid can push someone standing in it
            // out through the hole. Past the hole is only the void under the terrain. In, the
            // facade's shell stops anyone the door does not let through.
            if (!inside && !link.Passable) continue;
            if (inside && p.InteriorKey != link.Plan) continue;
            if (!Fits(p, link)) continue;
            var frame = (inside ? link.Inside : link.Outside).AffineInverse();
            var a = frame * before;
            var b = frame * p.GlobalPosition;
            // out counts just past the sill too: eased apart from another body (SeparateFromPlayers), a body is over it before its move
            bool past = inside && a.Z >= 0 && b.Z >= 0 && b.Z < 0.6f;
            bool crossed = past || (inside ? a.Z < 0 && b.Z >= 0 : a.Z >= 0 && b.Z < 0);
            if (!crossed) continue;
            var at = past ? b : a.Lerp(b, a.Z / (a.Z - b.Z));
            // out: anywhere through the hole, it has no other side
            float half = inside ? link.InsideWidth / 2 : link.HalfPass;
            if (Mathf.Abs(at.X) > half || at.Y < -1.2f || at.Y > 1.2f) continue;
            Cross(p, link, inward: !inside);
            return;
        }
    }

    /// <summary>
    /// Whether the local player can pass a doorway as they are: on foot any, mounted a garage's or a
    /// barn's with a vehicle lower than the opening (a flyer never).
    /// </summary>
    private static bool Fits(FootPlayer p, DoorLink link) =>
        p.Ride == RideKind.OnFoot
        || link.VehicleDoor && p.DoorwayBox is { } box && box.Height < link.PassHeight - 0.05f;

    private void Cross(FootPlayer p, DoorLink link, bool inward)
    {
        if (inward && !_cache.ContainsKey(link.Plan)) return;
        var map = inward ? link.ToInside : link.ToOutside;
        var at = map * p.GlobalPosition;
        if (inward)
        {
            // a sill a little above the street: step up onto the floor, never into the slab under it
            var local = link.Inside.AffineInverse() * at;
            if (local.Y < 0.02f) at = link.Inside * new Vector3(local.X, 0.02f, local.Z);
        }
        var x = map.Basis.X;
        float turn = Mathf.Atan2(-x.Z, x.X);
        p.CrossDoor(inward ? link.Plan : null, at, turn, map.Basis);
        _current = inward ? _cache[link.Plan] : null;

        if (Online) RpcId(1, MethodName.RequestCross, link.Door, inward);
        else SetPlayerSpace(MyId, inward ? link.Plan : "");
        BeforeMove(p);
        Maintain();
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestCross(string door, bool inward)
    {
        if (!Multiplayer.IsServer()) return;
        long sender = Multiplayer.GetRemoteSenderId();
        // through a door that is open, or has just shut behind them
        if (!_planKeys.TryGetValue(door, out var plan))
        {
            GD.Print($"[interior] {sender}'s crossing of {door} ignored: no plan known for that door here");
            return;
        }
        Broadcast(sender, inward ? plan : "");
    }

    /// <summary>
    /// Whether a camera arm from <paramref name="from"/> to <paramref name="to"/>, in the player's
    /// space, reaches through an open doorway: where along it (0..1), the map into the space on
    /// the far side, and the building collision the arm must ignore at the sill.
    /// </summary>
    public bool ArmThroughDoor(FootPlayer p, Vector3 from, Vector3 to, out float t, out Transform3D map, out Rid pass)
    {
        t = 0;
        map = Transform3D.Identity;
        pass = default;
        foreach (var link in _links.Values)
        {
            if (!link.Passable) continue;
            bool inside = p.Indoors;
            if (inside && p.InteriorKey != link.Plan) continue;
            var frame = (inside ? link.Inside : link.Outside).AffineInverse();
            var a = frame * from;
            var b = frame * to;
            if (!(inside ? a.Z < 0 && b.Z > 0 : a.Z > 0 && b.Z < 0)) continue;
            float s = a.Z / (a.Z - b.Z);
            var at = a.Lerp(b, s);
            if (Mathf.Abs(at.X) > link.HalfPass || at.Y < 0.1f || at.Y > link.PassHeight - 0.1f) continue;
            t = s;
            map = inside ? link.ToOutside : link.ToInside;
            _pass.Clear();
            BuildingBodies?.Invoke(link.Tile, link.Outside.Origin, _pass);
            pass = _pass.Count > 0 ? _pass[0].GetRid() : default;
            _pass.Clear();
            return true;
        }
        return false;
    }

    /// <summary>The door nearest someone outside at <paramref name="at"/> that E could work, if any.</summary>
    public string? OutsideDoorInReach(Vector3 at) => DoorIndex.NearestEntrance(at, DoorReach, OpenReachOutside)?.Key.ToString();

    /// <summary>
    /// The door E works for <paramref name="player"/> outside, if any: of the doors in reach, the
    /// one they look at the facade of before a nearer one at their back.
    /// </summary>
    public string? OutsideDoorInReach(FootPlayer player) => OutsideEntry(player)?.Key.ToString();

    /// <summary>
    /// The door <see cref="OutsideDoorInReach(FootPlayer)"/> names, as the index has it (its outline, #1286); none
    /// when a seat in reach is nearer than it (a venue's terrace stands at its own door, #1292, #1385: E sits there).
    /// </summary>
    private DoorIndex.Entry? OutsideEntry(FootPlayer player)
    {
        if (DoorIndex.FacedEntrance(player.GlobalPosition, -player.Camera.GlobalBasis.Z, DoorReach, OpenReachOutside) is not { } e) return null;
        var outward = new Vector3(e.Outward.X, 0, e.Outward.Z).Normalized();
        var doorway = e.World + Vector3.Up * Math.Min(1.2f, e.Height / 2);
        // in sight (#2342 note 5): from in front of the facade, never round the building's corner
        if (!Items.InteractAim.Sees(player, doorway + outward * 0.25f, 0.1f)) return null;
        if (player.SitInReach() is { } seat)
        {
            // the seat when it is looked at before the door (#2342 note 6); looking at neither, the nearer, as before
            var at = player.GlobalPosition;
            bool nearer = new Vector2(seat.Hip.X - at.X, seat.Hip.Z - at.Z).Length() < new Vector2(e.World.X - at.X, e.World.Z - at.Z).Length();
            if (Items.InteractAim.Prefers(player, seat.Hip, 0.3f, doorway, e.Width / 2, nearer)) return null;
        }
        return e;
    }

    /// <summary>Extra reach in front of a door from outside: an open barn pair's leaves stand out there.</summary>
    private float OpenReachOutside(DoorIndex.Entry e) =>
        DoorLeaf.SwingsOut(e.Hang) && _doors.ContainsKey(e.Key.ToString())
            ? DoorLeaf.OpenReach(e.Hang, e.Width) : 0f;

    /// <summary>The entrance the player is standing at, on its own floor (the ground floor but for a raised door, #827), if any.</summary>
    private EntrancePlan? ExitAt(FootPlayer player)
    {
        if (!player.Indoors || _current == null || CurrentNode is not { } node) return null;
        var local = node.ToLocal(player.GlobalPosition);
        var plan = _current;
        // on the entrance's floor only: never a cellar's, nor the floor under a raised door
        bool OnItsFloor(EntrancePlan e)
        {
            float y = local.Y - plan.EntranceY(e);
            return y <= plan.StoreyHeight - 0.5f && y >= -0.5f;
        }
        var at = new Vector2(local.X, local.Z);
        var kind = _current.DressedKind();
        // to the doorway, not its centre: a barn's is 10 m wide. An open leaf swung into the
        // room is in reach as far in as it stands.
        float Distance(EntrancePlan e)
        {
            var inward = new Vector2(e.InX, e.InZ).Normalized();
            var rel = at - new Vector2(e.X, e.Z);
            float along = Math.Max(0, Math.Abs(rel.Dot(new Vector2(-inward.Y, inward.X))) - e.Width / 2);
            float into = rel.Dot(inward);
            float deeper = !DoorLeaf.OnFacade(e.Hang) && _doors.ContainsKey(e.Door)
                ? DoorLeaf.OpenReach(e.Hang, e.Width) : 0f;
            float depth = into < 0 ? -into : Math.Max(0, into - deeper);
            return Mathf.Sqrt(along * along + depth * depth);
        }
        // in sight (#2342 note 5): the doorway seen from the eyes, a hand's breadth into the room, never a way out
        // behind the wall of the room next to it (an open leaf collides with nothing)
        bool InSight(EntrancePlan e)
        {
            var inward = new Vector2(e.InX, e.InZ).Normalized();
            return Items.InteractAim.Sees(player, node.ToGlobal(new Vector3(e.X + inward.X * 0.25f, plan.EntranceY(e) + 1.2f, e.Z + inward.Y * 0.25f)), 0.1f);
        }
        return _current.AllEntrances()
            .Where(e => OnItsFloor(e) && Distance(e) <= ExitReach && InSight(e))
            .MinBy(Distance);
    }

    /// <summary>Whether the player is inside, at a door (where E works the door, not a cupboard).</summary>
    public bool AtExit(FootPlayer player) => ExitAt(player) != null;

    /// <summary>Drops the player's indoor state without walking out: a teleport is moving them anyway.</summary>
    public void Leave(FootPlayer player)
    {
        player.LeaveInterior(null, 0);
        _current = null;
        if (Online) RpcId(1, MethodName.RequestExit);
        else SetPlayerSpace(MyId, "");
        Maintain();
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestExit()
    {
        if (!Multiplayer.IsServer()) return;
        Broadcast(Multiplayer.GetRemoteSenderId(), "");
    }

    /// <summary>The interior's transform: under its building, turned so its front wall faces the street.</summary>
    public static Transform3D PlacementFor(InteriorLayout l, WorldOrigin origin)
    {
        BuildingKey.TryParse(l.Key, out var key);
        var tile = key.Tile;
        // an earth leaf's building (#1704): InteriorBaseY under the leaf's own anchor plane, turned with its axes, so every
        // peer puts it at the same place on the Earth. A world Y is a height over the frame's own tangent plane there, and
        // a client's frame (re-anchored under its camera) and the server's tilt by the arc between their anchors: 3 km
        // down, 2 km apart, the interior was ~1 m off from one to the other, and the server saw a rider out of the cabin
        // It goes down to InteriorBaseY above sea level (LHN95, as the flat world's world Y): the leaf's anchor plane is the
        // ellipsoid's, ~50 m under it in Switzerland, and an interior 50 m low tripped the indoor fall rescue
        if (Terrain.Leaves.LeafStandIn.IsStandIn(tile))
        {
            double anchorAlt = GlobalPos.OfTile(tile, l.CenterX, 0, l.CenterZ).Alt;
            return origin.TileTransform(tile) * new Transform3D(new Basis(Vector3.Up, l.Yaw), new Vector3(l.CenterX, (float)(InteriorBaseY - anchorAlt), l.CenterZ));
        }
        var at = origin.TileTransform(tile) * new Vector3(l.CenterX, 0, l.CenterZ);
        return new Transform3D(new Basis(Vector3.Up, l.Yaw), new Vector3(at.X, InteriorBaseY, at.Z));
    }

    // ---- client: occupancy cues ---------------------------------------------------------------------

    /// <summary>
    /// Buildings other players are in, for the facade shader and the muffled sounds. A building
    /// whose door stands open near us is left out: it is seen and heard for real, through the doorway.
    /// </summary>
    private void UpdateOccupancy()
    {
        var counts = new Dictionary<string, int>();
        long me = MyId;
        foreach (var (peer, key) in _spaces)
            if (peer != me && key.Length > 0) counts[key] = counts.GetValueOrDefault(key) + 1;
        foreach (var l in _links.Values) counts.Remove(l.Plan);
        if (_current != null) counts.Remove(_current.Key);

        _occupied.Clear();
        foreach (var (plan, n) in counts)
        {
            if (!_boxes.TryGetValue(plan, out var box)) { FetchBox(plan); continue; }
            if (box is { } b) _occupied.Add(b with { Count = n });
        }
        var near = LocalPlayer?.Invoke() is { } p && IsInstanceValid(p) ? p.GlobalPosition : Vector3.Zero;
        _occupied.Sort((x, y) => x.Center.DistanceSquaredTo(near).CompareTo(y.Center.DistanceSquaredTo(near)));

        string key2 = string.Join(";", _occupied.Take(8).Select(o => $"{o.Center}:{o.Count}"));
        if (key2 == _occupancyKey || OccupancySink == null) return;
        _occupancyKey = key2;
        var boxes = new Vector4[8];
        var axes = new Vector4[8];
        int count = Math.Min(8, _occupied.Count);
        for (int i = 0; i < count; i++)
        {
            var o = _occupied[i];
            boxes[i] = new Vector4(o.Center.X, o.Center.Z, o.HalfWidth, o.HalfDepth);
            axes[i] = new Vector4(o.Axis.X, o.Axis.Y, Mathf.Clamp(0.5f + 0.25f * (o.Count - 1), 0f, 1f), 0);
        }
        OccupancySink(boxes, axes, count);
    }

    /// <summary>
    /// The origin moved (#185). The interiors and their doorway quads are nodes and have moved;
    /// the doorway frames and the occupied buildings' boxes are kept here.
    /// </summary>
    public void OnOriginShifted(Core.OriginShift shift)
    {
        foreach (var link in _links.Values)
        {
            link.Shift(shift);
            DoorPortals.Moved(link);
        }
        foreach (var plan in _boxes.Keys.ToList())
            if (_boxes[plan] is { } box) _boxes[plan] = box with { Center = shift.Point(box.Center) };
    }

    private async void FetchBox(string plan)
    {
        _boxes[plan] = null;
        if (Source == null || Origin == null || !BuildingKey.TryParse(plan, out var k)) return;
        try
        {
            var tile = await Source.LoadBuildingsAsync(k.Tile);
            if (tile == null || k.Index < 0 || k.Index >= tile.Buildings.Count
                || BuildingTypes.For(tile).Boxes[k.Index] is not { } box) return;
            var xf = Origin.TileTransform(k.Tile);
            var b = tile.Buildings[k.Index];
            // the box's axis is its tile's: turned with an earth leaf's stand-in (#1799)
            var axis = xf.Basis * new Vector3(box.AxisU.X, 0, box.AxisU.Y);
            _boxes[plan] = new BuildingSounds.Occupied(xf * new Vector3(box.Center.X, b.MinY + 1.2f, box.Center.Y),
                xf.Basis.IsEqualApprox(Basis.Identity) ? box.AxisU : new Vector2(axis.X, axis.Z).Normalized(), box.Width / 2, box.Depth / 2, 0);
        }
        catch (Exception e) { GD.PushWarning($"[interior] box of {plan}: {e.Message}"); }
    }

    // ---- per frame ------------------------------------------------------------------------------------

    private void Hint(string text)
    {
        if (_prompt == null) return;
        _prompt.Text = text;
        _prompt.Visible = true;
        _hintTimer = 2.5;
    }

    public override void _Process(double delta)
    {
        if (Authoritative)
        {
            TickDoors(delta);
            TickLifts();
            TickBotRooms(delta);
            TickRoomDoors(delta);
        }
        if (!_presenting) return;
        PresentLifts();
        PresentInnerDoors(delta);

        if (_requestingDoor != null && (_requestTimer -= delta) <= 0) _requestingDoor = null;
        OpenForVehicle(delta);

        // the leaves swing toward what the server says, a big one slower
        foreach (var link in _links.Values)
        {
            float target = link.Open ? 1f : 0f;
            if (link.Swing == target) continue;
            link.Swing = Mathf.MoveToward(link.Swing, target, (float)delta / link.SwingSeconds);
            link.SetLeaves(link.Swing);
            if (link.Swing <= 0f) Maintain();
        }

        _maintain -= delta;
        if (_maintain <= 0)
        {
            _maintain = 0.25;
            Maintain();
        }

        if (_sounds != null && Audio.Ears.Of(this) is { } ear)
            _sounds.Tick(delta, ear, _occupied, StreetSource(ear));

        ClearOfToast();
        UpdatePrompt(delta);
    }

    /// <summary>Inside, the way out nearest the listener, and how open it stands.</summary>
    private (Vector3, float)? StreetSource(Vector3 listener)
    {
        if (_current == null || CurrentNode is not { } node) return null;
        (Vector3, float)? best = null;
        float bestD = 12f;
        foreach (var e in _current.AllEntrances())
        {
            var at = node.GlobalTransform * new Vector3(e.X, _current.EntranceY(e) + 1.2f, e.Z);
            float d = at.DistanceTo(listener);
            if (d >= bestD) continue;
            bestD = d;
            best = (at, _links.TryGetValue(e.Door, out var l) ? l.Swing : 0f);
        }
        return best;
    }

    /// <summary>
    /// What E acts on now when the floating line says it (the bar's own rows aside), its key tag cut off, or null:
    /// the phone's overlay makes its button from it (#1353, <c>ClientWorld.Prompts</c>).
    /// </summary>
    public string? Floating { get; private set; }
    private string? _floatingRaw;

    /// <summary>"[E] Open the door" without its "[E] ": the overlay's button names the key itself.</summary>
    private static string Untagged(string text)
    {
        string tag = InputHints.Tag(PlayerInput.InteractMount) + " ";
        return text.StartsWith(tag, StringComparison.Ordinal) ? text[tag.Length..] : text;
    }

    /// <summary>The floating line as it stands on the screen (checks), "" when hidden: <see cref="Interacting"/> is what it should say.</summary>
    public string PromptShown => _prompt is { Visible: true } ? _prompt.Text : "";

    /// <summary>Where the floating line is written (checks).</summary>
    public Rect2 PromptRect => _prompt == null ? default : Items.InventoryUi.Words(_prompt);

    /// <summary>A toast is written where the floating line is: the line steps over it while it is read, so both are (#2342).</summary>
    private void ClearOfToast()
    {
        bool toast = Items.ItemController.Instance?.Ui.ToastShowing == true;
        if (_prompt == null || toast == _promptRaised) return;
        _promptRaised = toast;
        float by = toast ? -PromptStep : PromptStep;
        _prompt.OffsetTop += by;
        _prompt.OffsetBottom += by;
    }

    /// <summary>What E does has just changed by the player's own hand (a list's pick moved): the line says so in this frame, not at its next look.</summary>
    public void RefreshPrompt()
    {
        _promptTimer = 0;
        UpdatePrompt(0);
    }

    private void UpdatePrompt(double delta)
    {
        if (_prompt == null) return;
        // a hint holds the line a moment; the outline still follows what E would act on
        bool hint = _hintTimer > 0;
        if (hint) _hintTimer -= delta;
        _promptTimer -= delta;
        if (_promptTimer > 0) return;
        _promptTimer = 0.15;

        var p = LocalPlayer?.Invoke();
        Items.Interaction? hit = null;
        var outranks = Items.Outranking.None;
        // what E would act on, its words and its outline from one rule (#1286, InteriorManager.Interact)
        if (p != null && IsInstanceValid(p) && p.IsViewing && p.Ride == RideKind.OnFoot && !UiFocus.TextEntryActive)
            hit = Interacting(p, out outranks);
        PointOutline(hit, outranks);
        Offers = hit != null;
        string? floatingNow = hit is { InBar: false } shown ? shown.Text : null;
        if (floatingNow != _floatingRaw)
        {
            _floatingRaw = floatingNow;
            Floating = floatingNow == null ? null : Untagged(floatingNow);
        }
        if (hint) return;
        // a bar row's words are in the prompt bar (ClientWorld.Prompts), from the same call
        string? text = hit is { InBar: false } floating ? floating.Text : null;
        _prompt.Visible = text != null;
        if (text != null) _prompt.Text = text;
    }

    // ---- plans: memory, disk, generator --------------------------------------------------------

    /// <summary>
    /// The stored plan for the building behind a door, or a new one generated and stored now.
    /// Every door of a church leads to the church's one plan. Concurrent requests for the same
    /// building share one generation, so two players at one door get one house.
    /// </summary>
    public Task<InteriorLayout?> GetOrCreate(string door)
    {
        // a known plan answers synchronously: offline loot takes a whole container in one loop,
        // and relies on each take completing before the next
        if (_planKeys.TryGetValue(door, out var known) && _cache.TryGetValue(known, out var cached))
            return Task.FromResult<InteriorLayout?>(cached);
        return Resolve(door);
    }

    private async Task<InteriorLayout?> Resolve(string door)
    {
        var source = Source!;
        string key = await Task.Run(() => PlanKey(source, door));
        _planKeys[door] = key;
        if (_cache.TryGetValue(key, out var hit)) return hit;
        if (_pending.TryGetValue(key, out var running)) return await running;
        string dir = _storeDir;
        var task = Task.Run(() => LoadOrGenerate(source, dir, key));
        _pending[key] = task;
        return await Finish(key, task);
    }

    /// <summary>The key a door's interior is stored under: the group's primary building, for a door of a group.</summary>
    public static async Task<string> PlanKey(IChunkSource source, string door)
    {
        if (!DoorKey.TryParse(door, out var k)) return door;
        var tile = await source.LoadBuildingsAsync(k.Tile);
        if (tile == null || k.Index < 0 || k.Index >= tile.Buildings.Count) return k.Building.ToString();
        // a group is planned under its primary building; a building's extra doors (#498) all share
        // its one plan, so the slot never reaches a plan key
        return BuildingTypes.For(tile).GroupOf(k.Index) is { } g
            ? new BuildingKey(k.TileE, k.TileN, g.Primary).ToString() : k.Building.ToString();
    }

    private async Task<InteriorLayout?> Finish(string key, Task<InteriorLayout?> task)
    {
        try
        {
            var layout = await task;
            if (layout != null)
            {
                _cache[key] = layout;
                Occasions.Festivals.Furcon.FurconInteriors.Planned(layout);   // the convention's rooms are places (#2342)
                _planKeys[layout.Key] = key;
            }
            return layout;
        }
        finally { _pending.Remove(key); }
    }

    public static async Task<InteriorLayout?> LoadOrGenerate(IChunkSource source, string storeDir, string keyText)
    {
        if (!BuildingKey.TryParse(keyText, out var key)) return null;
        var tile = await source.LoadBuildingsAsync(key.Tile);
        if (tile == null || key.Index < 0 || key.Index >= tile.Buildings.Count) return null;
        // a group is planned, and stored, once: under its primary building
        if (BuildingTypes.For(tile).GroupOf(key.Index) is { } group)
            key = new BuildingKey(key.TileE, key.TileN, group.Primary);
        var building = tile.Buildings[key.Index];
        string print = InteriorGenerator.GroupPrint(tile, key.Index);

        // a leaf's building by its Earth identity in its leaf's folder (#1726), a flat tile's by its index
        string path = Terrain.Leaves.LeafTileName.TryLeaf(key.Tile, out var leaf)
            ? Path.Combine(storeDir, leaf.FileStem, $"{EarthStores.Building(key.ToString())}.json")
            : Path.Combine(storeDir, $"{key.TileE}_{key.TileN}", $"{key.Index}.json");
        if (File.Exists(path) && InteriorLayout.FromJson(await File.ReadAllTextAsync(path)) is { } stored
            && stored.Matches(building, print))
            return stored;

        var roads = await source.LoadRoadsAsync(key.Tile);
        var grid = await source.LoadChunkAsync(key.Tile);
        var layout = InteriorGenerator.Generate(tile, key.Index, roads, grid);
        if (layout == null) return null;

        var problems = InteriorValidator.Validate(layout);
        if (problems.Count > 0)
            GD.PushWarning($"[interior] {keyText}: {string.Join("; ", problems.Take(3))}");

        // Only a cache, and every writer stores the same plan. Games sharing one user:// (a check's
        // clients, a server beside its client) plan a building at once: a shared ".part" was open
        // in another process, and the throw took the caller's plan with it (#1401).
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = $"{path}.{Guid.NewGuid():N}.part";
        try
        {
            await File.WriteAllTextAsync(tmp, layout.ToJson());
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Windows refuses to replace a file another game is reading: it holds the same plan
            try { File.Delete(tmp); } catch (IOException) { }
        }
        return layout;
    }
}

/// <summary>One built interior: its mesh, its collision and its front doors' leaves, placed under its building.</summary>
public partial class InteriorNode : Node3D
{
    private readonly Dictionary<string, DoorLeaf> _leaves = new();
    private readonly Dictionary<string, DoorLeaf> _shutters = new();

    public InteriorLayout Layout { get; private init; } = null!;

    /// <summary>This interior's material: its light table and its frame (#388).</summary>
    private ShaderMaterial? _lit;

    public override void _Notification(int what)
    {
        // the shader lights in the interior's own frame: world -> local, kept through origin shifts
        if (_lit != null && (what == NotificationTransformChanged || what == NotificationEnterTree) && IsInsideTree())
            _lit.SetShaderParameter("interior_frame", new Projection(GlobalTransform.AffineInverse()));
    }

    /// <summary>
    /// The interior a point far underground is in: the one whose plan contains it (a metre of
    /// slack), else the nearest. Nearest alone is wrong just outside a doorway, where the
    /// neighbour across the street can be closer.
    /// </summary>
    public static string? PlanAt(IEnumerable<InteriorNode> nodes, Vector3 at)
    {
        string? best = null;
        float bestD = float.MaxValue;
        foreach (var node in nodes)
        {
            if (!node.IsInsideTree()) continue;
            var local = node.ToLocal(at);
            if (Math.Abs(local.X) <= node.Layout.Width / 2 + 1f && Math.Abs(local.Z) <= node.Layout.Depth / 2 + 1f)
                return node.Layout.Key;
            var o = node.GlobalPosition;
            float d = new Vector2(o.X - at.X, o.Z - at.Z).Length();
            if (d < bestD) { bestD = d; best = node.Layout.Key; }
        }
        return best;
    }

    /// <summary>The interior whose plan holds a point (half a metre of slack), if any.</summary>
    public static InteriorNode? Containing(IEnumerable<InteriorNode> nodes, Vector3 at)
    {
        foreach (var node in nodes)
        {
            if (!node.IsInsideTree()) continue;
            var local = node.ToLocal(at);
            if (Math.Abs(local.X) <= node.Layout.Width / 2 + 0.5f && Math.Abs(local.Z) <= node.Layout.Depth / 2 + 0.5f
                && local.Y > node.Layout.FloorY(0) - 1f && local.Y < node.Layout.FloorY(Math.Max(1, node.Layout.Floors.Count)) + 1f)
                return node;
        }
        return null;
    }

    /// <summary>The leaf of the door a given building key names, if this interior has that entrance.</summary>
    public DoorLeaf? Leaf(string door) => _leaves.TryGetValue(door, out var l) ? l : null;
    /// <summary>A barn door's pair as seen from in here (<see cref="DoorLeaf.CreateShutter"/>).</summary>
    public DoorLeaf? Shutter(string door) => _shutters.TryGetValue(door, out var l) ? l : null;

    // ---- gun lockers and safes (#165) ----------------------------------------------------------

    private readonly Dictionary<int, Node3D> _lockDoors = new();
    private readonly HashSet<int> _lockOpen = new();
    private const float LockOpenAngle = 1.9f;

    /// <summary>Whether the door of the locked container at this furniture index is shown open.</summary>
    public bool IsLockOpen(int furniture) => _lockOpen.Contains(furniture);

    /// <summary>Swings a gun locker's or safe's door open (or shut, on a restock); animated or at once.</summary>
    public void SetLockOpen(int furniture, bool open, bool animate)
    {
        if (!_lockDoors.TryGetValue(furniture, out var hinge)) return;
        if (open) _lockOpen.Add(furniture); else _lockOpen.Remove(furniture);
        float to = open ? -LockOpenAngle : 0f;
        if (!animate || !hinge.IsInsideTree()) { hinge.Rotation = new Vector3(0, to, 0); return; }
        var tween = hinge.CreateTween();
        tween.TweenProperty(hinge, "rotation:y", to, 0.9).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
    }

    private static void AddLockDoors(InteriorNode node, Material material)
    {
        var l = node.Layout;
        for (int i = 0; i < l.Furniture.Count; i++)
        {
            var f = l.Furniture[i];
            if (!Loot.LootTables.IsLocked(f.Type)) continue;
            var data = InteriorMeshBuilder.LockDoor(f);
            using var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = data.Vertices;
            arrays[(int)Mesh.ArrayType.Color] = data.Colors;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(0, material);
            // the piece's frame (back to -Z, turned), then its left front edge: the hinge
            var piece = new Transform3D(new Basis(Vector3.Up, f.Turns * Mathf.Pi / 2), new Vector3(f.X, l.FloorY(f.Floor) + f.Lift, f.Z));
            var mount = new Node3D { Name = $"Lock{i}", Transform = piece * new Transform3D(Basis.Identity, new Vector3(-f.W / 2, 0, f.D / 2)) };
            var hinge = new Node3D { Name = "Hinge" };
            hinge.AddChild(new MeshInstance3D { Name = "Door", Mesh = mesh });
            mount.AddChild(hinge);
            node.AddChild(mount);
            node._lockDoors[i] = hinge;
        }
    }

    // ---- pallets a forklift can lift (#583) ----------------------------------------------------

    /// <summary>
    /// Every forklift parked in the hall as a sleeping vehicle (<see cref="ParkedForklift"/>, #630):
    /// out of the merged mesh, solid, and woken by being aimed at. <paramref name="origin"/> only
    /// names its slot in LV95; a probe that builds a hall by hand passes none, and gets a forklift
    /// that is drawn and solid but wakes nothing.
    /// </summary>
    private static void AddForklifts(InteriorNode node, WorldOrigin? origin)
    {
        var l = node.Layout;
        origin ??= WorldOrigin.SwissDefault();
        for (int i = 0; i < l.Furniture.Count; i++)
        {
            if (!HallForklifts.IsParked(l.Furniture[i]) || HallForklifts.SlotOf(l, i, origin) is not { } slot) continue;
            if (ParkedForklift.Create(l, i, slot) is { } parked) node.AddChild(parked);
        }
    }

    /// <summary>
    /// Every car standing in the car park's bays as a sleeping vehicle (<see cref="ParkedCars"/>, #558):
    /// out of the merged mesh, solid, and woken by being aimed at. Without an <paramref name="origin"/>
    /// (a probe that builds a hall by hand) they are drawn and solid but wake nothing.
    /// </summary>
    private static void AddBayCars(InteriorNode node, WorldOrigin? origin)
    {
        if (ParkedCars.Create(node.Layout, origin ?? WorldOrigin.SwissDefault()) is { } cars) node.AddChild(cars);
    }

    /// <summary>
    /// Every loose floor pallet as a node of its own (<see cref="Items.PalletNode"/>), the way a gun
    /// locker's door is one: <see cref="InteriorMeshBuilder.Build"/> leaves them out of the merged
    /// mesh, so a forklift can lift one and leave the floor bare. A pallet already forked away this
    /// session (<c>PalletService</c>) is hidden as it enters the tree. No plan change.
    /// </summary>
    private static void AddPallets(InteriorNode node, Material material)
    {
        var l = node.Layout;
        for (int i = 0; i < l.Furniture.Count; i++)
        {
            var f = l.Furniture[i];
            if (!InteriorMeshBuilder.IsLoosePallet(f)) continue;
            var pallet = Items.PalletNode.Create(Items.Pallets.HallId(l.Key, i), InteriorMeshBuilder.PalletLoad(f), material);
            pallet.Transform = new Transform3D(new Basis(Vector3.Up, f.Turns * Mathf.Pi / 2), new Vector3(f.X, l.FloorY(f.Floor), f.Z));
            node.AddChild(pallet);
        }
    }

    /// <summary>The interior's visual mesh; safe on a worker thread, like <c>ChunkNode.ToArrayMesh</c>.</summary>
    public static ArrayMesh BuildMesh(InteriorMeshBuilder.MeshData data, Material material)
    {
        Core.ShowcaseTrace.Mark();
        var mesh = new ArrayMesh();
        // a room that is collision only (#2000: a glazed alley, the building draws its glass) has nothing to draw
        if (data.Vertices.Length == 0) return mesh;
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = data.Vertices;
        arrays[(int)Mesh.ArrayType.Color] = data.Colors;
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(0, material);
        return mesh;
    }

    /// <summary>
    /// The meshes of an interior, worker-safe as <see cref="BuildMesh"/>: the whole of it, or in a building drawn a room at a time (#2342) first what is
    /// always drawn, then each room's at its number + 1 (null for a room with nothing to draw).
    /// </summary>
    public static ArrayMesh?[] BuildMeshes(InteriorMeshBuilder.MeshData data, Material material)
    {
        if (data.Parts is not { } parts) return [BuildMesh(data, material)];
        var meshes = new ArrayMesh?[parts.Max(p => p.Room) + 2];
        foreach (var room in parts.GroupBy(p => p.Room))
        {
            var v = new List<Vector3>();
            var c = new List<Color>();
            foreach (var p in room)
            {
                v.AddRange(data.Vertices.AsSpan(p.From, p.To - p.From));
                c.AddRange(data.Colors.AsSpan(p.From, p.To - p.From));
            }
            if (v.Count > 0) meshes[room.Key + 1] = BuildMesh(new InteriorMeshBuilder.MeshData(v.ToArray(), c.ToArray(), []), material);
        }
        return meshes;
    }

    /// <summary>Which rooms are drawn, in a building with room doors (#2342); null in any other, drawn whole.</summary>
    public RoomSight? Sight { get; private set; }

    /// <summary>A bare interior node for a plan, nothing built in it: the outline check's (#1286) stand-in.</summary>
    internal static InteriorNode ForCheck(InteriorLayout layout) => new() { Name = "Interior_" + layout.Key, Layout = layout };

    /// <summary>
    /// Builds the node. Given prebuilt <paramref name="meshes"/> (<see cref="BuildMeshes"/>), the caller adds the collision
    /// itself (<see cref="AddBody"/>); without one, both are built here.
    /// </summary>

    public static InteriorNode Create(InteriorLayout layout, InteriorMeshBuilder.MeshData data, Material material, Transform3D placement,
        ArrayMesh?[]? meshes = null, WorldOrigin? origin = null)
    {
        var node = new InteriorNode { Name = "Interior_" + layout.Key, Transform = placement, Layout = layout };
        // lit by its own windows and lamps (#388): its own material, holding the building's light
        // table, for the rooms and everything in them (leaves, figures, lock doors)
        var lit = Styles.StyleKit.Material(Styles.MaterialRole.Interior);
        var lights = RoomLights.Build(layout);
        lit.SetShaderParameter("room_lights", lights.Texture);
        lit.SetShaderParameter("floor_base", lights.FloorBase);
        lit.SetShaderParameter("storey_height", lights.StoreyHeight);
        lit.SetShaderParameter("floor_count", lights.Floors);
        node._lit = lit;
        node.SetNotifyTransform(true);
        material = lit;
        bool alone = meshes == null;
        meshes ??= BuildMeshes(data, material);
        var room = new MeshInstance3D { Name = "Mesh", Mesh = meshes[0], MaterialOverride = lit };
        node.AddChild(room);
        if (alone) node.AddBody(data.Collision);
        // a church's rat and congregation, which dance to the chess type beat (#370)
        if (data.Figures is { Length: > 0 } figures) node.AddChild(ChurchStage.Create(node, figures, material, room));

        // the front doors, shut: the way out is to open one, not to walk into the void
        foreach (var e in layout.AllEntrances())
        {
            var z = new Vector3(-e.InX, 0, -e.InZ).Normalized();
            var doorway = new Transform3D(new Basis(Vector3.Up.Cross(z), Vector3.Up, z), new Vector3(e.X, layout.EntranceY(e), e.Z));
            var (width, top) = layout.OpeningOf(e);
            var kind = layout.DressedKind();
            // a barn's pair or a garage's roll-up door moves on the facade, with its link; in here
            // only its shut face
            bool pair = DoorLeaf.OnFacade(e.Hang);
            var leaf = pair ? DoorLeaf.CreateShutter(e.Door, doorway, width, top, e.Hang, kind, material)
                : DoorLeaf.Create(e.Door, doorway, width, top, kind, material);
            node.AddChild(leaf);
            leaf.SetSwing(0);
            (pair ? node._shutters : node._leaves)[e.Door] = leaf;
        }
        AddLockDoors(node, material);
        AddPallets(node, material);
        AddForklifts(node, origin);
        AddBayCars(node, origin);
        AddStaff(node);   // a venue's clerk and bartender (#1235)
        AddCon(node, material);   // the convention's fans and Halloween decor (#2342)
        AddPinballs(node, material);   // a venue's pinball machines, each a table to play (#1325)
        AddLaneRigs(node, material);   // a bowling centre's pins, pinsetters and hood balls (#1323)
        AddTableRigs(node);   // pool tables, dartboards, table football, the arcade's games (#1324, #1326)
        AddScreens(node); // a cinema's cat and beams, shown by the booth (#1238)
        VenueMusic.AddTo(node);   // a venue's music in its rooms (#1244)
        Patrons.VenuePatrons.AddTo(node); // its guests at the tables, the machines, in the queues and the halls (#1244)
        // an apartment block's elevator doors and flats' front doors (#557)
        AddLiftDoors(node, material);
        AddInnerDoors(node, material);
        // a mirror over each washbasin (#439)
        WallMirror.AddTo(node, layout);
        if (InteriorGenerator.HasRoomDoors(layout)) node.Sight = RoomSight.AddTo(node, meshes, material);   // last: it sorts what hangs here by room (#2342)
        return node;
    }

    /// <summary>Its collision is in: a body may be put inside.</summary>
    public bool Solid { get; private set; }

    public void AddBody(Vector3[] collision)
    {
        Solid = true;
        // BackfaceCollision: every wall here is a single face, approached from whichever side the
        // player is on; one-sided, half of them would be walked straight through
        var body = new StaticBody3D { Name = "Body" };
        body.AddChild(new CollisionShape3D
        {
            Shape = new ConcavePolygonShape3D { Data = collision, BackfaceCollision = true },
        });
        AddChild(body);
    }
}
