// Plain C#, no Godot: linked into the unit tests (docs/notes/occasions/festival-furcon.md, "Stage (phase 4)").

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// Where the ballroom's main stage and its dressing stand, worked out from the stage piece of a plan (#2342, phase 4). The plan's frame is x, z in
/// metres; a piece's <c>Turns</c> (quarter turns) says which way its front faces, <c>W</c> and <c>D</c> are its own width and depth whichever way it
/// faces, as for all furniture. The stage's own frame: <c>lx</c> across (the audience's right
/// is +lx), <c>lz</c> towards the audience, the origin its middle. A pure reading, so the server (which holds the stored plan) and every client agree.
/// </summary>
public readonly record struct StageGeo(float X, float Z, float Across, float Depth, int Turns, float Height)
{
    /// <summary>The apron the generator keeps clear before the stage: the contest's and the dancers' floor, m deep.</summary>
    public const float Apron = 4f;

    /// <summary>
    /// The stage of its piece: <paramref name="w"/> across and <paramref name="d"/> deep, whichever way it is turned. They used to be swapped for a stage facing
    /// sideways (the real hotel's): its puppet booth stood 0.8 m behind the ballroom's wall (playtest of 22 Dec 2026, note 8), its lights on a 4 m bar.
    /// </summary>
    public static StageGeo Of(float x, float z, float w, float d, int turns, float height) => new(x, z, w, d, ((turns % 4) + 4) % 4, height);

    private double Theta => Turns * Math.PI / 2;

    /// <summary>The way the front faces, in the plan's x, z.</summary>
    public (float X, float Z) Front => ((float)Math.Round(Math.Sin(Theta)), (float)Math.Round(Math.Cos(Theta)));

    /// <summary>A point of the stage's own frame as the plan's (x, z).</summary>
    public (float X, float Z) ToPlan(float lx, float lz)
    {
        double c = Math.Cos(Theta), s = Math.Sin(Theta);
        return ((float)(X + lx * c + lz * s), (float)(Z - lx * s + lz * c));
    }

    /// <summary>A plan point in the stage's own frame.</summary>
    public (float Lx, float Lz) ToLocal(float px, float pz)
    {
        double c = Math.Cos(Theta), s = Math.Sin(Theta), dx = px - X, dz = pz - Z;
        return ((float)(dx * c - dz * s), (float)(dx * s + dz * c));
    }

    /// <summary>Whether a plan point is on the stage or its apron (what counts as dancing on the stage): the stage's footprint and the clear strip before it.</summary>
    public bool OnStage(float px, float pz, float margin = 0.3f)
    {
        var (lx, lz) = ToLocal(px, pz);
        return Math.Abs(lx) <= Across / 2 + margin && lz >= -Depth / 2 - margin && lz <= Depth / 2 + Apron;
    }

    /// <summary>The booth's middle on the stage deck: the back third, the front facing the audience.</summary>
    public (float X, float Z) Booth => ToPlan(0, -Depth / 2 + 1.0f);

    /// <summary>
    /// The sign-up stand: before the stage, beside the apron, on the side of it with more room (a candidate inside the room's box first). The room is the
    /// ballroom's rectangle in the plan (x0, z0, x1, z1).
    /// </summary>
    public (float X, float Z) Stand(float x0, float z0, float x1, float z1)
    {
        float off = Across / 2 + 1.4f, lz = Depth / 2 + 1.0f;
        foreach (float side in new[] { -1f, 1f })
        {
            var p = ToPlan(side * off, lz);
            if (p.X > x0 + 0.6f && p.X < x1 - 0.6f && p.Z > z0 + 0.6f && p.Z < z1 - 0.6f) return p;
        }
        return ToPlan(0, Depth / 2 + Apron + 0.8f);
    }

    /// <summary>A rectangle of the plan in the stage's frame.</summary>
    public FloorRect ToLocal(FloorRect plan)
    {
        var (ax, az) = ToLocal(plan.X0, plan.Z0);
        var (bx, bz) = ToLocal(plan.X1, plan.Z1);
        return new FloorRect(Math.Min(ax, bx), Math.Min(az, bz), Math.Max(ax, bx), Math.Max(az, bz));
    }

    /// <summary>The light heads' places along the stage's front edge (their own frame's lx), up to four, inside the stage's width.</summary>
    public static float[] HeadXs(float across)
    {
        int n = across >= 6f ? 4 : 2;
        var xs = new float[n];
        for (int i = 0; i < n; i++) xs[i] = (i - (n - 1) / 2f) * Math.Min(2.4f, (across - 1f) / Math.Max(1, n - 1));
        return xs;
    }
}

/// <summary>
/// The contest's rules (#2342, phase 4): the plan's numbers and the pure judging, shared by the server's <see cref="ContestRun"/>, its tests and
/// the net check. Score = the audience's cheers (one point-ten each, a bot's half) plus a small server-judged style score from the replicated dance
/// state; bots may enter but never place or get paid.
/// </summary>
public static class ContestRules
{
    /// <summary>A contestant's turn on the stage, s (the plan's 45).</summary>
    public const double TurnSeconds = 45;

    /// <summary>The changeover between two turns, s: nobody cheers or dances for score in it.</summary>
    public const double BreakSeconds = 4;

    /// <summary>How long sign-ups stay open after the first entry (the round starts then, or when the list is full), s.</summary>
    public const double SignUpSeconds = 40;

    /// <summary>How long the results card stands, s.</summary>
    public const double ResultsSeconds = 40;

    /// <summary>The most contestants a round takes (a round of 6 runs about five minutes).</summary>
    public const int MaxContestants = 6;

    /// <summary>The last places of a round are kept for visitors: a bot never takes one (so a bot round never fills the list a person wants), phase 6.</summary>
    public const int BotReserve = 2;

    /// <summary>The most bots a round takes.</summary>
    public const int MaxBotContestants = MaxContestants - BotReserve;

    /// <summary>What one human cheer is worth to a contestant's score; a bot's cheer is <see cref="BotWeight"/> of it.</summary>
    public const double CheerPoints = 10, BotWeight = 0.5;

    /// <summary>The style score's ceiling: it breaks ties and rewards dancing, it never outweighs one cheer by much.</summary>
    public const double StyleMax = 6;

    /// <summary>Batzen for the top three, for a turn danced and for the Halloween edition's spookiest suit.</summary>
    public static readonly int[] PlaceBatzen = [40, 25, 15];

    public const int ParticipationBatzen = 5, SpookiestBatzen = 10;

    /// <summary>The share of a turn a contestant must have danced for the participation Batzen.</summary>
    public const double DancedShare = 0.33;

    /// <summary>The style score 0..1: how much of the turn was spent dancing on the stage (70 %), and how many different moves (30 %: three make it full).</summary>
    public static double Style(int danceSamples, int samples, int distinctMoves)
    {
        if (samples <= 0 || danceSamples <= 0) return 0;
        double share = Math.Clamp((double)danceSamples / samples, 0, 1);
        double variety = Math.Clamp((distinctMoves - 1) / 2.0, 0, 1);
        return 0.7 * share + 0.3 * variety;
    }

    /// <summary>Weight of one cheer: a bot's counts half.</summary>
    public static double CheerWeight(bool bot) => bot ? BotWeight : 1.0;

    /// <summary>A contestant's total from the weighted cheers and the style share.</summary>
    public static double Score(double cheers, double style) => cheers * CheerPoints + style * StyleMax;

    /// <summary>"2.5" or "3": a cheer count as shown (halves from a bot).</summary>
    public static string Cheers(double cheers) => cheers.ToString(cheers % 1 == 0 ? "0" : "0.0", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The Halloween edition is on when the running contest row is the Halloween one.</summary>
    public static bool Spooky(IEnumerable<ProgrammeItem> now) => now.Any(i => i.Activity == FurconActivity.DanceContest && i.Edition == FurconProgramme.HalloweenEdition);
}

/// <summary>What a contest tick changed.</summary>
public enum ContestEvent { None, TurnStarted, Finished, Closed }

/// <summary>Where a contest round stands: closed (none), sign-ups open, a turn on, the results card.</summary>
public enum ContestPhase { Closed = 0, SignUp = 1, Turn = 2, Results = 3 }

/// <summary>One entry of a round.</summary>
public sealed class Contestant
{
    public long Peer;
    public string Name = "";
    public bool Bot, Suit, Gone;

    /// <summary>Weighted cheers: 1 a human, 0.5 a bot.</summary>
    public double Cheers;

    /// <summary>Who cheered for this turn (one cheer each).</summary>
    public readonly HashSet<long> Voters = [];

    public int Samples, DanceSamples;
    public readonly HashSet<int> Moves = [];

    /// <summary>The style score now (0..1).</summary>
    public double Style => ContestRules.Style(DanceSamples, Samples, Moves.Count);

    public double Score => ContestRules.Score(Cheers, Style);

    /// <summary>The place won, 1..3, or 0 (a bot never places; a human needs a score above zero).</summary>
    public int Place;

    /// <summary>The Halloween edition's spookiest suit.</summary>
    public bool Spookiest;

    /// <summary>Danced enough of the turn for the participation Batzen.</summary>
    public bool Danced => Samples > 0 && (double)DanceSamples / Samples >= ContestRules.DancedShare;
}

/// <summary>
/// One round of the dance contest (#2342, phase 4), pure and driven by a clock the caller passes (the server's shared time): sign-ups open on the first
/// entry, the round starts after <see cref="ContestRules.SignUpSeconds"/> (or when full), the server fixes the order (a seeded shuffle, so nobody picks
/// their slot), each contestant has a 45 s turn, the cheers of a turn count only for its dancer, then the standings are made: the top three humans place, a
/// Halloween edition adds the spookiest suit. The server samples the dancer's replicated state once a second and pays at <see cref="ContestEvent.Finished"/>.
/// </summary>
public sealed class ContestRun
{
    private readonly int _seed;
    private double _phaseStart, _signUpEnds;

    public ContestRun(int seed) => _seed = seed;

    public ContestPhase Phase { get; private set; } = ContestPhase.Closed;

    /// <summary>The entries: in sign-up order while signing up, then the turn order.</summary>
    public List<Contestant> Contestants { get; } = [];

    /// <summary>The turn on (index into <see cref="Contestants"/>), or -1.</summary>
    public int Turn { get; private set; } = -1;

    /// <summary>When the turn on began (the caller's clock).</summary>
    public double TurnStart => _phaseStart;

    /// <summary>When sign-ups close (the caller's clock), while they are open.</summary>
    public double SignUpEnds => _signUpEnds;

    /// <summary>When the results card goes away.</summary>
    public double ResultsEnd { get; private set; }

    public Contestant? Current => Turn >= 0 && Turn < Contestants.Count ? Contestants[Turn] : null;

    /// <summary>Seconds left of the turn on (0 in the changeover), by the caller's clock.</summary>
    public double TurnLeft(double now) => Phase == ContestPhase.Turn ? Math.Max(0, _phaseStart + ContestRules.TurnSeconds - now) : 0;

    /// <summary>Whether cheers count now: a turn on and not in its changeover.</summary>
    public bool Cheering(double now) => Phase == ContestPhase.Turn && Current is { Gone: false } && now >= _phaseStart && now < _phaseStart + ContestRules.TurnSeconds;

    /// <summary>Signs a peer up; null when entered, else why not. Opens the sign-up window on the first entry.</summary>
    public string? SignUp(long peer, string name, bool bot, bool suit, double now)
    {
        if (Phase is ContestPhase.Turn or ContestPhase.Results) return "The round has begun: sign up for the next one.";
        if (Contestants.Exists(c => c.Peer == peer)) return "You are on the list.";
        if (Contestants.Count >= ContestRules.MaxContestants) return "The list is full.";
        if (bot && Contestants.Count(c => c.Bot) >= ContestRules.MaxBotContestants) return "The last places are for visitors.";
        Contestants.Add(new Contestant { Peer = peer, Name = name, Bot = bot, Suit = suit });
        if (Phase == ContestPhase.Closed)
        {
            Phase = ContestPhase.SignUp;
            _signUpEnds = now + ContestRules.SignUpSeconds;
        }
        return null;
    }

    /// <summary>A contestant left the world: a turn they have not had is skipped, one on ends now.</summary>
    public void Drop(long peer)
    {
        foreach (var c in Contestants)
            if (c.Peer == peer) c.Gone = true;
    }

    /// <summary>Advances by the caller's clock; what changed.</summary>
    public ContestEvent Update(double now)
    {
        switch (Phase)
        {
            case ContestPhase.SignUp when now >= _signUpEnds || Contestants.Count >= ContestRules.MaxContestants:
                Order();
                Turn = -1;
                return NextTurn(now);
            case ContestPhase.Turn:
                if (now < _phaseStart + ContestRules.TurnSeconds + ContestRules.BreakSeconds && !(Current is { Gone: true })) return ContestEvent.None;
                return NextTurn(now);
            case ContestPhase.Results when now >= ResultsEnd:
                Reset();
                return ContestEvent.Closed;
        }
        return ContestEvent.None;
    }

    /// <summary>Closes the sign-ups now (an admin's word): the round starts with who is on the list. Nothing without an entrant.</summary>
    public ContestEvent Begin(double now)
    {
        if (Phase != ContestPhase.SignUp || Contestants.TrueForAll(c => c.Gone)) return ContestEvent.None;
        _signUpEnds = now;
        return Update(now);
    }

    /// <summary>Ends the turn on now (an admin's word): what it was given counts, the next dancer comes up, after the last the results.</summary>
    public ContestEvent EndTurn(double now) => Phase == ContestPhase.Turn ? NextTurn(now) : ContestEvent.None;

    private ContestEvent NextTurn(double now)
    {
        do Turn++; while (Turn < Contestants.Count && Contestants[Turn].Gone);
        if (Turn >= Contestants.Count)
        {
            Turn = -1;
            Phase = ContestPhase.Results;
            ResultsEnd = now + ContestRules.ResultsSeconds;
            Standings();
            return ContestEvent.Finished;
        }
        Phase = ContestPhase.Turn;
        _phaseStart = now;
        return ContestEvent.TurnStarted;
    }

    /// <summary>The order is the server's: a seeded shuffle of the sign-up list.</summary>
    private void Order()
    {
        var rng = new Random(_seed);
        for (int i = Contestants.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (Contestants[i], Contestants[j]) = (Contestants[j], Contestants[i]);
        }
    }

    /// <summary>A cheer from <paramref name="voter"/> for the dancer on; null when counted, else why not. The caller has checked that the voter stands in the ballroom.</summary>
    public string? Cheer(long voter, bool voterBot, double now)
    {
        if (Current is not { } dancer || Phase != ContestPhase.Turn) return "No one is dancing for a vote.";
        if (!Cheering(now)) return "The next dancer is coming up: wait for the turn.";
        if (voter == dancer.Peer) return "You cannot cheer for yourself.";
        if (!dancer.Voters.Add(voter)) return "You have cheered for this dancer.";
        dancer.Cheers += ContestRules.CheerWeight(voterBot);
        return null;
    }

    /// <summary>One look at the dancer: dancing on the stage with this dance id (0 not dancing). Counts only while cheers do.</summary>
    public void Sample(bool dancingOnStage, int danceId, double now)
    {
        if (Current is not { } c || !Cheering(now)) return;
        c.Samples++;
        if (!dancingOnStage) return;
        c.DanceSamples++;
        c.Moves.Add(danceId);
    }

    /// <summary>The contestants best first: by score, then by cheers, then by the turn order.</summary>
    public List<Contestant> Ranking()
    {
        var order = Contestants.Select((c, i) => (c, i)).ToList();
        order.Sort((a, b) =>
        {
            int d = b.c.Score.CompareTo(a.c.Score);
            if (d != 0) return d;
            d = b.c.Cheers.CompareTo(a.c.Cheers);
            return d != 0 ? d : a.i.CompareTo(b.i);
        });
        return order.Select(x => x.c).ToList();
    }

    /// <summary>
    /// The top three humans with a score above zero take places 1..3 (a bot is ranked but never placed); the Halloween edition's spookiest suit goes to the
    /// human in a fursuit with the most cheers who did not win the contest.
    /// </summary>
    private void Standings()
    {
        int place = 0;
        foreach (var c in Ranking())
        {
            c.Place = 0;
            if (c.Bot || c.Score <= 0 || place >= ContestRules.PlaceBatzen.Length) continue;
            c.Place = ++place;
        }
        Contestant? spooky = null;
        foreach (var c in Contestants)
            if (!c.Bot && c.Suit && c.Place != 1 && c.Cheers > 0 && (spooky == null || c.Cheers > spooky.Cheers || c.Cheers == spooky.Cheers && c.Score > spooky.Score)) spooky = c;
        foreach (var c in Contestants) c.Spookiest = false;
        if (spooky != null) spooky.Spookiest = true;
    }

    /// <summary>The Batzen the standings give a contestant: the place's prize, the turn danced, and the spookiest suit when that edition runs (humans only).</summary>
    public static int Prize(Contestant c, bool spookyEdition)
    {
        if (c.Bot) return 0;
        int batzen = c.Place is >= 1 and <= 3 ? ContestRules.PlaceBatzen[c.Place - 1] : c.Danced ? ContestRules.ParticipationBatzen : 0;
        if (spookyEdition && c.Spookiest) batzen += ContestRules.SpookiestBatzen;
        return batzen;
    }

    private void Reset()
    {
        Phase = ContestPhase.Closed;
        Contestants.Clear();
        Turn = -1;
    }
}

/// <summary>A rectangle of the floor, m, in the stage's frame (x across, z out over the floor) or the plan's.</summary>
public readonly record struct FloorRect(float X0, float Z0, float X1, float Z1);

/// <summary>
/// The pool a round beam lays on the floor (#2342): the ellipse where a cone of half angle <paramref name="half"/> from a lamp <c>height</c> m up, aimed at a point
/// (dx, dz) from under it, meets the floor. The drawn cone ends in exactly this ellipse and the light goes no farther than its far edge.
/// </summary>
public readonly record struct LightPool(float X, float Z, float DirX, float DirZ, float Long, float Wide, float Far)
{
    /// <summary>The pool: its middle from under the lamp, the way it is drawn out, its half length and half width, and how far its far edge is from the lamp.</summary>
    public static LightPool Of(float dx, float dz, float height, float half)
    {
        float r = MathF.Sqrt(dx * dx + dz * dz), tilt = MathF.Atan2(r, height);
        float ux = r > 1e-4f ? dx / r : 0, uz = r > 1e-4f ? dz / r : 1;
        float near = height * MathF.Tan(tilt - half), far = height * MathF.Tan(tilt + half), mid = (near + far) / 2;
        float sin = MathF.Sin(half), cos = MathF.Cos(tilt);
        return new LightPool(ux * mid, uz * mid, ux, uz, (far - near) / 2, height * sin / MathF.Sqrt(cos * cos - sin * sin), height / MathF.Cos(tilt + half));
    }

    /// <summary>The pool's half extents along x and z.</summary>
    public (float X, float Z) Extents => (MathF.Sqrt(Long * DirX * (Long * DirX) + Wide * DirZ * (Wide * DirZ)), MathF.Sqrt(Long * DirZ * (Long * DirZ) + Wide * DirX * (Wide * DirX)));
}

/// <summary>
/// Which song the ballroom plays since when (#2342, playtest of 22 Dec 2026, note 6): the server's, pure, on the clock the caller passes. Songs follow one
/// another at a party; a contest turn starts one from its beginning, on the turn's own start. It used to be one loop counted from the clock's zero, so a turn
/// began wherever that loop happened to be, near its end as often as not.
/// </summary>
public sealed class StageMusic
{
    /// <summary>The most songs that wait, and the shortest that may, s: one lasts a contest turn and its changeover.</summary>
    public const int MaxQueued = 5;
    public const double Shortest = ContestRules.TurnSeconds + ContestRules.BreakSeconds;

    private readonly List<int> _queue = [];
    private double _turn = double.NaN;

    /// <summary>The song on, or -1 while silent.</summary>
    public int Song { get; private set; } = -1;

    /// <summary>When it started (the caller's clock).</summary>
    public double Start { get; private set; }

    public IReadOnlyCollection<int> Queued => _queue;

    /// <summary>Puts a song of this length next; false when it is too short, on or waiting already, or the queue is full.</summary>
    public bool Queue(int song, double length)
    {
        if (length < Shortest || song == Song || _queue.Contains(song) || _queue.Count >= MaxQueued) return false;
        _queue.Add(song);
        return true;
    }

    /// <summary>
    /// Advances to <paramref name="now"/>; true when the song or its start changed. <paramref name="turnStart"/> is the contest turn's on, or NaN;
    /// <paramref name="house"/> plays when nothing waits (-1: none known); <paramref name="length"/> is a song's, 0 for one that is gone.
    /// </summary>
    public bool Step(bool wanted, double now, double turnStart, int house, Func<int, double> length)
    {
        if (!wanted)
        {
            _turn = double.NaN;
            if (Song < 0) return false;
            Song = -1;
            Start = 0;
            return true;
        }
        if (!double.IsNaN(turnStart) && turnStart != _turn)
        {
            _turn = turnStart;
            return Play(turnStart);
        }
        if (Song < 0) return Play(now);
        double end = Start + length(Song);
        // the next song follows on the beat the last one ended, unless that is long past (a clock that jumped)
        return now >= end && Play(now - end < 3 ? end : now);

        bool Play(double at)
        {
            int before = Song, next = house;
            while (_queue.Count > 0)
            {
                int q = _queue[0];
                _queue.RemoveAt(0);
                if (length(q) <= 0) continue;
                next = q;
                break;
            }
            if (next < 0 || length(next) <= 0) { Song = -1; Start = 0; return before >= 0; }
            Song = next;
            Start = at;
            return true;
        }
    }

    /// <summary>Leaves the song on for the next one (the queue's, else the house's) at <paramref name="now"/>; true when one was on.</summary>
    public bool Skip(double now, int house, Func<int, double> length)
    {
        if (Song < 0) return false;
        Start = now - length(Song);   // it ends here: Step plays what follows
        return Step(true, now, double.NaN, house, length);
    }

    public void Clear()
    {
        _queue.Clear();
        _turn = double.NaN;
        Song = -1;
        Start = 0;
    }
}

/// <summary>The parties and the end-party fireworks (#2342, phase 4): when the ballroom's music and lights are on, and what the rig does at a time.</summary>
public static class PartyRules
{
    /// <summary>The rat beat the ballroom plays: its tempo and the first beat's offset (<c>CdLibrary.RatBeatBpm</c>, <c>RatBeatOffset</c>).</summary>
    public const double Bpm = 132.5, FirstBeat = 0.10;

    /// <summary>Beats a second.</summary>
    public const double BeatsPerSecond = Bpm / 60.0;

    /// <summary>The end party's fireworks fall in the small hours of the Sunday: the sky crossing this hour on festival day 5.</summary>
    public const double FireworksHour = 2.0;

    /// <summary>The party lights and music run: a Thursday dance party, the end party (Halloween's costume ball is the same row's edition).</summary>
    public static bool PartyOn(IEnumerable<ProgrammeItem> now) => now.Any(i => i.Activity is FurconActivity.Party or FurconActivity.EndParty);

    /// <summary>The ballroom's speaker plays: a party, or a contest turn.</summary>
    public static bool MusicOn(bool party, ContestPhase contest) => party || contest == ContestPhase.Turn;

    /// <summary>
    /// The end party's fireworks start: on festival day 5 (the party runs past midnight into Sunday) when the sky clock crosses <see cref="FireworksHour"/>, or on
    /// the first look inside that hour (never again once past it, the hour before it counts as before).
    /// </summary>
    public static bool FireworksStarts(int day, double? lastHour, double hour) =>
        day == 5 && hour >= FireworksHour && hour < FireworksHour + 1 && (lastHour is null || lastHour < FireworksHour);

    /// <summary>The beat count at a shared time (continuous), what the crowd's shader reads.</summary>
    public static double Beat(double serverNow) => (serverNow - FirstBeat) * BeatsPerSecond;

    /// <summary>A light head's hue 0..1 at a time: each head a quarter round the wheel from the last, the wheel turning once every 8 s.</summary>
    public static float Hue(int head, double serverNow) => (float)(((head * 0.25 + serverNow / 8.0) % 1.0 + 1.0) % 1.0);

    /// <summary>A light head's sweep across, -1..1: from one side of its patch to the other and back over four beats, the heads in a wave.</summary>
    public static float Across(int head, double serverNow) => (float)Math.Sin((serverNow * BeatsPerSecond * 0.5 + head * 0.25) * Math.PI);

    /// <summary>A light head's sweep out over the floor, -1..1, slower: there and back over eight beats, the heads offset.</summary>
    public static float Along(int head, double serverNow) => (float)Math.Sin((serverNow * BeatsPerSecond * 0.25 + head * 0.4) * Math.PI);

    /// <summary>Half the angle of a head's beam, rad: the cone that is drawn, the light and its pool on the floor are all this wide.</summary>
    public const float BeamHalf = 0.105f;

    /// <summary>The most a head leans from straight down, rad: farther out its pool is a long smear.</summary>
    public const float MaxTilt = 0.96f;

    /// <summary>
    /// The patch of the floor a head's beam aims at, in the stage's frame: the dance <paramref name="floor"/> as far as the head reaches, less what its pool spreads
    /// round the point it aims at, so that a pool never leaves the floor (its rectangle is in the room, clear of the walls). The heads used to swing a radian
    /// either way whatever stood there: their pools and cones went out through the side walls (playtest of 22 Dec 2026, note 1).
    /// </summary>
    public static FloorRect Patch(FloorRect floor, float headX, float headZ, float height)
    {
        float reach = height * MathF.Tan(MaxTilt) / MathF.Sqrt(2);   // each way, so the corner of the patch is at MaxTilt
        float spread = height * (MathF.Tan(MaxTilt + BeamHalf) - MathF.Tan(MaxTilt));
        // a floor hardly wider than a pool: the reach, and with it the pool, comes in until something is left to sweep
        for (int i = 0; i < 6 && 2 * spread > 0.6f * Math.Min(floor.X1 - floor.X0, floor.Z1 - floor.Z0); i++) { reach *= 0.8f; spread = SpreadAt(reach); }
        float x0 = Math.Max(floor.X0 + spread, headX - reach), x1 = Math.Min(floor.X1 - spread, headX + reach);
        float z0 = Math.Max(floor.Z0 + spread, headZ), z1 = Math.Min(floor.Z1 - spread, headZ + reach);
        return new FloorRect(Math.Min(x0, x1), Math.Min(z0, z1), Math.Max(x0, x1), Math.Max(z0, z1));

        float SpreadAt(float r)
        {
            float t = MathF.Atan(r * MathF.Sqrt(2) / height);
            return height * (MathF.Tan(t + BeamHalf) - MathF.Tan(t));
        }
    }

    /// <summary>Where a head's beam meets the floor at a time: a point of its <see cref="Patch"/>.</summary>
    public static (float X, float Z) FloorSpot(int head, double serverNow, FloorRect patch) =>
        ((patch.X0 + patch.X1 + Across(head, serverNow) * (patch.X1 - patch.X0)) / 2, (patch.Z0 + patch.Z1 + Along(head, serverNow) * (patch.Z1 - patch.Z0)) / 2);

    /// <summary>The mirror ball's turn at a time, rad (a turn every 12 s).</summary>
    public static float BallTurn(double serverNow) => (float)((serverNow / 12.0 % 1.0) * Math.PI * 2);

    /// <summary>Dancers in the NPC crowd for a room of this floor area (m2): a crowd the room can hold, six to twenty-four.</summary>
    public static int CrowdSize(float roomArea) => Math.Clamp((int)(roomArea / 12f), 6, 24);
}
