using System;
using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Passenger;
using UnitSport.Airports.Ramp;
using UnitSport.Airports.Terminal;
using UnitSport.Airports.Traffic;
using UnitSport.Avatar;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Vehicles;

namespace UnitSport.Bots;

/// <summary>
/// A bot with its pass read at a gate without a bridge (#3010): it waits for its flight's bus, goes out by the gate's door, stands in the bus,
/// gets out at the aircraft and goes up the stairs. All of it on its own feet, as a player's would be: the buses are the server's own here
/// (<see cref="AirRamp"/> plans them once a bot asks), at the places every client has them.
/// </summary>
public sealed class BotBusTrip(TerminalBuilding building, string airport, Flight flight, int door, float aside)
{
    public enum Result { Going, InCabin, Missed, Lost }

    private enum Step { Wait, Out, Reach, In, Ride, Off, Stairs, Up, Aisle }

    private Step _step;
    private double _since = double.NaN;
    private BusTrip? _trip;
    private float _at;
    /// <summary>Whether the bus stands before the gate's door; null: not looked yet.</summary>
    private bool? _near;

    /// <summary>What it is doing, for logs.</summary>
    public string State => $"bus: {_step}";

    /// <summary>The gate a stand's passengers go out by to their bus; its place in the plan, −1 where none is.</summary>
    public static int GateFor(AirportSite site, TerminalPlace place, TerminalPlan plan, string? stand)
    {
        if (stand == null || !TerminalPlace.BusGates(site).TryGetValue(stand, out var its) || its.Terminal != place.Terminal.Id) return -1;
        return plan.Gates.FindIndex(g => !g.Contact && g.Door >= 0 && plan.Doors[g.Door].Ref == its.Gate);
    }

    public Result Think(Bot bot, double now, PhysicsDirectSpaceState3D space)
    {
        var body = bot.Body;
        if (double.IsNaN(_since)) _since = now;
        if (AirRamp.Instance is not { } ramp) return Result.Missed;
        double clock = AirTraffic.Clock;
        Vector3 To(Vector3 world) => (world - body.GlobalPosition) with { Y = 0 };
        // straight on: a bus and stairs are walked into, not round
        bool Straight(Vector3 world, float near)
        {
            var to = To(world);
            if (to.Length() < near) return true;
            bot.Intent.Wish = to.Normalized();
            return false;
        }

        if (_step <= Step.In && ramp.BusesOf(airport, flight.Id) is { } buses)
        {
            var (word, trip) = buses.Now(clock);
            if (_step == Step.Wait)
            {
                if (word is BusWord.None or BusWord.Gone) return Result.Missed;
                // (one about to shut its doors is left to go)
                if (word == BusWord.Stands && trip!.In.To - clock > 12 && ramp.Find(airport, trip) is { } there && there.Host.DeckReady)
                {
                    (_trip, _near) = (trip, null);
                    _at = RampModels.BusDoorsAt[Math.Abs(body.Name.ToString().GetHashCode() % RampModels.BusDoorsAt.Length)];
                    Go(Step.Out, now);
                }
                return Result.Going;
            }
        }
        if (_step == Step.Wait) return now - _since > 3600 ? Result.Missed : Result.Going;

        var host = ramp.Find(airport, _trip!)?.Host;
        bool inside = host != null && body.DeckOn == host.DeckKey;
        switch (_step)
        {
            case Step.Out:
            {
                if (!GodotObject.IsInstanceValid(building)) return Result.Lost;
                var d = building.Shape.Plan.Doors[door];
                if (Straight(building.ToGlobal(AirportTerminals.At3(building.Shape.Plan, d.Level, d.At + d.Out * 1.6f)), 0.5f)) Go(Step.Reach, now);
                break;
            }
            case Step.Reach:
                if (host == null) return Result.Lost;
                var beside = Beside(host, _trip!.First, 1f);
                // before the door there is little more room than a body needs: who looks for a way round there goes round the whole bus, and shoves others along
                if (!_near.HasValue) _near = To(beside).Length() < BusWords.Outside / 2;
                if (_near == true && now - _since < 15 ? Straight(beside, 0.5f) : BotSkills.MoveTo(bot, beside, run: false, 0.5f, space, now)) Go(Step.In, now);
                break;
            case Step.In:
                if (host == null) return Result.Lost;
                if (inside && Straight(host.ToGlobal(new Vector3(aside, 0, -_at)), 0.35f)) { GD.Print($"[bots] {body.Name} is in the bus of {flight.Number} (deck '{body.DeckOn}')"); Go(Step.Ride, now); }
                else if (!inside && Shut(host, _trip!.First)) { Go(Step.Wait, now); return clock < _trip.In.To ? Result.Going : Result.Missed; }
                else if (!inside) Straight(host.ToGlobal(new Vector3(aside, 0, -_at)), 0.1f);
                break;
            case Step.Ride:
                if (!inside) return Result.Lost;
                _since = now;
                if (host!.Clock > _trip!.Out.From + BusTrip.Leaf && !Shut(host, _trip.Second)) Go(Step.Off, now);
                return Result.Going;
            case Step.Off:
                // (the doors' line first, and then out)
                if (host == null) return Result.Lost;
                if (!inside) { GD.Print($"[bots] {body.Name} gets off the bus at stand {flight.Stand}"); Go(Step.Stairs, now); break; }
                if (Straight(host.ToGlobal(new Vector3(MathF.Abs(host.ToLocal(body.GlobalPosition).Z + _at) < 0.3f ? _trip!.Second * 4 : 0, 0, -_at)), 0.1f)) Go(Step.Stairs, now);
                break;
            case Step.Stairs:
                if (ramp.StairsAt(airport, flight.Stand ?? "") is not { } stairs) break;
                if (BotSkills.MoveTo(bot, stairs.ToGlobal(new Vector3(0, 0, -AirstairsLayout.FootZ + 1.2f)), run: false, 0.4f, space, now)) Go(Step.Up, now);
                break;
            case Step.Up:
                if (PassengerPlaces.AboardAircraft(body.DeckOn)) { Go(Step.Aisle, now); break; }
                if (ramp.StairsAt(airport, flight.Stand ?? "") is not { } up) return Result.Lost;
                // by the steps' middle line, and over the sill
                var on = up.ToLocal(body.GlobalPosition);
                Straight(up.ToGlobal(new Vector3(0, 0, Math.Max(-AirstairsLayout.LipZ - 1.2f, on.Z - 1.2f))), 0.1f);
                break;
            case Step.Aisle:
                if (VehicleManager.Instance?.GetNodeOrNull<VehicleBody>(body.DeckOn.Length > 2 ? body.DeckOn[2..] : "-")?.Visual is not { } cabin) return Result.Lost;
                if (Straight(cabin.ToGlobal(new Vector3(0, 0, cabin.ToLocal(body.GlobalPosition).Z)), 0.25f))
                {
                    GD.Print($"[bots] {body.Name} is in the cabin of {flight.Number} by the stairs at stand {flight.Stand}");
                    return Result.InCabin;
                }
                break;
        }
        return now - _since > 240 ? Result.Lost : Result.Going;
    }

    /// <summary>Beside the door it uses, so far out of the bus.</summary>
    private Vector3 Beside(ApronBusHost host, int side, float off) => host.ToGlobal(new Vector3(side * (RampModels.BusHalf + off), 0, -_at));

    private static bool Shut(ApronBusHost host, int side) => (host.DeckDoors & (side > 0 ? 1 : 2)) == 0;

    private void Go(Step step, double now) => (_step, _since) = (step, now);
}
