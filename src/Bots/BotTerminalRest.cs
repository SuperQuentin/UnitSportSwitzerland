using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Player;

namespace UnitSport.Bots;

/// <summary>
/// A bot's wait on a terminal's seat (#3255): to a free one near by the plan's way, down by the method a player's E calls (<see cref="FootPlayer.TrySit"/>),
/// up when it is time and back to where it stood, so what follows starts from there.
/// </summary>
public sealed class BotTerminalRest
{
    private const float Near = 20, Longest = 35;

    private enum Phase { Look, There, Sits, Back, Over }

    private Phase _phase;
    private double _since = double.NaN;
    private Task<List<Vector3>>? _way;
    private TerminalRoute? _route;

    /// <summary>One thought; true once it is over and the bot stands where it began.</summary>
    /// <param name="up">Time to get up.</param>
    public bool Think(Bot bot, TerminalBuilding building, double now, bool up)
    {
        var body = bot.Body;
        if (double.IsNaN(_since)) _since = now;
        switch (_phase)
        {
            case Phase.Look:
                if (_way == null)
                {
                    if (AirportTerminals.FreeSeat(body, Near) is var (_, seat))
                    {
                        var plan = building.Shape.Plan;
                        var at = building.ToLocal(body.GlobalPosition);
                        int level = AirportTerminals.LevelAt(plan, at.Y);
                        _way = TerminalBuilding.Aside(() => AirportTerminals.Way(plan, level, new Vector2(at.X, at.Z), seat.Level, seat.Stand).Select(p => AirportTerminals.At3(plan, p.Level, p.At)).ToList());
                        return false;
                    }
                    // (the plan's seats are worked out when first asked for)
                    return up || now - _since > 5;
                }
                if (!_way.IsCompleted) return false;
                if (_way.IsFaulted || _way.Result.Count < 2) return true;
                _route = new TerminalRoute(_way.Result);
                if (_route.Length > Longest) return true;
                _phase = Phase.There;
                return false;
            case Phase.There:
                if (!Walked(bot, building, now)) return _route!.Stuck;
                if (!up && body.TrySit())
                {
                    GD.Print($"[bots] {body.Name} sits on a seat of {building.Shape.Plan.Key}");
                    _phase = Phase.Sits;
                    return false;
                }
                Return();
                return false;
            case Phase.Sits:
                if (body.Sitting && !up) return false;
                body.StandUpFromSeat();
                GD.Print($"[bots] {body.Name} gets up from its seat");
                Return();
                return false;
            case Phase.Back:
                if (!Walked(bot, building, now) && !_route!.Stuck) return false;
                _phase = Phase.Over;
                return true;
            default:
                return true;
        }
    }

    private void Return()
    {
        _route = new TerminalRoute([.. Enumerable.Reverse(_way!.Result)]);
        _phase = Phase.Back;
    }

    private bool Walked(Bot bot, TerminalBuilding building, double now)
    {
        if (!building.Ready(building.ToLocal(bot.Body.GlobalPosition), 12)) return false;
        bot.Intent.Wish = _route!.Wish(building, bot.Body.GlobalPosition, now, step: 0.5f);
        return _route.Done;
    }
}
