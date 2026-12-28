using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Godot;
using UnitSport.Interiors;
using UnitSport.Player;

namespace UnitSport.Airports.Terminal;

/// <summary>A player or a bot on a terminal's seats (#3255): the same on a server, which stands the terminal round its bots.</summary>
public partial class AirportTerminals
{
    private static readonly ConditionalWeakTable<TerminalPlan, Task<TerminalSeats>> SeatJobs = new();

    /// <summary>The seats of a plan, worked out on a worker when first asked for; null until then.</summary>
    public static TerminalSeats? SeatsOf(TerminalPlan plan)
    {
        var job = SeatJobs.GetValue(plan, static p => TerminalBuilding.Aside(() => new TerminalSeats(p, WalkOf(p))));
        return job.IsCompletedSuccessfully ? job.Result : null;
    }

    /// <summary>The free seat of a terminal nearest to who stands there, within some metres.</summary>
    public static (TerminalBuilding Building, TerminalSeat Seat)? FreeSeat(FootPlayer me, float within)
    {
        if (For(me.Origin) is not { } here || here.At(me.GlobalPosition) is not var (_, building)) return null;
        var plan = building.Shape.Plan;
        var at = building.ToLocal(me.GlobalPosition);
        int level = LevelAt(plan, at.Y);
        if (Math.Abs(at.Y - plan.Levels[level].Y) > 0.6f || SeatsOf(plan) is not { } seats) return null;
        return seats.Nearest(level, new Vector2(at.X, at.Z), within, s => !Taken(building, s, me)) is { } seat ? (building, seat) : null;
    }

    /// <summary>The seat a player at it would sit down on, in reach of a chair's (<see cref="ChairSeats"/>).</summary>
    public static FootPlayer.SitSpot? SeatFor(FootPlayer me)
    {
        if (FreeSeat(me, ChairSeats.Reach) is not var (building, s)) return null;
        var facing = building.GlobalBasis * new Vector3(MathF.Sin(s.Yaw), 0, MathF.Cos(s.Yaw));
        return new FootPlayer.SitSpot(Hip(building, s), TerminalSeats.Height, Mathf.Atan2(-facing.X, -facing.Z), me.GlobalPosition + Vector3.Up * 0.05f);
    }

    /// <summary>Where a hip is on a seat, world.</summary>
    public static Vector3 Hip(TerminalBuilding building, TerminalSeat s) =>
        building.ToGlobal(new Vector3(s.Hip.X, building.Shape.Plan.Levels[s.Level].Y + TerminalSeats.Height, s.Hip.Y));

    /// <summary>Somebody sits there: another player or a bot, or one of the crowd as this copy shows it (a server has none).</summary>
    private static bool Taken(TerminalBuilding building, TerminalSeat s, FootPlayer me)
    {
        var floor = Hip(building, s) - Vector3.Up * TerminalSeats.Height;
        foreach (var body in InteriorNode.BeamBodies)
            if (body != me && body is FootPlayer { PoseKind: FootPlayer.PoseSit } p && IsInstanceValid(p) && p.IsInsideTree() && p.Origin == me.Origin && p.GlobalPosition.DistanceTo(floor) < 0.35f) return true;
        return People.AirportPeople.Instance?.Standing.GetValueOrDefault(building.Shape.Plan.Key) is { } crowd && IsInstanceValid(crowd) && crowd.Seated(building.ToLocal(floor));
    }
}
