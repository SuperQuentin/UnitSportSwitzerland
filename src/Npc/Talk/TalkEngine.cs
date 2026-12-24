using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnitSport.Adventure.Errands;
using UnitSport.Npc.Model;
using UnitSport.Npc.News;

namespace UnitSport.Npc.Talk;

/// <summary>What the engine needs of the game. Everything is a function, so the engine is plain C# and tests run it with fakes.</summary>
public sealed class TalkHost
{
    /// <summary>The NPC's sheet and place now; null when it is gone.</summary>
    public required Func<string, TalkContext?> Context { get; init; }
    /// <summary>Metres between a peer's body and an NPC; null when either is unknown.</summary>
    public required Func<long, string, double?> Distance { get; init; }
    public Func<string, string, double?> Apart { get; init; } = (_, _) => null;
    public Func<DateTime> UtcNow { get; init; } = () => DateTime.UtcNow;
    /// <summary>A steady clock in seconds.</summary>
    public Func<double> Now { get; init; } = () => Environment.TickCount64 / 1000.0;
    public Func<NewsBook> News { get; init; } = () => NewsBook.Empty;
    /// <summary>The server's own model (or, with no server, the player's); null for none.</summary>
    public INpcModel? ServerModel { get; init; }
    /// <summary>The peer has a model of its own the server may ask.</summary>
    public Func<long, bool> HasModel { get; init; } = _ => false;
    /// <summary>Asks a peer's model for the text of a turn (peer, request, NPC, turn number, words as they arrive, cancel): the raw reply, null when none came.</summary>
    public Func<long, NpcRequest, string, int, Action<string>?, CancellationToken, Task<string?>>? AskPeer { get; init; }
    /// <summary>The peer's text was refused: a strike against it (<see cref="TalkAsks.Refused"/>).</summary>
    public Action<long> PeerRefused { get; init; } = _ => { };
    /// <summary>Chat mutes the peer: its model's text is not taken.</summary>
    public Func<long, bool> IsMuted { get; init; } = _ => false;
    public Func<long, string> NameOf { get; init; } = _ => "";
    /// <summary>A line of the engine's reasoning for a log (<c>--npc-talk-trace</c>); null: none.</summary>
    public Action<string>? Trace { get; init; }
    public TalkWritten Written { get; init; } = TalkWritten.Empty;
    /// <summary>How long a player waits for the model before the written line speaks, s (measured, docs/notes/npc/conversations.md).</summary>
    public const double DefaultPatience = 6;
    public double Patience { get; init; } = DefaultPatience;
    /// <summary>Model requests at once for prefetching (the three replies of one turn).</summary>
    public int MaxParallel { get; init; } = 3;
    /// <summary>A body this close may open a conversation, m.</summary>
    public double OpenM { get; init; } = 8;
    /// <summary>The least time between two answers of one peer, s.</summary>
    public double MinAnswerGap { get; init; } = 0.25;
}

/// <summary>A turn published: who sees it, what was picked to get here (empty for the first), by whom, and who wrote it (a peer, 0 for the server or the written lines).</summary>
/// <param name="Reason">Why no model wrote it: "no model", "late", "refused: ...", "news" (a news line by code); "" when a model did.</param>
public readonly record struct TalkShown(string NpcId, int TurnNo, TalkTurn Turn, IReadOnlyList<long> Viewers, string Chose, long ChosenBy, long Writer, string Reason = "");

public enum TalkAnswer { Ok, NoConversation, WrongTurn, BadChoice, Taken, TooFast, TooFar, Ended }

public enum TalkOpen { Ok, TooFar, Unknown }

/// <summary>A player as the engine sees it once a second: who, how fast, and the NPCs within <see cref="TalkMemoryBook.NearM"/> with their distance.</summary>
public sealed record TalkPlayer(long Peer, double Speed, IReadOnlyList<(string Npc, double Distance)> Near);

/// <summary>
/// The conversation, on the server (#2345; offline the client plays the server's part with this same class): it owns each NPC's turn number
/// and memory, asks for the text in order (the talking player's own model, the server's model, the written lines), prepares the greeting
/// when a player is near and the replies to all three answers while the player reads, and lets the first answer win. Text that came from a
/// model is validated here, whoever wrote it. Thread-safe: its state is behind one lock and events fire outside it.
/// </summary>
public sealed class TalkEngine : IDisposable
{
    private sealed class Session
    {
        public required string NpcId;
        public int TurnNo = -1;
        public TalkTurn? Turn;
        public long Writer;
        public string Reason = "";
        public bool Answered;
        public readonly List<TalkStep> Steps = [];
        public readonly HashSet<long> Viewers = [];
        public long Lead;
        public Task<Made>? Greeting;
        public CancellationTokenSource? GreetingCts;
        public readonly Task<Made>?[] Next = new Task<Made>?[TalkLimits.Options];
        public readonly CancellationTokenSource?[] NextCts = new CancellationTokenSource?[TalkLimits.Options];
        public NewsEntry? News;
        public bool NewsPicked;
        public double Touched, PreparedAt;
    }

    private readonly record struct Made(TalkTurn Turn, long Writer, string Reason);

    private sealed record Source(NpcRequest Request, long Peer, TalkBy By);

    /// <summary>
    /// How a turn is to be made. A model's line may get hand-written parts around it: the greeting or <see cref="Before"/> in front, and from
    /// <see cref="Tail"/> its line behind (the news remark; "" for the goodbye) with its question, answers and flags.
    /// </summary>
    private sealed record Plan(TalkTurn? Code, TalkTurn Written, List<Source> Sources, List<string> Asked, List<string> Said, List<string> Offered, string Greeting, string Facts,
        string Before, TalkTurn? Tail, string Subject);

    private readonly TalkHost _h;
    private readonly object _gate = new();
    private readonly Dictionary<string, Session> _sessions = [];
    private readonly Dictionary<long, string> _viewing = [];
    private readonly Dictionary<long, double> _lastAnswer = [];
    private readonly TalkMemoryBook _memory = new();
    private readonly TalkClaims _claims = new();
    private readonly TalkPlanner _planner = new();
    private double _modelDownUntil;
    private int _inflight;
    private bool _disposed;

    public TalkEngine(TalkHost host) => _h = host;

    public TalkStats Stats { get; } = new();
    public TalkMemoryBook Memory => _memory;

    /// <summary>A turn was published, to its viewers.</summary>
    public event Action<TalkShown>? Shown;
    /// <summary>The words of a line as they stream in (only where the model runs in this process): NPC, turn number, the line so far.</summary>
    public event Action<string, int, string>? Partial;
    /// <summary>The NPC closed the conversation and its last answer came in: NPC and who was in it.</summary>
    public event Action<string, IReadOnlyList<long>>? Closed;

    public int SessionCount { get { lock (_gate) return _sessions.Count; } }

    public TalkTurn? Current(string npcId) { lock (_gate) return _sessions.GetValueOrDefault(npcId)?.Turn; }

    public int CurrentTurnNo(string npcId) { lock (_gate) return _sessions.GetValueOrDefault(npcId)?.TurnNo ?? -1; }

    public IReadOnlyList<long> ViewersOf(string npcId) { lock (_gate) return _sessions.GetValueOrDefault(npcId)?.Viewers.ToArray() ?? []; }

    public string? NpcOf(long peer) { lock (_gate) return _viewing.GetValueOrDefault(peer); }

    /// <summary>NPCs with a greeting prepared or a conversation going for a player (the "at most 3 talking near a player" the planner holds).</summary>
    public int Warm(long peer)
    {
        lock (_gate) return WarmFor(peer);
    }

    private int WarmFor(long peer) => _sessions.Values.Count(s => s.Lead == peer && (s.Greeting != null || s.Turn != null));

    // ---- once a second -------------------------------------------------------------------------------------------

    /// <summary>The planner and the sweeps: prepares greetings for the NPCs a player has stayed near, drops what nobody needs.</summary>
    public void Tick(IReadOnlyList<TalkPlayer> players)
    {
        double now = _h.Now();
        var prepare = new List<(long, string)>();
        lock (_gate)
        {
            var near400 = new HashSet<string>();
            foreach (var p in players)
            {
                foreach (var (npc, d) in p.Near) if (d <= TalkMemoryBook.NearM) near400.Add(npc);
                if (!AnyModel(p.Peer)) continue;
                var near = p.Near.Where(n => n.Distance <= TalkPlanner.RangeM).ToList();
                foreach (string npc in _planner.Plan(p.Peer, now, p.Speed, near, WarmFor(p.Peer)))
                    if (!_sessions.TryGetValue(npc, out var s) || (s.Greeting == null && s.Turn == null)) prepare.Add((p.Peer, npc));
            }
            foreach (string gone in _memory.Sweep(now, near400.Contains))
            {
                _claims.Release(gone);
                if (_sessions.Remove(gone, out var dead)) Cancel(dead);
            }
            // a greeting nobody opened for two minutes is stale (the hour, the weather), and a session nobody was in for ten minutes is gone
            foreach (var s in _sessions.Values.ToList())
            {
                if (s.Viewers.Count > 0) continue;
                if (s.Greeting != null && now - s.PreparedAt > 120) { Cancel(s); s.Greeting = null; s.Lead = 0; }
                if (s.Greeting == null && s.Turn == null && now - s.Touched > 600) _sessions.Remove(s.NpcId);
            }
        }
        foreach (var (peer, npc) in prepare) Prepare(peer, npc);
    }

    /// <summary>The model changed (or went away): the greetings prepared from the old one are not used. Conversations going on are left alone.</summary>
    public void DropPrepared()
    {
        lock (_gate)
            foreach (var s in _sessions.Values.Where(x => x.Viewers.Count == 0 && x.Turn == null && x.Greeting != null))
            {
                Cancel(s);
                s.Greeting = null;
                s.Lead = 0;
            }
    }

    public void PeerGone(long peer)
    {
        string? npc;
        lock (_gate)
        {
            _planner.PeerGone(peer);
            _lastAnswer.Remove(peer);
            npc = _viewing.GetValueOrDefault(peer);
        }
        if (npc != null) Leave(peer, npc);
    }

    // ---- preparing -----------------------------------------------------------------------------------------------

    private bool AnyModel(long peer) =>
        (_h.HasModel(peer) && _h.AskPeer != null && !_h.IsMuted(peer)) || (_h.ServerModel is { Available: true } && _h.Now() >= _modelDownUntil);

    /// <summary>Starts the greeting of an NPC for a player who is near, so it is there when the player talks. No model, no preparing: the written line costs nothing.</summary>
    public void Prepare(long peer, string npcId)
    {
        lock (_gate)
        {
            if (_disposed || !AnyModel(peer)) return;
            var s = SessionOf(npcId);
            if (s.Greeting != null || s.Turn != null || s.Viewers.Count > 0) return;   // someone is talking to it: its conversation is not for a passer-by to take over
            if (_h.Context(npcId) == null) return;
            s.Lead = peer;
            StartGreeting(s, foreground: false);
        }
    }

    private Session SessionOf(string npcId)
    {
        if (!_sessions.TryGetValue(npcId, out var s)) _sessions[npcId] = s = new Session { NpcId = npcId };
        s.Touched = _h.Now();
        return s;
    }

    private void StartGreeting(Session s, bool foreground)
    {
        var plan = MakePlan(s, 0, []);
        if (plan == null) return;
        var cts = new CancellationTokenSource();
        var task = foreground ? RunAsync(s, 0, plan, cts.Token) : RunBudgeted(s, 0, plan, cts.Token);
        if (task == null) { cts.Dispose(); return; }
        s.GreetingCts = cts;
        s.PreparedAt = _h.Now();
        s.Greeting = task;
    }

    /// <summary>A prefetch: null when the model has no room for it now (the turn is then made when it is wanted).</summary>
    private Task<Made>? RunBudgeted(Session s, int turnNo, Plan plan, CancellationToken ct)
    {
        if (plan.Sources.Count == 0 || plan.Code != null) return RunAsync(s, turnNo, plan, ct);
        if (Interlocked.Increment(ref _inflight) > _h.MaxParallel)
        {
            Interlocked.Decrement(ref _inflight);
            return null;
        }
        return Task.Run(async () =>
        {
            try { return await RunAsync(s, turnNo, plan, ct).ConfigureAwait(false); }
            finally { Interlocked.Decrement(ref _inflight); }
        }, CancellationToken.None);
    }

    // ---- the plan of a turn (under the lock) ---------------------------------------------------------------------

    private static ulong Salt(string npcId, int turnNo, IReadOnlyList<TalkStep> steps, TalkContext c)
    {
        ulong h = ErrandHash.Of(npcId) ^ ErrandHash.Of(turnNo, c.Moment.Date.DayNumber);
        foreach (var st in steps) h = ErrandHash.Mix(h ^ ErrandHash.Of(st.Chose) ^ (ulong)st.Attitude);
        return h;
    }

    private Plan? MakePlan(Session s, int turnNo, List<TalkStep> steps)
    {
        var ctx = _h.Context(s.NpcId);
        if (ctx == null) return null;
        var memory = _memory.Of(s.NpcId, _h.Now());
        ulong salt = Salt(s.NpcId, turnNo, steps, ctx);
        string greeting = turnNo == 0 ? ctx.Sheet.Greeting : "";
        if (turnNo == NewsTurn && !s.NewsPicked)
        {
            s.NewsPicked = true;
            var items = _h.News().For(ctx.Canton, _h.UtcNow());
            s.News = TalkNews.Pick(ctx, items, _h.UtcNow(), id => _claims.Taken(id, s.NpcId, _h.Apart));
            if (s.News != null) _claims.Claim(s.News.Fact.Id, s.NpcId);
        }
        var written = WrittenTurn(s, ctx, memory, steps, turnNo, salt);
        var code = CodeTurn(s, ctx, memory, steps, salt);
        var sources = new List<Source>();
        string facts = "", before = "", subject = "";
        TalkTurn? tail = null;
        if (code == null)
        {
            if (steps.Count > 0) before = NewsReaction(steps[^1]) ?? "";
            if (turnNo >= TalkLimits.MaxTurns - 1 && steps.Count > 0)
                tail = _h.Written.Close(ctx, memory, steps[^1].Turn, (int)steps[^1].Attitude, salt, "", tail: true) with { Line = "" };
            else if (turnNo == NewsTurn && s.News != null) tail = TalkNews.Lead(ctx, s.News, salt);
            else if (turnNo > 0 || memory.Exchanges.Count == 0) subject = TalkPrompt.SubjectOf(ctx, turnNo);
            var request = TalkPrompt.Build(ctx, memory, steps, s.Lead != 0 ? _h.NameOf(s.Lead) : "", aside: tail?.Beat == "news-lead");
            facts = TalkPrompt.Facts(request, memory, steps);
            if (s.Lead != 0 && _h.HasModel(s.Lead) && _h.AskPeer != null && !_h.IsMuted(s.Lead)) sources.Add(new Source(request, s.Lead, TalkBy.PlayerModel));
            if (_h.ServerModel is { Available: true } && _h.Now() >= _modelDownUntil) sources.Add(new Source(request, 0, TalkBy.ServerModel));
        }
        _h.Trace?.Invoke($"plan {s.NpcId} turn {turnNo}: code {code != null}, sources {string.Join('+', sources.Select(x => x.By))}, lead {s.Lead}");
        return new Plan(code, written, sources, memory.Asked.Concat(steps.Select(x => x.Turn.Question)).ToList(), memory.Said.Concat(steps.Select(x => x.Turn.Line)).ToList(),
            steps.SelectMany(x => x.Turn.Options).ToList(), greeting, facts, before, tail, subject);
    }

    /// <summary>The turn an NPC who follows the news brings it up on.</summary>
    private const int NewsTurn = 2;

    /// <summary>The hand-written turn: what speaks when the model does not.</summary>
    private TalkTurn WrittenTurn(Session s, TalkContext ctx, TalkMemory memory, List<TalkStep> steps, int turnNo, ulong salt)
    {
        var w = _h.Written;
        if (steps.Count == 0) return w.First(ctx, memory, salt);
        var last = steps[^1];
        int choice = (int)last.Attitude;
        if (turnNo >= TalkLimits.MaxTurns - 1) return w.Close(ctx, memory, last.Turn, choice, salt, NewsReaction(last));
        if (turnNo == NewsTurn && s.News != null)
        {
            var lead = TalkNews.Lead(ctx, s.News, salt);
            string reaction = w.Reaction(last.Turn, choice, salt);
            return lead with { Line = Join(reaction, lead.Line), Told = lead.Told.Length > 0 ? Join(reaction, lead.Told) : "" };
        }
        return w.Next(ctx, memory, last.Turn, choice, salt, NewsReaction(last));
    }

    /// <summary>What the NPC says first after a news turn: the written answers of <see cref="TalkNews"/>; null for any other turn.</summary>
    private static string? NewsReaction(TalkStep last) => last.Turn.Beat switch
    {
        "news-full" => TalkNews.AfterFull[(int)last.Attitude],
        "news-lead" when last.Turn.MoreAt != (int)last.Attitude => TalkNews.AfterLead[(int)last.Attitude],
        _ => null,
    };

    /// <summary>A turn the code makes by itself, with no model: the checked news line, when it was asked for. Null for any other turn.</summary>
    private TalkTurn? CodeTurn(Session s, TalkContext ctx, TalkMemory memory, List<TalkStep> steps, ulong salt)
    {
        if (steps.Count == 0) return null;
        var last = steps[^1];
        if (last.Turn.MoreAt < 0 || last.Turn.MoreAt != (int)last.Attitude) return null;
        // the checked line, only while it is still true: a fact that expired meanwhile is not said
        if (s.News != null && s.News.Fact.Id == last.Turn.NewsId && s.News.Fact.Expires > _h.UtcNow()) return TalkNews.Full(s.News);
        return _h.Written.Next(ctx, memory, last.Turn, (int)last.Attitude, salt, "I have forgotten the details, to be honest.");
    }

    // ---- making the turn (off the lock) --------------------------------------------------------------------------

    private async Task<Made> RunAsync(Session s, int turnNo, Plan plan, CancellationToken ct)
    {
        Made Written(string why) => new(Greet(plan.Written, plan.Greeting), 0, why);
        string reason = "no model";
        try
        {
            if (plan.Code != null) return new Made(Greet(plan.Code, plan.Greeting), 0, "news");
            foreach (var src in plan.Sources)
            {
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    ct.ThrowIfCancellationRequested();
                    Stats.Ask();
                    var (text, none) = await AskAsync(src, plan, s.NpcId, turnNo, ct).ConfigureAwait(false);
                    _h.Trace?.Invoke($"turn {turnNo} of {s.NpcId} from {src.By}: {(text == null ? "nothing" : text.Length + " chars")}");
                    if (text == null)
                    {
                        if (!reason.StartsWith("refused", StringComparison.Ordinal)) reason = none;
                        break;   // nothing came: the next source
                    }
                    // with a hand-written tail only the line was asked for, and only the line is read
                    var parse = plan.Tail == null ? TalkValidator.Parse(text) : TalkValidator.ParseLine(text);
                    string? problem = parse.Ok ? TalkQuality.Problem(parse.Turn!, plan.Asked, plan.Said, plan.Offered) : parse.Why;
                    problem ??= TalkNumbers.Problem(parse.Turn!, plan.Facts);
                    TalkTurn? turn = problem == null ? Compose(parse.Turn!, plan) : null;
                    if (turn == null)
                    {
                        problem ??= "a line too long for what goes with it";
                        reason = "refused: " + problem;
                        Stats.Reject(problem);
                        _h.Trace?.Invoke($"turn {turnNo} of {s.NpcId} from {src.By} rejected: {problem}");
                        if (src.By == TalkBy.PlayerModel && !parse.Ok) _h.PeerRefused(src.Peer);
                        continue;
                    }
                    Stats.Good();
                    return new Made(turn with { By = src.By }, src.By == TalkBy.PlayerModel ? src.Peer : 0, "");
                }
            }
            if (plan.Sources.Count > 0 && !ct.IsCancellationRequested) Stats.Fell();
            return Written(reason);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) { _h.Trace?.Invoke($"turn {turnNo} of {s.NpcId} failed: {e}"); Stats.Fell(); return Written("error"); }
    }

    private static TalkTurn Greet(TalkTurn t, string greeting)
    {
        if (greeting.Length == 0 || t.Line.StartsWith(greeting, StringComparison.OrdinalIgnoreCase)) return t;
        return t with { Line = greeting + "! " + t.Line };
    }

    /// <summary>What goes in front of a model's <paramref name="line"/>: the greeting unless the line starts with it, else the written reaction.</summary>
    private static string Front(Plan plan, string line)
    {
        string g = plan.Greeting;
        if (g.Length == 0) return plan.Before;
        // while the line is still being written it may be the greeting's first letters
        return line.StartsWith(g, StringComparison.OrdinalIgnoreCase) || g.StartsWith(line, StringComparison.OrdinalIgnoreCase) ? "" : g + "!";
    }

    private static string Join(params string[] parts) => string.Join(' ', parts.Where(p => p.Length > 0));

    private static int Words(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>
    /// A model's turn with the hand-written parts of the plan, inside <see cref="TalkLimits"/>: only as many of its own leading sentences as
    /// fit are kept; null when not even the first one does.
    /// </summary>
    private static TalkTurn? Compose(TalkTurn said, Plan plan)
    {
        string front = Front(plan, said.Line), behind = plan.Tail?.Line ?? "";
        bool Fits(string own)
        {
            string whole = Join(front, own, behind);
            return whole.Length <= TalkLimits.LineChars && Words(whole) <= TalkLimits.LineWords;
        }
        string line = said.Line;
        if (!Fits(line))
        {
            var sentences = TwoStepNpcModel.SentenceEnd.Split(line);
            int n = sentences.Length - 1;
            while (n > 0 && !Fits(string.Join(' ', sentences.Take(n)))) n--;
            if (n == 0) return null;
            line = string.Join(' ', sentences.Take(n));
        }
        var turn = plan.Tail ?? said;
        return turn with
        {
            Line = Join(front, line, behind), Subject = plan.Subject,
            Told = plan.Tail is { Told.Length: > 0 } tail ? Join(front, line, tail.Told) : "",
        };
    }

    /// <summary>The raw reply of one source; with none, why: "late" or "no model".</summary>
    private async Task<(string? Text, string None)> AskAsync(Source src, Plan plan, string npcId, int turnNo, CancellationToken ct)
    {
        var so_far = new System.Text.StringBuilder();
        void Words(string piece)
        {
            if (Partial == null) return;
            lock (so_far)
            {
                so_far.Append(piece);
                if (PartialLine.Of(so_far.ToString()) is { Length: > 0 } line) Partial.Invoke(npcId, turnNo, Join(Front(plan, line), line));
            }
        }
        try
        {
            if (src.By == TalkBy.PlayerModel) return (await _h.AskPeer!(src.Peer, src.Request, npcId, turnNo, Words, ct).ConfigureAwait(false), "late");
            var reply = await _h.ServerModel!.Ask(src.Request, Words, ct).ConfigureAwait(false);
            if (reply.Ok) return (reply.Text, "");
            if (reply.State == NpcReplyState.TimedOut) { Stats.Timeout(); return (null, "late"); }
            if (reply.State == NpcReplyState.Unavailable) { Stats.Unavail(); lock (_gate) _modelDownUntil = Math.Max(_modelDownUntil, _h.Now() + 20); }
            return (null, "no model");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return (null, "late"); }
    }

    // ---- opening, answering, leaving -----------------------------------------------------------------------------

    /// <summary>A player opens the conversation with an NPC. Its first turn is shown to it (<see cref="Shown"/>) as soon as it is there, at the latest after the patience.</summary>
    public TalkOpen Open(long peer, string npcId)
    {
        Session s;
        Task<Made>? greeting = null;
        CancellationTokenSource? cts = null;
        bool join;
        lock (_gate)
        {
            if (_disposed || _h.Context(npcId) == null) return TalkOpen.Unknown;
            if (_h.Distance(peer, npcId) is not { } d || d > _h.OpenM) return TalkOpen.TooFar;
            if (_viewing.TryGetValue(peer, out var was) && was != npcId) LeaveLocked(peer, was);
            s = SessionOf(npcId);
            _viewing[peer] = npcId;
            // a greeting prepared for somebody else would greet this one by the other's name
            if (s.Turn == null && s.Viewers.Count == 0 && s.Greeting != null && s.Lead != peer && _memory.Of(npcId, _h.Now()).Exchanges.Count > 0)
            {
                Cancel(s);
                s.Greeting = null;
            }
            if (s.Viewers.Count == 0 || s.Lead == 0) s.Lead = peer;
            s.Viewers.Add(peer);
            join = s.Turn != null;
            if (!join)
            {
                if (s.Greeting == null) StartGreeting(s, foreground: true);
                greeting = s.Greeting;
                cts = s.GreetingCts;
            }
        }
        if (join) Resend(peer, npcId);
        else if (greeting != null) _ = Deliver(s, 0, greeting, cts, "", 0);
        return TalkOpen.Ok;
    }

    private void Resend(long peer, string npcId)
    {
        TalkShown shown;
        lock (_gate)
        {
            if (!_sessions.TryGetValue(npcId, out var s) || s.Turn == null) return;
            shown = new TalkShown(npcId, s.TurnNo, s.Turn, [peer], "", 0, s.Writer, s.Reason);
        }
        Shown?.Invoke(shown);
    }

    /// <summary>Waits for a turn at most the patience, then publishes it, or the written one when it did not come in time.</summary>
    private async Task Deliver(Session s, int turnNo, Task<Made> task, CancellationTokenSource? cts, string chose, long by)
    {
        Made made;
        try
        {
            var winner = await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(_h.Patience))).ConfigureAwait(false);
            if (winner == task && task.IsCompletedSuccessfully) made = task.Result;
            else
            {
                cts?.Cancel();
                Stats.Fell();
                made = WrittenNow(s, turnNo, "late");
            }
        }
        catch (Exception) { made = WrittenNow(s, turnNo, "error"); }
        Publish(s, turnNo, made, chose, by);
    }

    /// <summary>The written turn for a turn number, when the model did not come in time.</summary>
    private Made WrittenNow(Session s, int turnNo, string reason)
    {
        lock (_gate)
        {
            var ctx = _h.Context(s.NpcId);
            if (ctx == null) return new Made(new TalkTurn("Hello there.", "Can I help you?", ["Yes, please.", "Tell me more.", "No, thanks."]), 0, reason);
            var steps = s.Steps.Take(turnNo).ToList();
            var memory = _memory.Of(s.NpcId, _h.Now());
            var turn = WrittenTurn(s, ctx, memory, steps, turnNo, Salt(s.NpcId, turnNo, steps, ctx));
            return new Made(Greet(turn, turnNo == 0 ? ctx.Sheet.Greeting : ""), 0, reason);
        }
    }

    private void Publish(Session s, int turnNo, Made made, string chose, long by)
    {
        TalkShown shown;
        lock (_gate)
        {
            if (_disposed || s.TurnNo != turnNo - 1 || s.Viewers.Count == 0) return;
            s.TurnNo = turnNo;
            s.Turn = made.Turn;
            s.Writer = made.Writer;
            s.Reason = made.Reason;
            s.Answered = false;
            s.Greeting = null;
            if (made.Turn.Beat.Length > 0) _memory.Of(s.NpcId, _h.Now()).Use(made.Turn.Beat);
            Stats.Turn();
            shown = new TalkShown(s.NpcId, turnNo, made.Turn, s.Viewers.ToArray(), chose, by, made.Writer, made.Reason);
            var t = made.Turn;
            _h.Trace?.Invoke($"published npc={s.NpcId} turn={turnNo} by={t.By} beat={t.Beat} reason={made.Reason} chose=\"{chose}\" line=\"{t.Line}\" question=\"{t.Question}\" options=\"{string.Join('|', t.Options)}\"");
            if (!made.Turn.Ends && turnNo + 1 < TalkLimits.MaxTurns) Prefetch(s);
        }
        Shown?.Invoke(shown);
    }

    /// <summary>While the player reads: the replies to all three answers, as far as the model has room (the rest is made when the answer comes).</summary>
    private void Prefetch(Session s)
    {
        for (int i = 0; i < TalkLimits.Options; i++)
        {
            s.NextCts[i]?.Cancel();
            s.Next[i] = null;
            var steps = new List<TalkStep>(s.Steps) { new(s.Turn!, s.Turn!.Options[i], (Attitude)i) };
            var plan = MakePlan(s, s.TurnNo + 1, steps);
            if (plan == null || plan.Code != null || plan.Sources.Count == 0) continue;
            var cts = new CancellationTokenSource();
            var task = RunBudgeted(s, s.TurnNo + 1, plan, cts.Token);
            if (task == null) { cts.Dispose(); continue; }
            s.NextCts[i] = cts;
            s.Next[i] = task;
        }
    }

    /// <summary>A player (or a bot) picks an answer of the turn on show. The first one counts; one for another turn, from far away or too fast is refused.</summary>
    public TalkAnswer Answer(long peer, string npcId, int choice) => Answer(peer, npcId, null, choice);

    public TalkAnswer Answer(long peer, string npcId, int? turnNo, int choice)
    {
        Session s;
        Task<Made>? ready;
        CancellationTokenSource? cts;
        int next;
        string chose;
        lock (_gate)
        {
            if (_disposed || !_sessions.TryGetValue(npcId, out s!) || s.Turn == null || !s.Viewers.Contains(peer)) return TalkAnswer.NoConversation;
            if (turnNo is { } t && t != s.TurnNo) return TalkAnswer.WrongTurn;
            if (choice < 0 || choice >= TalkLimits.Options) return TalkAnswer.BadChoice;
            if (s.Answered) return TalkAnswer.Taken;
            double now = _h.Now();
            if (_lastAnswer.TryGetValue(peer, out double last) && now - last < _h.MinAnswerGap) return TalkAnswer.TooFast;
            if (_h.Distance(peer, npcId) is not { } d || d > _h.OpenM + 4) return TalkAnswer.TooFar;
            _lastAnswer[peer] = now;
            s.Answered = true;
            chose = s.Turn.Options[choice];
            if (s.Turn.Ends)
            {
                var who = s.Viewers.ToArray();
                EndLocked(s);
                Closed?.Invoke(npcId, who);
                return TalkAnswer.Ended;
            }
            // a news turn is not remembered: the memory is quoted to the model on a later visit, which is never to tell news
            if (s.Turn.NewsId.Length == 0) _memory.Of(npcId, now).Add(new TalkExchange(s.Turn.Line, s.Turn.Question, chose, (Attitude)choice, _h.NameOf(peer)));
            s.Steps.Add(new TalkStep(s.Turn, chose, (Attitude)choice));
            next = s.TurnNo + 1;
            ready = s.Next[choice];
            cts = s.NextCts[choice];
            // the other two replies are not needed: their requests stop, and the model server frees their slots
            for (int i = 0; i < TalkLimits.Options; i++)
                if (i != choice) s.NextCts[i]?.Cancel();
            Array.Clear(s.Next);
            Array.Clear(s.NextCts);
            if (ready == null)
            {
                var steps = new List<TalkStep>(s.Steps);
                var plan = MakePlan(s, next, steps);
                cts = new CancellationTokenSource();
                ready = plan == null ? Task.FromResult(new Made(WrittenTurn(s, _h.Context(npcId)!, _memory.Of(npcId, now), steps, next, 0), 0, "no model")) : RunAsync(s, next, plan, cts.Token);
            }
        }
        _ = Deliver(s, next, ready!, cts, chose, peer);
        return TalkAnswer.Ok;
    }

    /// <summary>A player stops talking (closes the panel, walks off, goes back to the errands). The last one out ends the conversation; the NPC keeps its memory.</summary>
    public void Leave(long peer, string npcId)
    {
        lock (_gate) LeaveLocked(peer, npcId);
    }

    private void LeaveLocked(long peer, string npcId)
    {
        _viewing.Remove(peer);
        if (!_sessions.TryGetValue(npcId, out var s)) return;
        s.Viewers.Remove(peer);
        if (s.Viewers.Count == 0) EndLocked(s);
    }

    /// <summary>The conversation is over: nothing prepared is kept, the NPC remembers, the next player is greeted afresh.</summary>
    private void EndLocked(Session s)
    {
        Cancel(s);
        foreach (long v in s.Viewers) _viewing.Remove(v);
        s.Viewers.Clear();
        s.Turn = null;
        s.TurnNo = -1;
        s.Answered = false;
        s.Steps.Clear();
        s.Greeting = null;
        s.NewsPicked = false;
        s.News = null;
        s.Lead = 0;
        _claims.Release(s.NpcId);
    }

    private static void Cancel(Session s)
    {
        s.GreetingCts?.Cancel();
        s.GreetingCts = null;
        for (int i = 0; i < s.NextCts.Length; i++)
        {
            s.NextCts[i]?.Cancel();
            s.NextCts[i] = null;
            s.Next[i] = null;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            foreach (var s in _sessions.Values) Cancel(s);
        }
    }
}

/// <summary>The <c>"line"</c> of a JSON reply still being written, as far as it has come: for the line to show word by word while the model streams.</summary>
public static class PartialLine
{
    public static string Of(string json)
    {
        int key = json.IndexOf("\"line\"", StringComparison.Ordinal);
        if (key < 0) return "";
        int colon = json.IndexOf(':', key + 6);
        if (colon < 0) return "";
        int open = json.IndexOf('"', colon + 1);
        if (open < 0) return "";
        var sb = new System.Text.StringBuilder();
        for (int i = open + 1; i < json.Length; i++)
        {
            char c = json[i];
            if (c == '"') break;
            if (c == '\\')
            {
                if (i + 1 >= json.Length) break;
                char n = json[++i];
                if (n == 'u') { i = Math.Min(json.Length - 1, i + 4); sb.Append('?'); continue; }
                sb.Append(n is 'n' or 't' or 'r' ? ' ' : n);
                continue;
            }
            sb.Append(c);
        }
        return sb.ToString();
    }
}
