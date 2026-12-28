using UnitSport.Airports.Flights;
using UnitSport.Airports.Info;
using UnitSport.Airports.Terminal;

namespace UnitSport.Airports.Passenger;

/// <summary>What a counter's screen and the phone's Flights page both show (#2935): the words, the flights, what can be pressed. Made anew when something changes.</summary>
public sealed class PassengerSheet
{
    public readonly record struct Press(string Text, Action Do, bool Primary = false);
    /// <summary>A flight on offer: <see cref="Do"/> is null for one that cannot be had.</summary>
    public readonly record struct Row(string Time, string Number, string City, string Note, Action? Do);

    /// <summary>The most flights to choose from.</summary>
    public const int Lines = 24;

    public required string Title { get; init; }
    /// <summary>The ticket or the pass, "" without one.</summary>
    public string Holds { get; private set; } = "";
    public string Next { get; private set; } = "";
    public List<Press> Presses { get; } = [];
    public List<Row> Flights { get; } = [];
    /// <summary>Two sheets with the same say the same.</summary>
    public string Shape { get; private set; } = "";

    /// <param name="choosing">The list of flights though one has a ticket: another in its place.</param>
    public static PassengerSheet Of(AirPassengers me, string airport, string name, CounterService does, bool counter, bool choosing, Action<bool> choose)
    {
        var r = me.Record;
        var s = new PassengerSheet { Title = name };
        if (r.Travels)
        {
            s.Holds = $"{r.Number}   {r.City}   {r.Time}{(r.Step < PassengerStep.Flying && me.Flight is { } late && PassengerNews.NewTime(late, AirportFlights.Now) is { Length: > 0 } now ? $" (now {now})" : "")}{(r.HasPass ? $"   Seat {r.SeatName}" : "")}{(me.Flight is { } own && PassengerPlaces.GateOf(r.Airport, own, out _) is { } gate ? $"   Gate {gate}" : "")}";
            s.Next = me.NextText;
            // under way: nothing to change but to be there at once, asked once more
            if (r.Step == PassengerStep.Flying)
            {
                if (me.DestinationText is { } to)
                {
                    if (choosing) s.Next = me.DestinationQuestion;
                    if (choosing) s.Presses.Add(new("Stay aboard", () => choose(false), true));
                    s.Presses.Add(choosing ? new("Go there now", () => { choose(false); me.Request(PassengerAsk.ToDestination); }) : new(to, () => choose(true)));
                }
            }
            else if (r.Step == PassengerStep.Arrived)
            {
                s.Presses.Add(choosing ? new("Back", () => choose(false)) : new("Another flight", () => choose(true)));
            }
            else if (!choosing)
            {
                if (!r.HasPass) s.Presses.Add(new("Check in", () => me.Request(PassengerAsk.CheckIn, atCounter: counter), true));
                else if (r.Step == PassengerStep.CheckedIn)
                {
                    if ((does & CounterService.Bags) != 0 && !r.BagDropped) s.Presses.Add(new("Drop my bag", me.DropBag, true));
                    s.Presses.Add(new("Another seat", () => me.Request(PassengerAsk.AnotherSeat, atCounter: counter)));
                    if (counter) s.Presses.Add(new("Print the pass", () => me.Request(PassengerAsk.CheckIn, atCounter: true)));
                }
                s.Presses.Add(new("Another flight", () => choose(true)));
                s.Presses.Add(new("Give the ticket back", () => me.Request(PassengerAsk.GiveUp)));
            }
            else s.Presses.Add(new("Keep my ticket", () => choose(false)));
        }
        if (!r.Travels || choosing && r.Step != PassengerStep.Flying)
        {
            if (AirportFlights.Book(airport) is { } book)
                foreach (var (f, no) in PassengerRules.Offers(book, AirportFlights.Now, Lines, f => PassengerPlaces.SeatsOf(airport, f)))
                {
                    string id = f.Id;
                    string note = no switch
                    {
                        PassengerAnswer.Ok => f.Airline.Name, PassengerAnswer.GateClosed => "Gate closed", PassengerAnswer.Cancelled => "Cancelled", _ => "Sold out",
                    };
                    s.Flights.Add(new(f.LocalScheduled.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), f.Number, f.Other.City, note,
                        no != PassengerAnswer.Ok ? null : () => { choose(false); me.Request(PassengerAsk.Buy, airport, id); }));
                }
            if (s.Next.Length == 0) s.Next = s.Flights.Count == 0 ? "No departures soon." : "Tickets are free. Choose a flight.";
        }
        s.Shape = $"{s.Title}|{s.Holds}|{s.Next}|{string.Join(',', s.Presses.Select(p => p.Text))}|{string.Join(',', s.Flights.Select(f => f.Time + f.Number + f.Note))}";
        return s;
    }

    /// <summary>What an information desk's screen shows (#3296): the flight one has and what comes next, and the answer to what one asks.</summary>
    public static PassengerSheet OfDesk(AirPassengers me, DeskTalk? talk, IReadOnlyList<DeskOutside> outside, DeskTopic? asked, Action<DeskTopic?> ask)
    {
        var r = me.Record;
        var s = new PassengerSheet { Title = "Information" };
        bool flies = r.Travels && r.Step < PassengerStep.Flying;
        string mine = "Where would you like to go?";
        if (flies)
        {
            var f = me.Flight;
            string late = f != null ? PassengerNews.NewTime(f, AirportFlights.Now) : "";
            string gate = f != null && f.At(FlightEventKind.GateShown) is { } from && AirportFlights.Now >= from && PassengerPlaces.GateOf(r.Airport, f, out _) is { Length: > 0 } g ? $"   Gate {g}" : "";
            s.Holds = $"{r.Number}   {r.City}   {(late.Length > 0 ? $"{late} (not {r.Time})" : r.Time)}{gate}";
            mine = me.NextText;
            // where to go for that, from here
            if ((me.Next == PassengerNext.Security ? DeskTopic.Security : me.Next == PassengerNext.CheckIn ? DeskTopic.CheckIn : (DeskTopic?)null) is { } first && talk?.To(first) is not null) mine += " " + talk.Say(first, outside);
        }
        s.Next = asked is { } a ? talk?.Say(a, outside, me.BagWord) ?? "" : mine;
        if (flies) s.Presses.Add(new("My flight", () => ask(null), asked == null));
        if (talk != null) foreach (var t in talk.Topics(outside)) s.Presses.Add(new(DeskTalk.Name(t), () => ask(t), asked == t));
        s.Shape = $"{s.Holds}|{s.Next}|{string.Join(',', s.Presses.Select(p => p.Primary ? p.Text + "*" : p.Text))}";
        return s;
    }

    /// <summary>The airport nearest to somebody, for the phone; null when the world has none with a terminal.</summary>
    public static (string Code, string Name)? Nearest(Core.GlobalPos at)
    {
        Terminal.TerminalPlace? best = null;
        double near = double.MaxValue;
        foreach (var t in AirportTerminals.Known)
        {
            var (x, y, z) = t.Frame.ToLocal(at.Ecef);
            double d = x * x + y * y + z * z;
            if (d < near) (best, near) = (t, d);
        }
        return best == null ? null : (best.Site.Code, best.Site.Name);
    }
}
