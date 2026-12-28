using System.Globalization;
using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Vehicles;
using UnitSport.World;

namespace UnitSport.Airports.Passenger;

public partial class AirPassengers
{
    private const string GotFile = "user://passenger_got.json";
    private const int GotKept = 64;

    /// <summary>What the server keeps of this player, as last told.</summary>
    public PassengerRecord Record { get; private set; } = new();
    /// <summary>Where this player is, a quarter of a second old at most.</summary>
    public PassengerPlaces.Spot At { get; private set; }
    public PassengerNext Next { get; private set; }
    /// <summary>The last answer in words, for the screens.</summary>
    public string Word { get; private set; } = "";
    /// <summary>The record, an answer or what comes next changed.</summary>
    public event Action? Changed;

    private PassengerUi? _ui;
    // handed over, not answered yet; and what came back, so that nothing comes twice
    private readonly Dictionary<string, (HeldKind Kind, List<HeldStack> Stacks)> _handed = [];
    private List<string> _got = [];
    private double _look;
    private bool _down, _told, _print, _flies;
    // the last step in a terminal, to see it go through an arch
    private TerminalPlan? _stepIn;
    private (int Level, Vector2 At) _step;
    private PassengerPlace _was;

    private void ReadyClient()
    {
        if (!Bank.Scratch) JsonStore.Read(GotFile, json => _got = System.Text.Json.JsonSerializer.Deserialize<List<string>>(json) ?? []);
        AddChild(_ui = new PassengerUi(this) { Name = "PassengerUi" });
        AddChild(_travel = new PassengerTravelUi(this) { Name = "PassengerTravelUi" });
    }

    private void StepClient(double delta)
    {
        if (_me() is not { } p || !IsInstanceValid(p)) { _stepIn = null; return; }
        Walked(p);
        DrawBelts();
        StepBorder(delta);
        if ((_look -= delta) > 0) return;
        _look = 0.25;
        At = PassengerPlaces.Of(p);
        _bound = p.Sitting && Record.Step is not (PassengerStep.Flying or PassengerStep.Arrived) ? BoundFor(p) : null;
        bool down = p.KnockedOut;
        if (down && !_down && Record.Held.Count > 0) Request(PassengerAsk.Down);
        _down = down;
        Look(p);
    }

    /// <summary>Seconds a line stays to be read.</summary>
    private const double ReadSeconds = 2.6;
    /// <summary>The way on is still to be said.</summary>
    private bool _guide;
    private readonly PassengerNews _news = new();
    private double _wordUntil, _guidedAt = -ReadSeconds;

    /// <summary>What comes next, said once when it changes; and a word to who goes out to the aircraft without a pass read.</summary>
    private void Look(FootPlayer p)
    {
        if (At.Place is PassengerPlace.Apron or PassengerPlace.Aboard && _was == PassengerPlace.Airside && Record.Step < PassengerStep.Boarded)
            ItemController.Instance?.Toast(Record.HasPass ? "The gate has not read your boarding pass." : "You have no boarding pass. Nobody stops you.");
        if (At.Place != PassengerPlace.Unknown) _was = At.Place;
        var f = Flight;
        if (Record.Travels && Record.Step < PassengerStep.Flying && _news.Look(f, f == null ? null : PassengerPlaces.GateOf(Record.Airport, f, out _), AirportFlights.Now) is { } news)
        {
            GD.Print($"[passenger] told: {news}");
            Tell(news);
        }
        var next = Record.Travels && Record.Step != PassengerStep.Arrived && AirportFlights.Book(Record.Airport) == null ? Next
            : PassengerRules.Next(Record, f, At.Place, AtGate(f), p.Sitting && At.Place == PassengerPlace.Aboard, AirportFlights.Now);
        bool off = Record.Step == PassengerStep.Flying && !_flies;
        _flies = Record.Step == PassengerStep.Flying;
        bool changed = next != Next || !_told || off;
        var stop = StopOf();
        if (stop != _stop) { (_stopWas, _stop) = (_stop, stop); changed = true; }
        changed |= BusLook(p, next);
        // (told where it changes what is said)
        if (BorderLook(f) && next is PassengerNext.Security or PassengerNext.WaitForGate or PassengerNext.GoToGate) changed = true;
        if (next != Next) _checked = false;
        (Next, _told) = (next, true);
        if (changed) { _guide = true; Changed?.Invoke(); }
        // one line for both: an answer (what security keeps) is read before the way on is said
        if (!_guide || GameClock.Now < _wordUntil) return;
        _guide = false;
        if (!Record.Travels || next is PassengerNext.Missed || next == PassengerNext.Fly && !_flies) return;
        _guidedAt = GameClock.Now;
        ItemController.Instance?.Toast(_flies ? $"The doors are shut. {NextText}" : NextText);
        _checked = false;
    }

    public Flight? Flight => FlightOf(Record);

    private bool AtGate(Flight? f)
    {
        if (f == null || At.Plan is not { } plan || At.Airport != Record.Airport) return false;
        string? gate = PassengerPlaces.GateOf(Record.Airport, f, out _);
        foreach (var g in plan.Gates) if (g.Ref == gate && g.Door >= 0 && plan.Doors[g.Door] is var d && d.Level == At.Level && d.At.DistanceTo(At.At) < 25) return true;
        return false;
    }

    // ---- words -----------------------------------------------------------------------------------------------------------------

    /// <summary>What to do now, in the words of the signs and boards.</summary>
    public string NextText
    {
        get
        {
            var f = Flight;
            string gate = f == null ? "" : PassengerPlaces.GateOf(Record.Airport, f, out _) ?? "";
            string Local(FlightEventKind k) => f?.At(k) is { } at ? Clock(f, at) : "soon";
            return Next switch
            {
                PassengerNext.Ticket => "Get a ticket at a check-in desk, a kiosk or on the phone.",
                PassengerNext.CheckIn => "Check in at a desk, a kiosk or on the phone.",
                PassengerNext.Security or PassengerNext.WaitForGate or PassengerNext.GoToGate =>
                    (_checked ? "Your passport is checked. " : "") + PassengerRules.WayOn(Next, gate, Local(FlightEventKind.GateShown), Local(FlightEventKind.Boarding), _border),
                PassengerNext.WaitAtGate => $"This is your gate. Boarding is called at {Local(FlightEventKind.Boarding)}.",
                PassengerNext.ShowPass => $"Boarding: show your pass at the reader of gate {gate}.",
                PassengerNext.GoAboard or PassengerNext.GoOut when _busWord.Length > 0 => _busWord,
                PassengerNext.GoAboard => $"Go through the gate to the aircraft. Your seat is {Record.SeatName}.",
                PassengerNext.Sit => $"Find your seat, {Record.SeatName}: {(Record.SeatName.Length > 0 ? $"row {Record.SeatName[..^1]} from the front" : "any free one")}.",
                PassengerNext.Fly when Record.Step == PassengerStep.Flying => $"To {Record.City}{LandsText}.",
                PassengerNext.Fly => "Seated. Have a good flight.",
                PassengerNext.GoOut => ArrivalRules.Say(_stop, _stopWas, Record.City, BeltNumber),
                _ => "The gate has closed. Another ticket is free.",
            };
        }
    }

    /// <summary>A moment on the airport's wall clock: the timetable's own hour, moved by as much.</summary>
    private static string Clock(Flight f, DateTime at) => PassengerNews.Clock(f, at);

    private static string Say(PassengerAsk what, PassengerAnswer a, PassengerRecord r) => a switch
    {
        PassengerAnswer.Ok => what switch
        {
            PassengerAsk.Buy => $"Ticket: {r.Number} to {r.City}, {r.Time}.",
            PassengerAsk.CheckIn or PassengerAsk.AnotherSeat => $"Checked in: seat {r.SeatName}.",
            PassengerAsk.ReadPass => $"Welcome aboard. Seat {r.SeatName}.",
            PassengerAsk.GiveUp => "The ticket is given back.",
            PassengerAsk.NoGround => "This game has no ground at the destination: back at the airport you left from.",
            PassengerAsk.TakeBag => "",   // (what comes back is said as it comes)
            _ => "",
        },
        PassengerAnswer.NoFlight => "That flight is no longer on the board.",
        PassengerAnswer.SoldOut => "Sold out.",
        PassengerAnswer.GateClosed => "The gate has closed. Another ticket is free.",
        PassengerAnswer.NoTicket => "You have no ticket yet: a desk, a kiosk or the phone has one.",
        PassengerAnswer.NoPass => "You have a ticket but no boarding pass: check in first, on the phone too.",
        PassengerAnswer.NotBoarding => "Boarding has not been called yet.",
        PassengerAnswer.OtherGate => "Your flight leaves from another gate.",
        PassengerAnswer.NotHere => "There is no reader here.",
        PassengerAnswer.NoBag => "You wear no bag. Go on to security.",
        PassengerAnswer.Full => "No seat is left on that flight.",
        PassengerAnswer.Unproven => "Your identity is not confirmed yet: keep your bag for now.",
        PassengerAnswer.Cancelled => "The flight is cancelled. Another ticket is free.",
        PassengerAnswer.InFlight => "Not while you are under way: after the landing.",
        PassengerAnswer.NotFlying => "Only aboard a flight that is under way.",
        _ => "",
    };

    // ---- asking ----------------------------------------------------------------------------------------------------------------

    /// <param name="atCounter">Asked at a desk or a kiosk, which prints the pass.</param>
    public void Request(PassengerAsk what, string airport = "", string flight = "", bool atCounter = false)
    {
        if (atCounter) _print = true;
        if (!ToServer(MethodName.Ask, () => Serve(Self, what, airport, flight), (byte)what, airport, flight)) Tell("There is no connection to the server.");
    }

    private void Tell(string word)
    {
        Word = word;
        if (_ui is not { IsOpen: true } && word.Length > 0)
        {
            ItemController.Instance?.Toast(word);
            _wordUntil = GameClock.Now + ReadSeconds;
            if (GameClock.Now < _guidedAt + ReadSeconds) _guide = true;   // it took the place of the way on: that again after it
        }
        Changed?.Invoke();
    }

    private void TakeRecord(PassengerRecord r)
    {
        Record = r;
        _look = 0;
        Changed?.Invoke();
    }

    private void TakeAnswer(PassengerAsk what, PassengerAnswer answer)
    {
        if (what is PassengerAsk.Down or PassengerAsk.Landed) return;
        if (what == PassengerAsk.NoGround && answer != PassengerAnswer.Ok) _noGround = false;
        if (answer == PassengerAnswer.Ok && _print && what is PassengerAsk.CheckIn or PassengerAsk.AnotherSeat && answer == PassengerAnswer.Ok) Print();
        if (what != PassengerAsk.Buy) _print = false;
        Tell(Say(what, answer, Record));
    }

    /// <summary>A pass on paper in the pack, in place of an older one.</summary>
    private void Print()
    {
        if (_pack is not { InMatch: false } pack || ItemController.Instance is not { } items) return;
        string gate = Flight is { } f ? PassengerPlaces.GateOf(Record.Airport, f, out _) ?? "" : "";
        using (pack.Batch())
        {
            for (int i = 0; i < pack.Capacity; i++) if (pack[i].Id == ItemId.BoardingPass) pack.TakeFrom(i, 1);
            items.Give(new ItemStack(ItemId.BoardingPass, 1, string.Join('|', Record.Number, Record.City, Record.Time, gate, Record.SeatName).Replace("||", "| |")));
        }
    }

    /// <summary>What is printed on a pass, with the time and the gate that count now.</summary>
    public static string PassText(string? data)
    {
        var f = Instance is { Record.Travels: true } me ? me.Flight : null;
        return PassengerNews.ReadPass(data, f, f == null ? null : PassengerPlaces.GateOf(Instance!.Record.Airport, f, out _), AirportFlights.Now);
    }

    // ---- at hand ---------------------------------------------------------------------------------------------------------------

    private (TerminalBuilding Building, TerminalAnchor Anchor, CounterService Does)? AtHand(FootPlayer p)
    {
        if (AirportTerminals.Instance?.At(p.GlobalPosition) is not var (_, building)) return null;
        var plan = building.Shape.Plan;
        var q = building.ToLocal(p.GlobalPosition);
        if (PassengerRules.CounterAt(plan, AirportTerminals.LevelAt(plan, q.Y), new Vector2(q.X, q.Z)) is not { } a) return null;
        var does = PassengerRules.ServiceOf(plan, a);
        // (a gate has nothing to say to who does not travel, nor to whose pass it has read)
        return does == CounterService.Gate && (!Record.Travels || Record.Step == PassengerStep.Boarded) ? null : (building, a, does);
    }

    /// <summary>E at a desk, a kiosk or a gate's reader (pad Y; VR: reach out and grip).</summary>
    public static bool TryInteract(FootPlayer p)
    {
        if (Instance is not { _ui: { } ui } me) return false;
        if (me.BagAtHand(p) != null) { me.Request(PassengerAsk.TakeBag); return true; }
        if (me.AtHand(p) is not var (building, anchor, does)) return false;
        if (does == CounterService.Gate) me.Request(PassengerAsk.ReadPass);
        else ui.Open(p, building, anchor, does);
        return true;
    }

    public static Interaction? InteractionFor(FootPlayer p)
    {
        if (Instance is not { _ui: { } } me) return null;
        if (me.BagAtHand(p) is { } mine) return new Interaction(InputHints.Prompt(PlayerInput.InteractMount, "Take your bag"), Outline.Box(mine, new Transform3D(Basis.Identity, new Vector3(0, 0.2f, 0)), new Vector3(0.5f, 0.45f, 0.6f)));
        if (me.AtHand(p) is not var (building, a, does)) return null;
        if (does == CounterService.Info) TalkOf(building.Shape.Plan, a);   // (ready by the time one asks)
        string what = does == CounterService.Gate ? "Show the boarding pass" : does == CounterService.Info ? "Ask the way" : me.Record switch
        {
            { Travels: false } => "Flights and tickets",
            { HasPass: false } => "Check in",
            _ => (does & CounterService.Bags) != 0 && !me.Record.BagDropped ? "Boarding pass and bags" : "Boarding pass",
        };
        float high = a.Kind == AnchorKind.Kiosk ? 1.5f : 1.1f;
        var at = AirportTerminals.At3(building.Shape.Plan, a.Level, a.At);
        return new Interaction(InputHints.Prompt(PlayerInput.InteractMount, what),
            Outline.Box(building, new Transform3D(new Basis(new Vector3(a.Frame.AxisX.X, 0, a.Frame.AxisX.Y), Vector3.Up, new Vector3(a.Frame.AxisZ.X, 0, a.Frame.AxisZ.Y)),
                at + new Vector3(0, a.Y + high / 2, 0)), new Vector3(a.W, high, a.D)));
    }

    /// <summary>
    /// The seat asked for in an airport's aircraft: the pass's own when one stands at its row. True when that was answered here,
    /// with a word.
    /// </summary>
    public static bool SeatAt(FootPlayer p, ref int seat)
    {
        if (!PassengerPlaces.AboardAircraft(p.DeckOn)) return false;
        if (Instance is not { } me) return false;
        if (TransitService.Instance?.IsTransit(p.DeckOn) != true) { PassengerService.Say("One moment."); return true; }
        if (PassengerPlaces.CabinOf(p.DeckOn) is not var (crowd, seats)) return false;
        if (seat < SeatPlan.First) { PassengerService.Say("That is the crew's place."); return true; }
        var r = me._me() == p ? me.Record : me.Authority ? me.RecordOf(p) : new PassengerRecord();
        int row = seats.Row(seat);
        // (on the way no airport has the flight: the pass is still for the seat in it)
        if (r.HasPass && (r.Step == PassengerStep.Flying || PassengerPlaces.FlightOf(p.DeckOn) is var (_, flight, _) && r.Flight == flight.Id) && seats.Has(r.Seat))
        {
            int own = seats.Row(r.Seat);
            if (own == row) { seat = r.Seat; return false; }
            PassengerService.Say($"Your seat is {r.SeatName}: {Math.Abs(own - row)} row{(Math.Abs(own - row) == 1 ? "" : "s")} further {(own < row ? "forward" : "back")}.");
            return true;
        }
        // no pass for this flight: any seat of the row that is nobody's
        int first = SeatPlan.First + row * seats.Across, from = Random.Shared.Next(seats.Across);
        for (int k = 0; k < seats.Across; k++)
            if (first + (from + k) % seats.Across is var s && !crowd.Has(s)) { seat = s; return false; }
        PassengerService.Say("This row is full.");
        return true;
    }

    /// <summary>What E at a seat says aboard an airport's aircraft; null elsewhere.</summary>
    public static string? SeatHint(FootPlayer p, int seat)
    {
        if (!PassengerPlaces.AboardAircraft(p.DeckOn) || Instance is not { Record: { HasPass: true } r }) return null;
        if (p.DeckOn != s_hintDeck || GameClock.Now > s_hintUntil) (s_hintDeck, s_hint, s_hintUntil) = (p.DeckOn, PassengerPlaces.FlightOf(p.DeckOn), GameClock.Now + 1);
        return s_hint is var (_, flight, seats) && flight.Id == r.Flight && seats.Row(seat) == seats.Row(r.Seat) ? $"Sit in your seat, {r.SeatName}" : null;
    }

    private static string s_hintDeck = "";
    private static double s_hintUntil;
    private static (string Airport, Flight Flight, SeatPlan Seats)? s_hint;

    // ---- things handed over and given back -------------------------------------------------------------------------------------

    /// <summary>Whether this step went through the arch of a lane, from the street's side: the scanner looks.</summary>
    private void Walked(FootPlayer p)
    {
        if (p.Aboard || AirportTerminals.Instance?.At(p.GlobalPosition) is not var (_, building)) { _stepIn = null; return; }
        var plan = building.Shape.Plan;
        var q = building.ToLocal(p.GlobalPosition);
        var to = (Level: AirportTerminals.LevelAt(plan, q.Y), At: new Vector2(q.X, q.Z));
        if (_stepIn == plan && _step.Level == to.Level && _step.At != to.At && _step.At.DistanceSquaredTo(to.At) < 4
            && PassengerRules.ThroughArch(plan, to.Level, _step.At, to.At) != null) Scan(building);
        (_stepIn, _step) = (plan, to);
    }

    private void Scan(TerminalBuilding building)
    {
        if (_pack is not { InMatch: false } pack) return;
        var found = new List<HeldStack>();
        for (int i = 0; i < pack.Capacity; i++) if (!pack[i].IsEmpty && PassengerRules.IsWeapon(pack[i].Id)) found.Add(Held(pack[i]));
        if (found.Count > 0) HandOver(HeldKind.Weapons, found);
    }

    private static HeldStack Held(ItemStack s) => new(s.Id.ToString(), s.Count, s.Data);

    /// <summary>The bag one wears and what is in the rows it adds, to the desk.</summary>
    public void DropBag()
    {
        if (_pack is not { InMatch: false } pack || pack.Bag.IsEmpty) { Tell(Say(PassengerAsk.GiveUp, PassengerAnswer.NoBag, Record)); return; }
        var all = new List<HeldStack> { Held(pack.Bag) };
        for (int i = Inventory.HotbarSize + Inventory.BasePack; i < pack.Capacity; i++) if (!pack[i].IsEmpty) all.Add(Held(pack[i]));
        HandOver(HeldKind.Bag, all);
    }

    /// <summary>Asked of the server first: nothing leaves the pack before it says it has it.</summary>
    private void HandOver(HeldKind kind, List<HeldStack> stacks)
    {
        foreach (var h in _handed.Values) if (h.Kind == kind) return;
        string token = Guid.NewGuid().ToString("N"), airport = At.Airport, text = Pack(stacks);
        _handed[token] = (kind, stacks);
        if (!ToServer(MethodName.Hand, () => ServeHand(Self, token, kind, airport, text), token, (byte)kind, airport, text)) _handed.Remove(token);
    }

    private void TakeKept(string token, bool kept)
    {
        if (!_handed.Remove(token, out var h)) return;
        bool bag = h.Kind == HeldKind.Bag;
        if (!kept)
        {
            Tell(bag ? Say(PassengerAsk.GiveUp, PassengerAnswer.Unproven, Record) : "The scanner beeps, but you may keep what you carry.");
            return;
        }
        var missing = new List<HeldStack>();
        if (_pack is { } pack)
            using (pack.Batch())
                // the bag last: it comes off once its rows are empty
                foreach (var s in bag ? h.Stacks.Skip(1).Append(h.Stacks[0]) : h.Stacks)
                {
                    int left = TakeOut(pack, s, bag && s == h.Stacks[0]);
                    if (left > 0) missing.Add(s with { Count = left });
                }
        if (missing.Count > 0)
        {
            // gone meanwhile: the server keeps only what it was given
            var rest = new List<HeldStack>();
            foreach (var s in h.Stacks)
            {
                int gone = missing.Find(m => m.Item == s.Item && m.Data == s.Data && m.Count <= s.Count) is { } m && missing.Remove(m) ? m.Count : 0;
                if (s.Count > gone) rest.Add(s with { Count = s.Count - gone });
            }
            Answer(token, rest);
        }
        Tell(bag ? "Your bag is dropped off. It comes back when you leave the airport." : $"The scanner beeps. Security keeps {Names(h.Stacks)} until you leave.");
    }

    /// <summary>Takes a stack out of the pack wherever it is by now; how many were not found.</summary>
    private static int TakeOut(Inventory pack, HeldStack s, bool worn)
    {
        var id = Enum.Parse<ItemId>(s.Item);
        if (worn) return pack.Bag.Id == id && !pack.TakeFrom(Inventory.BagSlot, 1).IsEmpty ? 0 : s.Count;
        int left = s.Count;
        for (int i = pack.Capacity - 1; i >= 0 && left > 0; i--)
            if (pack[i].Id == id && pack[i].Data == s.Data) left -= pack.TakeFrom(i, left).Count;
        return left;
    }

    private static string Names(List<HeldStack> stacks)
    {
        var names = stacks.Select(s => ItemDefs.Get(Enum.Parse<ItemId>(s.Item))?.Name.ToLowerInvariant() ?? "it").Distinct().ToList();
        return names.Count switch { 0 => "nothing", 1 => $"your {names[0]}", <= 3 => $"your {string.Join(", ", names[..^1])} and {names[^1]}", _ => $"your {names[0]}, {names[1]} and {names.Count - 2} more things" };
    }

    private void Answer(string token, List<HeldStack> missing)
    {
        string text = Pack(missing);
        ToServer(MethodName.Got, () => ServeGot(Self, token, text), token, text);
    }

    /// <summary>The server gives something back; asked again until it is told it came.</summary>
    private void TakeBack(string token, HeldKind kind, List<HeldStack> stacks)
    {
        if (_got.Contains(token)) { Answer(token, []); return; }
        // (a match's pack is a borrowed one, and somebody lying on the ground would lose it again)
        if (_pack is not { InMatch: false } pack || _me() is not { KnockedOut: false, Downed: false } || ItemController.Instance is not { } items) return;
        var left = new List<HeldStack>();
        using (pack.Batch())
            foreach (var s in stacks)
            {
                var stack = new ItemStack(Enum.Parse<ItemId>(s.Item), s.Count, s.Data);
                // (a gun of that number that never left: a game that ended between two words)
                if (Guns.IsGun(stack.Id) && s.Data != null && Has(pack, stack)) continue;
                if (kind == HeldKind.Bag && pack.Bag.IsEmpty && Inventory.IsBag(stack) && Wear(pack, stack)) continue;
                int over = items.Give(stack);
                if (over > 0) left.Add(s with { Count = over });
            }
        if (left.Count == 0)
        {
            _got.Add(token);
            if (_got.Count > GotKept) _got.RemoveRange(0, _got.Count - GotKept);
            if (!Bank.Scratch) JsonStore.SaveAsync(GotFile, _got);
        }
        Answer(token, left);
        Tell(kind == HeldKind.Bag ? "Your bag is back." : $"Security gives back {Names(stacks)}.");
    }

    private static bool Has(Inventory pack, ItemStack s)
    {
        for (int i = 0; i < pack.Capacity; i++) if (pack[i].Id == s.Id && pack[i].Data == s.Data) return true;
        return false;
    }

    /// <summary>On the back again, through a free slot; false when there is none.</summary>
    private static bool Wear(Inventory pack, ItemStack bag)
    {
        if (pack.Room(bag.Id, bag.Data) < 1) return false;
        pack.Add(bag);
        for (int i = pack.Capacity - 1; i >= 0; i--) if (pack[i].Id == bag.Id && pack[i].Data == bag.Data) return pack.WearBag(i) || true;
        return true;
    }

    // ---- heard -----------------------------------------------------------------------------------------------------------------

    private void PlayHeard(byte sound, string terminal, int anchor)
    {
        if (_server || AirportTerminals.Instance?.Standing.GetValueOrDefault(terminal) is not { } building) return;
        var plan = building.Shape.Plan;
        if (anchor < 0 || anchor >= plan.Anchors.Count) return;
        var at = plan.Anchors[anchor];
        PassengerSounds.Play(building, AirportTerminals.At3(plan, at.Level, at.At) + Vector3.Up * 1.4f,
            sound switch { 0 => PassengerSounds.Alarm, 1 => PassengerSounds.Read, _ => PassengerSounds.Refused });
        if (sound == 0 && at.Kind == AnchorKind.Lane) ArchLamp.Light(building, at, AirportTerminals.At3(plan, at.Level, at.At));
        LastHeard = (sound, terminal, anchor);
    }

    /// <summary>For the checks: the last sound that came.</summary>
    public (byte Sound, string Terminal, int Anchor)? LastHeard { get; private set; }
}
