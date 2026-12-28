using System.Text.Json;
using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Vehicles;
using UnitSport.World;

namespace UnitSport.Airports.Passenger;

public partial class AirPassengers
{
    private const string ServerFile = "user://passengers/passengers.json", LocalFile = "user://passenger.json", LocalId = "local", UnprovenPrefix = "peer:";
    private const double StepSeconds = 0.5, OfferSeconds = 5;
    /// <summary>A thing just taken is not looked at this long: the taker's place comes behind their word, and before the arch is landside.</summary>
    private const double GraceSeconds = 8;
    /// <summary>Somewhere no plan knows for this long: given back rather than kept for ever.</summary>
    private const double UnknownSeconds = 120;
    private const int MostHeld = 12;

    private readonly Dictionary<string, PassengerRecord> _records = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _grace = [], _offered = [], _lost = [];
    private PlayerIds? _ids;
    private TransitService? _transit;
    private double _wait;

    private string FilePath => _server ? ServerFile : LocalFile;

    private void ReadyServer()
    {
        if (!Bank.Scratch)
            JsonStore.Read(FilePath, json =>
            {
                foreach (var (id, r) in JsonSerializer.Deserialize<Dictionary<string, PassengerRecord>>(json) ?? throw new JsonException("the file says null")) _records[id] = r;
            });
        if (_server && PlayerIds.Server is { } ids) { _ids = ids; ids.Identified += Identified; }
        if (!_server) TakeRecord(Copy(RecordOf(LocalId)));
    }

    private void Save()
    {
        if (Bank.Scratch) return;
        var keep = _records.Where(r => !r.Value.Empty && !r.Key.StartsWith("bot:", StringComparison.Ordinal) && !r.Key.StartsWith(UnprovenPrefix, StringComparison.Ordinal))
            .ToDictionary(r => r.Key, r => r.Value);
        JsonStore.SaveAsync(FilePath, keep, JsonStore.Indented, e => GD.PushWarning($"[passenger] could not write {FilePath}: {e.Message}"));
    }

    private static PassengerRecord Copy(PassengerRecord r) => PassengerRecord.FromJson(r.ToJson())!;

    private PassengerRecord RecordOf(string id) => _records.TryGetValue(id, out var r) ? r : _records[id] = new PassengerRecord();

    /// <summary>What a player's record is kept under: a player not proven yet can fly, but nothing of theirs is held.</summary>
    private string KeyOf(long peer) => !_server && peer == Self ? LocalId : _ids?.IdOf(peer) ?? UnprovenPrefix + peer;

    /// <summary>What a passenger holds, for bots and checks. The server's own: not to be changed.</summary>
    public PassengerRecord RecordOf(FootPlayer p) => RecordOf(KeyOf(PeerOf(p)));

    /// <summary>The playtest's (<c>src/Playtest</c>), played alone: a journey set to the point it begins at.</summary>
    internal void Set(FootPlayer p, Action<PassengerRecord> change)
    {
        var (peer, id) = (PeerOf(p), KeyOf(PeerOf(p)));
        change(RecordOf(id));
        Tell(peer, id);
    }

    /// <summary>Whose a body is. Played alone, only the player's own is theirs: a bot beside them has its own record, or none.</summary>
    private long PeerOf(FootPlayer p) => _server ? FootPlayer.NetId(p.Name) ?? 0 : p == _me() ? Self : FootPlayer.NetId(p.Name) is { } id && id != Self ? id : 0;

    private FootPlayer? BodyOf(long peer)
    {
        foreach (var p in _players()) if (IsInstanceValid(p) && PeerOf(p) == peer) return p;
        return null;
    }

    private void Identified(long peer, string id, string name)
    {
        // a ticket bought in the first seconds follows them
        if (_records.Remove(UnprovenPrefix + peer, out var early) && early.Travels && !RecordOf(id).Travels)
        {
            early.Held = RecordOf(id).Held;
            _records[id] = early;
        }
        Tell(peer, id);
        if (_belts.Count > 0) ToOwner(peer, MethodName.OnBelts, () => { }, JsonSerializer.Serialize(_belts));
    }

    private void Tell(long peer, string id)
    {
        var r = RecordOf(id);
        Save();
        string json = r.ToJson();
        ToOwner(peer, MethodName.Mine, () => TakeRecord(PassengerRecord.FromJson(json)!), json);
    }

    // ---- asked -----------------------------------------------------------------------------------------------------------------

    /// <summary>A bot asks with its body what a player's game asks over the wire.</summary>
    public PassengerAnswer Serve(FootPlayer body, PassengerAsk what, string airport = "", string flight = "") => Serve(PeerOf(body), what, airport, flight);

    private PassengerAnswer Serve(long peer, PassengerAsk what, string airport, string flight)
    {
        string id = KeyOf(peer);
        var r = RecordOf(id);
        string before = r.ToJson();
        var answer = Decide(peer, r, what, airport, flight);
        if (r.ToJson() != before) Tell(peer, id);
        if (what != PassengerAsk.Down)
        {
            GD.Print($"[passenger] {id}: {what} {(flight.Length > 0 ? flight : r.Flight)}: {answer}{(r.Seat > 0 ? $", seat {r.SeatName}" : "")}");
            ToOwner(peer, MethodName.Said, () => TakeAnswer(what, answer), (byte)what, (byte)answer);
        }
        return answer;
    }

    private PassengerAnswer Decide(long peer, PassengerRecord r, PassengerAsk what, string airport, string flight)
    {
        var now = AirportFlights.Now;
        if (r.Step == PassengerStep.Flying && what is not (PassengerAsk.Down or PassengerAsk.ToDestination)) return PassengerAnswer.InFlight;
        switch (what)
        {
            case PassengerAsk.Buy:
            {
                if (AirportFlights.Book(airport)?.Find(flight, now) is not { } f) return PassengerAnswer.NoFlight;
                if (PassengerRules.Offered(f, now, PassengerPlaces.SeatsOf(airport, f)) is var no && no != PassengerAnswer.Ok) return no;
                if (r.Airport != airport || r.Flight != f.Id) PassengerRules.Buy(r, airport, f);
                return PassengerAnswer.Ok;
            }
            case PassengerAsk.CheckIn or PassengerAsk.AnotherSeat:
            {
                if (!r.Travels) return PassengerAnswer.NoTicket;
                if (FlightOf(r) is not { } f) return PassengerAnswer.NoFlight;
                if (PassengerRules.Offered(f, now, SeatPlan()) is var no && no != PassengerAnswer.Ok) return no;
                return PassengerRules.CheckIn(r, SeatPlan()!.Value, Taken(r, f, SeatPlan()!.Value), what == PassengerAsk.AnotherSeat);
                SeatPlan? SeatPlan() => PassengerPlaces.SeatsOf(r.Airport, f);
            }
            case PassengerAsk.TakeBag:
            {
                if (_belts.Find(b => r.Held.Exists(h => h.Token == b.Token)) is not { } bag || r.Held.Find(h => h.Token == bag.Token) is not { } held) return PassengerAnswer.NoBag;
                if (BodyOf(peer) is not { } taker || PassengerPlaces.Of(taker) is not { Terminal: { } t, Plan: { } hall } at || t.Key != bag.Terminal
                    || BeltsOf(hall).Find(b => b.Number == bag.Belt) is not { } belt || !ArrivalRules.At(belt, at.Level, at.At)) return PassengerAnswer.NotHere;
                held.Due = true;
                _belts.Remove(bag);
                TellBelts();
                return PassengerAnswer.Ok;
            }
            case PassengerAsk.ReadPass:
            {
                if (BodyOf(peer) is not { } body) return PassengerAnswer.NotHere;
                var at = PassengerPlaces.Of(body);
                if (at.Plan == null || PassengerRules.CounterAt(at.Plan, at.Level, at.At, slack: 2) is not { } gate || PassengerRules.ServiceOf(at.Plan, gate) != CounterService.Gate)
                    return PassengerAnswer.NotHere;
                var f = FlightOf(r);
                var answer = PassengerRules.ReadPass(r, f, f == null || at.Airport != r.Airport ? null : PassengerPlaces.GateOf(r.Airport, f, out _), gate.Ref ?? "", now);
                Sound(answer == PassengerAnswer.Ok ? 1 : 2, at.Terminal!.Key, at.Plan.Anchors.IndexOf(gate));
                return answer;
            }
            case PassengerAsk.ToDestination:
                return DecideToDestination(peer, r);
            case PassengerAsk.NoGround:
                return DecideNoGround(peer);
            case PassengerAsk.Landed:
                // there: what is held comes back now, not when the wait is over
                string landed = KeyOf(peer);
                _leftFrom.Remove(landed);
                _sent.Remove(landed);
                return PassengerAnswer.Ok;
            case PassengerAsk.GiveUp:
                r.EndJourney();
                return PassengerAnswer.Ok;
            case PassengerAsk.Down:
                // (once their body is seen to lie there, <see cref="Fell"/>: it may come after the word)
                _fell[KeyOf(peer)] = GameClock.Now;
                return PassengerAnswer.Ok;
            default:
                return PassengerAnswer.NoFlight;
        }
    }

    private static Flight? FlightOf(PassengerRecord r) => r.Travels ? AirportFlights.Book(r.Airport)?.Find(r.Flight, AirportFlights.Now) : null;

    /// <summary>The seats of a flight that are somebody's: on a pass, or another passenger's (#3049).</summary>
    private HashSet<int> Taken(PassengerRecord but, Flight f, SeatPlan seats)
    {
        var taken = new HashSet<int>(PassengerPlaces.CrowdOf(f, seats).Seats);
        foreach (var o in _records.Values) if (o != but && o.HasPass && o.Flight == but.Flight && o.Airport == but.Airport) taken.Add(o.Seat);
        return taken;
    }

    /// <summary>0 the arch's alarm, 1 a pass read, 2 a pass refused.</summary>
    private void Sound(int sound, string terminal, int anchor)
    {
        if (!_server) PlayHeard((byte)sound, terminal, anchor);
        else Rpc(MethodName.Heard, (byte)sound, terminal, anchor);
    }

    // ---- held ------------------------------------------------------------------------------------------------------------------

    private void ServeHand(long peer, string token, HeldKind kind, string airport, string stacks)
    {
        string id = KeyOf(peer);
        var r = RecordOf(id);
        bool sane = token.Length is > 8 and <= 40 && Enum.IsDefined(kind) && airport.Length <= 8;
        if (kind == HeldKind.Weapons && BodyOf(peer) is { } body && PassengerPlaces.Of(body) is { Plan: { } plan } at)
        {
            TerminalAnchor? arch = null;
            foreach (var a in plan.Anchors)
                if (a.Kind == AnchorKind.Lane && (arch == null || a.At.DistanceSquaredTo(at.At) < arch.At.DistanceSquaredTo(at.At))) arch = a;
            if (arch != null) Sound(0, at.Terminal!.Key, plan.Anchors.IndexOf(arch));
        }
        bool known = r.Held.Exists(h => h.Token == token);
        bool keep = known || sane && !id.StartsWith(UnprovenPrefix, StringComparison.Ordinal) && r.Held.Count < MostHeld && (kind != HeldKind.Bag || !r.BagDropped)
            && Unpack(stacks) is { Count: > 0 };
        if (keep && !known)
        {
            r.Held.Add(new HeldThing(token, kind, airport, Unpack(stacks)!));
            _grace[token] = GameClock.Now + GraceSeconds;
            GD.Print($"[passenger] {id}: {kind} held at {airport}, {r.Held[^1].Stacks.Count} stack(s)");
            Tell(peer, id);
        }
        ToOwner(peer, MethodName.Kept, () => TakeKept(token, keep), token, keep);
    }

    /// <summary>The owner has a thing again, but for <paramref name="missing"/>; or, of one just handed over, some of it was gone by then.</summary>
    private void ServeGot(long peer, string token, string missing)
    {
        string id = KeyOf(peer);
        var r = RecordOf(id);
        int i = r.Held.FindIndex(h => h.Token == token);
        if (i < 0 || Unpack(missing) is not { } left) return;
        if (left.Count == 0)
        {
            GD.Print($"[passenger] {id}: has their {r.Held[i].Kind} back");
            r.Held.RemoveAt(i);
            _offered.Remove(token);
            _grace.Remove(token);
        }
        else
        {
            var h = r.Held[i];
            r.Held[i] = new HeldThing(token, h.Kind, h.Airport, left) { Through = h.Through, Due = h.Due };
        }
        Tell(peer, id);
    }

    // ---- every half second -----------------------------------------------------------------------------------------------------

    private void StepServer(double delta)
    {
        if ((_wait -= delta) > 0) return;
        _wait = StepSeconds;
        double real = GameClock.Now;
        _here.Clear();
        if (_transit == null && (_transit = TransitService.Instance) != null) _transit.Reserved = Reserved;
        foreach (var p in _players())
        {
            if (!IsInstanceValid(p)) continue;
            Seats(p);
            long peer = PeerOf(p);
            string id = KeyOf(peer);
            _here.Add(id);
            var at = PassengerPlaces.Of(p);
            Fly(p, peer, id, at, real);
            if (!_records.TryGetValue(id, out var r) || r.Empty) { _fell.Remove(id); continue; }
            Fell(id, r, p, real);
            // (told to go to a gate and not there yet: where they are says nothing)
            bool sent = SentAway(id, r, at, real);
            if (!sent) Arrival(peer, id, r, at, real);
            if (r.Travels && AirportFlights.Book(r.Airport) is { } book)
            {
                var f = book.Find(r.Flight, AirportFlights.Now);
                bool aboard = at.Place == PassengerPlace.Aboard && (f == null || PassengerPlaces.FlightOf(p.DeckOn) is not { } on || on.Flight.Id == r.Flight);
                if (PassengerRules.Missed(r, f, AirportFlights.Now, aboard))
                {
                    var why = f is { Cancelled: true } ? PassengerAnswer.Cancelled : f == null ? PassengerAnswer.NoFlight : PassengerAnswer.GateClosed;
                    GD.Print($"[passenger] {id}: {r.Flight} leaves without them ({why})");
                    r.EndJourney();
                    Tell(peer, id);
                    ToOwner(peer, MethodName.Said, () => TakeAnswer(PassengerAsk.GiveUp, why), (byte)PassengerAsk.GiveUp, (byte)why);
                }
            }
            if (r.Held.Count > 0 && r.Step != PassengerStep.Flying && !sent) Return(peer, id, r, at, real);
        }
        // the bag of who has left the game goes off the belt, and on it again when they are back in the hall (#3226)
        if (_belts.Count > 0 && _belts.RemoveAll(b => !_here.Any(id => _records.TryGetValue(id, out var r) && r.Held.Exists(h => h.Token == b.Token))) > 0) TellBelts();
    }

    /// <summary>Who is in the game, at the last step.</summary>
    private readonly HashSet<string> _here = new(StringComparer.Ordinal);
    /// <summary>Who said they were knocked out, and when.</summary>
    private readonly Dictionary<string, double> _fell = new(StringComparer.Ordinal);
    /// <summary>So long a knock-out may take to be seen here after it was said, s.</summary>
    private const double FellSeconds = 5;

    /// <summary>Knocked out: what is held for them comes back. Their game says so, but only a body that lies there counts, or anybody could have a weapon back airside.</summary>
    private void Fell(string id, PassengerRecord r, FootPlayer p, double now)
    {
        if (!_fell.TryGetValue(id, out double said)) return;
        if (p.Down == 1)
        {
            foreach (var h in r.Held) PassengerRules.Returns(h, PassengerPlace.Unknown, "", dead: true, r.Travels);
            _fell.Remove(id);
        }
        else if (now - said > FellSeconds)
        {
            GD.Print($"[passenger] {id}: said to be knocked out, but stands; nothing given back");
            _fell.Remove(id);
        }
    }

    // ---- the arrival -----------------------------------------------------------------------------------------------------------

    /// <summary>The passengers' bags that go round on the belts now, everywhere.</summary>
    private readonly List<BeltBag> _belts = [];
    /// <summary>Since when somebody waits in the reclaim hall.</summary>
    private readonly Dictionary<string, double> _waits = [];
    private static readonly bool s_lands = CmdArgs.Has("--passengerlands");
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TerminalPlan, List<UnitSport.Airports.People.CrowdBelt>> s_belts = new();
    /// <summary>The belt a journey's bag comes on: in a terminal of two countries (#3027) the one in the part one lands in, as the signs lead there.</summary>
    private static int BeltOf(TerminalPlan plan, PassengerTrip? trip)
    {
        int number = trip?.Belt ?? 0;
        if (plan.Second != null)
        {
            var place = UnitSport.Airports.Info.InfoPlace.Of(plan);
            number = place.Belt(number, place.InSector(trip?.Stand, trip?.Gate));
        }
        return ArrivalRules.BeltOf(BeltsOf(plan), number);
    }
    private static List<UnitSport.Airports.People.CrowdBelt> BeltsOf(TerminalPlan plan) => s_belts.GetValue(plan, ArrivalRules.Belts);

    private void Arrival(long peer, string id, PassengerRecord r, in PassengerPlaces.Spot at, double now)
    {
        // (a bag that is back, or was left behind for the street)
        if (_belts.RemoveAll(b => r.Held.Exists(h => h.Token == b.Token && h.Due)) > 0) TellBelts();
        // (a check of the arrival alone: who has dropped a bag and is through security has just landed here)
        if (s_lands && r is { Step: PassengerStep.CheckedIn, BagDropped: true } && at.Place == PassengerPlace.Airside)
        {
            (r.Step, r.Trip) = (PassengerStep.Arrived, new PassengerTrip { Airport = at.Airport, Belt = 1, Border = true });
            Tell(peer, id);
        }
        if (r.Step != PassengerStep.Arrived) { _waits.Remove(id); return; }
        if (ArrivalRules.Over(r, at.Place))
        {
            GD.Print($"[passenger] {id}: arrived in {r.City}, out in the street");
            foreach (var h in r.Held) h.Due = true;
            _belts.RemoveAll(b => r.Held.Exists(h => h.Token == b.Token));
            TellBelts();
            _waits.Remove(id);
            r.EndJourney();
            Tell(peer, id);
            return;
        }
        if (at is not { Terminal: { } t, Plan: { } plan } || r.Held.Find(h => h.Kind == HeldKind.Bag && !h.Due) is not { } bag || _belts.Exists(b => b.Token == bag.Token)) return;
        if (plan.ZoneAt(at.Level, at.At, patches: false) is not (>= 0 and var z) || plan.Zones[z].Kind != ZoneKind.Reclaim) { _waits.Remove(id); return; }
        var belts = BeltsOf(plan);
        if (belts.Count == 0) return;
        if (!_waits.TryGetValue(id, out double since)) _waits[id] = since = now;
        bool first = r.Trip is { Airport: var icao, Flight.Length: > 0 } trip && AirportFlights.Book(icao)?.Find(trip.Flight, AirportFlights.Now) is { } f && AirportFlights.Now >= f.At(FlightEventKind.FirstBag);
        if (!first && now - since < ArrivalRules.BagAfter) return;
        int number = BeltOf(plan, r.Trip);
        _belts.Add(ArrivalRules.Put(bag.Token, t.Key, belts.Find(b => b.Number == number)!, bag.Stacks[0].Item, Traffic.AirTraffic.Clock));
        GD.Print($"[passenger] {id}: the bag is on belt {number} of {t.Key}");
        TellBelts();
    }

    private void TellBelts()
    {
        if (!_server) { TakeBelts([.. _belts]); return; }
        string json = JsonSerializer.Serialize(_belts);
        foreach (int peer in Multiplayer.GetPeers()) RpcId(peer, MethodName.OnBelts, json);
    }

    private void Return(long peer, string id, PassengerRecord r, in PassengerPlaces.Spot at, double now)
    {
        if (at.Place != PassengerPlace.Unknown) _lost.Remove(id);
        else if (!_lost.TryGetValue(id, out double since)) _lost[id] = now;
        else if (now - since > UnknownSeconds) foreach (var h in r.Held) h.Due = true;
        bool changed = false;
        foreach (var h in r.Held)
        {
            if (!h.Due && _grace.TryGetValue(h.Token, out double until) && now < until) continue;
            var was = (h.Due, h.Through);
            bool back = PassengerRules.Returns(h, at.Place, at.Airport, dead: false, r.Travels);
            changed |= was != (h.Due, h.Through);
            if (!back || _offered.TryGetValue(h.Token, out double last) && now - last < OfferSeconds) continue;
            _offered[h.Token] = now;
            string stacks = Pack(h.Stacks);
            var (token, kind, list) = (h.Token, h.Kind, h.Stacks);
            // (alone, the answer comes at once and takes it off this list)
            if (!_server) Callable.From(() => TakeBack(token, kind, list)).CallDeferred();
            else ToOwner(peer, MethodName.Back, () => { }, token, (byte)kind, stacks);
        }
        if (changed) Save();
    }

    // ---- seats -----------------------------------------------------------------------------------------------------------------

    /// <summary>An aircraft with somebody in it: its seats are the transit service's to hand out, as a bus's.</summary>
    private void Seats(FootPlayer p)
    {
        if (_transit is not { } t || !PassengerPlaces.AboardAircraft(p.DeckOn) || t.OfKey(p.DeckOn) != null) return;
        if (VehicleManager.Instance?.GetNodeOrNull<VehicleBody>(p.DeckOn[2..]) is { } body) t.Register(TransitService.Parked(body), null);
    }

    /// <summary>The pilots' seats, and those on another passenger's pass.</summary>
    private bool Reserved(string deck, int seat, FootPlayer asker)
    {
        if (!PassengerPlaces.AboardAircraft(deck)) return false;
        if (seat < SeatPlan.First) return true;
        if (PassengerPlaces.FlightOf(deck) is not var (airport, flight, _)) return false;
        string id = KeyOf(PeerOf(asker));
        foreach (var (other, r) in _records) if (other != id && r.HasPass && r.Seat == seat && r.Flight == flight.Id && r.Airport == airport) return true;
        return false;
    }
}
