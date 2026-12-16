using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Items;

namespace UnitSport.Adventure.Errands;

/// <summary>
/// <c>--reliefnet A|B</c> with <c>--connect</c> (driven by <c>tools/reliefnetcheck.sh</c>, #2394): a dedicated server and two
/// clients on the real tiles with the train lines (<c>--transit-dir</c>), the traffic and its trains on both clients. What each
/// reads is what reached it from the other, the remote peer:
/// <list type="number">
/// <item>A walks to the nearest station master with a relief card and takes it: the server holds the trip for A (the hold
/// reaches A, the card runs, the cab would offer it to A alone);</item>
/// <item>B, beside A, gets the hold: its traffic runs no AI copy of the held trip, and the same station master's card on B is
/// another trip;</item>
/// <item>A gives the card up: the hold goes on both peers, and the trip is the AI's again.</item>
/// </list>
/// </summary>
public partial class ReliefNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--reliefnet");

    public ReliefNetProbe(ItemController items) : base(items, "reliefnet", "RN", "reliefnet_") { }
    public ReliefNetProbe() : this(null!) { }

    private static ErrandService Svc => ErrandService.Instance!;
    private static AdventureService Adventure => AdventureService.Instance!;
    private QuestsProgress Quests => Adventure.Mine.Get(QuestsProgress.Section);

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (!await Joined(300, () => ErrandService.Instance != null && AdventureService.Instance != null && GiverHost.Current.Count > 0
            && World.TrainService.Instance != null)) return;
        // the cards read the timetable's clock: the server's, once synced (an unsynced clock names another trip)
        Expect(await Until(() => UnitSport.Net.ClockSync.Synced, 60), "the clock synced with the server");
        await Until(() => Me!.Down == 0 && !Me.KnockedOut, 60);
        Expect(await Until(() => Adventure.Mine.Ids.Contains(QuestsProgress.Section.Id), 60), "this player's progress reached it");
        if (_role == "A") await A(); else await B();
        await Finish(6.0);
    }

    /// <summary>The station masters within 3 km, nearest first.</summary>
    private List<Giver> Stations()
    {
        var near = new List<Giver>();
        GiverHost.Current.Near(Me!.Global, 3000, near);
        var at = Me.Global;
        return near.Where(g => g.Kind == GiverKind.StationMaster).OrderBy(g => g.Pos.HorizontalDistanceTo(at)).ToList();
    }

    private async Task A()
    {
        for (int i = 0; i < 40 && !await Heard("B", "ready", 3); i++) Say("ready");
        Expect(Stations().Count > 0, $"a station master within 3 km ({GiverHost.Current.Count} givers)");
        // the soonest card at the nearest station master that has one (a quiet quarter of an hour may have none)
        Giver? giver = null;
        Offer? card = null;
        await Until(() =>
        {
            foreach (var g in Stations())
                if (Svc.CardsOf(g).FirstOrDefault(c => c.Template == CardTemplate.ReliefDriver) is { } c) { (giver, card) = (g, c); return true; }
            return false;
        }, 900);
        Expect(card?.Trip != null, "a station master has a relief card");
        if (card?.Trip == null) return;
        var trip = card!.Trip!;
        GD.Print($"{Log} card {card.Id}: {card.Quest.Title}, from {Relief.Platform(trip)} to {trip.UntilName}, {Svc.Source.ReliefCard(giver!, card.Day, World.Traffic.BusClock())?.Id == card.Id}");
        Say($"card {giver!.Id} {trip.Line} {trip.Trip}");
        await Jump(giver.Pos);
        await Seconds(1.5);
        Svc.AskAccept(giver.Id, card.Id);
        Expect(await Until(() => Quests.Active.ContainsKey(card.Id), 20), "the server gave A the relief card");
        Expect(await Until(() => World.TrainService.ReservationOf(trip.Line, trip.Trip) is { Taken: false } r && r.Card == card.Id, 20),
            "the hold on its trip reached A");
        Expect(World.TrainService.ReservedHere(trip.Line, trip.Trip), "held for A, not taken yet");
        Expect(card.Quest.Steps[0].Target is AreaTarget { Name.Length: > 0 }, "the tracker points to the platform");
        Say("held");
        Expect(await Heard("B", "seen", 120), "B saw the hold");
        Adventure.AskAbandon(card.Id);
        Expect(await Until(() => !Quests.Active.ContainsKey(card.Id), 20), "the card given up");
        Expect(await Until(() => World.TrainService.ReservationOf(trip.Line, trip.Trip) == null, 20), "the hold went with it");
        Say("freed");
        Expect(await Heard("B", "gone", 60), "B saw the hold go");
    }

    private async Task B()
    {
        for (int i = 0; i < 60 && !await Heard("A", "ready", 3); i++) Say("ready");
        string said = (await HeardStarting("A", "card ", 960)) ?? "";
        var parts = said.Split(' ');
        bool named = parts.Length == 4 && int.TryParse(parts[2], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out _)
            && long.TryParse(parts[3], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out _);
        Expect(named, $"A named its card ({said})");
        if (!named) return;
        string giverId = parts[1];
        int line = int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture);
        long trip = long.Parse(parts[3], System.Globalization.CultureInfo.InvariantCulture);
        Expect(await Heard("A", "held", 120), "A took the card");
        Expect(await Until(() => World.TrainService.ReservationOf(line, trip) is { } r && r.Peer != Multiplayer.GetUniqueId(), 20),
            "the hold reached B, A's");
        Expect(!World.TrainService.ReservedHere(line, trip), "not B's to take");
        // the AI copy: never running while held (watched for 10 s; the traffic drops it at once)
        bool ran = false;
        var traffic = World.Traffic.Current;
        Expect(traffic is { TrainLinesMapped: true }, $"B's traffic maps the train lines ({(traffic == null ? "none" : traffic.TrainLinesMapped ? "mapped" : "not mapped")})");
        for (int i = 0; i < 50; i++)
        {
            if (traffic?.AiRuns(line, trip) == true) ran = true;
            await Seconds(0.2);
        }
        Expect(!ran, "no AI copy of the held trip runs on B");
        // the same station master's card on B is not the held trip
        if (GiverHost.Current.Resolve(giverId) is { } giver)
            Expect(Svc.CardsOf(giver).All(c => c.Trip is not { } t || t.Line != line || t.Trip != trip), "the station master offers B another trip");
        Say("seen");
        Expect(await Heard("A", "freed", 120), "A gave the card up");
        Expect(await Until(() => World.TrainService.ReservationOf(line, trip) == null && !World.TrainService.IsTaken(line, trip), 20), "the hold left B too");
        GD.Print($"{Log} after the hold: the AI copy {(await Until(() => traffic?.AiRuns(line, trip) == true, 10) ? "runs again" : "is not in B's area yet")}");
        Say("gone");
    }

    private async Task Jump(GlobalPos to)
    {
        var me = Me!;
        for (int i = 0; i < 600; i++)
        {
            var g = me.Global;
            var (de, dn, _) = g.OffsetTo(to);
            double d = g.HorizontalDistanceTo(to);
            if (d < 1.0) break;
            double step = Math.Min(d, 20);
            me.GlobalPosition += me.Origin!.Frame.WorldOfEnu(g, new Vector3((float)(de / d * step), 0.5f, (float)(-dn / d * step)));
            me.Velocity = Vector3.Zero;
            await Seconds(0.4);
        }
    }
}
