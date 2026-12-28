using System.Text.Json;
using Godot;
using UnitSport.Net;
using UnitSport.Core;

namespace UnitSport.Items;

/// <summary>What a placed object is. Append new kinds at the end: the value is saved and sent.</summary>
public enum PlacedKind
{
    None = 0,
    /// <summary>A planted Swiss flag. Anyone may pull it up.</summary>
    Flag = 1,
    /// <summary>A photo stuck on something. Payload: the photo's id/hash. Only its owner removes it.</summary>
    Photo = 2,
    /// <summary>
    /// A campfire (#272). Payload: the Unix time it was lit, set by the server
    /// (<see cref="Crafting.CampfireClock"/>). Its owner may put it out; once burnt out, anyone may clear it.
    /// </summary>
    Campfire = 3,
    /// <summary>A field workbench (#272): a workbench station anywhere. Only its owner packs it up.</summary>
    FieldWorkbench = 4,

    // gadgets (#275, Build.Gadgets): only their owner removes them
    /// <summary>The low end of a zipline. Payload: the high end, "E;N;altitude" (invariant).</summary>
    Zipline = 5,
    /// <summary>A rope ladder hanging from its top. Payload: its length in metres (invariant).</summary>
    RopeLadder = 6,
    Trampoline = 7,
    LaunchPad = 8,
    CamoNet = 9,
    HayHideout = 10,
    /// <summary>A self-service farm stand (#494): its crates and honesty box are <c>Farming.FarmStands</c>' state. Only its owner packs it up, empty.</summary>
    FarmStand = 11,
    /// <summary>A planted travel flag (#1227): a waypoint of one's own; what travel to it means is the navigation plan's (#1226). Only its owner pulls it up.</summary>
    TravelFlag = 12,
    /// <summary>A telescope on its tripod (#1440): one player at a time looks through it (<c>Items.Telescopes</c>). Only its owner packs it up, and not while someone looks.</summary>
    Telescope = 13,
    /// <summary>A birthday cake (#1423): anyone near takes a slice (<c>Occasions.Birthdays.BirthdayService</c> keeps how many are left); the server takes it away eaten.</summary>
    BirthdayCake = 14,
}

/// <summary>
/// One object in the world. The position is a place on its body (<see cref="At"/>, #1995: it was LV95 plus altitude,
/// and a telescope set up on the Moon was read as an Earth point, inside the Earth), not world space, so it survives an
/// origin rebase and a server restart with another origin; <see cref="WorldTransform"/> converts.
/// <see cref="Owner"/> is the placing player's id on a server (#1359), "local" offline, <see cref="PlacedObjects.MatchOwner"/>
/// for a match's; what a client holds is the owner's name as the server sent it, for display only.
/// </summary>
public sealed record PlacedObject(long Id, PlacedKind Kind, string Owner, GlobalPos At, Quaternion Rotation, string Payload)
{
    /// <summary>
    /// Where it stands in <paramref name="origin"/>'s world. <see cref="Rotation"/> is the turn in the local east-up-south at
    /// <see cref="At"/>, on every body (#1995): what is sent and saved since G2 A2b. It was kept in the LV95 grid's axes, which
    /// far outside Switzerland are no longer a rotation (a flag at 17° N 59° E came back 0.04° off its file).
    /// </summary>
    public Transform3D WorldTransform(WorldOrigin origin) => new(new Basis(origin.Frame.WorldTurn(At, Rotation)), origin.ToWorld(At));

    /// <summary>The turn in the local east-up-south at the object: what is sent and saved (#1503, G2 A2b).</summary>
    public Quaternion EnuTurn => Rotation;

    /// <summary>A turn in the local east-up-south at <paramref name="at"/> as a record keeps it: as it is (#1995).</summary>
    public static Quaternion RecordTurn(GlobalPos at, Quaternion enu) => enu;

    /// <summary>LV95 notation of <see cref="At"/>, for the Earth-only kinds' own maths (a zipline's ends); never a key.</summary>
    public double E => At.Lv95.E;

    /// <summary><see cref="E"/>'s northing.</summary>
    public double N => At.Lv95.N;

    /// <summary>The height <see cref="At"/> has over its body's reference (the Earth's: as it was saved).</summary>
    public double Altitude => At.Alt;
}

/// <summary>The server's answer to a request: the object on success, else why not.</summary>
public readonly record struct PlacedResult(PlacedObject? Object, string? Refused)
{
    public bool Ok => Refused == null;
}

/// <summary>
/// Objects players leave in the world — planted flags, photos stuck on walls — at
/// <c>World/Placed</c> on the server and every client (RPCs route by node path).
///
/// <para>
/// <b>The server owns the list.</b> A client asks (<see cref="RequestPlace"/>,
/// <see cref="RequestRemove"/>); the server checks the requester stands within
/// <see cref="Reach"/> of the spot and, for kinds not in <see cref="RemovableByAnyone"/>, that it
/// placed it; then it tells every peer (<c>Add</c>/<c>Remove</c>) and answers the requester. A
/// joining peer gets the whole list. It is saved to <c>user://placed/server.json</c> on every
/// change and reloaded at start. Offline this client plays the server's part through the same
/// methods, saving to <c>user://placed/offline.json</c>.
/// </para>
///
/// <para>
/// <b>Visuals</b> come from a kind → factory registry (<see cref="RegisterFactory"/>); the node a
/// factory returns is tagged with the object's id (<see cref="IdOf"/> finds it from any collider
/// under it). A dedicated server builds none. Docs: <c>docs/notes/items/item-net-events.md</c>.
/// </para>
/// </summary>
public partial class PlacedObjects : Node
{
    public const string NodeName = "Placed";
    public const string Group = "placed_object";
    public const string IdMeta = "placed_id";

    /// <summary>How far from the requester's body an object may be placed or removed (server check).</summary>
    public const float Reach = 10f;
    private const int MaxPayload = 512;
    private const int MaxPerOwner = 200;

    public static PlacedObjects? Instance { get; private set; }

    /// <summary>The owner of what a Battle Royale match sets out (#276): nobody can take it, it is never saved, it goes with the match.</summary>
    public const string MatchOwner = "(match)";

    /// <summary>Kinds anyone may remove; every other kind only its owner. Must agree on the server.</summary>
    public static readonly HashSet<PlacedKind> RemovableByAnyone = new() { PlacedKind.Flag };

    private static readonly Dictionary<PlacedKind, Func<PlacedObject, Node3D>> Factories = new()
    {
        [PlacedKind.Flag] = _ => FlagVisual(),
        [PlacedKind.Photo] = PhotoVisuals.Placed,
        [PlacedKind.Campfire] = Crafting.StationVisuals.Campfire,
        [PlacedKind.FieldWorkbench] = Crafting.StationVisuals.Workbench,
        [PlacedKind.Zipline] = Build.GadgetMeshes.Visual,
        [PlacedKind.RopeLadder] = Build.GadgetMeshes.Visual,
        [PlacedKind.Trampoline] = Build.GadgetMeshes.Visual,
        [PlacedKind.LaunchPad] = Build.GadgetMeshes.Visual,
        [PlacedKind.CamoNet] = Build.GadgetMeshes.Visual,
        [PlacedKind.HayHideout] = Build.GadgetMeshes.Visual,
        [PlacedKind.FarmStand] = Farming.FarmStandVisual.Visual,
        [PlacedKind.TravelFlag] = _ => FlagVisual(ItemDefs.PlantedTravelFlagMesh()),
        [PlacedKind.Telescope] = TelescopeVisual.Visual,
    };

    /// <summary>
    /// Whether anyone (not only its owner) may remove <paramref name="o"/> now: a kind in
    /// <see cref="RemovableByAnyone"/>, or a campfire that has burnt out. Must agree on the server.
    /// </summary>
    public static bool AnyoneMayRemove(PlacedObject o) =>
        RemovableByAnyone.Contains(o.Kind)
        || o.Kind == PlacedKind.Campfire && !Crafting.CampfireClock.Burning(o.Payload, World.WorldClock.EnvNow);

    /// <summary>
    /// Sets (or replaces) how a kind is drawn: the factory returns a node whose origin is the
    /// object's transform (it is positioned for you). Replacing it redraws what is already placed.
    /// </summary>
    public static void RegisterFactory(PlacedKind kind, Func<PlacedObject, Node3D> factory)
    {
        Factories[kind] = factory;
        Instance?.Redraw();
    }

    /// <summary>What <paramref name="o"/>'s kind's factory draws, untagged and unplaced; null for a kind with none.</summary>
    public static Node3D? VisualOf(PlacedObject o) => Factories.TryGetValue(o.Kind, out var factory) ? factory(o) : null;

    /// <summary>The placed object id a node (or any node under the object's visual) belongs to.</summary>
    public static long? IdOf(Node? node)
    {
        for (; node != null; node = node.GetParent())
            if (node.HasMeta(IdMeta)) return node.GetMeta(IdMeta).AsInt64();
        return null;
    }

    /// <summary>Unused since #1359 (owners are ids); the server's wiring still sets it.</summary>
    public Func<long, string>? NameOf { get; set; }

    public IReadOnlyDictionary<long, PlacedObject> All => _objects;
    /// <summary>The origin <see cref="PlacedObject.WorldTransform"/> is taken against here.</summary>
    public WorldOrigin Origin => _origin;
    public event Action<PlacedObject>? Added;
    public event Action<long>? Removed;

    /// <summary>
    /// Server: a peer planted (true) or took up (false) something, after the checks: the peer behind it, which
    /// <see cref="Added"/>/<see cref="Removed"/> do not know (the rewards' travel flag, #1227). Offline the peer is 1.
    /// </summary>
    public static event Action<long, PlacedObject, bool>? ServedByPeer;

    private bool _server;
    private PlayerIds? _claimFrom;
    /// <summary>Server: the last name seen for each owner id, saved beside the objects as a fallback for an id that no longer resolves (#1359).</summary>
    private readonly Dictionary<string, string> _ownerNames = new(StringComparer.Ordinal);

    /// <summary>This client will join a server (title screen's Multiplayer, or --connect), so the offline objects stay on disk.</summary>

    private bool _networked;
    private WorldOrigin _origin = null!;
    private string _storePath = "";
    private long _nextId = 1;
    private readonly Dictionary<long, PlacedObject> _objects = new();
    private readonly Dictionary<long, Node3D> _visuals = new();
    private readonly Dictionary<int, Action<PlacedResult>> _pending = new();
    private int _nextRequest = 1;

    /// <summary>
    /// What the town paving's grade (#2673) moved the ground under a place (null: no leaf there, nothing moved); null in the
    /// flat world. A save from before the grade is moved with it once, on load.
    /// </summary>
    private Func<GlobalPos, float?>? _pavingLift;

    /// <summary>Whether the objects as held stand on the graded paving (#2673): saved, so a save is moved with it once.</summary>
    private bool _pavingGraded;

    public static PlacedObjects Create(Node world, WorldOrigin origin, bool server, bool networked = false, Func<GlobalPos, float?>? pavingLift = null)
    {
        var p = new PlacedObjects { Name = NodeName, _server = server, _origin = origin, _networked = networked, _pavingLift = pavingLift, _pavingGraded = Core.PavingSaves.GradedAfter(false, pavingLift != null) };
        world.AddChild(p);
        if (!server) Instance = p;
        return p;
    }

    public override void _Ready()
    {
        SetProcess(false);   // only while likes wait to be told (#3291)
        if (_server)
        {
            Load("user://placed/server.json");
            if (PlayerIds.Server is { } ids) { _claimFrom = ids; ids.Identified += ClaimLegacy; ids.Identified += OnIdentified; }
            return;
        }
        // a client that is going to connect shows the server's list, not the offline one
        if (!_networked) Load("user://placed/offline.json");
        Multiplayer.ServerDisconnected += FailPending;
        _origin.BodyChanged += OnBodyChanged;
    }

    /// <summary>
    /// The anchor moved to another body (#1995): what stands on the new one is drawn, the old one's goes. A body's objects
    /// are drawn only while it is the anchor's: drawn from another body they were placed where that body was then, and it
    /// moves on (the Moon at the sky's pace), so after a reload on the Earth a telescope left on the Moon was not on its ground.
    /// </summary>
    private void OnBodyChanged(BodyId from, BodyId to)
    {
        // after the shift that follows the relabelling (/goto, a crossing): drawn at once, in the relabelled frame whose
        // origin is still ~384,000 km off the Moon's ground, the nodes kept float32's ~30 m error there through the shift
        if (from != to && !_redrawQueued)
        {
            _redrawQueued = true;
            Callable.From(() => { _redrawQueued = false; Redraw(); }).CallDeferred();
        }
    }

    private bool _redrawQueued;

    public override void _ExitTree()
    {
        if (!_server) _origin.BodyChanged -= OnBodyChanged;
        if (_claimFrom != null) { _claimFrom.Identified -= ClaimLegacy; _claimFrom.Identified -= OnIdentified; }
        _claimFrom = null;
        if (Instance == this) Instance = null;
    }

    private bool Online => NetLink.Online(this);

    // ---- client API -----------------------------------------------------------------------------

    /// <summary>
    /// Asks to place an object at a world transform. <paramref name="done"/> runs once with the
    /// placed object, or with the reason it was refused (also if the connection drops meanwhile) —
    /// give back whatever was spent on it then.
    /// </summary>
    public void RequestPlace(PlacedKind kind, Transform3D at, string payload, Action<PlacedResult>? done = null)
    {
        var g = _origin.ToGlobal(at.Origin);
        var rot = at.Basis.Orthonormalized().GetRotationQuaternion();
        int req = Track(done);
        if (Online && g.Body != BodyId.Earth)
        {
            // the wire's places are the Earth's until C3b carries the body (#1852): offline only off the Earth for now
            Reply(1, req, 0, "Setting things up off the Earth works offline only for now.");
            return;
        }
        if (Online)
        {
            // ECEF; the turn in the local east-up-south at the place (#1503)
            var (x, y, z) = g.ToWire();
            RpcId(1, MethodName.AskPlace, req, (int)kind, x, y, z, _origin.EnuTurn(at.Origin, rot),
                kind == PlacedKind.Zipline ? Core.EarthSaves.ZipToEarth(payload) : payload);
        }
        // a record turns in the place's east-up-south, as saved and sent (#1995)
        else ServePlace(1, req, (int)kind, g, _origin.EnuTurn(at.Origin, rot), payload);
    }

    /// <summary>Asks to remove an object. <paramref name="done"/> gets the removed object, or the reason it stays.</summary>
    public void RequestRemove(long id, Action<PlacedResult>? done = null)
    {
        int req = Track(done);
        if (Online) RpcId(1, MethodName.AskRemove, req, id);
        else ServeRemove(1, req, id);
    }

    private int Track(Action<PlacedResult>? done)
    {
        int req = _nextRequest++;
        if (done != null) _pending[req] = done;
        return req;
    }

    private void FailPending()
    {
        var pending = _pending.Values.ToList();
        _pending.Clear();
        foreach (var done in pending) done(new PlacedResult(null, "Disconnected from the server."));
    }

    // ---- client: from the server ----------------------------------------------------------------

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Add(long id, int kind, string owner, double x, double y, double z, Quaternion enuRot, string payload)
    {
        // ECEF and the turn in the local east-up-south, as a record keeps it (#1503); the wire's places are the Earth's
        // until C3b carries the body (#1852)
        var at = GlobalPos.FromWire(x, y, z);
        Spawned(Put(new PlacedObject(id, (PlacedKind)kind, owner, at, PlacedObject.RecordTurn(at, enuRot),
            kind == (int)PlacedKind.Zipline ? Core.EarthSaves.ZipFromEarth(payload) : payload)));
    }


    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Remove(long id) => Drop(id);

    /// <summary>The whole list, on joining: replaces whatever this client showed before.</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Snapshot(long[] ids, int[] kinds, string[] owners, double[] pos, float[] rot, string[] payloads, int[] likes)
    {
        foreach (long id in _objects.Keys.ToList()) Drop(id);
        for (int i = 0; i < ids.Length; i++)
            if (likes[i] > 0) _likes[ids[i]] = new LikeLedger { Total = likes[i] };
        for (int i = 0; i < ids.Length; i++)
        {
            // three ECEF doubles and a turn in the local east-up-south each (#1503): the Earth's until C3b (#1852)
            var at = GlobalPos.FromWire(pos[3 * i], pos[3 * i + 1], pos[3 * i + 2]);
            Put(new PlacedObject(ids[i], (PlacedKind)kinds[i], owners[i], at,
                PlacedObject.RecordTurn(at, new Quaternion(rot[4 * i], rot[4 * i + 1], rot[4 * i + 2], rot[4 * i + 3])),
                kinds[i] == (int)PlacedKind.Zipline ? Core.EarthSaves.ZipFromEarth(payloads[i]) : payloads[i]));
        }
        GD.Print($"[placed] snapshot: {ids.Length} object(s)");
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Answer(int req, long id, string refused)
    {
        if (!_pending.Remove(req, out var done)) return;
        if (refused.Length > 0) done(new PlacedResult(null, refused));
        else done(new PlacedResult(_objects.GetValueOrDefault(id) ?? _lastRemoved.GetValueOrDefault(id), null));
    }

    /// <summary>Objects just removed, so a removal's answer (which follows the <c>Remove</c>) can still hand them back.</summary>
    private readonly Dictionary<long, PlacedObject> _lastRemoved = new();

    private PlacedObject Put(PlacedObject o)
    {
        if (_objects.ContainsKey(o.Id)) Drop(o.Id);
        _objects[o.Id] = o;
        if (!_server) Draw(o);
        Added?.Invoke(o);
        return o;
    }

    /// <summary>A live placement (not the join snapshot, not a redraw): the local planting effect.</summary>
    private void Spawned(PlacedObject o)
    {
        if (o.Kind == PlacedKind.Flag && _visuals.TryGetValue(o.Id, out var node) && IsInstanceValid(node)) FlagFx.Spawned(node);
    }

    private void Drop(long id)
    {
        if (!_objects.Remove(id, out var o)) return;
        _likes.Remove(id);
        if (_lastRemoved.Count > 32) _lastRemoved.Clear();
        _lastRemoved[id] = o;
        if (_visuals.Remove(id, out var node)) Discard(node);
        Removed?.Invoke(id);
    }

    /// <summary>
    /// Takes a drawn node out of the tree now, and frees it: only queued, it kept its name "P{id}" until the frame's
    /// end, so the one drawn again in its place (a redraw when a kind's factory registers after the save loaded, or a
    /// replaced object) was renamed by Godot, and everything finding it by name lost it (the telescope could not be
    /// looked through after a restart, #1813).
    /// </summary>
    private void Discard(Node3D node)
    {
        if (!IsInstanceValid(node)) return;
        if (node.GetParent() == this) RemoveChild(node);
        node.QueueFree();
    }

    private void Draw(PlacedObject o)
    {
        // only what stands on the anchor's body (#1995, OnBodyChanged)
        if (o.At.Body != _origin.Body) return;
        if (!Factories.TryGetValue(o.Kind, out var factory)) return;
        Node3D node;
        try { node = factory(o); }
        catch (Exception ex)
        {
            GD.PushError($"[placed] {o.Kind} factory: {ex.Message}");
            return;
        }
        node.Name = $"P{o.Id}";
        node.SetMeta(IdMeta, o.Id);
        node.AddToGroup(Group);
        node.Transform = o.WorldTransform(_origin);
        AddLabels(o, node);
        AddChild(node);
        _visuals[o.Id] = node;
        // near music (#734) its meshes squash and hop on the beat; the body and its colliders stay
        foreach (var child in node.GetChildren())
            if (child is MeshInstance3D mesh) BeatField.Add(mesh, 0.7f, 0.15f);
    }

    private void Redraw()
    {
        if (_server) return;
        foreach (var node in _visuals.Values) Discard(node);
        _visuals.Clear();
        foreach (var o in _objects.Values) Draw(o);
    }

    // ---- server ---------------------------------------------------------------------------------

    /// <summary>Server: hands a joining peer the whole list.</summary>
    public void SendTo(long peer)
    {
        var list = _objects.Values.Where(o => o.At.Body == BodyId.Earth).OrderBy(o => o.Id).ToList();
        RpcId(peer, MethodName.Snapshot,
            list.Select(o => o.Id).ToArray(),
            list.Select(o => (int)o.Kind).ToArray(),
            list.Select(o => OwnerShown(o.Owner)).ToArray(),
            list.SelectMany(o => { var (x, y, z) = o.At.ToWire(); return new[] { x, y, z }; }).ToArray(),
            list.SelectMany(o => { var q = WireTurn(o); return new[] { q.X, q.Y, q.Z, q.W }; }).ToArray(),
            list.Select(WirePayload).ToArray(),
            list.Select(o => LikesOn(o.Id)).ToArray());
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskPlace(int req, int kind, double x, double y, double z, Quaternion enuRot, string payload)
    {
        long peer = Multiplayer.GetRemoteSenderId();
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(z) || !enuRot.IsFinite())
        {
            Reply(peer, req, 0, "Bad position.");
            return;
        }
        // ECEF and a turn in the local east-up-south -> the record's place and axes (#1503); the Earth's until C3b (#1852)
        var at = GlobalPos.FromWire(x, y, z);
        ServePlace(peer, req, kind, at, PlacedObject.RecordTurn(at, enuRot),
            kind == (int)PlacedKind.Zipline ? Core.EarthSaves.ZipFromEarth(payload) : payload);
    }

    /// <summary>A record's turn in the local east-up-south at its place: what goes on the wire.</summary>
    private static Quaternion WireTurn(PlacedObject o) => o.EnuTurn;

    /// <summary>The turn as saved: <see cref="WireTurn"/>'s, the local east-up-south at the object (#1503, G2 A2b).</summary>
    private static float[] SavedTurn(PlacedObject o)
    {
        var q = WireTurn(o);
        return new[] { q.X, q.Y, q.Z, q.W };
    }

    /// <summary>A record's payload as the wire carries it: a zipline's start in ECEF, the rest as saved.</summary>
    /// <summary>A zipline's payload as sent and saved: its high end in ECEF (<see cref="Core.EarthSaves.ZipToEarth"/>); other kinds' as they are.</summary>
    private static string WirePayload(PlacedObject o) => o.Kind == PlacedKind.Zipline ? Core.EarthSaves.ZipToEarth(o.Payload) : o.Payload;

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskRemove(int req, long id) => ServeRemove(Multiplayer.GetRemoteSenderId(), req, id);

    /// <summary>The owner recorded on what a peer places: its id (null while it is not proven), "local" offline.</summary>
    private string? OwnerKey(long peer) => Online ? PlayerIds.Server?.IdOf(peer) : "local";

    /// <summary>The owner to show: an id's name as it is now (an old file's name key and the match's owner show as they are).</summary>
    private string OwnerShown(string owner) =>
        PlayerIds.Server is { } ids && PlayerIds.IsId(owner) ? ids.NameOfId(owner, _ownerNames.GetValueOrDefault(owner)) : owner;

    /// <summary>Keeps the name an owner id is known by now (saved by the caller).</summary>
    private bool RememberOwner(string id)
    {
        if (!PlayerIds.IsId(id) || id.StartsWith("bot:", StringComparison.Ordinal) || PlayerIds.Server is not { } ids) return false;
        long peer = ids.PeerOf(id);
        if (peer == 0 || ids.NameOf(peer) is not { Length: > 0 } name || (_ownerNames.TryGetValue(id, out var was) && was == name)) return false;
        _ownerNames[id] = name;
        return true;
    }

    private const string Unproven = "Your identity is not confirmed yet: try again in a moment.";

    private void OnIdentified(long peer, string id, string name) => QueueAway(peer, id);

    /// <summary>Server: a player got its id; what is still kept under its name becomes its own, unless the id already owns something (#1359).</summary>
    private void ClaimLegacy(long peer, string id, string name)
    {
        bool named = RememberOwner(id);
        if (_objects.Values.Any(o => o.Owner == id)) { if (named) Save(); return; }
        var mine = _objects.Values.Where(o => o.Owner != MatchOwner && !PlayerIds.IsId(o.Owner)
            && o.Owner.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (mine.Count == 0) { if (named) Save(); return; }
        foreach (var o in mine) _objects[o.Id] = o with { Owner = id };
        Save();
        GD.Print($"[placed] {mine.Count} object(s) of {name} now kept under {id}");
    }

    private void ServePlace(long peer, int req, int kind, GlobalPos at, Quaternion rot, string payload)
    {
        if (OwnerKey(peer) is not { } owner)
        {
            Reply(peer, req, 0, Unproven);
            return;
        }
        string? refused =
            !Enum.IsDefined((PlacedKind)kind) || kind == 0 ? "Unknown object."
            : payload.Length > MaxPayload ? "Too much data."
            : !rot.IsFinite() ? "Bad position."
            // the Earth-only kinds (a zipline's far end is LV95 notation, the farm's stands, the travel flag) stay on the Earth
            : at.Body != BodyId.Earth && OffEarthProblem((PlacedKind)kind) is { } offEarth ? offEarth
            : !InReachOfEnd(peer, (PlacedKind)kind, at, payload) ? "Too far away."
            : _objects.Values.Count(o => o.Owner == owner) >= MaxPerOwner ? $"You already placed {MaxPerOwner} things."
            // one travel flag a player (#1227): it is that player's one portable travel point
            : (PlacedKind)kind == PlacedKind.TravelFlag && _objects.Values.Any(o => o.Kind == PlacedKind.TravelFlag && o.Owner == owner)
                ? "Your travel flag already stands: take it up first."
            // a kind's own rules (a zipline's length and slope): Build.Gadgets
            : Build.Gadgets.Check(new PlacedObject(0, (PlacedKind)kind, owner, at, rot, payload), _origin);
        if (refused != null)
        {
            Reply(peer, req, 0, refused);
            return;
        }

        // a campfire is lit now, by the server's clock: what the client sent does not count
        if ((PlacedKind)kind == PlacedKind.Campfire) payload = Crafting.CampfireClock.Lit(World.WorldClock.EnvNow);
        var o = new PlacedObject(_nextId++, (PlacedKind)kind, owner, at, rot.Normalized(), payload);
        RememberOwner(owner);
        Spawned(Put(o));   // offline the client plays the server's part; a dedicated server has no visual, so it is a no-op there
        Save();
        ServedByPeer?.Invoke(peer, o, true);
        GD.Print(FormattableString.Invariant($"[placed] {o.Kind} #{o.Id} by {OwnerShown(owner)} at {Where(o.At)}"));
        var (wx, wy, wz) = o.At.ToWire();
        // the wire's places are the Earth's until C3b (#1852): another body's objects stay with this peer
        if (Online && o.At.Body == BodyId.Earth)
            foreach (int p in Multiplayer.GetPeers())
                RpcId(p, MethodName.Add, o.Id, (int)o.Kind, OwnerShown(o.Owner), wx, wy, wz, WireTurn(o), WirePayload(o));
        Reply(peer, req, o.Id, "");
    }

    /// <summary>Server: sets something down on its own authority (a match's gadgets): no checks, told to everyone.</summary>
    public PlacedObject ServerPlace(PlacedKind kind, Transform3D at, string payload, string owner)
    {
        // its place on the anchor's body and its turn in the east-up-south there (#1995)
        var rot = at.Basis.Orthonormalized().GetRotationQuaternion();
        var o = Put(new PlacedObject(_nextId++, kind, owner, _origin.ToGlobal(at.Origin), _origin.EnuTurn(at.Origin, rot), payload));
        if (owner != MatchOwner) Save();
        var (wx, wy, wz) = o.At.ToWire();
        // the wire's places are the Earth's until C3b (#1852): another body's objects stay with this peer
        if (Online && o.At.Body == BodyId.Earth)
            foreach (int p in Multiplayer.GetPeers())
                RpcId(p, MethodName.Add, o.Id, (int)o.Kind, OwnerShown(o.Owner), wx, wy, wz, WireTurn(o), WirePayload(o));
        return o;
    }

    /// <summary>
    /// Why <paramref name="kind"/> cannot stand off the Earth, or null (#1995): every kind can, but a zipline (its other end
    /// is kept in LV95, the Earth's notation), a farm stand (by a road, among houses) and a travel flag (a point of the
    /// Earth's travel network).
    /// </summary>
    public static string? OffEarthProblem(PlacedKind kind) => kind switch
    {
        PlacedKind.Zipline => "A zipline is strung on the Earth only for now.",
        PlacedKind.FarmStand => "A farm stand needs a road and houses.",
        PlacedKind.TravelFlag => "A travel flag joins the Earth's travel network: plant it there.",
        _ => null,
    };

    /// <summary>A place for the log: LV95 on the Earth, the body and its latitude and longitude elsewhere.</summary>
    private static string Where(GlobalPos at)
    {
        if (at.Body == BodyId.Earth)
        {
            var l = at.Lv95;
            return FormattableString.Invariant($"LV95 {l.E:F1}/{l.N:F1}");
        }
        var g = at.Geodetic;
        return FormattableString.Invariant($"{at.Body} {g.LatDeg:F4}, {g.LonDeg:F4}");
    }

    /// <summary>Server: takes one object away on its own authority (a birthday cake eaten up, #1423), told to everyone.</summary>
    public void ServerRemove(long id)
    {
        if (!_objects.ContainsKey(id)) return;
        Drop(id);
        Save();
        if (Online)
            foreach (int p in Multiplayer.GetPeers())
                RpcId(p, MethodName.Remove, id);
    }

    /// <summary>Server: takes away everything one owner set down (the match's gadgets when it is over).</summary>
    public void ClearOwner(string owner)
    {
        foreach (var o in _objects.Values.Where(o => o.Owner == owner).ToList())
        {
            Drop(o.Id);
            if (Online)
                foreach (int p in Multiplayer.GetPeers())
                    RpcId(p, MethodName.Remove, o.Id);
        }
    }

    private void ServeRemove(long peer, int req, long id)
    {
        string? key = OwnerKey(peer);
        string? refused = !_objects.TryGetValue(id, out var o) ? "It is not there any more."
            : !AnyoneMayRemove(o) && key == null ? Unproven
            : !AnyoneMayRemove(o) && o.Owner != key ? "That is not yours."
            : !InReachOfEnd(peer, o.Kind, o.At, o.Payload) ? "Too far away."
            : Farming.FarmStands.RemoveProblem(o) ?? Telescopes.RemoveProblem(o);
        if (refused != null)
        {
            Reply(peer, req, 0, refused);
            return;
        }

        Drop(id);
        if (key != null) RememberOwner(key);
        Save();
        ServedByPeer?.Invoke(peer, o!, false);
        GD.Print($"[placed] {o!.Kind} #{id} removed by {(key != null ? OwnerShown(key) : peer.ToString())}");
        if (Online)
            foreach (int p in Multiplayer.GetPeers())
                RpcId(p, MethodName.Remove, id);
        Reply(peer, req, id, "");
    }

    private void Reply(long peer, int req, long id, string refused)
    {
        // the server's own "peer" is only ever the offline client
        if (Online && peer != 1) RpcId(peer, MethodName.Answer, req, id, refused);
        else Answer(req, id, refused);
    }

    /// <summary>Within reach of the object; a zipline has two ends, standing by either one will do.</summary>
    private bool InReachOfEnd(long peer, PlacedKind kind, GlobalPos at, string payload) =>
        InReach(peer, at)
        || (kind == PlacedKind.Zipline && Build.Gadgets.ZipStart(payload) is { } s && InReach(peer, GlobalPos.FromLv95(s.E, s.N, s.Alt)));

    /// <summary>Within reach of the requester's body; offline there is nobody to doubt.</summary>
    private bool InReach(long peer, GlobalPos at, float reach = Reach)
    {
        if (!Online) return true;
        if (GetNodeOrNull<Player.FootPlayer>("../Players/" + peer) is not { } body) return false;
        // from what the player published, as places: the server's origin may be far away (#185); another body is never near
        var me = body.Global;
        return me.Body == at.Body && me.DistanceTo(at) <= reach;
    }

    // ---- a flare sets a hay hideout alight (#359) --------------------------------------------------

    /// <summary>How far from the shooter a flare can set a hay hideout alight (server check).</summary>
    public const float BurnReach = 30f;

    /// <summary>Asks to burn a hay hideout the requester's flare hit; anyone's, not only one's own.</summary>
    public void RequestBurn(long id)
    {
        if (Online) RpcId(1, MethodName.AskBurn, id);
        else ServeBurn(1, id);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskBurn(long id) => ServeBurn(Multiplayer.GetRemoteSenderId(), id);

    private void ServeBurn(long peer, long id)
    {
        if (!_objects.TryGetValue(id, out var o) || o.Kind != PlacedKind.HayHideout || !InReach(peer, o.At, BurnReach)) return;
        GD.Print($"[placed] HayHideout #{id} set alight by {(OwnerKey(peer) is { } who ? OwnerShown(who) : peer.ToString())}");
        if (Online)
            foreach (int p in Multiplayer.GetPeers())
                RpcId(p, MethodName.Burnt, id);
        Burnt(id);   // here: offline the client's own fire, on a server just the removal
        if (o.Owner != MatchOwner) Save();
    }

    /// <summary>Burns down where it stands (fire, smoke, light for a few seconds), then is gone.</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Burnt(long id)
    {
        if (!_server && _objects.TryGetValue(id, out var o)) Build.GadgetMeshes.Burn(this, o.WorldTransform(_origin));
        Drop(id);
    }

    // ---- persistence ----------------------------------------------------------------------------

    /// <summary>
    /// The file (#1503, G2 A2b): each object an Earth place, its turn in the local east-up-south there, a zipline's
    /// payload its high end in ECEF (as sent); an older file goes through <see cref="EarthSaves.Placed"/> first.
    /// </summary>
    private sealed class Store
    {
        [System.Text.Json.Serialization.JsonPropertyName("version")] public int Version { get; set; } = Core.EarthSaves.Current;
        public long Next { get; set; } = 1;
        /// <summary>The objects stand on the graded town paving (#2673); false in a file from before it.</summary>
        [System.Text.Json.Serialization.JsonPropertyName("pavingGraded")] public bool PavingGraded { get; set; }
        public List<Entry> Objects { get; set; } = new();
        /// <summary>Owner id to the last name seen with it: only a fallback for an id that no longer resolves.</summary>
        public Dictionary<string, string> OwnerNames { get; set; } = new();
        /// <summary>Owner id to the likes it has not been told of (#3291).</summary>
        public Dictionary<string, AwayLikes> Away { get; set; } = new();
    }

    private sealed class Entry : SavedLikes
    {
        public long Id { get; set; }
        public string Kind { get; set; } = "";
        public string Owner { get; set; } = "";
        [System.Text.Json.Serialization.JsonPropertyName("at")] public GlobalPos At { get; set; }
        [System.Text.Json.Serialization.JsonPropertyName("turn")] public float[] Turn { get; set; } = { 0, 0, 0, 1 };
        public string Payload { get; set; } = "";
    }

    private void Load(string path)
    {
        _storePath = ProjectSettings.GlobalizePath(Core.WorldChoice.SavePath(path));
        Core.JsonStore.Read(_storePath, json =>
        {
            // System.Text.Json reads and writes numbers culture-invariantly
            var root = System.Text.Json.Nodes.JsonNode.Parse(json) as System.Text.Json.Nodes.JsonObject ?? throw new System.Text.Json.JsonException("not an object");
            // a file from before G2 A2b (LV95, grid axes): converted in place, written back below (#1503)
            bool migrated = Core.EarthSaves.Placed(root);
            var store = JsonSerializer.Deserialize<Store>(root) ?? new Store();
            // a save from before the town paving's grade (#2673), under the earth frame: each object moved with the ground under it, once
            // (the untouched file kept as .pregrade first; no copy, no move; never in a check on a copy)
            bool follow = !PlacedSaveCheck.Requested && Core.PavingSaves.MustFollow(store.PavingGraded, _pavingLift != null)
                && Core.PavingSaves.KeepOriginal(_storePath);
            _pavingGraded = follow || store.PavingGraded;
            int moved = 0;
            float most = 0;
            foreach (var en in store.Objects)
            {
                if (follow && _pavingLift!(en.At) is { } dy && dy != 0)
                {
                    en.At = en.At.WithAlt(en.At.Alt + dy);
                    moved++;
                    most = Math.Max(most, Math.Abs(dy));
                }
                // by name, so a reordered enum does not turn flags into photos
                // the turn as saved is the place's east-up-south: a record keeps the grid's on the Earth (#1995)
                if (!Enum.TryParse<PlacedKind>(en.Kind, out var kind) || en.Turn is not { Length: 4 } t || !t.All(float.IsFinite)) continue;
                var rot = PlacedObject.RecordTurn(en.At, new Quaternion(t[0], t[1], t[2], t[3]));
                Put(new PlacedObject(en.Id, kind, en.Owner, en.At, rot,
                    kind == PlacedKind.Zipline ? Core.EarthSaves.ZipFromEarth(en.Payload) : en.Payload));
                if (en.Ledger() is { } ledger) _likes[en.Id] = ledger;
            }
            _away = new(store.Away, StringComparer.Ordinal);
            foreach (var (id, name) in store.OwnerNames) _ownerNames[id] = name;
            _nextId = Math.Max(store.Next, _objects.Count > 0 ? _objects.Keys.Max() + 1 : 1);
            GD.Print($"[placed] loaded {_objects.Count} object(s) from {_storePath}{(migrated ? " (LV95: written back in Earth places)" : "")}");
            if (follow) GD.Print($"[placed] {Core.PavingSaves.Report("object(s)", moved, store.Objects.Count, most, true, _storePath)}");
            if (PlacedSaveCheck.Requested)
            {
                // a check on a copy (#1995): nothing written back
                Callable.From(() => PlacedSaveCheck.Report(this, _storePath, _objects.Count)).CallDeferred();
                return;
            }
            if (migrated || follow) Save();
        });
    }

    private void Save()
    {
        if (_storePath.Length == 0) _storePath = ProjectSettings.GlobalizePath(Core.WorldChoice.SavePath("user://placed/offline.json"));
        try
        {
            var store = new Store
            {
                Next = _nextId,
                PavingGraded = _pavingGraded,
                Away = _away.ToDictionary(a => a.Key, a => a.Value),
                OwnerNames = _ownerNames.Where(n => _objects.Values.Any(o => o.Owner == n.Key)).ToDictionary(n => n.Key, n => n.Value),
                Objects = _objects.Values.Where(o => o.Owner != MatchOwner).OrderBy(o => o.Id).Select(o =>
                {
                    var entry = new Entry { Id = o.Id, Kind = o.Kind.ToString(), Owner = o.Owner, At = o.At, Turn = SavedTurn(o), Payload = WirePayload(o) };
                    entry.Keep(_likes.GetValueOrDefault(o.Id));
                    return entry;
                }).ToList(),
            };
            Core.JsonStore.SaveAsync(_storePath, store, Core.JsonStore.Indented, e => GD.PushError($"[placed] saving: {e.Message}"));
        }
        catch (Exception ex) { GD.PushError($"[placed] saving: {ex.Message}"); }
    }

    // ---- built-in visuals -----------------------------------------------------------------------

    /// <summary>The planted Swiss flag: the item's planted mesh on a pole-thin collider.</summary>
    public static Node3D FlagVisual(ArrayMesh? mesh = null)
    {
        var body = new StaticBody3D();
        body.AddToGroup(UnitSport.Player.FootPlayer.NoClimbGroup);   // placed things are never free-climbed (#1225)
        body.AddChild(new MeshInstance3D { Mesh = mesh ?? ItemDefs.PlantedFlagMesh(), MaterialOverride = ItemDefs.Material });
        // pole-thin, so it is something to aim at for picking up rather than a wall to walk into
        body.AddChild(new CollisionShape3D
        {
            Shape = new BoxShape3D { Size = new Vector3(0.12f, 1.9f, 0.12f) },
            Position = new Vector3(0, 0.95f, 0),
        });
        return body;
    }
}
