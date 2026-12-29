using UnitSport.Airports.Flights;
using UnitSport.Airports.Terminal;
using UnitSport.Items;
using Vector2 = Godot.Vector2;

namespace UnitSport.Airports.Passenger;

// Plain C# (linked into the unit tests).

/// <summary>Where a player is, as far as an airport cares.</summary>
public enum PassengerPlace : byte
{
    /// <summary>Not known yet (its terminal is not planned): nothing is decided by it.</summary>
    Unknown,
    /// <summary>Not at an airport.</summary>
    Away,
    /// <summary>In a terminal before security, or on its street side.</summary>
    Landside,
    /// <summary>Past security, until out of customs.</summary>
    Airside,
    /// <summary>Outside, on the aircraft's side: the apron, a jet bridge.</summary>
    Apron,
    /// <summary>In one of the airport's aircraft.</summary>
    Aboard,
}

/// <summary>What a passenger does next: the screens, the pass and the phone say it, a bot does it.</summary>
public enum PassengerNext : byte { Ticket, CheckIn, Security, WaitForGate, GoToGate, WaitAtGate, ShowPass, GoAboard, Sit, Fly, Missed, GoOut }

/// <summary>Answers of the server. Added at the end only: on the wire.</summary>
public enum PassengerAnswer : byte
{
    Ok, NoFlight, SoldOut, GateClosed, NoTicket, NoPass, NotBoarding, OtherGate, NotHere, NoBag, Full, Unproven, Cancelled,
    /// <summary>Not while the flight one is on is under way.</summary>
    InFlight,
    /// <summary>Not aboard a flight that is under way.</summary>
    NotFlying,
}

/// <summary>What a desk, a kiosk or a gate does for a passenger.</summary>
[Flags]
public enum CounterService : byte { None = 0, Tickets = 1, CheckIn = 2, Bags = 4, Gate = 8, Info = 16 }

/// <summary>A flight as it is offered: <see cref="Refused"/> says why it cannot be had, <see cref="PassengerAnswer.Ok"/> when it can.</summary>
public readonly record struct FlightOffer(Flight Flight, PassengerAnswer Refused);

/// <summary>
/// The passenger's rules (#2935): pure functions of the flights, the terminal's plan and what the server keeps. No airport by
/// name. All soft: nothing here ever stops a body, it only says what is so.
/// </summary>
public static class PassengerRules
{
    // ---- flights ---------------------------------------------------------------------------------------------------------------

    /// <summary>Whether a flight can still be caught. <paramref name="seats"/>: its cabin, null for a type nobody can walk into.</summary>
    public static PassengerAnswer Offered(Flight f, DateTime now, SeatPlan? seats) =>
        f.Arrives || f.Cargo ? PassengerAnswer.NoFlight
        : f.Cancelled ? PassengerAnswer.Cancelled
        : now >= f.At(FlightEventKind.GateClosed) ? PassengerAnswer.GateClosed
        : seats == null || f.Stand == null ? PassengerAnswer.SoldOut
        : PassengerAnswer.Ok;

    /// <summary>Of so many next departures those one cannot have are listed too; and so many of the board are looked through.</summary>
    public const int Near = 8, LookThrough = 60;

    /// <summary>
    /// The next departures one can have, <paramref name="lines"/> at most, in the board's order; among the first <see cref="Near"/> of the board those
    /// one cannot have as well, with the reason (#3231: they took the place of flights to go with).
    /// </summary>
    public static List<FlightOffer> Offers(FlightPlanBook book, DateTime now, int lines, Func<Flight, SeatPlan?> seats) =>
        Choose(book.Board(FlightDirection.Departure, now, LookThrough, TimeSpan.Zero), now, lines, seats);

    public static List<FlightOffer> Choose(IReadOnlyList<Flight> board, DateTime now, int lines, Func<Flight, SeatPlan?> seats)
    {
        var l = new List<FlightOffer>();
        for (int i = 0; i < board.Count && l.Count < lines; i++)
            if (Offered(board[i], now, seats(board[i])) is var no && (no == PassengerAnswer.Ok || i < Near)) l.Add(new FlightOffer(board[i], no));
        return l;
    }

    /// <summary>A ticket, in place of the one held: they cost nothing.</summary>
    public static void Buy(PassengerRecord r, string airport, Flight f)
    {
        r.EndJourney();
        (r.Step, r.Airport, r.Flight, r.Number, r.City, r.Airline) = (PassengerStep.Ticket, airport, f.Id, f.Number, f.Other.City, f.Airline.Name);
        r.Time = f.LocalScheduled.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
    }

    // ---- seats -----------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A free seat, windows first, from a row of the flight's own on; <paramref name="after"/>: the next one after that seat, so
    /// asking again and again goes round all of them. 0 when the cabin is full.
    /// </summary>
    public static int FreeSeat(SeatPlan plan, IReadOnlySet<int> taken, string flight, int after = 0)
    {
        var order = new List<int>(plan.Count);
        int from = plan.Rows == 0 ? 0 : (int)((uint)FlightRules.Hash(flight) % (uint)plan.Rows);
        for (int pass = 0; pass < 3; pass++)
            for (int k = 0; k < plan.Rows; k++)
                for (int c = 0; c < plan.Across; c++)
                {
                    int s = SeatPlan.First + (from + k) % plan.Rows * plan.Across + c;
                    if ((plan.Window(s) ? 0 : plan.Aisle(s) ? 1 : 2) == pass) order.Add(s);
                }
        int at = order.IndexOf(after);
        for (int i = 1; i <= order.Count; i++)
            if (order[(at + i) % order.Count] is var s && s != after && !taken.Contains(s)) return s;
        return 0;
    }

    public static PassengerAnswer CheckIn(PassengerRecord r, SeatPlan plan, IReadOnlySet<int> taken, bool another)
    {
        if (!r.Travels) return PassengerAnswer.NoTicket;
        if (r.HasPass && !another) return PassengerAnswer.Ok;
        int seat = FreeSeat(plan, taken, r.Flight, r.Seat);
        if (seat == 0) return r.HasPass ? PassengerAnswer.Ok : PassengerAnswer.Full;
        (r.Seat, r.SeatName) = (seat, plan.Name(seat));
        if (r.Step < PassengerStep.CheckedIn) r.Step = PassengerStep.CheckedIn;
        return PassengerAnswer.Ok;
    }

    // ---- the gate --------------------------------------------------------------------------------------------------------------

    /// <summary>Whether a gate takes passengers for its flight now.</summary>
    public static bool Boards(Flight f, DateTime now) => now >= f.At(FlightEventKind.Boarding) && now < f.At(FlightEventKind.GateClosed);

    /// <summary>A gate reads a pass. <paramref name="flight"/>: the pass's flight in the book; <paramref name="its"/>: its gate.</summary>
    public static PassengerAnswer ReadPass(PassengerRecord r, Flight? flight, string? its, string gate, DateTime now)
    {
        if (!r.Travels) return PassengerAnswer.NoTicket;
        if (!r.HasPass) return PassengerAnswer.NoPass;
        if (flight == null) return PassengerAnswer.NoFlight;
        if (flight.Cancelled) return PassengerAnswer.Cancelled;
        if (r.Step == PassengerStep.Boarded) return PassengerAnswer.Ok;
        if (its != gate) return PassengerAnswer.OtherGate;
        if (now >= flight.At(FlightEventKind.GateClosed)) return PassengerAnswer.GateClosed;
        if (!Boards(flight, now)) return PassengerAnswer.NotBoarding;
        r.Step = PassengerStep.Boarded;
        return PassengerAnswer.Ok;
    }

    /// <summary>The flight has gone, or never will, without its passenger: the journey is over.</summary>
    public static bool Missed(PassengerRecord r, Flight? flight, DateTime now, bool aboard) =>
        r.Travels && r.Step < PassengerStep.Flying && !aboard && (flight == null || flight.Cancelled || now >= flight.At(r.Step == PassengerStep.Boarded ? FlightEventKind.OffBlocks : FlightEventKind.GateClosed));

    // ---- under way ---------------------------------------------------------------------------------------------------------------

    /// <summary>The doors shut at most so long before it leaves, minutes: before that they are shut for another reason (it has just come).</summary>
    private const double ShutBefore = 4;

    /// <summary>The doors of an aircraft are shut to leave as this flight: whoever is aboard flies.</summary>
    public static bool DoorsShut(Flight f, DateTime now, bool open) => !open && now >= f.Blocks.AddMinutes(-ShutBefore);

    /// <summary>
    /// The doors have shut with somebody aboard: they fly, with a pass, with another flight's or without any. Only who has this
    /// flight's pass keeps its seat.
    /// </summary>
    public static void Depart(PassengerRecord r, string airport, Flight f, PassengerTrip trip)
    {
        if (r.Airport != airport || r.Flight != f.Id) Buy(r, airport, f);
        (r.Step, r.Trip) = (PassengerStep.Flying, trip);
    }

    /// <summary>Off the aircraft at the destination.</summary>
    public static void Arrive(PassengerRecord r)
    {
        if (r.Step == PassengerStep.Flying) r.Step = PassengerStep.Arrived;
    }

    // ---- what comes next -------------------------------------------------------------------------------------------------------

    public static PassengerNext Next(PassengerRecord r, Flight? f, PassengerPlace place, bool atGate, bool seated, DateTime now)
    {
        if (!r.Travels) return PassengerNext.Ticket;
        if (r.Step == PassengerStep.Arrived) return PassengerNext.GoOut;
        if (Missed(r, f, now, place == PassengerPlace.Aboard)) return PassengerNext.Missed;
        if (r.Step == PassengerStep.Flying) return PassengerNext.Fly;
        if (place == PassengerPlace.Aboard) return seated ? PassengerNext.Fly : PassengerNext.Sit;
        if (!r.HasPass) return PassengerNext.CheckIn;
        if (r.Step == PassengerStep.Boarded) return PassengerNext.GoAboard;
        if (place is not (PassengerPlace.Airside or PassengerPlace.Apron)) return PassengerNext.Security;
        bool boards = Boards(f!, now);
        if (atGate) return boards ? PassengerNext.ShowPass : PassengerNext.WaitAtGate;
        return boards || now >= f!.At(FlightEventKind.GateShown) ? PassengerNext.GoToGate : PassengerNext.WaitForGate;
    }

    // ---- places ----------------------------------------------------------------------------------------------------------------

    /// <summary>Farther than this from a terminal is away, whatever the airport's boundary says, metres.</summary>
    public const float AwayM = 1500;

    /// <summary>Where a point of a terminal's plan is. Before the arch of security's lanes is still landside.</summary>
    public static PassengerPlace PlaceIn(TerminalPlan plan, int level, Vector2 at)
    {
        int zone = plan.ZoneAt(level, at, patches: false);
        if (zone < 0) return Outside(plan, at);
        var z = plan.Zones[zone];
        // a shop or an office: whose side it is on is its hall's
        while (z.Access == Access.Staff && z.Parent >= 0) z = plan.Zones[z.Parent];
        if (z.Kind == ZoneKind.Security) return PastArch(plan, z.Id, at) ? PassengerPlace.Airside : PassengerPlace.Landside;
        return z.Access switch
        {
            Access.Landside => PassengerPlace.Landside,
            Access.Staff => PassengerPlace.Unknown,
            _ => PassengerPlace.Airside,
        };
    }

    private static bool PastArch(TerminalPlan plan, int zone, Vector2 at)
    {
        TerminalAnchor? near = null;
        foreach (var a in plan.Anchors)
            if (a.Kind == AnchorKind.Lane && a.Zone == zone && (near == null || a.At.DistanceSquaredTo(at) < near.At.DistanceSquaredTo(at))) near = a;
        return near != null && near.Frame.In(at).Y > 0;
    }

    /// <summary>Outside the walls: the street's side or the aircraft's, by the nearest door.</summary>
    public static PassengerPlace Outside(TerminalPlan plan, Vector2 at)
    {
        if (plan.Outline.EdgeDistance(at) > AwayM) return PassengerPlace.Away;
        float street = float.MaxValue, apron = float.MaxValue;
        foreach (var d in plan.Doors)
        {
            if (d.To != TerminalDoor.Outside) continue;
            float far = d.At.DistanceSquaredTo(at);
            if (d.Kind == DoorKind.Entrance) street = Math.Min(street, far);
            else if (d.Kind is DoorKind.Gate or DoorKind.Apron) apron = Math.Min(apron, far);
        }
        return apron < street ? PassengerPlace.Apron : PassengerPlace.Landside;
    }

    /// <summary>Whether a body went through a lane's arch from the street's side between two moments: what makes the scanner look.</summary>
    public static TerminalAnchor? ThroughArch(TerminalPlan plan, int level, Vector2 from, Vector2 to)
    {
        foreach (var a in plan.Anchors)
        {
            if (a.Kind != AnchorKind.Lane || a.Level != level) continue;
            Vector2 p = a.Frame.In(from), q = a.Frame.In(to);
            if (p.Y <= 0 && q.Y > 0 && q.Y < a.D && Math.Abs(q.X) <= a.W / 2 && Math.Abs(p.X) <= a.W / 2) return a;
        }
        return null;
    }

    // ---- the border (#3296) ------------------------------------------------------------------------------------------------------

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TerminalPlan, TerminalAnchor[]> s_booths = new();

    /// <summary>The booths and e-gates of a plan.</summary>
    public static TerminalAnchor[] BoothsOf(TerminalPlan plan) => s_booths.GetValue(plan, static p => [.. p.Anchors.Where(a => a.Kind is AnchorKind.PassportBooth or AnchorKind.EGate)]);

    /// <summary>The booth or e-gate a body stepped into between two moments, the way it is passed: what makes it look at a passport.</summary>
    public static TerminalAnchor? IntoBooth(TerminalPlan plan, int level, Vector2 from, Vector2 to)
    {
        foreach (var a in BoothsOf(plan))
        {
            if (a.Level != level || a.At.DistanceSquaredTo(to) > 16) continue;
            Vector2 p = a.Frame.In(from), q = a.Frame.In(to);
            float x = TerminalFootprint.PassX(a);
            if (p.Y <= -a.D / 2 && q.Y > -a.D / 2 && q.Y < a.D / 2 && Math.Abs(q.X - x) <= TerminalFootprint.ArchHalf && Math.Abs(p.X - x) <= TerminalFootprint.ArchHalf + 0.6f) return a;
        }
        return null;
    }

    /// <summary>Whether somebody still has passport control before them on the way to a stand's gate, in a dock beyond it too.</summary>
    public static bool BorderAhead(TerminalPlan plan, int level, Vector2 at, string? stand)
    {
        if (stand == null || !plan.Zones.Exists(z => z.Kind == ZoneKind.PassportOut)) return false;
        bool abroad = plan.Gates.Find(g => g.Stand == stand) is { } gate ? gate.Side == Access.International
            : plan.Stations.Exists(s => s.Way.Abroad && s.Way.Stands.Contains(stand));
        if (!abroad) return false;
        int zone = plan.ZoneAt(level, at, patches: false);
        if (zone < 0) return true;
        var z = plan.Zones[zone];
        while (z.Access == Access.Staff && z.Parent >= 0) z = plan.Zones[z.Parent];
        if (z.Kind != ZoneKind.PassportOut) return z.Access != Access.International;
        TerminalAnchor? near = null;
        foreach (var a in BoothsOf(plan))
            if (a.Zone == z.Id && (near == null || a.At.DistanceSquaredTo(at) < near.At.DistanceSquaredTo(at))) near = a;
        return near != null && near.Frame.In(at).Y <= 0;
    }

    /// <summary>The way on through the terminal, in the words of the signs. <paramref name="border"/>: passport control is still ahead.</summary>
    public static string WayOn(PassengerNext next, string gate, string shown, string boarding, bool border) => next switch
    {
        PassengerNext.Security => $"Follow the signs to All gates, through Security{(border ? " and Passport control" : "")}.",
        PassengerNext.WaitForGate => $"{(border ? "Your flight leaves behind Passport control. " : "")}Watch the departures board: the gate shows at {shown}.",
        PassengerNext.GoToGate => $"Follow the signs to gate {gate}{(border ? ", through Passport control" : "")}. Boarding {boarding}.",
        _ => "",
    };

    // ---- counters --------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// What an anchor does for a passenger. Any counter before security sells and checks in, so a terminal with one desk has all of
    /// it there; bags need somebody behind the desk, and where a terminal has no check-in desk its ticket desk takes them.
    /// </summary>
    public static CounterService ServiceOf(TerminalPlan plan, TerminalAnchor a) => a.Kind switch
    {
        AnchorKind.Kiosk => CounterService.Tickets | CounterService.CheckIn,
        AnchorKind.Desk or AnchorKind.BagDrop => CounterService.Tickets | CounterService.CheckIn | CounterService.Bags,
        AnchorKind.TicketDesk => CounterService.Tickets | CounterService.CheckIn
            | (plan.Anchors.Exists(b => b.Kind is AnchorKind.Desk or AnchorKind.BagDrop) ? CounterService.None : CounterService.Bags),
        AnchorKind.GateDesk or AnchorKind.GateReader => CounterService.Gate,
        AnchorKind.InfoDesk => CounterService.Info,
        _ => CounterService.None,
    };

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TerminalPlan, TerminalAnchor[]> s_counters = new();

    /// <summary>How far before its front a counter is used from, and the slack to each side, metres.</summary>
    public const float FrontM = 1.5f, SideM = 0.35f;

    /// <summary>The counter a passenger stands at, the nearest one; null when none is at hand. <paramref name="slack"/>: more for a server's check.</summary>
    public static TerminalAnchor? CounterAt(TerminalPlan plan, int level, Vector2 at, float slack = 0)
    {
        // (asked every frame, and an airport has a thousand anchors)
        var counters = s_counters.GetValue(plan, static p => [.. p.Anchors.Where(a => ServiceOf(p, a) != CounterService.None)]);
        TerminalAnchor? best = null;
        float near = float.MaxValue;
        foreach (var a in counters)
        {
            if (a.Level != level) continue;
            var p = a.Frame.In(at);
            float side = Math.Max(0, Math.Abs(p.X) - a.W / 2), front = p.Y - a.D / 2;
            if (a.Kind is AnchorKind.GateReader or AnchorKind.GateDesk)
            {
                // from any side: one passes it on the way to the door
                float d = new Vector2(side, Math.Max(0, Math.Abs(p.Y) - a.D / 2)).Length();
                if (d <= 1.3f + slack && d < near) (best, near) = (a, d);
                continue;
            }
            if (front < -0.6f - slack || front > FrontM + slack || side > SideM + slack) continue;
            float far = Math.Abs(front) + side + Math.Abs(p.X) * 0.2f;
            if (far < near) (best, near) = (a, far);
        }
        return best;
    }

    // ---- things held -----------------------------------------------------------------------------------------------------------

    /// <summary>What security keeps: whatever shoots, cuts, burns or smokes, and what is loaded in it.</summary>
    public static bool IsWeapon(ItemId id) => s_weapons.Contains(id);

    private static readonly HashSet<ItemId> s_weapons =
    [
        .. Weapons.All.Select(w => w.Id), .. Weapons.All.Select(w => w.Ammo).Where(a => a != ItemId.None),
        ItemId.Sword, ItemId.FlareGun, ItemId.SmokeCanister, ItemId.FireworkBox, ItemId.BirthdayRocket,
    ];

    /// <summary>Whether a thing goes back to its owner now. Once it does it is <see cref="HeldThing.Due"/> until they have it.</summary>
    public static bool Returns(HeldThing h, PassengerPlace place, string airport, bool dead, bool travels)
    {
        if (h.Due) return true;
        bool back;
        if (dead || place == PassengerPlace.Away) back = true;
        else if (place == PassengerPlace.Landside) back = h.Kind == HeldKind.Weapons || h.Through || !travels || airport != h.Airport;
        else
        {
            if (place is PassengerPlace.Airside or PassengerPlace.Apron or PassengerPlace.Aboard) h.Through = true;
            back = false;
        }
        return h.Due = back;
    }
}
