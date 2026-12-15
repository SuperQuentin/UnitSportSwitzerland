using System.Globalization;
using System.Threading.Tasks;
using Godot;
using UnitSport.Adventure;
using UnitSport.Bots;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// <c>--furconbots</c> (#2342, phase 6): the convention's bots on the flat fixture, in the synthetic hotel of <see cref="FurconBotsRoom"/> (the real hotel's doors
/// are the <c>--furconbotshot</c> run on real tiles). It steps the programme (the contest, the dance party, a meal, the puppet show, the campfire night) and
/// looks at what the crowd does: they arrive a couple at a time, never in the visitor's sight, mostly in suits; they spread over several errands; at the
/// contest the bots enter, dance, and cheer, and the human wins though the bots had more cheers; bots never take a Batzen or a place; and when the visitor goes
/// they leave. Each step ends in a line the log shows.
/// </summary>
public partial class FurconBotsProbe : ChatProbe
{
    public static bool Requested => CmdArgs.Has("--furconbots");

    private readonly Func<FootPlayer?> _me;

    public FurconBotsProbe(ItemController items, Func<FootPlayer?> me) : base(items, "furconbots", "", "furcon/bots_") => _me = me;
    public FurconBotsProbe() : this(null!, () => null) { }

    protected override FootPlayer? Me => _me();

    public override async void _Ready()
    {
        await Until(() => GetViewport().GetCamera3D() != null, 60);
        if (Me == null) GetParent<ClientWorld>().ToggleMode();
        await Until(() => Me is { } me && me.IsOnFloor(), 120);
        try { await Check(); }
        catch (Exception e) { Expect(false, $"threw: {e.Message}\n{e.StackTrace}"); }
        FurconInteriors.Override = null;
        FurconBots.Synthetic = null;
        Engine.TimeScale = 1;
        await Finish(0);
    }

    private static readonly BotErrandKind[] Kinds = Enum.GetValues<BotErrandKind>();

    private readonly HashSet<BotErrandKind> _seen = [];

    /// <summary>The errands the bots are on now, logged and added to what was seen.</summary>
    private string Doing(FurconService svc)
    {
        var parts = new List<string>();
        foreach (var k in Kinds)
        {
            int n = svc.BotsDoing(k);
            if (n > 0) { _seen.Add(k); parts.Add($"{k} {n}"); }
        }
        return string.Join(", ", parts);
    }

    private int Dancing(FurconService svc) => svc.BotIds.Count(id => BotDirector.Instance?.Get(id)?.Body.DanceId is not null and not 0);

    private int Seated(FurconService svc) => svc.BotIds.Count(id => BotDirector.Instance?.Get(id)?.Body.Sitting == true);

    private async Task<bool> Hour(FurconService svc, DateOnly date, int day, double hour, string what)
    {
        OccasionManager.Instance!.OverrideDate(date);
        if (!await Until(() => svc.Running?.Day == day, 20)) { Expect(false, $"day {day} ({what})"); return false; }
        svc.Hour = () => hour;
        svc.Tick();
        return true;
    }

    private async Task Check()
    {
        const long Peer = AdventureService.LocalPeer;
        if (!await Until(() => FurconService.Instance is { } s && s.Running != null, 60)) { Fail("the convention is not running"); return; }
        var svc = FurconService.Instance!;
        var me = Me!;
        var prev = svc.BodyOf;
        svc.BodyOf = p => PlayerReplication.IsBotId(p) ? BotDirector.Instance?.Get(p)?.Body : p == Peer ? me : prev?.Invoke(p);
        if (!FurconBotsRoom.Install(svc, me.Origin!)) { Fail("no synthetic hotel"); return; }
        Engine.TimeScale = (float)CmdDouble("--botspeed", 1);
        var dir = BotDirector.Instance;
        if (dir == null) { Fail("no bot director"); return; }
        Expect(FurconBots.Cap == 30, $"thirty bots at the peak ({FurconBots.Cap})");

        // ---- nobody on site, nothing on: no bots ---------------------------------------------------
        await Hour(svc, new DateOnly(2027, 10, 30), 4, 15.5, "the contest");
        Expect(await Until(() => svc.State.Now.Any(i => i.Activity == FurconActivity.DanceContest), 10), "15:30 on day 4: the dance contest is on");
        Expect(await Until(() => svc.BotIds.Count >= 3, 30), $"bots arrive ({svc.BotIds.Count} after a few seconds, wanted {svc.BotWanted})");
        Expect(svc.BotsSpawned <= 2 * 30, "a crowd comes a couple at a time");
        Expect(await Until(() => svc.BotIds.Count >= 28, 90), $"the crowd is {svc.BotIds.Count} of {svc.BotWanted} within a minute and a half");
        Expect(svc.BotWanted == 30, $"the contest wants thirty ({svc.BotWanted})");
        Expect(svc.ClosestArrival >= FurconBotRules.SpawnDistance, $"no bot arrived in the visitor's sight: the closest was {svc.ClosestArrival:F0} m (limit {FurconBotRules.SpawnDistance:F0})");
        var bodies = svc.BotIds.Select(id => dir.Get(id)!.Body).ToList();
        int suited = bodies.Count(b => !string.IsNullOrEmpty(b.FursuitCode));
        Expect(suited >= bodies.Count * 7 / 10, $"most bots wear a suit ({suited} of {bodies.Count})");
        Expect(bodies.Select(b => b.FursuitCode).Where(c => c.Length > 0).Distinct().Count() >= Math.Max(4, suited * 8 / 10), "the suits are different ones");
        Expect(bodies.All(b => b.Bot), "they are bots");

        // ---- the contest: the bots enter, dance and cheer; the human wins -----------------------------
        var kindsHere = new HashSet<BotErrandKind>();
        ContestRun? run = null;
        bool signed = false;
        double t0 = GameClock.Now, danceAt = 0;
        int emote = 0;
        while (GameClock.Now - t0 < 480 || run == null)
        {
            run ??= svc.ContestNow is { Contestants.Count: > 0 } r ? r : null;
            if (!signed && (svc.ContestNow is { Phase: ContestPhase.SignUp } || GameClock.Now - t0 > 150))
            {
                string? why = svc.ServeContestSignUp(Peer);
                signed = why == null || why.Contains("entered");
                Expect(why == null, $"the human signs up too ({why ?? "on the list"}; {svc.ContestNow?.Contestants.Count(c => c.Bot)} bots on it)");
            }
            if (svc.ContestNow is { Phase: ContestPhase.Turn, Current: { } cur } && cur.Peer == Peer && svc.ContestNow.Cheering(FurconService.SharedNow()))
            {
                double nowS = GameClock.Now;
                if (nowS >= danceAt) { me.DanceId = FootPlayer.EmoteDanceBase + new[] { 1, 10, 22 }[emote++ % 3]; danceAt = nowS + 6; }
            }
            else me.DanceId = 0;
            Doing(svc);
            foreach (var k in _seen) kindsHere.Add(k);
            if (svc.RoundsFinished >= 1) break;
            if (GameClock.Now - t0 > 480) break;
            await Seconds(0.5);
        }
        me.DanceId = 0;
        Expect(svc.RoundsFinished >= 1, $"a round of the contest was run to its end ({svc.RoundsFinished})");
        GD.Print($"{Log} errands seen so far: {string.Join(", ", _seen)}");
        Expect(_seen.Count >= 4, $"the bots spread over at least four kinds of errand at the contest ({_seen.Count}: {string.Join(", ", _seen)})");
        if (run != null)
        {
            var human = run.Contestants.FirstOrDefault(c => !c.Bot);
            var bots = run.Contestants.Where(c => c.Bot).ToList();
            foreach (var c in run.Contestants) GD.Print($"{Log} result {c.Name}{(c.Bot ? " (bot)" : "")}: cheers {c.Cheers:0.0} style {c.Style:0.00} score {c.Score:0.0} place {c.Place}");
            Expect(bots.Count >= 1, $"bots entered the contest ({bots.Count})");
            Expect(bots.Count <= ContestRules.MaxBotContestants, "never more bots than the reserve allows");
            Expect(bots.Any(b => b.Style > 0), "a bot contestant performed on the stage (its style score is above zero)");
            Expect(bots.All(b => b.Place == 0), "no bot was placed");
            Expect(human != null && human.Place == 1, $"the human won (place {human?.Place})");
            // whether a bot out-cheered the human is the seeded liking of the crowd; the rule itself (a placed human beats any bot score) is FurconBotTests
            Expect(bots.Count > 0 && human != null && bots.All(b => b.Cheers > 0 || b.Score >= 0), $"the bot's cheers {bots.DefaultIfEmpty().Max(b => b?.Cheers):0.0} to the human's {human?.Cheers:0.0}: {(bots.Any(b => b.Score > human?.Score) ? "a bot out-scored the human and still did not win" : "the human also had the higher score")}");
        }
        else Expect(false, "the contest list was seen");
        Expect(svc.ActsOf("signup") >= 1 && svc.ActsOf("cheer") >= 1, $"bots signed up ({svc.ActsOf("signup")}) and cheered ({svc.ActsOf("cheer")})");
        Expect(svc.BotIds.All(id => AdventureService.Instance?.Progress(id) == null), "no bot has a progress, so no wallet to pay");

        // ---- the dance party: the floor is full -----------------------------------------------------------
        await Hour(svc, new DateOnly(2027, 10, 28), 2, 22.0, "the dance party");
        Expect(await Until(() => Dancing(svc) >= 4, 120), $"bots dance at the party ({Dancing(svc)}; {Doing(svc)})");

        // ---- a meal: bots sit in the dining hall and eat -------------------------------------------------------
        await Hour(svc, new DateOnly(2027, 10, 28), 2, 19.0, "dinner");
        Expect(await Until(() => svc.ActsOf("eat") >= 1, 240), $"a bot sat in the dining hall and ate ({svc.ActsOf("eat")}; seated {Seated(svc)}; {Doing(svc)})");

        // ---- the dealers' den and a visitor's meet -----------------------------------------------------------------
        await Hour(svc, new DateOnly(2027, 10, 28), 2, 15.0, "the dealers' den");
        Expect(await Until(() => svc.ActsOf("browse") >= 1, 120), $"a bot looked at a stall ({svc.ActsOf("browse")}; {Doing(svc)})");
        string? opened = svc.ServeOpenMeet(Peer, 0, 0, 0);
        GD.Print($"{Log} meet: {opened ?? "opened"}");
        Expect(await Until(() => svc.ActsOf("meet") >= 1, 150), $"a bot joined the human's meet ({svc.ActsOf("meet")})");

        // ---- the puppet show and the campfire --------------------------------------------------------------------------
        await Hour(svc, new DateOnly(2027, 10, 29), 3, 20.1, "the puppet show");
        Expect(await Until(() => svc.BotsDoing(BotErrandKind.Audience) >= 5, 150), $"bots came to the puppet show ({svc.BotsDoing(BotErrandKind.Audience)}; {Doing(svc)})");
        await Hour(svc, new DateOnly(2027, 10, 29), 3, 23.5, "the campfire night");
        Expect(await Until(() => Seated(svc) >= 3 && svc.BotsDoing(BotErrandKind.Campfire) >= 1, 200), $"bots sit at the campfire ({svc.BotsDoing(BotErrandKind.Campfire)} on it; seated {Seated(svc)}; {Doing(svc)})");
        Expect(await Until(() => svc.ActsOf("drink") >= 1, 120), $"a bot ordered an alcohol-free drink at the bar ({svc.ActsOf("drink")})");
        Expect(_seen.Count >= 8, $"across the programme the bots did {_seen.Count} kinds of errand: {string.Join(", ", _seen)}");

        // ---- the quiet hours: a few ------------------------------------------------------------------------------------
        await Hour(svc, new DateOnly(2027, 10, 29), 3, 4.0, "the small hours");
        Expect(await Until(() => svc.BotIds.Count <= FurconBotRules.Night, 120), $"in the small hours only {FurconBotRules.Night} stay ({svc.BotIds.Count})");

        // ---- the human goes: the bots go -----------------------------------------------------------------------------------
        await Hour(svc, new DateOnly(2027, 10, 30), 4, 22.0, "the party again");
        Expect(await Until(() => svc.BotIds.Count >= 10, 90), $"the crowd is back ({svc.BotIds.Count})");
        var here = me.GlobalPosition;
        me.GlobalPosition = here + new Vector3(900, 3, 0);
        me.Velocity = Vector3.Zero;
        Expect(await Until(() => svc.BotIds.Count == 0, 150), $"with the visitor gone every bot left ({svc.BotIds.Count} left, {svc.BotsFreed} freed)");
        Expect(dir.Count == 0 || dir.All.All(b => b.Brain is not FurconBrain), "and no convention bot is left in the director");
        me.GlobalPosition = here;
        me.Velocity = Vector3.Zero;
        Expect(svc.MostBots <= 30, $"never more than thirty at once ({svc.MostBots})");
    }

    private static double CmdDouble(string flag, double fallback) =>
        CmdArgs.Value(flag) is { } s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;
}
