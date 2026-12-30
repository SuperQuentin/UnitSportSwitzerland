using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Terminal;
using UnitSport.Airports.Traffic;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Terrain.Format;
using UnitSport.Vehicles;
using UnitSport.World;

namespace UnitSport.Airports.Passenger;

/// <summary>
/// The flight with somebody aboard (<c>tools/passengerflightcheck.sh</c>):
/// <list type="bullet">
/// <item><b>FLY</b> (alone: FLYSOLO) sits in an aircraft that leaves, with a pass, is carried through pushback, take-off and climb, walks about
/// in the cruise, and is put at the destination by the button; with <c>--flightto ICAO</c> it stays aboard all the way to that airport.</item>
/// <item><b>SEE</b> stands by on the apron, sees FLY in its seat until it is out of sight, and the aircraft gone once nobody is in it; with
/// <c>--beside</c> it sits down in the seat next to FLY's and goes along, and both count the other passengers in every frame of the take-off.</item>
/// </list>
/// </summary>
public partial class PassengerProbe
{
    private static readonly string? s_to = CmdArgs.Value("--flightto");
    /// <summary>Where this one logs off: <c>ground</c> (pushed back) or <c>air</c>; for BACK, where it did.</summary>
    private static readonly string? s_off = CmdArgs.Value("--logoff");

    private AirTraffic Air => AirTraffic.Instance!;
    private double _worst;
    private string _worstAt = "";

    private protected VehicleBody? Plane => Me is { Aboard: true } me && PassengerPlaces.AboardAircraft(me.DeckOn) ? VehicleManager.Instance?.GetNodeOrNull<VehicleBody>(me.DeckOn[2..]) : null;

    /// <summary>The next departure one can walk into whose aircraft stands at an airport here with its doors open.</summary>
    private (AirTraffic.Field Field, AirTraffic.Craft Craft, Flight Flight)? Leaving()
    {
        (AirTraffic.Field, AirTraffic.Craft, Flight)? best = null;
        var first = DateTime.MaxValue;
        foreach (var f in Air.Fields)
            foreach (var c in f.Craft.Values)
            {
                if (!c.Dress.Type.Walkable || !c.Track.Any || (c.Track.At(AirTraffic.Clock).Look & (TrafficLook.DoorsOpen | TrafficLook.FrontDoor)) == 0) continue;
                if (PassengerPlaces.LeavesAs(f.Code, c.Card.Callsign) is not { } flight || flight.Blocks > first || flight.Blocks < AirportFlights.Now.AddMinutes(4)) continue;
                if (s_to != null && flight.Other.Icao != s_to) continue;
                (best, first) = ((f, c, flight), flight.Blocks);
            }
        return best;
    }

    private async Task FlyAway()
    {
        (AirTraffic.Field Field, AirTraffic.Craft Craft, Flight Flight)? next = null;
        // (a real airport's stands and ways take a while to be worked out)
        if (!await Until(() => Me?.Origin != null && AirTraffic.Instance is { } air && air.Fields.Any(f => Me.Global.HorizontalDistanceTo(f.At) < 20_000), 240)) { Expect(false, "an airport with traffic"); return; }
        Me!.DebugLaunch(Me.Origin!.ToWorld(Air.Fields.MinBy(f => Me.Global.HorizontalDistanceTo(f.At))!.At) + Vector3.Up * 3, Vector3.Zero);
        if (!await Until(() => (next = Leaving()) != null, 60))
        {
            await Pace(Fast);
            for (int i = 0; i < 48 && !await Until(() => (next = Leaving()) != null, 300); i++)
                GD.Print($"{Log} {AirportFlights.Now:HH:mm:ss}: none yet; doors open: {string.Join(" ", Air.Fields.SelectMany(f => f.Craft.Values).Where(c => c.Track.Any && (c.Track.At(AirTraffic.Clock).Look & (TrafficLook.DoorsOpen | TrafficLook.FrontDoor)) != 0).Select(c => c.Card.Callsign))}");
            Expect(next != null, $"an aircraft to walk into leaves{(s_to != null ? $" for {s_to}" : "")}");
            await Pace(1);
        }
        if (next is not var (field, craft, flight)) return;
        // it has a body to walk into once somebody is near
        var pose = craft.Track.At(AirTraffic.Clock);
        var beside = Ellipsoid.Wgs84.ToGeodetic(field.Frame.ToEcef(pose.X + 30, 0, -pose.Y));
        Me.DebugLaunch(Me.Origin!.ToWorld(GlobalPos.FromEcef(Ellipsoid.Wgs84.ToEcef(beside))) + Vector3.Up * 4, Vector3.Zero);
        Expect(await Until(() => craft.Body is { } b && IsInstanceValid(b) && b.IsNodeReady(), 60), $"{craft.Card.Callsign} stands there to walk into");
        if (craft.Body == null) return;
        GD.Print(F($"{Log} {flight.Number} to {flight.Other.City} ({flight.Other.Icao}), {craft.Card.Type}, off blocks {flight.Blocks:HH:mm:ss}, now {AirportFlights.Now:HH:mm:ss}"));
        Desk.Request(PassengerAsk.Buy, field.Code, flight.Id);
        if (await Until(() => Desk.Record.Step == PassengerStep.Ticket, 8)) { Desk.Request(PassengerAsk.CheckIn); await Until(() => Desk.Record.HasPass, 8); }
        // (the fixture's world brings one back to the airport, where a bag is Back's to look at)
        if ((s_to != null || !CmdArgs.Has("--world")) && Desk.Record.HasPass)
        {
            Pack.Clear();
            Pack.Add(ItemId.HikingPack, 1);
            Pack.WearBag(Enumerable.Range(0, Pack.Capacity).First(i => Pack[i].Id == ItemId.HikingPack));
            Pack.Put(Inventory.HotbarSize + Inventory.BasePack, new ItemStack(ItemId.Camera, 1));
            Desk.DropBag();
            Expect(_dropped = await Until(() => Desk.Record.BagDropped && Pack.Bag.IsEmpty, 10), "a bag with a camera in it dropped, to have there");
        }
        GD.Print($"{Log} {(Desk.Record.HasPass ? $"with a pass, seat {Desk.Record.SeatName}" : "without a pass")}");
        var seats = PassengerPlaces.FlightOf("v:" + craft.Body!.Name)!.Value.Seats;
        int seat = Desk.Record.HasPass ? Desk.Record.Seat : SeatPlan.First + 8 * seats.Across;
        Me.StepAboardAt(FootPlayer.SeatStandSpot(craft.Body, seat)!.Value);
        Expect(await Until(() => Me.Aboard && World.TransitService.Instance!.IsTransit(Me.DeckOn), 20), "aboard");
        await Until(() => Me.DeckHint != null, 5);
        Me.TryInteract();
        Expect(await Until(() => Me.Sitting, 10), "seated");
        Expect(await Until(() => Desk.DestinationText == $"To {flight.Other.City} now", 3) && Desk.Record.Step != PassengerStep.Flying, "in the seat the button is there, the doors still open");
        await Others("at the stand");
        Say($"seated {seat} {craft.Body.Name}");
        if (!Solo) await Heard("SEE", "there", 60);

        await Pace(Fast);
        Expect(await Until(() => Desk.Record.Step == PassengerStep.Flying, 5400), "the doors shut: under way");
        await Pace(1);
        var trip = Desk.Record.Trip;
        Expect(trip != null && Math.Abs(trip.Lat - flight.Other.Lat) < 0.01 && !trip.Airborne, F($"the record says where to: {trip}"));
        await Until(() => Desk.DestinationText != null, 3);
        GD.Print($"{Log} '{Desk.DestinationText}', '{Desk.DestinationQuestion}', next: {Desk.NextText}");
        Expect(Desk.DestinationText == $"To {flight.Other.City} now", "and the button is there");
        if (!Me!.IsFirstPerson && GetViewport().GetCamera3D() is { } lens)
        {
            float over = lens.GlobalPosition.Y - Me.GlobalPosition.Y;
            Expect(over > Avatar.Fleet.FleetCabin.BackHeight, F($"seated, the view goes over the seat backs ({over:0.00} m)"));
        }
        await Picture("f1_doors_shut");
        await Others("before pushback", all: true);
        if (Solo && _dir != null) await CabinCost();

        // on the ground: pushback, taxi, take-off
        ProcessPriority = 1000;
        var count = CountPeople();
        _drawn = () => { Watched(); count.Look(); };
        Expect(await Until(() => Moving() > 0.5, 900), "it is pushed back");
        await Seconds(8);
        if (s_off == "ground") { GD.Print($"{Log} logs off on the ground"); return; }
        await Views("f2_pushback");
        await Pace(Fast);
        Expect(await Until(() => Desk.Record.Trip?.Airborne == true || !Me.Aboard, 5400) && Me.Aboard, "it takes off with me in it");
        await Pace(1);
        Expect(Me.Sitting, "seated still");
        await Seconds(8);
        count.Tell();
        await Others("after take-off", all: true);
        await Views("f3_airborne");
        Expect(await Until(() => Air.EnRouteOf(Me.DeckOn[Math.Min(2, Me.DeckOn.Length)..]) is { } e && AirTraffic.Clock > e.Ways[0].Leg.Start + 3 || !Me.Aboard, 900) && Me.Aboard, "beyond the airport it flies on");
        if (s_off == "air") { GD.Print($"{Log} logs off in the air"); return; }
        var way = Air.EnRouteOf(Plane!.Name)!;
        double h0 = way.At(AirTraffic.Clock).H;
        await Seconds(10);
        _drawn = null;
        Expect(Me.Sitting && Plane != null, "and carries me over the end of the airport's hands");
        GD.Print(F($"{Log} {way.At(AirTraffic.Clock).H - h0:0} m higher after 10 s, {(way.Due - AirTraffic.Clock) / 60:0} min to go, off its way by {OffWay(way):0.00} m at most, in the seat by {_worst:0.000} m ({_worstAt})"));
        Expect(OffWay(way) < 1.5, "where its way says it is");
        Expect(_worst < 0.35, "never out of the seat");
        await Views("f4_climb");

        // up and about
        Me.Decks.MaxAccel = 0;
        Me.StandUpFromSeat();
        await Seconds(1);
        Expect(Me is { Aboard: true, Sitting: false, KnockedOut: false, Stunned: false }, "on my feet in the climb");
        Expect(Me.Decks.MaxAccel < 6, F($"and steady on them ({Me.Decks.MaxAccel:0.0} m/s² felt)"));
        await Pace(Fast);
        float least = Me.Health;
        Expect(await Until(() => { least = Math.Min(least, Me.Health); return way.At(AirTraffic.Clock) is var p && Math.Abs(p.Climb) < 0.5 || !Me.Aboard; }, 3000) && Me.Aboard, "to the cruise");
        Expect(least >= FootPlayer.MaxHealth - 0.5f, F($"on my feet all the way up without a scratch (least health {least:0})"));
        float from0 = -1;
        ProcessPriority = 1000;
        _drawn = () => from0 = Plane is { } here ? here.GlobalPosition.DistanceTo(Me.GlobalPosition) : -1;
        await Seconds(1);
        _drawn = null;
        Expect(from0 is >= 0 and < 40, F($"and in the aircraft still ({from0:0} m from its middle)"));
        await Pace(1);
        await Seconds(2);
        var from = Me.DeckPos;
        // along the middle, towards the nose
        Me.WalkControls = () => (Plane is { } b ? (b.GlobalTransform * new Vector3(0, from.Y, from.Z - 12) - Me.GlobalPosition).Normalized() : Vector3.Zero, true);
        for (int i = 0; i < 6; i++)
        {
            await Seconds(0.5);
            GD.Print(F($"{Log} walks: deck {Me.DeckPos.Snapped(0.01f)}, own speed {Me.Velocity.Length():0.00}, felt {Me.Decks.MaxAccel:0.0} m/s² at most, floor {Me.IsOnFloor()}, wall {Me.IsOnWall()}, {Me.WalkState}"));
        }
        Me.WalkControls = null;
        Expect(Me.Aboard && Me.DeckPos.DistanceTo(from) > 1.5f && Me.DeckPos.DistanceTo(from) < 25, F($"walks the aisle at {way.At(AirTraffic.Clock).H:0} m, {way.At(AirTraffic.Clock).Speed:0} m/s ({Me.DeckPos.DistanceTo(from):0.0} m)"));
        await Others("in the cruise", all: true);
        await Views("f5_cruise");
        if (s_to != null) { await AllTheWay(way, flight); return; }

        // the button
        var ui = Desk.GetNode<PassengerTravelUi>("PassengerTravelUi");
        Expect(AirPassengers.TryAskDestination(Me) && ui.IsOpen, "the button asks once more");
        await Seconds(0.4);
        await Picture("f6_question");
        Expect(ui.Choose("Stay aboard") && !ui.IsOpen, "one may stay");
        await Seconds(1);
        Expect(Me.Aboard && Desk.Record.Step == PassengerStep.Flying, "and is still aboard");
        AirPassengers.TryAskDestination(Me);
        await Seconds(0.2);
        Say("goes");
        Expect(ui.Choose("Go there now"), "or go");
        await Landed(flight);
    }

    /// <summary>The other passengers and the crew (#3049): drawn, never on this player's seat.</summary>
    private async Task Others(string when, bool all = false)
    {
        var cabins = People.AirportCabins.Instance;
        if (Plane is not { } plane || cabins == null) { Expect(false, $"{when}: a cabin with people"); return; }
        await Until(() => cabins.Of(plane.Name) is { Settled: true } p && (!all || p.Passengers > 0), 20);
        if (cabins.Of(plane.Name) is not { } people) { Expect(false, $"{when}: a cabin with people"); return; }
        int mine = Desk.Record.HasPass ? Desk.Record.Seat : -1;
        int due = PassengerPlaces.CabinOf(Me!.DeckOn) is var (crowd, _) ? crowd.All.Length : 0;
        // (a player without a pass can sit where a passenger has their seat)
        int players = FootPlayer.InTree.Count(p => p.DeckOn == Me.DeckOn && (p != Me || mine < 0)), hidden = people.Hidden.Count;
        GD.Print(F($"{Log} {when}: {people.Passengers} of {due} passengers and {people.Crew} crew in the cabin, {people.Moving} of them move, {cabins.StepMs:0.00} ms"));
        Expect(people.Crew >= 2 && !people.Seats.Contains(mine) && hidden <= players && (!all || due > 0 && people.Passengers == Math.Min(due - hidden, People.TerminalPeople.Cap)), $"{when}: they and the crew are there, and nobody in my seat");
    }

    /// <summary>
    /// The passengers drawn in every frame of the take-off (#3498): the seats that stay empty for a player are the same as at the stand. Seen
    /// from 40 m/s on, where a frame is more than a row.
    /// </summary>
    private (Action Look, Action Tell) CountPeople()
    {
        string Now() => People.AirportCabins.Instance?.Of(Plane?.Name ?? "-") is { } p ? $"{p.Passengers} shown, hidden {string.Join(" ", p.Hidden.Order())}" : "none";
        string was = Now();
        var other = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int looks = 0, wrong = 0;
        double fastest = 0;
        return (() =>
        {
            if (Moving() is not (> 40 and var v)) return;
            looks++;
            fastest = Math.Max(fastest, v);
            if (Now() is var now && now != was) { wrong++; other[now] = other.GetValueOrDefault(now) + 1; }
            // a hitch now and then: the aircraft goes on by the clock, and who is in it by the steps there are
            if (CmdArgs.Has("--hitches") && looks % 40 == 20) Thread.Sleep(700);
        }, () => Expect(looks > 60 && wrong == 0, F($"the same passengers in every frame of the take-off: {was}; {looks} looks up to {fastest:0} m/s, {wrong} otherwise: {string.Join("; ", other.Select(o => $"{o.Value} x {o.Key}"))}")));
    }

    /// <summary>What a frame costs with the cabin's people and without, in turns.</summary>
    private async Task CabinCost()
    {
        var cabins = People.AirportCabins.Instance!;
        var view = GetViewport().GetViewportRid();
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        RenderingServer.ViewportSetMeasureRenderTime(view, true);
        var clock = new System.Diagnostics.Stopwatch();
        async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        async Task<(double Frame, double Gpu, double Draws, double Step)> Turn(bool on)
        {
            cabins.Shown = on;
            // (looked at twice a second, then a few frames to settle)
            await Seconds(1.2);
            await Until(() => (cabins.Of(Plane!.Name) is { Settled: true }) == on, 10);
            var (f, g) = (new List<double>(), new List<double>());
            double step = 0;
            for (int i = 0; i < 40; i++)
            {
                clock.Restart();
                await Frame();
                f.Add(clock.Elapsed.TotalMilliseconds);
                g.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(view));
                step += cabins.StepMs / 40;
            }
            f.Sort(); g.Sort();
            return (f[20], g[20], Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame), step);
        }
        var (frame, gpu) = (new List<double>(), new List<double>());
        var (with, without) = (default((double Frame, double Gpu, double Draws, double Step)), default((double Frame, double Gpu, double Draws, double Step)));
        for (int k = 0; k < 9; k++)
        {
            (with, without) = (await Turn(true), await Turn(false));
            frame.Add(with.Frame - without.Frame);
            gpu.Add(with.Gpu - without.Gpu);
        }
        cabins.Shown = true;
        RenderingServer.ViewportSetMeasureRenderTime(view, false);
        frame.Sort(); gpu.Sort();
        GD.Print(F($"{Log} cabin people from the seat: frame {with.Frame:0.00} ms with, {without.Frame:0.00} without, {frame[4]:+0.00;-0.00} in the middle of 9 turns; GPU {gpu[4]:+0.00;-0.00} ms, {with.Draws - without.Draws:+0;-0} draws, own step {with.Step:0.00} ms"));
        Expect(frame[4] < 3, "within the people's 3 ms");
    }

    private protected double Moving() => Plane is { } b && IsInstanceValid(b) ? b.Velocity.Length() : 0;

    /// <summary>How far the aircraft is drawn from where its way has it.</summary>
    private double OffWay(AirTraffic.EnRoute way)
    {
        if (Plane is not { } b) return 1e9;
        double best = 1e9;
        // (moved in the physics step, looked at in a frame)
        for (int k = -4; k <= 4; k++) best = Math.Min(best, Me!.Origin!.ToWorld(way.Where(AirTraffic.Clock + k / 120.0)).DistanceTo(b.GlobalPosition));
        return best;
    }

    /// <summary>Seated: how far from the seat, the most so far; once everything has moved in a frame, as it is drawn.</summary>
    private void Watched()
    {
        if (Me is not { Sitting: true } me || !Desk.Record.HasPass || Plane is not { Visual: not null } b || FootPlayer.SeatBodySpot(b, Desk.Record.Seat) is not { } spot) return;
        double off = spot.DistanceTo(me.GlobalPosition);
        if (off > _worst) (_worst, _worstAt) = (off, F($"{AirportFlights.Now:HH:mm:ss}, {Moving():0} m/s"));
    }

    /// <summary>After the button: on one's feet where it said.</summary>
    private bool _dropped;

    private async Task Landed(Flight flight)
    {
        Expect(await Until(() => !Me!.Aboard, 20), "out of the aircraft");
        double Off() => OnwardFlight.Metres(Me!.Global.Geodetic.LatDeg, Me.Global.Geodetic.LonDeg, flight.Other.Lat, flight.Other.Lon);
        Expect(await Until(() => Off() < 6000, 30), F($"near {flight.Other.City} ({Off():0} m)"));
        await Down(flight.Other.City);
        await Until(() => Adventure.Navigation.TravelCurtain.Instance is not { Running: true }, 60);
        await Seconds(3);
        GD.Print(F($"{Log} at {Me!.Global.Geodetic.LatDeg:0.0000}, {Me.Global.Geodetic.LonDeg:0.0000}, {Off():0} m from the airport, on the floor {Me.IsOnFloor()}, place {Desk.At.Place}, record {Desk.Record.Step}, word '{Desk.NextText}'"));
        await Picture("f7_there");
    }

    /// <summary>
    /// Really on ground: a body that waits for it hangs at 4800 m and still says it stands on a floor (it passed for a landing). In a world
    /// that ends at its airport it is brought back there.
    /// </summary>
    private async Task Down(string city)
    {
        bool OnGround() => Me is { Placed: true } me && me.IsOnFloor() && me.Terrain?.TryGetSurface(me.GlobalPosition, out float g) == true && Mathf.Abs(me.GlobalPosition.Y - g) < 5;
        if (!CmdArgs.Has("--world"))
        {
            // (there, and not brought back to an airport for want of ground: that passed for it once)
            double Home() => Air!.Fields.Min(f => Me!.Global.HorizontalDistanceTo(f.At));
            Expect(await Until(OnGround, 240) && Home() > 50_000, F($"on the ground near {city} (height {Me!.GlobalPosition.Y:0}, {Home() / 1000:0} km from an airport of this world)"));
            // (it came up to 90 s later, #3231)
            if (_dropped) Expect(await Until(() => Count(ItemId.Camera) == 1 && Desk.Record.Held.Count == 0, 12), "and the bag is back at once");
            return;
        }
        // (looked at only where they ended up, it hid a minute in the sky at 4800 m with the curtain open)
        Expect(Adventure.Navigation.TravelCurtain.Instance != null, "this world has the travel curtain (system adventure)");
        double sky = 0;
        bool home = false;
        for (double end = GameClock.Now + 120, last = GameClock.Now; !home && GameClock.Now < end; last = GameClock.Now)
        {
            await Seconds(0.05);
            home = Air!.Fields.Min(f => Me!.Global.HorizontalDistanceTo(f.At)) < 3000 && OnGround();
            if (!home && Me is { Placed: false } && Adventure.Navigation.TravelCurtain.Instance is not { Running: true }) sky += GameClock.Now - last;
        }
        Expect(home, F($"no ground near {city} in this world: back at the airport, on the ground (height {Me!.GlobalPosition.Y:0})"));
        Expect(sky < 0.5, F($"and hung in the sky unseen, behind the curtain ({sky:0.0} s in the open)"));
    }

    /// <summary>To the gate of an airport of this world, in the aircraft.</summary>
    private async Task AllTheWay(AirTraffic.EnRoute way, Flight flight)
    {
        string body = way.Body;
        Me!.StepAboardAt(FootPlayer.SeatStandSpot(Plane!, Desk.Record.HasPass ? Desk.Record.Seat : 20)!.Value);
        await Seconds(1);
        Me.TryInteract();
        await Until(() => Me.Sitting, 10);
        await Pace(Fast);
        if (way.To.Length == 0)
        {
            Expect(await Until(() => AirTraffic.Clock > way.Due - 10 || !Me.Aboard, 14400) && Me.Aboard, "aboard to the end of its way");
            await Pace(1);
            Expect(await Until(() => !Me.Aboard, 40), "put down there, no airport to land at");
            double left = OnwardFlight.Metres(Me.Global.Geodetic.LatDeg, Me.Global.Geodetic.LonDeg, flight.Other.Lat, flight.Other.Lon);
            Expect(left < 6000, F($"near {flight.Other.City} ({left:0} m)"));
            await Down(flight.Other.City);
            Expect(Desk.Record.Step == PassengerStep.None, "and the journey is over");
            return;
        }
        Expect(await Until(() => way.Lands || !Me.Aboard, 7200) && Me.Aboard, "it is given a landing");
        GD.Print(F($"{Log} {way.To} expects it at {AirTraffic.At(way.Due):HH:mm:ss}, now {AirportFlights.Now:HH:mm:ss}"));
        Expect(await Until(() => way.Due - AirTraffic.Clock < 45 || !Me.Aboard, 7200) && Me.Aboard, "close to its approach");
        await Pace(1);
        var last = Vector3.Zero;
        double jolt = 0;
        AirTraffic.Craft? craft = null;
        for (double end = GameClock.Now + 70; GameClock.Now < end && Me.Aboard;)
        {
            await Seconds(0.05);
            if (Plane is { } b) { if (last != Vector3.Zero) jolt = Math.Max(jolt, (b.Velocity - last).Length()); last = b.Velocity; }
            craft ??= Air.CraftOf(body)?.Craft;
        }
        Expect(craft != null && Me.Aboard, F($"{way.To} has it, the same aircraft ({body}), me in it"));
        Expect(jolt < 6, F($"and it goes over smoothly ({jolt:0.0} m/s at most between two looks)"));
        await Views("f8_approach");
        await Pace(Fast);
        Expect(await Until(() => Desk.Record.Step == PassengerStep.Arrived || !Me.Aboard, 7200) && Me.Aboard, "it lands, taxis in and opens its doors: arrived");
        await Pace(1);
        await Seconds(3);
        GD.Print($"{Log} arrived: {Desk.Record.Trip}, {Desk.NextText}");
        await Views("f9_arrived");
        Expect(Air.CraftOf(body) is var (field, _) && field.Code == s_to, "at the airport it was to go to");
        await FromTheBelt();
    }

    /// <summary>Off the aircraft: the bag dropped where one left, off the belt here, and out to the street.</summary>
    private async Task FromTheBelt()
    {
        if (!Desk.Record.BagDropped) { GD.Print($"{Log} no bag, no belt"); return; }
        double Far(TerminalBuilding b) => b.ToGlobal(AirportTerminals.At3(b.Shape.Plan, 0, b.Shape.Plan.Anchors.Find(a => a.Kind == AnchorKind.Belt)!.Frame.Out(Vector2.Zero))).DistanceTo(Me!.GlobalPosition);
        TerminalBuilding? there = null;
        Expect(await Until(() => (there = AirportTerminals.Instance?.Standing.Values.Where(b => b.Shape.Plan.Anchors.Exists(a => a.Kind == AnchorKind.Belt)).MinBy(Far)) != null, 120) && Far(there!) < 5000, "a terminal with a belt stands there");
        if (there == null) return;
        _building = there;
        var belt = Plan.Anchors.Find(a => a.Kind == AnchorKind.Belt)!;
        // (up first: a seat holds who sits in it)
        Me!.LeaveDeck();
        await Put(belt.Level, belt.Frame.Out(new Vector2(belt.W / 2 + 1, 0)));
        Expect(await Until(() => Desk.Stop is ArrivalStop.BagWaits or ArrivalStop.BagIsHere, 15), $"in the reclaim hall: {Desk.NextText}");
        Expect(await Until(() => Desk.Stop == ArrivalStop.BagIsHere && Desk.BagsSeen == 1, 90), Desk.NextText);
        // (the belt the board names, not the first one)
        if (Plan.Anchors.Where(a => a.Kind == AnchorKind.Belt).FirstOrDefault(a => Desk.NextText.Contains($"belt {a.Ref}.", StringComparison.Ordinal)) is { } its && its != belt)
            await Put(its.Level, its.Frame.Out(new Vector2(its.W / 2 + 1, 0)));
        await Picture("f10_belt");
        Expect(await Until(() => AirPassengers.InteractionFor(Me!)?.Text.Contains("Take your bag", StringComparison.Ordinal) == true, 10), "E takes it");
        Me!.TryInteract();
        Expect(await Until(() => !Pack.Bag.IsEmpty && Count(ItemId.Camera) == 1 && Desk.Record.Held.Count == 0, 15), "on the back again, with the camera");
        if (PassengerPlaces.Street(s_to!) is not { } street) { Expect(false, "a street there"); return; }
        Me.DebugLaunch(Me.Origin!.ToWorld(street) + Vector3.Up, Vector3.Zero);
        Expect(await Until(() => Desk.Record.Step == PassengerStep.None, 20), $"out in the street: the journey is over ({Desk.At.Place})");
        Expect(Count(ItemId.Camera) == 1, "and the bag came once");
    }

    /// <summary>What one sees aboard: out of the window or down the aisle, and the aircraft from beside it. The camera goes with it.</summary>
    private async Task Views(string name)
    {
        if (_dir == null || Plane?.Visual is not { } cabin) return;
        var before = GetViewport().GetCamera3D();
        // (Me is who the camera is on: nobody, from here on)
        bool sits = Me!.Sitting;
        var eye = cabin.GlobalTransform.AffineInverse() * (Me.GlobalPosition + Vector3.Up * (sits ? 1.05f : 1.6f));
        float side = eye.X < 0 ? -1 : 1;
        // (on foot one has walked up to the front wall: what looks ahead of the eye there looks through it, so these look aft from the eye)
        if (sits) eye.Z -= 0.3f;
        var camera = new Camera3D { Near = 0.02f, Far = 60_000 };
        cabin.AddChild(camera);
        camera.MakeCurrent();
        foreach (var (what, from, at, fov) in new[]
        {
            ("inside", eye, eye + (sits ? new Vector3(side, -0.12f, -0.75f) : new Vector3(0.25f * -side, -0.12f, 1)), 70f),
            ("aisle", new Vector3(0, eye.Y + 0.3f, eye.Z + 1.5f), new Vector3(0, eye.Y - 0.15f, eye.Z - 6), 75f),
            ("aisle_aft", new Vector3(0, eye.Y + 0.3f, eye.Z - (sits ? 1.5f : 0)), new Vector3(0, eye.Y - 0.15f, eye.Z + 6), 75f),
            ("outside", new Vector3(-34, 9, -30), new Vector3(0, 2, 0), 45f),
        })
        {
            camera.Fov = fov;
            camera.Position = from;
            camera.Basis = Basis.LookingAt(at - from, Vector3.Up);
            await Seconds(0.2);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(_dir, $"{name}_{what}.png"));
        }
        GD.Print($"{Log} pictures {name}");
        before?.MakeCurrent();
        camera.QueueFree();
    }

    // ---- logged off in flight, and back ----------------------------------------------------------------------------------------

    private async Task Back()
    {
        double Off() => Me is { Origin: not null } me && Air is { Fields.Count: > 0 } air ? air.Fields.Min(f => me.Global.HorizontalDistanceTo(f.At)) : -1;
        await Until(() => Desk.Record.Step == PassengerStep.Flying, 20);
        bool air = s_off == "air";
        // (a world that ends at its airport has them back there at once: that they were sent at all is the curtain it played)
        bool sent = air && CmdArgs.Has("--world");
        Expect(await Until(() => Off() is >= 0 and var m && (sent ? Adventure.Navigation.TravelCurtain.Instance is { Played: > 0 } : air ? m > 50_000 : m < 3000) && !Me!.Aboard && Desk.Record.Step == PassengerStep.None, 90),
            F($"back from {(air ? "the air: sent to the destination" : "the taxiway: at the airport")} ({Off() / 1000:0.0} km from it, journey {Desk.Record.Step})"));
        if (air) await Down("the destination");
        else await Until(() => Me!.Placed && Me.IsOnFloor(), 40);
        await Seconds(4);
        Expect(!Me!.Aboard && !Me.KnockedOut && Me.Health > FootPlayer.MaxHealth - 1, F($"and well, on the ground (floor {Me.IsOnFloor()}, health {Me.Health:0}, place {Desk.At.Place})"));
        if (!air) Expect(Desk.At.Place is PassengerPlace.Landside or PassengerPlace.Away, $"in the street, not behind security ({Desk.At.Place})");
    }

    // ---- who watches -----------------------------------------------------------------------------------------------------------

    private Action? _drawn;
    public override void _Process(double delta) => _drawn?.Invoke();

    private async Task See()
    {
        string? word = await HeardStarting("FLY", "seated", 14400);
        Expect(word != null, "A sits in an aircraft");
        if (word?.Split(' ') is not [_, var number, var name]) return;
        int seat = int.Parse(number, System.Globalization.CultureInfo.InvariantCulture);
        VehicleBody? plane = null;
        FootPlayer? a = null;
        FootPlayer? A() => FootPlayer.InTree.FirstOrDefault(p => p != Me && FootPlayer.NetId(p.Name) is > 0 && !p.Npc);
        // (a real airport's stands and ways take a while to be worked out)
        if (!await Until(() => Me?.Origin != null && AirTraffic.Instance is { } air && air.Fields.Any(f => Me.Global.HorizontalDistanceTo(f.At) < 20_000), 240)) { Expect(false, "an airport with traffic"); return; }
        Me!.DebugLaunch(Me.Origin!.ToWorld(Air.Fields.MinBy(f => Me.Global.HorizontalDistanceTo(f.At))!.At) + Vector3.Up * 3, Vector3.Zero);
        Expect(await Until(() => (plane = VehicleManager.Instance?.GetNodeOrNull<VehicleBody>(name)) != null && plane.IsNodeReady(), 40), "B sees the aircraft");
        if (plane == null) return;
        if (CmdArgs.Has("--beside")) { await Beside(plane, seat); return; }
        Me.DebugLaunch(plane.GlobalPosition + plane.GlobalBasis.X * 32 - plane.GlobalBasis.Z * 25 + Vector3.Up * 2, Vector3.Zero);
        Expect(await Until(() => (a = A()) is { PoseKind: FootPlayer.PoseSit }, 30), "and A seated in it");
        Say("there");
        if (a == null) return;
        double off = 0, far = 0;
        bool moved = false;
        int looks = 0;
        await Seconds(2);
        // as both are drawn: once everything has moved this frame (before that the aircraft is a frame ahead of who is in it)
        ProcessPriority = 1000;
        _drawn = () =>
        {
            if (!IsInstanceValid(plane) || plane.IsQueuedForDeletion() || plane.Visual is not { } drawn || !drawn.IsInsideTree() || !IsInstanceValid(a) || !a.IsInsideTree() || a.PoseKind != FootPlayer.PoseSit) return;
            if (FootPlayer.SeatBodySpot(plane, seat) is not { } spot) return;
            moved |= plane.Velocity.Length() > 1;
            double d = spot.DistanceTo(a.GlobalPosition);
            if (d > off) { off = d; GD.Print(F($"{Log} A is {d:0.00} m off its seat at {plane.Velocity.Length():0} m/s, {plane.GlobalPosition.DistanceTo(Me.GlobalPosition):0} m away, x{SimClock.Scale:0}")); }
            far = Math.Max(far, plane.GlobalPosition.DistanceTo(Me.GlobalPosition));
            looks++;
        };
        // as long as it is there to be seen
        await Until(() => !IsInstanceValid(plane) || plane.IsQueuedForDeletion() || !IsInstanceValid(a) || Air.EnRouteOf(name) is { } e && AirTraffic.Clock > e.Ways[0].Leg.Start + 5, 7200);
        _drawn = null;
        Expect(moved && looks > 100, F($"B sees it go, A in it ({looks} looks, {far / 1000:0.0} km)"));
        Expect(off < 0.7, F($"A never leaves its seat for B ({off:0.00} m at most)"));
        Expect(await Heard("FLY", "goes", 7200), "A takes the button");
        Expect(await Until(() => !IsInstanceValid(a) || !a.Aboard, 30), "B sees A out of the aircraft");
        Expect(await Until(() => Air.EnRouteOf(name) == null && VehicleManager.Instance?.GetNodeOrNull<VehicleBody>(name) == null, 60), "and, nobody in it any more, the aircraft gone");
    }

    /// <summary>In the seat next to A's from the stand until it is in the air.</summary>
    private async Task Beside(VehicleBody plane, int seat)
    {
        var seats = PassengerPlaces.FlightOf("v:" + plane.Name)!.Value.Seats;
        int mine = seats.Row(seat + 1) == seats.Row(seat) ? seat + 1 : seat - 1;
        Me!.StepAboardAt(FootPlayer.SeatStandSpot(plane, mine)!.Value);
        Expect(await Until(() => Me.Aboard && TransitService.Instance!.IsTransit(Me.DeckOn), 20), "B is aboard too");
        int granted = -2;
        TransitService.Instance!.AskSeat(Me.DeckOn, mine, g => { granted = g; if (g > 0) Me.TrySitAboard(plane, g); });
        Expect(await Until(() => Me.Sitting, 10), $"and sits beside A, seat {mine} ({granted})");
        await Until(() => People.AirportCabins.Instance?.Of(plane.Name) is { Settled: true }, 20);
        Say("there");
        // (counted once the doors are shut and everybody sits)
        Expect(await Until(() => Moving() > 0.5, 7200), "it is pushed back with B in it");
        await Seconds(2);
        ProcessPriority = 1000;
        var count = CountPeople();
        _drawn = count.Look;
        Expect(await Until(() => Air.EnRouteOf(plane.Name) != null || !Me.Aboard || Moving() > 40 && plane.Velocity.Y > 3, 7200) && Me.Aboard, "it takes off with B in it");
        await Seconds(8);
        _drawn = null;
        Expect(Me.Sitting, "B is seated still");
        count.Tell();
    }
}
