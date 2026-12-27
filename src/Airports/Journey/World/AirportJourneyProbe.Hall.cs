using Godot;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Info;
using UnitSport.Airports.Passenger;
using UnitSport.Airports.Terminal;
using UnitSport.Airports.Traffic;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Vehicles;
using UnitSport.World;

namespace UnitSport.Airports.Journey;

/// <summary>The terminal's side of the journey: the desk, security, the gate, the bridge, the seat.</summary>
public partial class AirportJourneyProbe
{
    private static readonly double Hurry = CmdArgs.Double("--checkspeed") ?? 8;

    private Flight? _flight;
    private TerminalAnchor? _desk, _reader;
    private string? _gate;
    /// <summary>The way from the desk to the gate by its signs, and at which of its points one is past security, and past the border.</summary>
    private HallReader.Trip _trip = new([], [], null, false, false, "not looked for");
    private int _airside, _abroad;

    private (int Level, Vector2 At) Spot => _building.ToLocal(Me!.GlobalPosition) is var q ? (AirportTerminals.LevelAt(Plan, q.Y), new Vector2(q.X, q.Z)) : default;

    private static Vector2 Before(TerminalAnchor a, float off) => a.Frame.Out(new Vector2(0, a.D / 2 + off));

    /// <summary>Along a way of the plan on foot; null when there. The picture is of the first sign of these that is walked up to, else half way.</summary>
    private async Task<string?> Follow(JourneyPart part, IReadOnlyList<(int Level, Vector2 At)> way, string? picture, IReadOnlyList<int>? signs = null)
    {
        if (way.Count == 0) return "no way on foot";
        var route = new TerminalRoute(way.Select(p => AirportTerminals.At3(Plan, p.Level, p.At)).ToList());
        var was = Me!.GlobalPosition;
        double gone = 0;
        Me.WalkControls = () =>
        {
            gone += Math.Min(2, Me.GlobalPosition.DistanceTo(was));
            was = Me.GlobalPosition;
            LookAhead();
            return (_building.Ready(_building.ToLocal(Me.GlobalPosition), 12) ? route.Wish(_building, Me.GlobalPosition, GameClock.Now) : Vector3.Zero, false);
        };
        await Timed(part, async () =>
        {
            await Until(() => route.Done || route.Stuck || (signs is { Count: > 0 } ? signs.Any(ToRead) : route.Leg > way.Count / 2), 900);
            if (picture != null && !route.Stuck) await Look(part, picture);
            await Until(() => route.Done || route.Stuck, 900);
        });
        Me.WalkControls = null;
        part.Metres += gone;
        var (level, at) = Spot;
        return route.Done ? null : F($"stuck at {at} on level {level} after {gone:0} m, before point {route.Leg} of {way.Count}, against {Against()}");
    }

    /// <summary>Whether a sign is before somebody who looks where they walk, near enough to be read in a picture.</summary>
    private bool ToRead(int sign)
    {
        var (level, at) = Spot;
        var s = Ways!.Signs[sign];
        if (s.Level != level || at.DistanceTo(s.At) is < 3 or > 7) return false;
        var look = _building.ToLocal(Me!.GlobalPosition + new Vector3(-MathF.Sin(Me.LookYaw), 0, -MathF.Cos(Me.LookYaw))) is var q ? new Vector2(q.X, q.Z) - at : default;
        return look.Dot((s.At - at).Normalized()) > 0.9f && s.Faces.Dot((at - s.At).Normalized()) > 0.6f;
    }

    private Task<List<(int Level, Vector2 At)>> WayTo(int level, Vector2 at)
    {
        var from = Spot;
        return Task.Run(() => AirportTerminals.Way(Plan, from.Level, from.At, level, at));
    }

    private HallReader.Trip Read(WayTarget to)
    {
        var (level, at) = Spot;
        var trip = HallReader.Find(Ways!, level, at, to.Id);
        GD.Print(F($"{Log} from {at} on level {level} to {to.Kind} {to.Ref}: signs {string.Join(" ", trip.Signs)}, {HallReader.Metres(Plan, trip.Way):0} m, the first says {trip.Minutes} min {trip.Why}"));
        return trip;
    }

    private static void Promise(JourneyPart part, HallReader.Trip trip)
    {
        (part.Promised, part.ToFurthest) = (trip.Minutes, trip.ToFurthest);
        if (trip.LookedRound) part.Notes.Add("no sign in sight that says where to: found by looking round");
    }

    // ---- the desk ---------------------------------------------------------------------------------------------------------------

    /// <summary>Of a country's part, where the terminal has two.</summary>
    private string? LandOf(TerminalAnchor a) => Ways!.LandAt(a.Level, Before(a, 0.6f));

    private TerminalAnchor NearestDesk(bool same = false)
    {
        const CounterService does = CounterService.Tickets | CounterService.Bags;
        var (level, at) = Spot;
        return Plan.Anchors.Where(a => (PassengerRules.ServiceOf(Plan, a) & does) == does && PassengerRules.PlaceIn(Plan, a.Level, Before(a, 0.6f)) == PassengerPlace.Landside
                && (!same || LandOf(a) == LandOf(_desk!)))
            .MinBy(a => (a.Level == level ? 0 : 1000) + Before(a, 0.6f).DistanceTo(at))!;
    }

    private async Task<string?> ToTheDesk(JourneyPart part)
    {
        _desk = NearestDesk();
        if (Ways!.Targets.Find(t => t.Kind == WayKind.CheckIn && t.Land == LandOf(_desk)) is not { } to) return "no sign names the check-in";
        var trip = Read(to);
        if (!trip.Found) return trip.Why;
        Promise(part, trip);
        if (await Follow(part, trip.Way, "j6_to_the_desks", trip.Signs) is { } why) return why;
        _desk = NearestDesk(same: true);
        return await Follow(part, await WayTo(_desk.Level, Before(_desk, 0.6f)), null);
    }

    private Task AtTheDesk() => Put(_desk!.Level, Before(_desk, 0.6f));

    private JetBridge? BridgeOf(Flight f) => _building.Bridges.All.FirstOrDefault(b => b.Plan.Stand == f.Stand);

    /// <summary>The first flight one can have that is walked to by a bridge, else the first at a gate of this terminal.</summary>
    private Flight? Pick()
    {
        var can = PassengerRules.Offers(AirportFlights.Book(Site.Code)!, AirportFlights.Now, PassengerSheet.Lines, f => PassengerPlaces.SeatsOf(Site.Code, f))
            .Where(o => o.Refused == PassengerAnswer.Ok && ReaderOf(o.Flight) is { } r && Plan.Zones[r.Zone].Land == LandOf(_desk!)).Select(o => o.Flight).ToList();
        return can.Find(f => BridgeOf(f) != null) ?? can.FirstOrDefault();
    }

    private TerminalAnchor? ReaderOf(Flight f)
    {
        string? gate = PassengerPlaces.GateOf(Site.Code, f, out bool walk);
        return walk ? Plan.Anchors.Find(a => PassengerRules.ServiceOf(Plan, a) == CounterService.Gate && a.Ref == gate) : null;
    }

    private async Task<string?> AtTheCounter(JourneyPart part)
    {
        var ui = Desk.GetNode<PassengerUi>("PassengerUi");
        string? why = null;
        await Timed(part, async () => why = await Served());
        ui.Close();
        return why;

        async Task<string?> Served()
        {
            await Until(() => AirPassengers.InteractionFor(Me!) != null, 3);
            if (!Me!.TryInteract() || !ui.IsOpen) return $"E opens no screen here ({AirPassengers.InteractionFor(Me)?.Text ?? "nothing offered"})";
            await Until(() => (_flight = Pick()) != null, 5);
            if (_flight == null) return "no flight to have from a gate of this terminal";
            await Look(part, "j7_desk");
            if (!ui.Press(_flight.Number) || !await Until(() => Desk.Record.Step == PassengerStep.Ticket, 10)) return $"no ticket for {_flight.Number}: {Desk.Word}";
            await Until(() => false, 0.3);
            if (!ui.Press("Check in") || !await Until(() => Desk.Record.HasPass && Count(ItemId.BoardingPass) == 1, 10)) return $"not checked in: {Desk.Word}";
            await Until(() => false, 0.3);
            if (!ui.Press("Drop my bag") || !await Until(() => Pack.Bag.IsEmpty && Desk.Record.BagDropped, 10)) return $"the bag is not taken: {Desk.Word}";
            GD.Print(F($"{Log} {_flight.Number} to {_flight.Other.City}, stand {_flight.Stand}, {(BridgeOf(_flight) != null ? "by a bridge" : "no bridge")}, seat {Desk.Record.SeatName}, off blocks {_flight.Blocks:HH:mm:ss}, now {AirportFlights.Now:HH:mm:ss}"));
            return null;
        }
    }

    /// <summary>The ticket asked for without the screen, for the parts after it.</summary>
    private async Task ByRequest()
    {
        if (_flight == null && !await Until(() => (_flight = Pick()) != null, 60)) return;
        if (!Desk.Record.Travels) { Desk.Request(PassengerAsk.Buy, Site.Code, _flight!.Id); await Until(() => Desk.Record.Travels, 10); }
        if (!Desk.Record.HasPass) { Desk.Request(PassengerAsk.CheckIn); await Until(() => Desk.Record.HasPass, 10); }
        if (!Desk.Record.BagDropped) { Desk.DropBag(); await Until(() => Desk.Record.BagDropped, 10); }
    }

    // ---- to the gate ------------------------------------------------------------------------------------------------------------

    private void PlanTheWay()
    {
        _reader = ReaderOf(_flight!);
        _gate = _reader?.Ref;
        if (Ways!.Targets.Find(t => t.Kind == WayKind.Gate && t.Ref == _gate) is not { } to) { _trip = _trip with { Why = $"no sign names gate {_gate}" }; return; }
        _trip = Read(to);
        var way = _trip.Way;
        _airside = way.FindIndex(p => PassengerRules.PlaceIn(Plan, p.Level, p.At) != PassengerPlace.Landside);
        if (_airside < 0) { if (_trip.Found) _trip = _trip with { Why = "the signs lead past no security" }; _airside = 0; }
        else _airside = Math.Min(way.Count - 1, _airside + 3);
        int border = way.FindLastIndex(p => Plan.ZoneAt(p.Level, p.At) is >= 0 and var z && Plan.Zones[z].Kind == ZoneKind.PassportOut);
        _abroad = border < 0 ? _airside : Math.Min(way.Count - 1, border + 3);
    }

    /// <summary>Set on the way at one of its points; with no way, past the first lane.</summary>
    private async Task SetOn(int point)
    {
        if (_trip.Found) { await Put(_trip.Way[point].Level, _trip.Way[point].At); return; }
        if (Plan.Of(AnchorKind.Lane).FirstOrDefault() is { } lane) await Put(lane.Level, lane.Frame.Out(new Vector2(TerminalFootprint.ArchX(lane), 5)));
    }

    private Task<string?> Along(JourneyPart part, int from, int to, string? picture) => _trip.Found ? Follow(part, _trip.Way.GetRange(from, to - from + 1), picture, _trip.Signs) : Task.FromResult<string?>(_trip.Why);

    private async Task<string?> ThroughTheArch(JourneyPart part)
    {
        if (await Along(part, 0, _airside, "j8_security") is { } why) return why;
        return await Until(() => Desk.At.Place != PassengerPlace.Landside, 5) ? null : $"still {Desk.At.Place} behind security";
    }

    private async Task<string?> ToTheGate(JourneyPart part)
    {
        // one waits for the board to show the gate, not for a sign
        if (_flight!.At(FlightEventKind.GateShown) is { } shown && shown > AirportFlights.Now)
        {
            part.Notes.Add(F($"waited {(shown - AirportFlights.Now).TotalMinutes:0} min for the board to show the gate"));
            await WaitFor(() => AirportFlights.Now >= shown);
        }
        // (its minutes are from the desk on: the whole way counts against them)
        Promise(part, _trip);
        double before = _parts.Where(p => p.Name is "signs to security" or "passports").Sum(p => p.Metres);
        if (await Along(part, _abroad, _trip.Way.Count - 1, "j9_to_the_gate") is { } why) return why;
        double metres = HallReader.Metres(Plan, _trip.Way);
        if (part.Promised is { } p && new JourneyPart("") { Metres = metres, Promised = p, ToFurthest = part.ToFurthest } is { Kept: false })
            return F($"the first sign says {p} min to the gate, it is {metres:0} m");
        part.Notes.Add(F($"{p1(part)}, {metres:0} m from the desk to the gate by the signs, {before + part.Metres:0} walked"));
        (part.Promised, part.ToFurthest) = (null, false);
        why = await Follow(part, await WayTo(_reader!.Level, Before(_reader, 0.7f)), null);
        await Picture("j10_gate");
        return why;

        static string p1(JourneyPart p) => p.Promised is { } m ? F($"the first sign after the desk says {m} min") : "no sign gave a time";
    }

    private Task AtTheReader() => _reader == null ? Task.CompletedTask : Put(_reader.Level, Before(_reader, 0.7f));

    /// <summary>Waits with the whole simulation faster.</summary>
    private async Task<bool> WaitFor(Func<bool> what)
    {
        SimClock.Schedule(Hurry, ClockSync.ServerNow);
        bool ok = await Until(what, 7200);
        SimClock.Schedule(1, ClockSync.ServerNow);
        await Until(() => Math.Abs(SimClock.Scale - 1) < 1e-6, 60);
        return ok;
    }

    // ---- aboard -----------------------------------------------------------------------------------------------------------------

    private AirTraffic.Craft? Craft()
    {
        foreach (var field in AirTraffic.Instance?.Fields ?? [])
            foreach (var c in field.Craft.Values)
                if (c.Body is { } b && IsInstanceValid(b) && PassengerPlaces.FlightOf("v:" + b.Name) is var (_, its, _) && its.Id == _flight!.Id) return c;
        return null;
    }

    private async Task<string?> Aboard(JourneyPart part)
    {
        if (_reader == null) return $"gate {_gate} has no reader";
        if (!PassengerRules.Boards(_flight!, AirportFlights.Now))
        {
            part.Notes.Add(F($"waited {(_flight!.At(FlightEventKind.Boarding) - AirportFlights.Now)?.TotalMinutes:0} min at the gate for the call"));
            if (!await WaitFor(() => PassengerRules.Boards(_flight!, AirportFlights.Now))) return "boarding is never called";
        }
        AirTraffic.Craft? craft = null;
        if (!await Until(() => (craft = Craft()) != null, 60)) return $"no aircraft of {_flight!.Number} stands there";
        Me!.TryInteract();
        if (!await Until(() => Desk.Record.Step == PassengerStep.Boarded, 10)) return $"the pass is not read: {Desk.Word}";
        if (BridgeOf(_flight!) is not { } bridge) return $"stand {_flight!.Stand} has no bridge";
        if (!await Until(() => bridge.Order is { } o && o.Docked(AirTraffic.Clock, bridge.Seconds) && (craft!.Body!.DoorsOpen & 1) != 0, 60)) return "the bridge is not at an open door";
        var door = Plan.Doors[bridge.Plan.Door];
        if (await Follow(part, await WayTo(door.Level, door.At - door.Out * 1.1f), null) is { } why) return why;
        float doorZ = -(float)craft!.Frame.Door.Ahead;
        Vector3 Cabin(float x, float z) => craft.Body!.Visual!.GlobalTransform * new Vector3(x, craft.Dress.Type.Sill + 0.1f, z);
        List<Func<Vector3>> way = [.. BridgeWay.Points(bridge.Plan, bridge.Pose).Select(p => (Func<Vector3>)(() => _building.ToGlobal(p))), () => Cabin(-1.3f, doorZ), () => Cabin(0, doorZ)];
        if (await OnFoot(part, way, "j11_bridge") is { } stuck) return stuck;
        return await Until(() => Me.Aboard, 3) ? null : "in the door, but not aboard";
    }

    private async Task IntoTheCabin()
    {
        if (Craft() is not { Body: { } plane }) return;
        Me!.StepAboardAt(FootPlayer.SeatStandSpot(plane, SeatPlan.First)!.Value);
        await Until(() => Me.Aboard && TransitService.Instance!.IsTransit(Me.DeckOn), 20);
    }

    private async Task IntoTheSeat()
    {
        if (Craft() is not { Body: { } plane } || !Desk.Record.HasPass || FootPlayer.SeatStandSpot(plane, Desk.Record.Seat) is not { } spot) return;
        Me!.StepAboardAt(spot);
        await Until(() => Me.Aboard && Me.DeckHint != null, 20);
        Me.TryInteract();
        await Until(() => Me.Sitting, 10);
    }

    private async Task<string?> ToTheSeat(JourneyPart part)
    {
        if (Craft() is not { Body: { } plane }) return "no aircraft";
        if (!Desk.Record.HasPass) return "no pass, so no seat";
        int seat = Desk.Record.Seat;
        if (FootPlayer.SeatStandSpot(plane, seat) is not { } spot) return $"no seat {Desk.Record.SeatName}";
        var row = plane.Visual!.GlobalTransform.AffineInverse() * spot;
        if (await OnFoot(part, [() => plane.Visual!.GlobalTransform * new Vector3(0, row.Y, row.Z)], null) is { } why) return why;
        if (!await Until(() => Me!.DeckHint?.Contains(Desk.Record.SeatName, StringComparison.Ordinal) == true, 5)) return $"at its row E does not offer {Desk.Record.SeatName} ({Me!.DeckHint})";
        Me!.TryInteract();
        if (!await Until(() => Me.Sitting, 10)) return "does not sit down";
        await Picture("j12_seat");
        var hip = plane.Ride.Seats[seat].Hip;
        var at = plane.Visual!.GlobalTransform.AffineInverse() * Me.GlobalPosition;
        return Math.Abs(at.X - hip.X) < 0.3f && Math.Abs(at.Z - hip.Z) < 0.6f ? null : $"sits at {at}, seat {Desk.Record.SeatName} is at {hip}";
    }
}
