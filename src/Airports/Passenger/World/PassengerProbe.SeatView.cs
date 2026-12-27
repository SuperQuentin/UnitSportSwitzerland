using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Traffic;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Vehicles;

namespace UnitSport.Airports.Passenger;

/// <summary>
/// <b>VIEW</b> (#3075, <c>VIEW=1 tools/passengerflightcheck.sh</c>), alone: the outside view of one seated in an airliner is where it is at
/// the stand, over the seat backs, in the climb and in the descent too, at the window and at the aisle. And the button to the destination
/// from the seat, the doors still open.
/// </summary>
public partial class PassengerProbe
{
    private async Task SeatViews()
    {
        if (!await Until(() => Me?.Origin != null && AirTraffic.Instance is { } air && air.Fields.Any(), 240)) { Expect(false, "an airport with traffic"); return; }
        Me!.DebugLaunch(Me.Origin!.ToWorld(Air.Fields[0].At) + Vector3.Up * 3, Vector3.Zero);
        if (Me.IsFirstPerson) { Expect(false, "the outside view"); return; }

        // down, first: whoever comes in comes at any time
        AirTraffic.Craft? comes = null;
        await Pace(Fast);
        bool any = await Until(() => (comes = Air.Fields.SelectMany(f => f.Craft.Values).FirstOrDefault(c => c.Dress.Type.Walkable && c.Track.Any && c.Body is { } b && IsInstanceValid(b)
            && c.Track.At(AirTraffic.Clock) is { Vz: < -1 } p && (p.Look & TrafficLook.Airborne) != 0 && p.H > 150)) != null, 7200);
        await Pace(1);
        Expect(any, "an aircraft with a cabin comes in");
        if (any) await Look(comes!.Body!, "down");

        if (!await Until(() => Leaving() != null, 10))
        {
            await Pace(Fast);
            await Until(() => Leaving() != null, 14400);
            await Pace(1);
        }
        if (Leaving() is not var (field, craft, flight)) { Expect(false, "an aircraft that leaves"); return; }
        Me.LeaveDeck();
        var pose = craft.Track.At(AirTraffic.Clock);
        Me.DebugLaunch(Me.Origin!.ToWorld(GlobalPos.FromEcef(field.Frame.ToEcef(pose.X + 30, 4, -pose.Y))), Vector3.Zero);
        if (!await Until(() => craft.Body is { } b && IsInstanceValid(b) && b.IsNodeReady(), 60)) { Expect(false, "its body"); return; }
        var plane = craft.Body!;
        await Look(plane, "stand");
        Expect(await Until(() => Desk.DestinationText == $"To {flight.Other.City} now", 3) && Desk.Record.Step == PassengerStep.None, $"the button in the seat, without a ticket, the doors open: '{Desk.DestinationText}'");
        await Pace(Fast);
        bool up = await Until(() => Desk.Record.Trip?.Airborne == true || !Me.Aboard, 7200) && Me.Aboard;
        Expect(up, "off the ground with me in it");
        await Pace(1);
        if (!up) return;
        await Seconds(6);
        await Look(plane, "climb");
        float still = _at["stand window"].Y;
        foreach (var (name, at) in _at) Expect(at.DistanceTo(_at["stand" + name[name.IndexOf(' ')..]]) < 0.15f, F($"{name}: the lens at {at.Snapped(0.01f)} in the cabin, at the stand {_at["stand" + name[name.IndexOf(' ')..]].Snapped(0.01f)}"));
        Expect(still > 0, "measured");

        // and off it from the seat of the next one, before it moves
        Me.LeaveDeck();
        Me.DebugLaunch(Me.Origin!.ToWorld(field.At) + Vector3.Up * 3, Vector3.Zero);
        await Until(() => Desk.Record.Step == PassengerStep.None && Me.Placed && Me.IsOnFloor(), 150);
        await Pace(Fast);
        await Until(() => Leaving() is { } n && n.Craft != craft, 14400);
        await Pace(1);
        if (Leaving() is not var (_, next, to)) { Expect(false, "another aircraft that leaves"); return; }
        pose = next.Track.At(AirTraffic.Clock);
        Me.DebugLaunch(Me.Origin!.ToWorld(GlobalPos.FromEcef(field.Frame.ToEcef(pose.X + 30, 4, -pose.Y))), Vector3.Zero);
        if (!await Until(() => next.Body is { } b && IsInstanceValid(b) && b.IsNodeReady(), 60)) { Expect(false, "its body"); return; }
        Expect(await Sit(next.Body!, SeatPlan.First + 60), "seated in it");
        if (!await Until(() => Desk.DestinationText != null, 3)) { Expect(false, "no button in the seat"); return; }
        GD.Print($"{Log} '{Desk.DestinationText}': '{Desk.DestinationQuestion}', the doors open {next.Body!.DoorsOpen}, record {Desk.Record.Step}");
        var ui = Desk.GetNode<PassengerTravelUi>("PassengerTravelUi");
        Expect(AirPassengers.TryAskDestination(Me) && ui.IsOpen, "it asks");
        await Picture("v_question");
        Expect(ui.Choose("Go there now") && await Until(() => !Me.Aboard, 20), "and one is off");
        await Down(to.Other.City);
        Expect(Desk.Record.Step == PassengerStep.None, "the journey is over");
    }

    private readonly Dictionary<string, Vector3> _at = [];

    private async Task<bool> Sit(VehicleBody plane, int seat)
    {
        if (FootPlayer.SeatStandSpot(plane, seat) is not { } spot) return false;
        if (Me!.Sitting) { Me.StandUpFromSeat(); await Seconds(0.5); spot = FootPlayer.SeatStandSpot(plane, seat)!.Value; }
        Me.StepAboardAt(spot);
        if (!await Until(() => Me.Aboard, 10)) return false;
        for (int i = 0; i < 5 && !Me.Sitting; i++) { await Until(() => Me.DeckHint != null, 2); Me.TryInteract(); await Until(() => Me.Sitting, 1); }
        return Me.Sitting;
    }

    /// <summary>From a window seat and an aisle seat, looking ahead: where the lens is in the cabin, and what it sees.</summary>
    private async Task Look(VehicleBody plane, string when)
    {
        int across = PassengerPlaces.FlightOf("v:" + plane.Name)?.Seats.Across ?? 6;
        foreach (var (name, k) in new[] { ("window", 0), ("aisle", across / 2 - 1) })
        {
            bool sits = await Sit(plane, SeatPlan.First + 10 * across + k);
            Expect(sits, $"{when}: in the {name} seat");
            if (!sits) continue;
            var ahead = -plane.GlobalBasis.Z;
            Me!.LookYaw = Mathf.Atan2(-ahead.X, -ahead.Z);
            await Seconds(3);
            var cabin = plane.Visual ?? (Node3D)plane;
            // (once everything has moved in a frame, as it is drawn)
            Vector3 lens = default;
            double tilt = 0;
            ProcessPriority = 1000;
            _drawn = () => { lens = cabin.GlobalTransform.AffineInverse() * GetViewport().GetCamera3D().GlobalPosition; tilt = Mathf.RadToDeg(cabin.GlobalBasis.Y.AngleTo(Vector3.Up)); };
            await Seconds(0.2);
            _drawn = null;
            _at[$"{when} {name}"] = lens;
            GD.Print(F($"{Log} {when}, {name}: lens at {lens.Snapped(0.01f)} in the cabin, arm {Me.DebugArm.Blend:0.00}, the cabin tilted {tilt:0.0} degrees, {plane.Velocity.Y:0.0} m/s up"));
            Expect(Me.DebugArm.Blend > 0.8f, F($"{when}, {name}: nothing before the lens (arm {Me.DebugArm.Blend:0.00})"));
            await Picture($"v_{when}_{name}");
        }
    }
}
