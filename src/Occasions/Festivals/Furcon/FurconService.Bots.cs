using Godot;
using UnitSport.Avatar;
using UnitSport.Bots;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Net;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>The convention's bot options and the check-only synthetic room the bots walk in (#2342, phase 6).</summary>
public static class FurconBots
{
    /// <summary>Bots on site at the busiest hours: 16 (<see cref="FurconBotRules.DefaultCap"/>) unless <c>--furconbotcount N</c> says otherwise (0 = none, <c>--nofurconbots</c> too).</summary>
    public static int Cap { get; set; } = CmdArgs.Has("--nofurconbots") ? 0 : CmdArgs.Int("--furconbotcount") ?? FurconBotRules.DefaultCap;

    /// <summary>Checks: bots may appear within sight of a visitor (a probe stands at one spot).</summary>
    public static bool SpawnAnywhere { get; set; }

    /// <summary>
    /// Checks: the plan a probe's synthetic hotel stands as (the dedicated server builds no interior, <see cref="FurconInteriors.Override"/> says where a body is in
    /// it): a body at world (x, z) is at the plan point (x + RefX, z + RefZ), so the bots walk on the open ground and the rules read them as inside it.
    /// </summary>
    public static SyntheticRoom? Synthetic { get; set; }

    public sealed record SyntheticRoom(InteriorLayout Layout, float RefX, float RefZ);
}

/// <summary>
/// The convention's bots as the server keeps them (#2342, phase 6, <c>docs/notes/occasions/festival-furcon.md</c> "Bots"): a crowd of server-run bodies
/// (<see cref="BotDirector"/>, most of them in fursuits) that exists only while a visitor is on the site, grows and shrinks with the programme
/// (<see cref="FurconBotRules.Population"/>), arrives a couple at a time at a spot no visitor can see, and is freed again only out of sight. What each does is its
/// <see cref="FurconBrain"/>; here is only the head count, the seats they hold and the counters the checks read. Nothing is sent over the wire for it: a bot
/// is a body like any other.
/// </summary>
public partial class FurconService
{
    private readonly List<long> _botIds = [];
    private readonly HashSet<string> _seats = new(StringComparer.Ordinal);
    private double _nextBotStep;
    private int _spawnRound;

    /// <summary>Authority: bots put on site and freed since start (checks).</summary>
    public int BotsSpawned { get; private set; }

    /// <summary>Authority: the least distance from a visitor at which a bot ever appeared, m (checks: never in sight).</summary>
    public double ClosestArrival { get; private set; } = double.MaxValue;

    /// <summary>Authority: the greatest number of bots there at once (checks).</summary>
    public int MostBots { get; private set; }

    /// <summary>Authority: see <see cref="BotsSpawned"/>.</summary>
    public int BotsFreed { get; private set; }

    /// <summary>Authority: the convention's bots now (their ids).</summary>
    public IReadOnlyList<long> BotIds => _botIds;

    /// <summary>Authority: the head count the programme wants now (checks).</summary>
    public int BotWanted { get; private set; }

    /// <summary>Authority: the bots of this convention in a given activity (checks).</summary>
    public int BotsDoing(BotErrandKind kind)
    {
        int n = 0;
        foreach (long id in _botIds)
            if (BotDirector.Instance?.Get(id)?.Brain is FurconBrain b && b.Errand.Kind == kind) n++;
        return n;
    }

    private readonly Dictionary<string, int> _acts = new(StringComparer.Ordinal);

    /// <summary>A bot did something through a server method (<c>eat</c>, <c>drink</c>, <c>browse</c>, <c>meet</c>, <c>signup</c>, <c>cheer</c>, <c>walk</c>): the count the checks read.</summary>
    internal void Acted(string what) => _acts[what] = _acts.GetValueOrDefault(what) + 1;

    /// <summary>Authority: how many times bots did <paramref name="what"/> (checks).</summary>
    public int ActsOf(string what) => _acts.GetValueOrDefault(what);

    // ---- seats --------------------------------------------------------------------------------------

    /// <summary>A seat nobody sits on: takes it. False when a bot already has it.</summary>
    internal bool ClaimSeat(string key) => _seats.Add(key);

    internal void ReleaseSeat(string key) => _seats.Remove(key);

    /// <summary>Whether a seat is taken (by a bot of ours).</summary>
    internal bool SeatTaken(string key) => _seats.Contains(key);

    // ---- what the brains ask --------------------------------------------------------------------------

    /// <summary>The open meets a bot may still join (a place left over once the visitors' are kept free).</summary>
    internal List<int> OpenMeetIds(long bot)
    {
        var list = new List<int>();
        foreach (var m in _meets.All)
            if (m.Owner != bot && !m.Joined.Contains(bot) && m.Attending + MeetRules.BotReserve < MeetRules.MaxJoined) list.Add(m.Id);
        return list;
    }

    /// <summary>Bots on the contest's list now.</summary>
    internal int BotContestEntries() => _contest?.Contestants.Count(c => c.Bot && !c.Gone) ?? 0;

    internal IReadOnlyList<ProgrammeItem> NowItems() => State.Now.ToList();

    /// <summary>The sky hour as the programme reads it.</summary>
    internal double HourNow => (Hour ?? _festivals.Hour)();

    // ---- the head count (authority, once a second) -----------------------------------------------------

    private void BotStep()
    {
        var dir = BotDirector.Instance;
        if (!Authority || dir == null) return;
        // the dead and the vanished leave the list
        for (int i = _botIds.Count - 1; i >= 0; i--)
        {
            var b = dir.Get(_botIds[i]);
            if (b == null) { ForgetBot(_botIds[i]); _botIds.RemoveAt(i); }
            else if (!b.Alive) FreeBot(dir, i);
        }
        var visitors = Visitors();
        bool present = Running != null && State.On && visitors.Any(v => v.OnSite);
        int budget = Math.Min(FurconBots.Cap, BotDirector.MaxBots - (dir.Count - _botIds.Count));
        BotWanted = present ? FurconBotRules.Population(State.Now, budget) : 0;

        // the ones going home do not count: a crowd that is to grow calls them back before it takes a new face
        int going = 0;
        foreach (long id in _botIds)
            if (dir.Get(id)?.Brain is FurconBrain { Leaving: true }) going++;
        int staying = _botIds.Count - going;
        if (staying < BotWanted)
        {
            for (int k = 0; k < FurconBotRules.PerStep && staying < BotWanted; k++)
            {
                FurconBrain? back = null;
                foreach (long id in _botIds)
                    if (dir.Get(id)?.Brain is FurconBrain { Leaving: true } b) { back = b; break; }
                if (back != null) { back.Stay(); staying++; }
                else if (SpawnBot(dir, visitors)) staying++;
                else break;
            }
        }
        else if (staying > BotWanted)
        {
            // the surplus walks home (a bot never vanishes in front of a guest): the farthest from the visitors first
            for (int k = 0; k < FurconBotRules.PerStep && staying > BotWanted; k++)
            {
                FurconBrain? pick = null;
                double far = -1;
                foreach (long id in _botIds)
                {
                    if (dir.Get(id) is not { Brain: FurconBrain { Leaving: false } b } bot) continue;
                    double d = NearestVisitor(bot.Body.Global, visitors);
                    if (d > far) (pick, far) = (b, d);
                }
                if (pick == null) break;
                pick.SendHome();
                staying--;
            }
        }
        // those that have walked out of every visitor's sight are freed
        int freed = 0;
        for (int i = _botIds.Count - 1; i >= 0 && freed < FurconBotRules.PerStep; i--)
        {
            if (dir.Get(_botIds[i]) is not { Brain: FurconBrain { Leaving: true } } bot) continue;
            if (!FurconBotRules.CanVanish(NearestVisitor(bot.Body.Global, visitors))) continue;
            FreeBot(dir, i);
            freed++;
        }
    }

    /// <summary>A visitor: where it stands and whether it is at the convention.</summary>
    private readonly record struct Visitor(GlobalPos At, bool OnSite);

    private List<Visitor> Visitors()
    {
        var list = new List<Visitor>();
        foreach (long peer in _adventure.Peers)
        {
            if (!_adventure.Active(peer)) continue;
            var inside = FurconInteriors.Where(peer);
            // one inside a building stands at that building: its rooms' places say where
            if (inside is { } i)
            {
                string anchor = i.Layout.Type == BuildingType.ConHostel ? FurconPlace.HostelCommon : FurconPlace.HotelLobby;
                if (PlaceOf(anchor) is { } spot) list.Add(new Visitor(spot.At, true));
                continue;
            }
            if (PosOf(peer) is not { } at) continue;
            list.Add(new Visitor(at, Site is { } site && site.DistanceTo(at) <= site.RadiusM + FurconBotRules.PresenceReach));
        }
        return list;
    }

    private static double NearestVisitor(GlobalPos at, List<Visitor> visitors)
    {
        double best = double.MaxValue;
        foreach (var v in visitors) best = Math.Min(best, v.At.HorizontalDistanceTo(at));
        return best;
    }

    private bool SpawnBot(BotDirector dir, List<Visitor> visitors)
    {
        // a spot nobody can see: the station square or the terrace, whichever is far enough from every visitor (not the village shop: its spot is inside a building, a bot spawned there never got out)
        string[] spots = [FurconPlace.Terrace, FurconPlace.StationSquare, FurconPlace.Terrace];   // the terrace is the nearer to the hotel: two of three
        int round = _spawnRound++;   // also when nowhere is far enough, so that the next try lands elsewhere
        var rng = new Random(round * 31 + 7);
        double a = rng.NextDouble() * Math.Tau, r = 2 + rng.NextDouble() * 5;
        GlobalPos? at = null;
        for (int k = 0; k < spots.Length && at == null; k++)
        {
            if (PlaceOf(spots[(round + k) % spots.Length]) is not { } spot) continue;
            var there = spot.At.Moved(Math.Cos(a) * r, Math.Sin(a) * r);   // where it will stand is what must be out of sight, not the spot
            if (FurconBots.SpawnAnywhere || FurconBotRules.CanAppear(NearestVisitor(there, visitors))) at = there;
        }
        if (at is not { } pos) return false;
        var taken = dir.All.Select(b => b.Profile.Name).ToHashSet();
        var bot = dir.Add(pos, (float)(rng.NextDouble() * Math.Tau), BotProfile.For(_spawnRound, 0, BotDifficulty.Normal, taken));
        if (bot == null) return false;
        // the convention's look: a suit from the presets (most of them), no alien guests
        int number = bot.Number;
        bool suit = FurconBotRules.Suited(number);
        bot.Body.FursuitCode = suit ? Fursuits.ForSeed(number * 977 + 13).Encode() : "";
        if (Aliens.IsAlienBot(number)) { bot.Body.AppearanceBits = 0; bot.Body.OutfitBits = 0; }
        bot.Brain = new FurconBrain(this, bot, suit);
        bot.NextThink = BotDirector.Clock + rng.NextDouble() * 2;   // thinks staggered, never all in one frame
        _botIds.Add(bot.Id);
        BotsSpawned++;
        MostBots = Math.Max(MostBots, _botIds.Count);
        ClosestArrival = Math.Min(ClosestArrival, NearestVisitor(bot.Body.Global, visitors));
        GD.Print($"[furcon] bot {bot.Profile.Name} ({bot.Id}) arrives{(suit ? " in a suit" : "")} ({_botIds.Count}/{BotWanted})");
        return true;
    }

    private void FreeBot(BotDirector dir, int index)
    {
        long id = _botIds[index];
        if (dir.Get(id) is { Brain: FurconBrain brain }) brain.Release();
        dir.Remove(id);
        ForgetBot(id);
        _botIds.RemoveAt(index);
        BotsFreed++;
        GD.Print($"[furcon] bot {id} leaves ({_botIds.Count} left)");
    }

    private void ForgetBot(long id)
    {
        _heat.Remove(id);
        _told.Remove(id);
        _rest.Remove(id);
        _sat.Remove(id);
        _lastDrink.Remove(id);
        _walkers.Remove(id);
        _meets.PeerLeft(id);
        _contest?.Drop(id);
    }

    /// <summary>Authority: frees every bot at once (a check, or the server's end).</summary>
    public void ClearBots()
    {
        var dir = BotDirector.Instance;
        if (dir == null) return;
        for (int i = _botIds.Count - 1; i >= 0; i--) FreeBot(dir, i);
    }

    private void BotTick(double now)
    {
        if (now < _nextBotStep) return;
        _nextBotStep = now + 1.0;
        BotStep();
    }
}
