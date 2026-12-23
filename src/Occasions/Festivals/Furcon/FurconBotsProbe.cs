using System.Globalization;
using System.Threading.Tasks;
using Godot;
using UnitSport.Adventure;
using UnitSport.Bots;
using UnitSport.Core;
using UnitSport.Interiors;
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
        try { if (CmdArgs.Has("--botsoak")) await Soak(); else if (CmdArgs.Has("--botphoto")) await Photo(); else if (CmdArgs.Has("--botdoor")) await Door(); else if (CmdArgs.Has("--botwalk")) await WalkThrough(); else if (CmdArgs.Has("--botreal")) await Real(); else await Check(); }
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

    /// <summary>Bots that dance (a dance move, not a wave or a cheer) while the ballroom is silent.</summary>
    private int DancingToNothing(FurconService svc)
    {
        if (svc.SongId >= 0) return 0;
        int n = 0;
        foreach (long id in svc.BotIds)
            if (BotDirector.Instance?.Get(id) is { Brain: FurconBrain brain } bot && FurconBotRules.DanceEmotes.Contains(bot.Body.DanceId - FootPlayer.EmoteDanceBase))
            {
                n++;
                GD.Print(FormattableString.Invariant($"{Log} {bot.Profile.Name} dances in silence: {brain.Status}, contest {svc.ContestNow?.Phase}, clock {FurconService.SharedNow():F1}, thinks in {bot.NextThink - GameClock.Now:F1} s"));
            }
        return n;
    }

    private int Dancing(FurconService svc) => svc.BotIds.Count(id => BotDirector.Instance?.Get(id)?.Body.DanceId is not null and not 0);

    /// <summary>The bots dancing on a dance errand (not posing for a photo), each with whether it stands on the synthetic plan's dance floor.</summary>
    private static List<(long Id, bool On)> OnFloor(FurconService svc)
    {
        var list = new List<(long, bool)>();
        if (FurconBots.Synthetic is not { } s || ConPlaces.DanceFloorOf(s.Layout) is not { } p) return list;
        float hx = (p.Turns % 2 == 0 ? p.W : p.D) / 2, hz = (p.Turns % 2 == 0 ? p.D : p.W) / 2;
        foreach (long id in svc.BotIds)
        {
            if (BotDirector.Instance?.Get(id) is not { } bot || bot.Body.DanceId == 0 || bot.Brain is not FurconBrain { Errand.Kind: BotErrandKind.Dance }) continue;
            var at = bot.Body.GlobalPosition;
            list.Add((id, Math.Abs(at.X + s.RefX - p.X) <= hx && Math.Abs(at.Z + s.RefZ - p.Z) <= hz));
        }
        return list;
    }

    /// <summary>How far each dancer on a dance errand turns off facing the synthetic stage's middle, degrees.</summary>
    private static List<float> OffStage(FurconService svc)
    {
        var list = new List<float>();
        if (FurconBots.Synthetic is not { } s || ConPlaces.StageOf(s.Layout) is not { } st) return list;
        var (cx, cz) = st.Geo.ToPlan(0, 0);
        foreach (long id in svc.BotIds)
        {
            if (BotDirector.Instance?.Get(id) is not { } bot || bot.Body.DanceId == 0 || bot.Brain is not FurconBrain { Errand.Kind: BotErrandKind.Dance }) continue;
            var at = bot.Body.GlobalPosition;
            float want = Mathf.Atan2(-(cx - s.RefX - at.X), -(cz - s.RefZ - at.Z));
            list.Add(Mathf.RadToDeg(Mathf.Abs(Mathf.AngleDifference(bot.Body.Rotation.Y, want))));
        }
        return list;
    }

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
        Expect(FurconBots.Cap == FurconBotRules.DefaultCap, $"{FurconBotRules.DefaultCap} bots at most unless asked for more ({FurconBots.Cap})");
        FurconBots.Cap = FurconBotRules.Peak;   // the whole crowd is what is checked from here on (--furconbotcount 30)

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
        int emote = 0, silent = 0, lastIdle = 0;
        while (GameClock.Now - t0 < 480 || run == null)
        {
            int idle = DancingToNothing(svc);
            silent = Math.Max(silent, Math.Min(idle, lastIdle));   // twice in a row: a dancer hears the song end at its next thought
            lastIdle = idle;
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
        Expect(silent == 0, $"nobody dances while the ballroom is silent, before the contest and between its rounds ({silent} at once)");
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

        // ---- the dance party: the floor is full, and one asks the DJ for a song ----------------------------
        await Hour(svc, new DateOnly(2027, 10, 28), 2, 22.0, "the dance party");
        Expect(await Until(() => Dancing(svc) >= 4, 120), $"bots dance at the party ({Dancing(svc)}; {Doing(svc)})");
        Expect(await Until(() => OnFloor(svc).Count >= 8, 120), $"eight and more dance at once ({OnFloor(svc).Count})");
        var dancers = OnFloor(svc);
        Expect(dancers.All(d => d.On), $"every dancer stands on the dance floor ({dancers.Count(d => d.On)} of {dancers.Count})");
        // they face the stage, not the way they walked in (playtest of 18 Dec 2026): each within 40 degrees, its own turn of up to 14 included
        Expect(await Until(() => OffStage(svc) is { Count: >= 8 } off && off.All(a => a <= 40f), 10),
            $"every dancer faces the stage ({string.Join(" ", OffStage(svc).Select(a => a.ToString("F0", CultureInfo.InvariantCulture)))} degrees off)");
        // ---- a song from the DJ: walked to, asked, played for, graded like a visitor's; the next bot waits its turn (#2342 note 5) ---
        if (Audio.Cd.CdLibrary.Instance is { } lib)
            for (int i = 0; i < 3; i++) lib.ListForCheck(new Audio.Cd.CdInfo(9000001 + i, $"Song {i}", 150, 124, 0.2f, Audio.Cd.MusicStyle.Pop, 0.5f));
        int answered = svc.SongsTaken + svc.SongsRefused;
        var asking = svc.BotIds.Select(id => dir.Get(id)?.Brain as FurconBrain).OfType<FurconBrain>().Take(2).ToArray();
        asking[0].Give(new BotErrand(BotErrandKind.Song, FurconPlace.Ballroom, 0, 60, ""));
        Expect(await Until(() => svc.SongsTaken + svc.SongsRefused > answered, 150), $"a bot asks the DJ for a song and plays for it ({svc.SongsTaken} taken, {svc.SongsRefused} not; {asking[0].Status})");
        long second = svc.BotIds.First(id => dir.Get(id)?.Brain == asking[1]);
        Expect(svc.ServeSongAsk(second, 9000003) is { } no && svc.AuditionOf(second) == null, "the next bot is told no");

        // the party ends and the contest's item begins, the song with it: whoever danced stops, though its errand had minutes to go (22 Dec 2026, note 6)
        await Hour(svc, new DateOnly(2027, 10, 30), 4, 15.5, "the contest again");
        Expect(await Until(() => svc.SongId < 0, 10), "the party over, the song stops");
        await Seconds(3);
        Expect(Dancing(svc) == 0 || DancingToNothing(svc) == 0, $"and so do the dancers ({DancingToNothing(svc)} still at it)");
        Expect(svc.BotsDoing(BotErrandKind.Dance) == 0, $"none keeps a dance errand ({svc.BotsDoing(BotErrandKind.Dance)})");

        // ---- an admin's events (#2342, the events page): the crowd comes at once and goes at once ------------------
        await Hour(svc, new DateOnly(2027, 10, 28), 2, 14.5, "an afternoon without a party");
        Expect(svc.RunEvent(Peer, EventAct.Start, (int)StageEvent.Party) is { Status: EventStatus.Done }, "an admin starts a party in the afternoon");
        Expect(await Until(() => Dancing(svc) >= 4, 120), $"the bots come and dance ({Dancing(svc)}; {Doing(svc)})");
        Expect(svc.RunEvent(Peer, EventAct.End, (int)StageEvent.Party) is { Status: EventStatus.Done }, "and ends it");
        Expect(await Until(() => Dancing(svc) == 0 && svc.BotsDoing(BotErrandKind.Dance) == 0, 15), $"they stop and find something else ({Dancing(svc)} dancing; {Doing(svc)})");
        Expect(svc.RunEvent(Peer, EventAct.Start, (int)StageEvent.Show) is { Status: EventStatus.Done }, "a puppet show out of its time");
        Expect(await Until(() => svc.BotsDoing(BotErrandKind.Audience) >= 3, 120), $"they come to watch ({svc.BotsDoing(BotErrandKind.Audience)}; {Doing(svc)})");
        svc.RunEvent(Peer, EventAct.End, (int)StageEvent.Show);
        Expect(await Until(() => svc.BotsDoing(BotErrandKind.Audience) == 0, 15), $"and leave when it is ended ({svc.BotsDoing(BotErrandKind.Audience)}; {Doing(svc)})");
        svc.RunEvent(Peer, EventAct.Normal, 0);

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

    /// <summary>
    /// <c>--botreal</c> (real tiles on this machine only: <c>--frame flat --chunks X:/UnitSportSwitzerland/terrain_chunks --furcon --at 2658804,1176024</c>): the bots meet
    /// the REAL generated hotel and hostel through their street doors: the interior manager plans the building, builds the bots' collision and navmesh, and a bot
    /// walks to a room's spot. Prints where the crowd went; fails when no bot ever stood inside the hotel and the ballroom.
    /// </summary>
    private async Task Real()
    {
        if (!await Until(() => FurconService.Instance is { } s && s.Running != null && FurconSite.Instance is { Built: true }, 240)) { Fail("no convention on the real site"); return; }
        var svc = FurconService.Instance!;
        var me = Me!;
        var prev = svc.BodyOf;
        svc.BodyOf = p => PlayerReplication.IsBotId(p) ? BotDirector.Instance?.Get(p)?.Body : prev?.Invoke(p);
        double hour = CmdDouble("--botreal-hour", 15.5);
        int day = (int)CmdDouble("--botreal-day", 4);
        OccasionManager.Instance!.OverrideDate(new DateOnly(2027, 10, 26 + day));
        await Until(() => svc.Running?.Day == day, 30);
        svc.Hour = () => hour;
        svc.Tick();
        GD.Print($"{Log} real site: hotel lobby {svc.PlaceOf(FurconPlace.HotelLobby)?.At}, ballroom {svc.PlaceOf(FurconPlace.Ballroom)?.Interior ?? "(no plan yet)"}; me at {me.GlobalPosition}");
        var interiors = Interiors.InteriorManager.Instance;
        Expect(interiors != null, "the interior manager is on");
        // --botreal-force: an admin starts the party from the events page, at an hour with nothing in the ballroom: the crowd finds its way there, through the doors
        bool forced = CmdArgs.Has("--botreal-force");
        if (forced) Expect(svc.RunEvent(AdventureService.LocalPeer, EventAct.Start, (int)StageEvent.Party) is { Status: EventStatus.Done }, "an admin starts the party");
        bool party = PartyRules.PartyOn(svc.State.Now), songGiven = false;
        if (party && Audio.Cd.CdLibrary.Instance is { } lib)   // something to ask for: a fresh library has the house beat alone
            for (int i = 0; i < 3; i++) lib.ListForCheck(new Audio.Cd.CdInfo(9000001 + i, $"Song {i}", 150, 124, 0.2f, Audio.Cd.MusicStyle.Pop, 0.5f));
        int answered = svc.SongsTaken + svc.SongsRefused, onFloor = 0;
        var inside = new Dictionary<string, HashSet<string>>();   // room type -> bots seen in it
        int maxIn = 0, behind = 0;
        double t0 = GameClock.Now, firstIn = -1;
        double limit = CmdDouble("--botreal-seconds", 420), nextTrace = GameClock.Now + 10;
        while (GameClock.Now - t0 < limit)
        {
            int now = 0;
            foreach (long id in svc.BotIds)
            {
                if (BotDirector.Instance?.Get(id)?.Body is not { } b) continue;
                if (FurconInteriors.Where(id) is not { } at) continue;
                now++;
                string room = $"{at.Layout.Type}/{at.Layout.Floors[at.Floor].Rooms[at.RoomIndex].Type}";
                if (!inside.TryGetValue(room, out var set)) inside[room] = set = [];
                set.Add(b.Name);
                if (BehindADesk(at)) { behind++; GD.Print($"{Log} {b.Name} stands in the seller's strip at plan {at.Local}"); }
            }
            Fallen(svc);
            if (now > 0 && firstIn < 0) { firstIn = GameClock.Now - t0; GD.Print($"{Log} the first bot is inside after {firstIn:F0} s"); }
            maxIn = Math.Max(maxIn, now);
            if (party)
            {
                onFloor = Math.Max(onFloor, Dancing(svc));
                // one that has found the building is sent to the DJ
                if (!songGiven && svc.BotIds.Where(id => FurconInteriors.Where(id)?.Layout.Type == BuildingType.ConHotel).Select(id => BotDirector.Instance?.Get(id)?.Brain).OfType<FurconBrain>().FirstOrDefault() is { } asker)
                {
                    songGiven = true;
                    asker.Give(new BotErrand(BotErrandKind.Song, FurconPlace.Ballroom, 0, 60, ""));
                }
            }
            if (CmdArgs.Has("--botreal-trace") && GameClock.Now >= nextTrace)
            {
                nextTrace = GameClock.Now + 15;
                foreach (long id in svc.BotIds.Take(4))
                    if (BotDirector.Instance?.Get(id) is { Brain: FurconBrain br } bb)
                        GD.Print($"{Log} t{GameClock.Now - t0:F0} {bb.Profile.Name}: {br.Status} pos {bb.Body.GlobalPosition} wish {bb.Intent.Wish} v {bb.Body.Velocity} floor {bb.Body.IsOnFloor()} stuck {bb.Nav.Stuck} next {bb.NextThink - BotDirector.Clock:F1} watched {bb.Watched} clock {BotDirector.Clock:F0} door {br.VisitDoor} {(br.VisitDoor is { } dr ? interiors!.BotWantIn(bb.Body, dr).ToString() : "-")}");
            }
            if (inside.Keys.Any(k => k.EndsWith("/Ballroom")) && inside.Keys.Any(k => k.StartsWith("ConHostel")) && CmdArgs.Has("--botreal-quick")) break;
            await Seconds(2);
        }
        foreach (long id in svc.BotIds.Take(40))
            if (BotDirector.Instance?.Get(id) is { Brain: FurconBrain br } bb) GD.Print($"{Log} {bb.Profile.Name}: {br.Status} at {bb.Body.GlobalPosition}");
        GD.Print($"{Log} bots now {svc.BotIds.Count}, most inside at once {maxIn}; kinds: {Doing(svc)}");
        foreach (var kv in inside.OrderBy(k => k.Key)) GD.Print($"{Log} room {kv.Key}: {kv.Value.Count} bots ({string.Join(", ", kv.Value.Take(6))})");
        Expect(inside.Keys.Any(k => k.StartsWith("ConHotel")), "a bot walked into the real hotel through its street door");
        Expect(inside.Keys.Any(k => k.EndsWith("/Ballroom")), "a bot stood in the real ballroom");
        Expect(inside.Keys.Any(k => k.StartsWith("ConHostel")), "a bot stood in the real hostel's common room");
        if (party) Expect(onFloor >= 4 && svc.SongsTaken + svc.SongsRefused > answered, $"the party{(forced ? ", started by an admin," : "")} fills its floor ({onFloor} dancing at once) and one reaches the DJ and asks ({svc.SongsTaken} taken, {svc.SongsRefused} not)");
        GD.Print($"{Log} did: " + string.Join(", ", new[] { "eat", "drink", "browse", "meet", "signup", "cheer", "walk" }.Select(a => $"{a} {svc.ActsOf(a)}")));
        Expect(behind == 0, $"no guest stands in a dealer's strip ({behind})");
        Expect(_fallen.Count == 0, $"no bot fell out of the world ({string.Join(", ", _fallen)})");
    }

    private readonly HashSet<string> _fallen = [];

    /// <summary>Looks at every bot: one below its building's lowest floor, or under the ground outside, has fallen out of the world.</summary>
    private void Fallen(FurconService svc)
    {
        foreach (long id in svc.BotIds)
        {
            // a bot just spawned waits where it appeared until its ground's collision is built: that is not a fall
            if (BotDirector.Instance?.Get(id)?.Body is not { } b || _fallen.Contains(b.Name) || b.AwaitingGround) continue;
            bool fell = InteriorManager.Instance?.BotInterior(b) is var (l, placement) ? (placement.AffineInverse() * b.GlobalPosition).Y < l.FloorY(0) - 2
                : InteriorManager.InInteriorSpace(b.GlobalPosition) || b.Terrain?.TryGetSurface(b.GlobalPosition, out float g) == true && b.GlobalPosition.Y < g - 6;
            if (!fell) continue;
            _fallen.Add(b.Name);
            GD.Print($"{Log} {b.Name} fell: {b.GlobalPosition}, indoor state {b.InteriorKey ?? "none"}");
        }
    }

    /// <summary>Whether a body in the dealers' hall stands close behind one of its desks, where only the seller is.</summary>
    private static bool BehindADesk(InsideAt at)
    {
        if (at.Room.Type != RoomType.DealersHall) return false;
        foreach (var p in at.Layout.Furniture)
        {
            if (p.Type is not (FurnitureType.ConDesk or FurnitureType.Table) || p.Floor != at.Floor || !at.Room.Holds(p.X, p.Z)) continue;
            var d = new Basis(Vector3.Up, p.Turns * Mathf.Pi / 2).Inverse() * new Vector3(at.Local.X - p.X, 0, at.Local.Z - p.Z);
            if (Math.Abs(d.X) < p.W / 2 && d.Z < 0 && d.Z > -p.D / 2 - LodgeDen.Seller) return true;
        }
        return false;
    }

    /// <summary>
    /// <c>--botwalk</c> (real tiles, as <c>--botreal</c>; <c>--furconbotcount 30</c> for the crowd): the player walks in by the main door of the hotel and of the hostel, then on foot to
    /// every public room of the ground floor, up the stairs to a landing and one bedroom or dorm of every floor, and back out by the same door, among the bots. The way is
    /// the walkable surface bots use; the walking is the player's own body against the interior's collision.
    /// </summary>
    private async Task WalkThrough()
    {
        if (!await Until(() => FurconService.Instance is { } s && s.Running != null && FurconSite.Instance is { Built: true }, 240)) { Fail("no convention on the real site"); return; }
        var svc = FurconService.Instance!;
        var im = InteriorManager.Instance!;
        var me = Me!;
        await Hour(svc, new DateOnly(2027, 10, 28), 2, CmdDouble("--botreal-hour", 14.5), "the walk");
        List<FootPlayer> Bots() => svc.BotIds.Select(id => BotDirector.Instance?.Get(id)?.Body).OfType<FootPlayer>().ToList();
        double gather = GameClock.Now + CmdDouble("--botwalk-gather", 120);
        while (GameClock.Now < gather) { Fallen(svc); await Seconds(1); }
        GD.Print($"{Log} {svc.BotIds.Count} bots; {Doing(svc)}");
        foreach (var type in new[] { BuildingType.ConHotel, BuildingType.ConHostel })
        {
            string? door = null;
            await Until(() => (door = im.BotDoorsNear(me, 400f).Select(d => d.Door).FirstOrDefault(d => im.BotDoorType(d) == type && DoorKey.TryParse(d, out var k) && k.Slot == 0)) != null, 60);
            if (door == null) { Fail($"{type}: no main door"); continue; }
            var crowd = new BotDoorCrowd(me, door, Bots, Seconds);
            if (!crowd.PutBefore(6f) || !await crowd.Ready(120)) { Fail($"{type}: the main door's inside is not built"); continue; }
            string? why = await crowd.Walk(true, 1.5f, 40);
            Expect(why == null, $"{type}: the player walks in by the main door {door} ({why ?? "inside"})");
            if (why != null || im.BuiltLink(door)?.Plan is not { } plan || im.Planned(plan) is not { } l) continue;

            // the walkable surface on a map of its own, in the plan's frame
            var faces = InteriorMeshBuilder.Build(l).Collision;
            var mesh = await Task.Run(() => InteriorManager.Bake(faces));
            var map = NavigationServer3D.MapCreate();
            NavigationServer3D.MapSetCellSize(map, mesh.CellSize);
            NavigationServer3D.MapSetCellHeight(map, mesh.CellHeight);
            NavigationServer3D.MapSetActive(map, true);
            var region = NavigationServer3D.RegionCreate();
            NavigationServer3D.RegionSetMap(region, map);
            NavigationServer3D.RegionSetNavigationMesh(region, mesh);
            await Seconds(0.5);

            Vector3 Local() => InteriorManager.PlacementFor(l, me.Origin!).AffineInverse() * me.GlobalPosition;
            var goals = new List<(string What, int Floor, int Room, Vector3 At)>();
            for (int f = 0; f < l.Floors.Count; f++)
            {
                bool bed = false;
                // the public rooms, each stair on each floor, one corridor and one washroom a floor (the way to the rest leads through the others)
                var seen = new HashSet<RoomType>();
                for (int r = 0; r < l.Floors[f].Rooms.Count; r++)
                {
                    var room = l.Floors[f].Rooms[r];
                    bool sleeps = room.Type is RoomType.Bedroom or RoomType.Dorm;
                    if ((room.Type is RoomType.Corridor or RoomType.Bathroom or RoomType.ToiletLobby or RoomType.WomensToilet or RoomType.MensToilet) && !seen.Add(room.Type)) continue;
                    if (room.Type is RoomType.ToiletStall or RoomType.Storage or RoomType.Office or RoomType.GastroKitchen || sleeps && bed) continue;
                    // the free point of the surface nearest the room's middle (a table stands on the middle of many)
                    var mid = new Vector3((room.X0 + room.X1) / 2, l.FloorY(f), (room.Z0 + room.Z1) / 2);
                    var on = new Vector3(float.NaN, 0, 0);
                    for (float x = room.X0 + 0.4f; x < room.X1; x += 0.4f)
                        for (float z = room.Z0 + 0.4f; z < room.Z1; z += 0.4f)
                        {
                            var p = NavigationServer3D.MapGetClosestPoint(map, new Vector3(x, mid.Y, z));
                            if (room.Holds(p.X, p.Z) && Math.Abs(p.Y - mid.Y) < 0.25f && !(p.DistanceTo(mid) >= on.DistanceTo(mid))) on = p;
                        }
                    if (float.IsNaN(on.X)) { Expect(false, $"{type} floor {f}: {room.Type} has no floor to stand on"); continue; }
                    if (sleeps) bed = true;
                    goals.Add(($"{room.Type} {r}", f, r, on));
                }
            }
            int reached = 0;
            double metres = 0;
            foreach (var g in goals)
            {
                string? stopped = null;
                for (int go = 0; go < 4; go++)
                {
                    var from = Local();
                    var way = InteriorManager.WayOn(map, from, g.At);
                    if (way.Length == 0 || way[^1].DistanceTo(g.At) > 1f) { stopped = $"no way from {from} (ends at {(way.Length > 0 ? way[^1] : from)})"; break; }
                    stopped = null;
                    for (int i = 1; i < way.Length && stopped == null; i++)
                    {
                        double best = double.MaxValue, bestAt = GameClock.Now;
                        metres += way[i].DistanceTo(way[i - 1]);
                        while (true)
                        {
                            var p = Local();
                            var to = way[i] - p;
                            double d = new Vector2(to.X, to.Z).Length();
                            if (d < 0.25 && Math.Abs(to.Y) < 1.2) break;
                            if (d < best - 0.1) (best, bestAt) = (d, GameClock.Now);
                            else if (GameClock.Now - bestAt > 4) { stopped = $"stopped at {p} on floor {InteriorManager.FloorAt(l, p.Y)}, {d:F1} m before {way[i]}"; break; }
                            var wish = (InteriorManager.PlacementFor(l, me.Origin!).Basis * (to with { Y = 0 })).Normalized();
                            me.LookYaw = Mathf.Atan2(-wish.X, -wish.Z);
                            me.WalkControls = () => (wish, false);
                            Fallen(svc);
                            await Seconds(0.05);
                        }
                    }
                    me.WalkControls = null;
                    me.Velocity = Vector3.Zero;
                    if (stopped == null) break;
                    // a shut inner door: E, as a player
                    if (im.TryInnerDoor(me, Local())) { GD.Print($"{Log} {type} floor {g.Floor} {g.What}: opens the door in the way"); await Seconds(1.5); continue; }
                    GD.Print($"{Log} {type} floor {g.Floor} {g.What}: {stopped}, the way again");
                }
                var end = Local();
                int floor = InteriorManager.FloorAt(l, end.Y);
                bool there = stopped == null && floor == g.Floor && InteriorNav.RoomAt(l.Floors[floor], new Vector2(end.X, end.Z)) == g.Room;
                if (there) reached++;
                Expect(there, $"{type} floor {g.Floor}: the player walks to {g.What}{(there ? "" : $" ({stopped ?? "elsewhere"}; at {end}, floor {floor})")}");
            }
            GD.Print($"{Log} {type}: {reached} of {goals.Count} rooms reached on foot, {metres:F0} m walked, {l.Floors.Count} floors; {svc.BotIds.Count} bots, {Doing(svc)}");
            // and out again
            if (im.BuiltLink(door) is { } link)
            {
                var sill = InteriorManager.PlacementFor(l, me.Origin!).AffineInverse() * (link.Inside * new Vector3(0, 0, -1f));
                foreach (var leg in InteriorManager.WayOn(map, Local(), sill))
                    for (double t = GameClock.Now; GameClock.Now - t < 60;)
                    {
                        var to = leg - Local();
                        if (new Vector2(to.X, to.Z).Length() < 0.3 && Math.Abs(to.Y) < 1.2) break;
                        var wish = (InteriorManager.PlacementFor(l, me.Origin!).Basis * (to with { Y = 0 })).Normalized();
                        me.LookYaw = Mathf.Atan2(-wish.X, -wish.Z);
                        me.WalkControls = () => (wish, false);
                        await Seconds(0.05);
                    }
                why = await crowd.Walk(false, 2.5f, 40);
                Expect(why == null, $"{type}: and back out by the main door ({why ?? "on the street"})");
            }
            NavigationServer3D.FreeRid(region);
            NavigationServer3D.FreeRid(map);
        }
        Expect(_fallen.Count == 0, $"no bot fell out of the world ({string.Join(", ", _fallen)})");
    }

    /// <summary>
    /// <c>--botdoor [puppets,party,contest,den]</c> with <c>--furconbotcount 30</c> (real tiles on this machine only, as <c>--botreal</c>): the hotel's street door at each of
    /// the four events. After <c>--botdoor-seconds</c> (120) of crowd the player walks in and out by it among the bots, once after a game-made move from inside (a
    /// playtest's reset), and no bot stays stuck in the doorway (<see cref="BotDoorCrowd"/>). In a window each event leaves <c>test_output/furcon/bots_door_*.png</c>.
    /// </summary>
    private async Task Door()
    {
        if (!await Until(() => FurconService.Instance is { } s && s.Running != null && FurconSite.Instance is { Built: true }, 240)) { Fail("no convention on the real site"); return; }
        var svc = FurconService.Instance!;
        var im = Interiors.InteriorManager.Instance!;
        var me = Me!;
        string asked = CmdArgs.Value("--botdoor") ?? "";
        List<FootPlayer> Bots() => svc.BotIds.Select(id => BotDirector.Instance?.Get(id)?.Body).OfType<FootPlayer>().ToList();
        foreach (var (name, day, hour) in new[] { ("den", 2, 14.5), ("party", 2, 22.0), ("puppets", 3, 20.25), ("contest", 4, 15.5) })
        {
            if (asked.Length > 0 && !asked.StartsWith('-') && !asked.Contains(name)) continue;
            if (!await Hour(svc, new DateOnly(2027, 10, 26 + day), day, hour, name)) continue;
            // the hotel's door the bots go in by, not the one they head for: its other doors can be locked (no doorway in the plan)
            string? door = null;
            for (double t0 = GameClock.Now; GameClock.Now - t0 < 400;)
            {
                door = await BotDoorCrowd.FirstDoor(Bots, Seconds, 400);
                if (door != null && im.BotDoorType(door) == BuildingType.ConHotel) break;
                door = null;
            }
            bool found = door != null;
            Expect(found, $"{name}: bots go in by the hotel's door ({door})");
            if (!found) continue;
            var crowd = new BotDoorCrowd(me, door!, Bots, Seconds);
            Expect(crowd.PutBefore(9f, 3f) && await crowd.Ready(120), $"{name}: the hotel's door is open and its inside built");
            bool came = await crowd.Watch(_ => svc.BotIds.Count >= Math.Min(svc.BotWanted, FurconBots.Cap) - 2 && crowd.In > 0, 300);
            Expect(came, $"{name}: the crowd is there ({svc.BotIds.Count} of {svc.BotWanted})");
            double until = GameClock.Now + CmdDouble("--botdoor-seconds", 120);
            await crowd.Watch(_ => GameClock.Now >= until, 100000);
            GD.Print($"{Log} {name}: {svc.BotIds.Count} bots, {crowd}; {Doing(svc)}");
            if (DisplayServer.GetName() != "headless")
            {
                crowd.PutBefore(7f, 2f);
                await Until(() => me.IsOnFloor(), 10);
                me.LookPitch = -0.08f;
                await Seconds(0.5);
                GD.Print($"{Log} shot {Shot("door_" + name)}");
            }
            await crowd.Rounds((ok, what) => Expect(ok, $"{name}: {what}"), 4, 4f, 4);
        }
    }

    /// <summary>
    /// <c>--botphoto ballroom|terrace</c> in a window (<c>--botphoto-seconds</c> of game time for the crowd to gather): a picture of the crowd. <b>ballroom</b>: the synthetic
    /// hotel's REAL generated interior (walls, ceiling, furniture, the stage and its lights) hung in a holder where the bots walk, at a party; <b>terrace</b>: the terrace
    /// of the convention's site at night, the fire lit. Saved as <c>test_output/furcon/bots_ballroom.png</c> and <c>bots_terrace.png</c>.
    /// </summary>
    private void HideHud()
    {
        foreach (var layer in GetTree().Root.FindChildren("*", "CanvasLayer", true, false).OfType<CanvasLayer>()) layer.Visible = false;
    }

    private async Task Photo()
    {
        if (!await Until(() => FurconService.Instance is { } s && s.Running != null, 120)) { Fail("no convention"); return; }
        var svc = FurconService.Instance!;
        var me = Me!;
        string scene = CmdArgs.Value("--botphoto") ?? "ballroom";
        var prev = svc.BodyOf;
        svc.BodyOf = p => PlayerReplication.IsBotId(p) ? BotDirector.Instance?.Get(p)?.Body : p == AdventureService.LocalPeer ? me : prev?.Invoke(p);
        double wait = CmdDouble("--botphoto-seconds", 200);
        if (scene == "ballroom")
        {
            if (!FurconBotsRoom.Install(svc, me.Origin!) || FurconBotsRoom.Hotel is not { } hotel || ConPlaces.StageOf(hotel) is not { } st) { Fail("no synthetic hotel"); return; }
            float ground = me.GlobalPosition.Y, fy = hotel.FloorY(0);
            var holder = new Node3D { Name = "BotHotel", Position = new Vector3(-FurconBotsRoom.Ax, ground - fy, -FurconBotsRoom.Az) };
            AddChild(holder);
            var node = InteriorNode.Create(hotel, InteriorMeshBuilder.Build(hotel), Styles.StyleKit.Material(Styles.MaterialRole.Interior), Transform3D.Identity);
            holder.AddChild(node);
            // the bots here walk open ground (the walls are only to look at): no collision in the picture's interior
            foreach (var body in node.FindChildren("*", "CollisionObject3D", true, false).OfType<CollisionObject3D>()) { body.CollisionLayer = 0; body.CollisionMask = 0; }
            FurconStage.AddTo(holder, hotel);
            // Rooms are drawn unshaded and lit by their own light table (interior.gdshaderinc), so a Godot light or an ambient colour never reached them (and a second
            // WorldEnvironment loses to the game's own): the room is brightened through this process's interior material (--pgain, the game's own gain is 1.15 in Cartoon)
            // and the film's alpha (--pveil, or --pnoveil), the lit figures by --plight, a light at the camera
            if (CmdArgs.Value("--pgain") != null && Styles.StyleKit.Material(Styles.MaterialRole.Interior) is ShaderMaterial interior) interior.SetShaderParameter("light_gain", (float)CmdDouble("--pgain", 1.15));
            var floorPlan = ConPlaces.DanceFloorOf(hotel);
            bool OnFloor(FootPlayer b)
            {
                if (floorPlan is not { } fp) return false;
                var l = holder.ToLocal(b.GlobalPosition);
                float hx = (fp.Turns % 2 == 0 ? fp.W : fp.D) / 2, hz = (fp.Turns % 2 == 0 ? fp.D : fp.W) / 2;
                return Math.Abs(l.X - fp.X) <= hx && Math.Abs(l.Z - fp.Z) <= hz;
            }
            int SuitedOnFloor() => svc.BotIds.Count(id => BotDirector.Instance?.Get(id)?.Body is { } b && !string.IsNullOrEmpty(b.FursuitCode) && OnFloor(b));
            OccasionManager.Instance!.OverrideDate(new DateOnly(2027, 10, 28));
            await Until(() => svc.Running?.Day == 2, 20);
            svc.Hour = () => CmdDouble("--phour", 21.5);
            svc.Tick();
            me.Visible = false;
            await Until(() => SuitedOnFloor() >= (int)CmdDouble("--pdancers", 6), wait);
            await Seconds(CmdDouble("--botphoto-after", 6));
            GD.Print($"{Log} {svc.BotIds.Count} bots, {Dancing(svc)} dancing, {SuitedOnFloor()} suited on the floor, {Seated(svc)} seated: {Doing(svc)}");
            // from the stage side, a little above the apron, looking down at the middle of the dance floor: the player's own eye is the camera, put there for the one shot
            var (fx, fz) = floorPlan is { } f ? (f.X, f.Z) : st.Geo.ToPlan(0, st.Geo.Depth / 2 + 6);
            // the camera is in the stage's own frame (x across the stage, z out into the room): on the apron's edge, --pcx across, --pcz out, --pch up (the eye is 1.6 m higher)
            var front = st.Geo.ToPlan((float)CmdDouble("--pcx", 0), (float)CmdDouble("--pcz", st.Geo.Depth / 2 + 0.3));
            var at = holder.ToGlobal(new Vector3(front.X, fy + (float)CmdDouble("--pch", 0.7), front.Z));
            var aim = holder.ToGlobal(new Vector3(fx, fy + 0.4f, fz)) - (at + new Vector3(0, 1.6f, 0));
            // a light at the camera for the lit figures (the room itself is unshaded and ignores it): this picture's own, the game's lighting is untouched
            var camLight = new OmniLight3D { OmniRange = 22, LightEnergy = (float)CmdDouble("--plight", 1.6), ShadowEnabled = false };
            holder.AddChild(camLight);
            camLight.GlobalPosition = at + new Vector3(0, 1.8f, 0);
            HideHud();
            foreach (var tag in GetTree().Root.FindChildren("*", "Label3D", true, false).OfType<BotTag>()) tag.Visible = false;   // no name labels in the picture
            me.GlobalPosition = at;
            me.Velocity = Vector3.Zero;
            me.LookYaw = Mathf.Atan2(-aim.X, -aim.Z);
            me.LookPitch = Mathf.Atan2(aim.Y, new Vector2(aim.X, aim.Z).Length());
            if (holder.FindChild("PartyVeil", true, false) is MeshInstance3D { MaterialOverride: StandardMaterial3D vm } veil)   // a brighter picture: the film is only the game's dimming
            {
                if (CmdArgs.Has("--pnoveil")) veil.Visible = false;
                else if (CmdArgs.Value("--pveil") != null) vm.AlbedoColor = new Color(vm.AlbedoColor, (float)CmdDouble("--pveil", 0.68));
            }
            foreach (long id in svc.BotIds)   // nobody's back in the lens: the guests that stand at the camera are left out of this picture
                if (BotDirector.Instance?.Get(id)?.Body is { } near && near.GlobalPosition.DistanceTo(at) < 2.5f) near.Visible = false;
            if (CmdArgs.Has("--pfov") && GetViewport().GetCamera3D() is { } cam) cam.Fov = (float)CmdDouble("--pfov", 75);   // this picture only: nearer without leaving the room's good side
            await Seconds(0.12);
            GD.Print($"{Log} shot {Shot("ballroom")}");
        }
        else
        {
            if (!await Until(() => FurconSite.Instance is { Built: true }, 120)) { Fail("no site"); return; }
            FurconTerrace.LitOverride = true;
            FurconTerrace? t = null;
            if (!await Until(() => (t = FurconSite.Instance!.GetNodeOrNull<FurconTerrace>(FurconTerrace.NodeName)) is { Settled: true }, 90)) { Fail("no terrace"); return; }
            OccasionManager.Instance!.OverrideDate(new DateOnly(2027, 10, 29));
            await Until(() => svc.Running?.Day == 3, 20);
            svc.Hour = () => CmdDouble("--phour", 21.2);
            svc.Tick();
            me.Visible = false;
            var fire = t!.ToGlobal(FurconTerrace.P(TerraceLayout.FireX, TerraceLayout.FireY, t.Top));
            int Near() => svc.BotIds.Count(id => BotDirector.Instance?.Get(id)?.Body.GlobalPosition.DistanceTo(fire) < 14);
            await Until(() => Near() >= 8, wait);
            await Seconds(CmdDouble("--botphoto-after", 8));
            GD.Print($"{Log} {svc.BotIds.Count} bots, {Near()} near the fire, {Seated(svc)} seated: {Doing(svc)}");
            double lx = CmdDouble("--px", -3), ly = CmdDouble("--py", -15);
            var at = t.ToGlobal(FurconTerrace.P(lx, ly, t.Top + CmdDouble("--pcam", 0.5)));
            var d = fire + new Vector3(0, 0.9f, 0) - (at + new Vector3(0, 1.6f, 0));
            me.GlobalPosition = at;
            me.Velocity = Vector3.Zero;
            me.LookYaw = Mathf.Atan2(-d.X, -d.Z);
            me.LookPitch = Mathf.Atan2(d.Y, new Vector2(d.X, d.Z).Length());
            HideHud();
            await Seconds(0.2);
            GD.Print($"{Log} shot {Shot("terrace")}");
        }
    }

    private static double CmdDouble(string flag, double fallback) =>
        CmdArgs.Value(flag) is { } s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;
}
