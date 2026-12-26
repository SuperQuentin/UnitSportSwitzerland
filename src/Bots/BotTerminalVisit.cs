using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.Landside;
using UnitSport.Airports.Terminal;
using UnitSport.Airports.Traffic;

namespace UnitSport.Bots;

/// <summary>
/// A bot's visit to an airport's terminal (#2579), a skill any brain may run beside <see cref="BotVisit"/>: in by the
/// entrance nearest to it, through security to a gate, a pause there, and out to the street again. One in a car park or at a stop goes to the door by the marked way (#2633). The way inside is the plan's own
/// (the grid <c>TerminalWalk</c> walks every terminal with), not a surface baked from its collision: a terminal has hectares.
/// The server stands the same terminal round its bots (<see cref="AirportTerminals"/>), and its escalators carry them.
/// Where the gate's jet bridge is at an aircraft that stays a while, it goes through it into the cabin and back (#424).
/// </summary>
public sealed class BotTerminalVisit(Random rng)
{
    /// <summary>How far a terminal is gone to.</summary>
    public const float FindRadius = 160f;
    /// <summary>How far off a marked way one is followed from.</summary>
    private const float WayRadius = 25f;

    private enum Phase { Plan, Walk, ToDoor, In, Linger, Aboard, Seat, Ashore, Back, Done }

    private Phase _phase;
    private double _since = double.NaN;
    private Task<AirportTerminals.GateTrip?>? _trip;
    private TerminalRoute? _route;
    private string _key = "";
    private System.Collections.Generic.List<Vector3>? _way;
    private Core.WorldOrigin? _wayFrame;
    private int _leg;

    /// <summary>Whether a terminal stands near enough to visit, or a marked way to one begins here.</summary>
    public static bool Near(Bot bot) => AirportTerminals.For(bot.Body.Origin) is { } here
        && (here.At(bot.Body.GlobalPosition, FindRadius) != null || LandsideStore.WayFrom(here, bot.Body.GlobalPosition, WayRadius) != null);

    /// <summary>One thought. True once the visit is over (in the street again, or given up); the intent is then left standing.</summary>
    public bool Think(Bot bot, double now, PhysicsDirectSpaceState3D space)
    {
        var body = bot.Body;
        bot.Intent = BotIntent.Stand;
        if (double.IsNaN(_since)) _since = now;
        if (AirportTerminals.For(body.Origin)?.At(body.GlobalPosition, _phase <= Phase.Walk ? 1000 : FindRadius * 1.5f) is not var (_, building)) return true;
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
                    int pick = asked >= 0 ? asked : rng.Next(10000);
                    _key = plan.Key;
                    _trip = TerminalBuilding.Aside(() => AirportTerminals.TripToGate(plan, flat, pick));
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
                if (_phase == Phase.Back) { GD.Print($"[bots] {body.Name} is back in the street from {_key}"); return true; }
                GD.Print($"[bots] {body.Name} is at gate {_trip!.Result!.Gate} of {_key} after {now - _since:F0} s");
                _linger = s_gate != null ? 3000 : 5 + rng.NextDouble() * 10;
                Go(Phase.Linger, now);
                return false;
            }
            case Phase.Linger:
                if (now - _since < _linger && s_gate == null) return false;
                if (_bridge == null && BridgeHere(building) is { } bridge && bridge.StaysOpen(BridgeStay)
                    && (s_gate == null || AirTraffic.Clock > bridge.Order!.Value.At + bridge.Seconds + 90))
                {
                    _bridge = bridge;
                    _route = new TerminalRoute(BridgeWay.Aboard(bridge.Plan, bridge.Pose));
                    GD.Print($"[bots] {body.Name} goes aboard by the jet bridge at stand {bridge.Plan.Stand}");
                    Go(Phase.Aboard, now);
                    return false;
                }
                if (now - _since < _linger) return false;
                _route = new TerminalRoute(_trip!.Result!.Out);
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
                _route = new TerminalRoute(_trip.Result.Out);
                Go(Phase.Back, now);
                return false;
            case Phase.Seat:
                // a look round, and out again while the bridge is there
                if (now - _since < 6) return false;
                if (!IsInstanceValid(_bridge) || !_bridge!.StaysOpen(20)) return GiveUp(bot, "it stays aboard: the bridge leaves");
                var ashore = BridgeWay.Aboard(_bridge.Plan, _bridge.Pose);
                ashore.Reverse();
                _route = new TerminalRoute(ashore);
                Go(Phase.Ashore, now);
                return false;
            default:
                return true;
        }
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

    private static bool IsInstanceValid(JetBridge? b) => GodotObject.IsInstanceValid(b);

    private double _linger;

    /// <summary>What it is doing, for logs.</summary>
    public string State => _route == null ? $"{_phase}{(_trip is { IsCompleted: false } ? ", finding the way" : "")}" : $"{_phase}, point {_route.Leg} of {_route.Points.Count}";

    private bool GiveUp(Bot bot, string why)
    {
        GD.Print($"[bots] {bot.Body.Name} gives up its visit to {_key}: {why}");
        return true;
    }

    private void Go(Phase phase, double now) => (_phase, _since) = (phase, now);
}
