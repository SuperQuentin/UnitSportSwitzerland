using Godot;
using UnitSport.Adventure.Navigation;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Info;
using UnitSport.Airports.Passenger;
using UnitSport.Airports.Terminal;
using UnitSport.Airports.Traffic;
using UnitSport.Core;
using UnitSport.Items;

namespace UnitSport.Airports.Journey;

/// <summary>The journey in the air and off the aircraft: the take-off, the button, the border, the belt, the street.</summary>
public partial class AirportJourneyProbe
{
    /// <summary>At a gate of the destination, which is an airport of this world.</summary>
    private bool _there;

    private async Task<string?> TakeOff(JourneyPart part)
    {
        if (Me is not { Aboard: true, Sitting: true }) return "not in a seat";
        var from = AirportFlights.Now;
        if (!await WaitFor(() => Desk.Record.Step == PassengerStep.Flying || !Me.Aboard) || !Me.Aboard) return "the doors never shut";
        part.Notes.Add(F($"waited {(AirportFlights.Now - from).TotalMinutes:0} min in the seat for the doors to shut"));
        if (!await Until(() => Moving() > 0.5 || !Me.Aboard, 1800) || !Me.Aboard) return "it is never pushed back";
        await Timed(part, () => Seconds(20));
        await Picture("j13_pushback");
        from = AirportFlights.Now;
        if (!await WaitFor(() => Desk.Record.Trip?.Airborne == true || !Me.Aboard) || !Me.Aboard) return "it does not take off with me in it";
        part.Notes.Add(F($"{(AirportFlights.Now - from).TotalMinutes:0} min to the runway and off it; the time and the frames here are of 20 s of taxiing and 10 s of the climb"));
        await Timed(part, () => Seconds(10));
        await Picture("j14_airborne");
        return Me.Sitting ? null : "thrown out of the seat";
    }

    /// <summary>To the destination: a gate where it is an airport here, else the ground near it, or home again where this world has no ground there.</summary>
    private async Task<string?> TheButton(JourneyPart part)
    {
        if (!await Until(() => Desk.DestinationText != null, 5) || Desk.Record.Trip is not { } trip) return "there is no button";
        string city = Desk.Record.City;
        GD.Print($"{Log} '{Desk.DestinationText}': '{Desk.DestinationQuestion}'");
        var ui = Desk.GetNode<PassengerTravelUi>("PassengerTravelUi");
        if (!AirPassengers.TryAskDestination(Me!) || !ui.IsOpen) return "it asks nothing";
        await Seconds(0.4);
        await Picture("j15_question");
        if (!ui.Choose("Go there now")) return "the answer is not taken";
        if (!await Until(() => !Me!.Aboard, 20)) return "still in the aircraft";
        if (trip.Airport.Length > 0)
        {
            if (!await Until(() => Desk.At.Airport == trip.Airport && Desk.At.Plan != null && Me!.IsOnFloor(), 150)) return $"not in a terminal of {trip.Airport} ({Desk.At.Airport} {Desk.At.Place})";
            if (AirportTerminals.Known.FirstOrDefault(p => p.Key == Desk.At.Plan!.Key) is not { } place || AirportTerminals.Instance?.Standing.GetValueOrDefault(place.Key) is not { } building) return "a terminal nobody knows";
            (_place, _building, _there) = (place, building, true);
            await Until(() => TravelCurtain.Instance is not { Running: true }, 30);
            await Picture("j16_there");
            return null;
        }
        double Home() => AirTraffic.Instance!.Fields.Select(f => Me!.Global.HorizontalDistanceTo(f.At)).DefaultIfEmpty(1e9).Min();
        double Off() => OnwardFlight.Metres(Me!.Global.Geodetic.LatDeg, Me.Global.Geodetic.LonDeg, trip.Lat, trip.Lon);
        bool OnGround() => Me is { Placed: true } me && me.IsOnFloor() && TravelCurtain.Instance is not { Running: true }
            && me.Terrain?.TryGetSurface(me.GlobalPosition, out float g) == true && Mathf.Abs(me.GlobalPosition.Y - g) < 5;
        // (a region that has no ground there either: they were there, and are brought back)
        bool was = CmdArgs.Has("--world");
        if (!await Until(() => { was |= Off() < 6000; return OnGround() && (Off() < 6000 || was && Home() < 3000); }, 240)) return F($"not on the ground near {city}: {Off() / 1000:0} km from it, {Home() / 1000:0} km from an airport, on a floor {Me!.IsOnFloor()}");
        part.Notes.Add(Off() >= 6000 ? $"this world has no ground near {city}: back at the airport, as it should be" : $"on the ground near {city}, which is no airport of this world");
        await Picture("j16_there");
        return await Until(() => !Pack.Bag.IsEmpty && Count(ItemId.Camera) == 1 && Desk.Record.Held.Count == 0, 60) ? null : $"the bag is not given back ({Desk.Record.Held.Count} held)";
    }

    // ---- off the aircraft -------------------------------------------------------------------------------------------------------

    /// <summary>The way out alone, at an airport whose flights go to where there is none: checked in, and landed as soon as one is past security (<c>--passengerlands</c>).</summary>
    private async Task OnlyBack()
    {
        Packed();
        _desk = NearestDesk();
        await AtTheDesk();
        await ByRequest();
        Expect(Desk.Record.BagDropped, "a ticket, a pass, the bag dropped");
        if (_flight == null || ReaderOf(_flight) is not { } reader || Plan.Gates.Find(g => g.Ref == reader.Ref && g.Door >= 0) is not { } gate) { Expect(false, "a gate to come out of"); return; }
        var door = Plan.Doors[gate.Door];
        await Put(door.Level, door.At - door.Out * 1.5f);
        bool landed = await Until(() => Desk.Record.Step == PassengerStep.Arrived, 15);
        Expect(landed, $"landed, in the door of gate {gate.Ref}");
        if (landed) await WayOut();
    }

    private async Task WayOut()
    {
        await Until(() => Ways != null, 60);
        if (Ways == null) { Expect(false, "the signs of this terminal"); return; }
        await Part("signs to the bag", ToTheReclaim, AtTheBelt);
        await Part("the bag off its belt", TakeTheBag, null);
        await Part("signs to the exit", ToTheStreet, null);
    }

    private TerminalAnchor? Belt()
    {
        var belts = Plan.Anchors.Where(a => a.Kind == AnchorKind.Belt).ToList();
        return belts.Find(b => Desk.NextText.Contains($"belt {b.Ref}", StringComparison.Ordinal)) ?? belts.FirstOrDefault();
    }

    private static Vector2 Beside(TerminalAnchor belt) => belt.Frame.Out(new Vector2(belt.W / 2 + 1, 0));

    private Task AtTheBelt() => Belt() is { } belt ? Put(belt.Level, Beside(belt)) : Task.CompletedTask;

    private async Task<string?> ToTheReclaim(JourneyPart part)
    {
        if (Ways!.Targets.Find(t => t.Kind == WayKind.Reclaim && t.Land == Ways.LandAt(Spot.Level, Spot.At)) is not { } to) return "no sign names the baggage reclaim";
        var trip = Read(to);
        if (!trip.Found) return trip.Why;
        Promise(part, trip);
        if (await Follow(part, trip.Way, "j17_to_the_bag", trip.Signs) is { } why) return why;
        return await Until(() => Desk.Stop is ArrivalStop.BagWaits or ArrivalStop.BagIsHere, 5) ? null : $"at the end of the signs one is told '{Desk.NextText}'";
    }

    private async Task<string?> TakeTheBag(JourneyPart part)
    {
        if (Belt() is not { } belt) return "no belt";
        if (await Follow(part, await WayTo(belt.Level, Beside(belt)), null) is { } why) return why;
        double from = GameClock.Now;
        if (!await Until(() => Desk.Stop == ArrivalStop.BagIsHere, 120)) return $"the bag does not come: '{Desk.NextText}'";
        part.Notes.Add(F($"waited {GameClock.Now - from:0} s for the bag"));
        // (the belt that is named, should it be another)
        if (Belt() is { } its && its != belt && await Follow(part, await WayTo(its.Level, Beside(its)), null) is { } stuck) return stuck;
        await Picture("j18_belt");
        if (!await Until(() => AirPassengers.InteractionFor(Me!)?.Text.Contains("Take your bag", StringComparison.Ordinal) == true, 10)) return "E does not offer the bag";
        Me!.TryInteract();
        return await Until(() => !Pack.Bag.IsEmpty && Count(ItemId.Camera) == 1 && Desk.Record.Held.Count == 0, 15) ? null : "the bag is not on the back";
    }

    private async Task<string?> ToTheStreet(JourneyPart part)
    {
        if (Ways!.Targets.Find(t => t.Kind == WayKind.Exit && t.Land == Ways.LandAt(Spot.Level, Spot.At)) is not { } to) return "no sign names the exit";
        var trip = Read(to);
        if (!trip.Found) return trip.Why;
        Promise(part, trip);
        if (await Follow(part, trip.Way, "j19_to_the_exit", trip.Signs) is { } why) return why;
        var (level, at) = Spot;
        var door = Plan.Doors.Where(d => d.Kind == DoorKind.Entrance && d.To < 0 && d.Level == level).MinBy(d => d.At.DistanceTo(at));
        if (door == null || door.At.DistanceTo(at) > 4) return $"the signs end at {at}, at no street door";
        if (await OnFoot(part, [() => _building.ToGlobal(AirportTerminals.At3(Plan, door.Level, door.At + door.Out * 3))], null) is { } stuck) return stuck;
        await Picture("j20_street");
        return await Until(() => Desk.Record.Step == PassengerStep.None, 10) ? null : $"out in the street the journey is not over ({Desk.Record.Step}, {Desk.At.Place})";
    }
}
