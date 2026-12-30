using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Landside;
using UnitSport.Airports.Passenger;
using UnitSport.Airports.Terminal;
using UnitSport.Airports.Traffic;

namespace UnitSport.Bots;

/// <summary>
/// A bot's visit to an airport's terminal (#2579), a skill any brain may run beside <see cref="BotVisit"/>: in by the
/// entrance nearest to it, through security to a gate, a pause there, and out to the street again. One in a car park or at a stop goes to the door by the marked way (#2633). The way inside is the plan's own
/// (the grid <c>TerminalWalk</c> walks every terminal with), not a surface baked from its collision: a terminal has hectares.
/// The server stands the same terminal round its bots (<see cref="AirportTerminals"/>), and its escalators carry them.
/// Where the gate's jet bridge is at an aircraft that stays a while, it goes through it into the cabin and back (#424).
/// Half of them travel (#2935): a ticket and a seat by the methods a player's game asks, the gate's reader when boarding is called,
/// their own seat. They get up again before the bridge leaves: the flight itself is not a bot's yet.
/// Where there is no bridge its flight's bus takes it to the aircraft (<see cref="BotBusTrip"/>, #3010).
/// Where the gates are in another building it rides the cabin there (#2977), looks at a gate and rides back.
/// </summary>
public sealed class BotTerminalVisit(Random rng)
{
    /// <summary>How far a terminal is gone to.</summary>
    public const float FindRadius = 160f;
    /// <summary>How far off a marked way one is followed from.</summary>
    private const float WayRadius = 25f;

    private enum Phase { Plan, Walk, ToDoor, In, Linger, Aboard, Seat, Ashore, Back, Fly, Done, Cabin, Arrived }

    private Phase _phase;
    private double _since = double.NaN;
    private Task<AirportTerminals.GateTrip?>? _trip;
    private TerminalRoute? _route;
    private string _key = "";
    private System.Collections.Generic.List<Vector3>? _way;
    private Core.WorldOrigin? _wayFrame;
    private int _leg;
    // by cabin to a dock: whether it goes there, is there, the way at home, and where it stands in the cabin
    private bool _away, _over;
    private AirportTerminals.GateTrip? _home;
    private float _aside;

    /// <summary>Whether a terminal stands near enough to visit, or a marked way to one begins here.</summary>
    public static bool Near(Bot bot) => AirportTerminals.For(bot.Body.Origin) is { } here
        && (here.At(bot.Body.GlobalPosition, FindRadius) != null || LandsideStore.WayFrom(here, bot.Body.GlobalPosition, WayRadius) != null);

    /// <summary>One thought. True once the visit is over (in the street again, or given up); the intent is then left standing.</summary>
    public bool Think(Bot bot, double now, PhysicsDirectSpaceState3D space)
    {
        var body = bot.Body;
        bot.Intent = BotIntent.Stand;
        if (double.IsNaN(_since)) (_since, _setOut) = (now, body.Global);
        if (_bus != null) return ByBus(bot, now, space);
        // (the terminal is soon far behind)
        if (_phase == Phase.Fly) return Fly(body, now);
        if (AirportTerminals.For(body.Origin)?.At(body.GlobalPosition, _phase <= Phase.Walk ? 1000 : FindRadius * 1.5f) is not var (place, building)) return true;
        var inside = building;
        // (another building may be nearer to it than the one it goes to)
        if (_key.Length > 0 && AirportTerminals.For(body.Origin)!.Standing.TryGetValue(_key, out var its0)) building = its0;
        var plan = building.Shape.Plan;
        switch (_phase)
        {
            case Phase.Plan:
            {
                if (_trip == null)
                {
                    var from = body.GlobalPosition;
                    // the signs may be up in a moment: set off now and it would cut across to the door past every one of them
                    if (now - _since < 60 && LandsideStore.Planning(AirportTerminals.For(body.Origin), from)) return false;
                    if (LandsideStore.WayFrom(AirportTerminals.For(body.Origin), from, WayRadius) is var (_, name, way) && way.Count > 0)
                    {
                        GD.Print($"[bots] {body.Name} \"{bot.Profile.Name}\" follows the signs from {name} to {plan.Key}");
                        (_way, _wayFrame, from) = (way, body.Origin, way[^1]);
                    }
                    var at = building.ToLocal(from);
                    var flat = new Vector2(at.X, at.Z);
                    // --botgate <stand> (the jet bridge's check): to that stand's gate, and waiting there for its bridge
                    int asked = s_gate == null ? -1 : plan.Gates.FindIndex(g => building.Shape.Bridges.Any(b => b.Bridge.Stand == s_gate && b.Bridge.Door == g.Door));
                    int pick = asked >= 0 ? asked : Ticket(body, place, plan) is >= 0 and var its ? its : rng.Next(10000);
                    _key = plan.Key;
                    _away = asked < 0 && _flight == null && plan.Stations.Exists(s => s.Way.Stands.Count > 0) && (s_cabin || plan.Gates.Count == 0 || rng.Next(3) == 0);
                    _trip = TerminalBuilding.Aside(() => _away ? AirportTerminals.TripToCabin(plan, flat, pick) : AirportTerminals.TripToGate(plan, flat, pick));
                }
                if (!_trip.IsCompleted) return false;
                if (_trip.IsFaulted || _trip.Result == null) { GD.Print($"[bots] {body.Name} finds no way into {_key}"); return true; }
                GD.Print($"[bots] {body.Name} \"{bot.Profile.Name}\" heads for gate {_trip.Result.Gate} of {_key}");
                Go(_way != null ? Phase.Walk : Phase.ToDoor, now);
                return false;
            }
            case Phase.Walk:
            {
                // (its frame changed under it: the points are another's)
                if (_wayFrame != body.Origin) return true;
                if (BotSkills.MoveTo(bot, _way![_leg], run: false, 1.2f, space, now) && ++_leg == _way.Count)
                {
                    GD.Print($"[bots] {body.Name} came by the signs to the door of {_key} after {now - _since:F0} s");
                    Go(Phase.ToDoor, now);
                }
                return now - _since > 900 && GiveUp(bot, $"lost at point {_leg} of {_way.Count} of the signed way");
            }
            case Phase.ToDoor:
            {
                // round whatever stands in the street, as to a house's door
                if (BotSkills.MoveTo(bot, building.ToGlobal(_trip!.Result!.In[0]), run: false, 0.9f, space, now))
                {
                    _route = new TerminalRoute(_trip.Result.In);
                    Go(Phase.In, now);
                }
                return now - _since > 240 && GiveUp(bot, "never reached the entrance");
            }
            case Phase.In:
            case Phase.Back:
            {
                // its floor is made as it comes: not onto a floor that is not there yet
                if (!building.Ready(building.ToLocal(body.GlobalPosition), 12)) return false;
                bot.Intent.Wish = _route!.Wish(building, body.GlobalPosition, now, step: 0.5f);
                if (_route.Stuck) return GiveUp(bot, $"stuck at point {_route.Leg} of {_route.Points.Count}, {building.ToLocal(body.GlobalPosition).Snapped(0.1f)}");
                if (!_route.Done) return false;
                if (_away && _over == (_phase == Phase.Back))
                {
                    _home ??= _trip!.Result;
                    _aside = rng.NextSingle() * 3 - 1.5f;
                    Go(Phase.Cabin, now);
                    return false;
                }
                if (_phase == Phase.Back) { GD.Print($"[bots] {body.Name} is back in the street from {_key}"); return true; }
                GD.Print($"[bots] {body.Name} is at gate {_trip!.Result!.Gate} of {_key} after {now - _since:F0} s");
                _linger = s_gate != null ? 3000 : _flight != null ? 3600 : 5 + rng.NextDouble() * 10;
                // every other one waits on a seat
                if (s_gate == null && (s_sit || rng.Next(2) == 0)) (_rest, _linger) = (new BotTerminalRest(), _flight != null ? _linger : 40 + rng.NextDouble() * 50);
                Go(Phase.Linger, now);
                return false;
            }
            case Phase.Cabin:
            {
                // it was taken over, half way
                if (inside != building)
                {
                    GD.Print($"[bots] {body.Name} rode from {_key} to {inside.Shape.Plan.Key} in {now - _since:F0} s");
                    (_key, _over) = (inside.Shape.Plan.Key, !_over);
                    int pick = rng.Next(10000);
                    var there = inside.Shape.Plan;
                    if (_over) _trip = TerminalBuilding.Aside(() => AirportTerminals.TripFromCabin(there, pick));
                    Go(Phase.Arrived, now);
                    return false;
                }
                if (CabinHere(building) is not { } cabin) return GiveUp(bot, "no cabin there");
                var spot = cabin.ToGlobal(new Vector3(_aside, 0, -0.4f)) - body.GlobalPosition;
                spot.Y = 0;
                if (spot.Length() > 0.5f && (cabin.Holds(body.GlobalPosition) || cabin.OpenFor(6))) bot.Intent.Wish = spot.Normalized();
                return now - _since > 300 && GiveUp(bot, "the cabin never took it");
            }
            case Phase.Arrived:
                if (now - _since > 120) return GiveUp(bot, "the cabin's doors stay shut");
                if (CabinHere(building) is not { } stood || !stood.OpenFor(0.5) || !building.Ready(building.ToLocal(body.GlobalPosition), 12)) return false;
                if (!_over) { _route = new TerminalRoute(_home!.Out); Go(Phase.Back, now); return false; }
                if (!_trip!.IsCompleted) return false;
                if (_trip.IsFaulted || _trip.Result == null) return GiveUp(bot, "no way to a gate there");
                _route = new TerminalRoute(_trip.Result.In);
                Go(Phase.In, now);
                return false;
            case Phase.Linger:
                if (_rest != null)
                {
                    bool up = _flight is { } called ? PassengerRules.Boards(called, AirportFlights.Now) || AirportFlights.Now >= called.At(FlightEventKind.GateClosed) : now - _since > _linger;
                    if (!_rest.Think(bot, building, now, up)) return false;
                    _rest = null;
                }
                if (_flight is { } flight && !Boarding(bot, flight, now)) return false;
                if (_boarded && _busDoor >= 0 && _flight is { } its1)
                {
                    _bus = new BotBusTrip(building, place.Site.Code, its1, _busDoor, rng.NextSingle() * 1.2f - 0.6f);
                    return false;
                }
                if (now - _since < _linger && s_gate == null && !_boarded) return false;
                // (the landing before the bridge is shut until its flight boards, #3327)
                bool shut = building.Bridges.Landings.FirstOrDefault(l => l.Door == _trip!.Result!.Door) is { Said.Gate: false };
                if (_bridge == null && !shut && BridgeHere(building) is { } bridge && bridge.StaysOpen(BridgeStay)
                    && (s_gate == null || AirTraffic.Clock > bridge.Order!.Value.At + bridge.Seconds + 90))
                {
                    _bridge = bridge;
                    _route = new TerminalRoute([.. _trip!.Result!.Board ?? [], .. BridgeWay.Aboard(bridge.Plan, bridge.Pose)]);
                    GD.Print($"[bots] {body.Name} goes aboard by the jet bridge at stand {bridge.Plan.Stand}");
                    Go(Phase.Aboard, now);
                    return false;
                }
                if (now - _since < _linger) return false;
                // (in a dock the way ends before the cabin's doors, not behind them)
                _route = new TerminalRoute(_over ? _trip!.Result!.Out[..^1] : _trip!.Result!.Out);
                Go(Phase.Back, now);
                return false;
            case Phase.Aboard:
            case Phase.Ashore:
                if (!IsInstanceValid(_bridge) || _bridge!.Moving && !_bridge.Holds(body)) return GiveUp(bot, "the jet bridge has gone");
                // (one that is called back with it inside carries it: it stands)
                if (_bridge.Moving) { _since = now; return false; }
                if (!_bridge.IsSolid) return now - _since > 60 && GiveUp(bot, "the jet bridge is not there");
                bot.Intent.Wish = _route!.Wish(building, body.GlobalPosition, now, step: 0.5f);
                if (_route.Stuck) return GiveUp(bot, $"stuck in the jet bridge at point {_route.Leg} of {_route.Points.Count}, {building.ToLocal(body.GlobalPosition).Snapped(0.1f)}");
                if (!_route.Done) return false;
                if (_phase == Phase.Aboard)
                {
                    GD.Print($"[bots] {body.Name} is in the cabin at stand {_bridge.Plan.Stand} (deck '{body.DeckOn}')");
                    Go(Phase.Seat, now);
                    return false;
                }
                GD.Print($"[bots] {body.Name} is back at gate {_trip!.Result!.Gate} from the aircraft");
                if (_flight != null) AirPassengers.Instance?.Serve(body, PassengerAsk.GiveUp);
                _route = new TerminalRoute(_trip.Result.Ashore);
                Go(Phase.Back, now);
                return false;
            case Phase.Seat:
                // its own seat, and there it stays; or a look round, and out again while the bridge is there
                if (_boarded && !body.Sitting) { Sit(bot, now); if (now - _since < 120) return false; }
                if (body.Sitting) { Go(Phase.Fly, now); return false; }
                if (now - _since < 6) return false;
                if (!IsInstanceValid(_bridge) || !_bridge!.StaysOpen(20)) { GD.Print($"[bots] {body.Name} stays aboard: the bridge leaves"); Go(Phase.Fly, now); return false; }
                var ashore = BridgeWay.Aboard(_bridge.Plan, _bridge.Pose);
                ashore.Reverse();
                _route = new TerminalRoute(ashore);
                Go(Phase.Ashore, now);
                return false;
            default:
                return true;
        }
    }

    // ---- travelling (#2935) ----------------------------------------------------------------------------------------------------

    // --botcabin (a check's): always by cabin to a dock where there is one
    private static readonly bool s_cabin = Core.CmdArgs.Has("--botcabin");
    private static readonly bool s_fly = Core.CmdArgs.Has("--botfly") || Core.CmdArgs.Has("--botbus");
    // --botbus: always a flight that is boarded by bus
    private static readonly bool s_bus = Core.CmdArgs.Has("--botbus");
    /// <summary>The door its bus is boarded by; −1: it goes by a bridge.</summary>
    private int _busDoor = -1;
    private BotBusTrip? _bus;

    /// <summary>By bus to the aircraft and into its seat; who misses the last one goes back to the street.</summary>
    private bool ByBus(Bot bot, double now, PhysicsDirectSpaceState3D space)
    {
        var body = bot.Body;
        if (body.Sitting) { _bus = null; Go(Phase.Seat, now); return false; }
        if (_seating > 0)
        {
            if (now - _seating > 120) return GiveUp(bot, "its seat is not to be had");
            Sit(bot, now);
            return false;
        }
        switch (_bus!.Think(bot, now, space))
        {
            case BotBusTrip.Result.Going: return false;
            case BotBusTrip.Result.InCabin: _seating = now; return false;
            case BotBusTrip.Result.Missed:
                GD.Print($"[bots] {body.Name} has missed the last bus of {_flight?.Number}");
                AirPassengers.Instance?.Serve(body, PassengerAsk.GiveUp);
                (_bus, _busDoor, _flight, _boarded, _linger) = (null, -1, null, false, 0);
                return false;
            default: return GiveUp(bot, $"lost on the way by {_bus.State}");
        }
    }

    private double _seating;
    private Flight? _flight;
    private bool _boarded, _asked;
    private double _next;

    /// <summary>A ticket and a seat for a flight that leaves by a jet bridge within the hour; its gate's place in the plan, -1 without one.</summary>
    private int Ticket(Player.FootPlayer body, TerminalPlace place, TerminalPlan plan)
    {
        string airport = place.Site.Code;
        if (!s_fly && rng.Next(2) == 0 || AirPassengers.Instance is not { } desk || AirportFlights.Book(airport) is not { } book) return -1;
        var now = AirportFlights.Now;
        foreach (var (f, no) in PassengerRules.Offers(book, now, 12, f => PassengerPlaces.SeatsOf(airport, f)))
        {
            if (no != PassengerAnswer.Ok || (f.Blocks - now).TotalMinutes is < 12 or > 60) continue;
            int gate = plan.Gates.FindIndex(g => g.Stand == f.Stand && g.Contact && g.Door >= 0);
            _busDoor = -1;
            // (one without a bridge goes by bus, #3010: its gate is by the ground, and there must be time to walk to it)
            if (gate < 0 && (f.Blocks - now).TotalMinutes > 32 && BotBusTrip.GateFor(place.Site, place, plan, f.Stand) is >= 0 and var by) (gate, _busDoor) = (by, plan.Gates[by].Door);
            if (s_bus && _busDoor < 0) continue;
            if (gate < 0 || desk.Serve(body, PassengerAsk.Buy, airport, f.Id) != PassengerAnswer.Ok || desk.Serve(body, PassengerAsk.CheckIn) != PassengerAnswer.Ok) continue;
            _flight = f;
            return gate;
        }
        return -1;
    }

    /// <summary>At the gate with a ticket: to its reader once boarding is called. True when there is nothing left to do or to wait for.</summary>
    private bool Boarding(Bot bot, Flight flight, double now)
    {
        var (body, desk) = (bot.Body, AirPassengers.Instance);
        // (read or not, once the gate is shut there is no more going aboard)
        if (AirportFlights.Now >= flight.At(FlightEventKind.GateClosed)) { (_flight, _linger) = (null, 0); return true; }
        if (_boarded || desk?.RecordOf(body) is not { HasPass: true }) { if (!_boarded) (_flight, _linger) = (null, 0); return true; }
        if (now < _next || !PassengerRules.Boards(flight, AirportFlights.Now)) return false;
        _next = now + 2;
        var answer = desk.Serve(body, PassengerAsk.ReadPass);
        if (answer == PassengerAnswer.Ok) { _boarded = true; GD.Print($"[bots] {body.Name} has its pass read at gate {_trip!.Result!.Gate}"); }
        else GD.Print($"[bots] {body.Name} at gate {_trip!.Result!.Gate}: {answer}");
        return _boarded;
    }

    /// <summary>Along the aisle to the row on its pass, and into that seat.</summary>
    private void Sit(Bot bot, double now)
    {
        var body = bot.Body;
        if (body.Sitting || _asked && now < _next) return;
        int seat = AirPassengers.Instance?.RecordOf(body).Seat ?? 0;
        if (seat == 0 || Vehicles.VehicleManager.Instance?.GetNodeOrNull<Vehicles.VehicleBody>(body.DeckOn.Length > 2 ? body.DeckOn[2..] : "-") is not { } plane
            || Player.FootPlayer.SeatStandSpot(plane, seat) is not { } spot) { _boarded = false; return; }
        var to = spot - body.GlobalPosition;
        to.Y = 0;
        if (to.Length() > 0.5f) { bot.Intent.Wish = to.Normalized(); return; }
        (_asked, _next) = (true, now + 5);
        World.TransitService.Instance?.AskSeat(body.DeckOn, seat, granted =>
        {
            bool sits = granted == seat && GodotObject.IsInstanceValid(plane) && body.TrySitAboard(plane, granted);
            GD.Print($"[bots] {body.Name} {(sits ? "sits in" : "did not get")} its seat {AirPassengers.Instance?.RecordOf(body).SeatName}");
        }, body);
    }

    /// <summary>Where its visit began: where it is brought back to after a flight.</summary>
    private Core.GlobalPos _setOut;
    private bool _landed;

    /// <summary>
    /// In the aircraft, from the gate until it is over: at the destination, or as soon as no player is in it any more. It does not walk
    /// about there (its players are elsewhere): it is brought back to where it set out.
    /// </summary>
    private bool Fly(Player.FootPlayer body, double now)
    {
        if (AirPassengers.Instance is not { } desk) return true;
        desk.FlyBot(body, () => _landed = true);
        var step = desk.RecordOf(body).Step;
        if (!_landed && step != PassengerStep.Arrived)
        {
            if (body.Aboard || step == PassengerStep.Flying) _since = now;
            if (now - _since < 10) return false;
        }
        desk.FlyBot(body, null);
        if (step == PassengerStep.Arrived) desk.Serve(body, PassengerAsk.GiveUp);
        body.LeaveDeck();
        if (body.Origin is { } origin) body.PlaceAt(origin.ToWorld(_setOut) + Vector3.Up * 0.5f, body.Rotation.Y);
        GD.Print($"[bots] {body.Name} is brought back from its flight");
        return true;
    }

    /// <summary>How long a bridge must stay for a bot to go through it and back, seconds.</summary>
    private const double BridgeStay = 120;
    private JetBridge? _bridge;
    private static readonly string? s_gate = Core.CmdArgs.Value("--botgate");

    private JetBridge? BridgeHere(TerminalBuilding building)
    {
        foreach (var b in building.Bridges.All)
            if (b.Plan.Door == _trip!.Result!.Door) return b;
        return null;
    }

    /// <summary>The cabin it goes by: at home the one its way ends at, in the dock the one it came with.</summary>
    private TerminalShuttle? CabinHere(TerminalBuilding building)
    {
        foreach (var s in building.Shuttles) if (_over || s.Door == _home!.Door) return s;
        return null;
    }

    private static bool IsInstanceValid(JetBridge? b) => GodotObject.IsInstanceValid(b);

    private double _linger;
    /// <summary>Its wait on a seat (#3255); --botsit (a check's): always.</summary>
    private BotTerminalRest? _rest;
    private static readonly bool s_sit = Core.CmdArgs.Has("--botsit");

    /// <summary>What it is doing, for logs.</summary>
    public string State => _bus != null ? _bus.State : _route == null ? $"{_phase}{(_trip is { IsCompleted: false } ? ", finding the way" : "")}" : $"{_phase}, point {_route.Leg} of {_route.Points.Count}";

    private bool GiveUp(Bot bot, string why)
    {
        GD.Print($"[bots] {bot.Body.Name} gives up its visit to {_key}: {why}");
        return true;
    }

    private void Go(Phase phase, double now) => (_phase, _since) = (phase, now);
}
