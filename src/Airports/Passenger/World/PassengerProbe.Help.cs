using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Info;
using UnitSport.Airports.Terminal;

namespace UnitSport.Airports.Passenger;

/// <summary>HELP (alone, <c>HELP=1 SOLO=1 tools/passengercheck.sh</c>, #3296): the information desk answers, and a passport booth and an e-gate look at who comes through.</summary>
public partial class PassengerProbe
{
    private async Task Help()
    {
        var ui = Desk.GetNode<PassengerUi>("PassengerUi");
        People.TerminalPeople? Hall() => People.AirportPeople.Instance?.Standing.GetValueOrDefault(Plan.Key);
        Expect(await Until(() => Hall() is { Ready: true }, 120), "the hall has its people");

        // a ticket, for a flight beyond the border where there is one
        var flights = PassengerRules.Offers(AirportFlights.Book(Desk.At.Airport)!, AirportFlights.Now, PassengerSheet.Lines, f => PassengerPlaces.SeatsOf(Desk.At.Airport, f)).Where(o => o.Refused == PassengerAnswer.Ok).Select(o => o.Flight).ToList();
        bool Beyond(Flight f) => PassengerRules.BorderAhead(Plan, Street.Level, Street.At - Street.Out * 2, f.Stand);
        var flight = flights.Find(Beyond) ?? flights.FirstOrDefault();
        Expect(flight != null, $"a flight one can have, of {flights.Count}, {flights.Count(Beyond)} beyond the border");
        if (flight == null) return;
        var counter = Counter(CounterService.Tickets | CounterService.Bags);
        await Put(counter.Level, counter.Frame.Out(new Vector2(0, counter.D / 2 + 0.6f)));
        await Seconds(0.5);
        Expect(Me!.TryInteract() && ui.IsOpen && ui.Press(flight.Number) && await Until(() => Desk.Record.Step == PassengerStep.Ticket, 10), $"a ticket for {flight.Number}");
        await Until(() => false, 0.3);
        Expect(ui.Press("Check in") && await Until(() => Desk.Record.HasPass, 10), "checked in");
        ui.Close();

        // the information desk
        if (Plan.Of(AnchorKind.InfoDesk).FirstOrDefault() is { } desk)
        {
            await Put(desk.Level, desk.Frame.Out(new Vector2(0, desk.D / 2 + 0.6f)));
            await Seconds(0.5);
            Expect(AirPassengers.InteractionFor(Me!)?.Text.Contains("Ask the way", StringComparison.Ordinal) == true, $"the information desk offers itself ({AirPassengers.InteractionFor(Me!)?.Text})");
            Expect(await Until(() => AirPassengers.TalkOf(Plan, desk) != null, 20), "and knows its terminal");
            Expect(Me!.TryInteract() && ui.IsOpen, "E opens its screen");
            await Until(() => false, 0.5);
            await Picture("help1_desk");
            Expect(ui.Says.Contains(flight.Number, StringComparison.Ordinal), $"with the flight on it: {ui.Says}");
            foreach (var topic in new[] { DeskTopic.Toilets, DeskTopic.Security })
            {
                string want = AirPassengers.TalkOf(Plan, desk)!.Say(topic, []);
                Expect(ui.Press(DeskTalk.Name(topic)) && await Until(() => ui.Says.Contains(want, StringComparison.Ordinal), 5), $"{topic}: {want}");
                await Until(() => false, 0.3);
            }
            await Picture("help2_asked");
            ui.Close();
        }
        else Expect(false, "the terminal has an information desk");

        // the border
        foreach (var kind in new[] { AnchorKind.PassportBooth, AnchorKind.EGate })
        {
            var all = PassengerRules.BoothsOf(Plan).Where(a => a.Kind == kind && Plan.Zones[a.Zone].Kind == ZoneKind.PassportOut).ToList();
            if (all.Count == 0) { GD.Print($"{Log} no {kind} on the way out"); continue; }
            foreach (bool manned in kind == AnchorKind.PassportBooth ? new[] { true, false } : [false])
            {
                // (one with an officer, seen as somebody is near; and one without)
                TerminalAnchor? booth = null;
                foreach (var a in all)
                {
                    float x = TerminalFootprint.PassX(a);
                    await Put(a.Level, a.Frame.Out(new Vector2(x, -a.D / 2 - 0.9f)));
                    await Seconds(1);
                    if (kind == AnchorKind.EGate || Hall()!.Officer(AirportTerminals.At3(Plan, a.Level, a.At)) == manned) { booth = a; break; }
                }
                if (booth == null) { GD.Print($"{Log} no {kind} {(manned ? "with" : "without")} an officer"); continue; }
                bool ahead = PassengerRules.BorderAhead(Plan, Desk.At.Level, Desk.At.At, flight.Stand);
                int seen = Desk.PassportsSeen;
                var pass = booth.Frame.Out(new Vector2(TerminalFootprint.PassX(booth), booth.D / 2 + 0.9f));
                var walk = Walk(pass, 15);
                Expect(await Until(() => Desk.PassportsSeen > seen, 10), $"{kind}{(manned ? " with an officer" : "")} looks at the passport");
                Expect(BorderLamp.Lit(_building), "its light is green");
                if (manned) Expect(await Until(() => Hall()!.Stamping > 0, 2), "the officer looks up and stamps");
                Vector3 Eye(float x, float z, float up) => _building.ToGlobal(AirportTerminals.At3(Plan, booth.Level, booth.Frame.Out(new Vector2(x, z))) + Vector3.Up * up);
                Expect(await walk, "nobody is held");
                await Picture($"help3_{kind}{(manned ? "_officer" : "")}", from: (Eye(TerminalFootprint.PassX(booth) + 0.3f, -booth.D / 2 - 2.6f, 1.9f), Eye(0, 0, 1.2f)));
                Expect(Desk.PassportsSeen == seen + 1, "once");
                Expect(await Until(() => !PassengerRules.BorderAhead(Plan, Desk.At.Level, Desk.At.At, flight.Stand), 3), $"and no border is ahead any more (was {ahead})");
                Expect(await Until(() => !BorderLamp.Lit(_building), 5), "the light goes out");
            }
        }
    }
}
