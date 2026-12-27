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
        await UpAndDown(plane);
        // (nobody walks into one that comes in to land: its cabin is made at the stand. The way down is this flight's own)
        await Pace(Fast);
        bool down = await Until(() => !Me.Aboard || Air.EnRouteOf(plane.Name) is { } e && e.At(AirTraffic.Clock).Climb < -3, 10800) && Me.Aboard;
        Expect(down, "and down again, still in it");
        await Pace(1);
        if (down) { await Seconds(4); await Look(plane, "down"); }
        foreach (var (name, at) in _at)
        {
            var stand = _at["stand" + name[name.IndexOf(' ')..]];
            Expect(at.DistanceTo(stand) < 0.15f, F($"{name}: the lens at {at.Snapped(0.01f)} in the cabin, at the stand {stand.Snapped(0.01f)}"));
        }
        AirPassengers.TryAskDestination(Me);
        await Seconds(0.3);
        Desk.GetNode<PassengerTravelUi>("PassengerTravelUi").Choose("Go there now");
        Expect(await Until(() => !Me.Aboard, 20), "off it by the button");
        await Down(flight.Other.City);

        // and off it from the seat of the next one, before it moves
        Me.DebugLaunch(Me.Origin!.ToWorld(field.At) + Vector3.Up * 3, Vector3.Zero);
        await Until(() => Desk.Record.Step == PassengerStep.None && Me.Placed && Me.IsOnFloor(), 150);
        await Pace(Fast);
        await Until(() => Leaving() is { } n && n.Craft != craft, 14400);
        await Pace(1);
        if (Leaving() is not var (_, next, to)) { Expect(false, "another aircraft that leaves"); return; }
        pose = next.Track.At(AirTraffic.Clock);
        Me.DebugLaunch(Me.Origin!.ToWorld(GlobalPos.FromEcef(field.Frame.ToEcef(pose.X + 30, 4, -pose.Y))), Vector3.Zero);
        if (!await Until(() => next.Body is { } b && IsInstanceValid(b) && b.IsNodeReady(), 60)) { Expect(false, "its body"); return; }
        Expect(await Sit(next.Body!, FreeRow(next.Body!, 0)), "seated in it");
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
        // (E gives one without a pass any seat of the row: this one is asked for by its number)
        int got = -1;
        for (int i = 0; i < 5 && !Me.Sitting; i++)
        {
            if (UnitSport.World.TransitService.Instance?.IsTransit(Me.DeckOn) == true)
                UnitSport.World.TransitService.Instance.AskSeat(Me.DeckOn, seat, granted => { got = granted; if (granted > 0) Me.TrySitAboard(plane, granted); }, Me);
            await Until(() => Me.Sitting, 2);
        }
        if (Me.Sitting && got != seat) GD.Print($"{Log} asked for seat {seat}, given {got}");
        return Me.Sitting && got == seat;
    }

    /// <summary>Standing up and sitting down in the climb, far from the cabin's middle: the view goes from the one height over the body to the other, never past.</summary>
    private async Task UpAndDown(VehicleBody plane)
    {
        if (PassengerPlaces.CabinOf("v:" + plane.Name) is not var (crowd, seats)) { Expect(false, "its seats"); return; }
        var cabin = plane.Visual ?? (Node3D)plane;
        // the free row furthest from the origin the heights are counted from
        int far = Enumerable.Range(0, seats.Rows).Select(r => SeatPlan.First + r * seats.Across).Where(s => !crowd.Has(s))
            .MaxBy(s => FootPlayer.SeatStandSpot(plane, s) is { } at ? Math.Abs((cabin.GlobalTransform.AffineInverse() * at).Z) : 0);
        if (!await Sit(plane, far)) { Expect(false, "climb: in a row far from the middle"); return; }
        await Seconds(2);
        async Task<(float Least, float Most, float End)> Watch(Func<Task> what)
        {
            float least = float.MaxValue, most = float.MinValue;
            _drawn = () => { least = Math.Min(least, Me!.DebugPivotOver); most = Math.Max(most, Me.DebugPivotOver); };
            await what();
            await Seconds(2);
            _drawn = null;
            return (least, most, Me!.DebugPivotOver);
        }
        ProcessPriority = 1000;
        float seated = Me!.DebugPivotOver, along = Math.Abs((cabin.GlobalTransform.AffineInverse() * Me.GlobalPosition).Z);
        double tilt = cabin.GlobalBasis.Y.AngleTo(Vector3.Up);
        var up = await Watch(() => { Me.StandUpFromSeat(); return Task.CompletedTask; });
        Expect(!Me.Sitting, "climb: up from the seat");
        var down = await Watch(() => Sit(plane, far));
        Expect(Me.Sitting, "climb: and down again");
        foreach (var (name, w, from) in new[] { ("standing up", up, seated), ("sitting down", down, up.End) })
            Expect(w.Least > Math.Min(from, w.End) - 0.1f && w.Most < Math.Max(from, w.End) + 0.1f,
                F($"climb, {name} {along:0.0} m from the origin ({along * Math.Sin(tilt):0.0} m of height between the two ups): the view from {from:0.00} to {w.End:0.00} m over the body, {w.Least:0.00} to {w.Most:0.00} in between"));
    }

    /// <summary>The first seat of a row in the middle whose window and aisle seat (so far along it) are nobody's.</summary>
    private static int FreeRow(VehicleBody plane, int aisle)
    {
        if (PassengerPlaces.CabinOf("v:" + plane.Name) is not var (crowd, seats)) return SeatPlan.First + 60;
        for (int k = 0; k < seats.Rows; k++)
            if (SeatPlan.First + (10 + k) % seats.Rows * seats.Across is var s && !crowd.Has(s) && !crowd.Has(s + aisle)) return s;
        return SeatPlan.First + 60;
    }

    /// <summary>The row looked from: the same one all the way.</summary>
    private int _row;

    /// <summary>From a window seat and an aisle seat, looking ahead: where the lens is in the cabin, and what it sees.</summary>
    private async Task Look(VehicleBody plane, string when)
    {
        int across = PassengerPlaces.CabinOf("v:" + plane.Name)?.Seats.Across ?? 6;
        if (_row == 0) _row = FreeRow(plane, across / 2 - 1);
        foreach (var (name, k) in new[] { ("window", 0), ("aisle", across / 2 - 1) })
        {
            bool sits = await Sit(plane, _row + k);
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
