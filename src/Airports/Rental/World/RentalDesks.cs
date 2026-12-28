using System.Text.Json;
using Godot;
using UnitSport.Airports.Landside;
using UnitSport.Airports.Passenger;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Terrain.Format;
using UnitSport.Ui;
using UnitSport.Vehicles;

namespace UnitSport.Airports.Rental;

/// <summary>
/// The airports' car rental (#2935), at <c>World/RentalDesks</c> on the server and on every client: the server keeps who rents
/// which car (<see cref="RentalRecord"/>, by the player's id) and decides; offline this copy does both. The rules are
/// <see cref="RentalRules"/>. See <c>docs/notes/world/airport-rental.md</c>.
/// </summary>
public partial class RentalDesks : Node
{
    public const string NodeName = "RentalDesks";
    private const string ServerFile = "user://rentals/rentals.json", LocalFile = "user://rental.json", LocalId = "local", UnprovenPrefix = "peer:";
    private const double StepSeconds = 2;
    private const long Self = 1;

    public static RentalDesks? Instance { get; private set; }

    private bool _server, _alone;
    private Inventory? _pack;
    private Func<IEnumerable<FootPlayer>> _players = () => [];
    private Func<FootPlayer?> _me = () => null;
    private readonly Dictionary<string, RentalRecord> _records = new(StringComparer.Ordinal);
    private PlayerIds? _ids;
    private double _wait;

    private bool Authority => _server || _alone;

    public static RentalDesks Create(Node world, bool server, bool alone, Func<IEnumerable<FootPlayer>> players, Inventory? pack = null, Func<FootPlayer?>? me = null)
    {
        var node = new RentalDesks { Name = NodeName, _server = server, _alone = alone, _pack = pack, _players = players, _me = me ?? (() => null) };
        world.AddChild(node);
        return node;
    }

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (_ids != null) _ids.Identified -= Identified;
        _ids = null;
        if (Instance == this) Instance = null;
    }

    public override void _Ready()
    {
        if (Authority && !Bank.Scratch)
            JsonStore.Read(FilePath, json =>
            {
                foreach (var (id, r) in JsonSerializer.Deserialize<Dictionary<string, RentalRecord>>(json) ?? throw new JsonException("the file says null")) _records[id] = r;
            });
        if (_server && PlayerIds.Server is { } ids) { _ids = ids; ids.Identified += Identified; }
        if (_server) return;
        AddChild(_ui = new RentalUi(this) { Name = "RentalUi" });
        if (_alone) TakeRecord(Copy(RecordOf(LocalId)));
    }

    public override void _Process(double delta)
    {
        if (!Authority || (_wait -= delta) > 0) return;
        _wait = StepSeconds;
        StepServer();
    }

    // ---- the server ------------------------------------------------------------------------------------------------------------

    private string FilePath => _server ? ServerFile : LocalFile;

    private void Save()
    {
        if (Bank.Scratch) return;
        var keep = _records.Where(r => r.Value.Rents && !r.Key.StartsWith(UnprovenPrefix, StringComparison.Ordinal)).ToDictionary(r => r.Key, r => r.Value);
        JsonStore.SaveAsync(FilePath, keep, JsonStore.Indented, e => GD.PushWarning($"[rental] could not write {FilePath}: {e.Message}"));
    }

    private static RentalRecord Copy(RentalRecord r) => RentalRecord.FromJson(r.ToJson())!;
    private RentalRecord RecordOf(string id) => _records.TryGetValue(id, out var r) ? r : _records[id] = new RentalRecord();
    private string KeyOf(long peer) => !_server ? LocalId : _ids?.IdOf(peer) ?? UnprovenPrefix + peer;

    private FootPlayer? BodyOf(long peer)
    {
        if (!_server) return _me();
        foreach (var p in _players()) if (IsInstanceValid(p) && FootPlayer.NetId(p.Name) == peer) return p;
        return null;
    }

    private long PeerOf(string id)
    {
        if (!_server) return Self;
        foreach (int peer in Multiplayer.GetPeers()) if (KeyOf(peer) == id) return peer;
        return 0;
    }

    private void Identified(long peer, string id, string name)
    {
        // a car rented in the first seconds follows them
        if (_records.Remove(UnprovenPrefix + peer, out var early) && early.Rents && !RecordOf(id).Rents) _records[id] = early;
        Tell(peer, id);
    }

    private void Tell(long peer, string id)
    {
        Save();
        string json = RecordOf(id).ToJson();
        if (!_server) TakeRecord(RentalRecord.FromJson(json)!);
        else if (Reaches(peer)) RpcId(peer, MethodName.Mine, json);
    }

    private void Say(long peer, RentalAnswer answer)
    {
        if (!_server) TakeAnswer(answer);
        else if (Reaches(peer)) RpcId(peer, MethodName.Said, (byte)answer);
    }

    private bool Reaches(long peer) => peer > 1 && Multiplayer.GetPeers().Contains((int)peer);

    /// <summary>Whether somebody rents this car: it keeps its name when it is parked, and nobody else (no bot either) drives off in it. Only the server knows.</summary>
    public bool Rented(string car)
    {
        if (!Authority) return false;
        foreach (var r in _records.Values) if (r.Car == car && car.Length > 0) return true;
        return false;
    }

    /// <summary>Server: whether a player may get behind this car's wheel; tells them when not.</summary>
    public bool MayDrive(long peer, string car)
    {
        if (RentalRules.MayDrive(_records, car, KeyOf(peer))) return true;
        Say(peer, RentalAnswer.Locked);
        return false;
    }

    private void Serve(long peer, RentalAsk what, string car)
    {
        string id = KeyOf(peer);
        var r = RecordOf(id);
        if (BodyOf(peer) is not { } body || DeskOf(body, slack: 2) is not { } t) { Say(peer, RentalAnswer.NotHere); return; }
        if (what == RentalAsk.GiveBack)
        {
            var answer = r.Rents ? RentalAnswer.GivenBack : RentalAnswer.NoRental;
            if (r.Rents) End(peer, id, r, answer); else Say(peer, answer);
            return;
        }
        var offers = Offers(t);
        if (what == RentalAsk.Offers) { SendOffers(peer, offers); return; }
        // (the same list it was shown, less what went meanwhile)
        if (offers.FindIndex(o => o.Name == car) is var i && i < 0 || !Wake(car, out var at))
        {
            Say(peer, RentalAnswer.Gone);
            SendOffers(peer, offers.Where(o => o.Name != car).ToList());
            return;
        }
        var g = at.Geodetic;
        RentalRules.Rent(r, offers[i], t.Site.Code, g.LatDeg, g.LonDeg, DateTime.UtcNow);
        GD.Print($"[rental] {id}: {r.Label} {r.Car} in {r.Park} of {r.Airport}");
        Tell(peer, id);
        Say(peer, RentalAnswer.Ok);
    }

    private void End(long peer, string id, RentalRecord r, RentalAnswer why)
    {
        GD.Print($"[rental] {id}: {r.Label} {r.Car} is over ({why})");
        RentalRules.End(r);
        Tell(peer, id);
        Say(peer, why);
    }

    private static readonly Dictionary<int, string?> s_labels = [];

    /// <summary>The ordinary cars asleep in a terminal's car parks. A slot's name is the car's, so a client can ask for no other.</summary>
    private List<RentalOffer> Offers(TerminalPlace t)
    {
        if (DormantVehicles.Instance is not { } fleet) return [];
        var parks = LandsidePlan.PlacesOf(t.Site, t.Terminal).Where(p => p.Kind == AccessPlaceKind.CarPark)
            .Select(p => (p.Label, t.Site.Landside.CarParks.First(c => c.Id == p.Id).Area)).ToList();
        var cars = new List<RentalCar>();
        foreach (var s in fleet.Slots())
        {
            if (s.Train != 0 || fleet.IsAwake(s)) continue;
            if (!s_labels.TryGetValue(s.KindId, out string? label)) s_labels[s.KindId] = label = (Rideable.Create((RideKind)s.KindId) as Car)?.Label;
            if (label == null) continue;
            var g = DormantVehicles.PlaceOf(s).Geodetic;
            cars.Add(new RentalCar(s.NodeName, label, t.Site.FromGeo(g.LatDeg, g.LonDeg)));
        }
        return RentalRules.Offers(cars, parks, t.Terminal.Outline, _records.Values.Where(r => r.Rents).Select(r => r.Car).ToHashSet(StringComparer.Ordinal));
    }

    private static bool Wake(string car, out GlobalPos at)
    {
        at = default;
        if (DormantVehicles.Instance is not { } fleet) return false;
        VehicleSlot? its = null;
        foreach (var s in fleet.Slots()) if (s.NodeName == car) { its = s; break; }
        if (its is not { } slot) return false;
        fleet.Wake(slot);
        at = DormantVehicles.PlaceOf(slot);
        return VehicleManager.Instance?.GetNodeOrNull(car) != null;
    }

    /// <summary>Whether a player is at this car's wheel: their own game knows its name, a server has it in its book (#3226).</summary>
    private bool Drives(FootPlayer p, string car) => p.RideName == car || _server && FootPlayer.NetId(p.Name) is { } peer && VehicleManager.Instance?.Drives(peer, car) == true;

    private void StepServer()
    {
        bool moved = false;
        foreach (var (id, r) in _records)
        {
            if (!r.Rents) continue;
            var body = VehicleManager.Instance?.GetNodeOrNull<VehicleBody>(r.Car);
            GlobalPos? at = body?.Global;
            if (at == null) foreach (var p in _players()) if (IsInstanceValid(p) && Drives(p, r.Car)) { at = p.Global; break; }
            if (at is { } here && here.Body == BodyId.Earth && here.Geodetic is var g && RentalRules.Seen(r, g.LatDeg, g.LonDeg, DateTime.UtcNow)) moved = true;
            var over = RentalRules.Over(r, body?.Wrecked == true, DateTime.UtcNow);
            if (over == RentalAnswer.Ok) { if (moved && body != null) Tell(PeerOf(id), id); continue; }
            End(PeerOf(id), id, r, over);
        }
        if (moved) Save();
    }

    // ---- at the desk -----------------------------------------------------------------------------------------------------------

    /// <summary>The terminal whose rental desk a body stands at, by the plans alone; null at none.</summary>
    private static TerminalPlace? DeskOf(FootPlayer p, float slack)
    {
        var at = PassengerPlaces.Of(p);
        return at is { Terminal: { } t, Plan: { } plan } && RentalCounter.At(plan, at.Level, at.At, slack) != null ? t : null;
    }

    private static (TerminalBuilding Building, TerminalAnchor Anchor)? AtHand(FootPlayer p)
    {
        if (AirportTerminals.Instance?.At(p.GlobalPosition) is not var (_, building)) return null;
        var plan = building.Shape.Plan;
        var q = building.ToLocal(p.GlobalPosition);
        return RentalCounter.At(plan, AirportTerminals.LevelAt(plan, q.Y), new Vector2(q.X, q.Z)) is { } a ? (building, a) : null;
    }

    /// <summary>E at a rental desk (pad Y; VR: reach out and grip).</summary>
    public static bool TryInteract(FootPlayer p)
    {
        if (Instance is not { _ui: { } ui } me || AtHand(p) is not var (building, anchor)) return false;
        me.OfferList = null;
        me.Word = "";
        ui.Open(p, building, anchor);
        me.Request(RentalAsk.Offers);
        return true;
    }

    public static Interaction? InteractionFor(FootPlayer p)
    {
        if (Instance is not { _ui: { } } me || AtHand(p) is not var (building, a)) return null;
        var at = AirportTerminals.At3(building.Shape.Plan, a.Level, a.At);
        return new Interaction(InputHints.Prompt(PlayerInput.InteractMount, me.Record.Rents ? "Your rental car" : "Rent a car"),
            Outline.Box(building, new Transform3D(new Basis(new Vector3(a.Frame.AxisX.X, 0, a.Frame.AxisX.Y), Vector3.Up, new Vector3(a.Frame.AxisZ.X, 0, a.Frame.AxisZ.Y)),
                at + new Vector3(0, a.Y + 0.55f, 0)), new Vector3(a.W, 1.1f, a.D)));
    }

    // ---- the player's own copy -------------------------------------------------------------------------------------------------

    private RentalUi? _ui;
    public RentalRecord Record { get; private set; } = new();
    /// <summary>What the desk offers; null while it is asked.</summary>
    public List<RentalOffer>? OfferList { get; private set; }
    public string Word { get; private set; } = "";
    /// <summary>For the checks: what was said is read, the next word is a new one.</summary>
    internal void Forget() => Word = "";
    public event Action? Changed;

    public void Request(RentalAsk what, string car = "")
    {
        if (Authority) { Serve(Self, what, car); return; }
        if (NetLink.Online(this)) RpcId(1, MethodName.Ask, (byte)what, car);
        else { Word = "There is no connection to the server."; Changed?.Invoke(); }
    }

    private void TakeRecord(RentalRecord r)
    {
        bool had = Record.Rents;
        string was = Record.Car;
        Record = r;
        if (had && (!r.Rents || r.Car != was))
        {
            TakeKey();
            if (AdventureTracks() is { } a) a.UntrackPlace();
        }
        if (r.Rents && r.Car != was && had | _rented) GiveKey();
        _rented = false;
        Changed?.Invoke();
    }

    /// <summary>A car was asked for: the record that comes brings its key. One told at the start of a game does not: the key is in the pack, or lost.</summary>
    private bool _rented;

    public void Rent(string car)
    {
        _rented = true;
        Request(RentalAsk.Rent, car);
    }

    private void TakeAnswer(RentalAnswer a)
    {
        if (a is not RentalAnswer.Ok) _rented = false;
        Word = RentalRules.Say(a, Record);
        if (a is RentalAnswer.GivenBack) Request(RentalAsk.Offers);
        if (_ui is not { IsOpen: true } && Word.Length > 0) ItemController.Instance?.Toast(Word);
        Changed?.Invoke();
    }

    private void SendOffers(long peer, List<RentalOffer> offers)
    {
        if (!_server) TakeOffers(offers);
        else if (Reaches(peer)) RpcId(peer, MethodName.Offered, JsonSerializer.Serialize(offers));
    }

    private void TakeOffers(List<RentalOffer> offers)
    {
        OfferList = offers;
        Changed?.Invoke();
    }

    /// <summary>A key in the pack, in place of an older one.</summary>
    public void GiveKey()
    {
        TakeKey();
        if (_pack is { InMatch: false }) ItemController.Instance?.Give(new ItemStack(ItemId.CarKey, 1, Record.Label));
    }

    private void TakeKey()
    {
        if (_pack is not { InMatch: false } pack) return;
        using (pack.Batch())
            for (int i = 0; i < pack.Capacity; i++) if (pack[i].Id == ItemId.CarKey) pack.TakeFrom(i, 1);
    }

    /// <summary>The key pressed: where the car stands, and the compass leads there.</summary>
    public static string UseKey(FootPlayer p)
    {
        if (Instance is not { Record: { Rents: true } r }) return "This key fits no car any more.";
        if (p.RideName == r.Car) return $"You are driving your {r.Label}.";
        var at = GlobalPos.FromEcef(Ellipsoid.Wgs84.ToEcef(new Geodetic(r.Lat, r.Lon, p.Global.Geodetic.H)));
        AdventureTracks()?.TrackPlace($"Your {r.Label}", at, 8);
        var g = p.Global.Geodetic;
        return RentalRules.Where(r, g.LatDeg, g.LonDeg);
    }

    private static Adventure.AdventureService? AdventureTracks() => Adventure.AdventureService.Instance;

    // ---- the wire --------------------------------------------------------------------------------------------------------------

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Ask(byte what, string car)
    {
        if (_server) Serve(Multiplayer.GetRemoteSenderId(), (RentalAsk)what, car);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Mine(string record)
    {
        if (RentalRecord.FromJson(record) is { } r) TakeRecord(r);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Said(byte answer) => TakeAnswer((RentalAnswer)answer);

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Offered(string offers) => TakeOffers(JsonSerializer.Deserialize<List<RentalOffer>>(offers) ?? []);
}
