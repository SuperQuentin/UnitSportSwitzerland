using Godot;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Vehicles;

namespace UnitSport.World;

/// <summary>
/// Aircraft parked at the airports' stands (#422): A320s with airstairs docked at L1 and L2, an
/// AN-124 and the military freighter on the cargo apron, for anyone to take. Where they stand is
/// <c>airports.json</c> (the preprocessor's <c>--airports</c>: OSM stands on swissTLM3D's paved
/// area, <see cref="AirportPlanner"/>; a fixture course plans its own), read from the chunk source or
/// <c>--airports &lt;file&gt;</c>. The server decides and places them (<see cref="VehicleManager.Place"/>,
/// the server the authority at rest), so every player sees the same; offline the client does. A
/// stand's aircraft is put there when its tile comes into the rings; one taken away (flown off,
/// wrecked, or cleared when nobody was near) is put back after <see cref="RespawnSeconds"/>, once
/// nothing stands on it and nobody is within <see cref="ClearOfPlayers"/>: its stairs, wherever
/// they were pushed, come back docked with it. A stand stays empty while its aircraft is about (#3281): flown
/// by who took it, or left elsewhere, where it keeps the stand's name and the usual clean-up takes it, never the
/// object containers (<see cref="IsStands"/>). A check every few seconds, nothing per frame. No AI
/// traffic. See <c>docs/notes/world/airports.md</c>.
/// </summary>
public partial class AirportStands : Node
{
    public const string Prefix = "veh_stand_";

    /// <summary>How long a taken aircraft's stand stays empty before a new one is put there, s (checks shorten it).</summary>
    public static double RespawnSeconds { get; set; } = 300;

    /// <summary>Nobody within this of a stand when its aircraft is put back, m: it does not appear under someone's nose.</summary>
    public const float ClearOfPlayers = 300f;

    /// <summary>A stand is filled only with a player within this, m (vehicles further off are cleared as lonely anyway).</summary>
    public static readonly float PlaceRadius = VehicleManager.LonelyDistance - 200f;


    /// <summary>The world's ground: the streamer's, or the earth world's leaves (#1649), whose tile events say where the ground is.</summary>
    private readonly IWorldGround _ground;
    /// <summary>The stands whose tiles have been seen, and since when each stood empty (NaN: filled; -inf: never filled).</summary>
    private readonly Dictionary<string, (AirportStand Stand, double EmptySince)> _stands = new();
    private AirportIndex _index = new();
    /// <summary>A320 stands filled whose stairs are still to come.</summary>
    private readonly HashSet<string> _stairsDue = new();
    private double _sinceCheck;
    private readonly List<Vector3> _players = new();

    /// <summary>Who flies a stand's aircraft now.</summary>
    private readonly Dictionary<string, FootPlayer> _away = new();
    /// <summary>Where a stand's aircraft was when it was last seen parked.</summary>
    private readonly Dictionary<string, GlobalPos> _last = new();

    public static AirportStands? Instance { get; private set; }

    /// <summary>
    /// A stand's aircraft or its stairs, wherever they are now: parked elsewhere it keeps its name. Not for the object containers, which never
    /// let a vehicle go: its stand fills again, and there would be one more each time (#3281).
    /// </summary>
    public static bool IsStands(string name) => name.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>The airports read at boot (empty, never null, before or without any).</summary>
    public AirportIndex Index => _index;

    /// <param name="ground">The world's ground: its tiles' events, its origin, and the airports' file (<see cref="IWorldGround.Content"/>).</param>
    public AirportStands(IWorldGround ground)
    {
        Name = "AirportStands";
        _ground = ground;
    }

    public AirportStands() : this(null!) { }

    public override void _EnterTree() => Instance = this;

    public override async void _Ready()
    {
        _ground.TileEntered += OnTileEntered;
        // a check's server refills sooner (tools/airportnetcheck.sh)
        if (double.TryParse(CmdArgs.Value("--standrespawn"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double respawn))
            RespawnSeconds = respawn;
        var index = await LoadAsync(_ground.Content);
        if (!IsInsideTree()) return;
        _index = index ?? new AirportIndex();
        if (_index.Airports.Count > 0)
            GD.Print($"[airports] {_index.Airports.Count} airports, {_index.Stands().Count()} stands ({string.Join(", ", _index.Airports.Select(a => $"{a.Code} {a.Stands.Count}"))})");
        // the stands whose ground entered before the file was read: the ground already has a height under them
        if (Decides && _ground.Origin is { } origin)
            foreach (var (_, stand) in _index.Stands())
                if (!_stands.ContainsKey(stand.Id) && _ground.TryGetHeight(Flat(origin, stand), out _))
                    _stands[stand.Id] = (stand, double.NegativeInfinity);
    }

    public override void _ExitTree()
    {
        _ground.TileEntered -= OnTileEntered;
        if (Instance == this) Instance = null;
    }

    /// <summary><c>--airports &lt;file&gt;</c> when given (an <c>airports.json</c> tried out beside tiles it was not written into), else the chunk source's.</summary>
    internal static async Task<AirportIndex?> LoadAsync(IChunkSource? source)
    {
        if (CmdArgs.Has("--airportbuses") || CmdArgs.Has("--airportfoot")) return new AirportIndex();   // (a check's: its stands are not these, #3010)
        if (CmdArgs.Value("--airports", notFlag: true) is { } file)
        {
            try { return AirportIndex.FromJson(await System.IO.File.ReadAllTextAsync(file)); }
            catch (Exception e) { GD.PushWarning($"[airports] {file}: {e.Message}"); }
        }
        return source == null ? null : await source.LoadAirportsAsync();
    }

    private bool Decides => Net.NetworkManager.DedicatedServer || Multiplayer.MultiplayerPeer is null or OfflineMultiplayerPeer;

    private void OnTileEntered(GroundTile tile)
    {
        if (!Decides) return;
        foreach (var (_, stand) in _index.Stands())
            if (!_stands.ContainsKey(stand.Id) && On(stand, tile))
                _stands[stand.Id] = (stand, double.NegativeInfinity);   // never filled: as soon as the ground is here
        _sinceCheck = double.MaxValue;
    }

    /// <summary>Whether a stand stands on a tile of the ground: the tile the ground has under it, flat or a leaf (#1649, #1684).</summary>
    private bool On(AirportStand stand, GroundTile tile) =>
        _ground.Origin is { } origin && _ground.TileAt(Flat(origin, stand)) == tile;

    /// <summary>Aircraft that stand elsewhere than the file says, for the flights' sake (#424): from here on that is their stand.</summary>
    private void Move(IReadOnlyDictionary<string, AirportStand> to)
    {
        _movedKnown = true;
        foreach (var a in _index.Airports)
            for (int i = 0; i < a.Stands.Count; i++)
                if (to.TryGetValue(a.Stands[i].Id, out var s))
                {
                    a.Stands[i] = s;
                    _stands.Remove(s.Id);
                    if (_ground.Origin is { } origin && _ground.TryGetHeight(Flat(origin, s), out _)) _stands[s.Id] = (s, double.NegativeInfinity);
                }
    }

    /// <summary>A stand's place in this world, at height nought.</summary>
    private static Vector3 Flat(WorldOrigin origin, AirportStand stand) => origin.ToWorld(stand.E, stand.N, 0);

    private bool _movedKnown;

    public override void _Process(double delta)
    {
        if (!_movedKnown && _index.Airports.Count > 0 && Decides && Airports.Traffic.AirTraffic.Instance?.Moved is { } moved) Move(moved);
        if (_stands.Count == 0) return;
        _sinceCheck += delta;
        if (_sinceCheck < 3.0) return;
        _sinceCheck = 0;
        if (!Decides || VehicleManager.Instance is not { } vehicles || _ground.Origin is not { } origin) return;
        Review(vehicles, origin);
    }

    /// <summary>The node name of a stand's aircraft (its stairs add <c>_door</c>).</summary>
    public static string NameOf(AirportStand stand) => Prefix + Sanitize(stand.Id);

    private static string Sanitize(string id)
    {
        var chars = id.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            if (!char.IsAsciiLetterOrDigit(chars[i])) chars[i] = '_';
        return new string(chars);
    }

    public static RideKind KindOf(StandUse use) => use switch
    {
        StandUse.Heavy => RideKind.An124,
        StandUse.Military => RideKind.Freighter,
        StandUse.Space => RideKind.Shuttle,
        _ => RideKind.A320,
    };

    /// <summary>Puts an aircraft at every stand that has none and may have one now. Returns how many were put.</summary>
    public int Review(VehicleManager vehicles, WorldOrigin origin)
    {
        double now = GameClock.Now;
        int placed = 0;
        _players.Clear();
        if (vehicles.PlayerPositions?.Invoke() is { } players) _players.AddRange(players);
        foreach (var id in _stands.Keys.ToList())
        {
            var (stand, empty) = _stands[id];
            string name = NameOf(stand);
            var there = vehicles.GetNodeOrNull(name);
            if (there is VehicleBody { Wrecked: false } plane)
            {
                if (!double.IsNaN(empty)) _stands[id] = (stand, double.NaN);
                _away.Remove(id);
                _last[id] = plane.Global;
                // an A320's stairs once it has settled on its gear (offline its body settles a few
                // degrees round), docked where it stands; the dedicated server moves nothing at rest
                if (_stairsDue.Contains(id) && (Net.NetworkManager.DedicatedServer || plane.Posed && plane.Velocity.LengthSquared() < 0.01f))
                {
                    _stairsDue.Remove(id);
                    AirstairsDock.PlaceAt(vehicles, plane.Capture() with { Name = name }, name);
                }
                continue;
            }
            var at = Flat(origin, stand);
            if (double.IsNaN(empty))
            {
                _stairsDue.Remove(id);
                // taken, wrecked or cleared away: from now on it waits its time; but one that was cleared as lonely with nobody about is as if it never was
                if (_last.TryGetValue(id, out var last) && Taker(vehicles, stand, last) is { } taker) _away[id] = taker;
                bool alone = !_away.ContainsKey(id) && vehicles.PlayerPositions != null && !_players.Any(p => MathX.FlatDistance(p, at) < VehicleManager.LonelyDistance);
                _stands[id] = (stand, alone ? double.NegativeInfinity : now);
                continue;
            }
            // its aircraft is in the air, or driven about: no second one meanwhile
            if (_away.TryGetValue(id, out var pilot))
            {
                if (there == null && IsInstanceValid(pilot) && pilot.IsInsideTree() && pilot.Ride == KindOf(stand.Use)) { _stands[id] = (stand, now); continue; }
                _away.Remove(id);
            }
            // where there are flights they have the stands (#2606), all but a few
            if (Airports.Traffic.AirTraffic.Instance is { } air && !air.Leaves(stand)) continue;
            // a wreck still lying there keeps the name until the housekeeping clears it
            if (there != null) continue;
            if (!double.IsNegativeInfinity(empty) && now - empty < RespawnSeconds) continue;
            if (vehicles.PlayerPositions != null && !_players.Any(p => MathX.FlatDistance(p, at) < PlaceRadius)) continue;
            if (!_ground.TryGetHeight(at, out float ground)) continue;
            var size = AirportPlanner.SizeOf(stand.Use);
            float room = (float)(size.Span / 2 + 3);
            // the first time nobody minds seeing it come; but what stands there may have been left before the server was started again
            if (!Clear(vehicles, at, name, room, double.IsNegativeInfinity(empty) ? 0 : ClearOfPlayers) || Asleep(origin, at, room)) continue;
            if (Fill(vehicles, origin, stand, at with { Y = ground }) == 0) continue;
            if (KindOf(stand.Use) == RideKind.A320) _stairsDue.Add(id);
            _stands[id] = (stand, double.NaN);
            placed++;
        }
        if (placed > 0) GD.Print($"[airports] {placed} aircraft parked at their stands, {_stands.Count} stands known");
        return placed;
    }

    /// <summary>The stand's aircraft and, for an A320, its stairs docked at L1 and L2 (any left over from before are cleared first).</summary>
    private static int Fill(VehicleManager vehicles, WorldOrigin origin, AirportStand stand, Vector3 at)
    {
        string name = NameOf(stand);
        // the stand's own stairs from last time, wherever they were pushed, come back docked: cleared
        // now, the stand filled at the next review (a node of the same name must be gone first)
        int cleared = 0;
        foreach (var node in vehicles.GetChildren())
            if (node is VehicleBody v && v.Name.ToString().StartsWith(name + "_", StringComparison.Ordinal))
            {
                if (!v.IsQueuedForDeletion()) v.QueueFree();
                cleared++;
            }
        if (cleared > 0) return 0;
        var kind = KindOf(stand.Use);
        if (Airliner.For(kind) is not { } ride) return 0;
        bool stairs = kind == RideKind.A320;   // placed at the next review, once it stands (Review)
        // the stand's heading from true north (#1504), in the state's offset axes
        var place = origin.ToGlobal(at);
        float yaw = TrueNorth.OffsetYaw(place, -Mathf.DegToRad((float)stand.TrueHeading));
        var state = new VehicleState(kind, place, yaw, Vector3.Zero, ride.MaxHealth,
            EngineOn: false, Wrecked: false, Throttle: 0f, SpawnedAt: VehicleState.Now,
            // boarding: L1 and L2 open at the stairs; the rest as a pilot leaves one (gear down)
            // (an airliner keeps its doors in Flags bits 13-16, VehicleBody)
            Flags: ride.PackFlags() & ~(15 << 13) | (stairs ? (1 | 4) << 13 : 0));
        return vehicles.Place(state, name) == null ? 0 : 1;
    }

    /// <summary>
    /// Who took the aircraft that just went from where it stood: whom the server's book has for its name, for they may be far off by now, or their copy here not yet be
    /// known to sit in it. Offline, and for a bot, who sits in one like it nearby.
    /// </summary>
    private FootPlayer? Taker(VehicleManager vehicles, AirportStand stand, GlobalPos at)
    {
        var kind = KindOf(stand.Use);
        string name = NameOf(stand);
        foreach (var node in vehicles.GetTree().GetNodesInGroup(FootPlayer.Group))
            if (node is FootPlayer p && FootPlayer.NetId(p.Name) is { } peer && vehicles.Drives(peer, name)) return p;
        FootPlayer? best = null;
        // (it may have rolled a little since)
        double near = 400;
        foreach (var node in vehicles.GetTree().GetNodesInGroup(FootPlayer.Group))
            if (node is FootPlayer p && p.Ride == kind && !_away.ContainsValue(p) && p.Global.Body == at.Body && p.Global.HorizontalDistanceTo(at) is var far && far < near) (best, near) = (p, far);
        return best;
    }

    /// <summary>Whether the containers still hold something about a stand: until it wakes nobody knows what stands there.</summary>
    private static bool Asleep(WorldOrigin origin, Vector3 at, float radius)
    {
        if (ObjectContainers.Instance is not { } containers) return false;
        foreach (var (x, z) in new[] { (0, 0), (-1, -1), (-1, 1), (1, -1), (1, 1) })
            if (containers.Asleep(origin.ToGlobal(at + new Vector3(x * radius, 0, z * radius)))) return true;
        return false;
    }

    /// <summary>No other vehicle within <paramref name="radius"/> of the stand and nobody within <paramref name="players"/>.</summary>
    private bool Clear(VehicleManager vehicles, Vector3 at, string name, float radius, float players)
    {
        foreach (var node in vehicles.GetChildren())
            if (node is VehicleBody v && !v.IsQueuedForDeletion() && !v.Name.ToString().StartsWith(name + "_", StringComparison.Ordinal)
                && MathX.FlatDistance(v.GlobalPosition, at) < radius) return false;
        foreach (var p in _players)
            if (MathX.FlatDistance(p, at) < players) return false;
        return true;
    }

    /// <summary>For checks: the stand an aircraft node stands for, or null.</summary>
    public AirportStand? StandOf(string nodeName)
    {
        foreach (var (stand, _) in _stands.Values)
            if (NameOf(stand) == nodeName) return stand;
        return null;
    }

    /// <summary>For checks: the stands known (their tiles seen), with whether each is filled now.</summary>
    public IEnumerable<(AirportStand Stand, bool Filled)> Known()
    {
        foreach (var (stand, empty) in _stands.Values) yield return (stand, double.IsNaN(empty));
    }
}
