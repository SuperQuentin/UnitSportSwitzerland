using Godot;
using UnitSport.Adventure;
using UnitSport.Adventure.Alcohol;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Player;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// What goes on inside the hotel and hostel (#2342, phase 2, <c>docs/notes/occasions/festival-furcon.md</c> "Insides"): the suit's heat, the
/// lounges' stamp, the meal windows at the dining hall's tables and the bar's free drinks. The authority (the dedicated server, offline the
/// client) judges once a second from where each adventuring peer stands (<see cref="FurconInteriors.Where"/>) and what the pure rules
/// (<see cref="SuitHeatRules"/>, <see cref="MealRules"/>, <see cref="DrinkRules"/>) say. Nothing goes on the wire per frame: a peer is told its
/// heat only when its tenth changes (<c>TellHeat</c>, one int to the owner), a meal as one message, a drink as one request and one answer.
/// </summary>
public partial class FurconService
{
    /// <summary>The body of a peer (player or server-run bot); set by the world.</summary>
    public Func<long, FootPlayer?>? BodyOf { get; set; }

    /// <summary>Client (and offline): a line for the player's toast.</summary>
    public Action<string>? Toast { get; set; }

    /// <summary>How long a peer must rest in a lounge (cool, in a suit) before the lounge's stamp, game seconds.</summary>
    public const double RestForStamp = 20;

    /// <summary>How long a peer must sit at the dining hall's table in a meal window before the meal, game seconds.</summary>
    public const double SitForMeal = 6;

    private readonly Dictionary<long, float> _heat = [];
    private readonly Dictionary<long, int> _told = [];
    private readonly Dictionary<long, double> _lastDrink = [];
    private readonly Dictionary<long, double> _rest = [];
    private readonly Dictionary<long, double> _sat = [];
    private readonly HashSet<string> _stamped = new(StringComparer.Ordinal);
    private double _nextInside, _lastInside;

    /// <summary>Authority: the stamps given (checks).</summary>
    public int LoungeStamps { get; private set; }

    /// <summary>Authority: the meals given (checks).</summary>
    public int Meals { get; private set; }

    /// <summary>Authority: the drinks served (checks).</summary>
    public int Drinks { get; private set; }

    // ---- the authority's tick ----------------------------------------------------------------------

    private void InsideTick(double now)
    {
        if (now < _nextInside) return;
        double dt = _lastInside == 0 ? 1 : Math.Min(now - _lastInside, 5);
        _lastInside = now;
        _nextInside = now + 1.0;
        InsideStep(dt);
    }

    /// <summary>Authority: one judging of every adventuring peer's heat, rest and meal over <paramref name="dt"/> seconds (the tick's body; checks step it by hand).</summary>
    public void InsideStep(double dt)
    {
        if (!Authority) return;
        if (Running == null || !State.On) { if (_heat.Count > 0) ResetInside(); if (_soaked.Count > 0 || _run != null) ResetOutside(); ResetStage(); DenStep(); return; }
        double hour = (Hour ?? _festivals.Hour)();
        bool daytime = SuitHeatRules.IsDaytime(hour);
        // visitors and the convention's own bots (a bot's heat is judged as a visitor's; it takes no stamp)
        foreach (long peer in _adventure.Peers.Concat(_botIds).ToArray())
        {
            if (!_adventure.Active(peer) && !_botIds.Contains(peer) || BodyOf?.Invoke(peer) is not { } body || !GodotObject.IsInstanceValid(body)) continue;
            var inside = FurconInteriors.Where(peer);
            bool onSite = Site is { } site && PosOf(peer) is { } at && site.DistanceTo(at) <= site.RadiusM;
            bool suit = !string.IsNullOrEmpty(body.FursuitCode);
            bool seated = body.PoseKind == FootPlayer.PoseSit;
            bool inLounge = inside is { } i && i.Room.Type == RoomType.FurLounge;
            var ctx = new SuitContext(suit, onSite, Outdoors: inside == null && IsOutdoors(peer), daytime, Dancing: body.DanceId != 0,
                SeatedInLounge: seated && inLounge, FanNear: inLounge && inside is { } w && FurconInteriors.FanNear(w));
            float heat = SuitHeatRules.Step(_heat.GetValueOrDefault(peer), ctx, (float)dt);
            if (heat > 0 || _heat.ContainsKey(peer)) _heat[peer] = heat;
            int tenths = SuitHeatRules.Tenths(heat);
            if (_told.GetValueOrDefault(peer) != tenths) { _told[peer] = tenths; SendHeat(peer, tenths); }

            // the lounge: resting in a suit, cool, during a lounge window
            if (ctx.SeatedInLounge && suit && !body.Bot && SuitHeatRules.IsCool(tenths) && LoungeWindow(inside!.Value) is { } win)
            {
                double rest = _rest[peer] = _rest.GetValueOrDefault(peer) + dt;
                if (rest >= RestForStamp && _stamped.Add($"{peer}|lounge|{win.Key}"))
                {
                    int got = _festivals.Award(peer, FurconBrand.Id, 5, "lounge", FestivalCatalog.FurconLoungeGame);
                    LoungeStamps++;
                    GD.Print($"[furcon] lounge stamp for peer {peer} ({win.Key}): +{got}");
                    Say(peer, got > 0 ? "A cool rest in the lounge: Batzen for the stamp." : "A cool rest in the lounge.");
                }
            }
            else _rest.Remove(peer);

            // the meal: sitting at a table of the dining hall in a meal window
            if (seated && !body.Bot && inside is { } d && d.Room.Type == RoomType.ConDining && MealRules.Window(State.Now) != null)
            {
                double sat = _sat[peer] = _sat.GetValueOrDefault(peer) + dt;
                if (sat >= SitForMeal) Eat(peer);
            }
            else _sat.Remove(peer);
        }
        OutsideStep(dt);
        StageStep(dt);
        DenStep();
    }

    private bool IsOutdoors(long peer) => InteriorManager.Instance?.SpaceOf(peer) is not { Length: > 0 };

    private ProgrammeItem? LoungeWindow(InsideAt at)
    {
        string activity = at.Layout.Type == BuildingType.ConHostel ? FurconActivity.LoungeHostel : FurconActivity.LoungeHotel;
        return State.Now.FirstOrDefault(i => i.Activity == activity);
    }

    private void ResetInside()
    {
        foreach (long peer in _told.Keys.ToArray()) if (_told[peer] != 0) SendHeat(peer, 0);
        _heat.Clear();
        _told.Clear();
        _rest.Clear();
        _sat.Clear();
    }

    /// <summary>Authority: a peer's suit heat now, 0..1 (checks).</summary>
    public float HeatOf(long peer) => _heat.GetValueOrDefault(peer);

    /// <summary>Authority: sets a peer's heat (checks and the tests of the net tier use it to start from hot).</summary>
    public void SetHeat(long peer, float heat)
    {
        _heat[peer] = Math.Clamp(heat, 0f, 1f);
        _told.Remove(peer);
    }

    /// <summary>Whether a point is inside the hotel's dining hall or the hostel's canteen, once that building's plan has registered it: its tables are restaurant tables.</summary>
    public bool InDining(GlobalPos at) => InRoomOf(FurconPlace.Dining, at) || InRoomOf(FurconPlace.HostelCanteen, at);

    private bool InRoomOf(string place, GlobalPos at) =>
        _registered.TryGetValue(place, out var spot) && spot.Interior != null && spot.At.HorizontalDistanceTo(at) <= Math.Max(spot.Radius, 1);

    /// <summary><see cref="InDining(GlobalPos)"/> for an LV95 point (the fondue's tables are named by one).</summary>
    public bool InDining(double e, double n) => InDining(GlobalPos.FromLv95(e, n, 0));

    /// <summary>A pot (fondue, raclette) may be set on a dining table only on the programme's pot evenings.</summary>
    public bool PotTableAt(GlobalPos at) => InDining(at) && State.Now.Any(MealRules.IsPotEvening);

    // ---- meals -------------------------------------------------------------------------------------

    /// <summary>
    /// Authority: serves the meal of the window running now to a peer sitting in the dining hall or the hostel's canteen: the <c>meal</c> stamp and the fed buff,
    /// once per peer and window. Null when served, else why not. Bots may call it too (no stamp for them, the buff on their body).
    /// </summary>
    public string? Eat(long peer)
    {
        if (!Authority) return "Not here.";
        if (MealRules.Window(State.Now) is not { } win) return "No meal is served now.";
        if (BodyOf?.Invoke(peer) is not { } body) return "No one there.";
        if (FurconInteriors.Where(peer) is not { } at || at.Room.Type != RoomType.ConDining || body.PoseKind != FootPlayer.PoseSit)
            return "Sit down at a table of the dining hall or the canteen.";
        if (!_stamped.Add($"{peer}|meal|{win.Key}")) return "You have had this one.";
        int got = body.Bot ? 0 : _festivals.Award(peer, FurconBrand.Id, MealRules.Batzen, "meal", FestivalCatalog.FurconMealGame);
        Meals++;
        string dish = MealRules.Dish(win, State.Halloween);
        GD.Print($"[furcon] peer {peer} has {dish} (+{got})");
        if (_networked && peer > 0 && Multiplayer.GetPeers().Contains((int)peer)) RpcId(peer, MethodName.TellMeal, MealRules.FedSeconds, dish);
        else if (!_networked && peer == AdventureService.LocalPeer) TellMeal(MealRules.FedSeconds, dish);
        else body.BuffStamina(StaminaBuff.Fed, MealRules.FedSeconds);   // a bot's body is on this server
        return null;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TellMeal(float seconds, string dish)
    {
        if (BodyOf?.Invoke(_networked ? Multiplayer.GetUniqueId() : AdventureService.LocalPeer) is { } me) me.BuffStamina(StaminaBuff.Fed, seconds);
        Toast?.Invoke($"You enjoy {dish}.");
    }

    // ---- the bar -----------------------------------------------------------------------------------

    /// <summary>
    /// Authority: serves drink <paramref name="kind"/> (an index of <see cref="DrinkRules.Menu"/>, the alcohol-free ones first) to a peer at the bar
    /// counter, free, one per 20 minutes, during a bar window. Null when served, else why not (the same words a player reads). A bot is served
    /// alcohol-free only. The alcoholic ones go through the alcohol system (<see cref="AlcoholService.ServeDrink"/>).
    /// </summary>
    public string? ServeDrink(long peer, int kind)
    {
        if (!Authority) return "Not here.";
        if (!_adventure.Active(peer) && BodyOf?.Invoke(peer) is not { Bot: true }) return "No adventuring now.";
        bool bot = BodyOf?.Invoke(peer)?.Bot == true;
        bool open = State.Now.Any(i => i.Activity == FurconActivity.Bar);
        bool atBar = FurconInteriors.Where(peer) is { } at && FurconInteriors.AtBar(at, DrinkRules.Reach);
        double now = GameClock.Now;
        string? why = DrinkRules.Refusal(kind, bot, open, atBar, now, _lastDrink.TryGetValue(peer, out double last) ? last : double.NegativeInfinity);
        if (why != null) { AnswerBar(peer, -1, why); return why; }
        var drink = DrinkRules.Menu[kind];
        _lastDrink[peer] = now;
        Drinks++;
        if (drink.Alcoholic) AlcoholService.Instance?.ServeDrink(peer, drink.Ml, drink.Abv, fed: false, "bar");
        GD.Print($"[furcon] peer {peer} is served {drink.Name}{(drink.Alcoholic ? $" ({drink.Abv:P0})" : "")}");
        Say(peer, $"{drink.Name}: {drink.Blurb}");
        AnswerBar(peer, kind, DrinkRules.Served(kind));
        return null;
    }

    /// <summary>Seconds until a peer may have the next free drink (0 now); authority.</summary>
    public double DrinkWait(long peer) => _lastDrink.TryGetValue(peer, out double last) ? Math.Max(0, last + DrinkRules.CooldownSeconds - GameClock.Now) : 0;

    /// <summary>Client: asks for drink <paramref name="kind"/> at the bar; the answer is a toast.</summary>
    public void AskDrink(int kind)
    {
        if (Authority) { if (ServeDrink(AdventureService.LocalPeer, kind) is { } why) Toast?.Invoke(why); return; }
        RpcId(1, MethodName.AskDrinkRpc, kind);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskDrinkRpc(int kind)
    {
        if (!Authority) return;
        long peer = Multiplayer.GetRemoteSenderId();
        if (ServeDrink(peer, kind) is { } why) Say(peer, why);
    }

    // ---- to the owner ------------------------------------------------------------------------------

    private void Say(long peer, string text)
    {
        if (_networked && peer > 0 && Multiplayer.MultiplayerPeer != null && Multiplayer.GetPeers().Contains((int)peer)) RpcId(peer, MethodName.TellText, text);
        else if (!_networked && peer == AdventureService.LocalPeer) Toast?.Invoke(text);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TellText(string text)
    {
        if (text.Length is 0 or > 200) return;
        Toast?.Invoke(text);
    }

    // ---- the suit's heat, as the owner has it ------------------------------------------------------

    /// <summary>The local player's suit heat in tenths (0 cool .. 10 hot), as the authority last told (or worked out offline).</summary>
    public int MyTenths { get; private set; }

    /// <summary>Raised when <see cref="MyTenths"/> changes.</summary>
    public event Action? HeatChanged;

    /// <summary>The message count of heat changes received (checks).</summary>
    public int HeatMessages { get; private set; }

    private void SendHeat(long peer, int tenths)
    {
        if (_networked && peer > 0 && Multiplayer.MultiplayerPeer != null && Multiplayer.GetPeers().Contains((int)peer)) RpcId(peer, MethodName.TellHeat, tenths);
        else if (!_networked && peer == AdventureService.LocalPeer) TellHeat(tenths);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TellHeat(int tenths)
    {
        tenths = Math.Clamp(tenths, 0, 10);
        HeatMessages++;
        if (tenths == MyTenths) return;
        MyTenths = tenths;
        HeatChanged?.Invoke();
    }
}
