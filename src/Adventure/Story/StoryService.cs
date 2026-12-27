using System.Diagnostics;
using Godot;
using UnitSport.Adventure.Errands;
using UnitSport.Core;

namespace UnitSport.Adventure.Story;

/// <summary>
/// The story runtime (#2445, main story plan 3 and 6 pieces 1 and 6), at <c>World/Story</c> beside <c>World/Adventure</c> on
/// the server and every client (RPCs route by node path), made when <see cref="Systems.Adventure"/> is on. Offline the client
/// plays the server's part (peer <see cref="AdventureService.LocalPeer"/>). Docs: <c>docs/notes/adventure/story-runtime.md</c>.
///
/// <para>
/// <b>Authority.</b> Story missions are quests (<see cref="StoryChain"/> sources of the one <see cref="QuestEngine"/>): their
/// state is each player's <c>quests</c> section. The server watches at 2 Hz: a player who walks into their next mission's start
/// starts it (its hour window open), an attempt's area and time limits, the party members who join a host's attempt and leave
/// it, the ride and escort steps. It completes the talks, cutscenes and choices the owner's client reports
/// (<see cref="StepDone"/>), restarts a failed attempt at its checkpoint (<see cref="Fail"/>) and, when a host finishes, credits
/// its helpers by the co-op table (<see cref="StoryRules.Credit"/>). Bots never start a story mission by themselves (#837:
/// story missions are not for bots), but every server method takes any peer, so companions can join later.
/// </para>
/// </summary>
public partial class StoryService : Node
{
    public const string NodeName = "Story";
    private const double WatchEvery = 0.5;
    /// <summary>The watch's period: a follower's moves come this often (the drawer eases over it).</summary>
    public const double WatchSeconds = WatchEvery;

    public static StoryService? Instance { get; private set; }

    /// <summary><c>--story-test</c> (server or offline): the checks' tiny chain round the spawn (<see cref="StoryTestChain"/>). Never for players.</summary>
    public static bool TestChain => CmdArgs.Has("--story-test") || StoryCheck.Requested && !StoryCheck.Prologue;

    private bool _server, _networked;
    private AdventureService _adventure = null!;

    public bool Authority => _server || !_networked;

    /// <summary>The story runs here: the server's <c>--story on|off</c> (on by default everywhere); a client learns it on load.</summary>
    public bool On { get; private set; }

    /// <summary>The main story's chain (empty until the prologue's content, step 6 of #2393).</summary>
    public StoryChain Main { get; } = StoryCatalog.Main;

    // ---- the world's hooks ----------------------------------------------------------------------------

    /// <summary>
    /// Server: what a peer rides now, as <c>category/Name</c> (<c>train/Train</c>, <c>cablecar/12</c>, <c>car/Golf</c>), or null
    /// on foot (<see cref="StoryRules.RideMatches"/>). Set by the world.
    /// </summary>
    public Func<long, string?>? RideOf { get; set; }
    /// <summary>Server: how far a peer's body is over the ground there, m (under it: negative); null while that is not known. Set by the world.</summary>
    public Func<long, float?>? OverGround { get; set; }
    /// <summary>Whether a place (LV95 notation) is on this map's own data. Null: every place is.</summary>
    public Func<double, double, bool>? OnMap { get; set; }
    /// <summary>Server: the party members of a peer (itself included), or null when in none.</summary>
    public Func<long, IReadOnlyList<long>?>? PartyOf { get; set; }
    /// <summary>
    /// Server: whether a story NPC (cast id) is with a peer at an area (the escort's other half). Null until the story cast
    /// places its actors (step 2 of #2393): the NPC is then taken to follow.
    /// </summary>
    public Func<long, string, AreaTarget, bool>? EscortWith { get; set; }
    /// <summary>The local hour at a place (the shared clock; the story never changes it). Set by the world; noon when unknown.</summary>
    public Func<GlobalPos, double>? HourAt { get; set; }
    /// <summary>A peer's display name (the helper's tracker, the logs).</summary>
    public Func<long, string>? NameOf { get; set; }
    /// <summary>Client: shows a line (the phone's call until the phone rings, a start that waits for its hour).</summary>
    public Action<string>? Toast { get; set; }

    // ---- the server's attempts (not saved: rebuilt from the quests sections) -----------------------------------

    private sealed class Attempt
    {
        public long Host;
        public string Mission = "";
        public QuestState State = null!;
        public long Id;
        public readonly HashSet<long> Members = new();
        /// <summary>Helpers the host got too far from, still in the party: back near the host they help again, and start no attempt of their own at this mission.</summary>
        public readonly HashSet<long> Behind = new();
        /// <summary>The players who finished (or skipped) the cutscene on now.</summary>
        public readonly HashSet<long> CutDone = new();
        /// <summary>The cutscene on now (#2622); null on any other step.</summary>
        public Showing? Show;
        public double OutsideSince = double.NaN;
        /// <summary>The server's run of the talk on now (#2564), for this step and try; null when no scene is open.</summary>
        public SceneRun? Run;
        public (int Step, int Tries) RunAt;
        /// <summary>The old photo the server took for this step and try (#2639), until then and now is over; null when none waits.</summary>
        public TakenPhoto? Photo;
        /// <summary>The lines said on the way (#2662); null until the mission's first look.</summary>
        public StoryBanter? Banter;
    }

    private readonly Dictionary<long, Attempt> _byHost = new();
    private readonly Dictionary<long, long> _hostOf = new();
    /// <summary>"Count this mission for you too?" asked and not answered: the invite's key -> who, which mission, its flags.</summary>
    private readonly Dictionary<long, (long Peer, string Mission, Dictionary<string, string>? Set)> _asked = new();
    /// <summary>A peer was told its next start waits for its hour (once per stay at the start).</summary>
    private readonly HashSet<long> _toldWaiting = new();
    /// <summary>Told on this visit to a start that it begins on foot.</summary>
    private readonly HashSet<long> _toldRide = new();
    private readonly List<long> _peers = new();
    private readonly List<long> _gone = new();
    /// <summary>An attempt's players for one pass of the watch (reused): what they do may close the attempt mid-pass.</summary>
    private readonly List<long> _players = new();
    private double _nextWatch;
    private long _nextAsk = 1;

    public static StoryService Create(AdventureService adventure, bool server, bool networked)
    {
        var s = new StoryService { Name = NodeName, _server = server, _networked = networked, _adventure = adventure };
        adventure.GetParent().AddChild(s);
        return s;
    }

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
        if (_server && _networked)
        {
            Multiplayer.PeerConnected -= OnPeerConnected;
            Multiplayer.PeerDisconnected -= OnPeerDisconnected;
        }
        if (_adventure != null && IsInstanceValid(_adventure))
        {
            _adventure.SectionChanged -= OnSection;
            if (Authority)
            {
                _adventure.Events.Raised -= OnEvent;
                _adventure.Loaded -= OnLoaded;
                _adventure.Leaving -= OnLeaving;
            }
        }
    }

    public override void _Ready()
    {
        // a check's chain stands alone: the prologue's start would be the next point before its own
        // and a check of something else plays with no story: its marker and lines would stand where that check looks
        if (!TestChain && StoryCheck.RealPhoto == null && !StoryRules.ChecksElse(CmdArgs.All)) _adventure.Quests.AddSource(Main);
        if (StoryCheck.RealPhoto is { } real) _adventure.Quests.AddSource(StoryTestChain.Real(real));
        else if (TestChain)
        {
            _adventure.Quests.AddSource(StoryTestChain.Make(SpawnPoint.DefaultLv95E, SpawnPoint.DefaultLv95N));
            Rewards.OldPhotos.Extra.Clear();
            Rewards.OldPhotos.Extra.Add(StoryTestChain.Photo(SpawnPoint.DefaultLv95E, SpawnPoint.DefaultLv95N));
        }
        _adventure.SectionChanged += OnSection;
        if (Authority)
        {
            SetOn(StoryRules.ParseOn(CmdArgs.Value("--story")));
            _adventure.Events.Raised += OnEvent;
            _adventure.Loaded += OnLoaded;
            _adventure.Leaving += OnLeaving;
            EscortWith ??= CastWithin;
            if (_server && _networked)
            {
                // who is connected, kept from the signals: Connected() is asked per RPC, GetPeers() allocates an array
                if (Multiplayer.MultiplayerPeer != null) foreach (int id in Multiplayer.GetPeers()) _connected.Add(id);
                Multiplayer.PeerConnected += OnPeerConnected;
                Multiplayer.PeerDisconnected += OnPeerDisconnected;
            }
            if (Net.InviteService.Server is { } invites)
            {
                RegisterTogether(invites);
                invites.Register(new Net.InviteKind
                {
                    Id = InviteKind, Label = "Story", Seconds = StoryRules.CountAskSeconds, TellAccepted = false,
                    Accept = (peer, invite) => CountAsked(peer, invite.Key),
                    Declined = (_, invite) => _asked.Remove(invite.Key),
                    Lapsed = invite => _asked.Remove(invite.Key),
                });
            }
            // offline the local player loaded before this node: its attempt resumes at its checkpoint now
            if (!_server) OnLoaded(AdventureService.LocalPeer);
        }
        int missions = 0;
        foreach (var c in _adventure.Quests.Chains) missions += c.Missions.Count;
        GD.Print($"[story] {(_server ? "server" : _networked ? "client" : "offline")}: {(On || !Authority ? "" : "off, ")}{missions} missions");
    }

    /// <summary>The invite kind of "Count this mission for you too?".</summary>
    public const string InviteKind = "story";

    private void SetOn(bool on)
    {
        On = on;
        if (on) _adventure.Provides(StoryMission.Plan);
        else _adventure.Withdraws(StoryMission.Plan);
        RefreshNext();
        if (!on && Authority) ClearPhases();
        // a story mission saved as running is paused while the story is off (QuestEngine.Paused): the tracker and target follow
        Version++;
        Changed?.Invoke();
        _adventure.UpdateTracked();
    }

    // ---- server API (players' requests, checks; a companion's later) ---------------------------------------

    /// <summary>The attempt a peer plays in: as its host or as a helper. Null when in none.</summary>
    private Attempt? AttemptOf(long peer) =>
        StoryPhasing.PhaseHost(peer, _hostOf, _byHost) is { } host ? _byHost[host] : null;

    /// <summary>
    /// The attempt a player's client speaks of. Back in the game, or out of a match, its mission runs again before the watch has
    /// opened the attempt (<see cref="WatchEvery"/>): it is opened here then. Until #2659 what the client said meanwhile was lost:
    /// the talk it opened at once came to its end with "Sepp waits for your answer", and began again.
    /// </summary>
    private Attempt? Attending(long peer, string missionId)
    {
        if (AttemptOf(peer) is { } a) return a;
        if (!On || !_adventure.Active(peer) || _adventure.Progress(peer) is not { } p) return null;
        var q = p.Get(QuestsProgress.Section);
        return _adventure.Quests.RunningStory(q) == missionId ? Open(peer, missionId, q.Active[missionId]) : null;
    }

    /// <summary>
    /// The phase a peer sees (the phasing seam for step 2 of #2393): the story mission it plays in, its step, the host, and
    /// everyone in it. Null when the peer is in no attempt (it then sees its own next point's waiting actors only).
    /// </summary>
    public (string Mission, int Step, long Host, IReadOnlyCollection<long> Players)? PhaseOf(long peer)
    {
        if (AttemptOf(peer) is not { } a) return null;
        var players = new List<long>(a.Members.Count + 1) { a.Host };
        players.AddRange(a.Members);
        return (a.Mission, a.State.Step, a.Host, players);
    }

    /// <summary>The story actors a peer sees now (phasing, step 2): its attempt's on the current step, else those waiting at its next point.</summary>
    public List<StoryActor> ActorsFor(long peer)
    {
        var list = new List<StoryActor>();
        if (AttemptOf(peer) is { } a)
        {
            if (_adventure.Quests.Resolve(a.Mission) is { } def) list.AddRange(StoryRules.ActorsAt(def, a.State.Step));
            return list;
        }
        if (_adventure.Progress(peer) is { } p)
            foreach (var chain in _adventure.Quests.Chains)
                if (chain.Next(p.Get(QuestsProgress.Section)) is { } next) list.AddRange(StoryRules.ActorsAt(next, StoryActor.WaitingAtStart));
        return list;
    }

    /// <summary>
    /// Starts a peer's next story mission (the 2 Hz watch when the peer walks into its start; a check's or a companion's call):
    /// it must be the chain's next, the story on, the window open. Null when started, else why not.
    /// </summary>
    public string? Begin(long peer, string missionId)
    {
        if (!Authority || !On) return "The story is off on this server.";
        if (!_adventure.Active(peer) || _adventure.Progress(peer) is not { } p) return "No adventuring now.";
        if (_hostOf.ContainsKey(peer)) return "You are helping on a story mission already.";
        if (_adventure.Quests.Resolve(missionId) is not { Story: { } story } def) return "No such mission.";
        if (story.Window is { } w && _adventure.PositionOf?.Invoke(peer) is { } at && !w.Open(Hour(at))) return $"It starts {w.Describe()}.";
        var q = p.Get(QuestsProgress.Section);
        if (_adventure.Quests.Start(q, missionId, Now, given: true) is { } why) return why;
        p.Touch(QuestsProgress.Section);
        GD.Print($"[story] {Short(p.Key)} starts {missionId} ({def.Title})");
        if (!q.Active.TryGetValue(missionId, out var state))
        {
            Finished(peer, def);   // no step held for this player: done at once
            return null;
        }
        _adventure.Note(peer, new QuestChange(missionId, QuestChangeKind.Started, state.Step, 0));
        Open(peer, missionId, state);
        return null;
    }

    /// <summary>
    /// The owner's client says a talk, a cutscene or a choice of an attempt it plays in is done (the dialogue and the cutscene
    /// player of steps 3 and 4 call it through <see cref="AskStepDone"/>; a bot's companion may call it directly). A talk and a
    /// choice are the host's; a cutscene waits for every player of the attempt. Null when accepted, else why not.
    /// </summary>
    public string? StepDone(long peer, string missionId, int step, string option = "")
    {
        if (!Authority) return "Not here.";
        if (Attending(peer, missionId) is not { } a || a.Mission != missionId || a.State.Step != step) return Refuse(peer, "That part of the story is over.");
        if (_adventure.Quests.Resolve(missionId) is not { } def || step >= def.Steps.Length) return Refuse(peer, "No such step.");
        if (_adventure.Progress(a.Host) is not { } hp) return Refuse(peer, "The mission's host is gone.");
        bool host = peer == a.Host;
        string Name(string cast) => StoryRules.CastName(cast, f => QuestEngine.Flag(hp.Get(QuestsProgress.Section), a.State, f));
        switch (def.Steps[step])
        {
            case TalkStep talk:
                if (!host) return Refuse(peer, "The host has this talk.");
                // the one refusal worth playing the step again for: the client cues the talk again a little later
                if (talk.At != null && !Near(peer, talk.At)) return RefuseScene(a, step, $"Go and see {Name(talk.Cast)}.");
                // a cast member the mission placed: the host stands by it, where the server has it (a follower walked)
                // (the client cues it only within TalkCueM of its copy; the escort's walker follows the host, so only a snap's reach)
                if (talk.At == null && TalkReach(peer, talk.Cast) is var (cast, reach) && _adventure.PositionOf?.Invoke(peer) is { } me
                    && me.HorizontalDistanceTo(cast.WithAlt(me.Alt)) is var far && far > reach)
                {
                    GD.Print($"[story] {talk.Cast} is {far:F1} m from the host, talks within {reach} m");
                    return RefuseScene(a, step, $"Go and see {Name(talk.Cast)}.");
                }
                // the scene the server followed: every question answered (the lines may be skipped)
                if (!FinishScene(a, hp, talk)) return RefuseScene(a, step, $"{Name(talk.Cast)} waits for your answer.");
                ShutScene(a);
                _adventure.Events.Raise(new Talked(peer, hp.Key, talk.Cast, talk.Scene));
                return null;
            case ChoiceStep choice:
                if (!host) return Refuse(peer, "The host decides.");
                int picked = Array.IndexOf(choice.Options, option);
                if (picked < 0) return Refuse(peer, "Not one of the options.");
                // no scene open (a host without the dialogue): no panel to show the answer on, nor to close
                if (Runs(a)) foreach (long m in a.Members) TellPicked(m, a, 0, picked);
                ShutScene(a);
                (a.State.Set ??= new Dictionary<string, string>(StringComparer.Ordinal))[choice.Flag] = option;
                hp.Touch(QuestsProgress.Section);
                GD.Print($"[story] {Short(hp.Key)} chose {choice.Flag} = {option} ({missionId})");
                _adventure.Events.Raise(new Chose(peer, hp.Key, choice.Flag, option));
                return null;
            case CutsceneStep:
                return CutSeen(peer, a);
            default:
                return Refuse(peer, "That step is not done that way.");
        }
    }

    /// <summary>
    /// A story attempt failed (a knock-out, a vehicle wrecked, an escorted NPC lost, a time limit: the systems that see it
    /// call this with the host or a helper): it restarts at its last checkpoint. False when the peer plays in no attempt.
    /// </summary>
    public bool Fail(long peer, string reason)
    {
        if (!Authority || AttemptOf(peer) is not { } a || _adventure.Progress(a.Host) is not { } hp) return false;
        SettlePhoto(a);
        if (!Current(a)) return false;   // the photo was its last step: done, not failed
        var q = hp.Get(QuestsProgress.Section);
        if (!_adventure.Quests.Restart(q, a.Mission, Now)) return false;
        a.CutDone.Clear();
        a.Show = null;
        a.OutsideSince = double.NaN;
        ShutScene(a);
        hp.Touch(QuestsProgress.Section);
        GD.Print($"[story] {Short(hp.Key)} failed {a.Mission}: {reason}; back to step {a.State.Step + 1}");
        FillPlayers(a);
        foreach (long player in _players)
        {
            _adventure.Note(player, new QuestChange(a.Mission, QuestChangeKind.Failed, a.State.Step, 0));
            Tell(player, $"Mission failed: {reason}. Back to the last checkpoint.");
        }
        if (!q.Active.ContainsKey(a.Mission) && _adventure.Quests.Resolve(a.Mission) is { } def) Finished(a.Host, def);
        return true;
    }

    /// <summary>
    /// Ends a peer's story attempt (it left the area, it gave up): the mission is no longer running, nothing of it is kept,
    /// and its start marker comes back. False when it hosts none.
    /// </summary>
    public bool End(long peer, string reason)
    {
        if (!Authority || !_byHost.TryGetValue(peer, out var a)) return false;
        SettlePhoto(a);
        if (!Current(a)) return true;   // the photo was its last step
        Tell(peer, $"Mission ended: {reason}. Its start is marked again.");
        foreach (long m in a.Members) Tell(m, $"The mission ended: {reason}.");
        GD.Print($"[story] {(_adventure.KeyOf(peer) is { } k ? Short(k) : peer.ToString())} ends {a.Mission}: {reason}");
        if (GiveUp(a)) _adventure.Note(peer, new QuestChange(a.Mission, QuestChangeKind.Abandoned, 0, 0));
        return true;
    }

    /// <summary>
    /// Closes an attempt and takes its mission off its host's running ones, nothing of it kept, or put aside whole (#2949). Directly, not through
    /// <c>AdventureService.Abandon</c>: a player who left the adventure (a Battle Royale round) is refused there.
    /// </summary>
    private bool GiveUp(Attempt a, bool aside = false)
    {
        Close(a);
        if (_adventure.Progress(a.Host) is not { } p) return false;
        var q = p.Get(QuestsProgress.Section);
        var state = q.Active.GetValueOrDefault(a.Mission);
        if (!(aside ? _adventure.Quests.PutAside(q, a.Mission) : _adventure.Quests.Abandon(q, a.Mission))) return false;
        p.Touch(QuestsProgress.Section);
        _adventure.Events.Raise(new QuestAbandoned(a.Host, p.Key, a.Mission, state?.Step ?? 0, state?.Count ?? 0));
        return true;
    }

    /// <summary>
    /// "Start the story anyway" at an ending (the prologue's walk-away): sets the ending's resume flag, and the chain's next
    /// mission is marked again. Null when done, else why not.
    /// </summary>
    public string? Resume(long peer, string chainId)
    {
        if (!Authority || _adventure.Progress(peer) is not { } p) return "Not here.";
        var q = p.Get(QuestsProgress.Section);
        var chain = _adventure.Quests.Chains.FirstOrDefault(c => c.Id == chainId);
        if (chain?.Ended(q) is not { Resume: not null } ending) return Refuse(peer, "The story has not ended here.");
        StoryRules.Resume(q, ending);
        p.Touch(QuestsProgress.Section);
        GD.Print($"[story] {Short(p.Key)} starts the story anyway after '{ending.Id}'");
        return null;
    }

    // ---- the server's watch ------------------------------------------------------------------------------

    public override void _Process(double delta)
    {
        if (!_server) ClientTick();
        if (!Authority || !On) return;
        double now = GameClock.Now;
        if (now < _nextWatch) return;
        _nextWatch = now + WatchEvery;
        long t0 = Stopwatch.GetTimestamp();
        Watch(now);
        Net.ServerStats.Ran("story", t0);
    }

    private void Watch(double now)
    {
        // attempts whose quest ended (done, abandoned) or whose host is gone
        _gone.Clear();
        foreach (var (host, a) in _byHost)
            if (_adventure.Progress(host) is not { } hp || !hp.Get(QuestsProgress.Section).Active.ContainsKey(a.Mission)) _gone.Add(host);
        foreach (long host in _gone) Close(_byHost[host]);
        _peers.Clear();
        foreach (long peer in _adventure.Peers) _peers.Add(peer);
        foreach (long peer in _peers)
        {
            if (_adventure.Progress(peer) is not { } p) continue;
            var q = p.Get(QuestsProgress.Section);
            if (!_adventure.Active(peer))
            {
                if (_byHost.TryGetValue(peer, out var left)) Pause(left, p, q);
                continue;
            }
            if (_adventure.Quests.RunningStory(q) is { } running)
            {
                if (!_byHost.TryGetValue(peer, out var a)) a = Open(peer, running, q.Active[running]);
                WatchAttempt(a, p, q, now);
            }
            else if (!_hostOf.ContainsKey(peer) && peer > 0 && !TakeUpAside(peer, p, q)) WatchStart(peer, p, q);
        }
        WatchPhases();
    }

    /// <summary>A playtest sets up its scenario (<c>PlaytestDirector</c>): no mission starts by itself until it is ready.</summary>
    public static Func<bool>? Held { get; set; }

    /// <summary>A peer with no story mission: walking into its next mission's start starts it, when its hour has come.</summary>
    private void WatchStart(long peer, PlayerProgress p, QuestsProgress q)
    {
        if (Held?.Invoke() == true) return;
        if (_adventure.PositionOf?.Invoke(peer) is not { } at) return;
        // on the ground there: whoever flies over starts nothing and is told nothing
        if (OverGround?.Invoke(peer) is { } over && Math.Abs(over) > StoryRules.StartOverM) return;
        bool atAny = false;
        foreach (var chain in _adventure.Quests.Chains)
        {
            if (chain.Next(q) is not { Story: { } story } next || !_adventure.Quests.Playable(next) || !Here(next)) continue;
            if (!Within(at, story.StartAt, StoryRules.SlackM)) continue;
            if (JoinsFriend(peer, at, next.Id)) return;
            atAny = true;
            if (story.Window is { } w && !w.Open(Hour(at)))
            {
                if (_toldWaiting.Add(peer)) Tell(peer, $"{next.Title} starts {w.Describe()}. Come back then.");
                return;
            }
            // and on foot: whoever comes by train or car starts it once they are out, and is told so once a visit
            if (RideOf?.Invoke(peer) != null)
            {
                if (_toldRide.Add(peer)) Tell(peer, StoryRules.GetOffLine(next.Title));
                return;
            }
            Begin(peer, next.Id);
            return;
        }
        if (atAny) return;
        _toldWaiting.Remove(peer);
        _toldRide.Remove(peer);
    }

    /// <summary>A party member's attempt takes this peer in at its next look (<see cref="WatchMembers"/>), or left them behind on this mission: they start none of their own.</summary>
    private bool JoinsFriend(long peer, GlobalPos at, string mission)
    {
        if (PartyOf?.Invoke(peer) is not { } party) return false;
        foreach (long m in party)
        {
            if (m == peer) continue;
            double d = _adventure.PositionOf?.Invoke(m) is { } host ? at.HorizontalDistanceTo(host) : double.PositiveInfinity;
            bool hosts = _byHost.TryGetValue(m, out var a) && _adventure.Active(m);
            if (StoryRules.JoinsInstead(hosts, _adventure.Active(peer), _hostOf.ContainsKey(peer), d, a?.Mission == mission && a.Behind.Contains(peer))) return true;
        }
        return false;
    }

    private void WatchAttempt(Attempt a, PlayerProgress hp, QuestsProgress q, double now)
    {
        if (_adventure.Quests.Resolve(a.Mission) is not { Story: { } story } def) return;
        if (a.Photo is { } photo && now >= photo.Until)
        {
            SettlePhoto(a);
            if (!Current(a)) return;
        }
        var hostAt = _adventure.PositionOf?.Invoke(a.Host);
        // the area: leaving it ends the attempt after a grace the tracker warns about
        if (story.Area is { } area && hostAt is { } ha)
        {
            var verdict = StoryRules.Watch(Within(ha, area, 0), ref a.OutsideSince, now);
            bool outside = verdict != AreaVerdict.Inside;
            if (a.State.Outside != outside)
            {
                a.State.Outside = outside;
                hp.Touch(QuestsProgress.Section);
            }
            if (verdict == AreaVerdict.Ended)
            {
                End(a.Host, "you left its area");
                return;
            }
        }
        // a step's time limit
        if (a.State.Step < def.Steps.Length && StoryRules.TimedOut(def.Steps[a.State.Step], a.State.StepAt, Now))
        {
            Fail(a.Host, "out of time");
            return;
        }
        WatchMembers(a, def, story, hostAt);
        OfferTogether(a, def, hostAt);
        // the steps the story itself sees: a ride, an escort, for every player of the attempt; a helper's reach for its host.
        // What a player does may complete the mission and close the attempt: the players are a snapshot, and the pass stops then.
        FillPlayers(a);
        foreach (long player in _players)
        {
            if (!Current(a)) return;
            if (a.State.Step >= def.Steps.Length || _adventure.PositionOf?.Invoke(player) is not { } at) continue;
            string key = _adventure.KeyOf(player) ?? "";
            switch (def.Steps[a.State.Step])
            {
                case RideStep ride when RideOf?.Invoke(player) is { } ridden && StoryRules.RideMatches(ride.Kind, ridden)
                                         && (ride.At == null || Within(at, ride.At, 0)):
                    _adventure.Events.Raise(new Rode(player, key, ridden, ride.At?.Id));
                    break;
                case EscortNpcStep escort when Within(at, escort.At, 0) && (EscortWith?.Invoke(player, escort.Cast, escort.At) ?? true):
                    _adventure.Events.Raise(new Escorted(player, key, escort.Entity, escort.At.Id));
                    break;
                case ReachStep when player != a.Host:
                    var (e, n, _) = at.Lv95;
                    _adventure.ApplyChanges(a.Host, _adventure.Quests.OnPosition(q, e, n, Now, only: a.Mission));
                    break;
            }
        }
        if (!Current(a)) return;
        // a cutscene: its start once everyone is ready, its end when the last one is done, has left, or it has run out
        WatchCutscene(a);
        if (!Current(a)) return;
        SyncMembers(a);
        GivePresents(a.Host, def, q, a.State.Step);
        WatchBanter(a, def, story, q, hostAt, now);
    }

    /// <summary>Party members near the host join; helpers out of the party, the adventure or the area leave.</summary>
    private void WatchMembers(Attempt a, QuestDef def, StoryMission story, GlobalPos? hostAt)
    {
        var party = PartyOf?.Invoke(a.Host);
        _gone.Clear();
        foreach (long m in a.Members)
        {
            var at = _adventure.PositionOf?.Invoke(m);
            bool stays = StoryRules.Stays(party?.Contains(m) == true, _adventure.Active(m),
                story.Area is { } area ? at is { } ma && Within(ma, area, 0) : null,
                at is { } x && hostAt is { } h ? x.HorizontalDistanceTo(h) : double.PositiveInfinity);
            if (!stays) _gone.Add(m);
        }
        foreach (long m in _gone)
        {
            Leave(a, m);
            if (party?.Contains(m) != true || !_adventure.Active(m)) continue;
            // only too far away: they may come back, and are told how
            a.Behind.Add(m);
            string host = NameOf?.Invoke(a.Host) ?? "your friend";
            // where: out of view, the friend is on no map
            string where = a.State.Step < def.Steps.Length ? $" Where they are going: {def.Steps[a.State.Step].Line}." : "";
            Tell(m, $"You are too far from {host} to help. Catch up to go on together.{where}");
            GD.Print($"[story] {(_adventure.KeyOf(m) is { } k ? Short(k) : "?")} is left behind on {a.Mission}");
        }
        if (party == null || hostAt is not { } hpos) return;
        foreach (long m in party)
        {
            if (m == a.Host || m <= 0 || a.Members.Contains(m) || _adventure.Progress(m) is not { } mp) continue;
            var mq = mp.Get(QuestsProgress.Section);
            double d = _adventure.PositionOf?.Invoke(m) is { } at ? at.HorizontalDistanceTo(hpos) : double.PositiveInfinity;
            if (!StoryRules.Joins(true, _adventure.Active(m), _adventure.Quests.RunningStory(mq) != null, _hostOf.ContainsKey(m), d)) continue;
            TakeIn(a, m, mp, def);
        }
    }

    private void TakeIn(Attempt a, long m, PlayerProgress mp, QuestDef def)
    {
        a.Members.Add(m);
        a.Behind.Remove(m);
        _hostOf[m] = a.Host;
        _toldWaiting.Remove(m);
        _toldRide.Remove(m);
        mp.Get(QuestsProgress.Section).Joined = Mirror(a);
        mp.Touch(QuestsProgress.Section);
        CatchUp(m, a);
        Tell(m, $"You help {NameOf?.Invoke(a.Host) ?? "your friend"}: {def.Title}.");
        GD.Print($"[story] {Short(mp.Key)} joins {a.Mission} of {(_adventure.KeyOf(a.Host) is { } k ? Short(k) : "?")}");
    }

    /// <summary>The helpers' tracker mirrors follow the host's step.</summary>
    private void SyncMembers(Attempt a)
    {
        foreach (long m in a.Members)
        {
            if (_adventure.Progress(m) is not { } mp) continue;
            var mq = mp.Get(QuestsProgress.Section);
            if (mq.Joined is { } j && j.Step == a.State.Step && j.Count == a.State.Count && j.Tries == a.State.Tries) continue;
            mq.Joined = Mirror(a);
            mp.Touch(QuestsProgress.Section);
        }
    }

    private StoryJoin Mirror(Attempt a) => new()
    {
        Mission = a.Mission, Host = a.Host, HostName = NameOf?.Invoke(a.Host) ?? "", Step = a.State.Step, Count = a.State.Count,
        Attempt = a.Id, Tries = a.State.Tries,
    };

    /// <summary>
    /// The host left the adventure (a Battle Royale round): the attempt closes, its helpers leave, and the mission waits at its
    /// last checkpoint, as after a disconnect. The watch opens it again when the host is back.
    /// </summary>
    private void Pause(Attempt a, PlayerProgress hp, QuestsProgress q)
    {
        SettlePhoto(a);
        if (!Current(a)) return;
        foreach (long m in a.Members) Tell(m, "The mission waits: its host left the adventure.");
        Close(a);
        if (!_adventure.Quests.Restart(q, a.Mission, Now)) return;
        hp.Touch(QuestsProgress.Section);
        GD.Print($"[story] {Short(hp.Key)} left the adventure: {a.Mission} waits at step {(q.Active.TryGetValue(a.Mission, out var s) ? s.Step + 1 : 0)}");
        if (!q.Active.ContainsKey(a.Mission) && _adventure.Quests.Resolve(a.Mission) is { } def) Finished(a.Host, def);
    }

    /// <summary>A mission completed outside a step (its remaining steps' conditions failed on a start or a restart): paid as usual.</summary>
    private void Finished(long peer, QuestDef def) =>
        _adventure.ApplyChanges(peer, [new QuestChange(def.Id, QuestChangeKind.Completed, def.Steps.Length - 1, 0)]);

    private Attempt Open(long host, string mission, QuestState state)
    {
        if (_byHost.TryGetValue(host, out var was)) Close(was);
        // the same player under another peer id (a fast reconnect: the old id's progress stays loaded until it leaves)
        foreach (var o in _byHost.Values.Where(o => o.State == state).ToList()) Close(o);
        var a = new Attempt { Host = host, Mission = mission, State = state, Id = state.Started * 1000 + host % 1000 };
        _byHost[host] = a;
        _toldWaiting.Remove(host);
        _toldRide.Remove(host);
        return a;
    }

    private void Close(Attempt a)
    {
        ShutScene(a);
        DropTogether(a);
        _closing.Clear();
        _closing.AddRange(a.Members);
        foreach (long m in _closing) Leave(a, m);
        if (_byHost.TryGetValue(a.Host, out var cur) && cur == a) _byHost.Remove(a.Host);
    }

    private readonly List<long> _closing = new();

    /// <summary>The attempt is still its host's (nothing closed it during this pass).</summary>
    private bool Current(Attempt a) => _byHost.TryGetValue(a.Host, out var cur) && cur == a;

    private void Leave(Attempt a, long member)
    {
        if (a.Run != null) SendScene(member, a, SceneShut, 0);
        a.Members.Remove(member);
        a.CutDone.Remove(member);
        _hostOf.Remove(member);
        if (_adventure.Progress(member) is not { } mp) return;
        var mq = mp.Get(QuestsProgress.Section);
        if (mq.Joined == null) return;
        mq.Joined = null;
        mp.Touch(QuestsProgress.Section);
    }

    /// <summary>Fills <see cref="_players"/> with an attempt's host and helpers (a snapshot to iterate).</summary>
    private void FillPlayers(Attempt a)
    {
        _players.Clear();
        _players.Add(a.Host);
        _players.AddRange(a.Members);
    }

    // ---- events: a helper's for its host's mission, and the end of a mission ----------------------------------

    private void OnEvent(AdventureEvent e)
    {
        // a helper's act counts for its host's mission (a photo, a find, a delivery); the story's own are routed above
        if (_hostOf.TryGetValue(e.Peer, out long host) && _byHost.TryGetValue(host, out var a)
            && e is not (Talked or Chose or CutsceneDone or QuestCompleted or QuestAbandoned) && _adventure.Progress(host) is { } hp)
            _adventure.ApplyChanges(host, _adventure.Quests.OnEvent(hp.Get(QuestsProgress.Section), e, Now, only: a.Mission));
        if (e is QuestCompleted done && _adventure.Quests.Resolve(done.QuestId) is { Story: not null } def) Completed(e.Peer, def);
    }

    /// <summary>A host finished a story mission: the helpers' credit by the co-op table, then the next point's call.</summary>
    private void Completed(long peer, QuestDef def)
    {
        if (!_byHost.TryGetValue(peer, out var a) || a.Mission != def.Id)
        {
            Call(peer, def);
            return;
        }
        var set = _adventure.Progress(peer) is { } hp ? StoryRules.HandedOn(def, hp.Get(QuestsProgress.Section), a.State.Set) : a.State.Set;
        var members = new List<long>(a.Members);
        Close(a);
        foreach (long m in members)
        {
            if (_adventure.Progress(m) is not { } mp || _adventure.Quests.ChainOf(def) is not { } chain) continue;
            var mq = mp.Get(QuestsProgress.Section);
            var credit = StoryRules.Credit(mq, def, chain, set);
            GD.Print($"[story] {Short(mp.Key)} helped on {def.Id}: {credit}");
            switch (credit)
            {
                case CoopCredit.Full:
                    QuestEngine.Count(mq, def, set, Now);
                    mp.Touch(QuestsProgress.Section);
                    _adventure.Note(m, new QuestChange(def.Id, QuestChangeKind.Completed, def.Steps.Length - 1, 0));
                    foreach (var r in StoryRules.RewardsOf(def, mq)) _adventure.Grant(m, r, "quest:" + def.Id);
                    GivePresents(m, def, mq, def.Steps.Length);
                    _adventure.Events.Raise(new QuestCompleted(m, mp.Key, def.Id));
                    break;
                case CoopCredit.Helped:
                    PayHelper(m, def);
                    break;
                case CoopCredit.NotYet:
                    PayHelper(m, def);
                    Ask(m, def, set);
                    break;
            }
        }
        Call(peer, def);
    }

    private void PayHelper(long peer, QuestDef def)
    {
        foreach (var r in StoryRules.HelpedRewards(def)) _adventure.Grant(peer, r, "story-help:" + def.Id);
        _adventure.Note(peer, new QuestChange(def.Id, QuestChangeKind.Helped, def.Steps.Length - 1, 0));
    }

    /// <summary>"Count this mission for you too?": an invite to the helper alone, default no (it lapses).</summary>
    private void Ask(long peer, QuestDef def, Dictionary<string, string>? set)
    {
        if (Net.InviteService.Server is not { } invites) return;
        long key = _nextAsk++;
        _asked[key] = (peer, def.Id, set == null ? null : new Dictionary<string, string>(set));
        string sent = invites.Send(InviteKind, 0, peer, $"Count \"{def.Title}\" for you too?",
            "Spoiler: it comes later in your story. It counts as done, with its choices. Default: no.", out var invite, key);
        if (invite == null)
        {
            _asked.Remove(key);
            GD.Print($"[story] could not ask {peer} to count {def.Id}: {sent}");
        }
    }

    private string CountAsked(long peer, long key)
    {
        if (!_asked.Remove(key, out var ask) || ask.Peer != peer) return "That question is over.";
        if (_adventure.Progress(peer) is not { } p || _adventure.Quests.Resolve(ask.Mission) is not { } def) return "Not now.";
        var q = p.Get(QuestsProgress.Section);
        // its story may have moved on since the question (a branch taken elsewhere): only a mission still ahead counts
        if (_adventure.Quests.ChainOf(def) is not { } chain || StoryRules.Credit(q, def, chain) != CoopCredit.NotYet) return "Not any more.";
        if (!QuestEngine.Count(q, def, ask.Set, Now)) return "Already counted.";
        p.Touch(QuestsProgress.Section);
        foreach (var r in StoryRules.CountedRewards(def)) _adventure.Grant(peer, r, "story-count:" + def.Id);
        GivePresents(peer, def, q, def.Steps.Length);
        _adventure.Events.Raise(new QuestCompleted(peer, p.Key, def.Id));
        GD.Print($"[story] {Short(p.Key)} counts {def.Id}");
        return $"\"{def.Title}\" counts for you too.";
    }

    /// <summary>The phone rings once after a mission (plan 3.3) when the player's next mission has a call. It starts nothing.</summary>
    private void Call(long peer, QuestDef done)
    {
        if (_adventure.Progress(peer) is not { } p || _adventure.Quests.ChainOf(done) is not { } chain) return;
        if (chain.Next(p.Get(QuestsProgress.Section)) is not { Story.Call: { } call } next || !Here(next)) return;
        if (Connected(peer)) RpcId(peer, MethodName.Called, call.Cast, call.Line);
        else if (!_networked) Called(call.Cast, call.Line);
    }

    /// <summary>
    /// A peer's progress loaded (a join, offline at once): a story mission it had running resumes at its last checkpoint (a
    /// quit is not a failure, and the area's grace starts again), the helper's mirror is cleared, and it learns the story is on.
    /// </summary>
    private void OnLoaded(long peer)
    {
        if (_adventure.Progress(peer) is not { } p) return;
        var q = p.Get(QuestsProgress.Section);
        bool touched = q.Joined != null;
        q.Joined = null;
        if (_adventure.Quests.RunningStory(q) is { } running && _adventure.Quests.Restart(q, running, Now))
        {
            touched = true;
            if (!q.Active.ContainsKey(running) && _adventure.Quests.Resolve(running) is { } def) Finished(peer, def);
        }
        if (touched) p.Touch(QuestsProgress.Section);
        if (Connected(peer)) RpcId(peer, MethodName.TellOn, On);
    }

    /// <summary>Checks: this player quits here and comes back: nothing the server kept of the attempt is left, only the saved progress.</summary>
    internal void ComeBack(long peer)
    {
        if (_byHost.TryGetValue(peer, out var a)) Close(a);
        _walkers.Clear();
        OnLoaded(peer);
    }

    // ---- RPCs: client -> server --------------------------------------------------------------------------

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestStepDone(string missionId, int step, string option) { if (_server) StepDone(Multiplayer.GetRemoteSenderId(), missionId, step, option); }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestResume(string chainId) { if (_server) Resume(Multiplayer.GetRemoteSenderId(), chainId); }

    // ---- RPCs: server -> owner ------------------------------------------------------------------------------

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TellOn(bool on)
    {
        if (_server) return;
        SetOn(on);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void StepRefused(string missionId, int step)
    {
        if (_cued.Mission != missionId || _cued.Step != step) return;
        DropCue();
        _cueAgain = GameClock.Now + CueRetry;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Told(string line)
    {
        GD.Print($"[story] {line}");
        LastTold = line;
        Toast?.Invoke(line);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Called(string cast, string line)
    {
        var call = new StoryCall(cast, line);
        GD.Print($"[story] the phone rings: {cast}: {line}");
        LastCall = call;
        if (StoryHooks.Call is { } ring) ring(call);
        else Toast?.Invoke($"{StoryRules.CastName(cast, MyFlag)} calls: \"{line}\"");
    }

    /// <summary>Client: the last line the story told this player, and the last call (checks).</summary>
    public string LastTold { get; private set; } = "";
    public StoryCall? LastCall { get; private set; }

    private void Tell(long peer, string line)
    {
        if (Connected(peer)) RpcId(peer, MethodName.Told, line);
        else if (!_networked && peer == AdventureService.LocalPeer) Told(line);
    }

    private string Refuse(long peer, string why) => _adventure.Refuse(peer, why);

    /// <summary>Refuses a story step its client may play again (a talk away from its place): the client cues it again later.</summary>
    private string RefuseStep(long peer, string missionId, int step, string why)
    {
        if (Connected(peer)) RpcId(peer, MethodName.StepRefused, missionId, step);
        else if (!_networked && peer == AdventureService.LocalPeer) StepRefused(missionId, step);
        return Refuse(peer, why);
    }

    // ---- helpers --------------------------------------------------------------------------------------

    private bool Within(GlobalPos at, TargetRef target, float slack)
    {
        if (_adventure.Quests.Locate(target) is not (var e, var n, var r)) return false;
        return at.HorizontalDistanceTo(GlobalPos.FromLv95(e, n, at.Alt)) <= r + slack;
    }

    /// <summary>A mission's start is on this map: a smaller map has only a part of the story, and says so in the Journal.</summary>
    private bool Here(QuestDef mission) => OnMap == null || TestChain
        || mission.Story is { } s && _adventure.Quests.Locate(s.StartAt) is (var e, var n, _) && OnMap(e, n);

    private bool Near(long peer, TargetRef target) => _adventure.PositionOf?.Invoke(peer) is { } at && Within(at, target, StoryRules.SlackM);

    private double Hour(GlobalPos at) => HourAt?.Invoke(at) ?? 12.0;

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    private readonly HashSet<long> _connected = new();
    private void OnPeerConnected(long id) => _connected.Add(id);
    private void OnPeerDisconnected(long id) => _connected.Remove(id);

    private bool Connected(long peer) => peer > 0 && _server && _networked && Multiplayer.MultiplayerPeer != null && _connected.Contains(peer);

    private static string Short(string key) => key.Length > 13 ? key[..13] : key;
}
