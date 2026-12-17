using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using UnitSport.Adventure;
using UnitSport.Adventure.Errands;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.World;
using UnitSport.Npc.Model;
using UnitSport.Npc.News;
using UnitSport.Ui.Bubbles;

namespace UnitSport.Npc.Talk;

/// <summary>A turn as a player's screen gets it.</summary>
public readonly record struct TalkView(string NpcId, int TurnNo, TalkTurn Turn, string Chose, long ChosenBy, string Writer);

/// <summary>
/// Conversations with errand givers in the running game (#2345, docs/notes/npc/conversations.md): the Godot half of
/// <see cref="TalkEngine"/>. On the server (and offline, where this client plays the server's part) it feeds the engine the world: the
/// sheets, the bodies' distances, the model, the news; it sends each turn to the players in the conversation and the NPC's line to those
/// near. A client only asks to open, answer or leave, lends its own model when the server asks for a line, and shows what it is told.
/// A line from a client's model is untrusted: the engine validates it, whoever wrote it, and only a validated turn is ever sent on.
/// </summary>
public partial class NpcTalk : Node
{
    public const string NodeName = "NpcTalk";
    public const string WrittenPath = "res://assets/npc/talk.json";
    /// <summary>Players this near an NPC (not in its conversation) see its line over its head, m.</summary>
    public const double HearM = 40;
    private const double ContextLife = 90;
    private const int MaxClientAsks = TalkAsks.MaxOpenPerPeer;
    /// <summary>The seconds a client has to answer an ask of the server.</summary>
    private const double AskTtl = 16;

    public static NpcTalk? Instance { get; private set; }

    private bool _server, _networked;
    private Func<long, GlobalPos?> _positionOf = _ => null;
    private Func<long, string> _nameOf = p => $"#{p}";
    private Func<long, bool> _isMuted = _ => false;
    private TalkEngine? _engine;
    private readonly TalkAsks _asks = new();
    private readonly ConcurrentDictionary<string, (TalkContext Ctx, double At)> _contexts = new();
    private readonly ConcurrentDictionary<long, bool> _modelPeers = new();
    private readonly ConcurrentDictionary<long, bool> _mutedModels = new();
    private readonly ConcurrentQueue<Action> _main = new();
    private readonly Dictionary<long, (double At, GlobalPos Pos)> _last = new();
    private INpcModel _model = new NoNpcModel("not started");
    private (string, string, string, string) _modelKey;
    private bool _sentModel, _warmed;
    private double _nextTick;
    private int _clientAsks;
    private volatile bool _stop;

    public bool Authority => _server || !_networked;
    public TalkEngine? Engine => _engine;

    // ---- what the screen reads (the client's side) ---------------------------------------------------------------

    /// <summary>The NPC the local player is talking to, "" when none.</summary>
    public string CurrentNpc { get; private set; } = "";
    public TalkView? Current { get; private set; }
    /// <summary>The line so far while a model writes it in this process (offline), "" otherwise.</summary>
    public string Streaming { get; private set; } = "";
    /// <summary>A turn arrived.</summary>
    public event Action<TalkView>? TurnShown;
    /// <summary>The words of a line still being written (offline only): NPC, turn, text so far.</summary>
    public event Action<string, int, string>? LineStreaming;
    /// <summary>The NPC ended the conversation, or it was closed.</summary>
    public event Action<string>? Ended;
    /// <summary>Something was refused (too far, too fast): the reason.</summary>
    public event Action<string>? Refused;

    public static NpcTalk Create(Node parent, bool server, bool networked, Func<long, GlobalPos?> positionOf, Func<long, string> nameOf, Func<long, bool> isMuted)
    {
        var t = new NpcTalk { Name = NodeName, _server = server, _networked = networked, _positionOf = positionOf, _nameOf = nameOf, _isMuted = isMuted };
        parent.AddChild(t);
        return t;
    }

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        _stop = true;
        if (Instance == this) Instance = null;
        _engine?.Dispose();
        if (_server && Multiplayer != null) Multiplayer.PeerDisconnected -= OnPeerGone;
    }

    public override void _Ready()
    {
        _model = NpcModelHost.Current;
        _modelKey = KeyOf();
        if (Authority)
        {
            TalkWritten written;
            try { written = TalkWritten.Parse(Godot.FileAccess.GetFileAsString(WrittenPath)); }
            catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException)
            {
                GD.PushWarning($"[npc-talk] {WrittenPath}: {e.Message}; no written small talk");
                written = TalkWritten.Empty;
            }
            _engine = new TalkEngine(new TalkHost
            {
                Context = ContextOf,
                // the net check runs on a loaded machine: it gives a player's model more time (production: the default)
                Patience = double.TryParse(CmdArgs.Value("--npc-talk-patience"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double pat) ? Math.Clamp(pat, 1, 30) : 3.5,
                Distance = DistanceOf,
                Apart = Apart,
                News = () => NewsClient.Book,
                ServerModel = new LiveModel(() => _model),
                HasModel = peer => _modelPeers.TryGetValue(peer, out bool has) && has,
                AskPeer = _server && _networked ? AskPeer : null,
                PeerRefused = peer => OnMain(() => { _asks.Refused(peer, Now()); GD.Print($"[npc-talk] refused text from peer {peer}"); }),
                IsMuted = peer => _mutedModels.TryGetValue(peer, out bool m) && m,
                NameOf = _nameOf,
                Written = written,
                Trace = CmdArgs.Has("--npc-talk-trace") ? m => GD.Print($"[npc-talk] {m}") : null,
            });
            _engine.Shown += s => OnMain(() => OnShown(s));
            _engine.Partial += (npc, turn, text) => OnMain(() => OnPartial(npc, turn, text));
            _engine.Closed += (npc, who) => OnMain(() => OnClosed(npc, who));
            if (_server) Multiplayer.PeerDisconnected += OnPeerGone;
            if (_server) NewsClient.Start();   // the server's news: only with --news-url on a headless server (docs/notes/npc/conversations.md)
        }
        GD.Print($"[npc-talk] {(_server ? "server" : _networked ? "client" : "offline")}: model {(_model.Available ? "on" : "off")}, {_engine?.Stats}");
    }

    private static double Now() => RealClock.Now;

    private static (string, string, string, string) KeyOf()
    {
        var s = GameSettings.Current;
        return (s.NpcModel, s.NpcModelName, s.NpcLlamaServer, s.NpcModelFile);
    }

    private void OnMain(Action a) => _main.Enqueue(a);

    // ---- the world, for the engine -------------------------------------------------------------------------------

    private TalkContext? ContextOf(string npcId)
    {
        if (_contexts.TryGetValue(npcId, out var c) && (Now() - c.At < ContextLife || !OnMainThread)) return c.Ctx;
        if (!OnMainThread) return null;   // another thread only reads what the main thread made when the conversation opened
        if (GiverHost.Current.Resolve(npcId) is not { } giver) return null;
        var ctx = new TalkContext
        {
            NpcId = npcId,
            Sheet = NpcPeople.Of(giver),
            Canton = giver.Canton,
            Kind = GiverCatalogue.Tag(giver.Kind),
            Moment = NpcPeople.Now,
            Weather = WeatherNow(),
        };
        _contexts[npcId] = (ctx, Now());
        return ctx;
    }

    private static bool OnMainThread => OS.GetThreadCallerId() == OS.GetMainThreadId();

    private static string? WeatherNow()
    {
        if (UnitSport.World.Snow.SnowService.Instance is not { } snow) return null;
        var w = snow.Today;
        double hour = DayNight.Instance?.Hour ?? WorldClock.Hour;
        if (w.Snowing(hour)) return "snow";
        return w.Cloud > 0.85f ? "overcast" : w.Cloud > 0.5f ? "cloudy" : "clear";
    }

    private double? DistanceOf(long peer, string npcId)
    {
        if (GiverHost.Current.Resolve(npcId) is not { } giver || _positionOf(peer) is not { } at) return null;
        return at.HorizontalDistanceTo(giver.Pos);
    }

    private static double? Apart(string a, string b)
    {
        var cat = GiverHost.Current;
        return cat.Resolve(a) is { } x && cat.Resolve(b) is { } y ? x.Pos.HorizontalDistanceTo(y.Pos) : null;
    }

    private sealed class LiveModel(Func<INpcModel> get) : INpcModel
    {
        public bool Available => get().Available;
        public Task<NpcReply> Ask(NpcRequest request, Action<string>? onText = null, CancellationToken cancel = default) => get().Ask(request, onText, cancel);
        public void Dispose() { }
    }

    // ---- once a frame and once a second --------------------------------------------------------------------------

    public override void _Process(double delta)
    {
        while (_main.TryDequeue(out var a))
        {
            try { a(); }
            catch (Exception e) { GD.PushWarning($"[npc-talk] {e.Message}"); }
        }
        if (RealClock.Now < _nextTick) return;
        _nextTick = RealClock.Now + 1;
        var key = KeyOf();
        if (key != _modelKey || !_warmed)
        {
            _modelKey = key;
            _model = NpcModelHost.Current;
            _warmed = false;
            _engine?.DropPrepared();   // what the old model wrote ahead is not used
        }
        if (!_warmed) WarmUp();
        if (_networked && !_server) TellModelState();
        if (_engine == null) return;
        _asks.Expire(Now());
        SampleAndTick();
    }

    /// <summary>
    /// A local model's first start can stall for half a minute (the GPU's shader cache): a hidden request now, so it has run
    /// before a player talks. Written lines speak meanwhile and nobody sees an error.
    /// </summary>
    private void WarmUp()
    {
        _warmed = true;
        var model = _model;
        if (!model.Available || !(GameSettings.Current.NpcModel is "local" || _server)) return;
        _ = Task.Run(async () =>
        {
            var started = RealClock.Now;
            foreach (int words in new[] { 4, 40 })
            {
                var r = new NpcRequest("You answer in one short sentence.", [NpcMessage.User(string.Join(' ', Enumerable.Repeat("hello", words)))])
                    { MaxTokens = 8, Timeout = TimeSpan.FromSeconds(90) };
                try { await model.Ask(r).ConfigureAwait(false); }
                catch (Exception) { /* silent: the written lines speak */ }
            }
            GD.Print($"[npc-talk] model warmed up in {RealClock.Now - started:0.0} s");
        });
    }

    /// <summary>
    /// Tells the server whether this client has a model: when it changes and every few seconds besides, since the first message can reach
    /// the server before its node is in the tree (a lost RPC is not sent again).
    /// </summary>
    private void TellModelState()
    {
        bool has = _model.Available;
        double now = Now();
        if (_sentModel == has && !_firstTell && now - _lastTell < 5) return;
        _firstTell = false;
        _sentModel = has;
        _lastTell = now;
        RpcId(1, MethodName.RequestModel, has);
    }

    private double _lastTell;
    private bool _firstTell = true;

    private IEnumerable<long> Peers()
    {
        if (!_networked) { yield return AdventureService.LocalPeer; yield break; }
        foreach (int p in Multiplayer.GetPeers()) yield return p;
    }

    private readonly List<Giver> _near = new();

    private void SampleAndTick()
    {
        double now = Now();
        var players = new List<TalkPlayer>();
        foreach (long peer in Peers())
        {
            if (_positionOf(peer) is not { } at) continue;
            double speed = 0;
            if (_last.TryGetValue(peer, out var l) && now > l.At) speed = at.HorizontalDistanceTo(l.Pos) / (now - l.At);
            _last[peer] = (now, at);
            GiverHost.Current.Near(at, (float)TalkMemoryBook.NearM, _near);
            var near = new List<(string, double)>(_near.Count);
            foreach (var g in _near) near.Add((g.Id, at.HorizontalDistanceTo(g.Pos)));
            players.Add(new TalkPlayer(peer, speed, near));
        }
        // a model's text of a muted player is not taken (chat's mutes), a snapshot for the threads
        foreach (long peer in _modelPeers.Keys) _mutedModels[peer] = _isMuted(peer);
        _engine!.Tick(players);
    }

    private void OnPeerGone(long id)
    {
        _modelPeers.TryRemove(id, out _);
        _mutedModels.TryRemove(id, out _);
        _last.Remove(id);
        _asks.PeerGone(id);
        _engine?.PeerGone(id);
    }

    // ---- the server's side: players ask ---------------------------------------------------------------------------

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestModel(bool has)
    {
        if (!_server) return;
        long peer = Multiplayer.GetRemoteSenderId();
        bool changed = !_modelPeers.TryGetValue(peer, out bool was) || was != has;
        _modelPeers[peer] = has;
        if (changed) GD.Print($"[npc-talk] peer {peer} ({_nameOf(peer)}) {(has ? "has" : "has no")} model");
        _mutedModels[peer] = has && _isMuted(peer);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestOpen(string npcId)
    {
        if (!_server || npcId.Length is 0 or > 64) return;
        long peer = Multiplayer.GetRemoteSenderId();
        string? why = OpenFor(peer, npcId);
        if (why != null) RpcId(peer, MethodName.Told, npcId, why);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestAnswer(string npcId, int turnNo, int choice)
    {
        if (!_server || npcId.Length is 0 or > 64) return;
        long peer = Multiplayer.GetRemoteSenderId();
        var result = _engine!.Answer(peer, npcId, turnNo, choice);
        if (WhyNot(result) is { } why) RpcId(peer, MethodName.Told, npcId, why);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestLeave(string npcId)
    {
        if (!_server || npcId.Length is 0 or > 64) return;
        _engine!.Leave(Multiplayer.GetRemoteSenderId(), npcId);
    }

    /// <summary>A client's model wrote the line the server asked for. Only the asked peer, for that conversation and turn, once, in time.</summary>
    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Wrote(int askId, string npcId, int turnNo, string text)
    {
        if (!_server) return;
        _asks.Reply(Multiplayer.GetRemoteSenderId(), askId, npcId, turnNo, text, Now(), out _);
    }

    private string? OpenFor(long peer, string npcId)
    {
        _contexts.TryRemove(npcId, out _);   // its day, its weather, afresh for a player who opens it
        ContextOf(npcId);
        return _engine!.Open(peer, npcId) switch
        {
            TalkOpen.Ok => null,
            TalkOpen.TooFar => "Go closer to talk.",
            _ => "Nobody here by that name.",
        };
    }

    private static string? WhyNot(TalkAnswer a) => a switch
    {
        TalkAnswer.Ok or TalkAnswer.Ended => null,
        TalkAnswer.Taken => "Somebody else answered first.",
        TalkAnswer.TooFast => "A moment.",
        TalkAnswer.TooFar => "Go closer to talk.",
        TalkAnswer.WrongTurn => "That was an earlier question.",
        _ => "Not talking now.",
    };

    // ---- bots and the local player (the server's methods) ---------------------------------------------------------

    /// <summary>
    /// A peer (a person's RPC, a bot's call, the offline player) opens the conversation with an NPC. Null when it is open, else why not.
    /// </summary>
    public string? Open(long actor, string npcId) => Authority && _engine != null ? OpenFor(actor, npcId) : "Not here.";

    /// <summary>
    /// A peer (the RPC, a server-run bot, the offline player) answers the turn on show with option 0, 1 or 2 (docs/notes/bots/bot-capability-map.md).
    /// The first answer wins; the result says what happened.
    /// </summary>
    public TalkAnswer Answer(long actor, string npcId, int choice) => _engine?.Answer(actor, npcId, choice) ?? TalkAnswer.NoConversation;

    /// <summary>The turn on show to a peer, for a bot's senses (null when it is in no conversation).</summary>
    public TalkTurn? TurnFor(long peer) => _engine?.NpcOf(peer) is { } npc ? _engine.Current(npc) : null;

    public void Leave(long actor, string npcId) => _engine?.Leave(actor, npcId);

    // ---- the server's side: the engine speaks -------------------------------------------------------------------

    private void OnShown(TalkShown s)
    {
        GD.Print($"[npc-talk] turn {s.TurnNo} of {s.NpcId} by {s.Turn.By}{(s.Writer != 0 ? " (" + _nameOf(s.Writer) + ")" : "")} to {s.Viewers.Count}");
        string writer = s.Writer != 0 ? _nameOf(s.Writer) : "";
        foreach (long peer in s.Viewers)
        {
            if (!_networked) Deliver(new TalkView(s.NpcId, s.TurnNo, s.Turn, s.Chose, s.ChosenBy, writer));
            else
            {
                var t = s.Turn;
                RpcId(peer, MethodName.Turn, s.NpcId, s.TurnNo, t.Line, t.Question, t.Options[0], t.Options[1], t.Options[2], (int)t.By, t.Ends, s.Chose,
                    s.ChosenBy, writer);
            }
        }
        if (!_server) return;
        // those near who are not in it hear the line, as a bubble over its head
        if (GiverHost.Current.Resolve(s.NpcId) is not { } giver) return;
        foreach (int peer in Multiplayer.GetPeers())
        {
            if (s.Viewers.Contains(peer) || _positionOf(peer) is not { } at || at.HorizontalDistanceTo(giver.Pos) > HearM) continue;
            RpcId(peer, MethodName.Said, s.NpcId, writer, s.Turn.Line);
        }
    }

    private void OnPartial(string npc, int turnNo, string text)
    {
        if (_networked) return;   // online the model is elsewhere: a turn comes whole
        Streaming = text;
        LineStreaming?.Invoke(npc, turnNo, text);
    }

    private void OnClosed(string npcId, IReadOnlyList<long> who)
    {
        foreach (long peer in who)
        {
            if (!_networked) EndedHere(npcId);
            else RpcId(peer, MethodName.Closed, npcId);
        }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Turn(string npcId, int turnNo, string line, string question, string o0, string o1, string o2, int by, bool ends, string chose, long chosenBy, string writer)
    {
        // the server's text, read as untrusted all the same: plain letters only, in bounds
        string? l = TalkValidator.Clean(line, 420, 70, out _), q = TalkValidator.Clean(question, TalkLimits.QuestionChars, TalkLimits.QuestionWords, out _);
        var opts = new[] { o0, o1, o2 }.Select(o => TalkValidator.Clean(o, TalkLimits.OptionChars, TalkLimits.OptionWords, out _)).ToArray();
        if (l == null || q == null || opts.Any(o => o == null) || turnNo < 0 || by is < 0 or > 3) return;
        string c = chose.Length == 0 ? "" : TalkValidator.Clean(chose, TalkLimits.OptionChars, TalkLimits.OptionWords, out _) ?? "";
        string w = writer.Length == 0 ? "" : TalkValidator.Clean(writer, 40, 6, out _) ?? "";
        Deliver(new TalkView(npcId, turnNo, new TalkTurn(l, q, opts!) { By = (TalkBy)by, Ends = ends }, c, chosenBy, w));
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Said(string npcId, string writer, string line)
    {
        if (writer.Length > 0 && ChatManager.Ignores(writer)) return;
        if (TalkValidator.Clean(line, 420, 70, out _) is { } clean) ShowSaid(npcId, clean);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Closed(string npcId) => EndedHere(npcId);

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Told(string npcId, string why) => Refused?.Invoke(why);

    /// <summary>The line over the NPC's head, for a player near who is not in the conversation (plain text: the bubble draws letters, never markup).</summary>
    public void ShowSaid(string npcId, string line)
    {
        if (ErrandGivers.Instance?.HolderOf(npcId) is { } holder) ChatBubbles.Instance?.SaidByNpc(npcId, holder, 1.95f, line);
    }

    private void Deliver(TalkView v)
    {
        CurrentNpc = v.NpcId;
        Current = v;
        Streaming = "";
        TurnShown?.Invoke(v);
    }

    private void EndedHere(string npcId)
    {
        if (CurrentNpc == npcId) { CurrentNpc = ""; Current = null; }
        Ended?.Invoke(npcId);
    }

    // ---- the client's asks ----------------------------------------------------------------------------------------

    /// <summary>The local player opens the conversation with an NPC.</summary>
    public void OpenChat(string npcId)
    {
        CurrentNpc = npcId;
        Current = null;
        Streaming = "";
        if (Authority) { if (OpenFor(AdventureService.LocalPeer, npcId) is { } why) Refused?.Invoke(why); }
        else RpcId(1, MethodName.RequestOpen, npcId);
    }

    public void AnswerChat(int choice)
    {
        if (Current is { } v) AnswerChatAt(v.TurnNo, choice);
    }

    /// <summary>Answers a given turn of the conversation on show; the server refuses one that is not the turn on show (a check's way to answer late).</summary>
    public void AnswerChatAt(int turnNo, int choice)
    {
        if (Current is not { } v) return;
        if (Authority)
        {
            if (WhyNot(_engine!.Answer(AdventureService.LocalPeer, v.NpcId, turnNo, choice)) is { } why) Refused?.Invoke(why);
        }
        else RpcId(1, MethodName.RequestAnswer, v.NpcId, turnNo, choice);
        // the answer is on its way: the next turn replaces this one
    }

    public void LeaveChat()
    {
        if (CurrentNpc.Length == 0) return;
        string npc = CurrentNpc;
        CurrentNpc = "";
        Current = null;
        Streaming = "";
        if (Authority) _engine?.Leave(AdventureService.LocalPeer, npc);
        else RpcId(1, MethodName.RequestLeave, npc);
    }

    /// <summary>The server asks this client's model for a line: run it, send the text back as it is (the server validates it).</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private async void AskModel(int askId, string npcId, int turnNo, string requestJson)
    {
        var request = TalkWire.Decode(requestJson);
        GD.Print($"[npc-talk] asked for turn {turnNo} of {npcId}: {(request == null ? "unreadable" : _model.Available ? "running" : "no model")}");
        if (request == null || _clientAsks >= MaxClientAsks || !_model.Available)
        {
            RpcId(1, MethodName.Wrote, askId, npcId, turnNo, "");
            return;
        }
        _clientAsks++;
        string text = "";
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(AskTtl - 2));
            var reply = await _model.Ask(request, null, cts.Token);
            if (reply.Ok) text = reply.Text.Length > TalkAsks.MaxReplyChars ? "" : reply.Text;
        }
        catch (Exception) { /* nothing came: the server goes on to its own model */ }
        finally { _clientAsks--; }
        if (!_stop && IsInsideTree()) RpcId(1, MethodName.Wrote, askId, npcId, turnNo, text);
    }

    // ---- the server asks a player's model --------------------------------------------------------------------------

    private Task<string?> AskPeer(long peer, NpcRequest request, string npcId, int turnNo, Action<string>? onText, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        OnMain(() =>
        {
            double now = Now();
            if (!_asks.MayAsk(peer, now) || Multiplayer.GetPeers().All(p => p != peer)) { GD.Print($"[npc-talk] not asking peer {peer}"); tcs.TrySetResult(null); return; }
            var (id, text) = _asks.Ask(peer, npcId, turnNo, now, AskTtl);
            _ = text.ContinueWith(t => tcs.TrySetResult(t.IsCompletedSuccessfully ? t.Result : null), TaskScheduler.Default);
            ct.Register(() => OnMain(() => _asks.Cancel(id)));
            RpcId(peer, MethodName.AskModel, id, npcId, turnNo, TalkWire.Encode(request));
        });
        return tcs.Task;
    }
}
