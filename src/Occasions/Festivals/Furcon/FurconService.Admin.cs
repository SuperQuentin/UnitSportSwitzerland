using System.Text.Json;
using Godot;
using UnitSport.Adventure;
using UnitSport.Core;
using UnitSport.Interiors;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>What the server answers an admin's request: done, refused, or a question to say yes to first (the same request again, confirmed).</summary>
public enum EventStatus { Done = 0, Refused = 1, Ask = 2 }

public sealed record EventReply(EventStatus Status, string Text);

/// <summary>One of the four events an admin runs: how it stands, the programme row it is (-1 the fireworks), whether it runs by hand, who is there.</summary>
public sealed record EventCard(EventPhase Phase, int Item, bool Forced, int People, int Bots);

/// <summary>A row of today's programme on the events page.</summary>
public sealed record EventRow(int Item, EventPhase Phase, int People, int Bots);

/// <summary>An occasion the server knows: running now, and whether an admin started or stopped it by hand.</summary>
public sealed record OccasionRow(string Id, string Title, bool Running, bool Started, bool Stopped);

/// <summary>
/// Everything the events page shows, as the server has it: the convention's day and hour, the four events, the day's programme, the ballroom's queue, and what is
/// changed by hand (<paramref name="Left"/>: seconds until the event started by hand ends by itself, 0 with none).
/// </summary>
public sealed record EventBoard(int Day, double Hour, bool Changed, int Left, int NextItem, bool MusicStopped, EventCard[] Cards, EventRow[] Rows, int[] Queue, OccasionRow[] Occasions);

/// <summary>
/// Running the convention's events by hand (#2342, playtest of 22 Dec 2026, note 3; <c>docs/notes/occasions/festival-furcon.md</c> "The events page"): the
/// server's side of <see cref="EventsScreen"/> and <c>/event</c>. What an admin changes is a <see cref="FurconOverrides"/> laid over the programme's clock
/// (<see cref="Overlaid"/>), so every system that reads <see cref="State"/> (stage, music, bots, HUD) follows by itself; nothing is saved, and a restarted server
/// keeps to the programme. A round, a show or fireworks out of their time give places but no Batzen, rosettes or stamps. Every request is checked here:
/// <see cref="IsAdmin"/> is the server's own word on the sender, the page's own right only hides a menu entry.
/// </summary>
public partial class FurconService
{
    /// <summary>The longest occasion id a request may carry.</summary>
    private const int MaxId = 40;

    private static readonly JsonSerializerOptions BoardJson = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly FurconOverrides _overrides = new();
    private bool _musicStopped;

    /// <summary>Authority: an admin has the ballroom's music off: the DJ takes no song and no bot asks for one.</summary>
    internal bool MusicStopped => _musicStopped;

    private FurconState _clock = FurconState.Off;   // what the programme alone says is on

    /// <summary>Server: whether a peer is an operator (<c>ChatManager.IsAdminPeer</c>). Unset: nobody is.</summary>
    public Func<long, bool>? IsAdmin { get; set; }

    /// <summary>Authority: requests refused because the sender is no admin (checks).</summary>
    public int AdminRefusals { get; private set; }

    /// <summary>The last board the server sent this peer (offline: read on asking).</summary>
    public EventBoard? Events { get; private set; }

    public event Action? EventsChanged;

    /// <summary>The server's answer to this peer's request, with the request (to send again, confirmed).</summary>
    public event Action<EventReply, EventAct, int, string>? EventAnswered;

    /// <summary>What is on with the admin's changes laid over the programme.</summary>
    private FurconState Overlaid(FurconState clock)
    {
        _clock = clock;
        if (!clock.On)
        {
            _overrides.Clear();
            _musicStopped = false;
            return clock;
        }
        if (_overrides.Step(clock.NowIndex, SharedNow())) GD.Print("[furcon] events: the programme takes over again");
        var now = _overrides.Apply(clock.NowIndex);
        // a stopped speaker is that event's: the next one has its music
        if (_musicStopped && !now.Any(i => StageEvents.Of(FurconProgramme.Items[i]) != null)) _musicStopped = false;
        return ReferenceEquals(now, clock.NowIndex) ? clock : clock with { NowIndex = now };
    }

    // ---- the requests (authority) --------------------------------------------------------------------

    /// <summary>
    /// Authority: does what an admin asks (the caller has checked that they are one) and says how it went. With <paramref name="confirmed"/> false, what would throw a
    /// contest round away or stop a crowd is answered by the question instead.
    /// </summary>
    public EventReply RunEvent(long by, EventAct act, int arg = 0, string id = "", bool confirmed = false)
    {
        if (!Authority) return new(EventStatus.Refused, "Not here.");
        var reply = act is EventAct.OccasionStart or EventAct.OccasionStop or EventAct.OccasionAuto ? RunOccasion(act, id, confirmed) : RunOwn(act, arg, confirmed);
        if (reply.Status == EventStatus.Done) GD.Print($"[furcon] events: peer {by} {act} {(id.Length > 0 ? id : arg.ToString(System.Globalization.CultureInfo.InvariantCulture))}: {reply.Text}");
        return reply;
    }

    private static EventReply Done(string text) => new(EventStatus.Done, text);
    private static EventReply No(string text) => new(EventStatus.Refused, text);

    private EventReply RunOwn(EventAct act, int arg, bool confirmed)
    {
        if (Running is not { } run || !State.On) return No("The convention is not on.");
        double now = SharedNow();
        switch (act)
        {
            case EventAct.Start when StageEvents.Valid(arg):
                return StartEvent((StageEvent)arg, null, confirmed);
            case EventAct.End when StageEvents.Valid(arg):
                return EndEvent((StageEvent)arg, confirmed);
            case EventAct.Next:
            {
                var on = OnStage;
                var row = StageEvents.NextOf(on, State.Day, (Hour ?? _festivals.Hour)(), State.Halloween);
                if (!confirmed && Question("Skipping") is { } ask) return new(EventStatus.Ask, ask);
                if (on != null) EndEvent(StageEvents.Of(on)!.Value, confirmed: true);
                return StartEvent(StageEvents.Of(row)!.Value, row, confirmed: true);
            }
            case EventAct.Normal:
            {
                bool hand = _festivals.HandShow(run.Id);
                if (!_overrides.Any && !_musicStopped && !hand) return No("Nothing is changed: the programme runs as planned.");
                bool room = _overrides.Forced >= 0;
                if (room && !confirmed && Question("Going back to the programme") is { } ask) return new(EventStatus.Ask, ask);
                if (room) ClearRoom("The programme goes on as planned.");
                if (hand) _festivals.StopShow(run.Id);
                _overrides.Clear();
                _musicStopped = false;
                Follow(now);
                return Done("The programme runs as planned again.");
            }
            case EventAct.ContestGo:
                if (_contest is not { Phase: ContestPhase.SignUp }) return No("No sign-ups are open.");
                Contested(_contest.Begin(now));
                MusicStep(now);
                return _contest is { Phase: ContestPhase.Turn } ? Done($"{_contest.Current!.Name} dances first.") : No("Nobody is on the list yet.");
            case EventAct.ContestTurn:
                if (_contest is not { Phase: ContestPhase.Turn }) return No("Nobody is dancing.");
                Contested(_contest.EndTurn(now));
                MusicStep(now);
                return Done(_contest is { Current: { } up } ? $"{up.Name} is up." : "That was the last dancer: the results are up.");
            case EventAct.SongSkip:
                // nothing queued: another CD of the library, or the house beat would only begin again
                if (_music.Song >= 0 && _music.Queued.Count == 0 && NextCd(_music.Song) is { } other) QueueSong(other);
                if (!_music.Skip(now, Audio.Cd.CdLibrary.Instance?.RatBeatId ?? -1, SongLength)) return No("No song is playing.");
                SendSong();
                SongStep();   // a skipped song someone asked for is done: they may ask again
                return Done($"Now playing: {SongTitle(_music.Song)}.");
            case EventAct.SongStop:
                if (_music.Song < 0) return No("No song is playing.");
                _musicStopped = true;
                MusicStep(now);
                SongStep();
                return Done("The music is off until you play it again or the event ends.");
            case EventAct.SongPlay:
                if (!_musicStopped) return No("The music is not stopped: it plays at a party and during a contest turn.");
                _musicStopped = false;
                MusicStep(now);
                return Done("The music is on again.");
            case EventAct.SongQueue:
                return QueueSong(arg) ? Done($"Queued: {SongTitle(arg)}.") : No($"Not queued: it plays or waits already, is shorter than {StageMusic.Shortest:0} s, or {StageMusic.MaxQueued} songs wait.");
            default:
                return No("There is no such event.");
        }
    }

    private static int? NextCd(int after)
    {
        var fit = Audio.Cd.CdLibrary.Instance?.All.Values.Where(cd => cd.Id != after && cd.Duration >= StageMusic.Shortest).Select(cd => cd.Id).Order().ToList() ?? [];
        return fit.Count == 0 ? null : fit.Find(id => id > after) is var next && next > after ? next : fit[0];
    }

    private static string SongTitle(int cd) => Audio.Cd.CdLibrary.Instance?.Find(cd)?.Title ?? "nothing";

    /// <summary>The ballroom's event on now, or null.</summary>
    private ProgrammeItem? OnStage => State.Now.FirstOrDefault(i => StageEvents.Of(i) != null);

    /// <summary>What is lost when the ballroom's event stops now, as a question; null when nothing is.</summary>
    private string? Question(string what) =>
        OnStage == null && _contest == null && !ShowPlaying ? null : EventRules.Question(_contest, InBallroom().Count(p => !IsBotPeer(p)) - (BallroomOf(_asker) != null ? 1 : 0), what);

    private long _asker;   // who the request being served is from: they know what they do, and are neither counted nor told

    private EventReply StartEvent(StageEvent e, ProgrammeItem? row, bool confirmed)
    {
        string title = StageEvents.Title(e);
        if (e == StageEvent.Fireworks)
        {
            if (!_festivals.StartShow(FurconBrand.Id)) return No(Site == null ? "The convention is held nowhere in this region." : "Fireworks are on already.");
            foreach (long peer in OnSite()) SayTo(peer, "Fireworks over the hotel in a few seconds: look up!");
            return Done($"The fireworks start in {FestivalShows.StartLead:0} s.");
        }
        if (State.Now.Any(i => StageEvents.Of(i) == e)) return No($"The {Lower(title)} is on already.");
        row ??= StageEvents.RowOf(e, State.Day, State.Halloween)!;
        if (!confirmed && Question($"Starting the {Lower(title)}") is { } ask) return new(EventStatus.Ask, ask);
        ClearRoom(null);
        double now = SharedNow();
        _musicStopped = false;
        _overrides.Start(row, now);
        Follow(now);
        if (e == StageEvent.Show) BeginShow(now);
        foreach (long peer in OnSite()) SayTo(peer, $"{row.Title}: starting now in the {FurconPlace.Title(row.Place)}.");
        return Done(e switch
        {
            StageEvent.Contest => "The contest is on: sign-ups at the stand by the stage. An extra round, no prizes.",
            StageEvent.Show => "The puppet show starts in a few seconds.",
            _ => $"{row.Title}: the lights and the music are on.",
        });
    }

    private EventReply EndEvent(StageEvent e, bool confirmed)
    {
        string title = StageEvents.Title(e);
        if (e == StageEvent.Fireworks)
        {
            int watching = OnSite().Count();
            if (Running is not { ShowStart: > 0 }) return No("No fireworks are on.");
            if (!confirmed && watching >= EventRules.Crowd) return new(EventStatus.Ask, $"{watching} visitors are on the site. Stopping ends the fireworks for them.");
            _festivals.StopShow(FurconBrand.Id);
            return Done("The fireworks stop.");
        }
        if (!Going(e)) return No($"The {Lower(title)} is not on.");
        if (!confirmed && Question("Ending it") is { } ask) return new(EventStatus.Ask, ask);
        ClearRoom($"The {Lower(title)} was ended by an organiser.");
        _overrides.End(e, _clock.NowIndex);
        Follow(SharedNow());
        return Done($"The {Lower(title)} is over.{(OnStage is { } back ? $" The programme's own goes on: {back.Title}." : "")}");
    }

    private static string Lower(string title) => char.ToLowerInvariant(title[0]) + title[1..];

    /// <summary>An event is on: the programme's or an admin's, or its hours are over and the round or the show still goes on.</summary>
    private bool Going(StageEvent e) =>
        State.Now.Any(i => StageEvents.Of(i) == e) || e == StageEvent.Contest && _contest != null || e == StageEvent.Show && ShowPlaying;

    private bool ShowPlaying => _showStart != 0 && SharedNow() < _showStart + PuppetTimeline.Duration;

    /// <summary>
    /// Stops what the ballroom is at: a round not finished is thrown away (nobody placed or paid, and its entrants may enter again), a show ends without a stamp.
    /// The people in the room and the entrants are told <paramref name="line"/>, or that the round was stopped when it is null.
    /// </summary>
    private void ClearRoom(string? line)
    {
        var told = new HashSet<long>(InBallroom());
        if (_contest is { Phase: ContestPhase.SignUp or ContestPhase.Turn } round)
        {
            foreach (var c in round.Contestants)
            {
                told.Add(c.Peer);
                if (!_contestExtra) _entered.RemoveWhere(k => k.StartsWith($"{c.Peer}|", StringComparison.Ordinal));
            }
            line = $"{line ?? "The dance contest was stopped by an organiser."} The round does not count.";
        }
        if (_contest != null)
        {
            _contest = null;
            SendContest();
        }
        if (_showStart != 0)
        {
            if (ShowPlaying) line ??= "The puppet show was stopped by an organiser.";
            _showStart = 0;
            _showWatching = false;
            _watched.Clear();
            SendShow();
        }
        if (line != null)
            foreach (long peer in told) SayTo(peer, line);
    }

    /// <summary>Everything that reads the programme follows at once: the state goes out, the speaker starts or stops, the bots look at what is on again.</summary>
    private void Follow(double now)
    {
        Tick();
        MusicStep(now);
        double game = GameClock.Now;
        foreach (long id in _botIds)
            if (Bots.BotDirector.Instance?.Get(id)?.Brain is FurconBrain brain) brain.LookAgain(game);
    }

    private void SayTo(long peer, string line)
    {
        if (peer > 0 && peer != _asker) Say(peer, line);
    }

    private IEnumerable<long> Bodies() => _adventure.Peers.Where(p => p > 0 && _adventure.Active(p)).Concat(_botIds);

    private List<long> InBallroom() => Bodies().Where(p => BallroomOf(p) != null).ToList();

    private IEnumerable<long> OnSite() => _adventure.Peers.ToArray().Where(p => p > 0 && _adventure.Active(p) && PlaceIn(p) != null || p > 0 && BallroomOf(p) != null);

    private EventReply RunOccasion(EventAct act, string id, bool confirmed)
    {
        if (OccasionManager.Instance is not { } om) return No("Occasions are not running.");
        if (act == EventAct.OccasionAuto)
        {
            if (!confirmed) return new(EventStatus.Ask, "Every occasion started or stopped by hand goes back to its own dates, for everyone.");
            om.RunCommand(["auto"], isAdmin: true);
            return Done("The occasions follow the calendar.");
        }
        if (om.Known.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase)) is not { } entry) return No("There is no such occasion.");
        string title = OccasionRegistry.Get(entry.Id).Title;
        if (act == EventAct.OccasionStop && !confirmed) return new(EventStatus.Ask, $"{title} stops for everyone until it is started again or the occasions follow the calendar.");
        om.RunCommand([act == EventAct.OccasionStart ? "start" : "stop", entry.Id], isAdmin: true);
        return Done(act == EventAct.OccasionStart ? $"{title} is on." : $"{title} is stopped.");
    }

    // ---- what the page shows ---------------------------------------------------------------------------

    /// <summary>The programme place a body is at, or null away from the convention: its room, outdoors the nearest place within reach, "" elsewhere on the site.</summary>
    private string? PlaceIn(long peer)
    {
        if (FurconInteriors.Where(peer) is { } at)
        {
            bool hostel = at.Layout.Type == BuildingType.ConHostel;
            return at.Room.Type switch
            {
                RoomType.Ballroom => FurconPlace.Ballroom,
                RoomType.ConDining => FurconPlace.Dining,   // a meal is one row for both houses
                RoomType.ConBar => FurconPlace.Bar,
                RoomType.DealersHall => FurconPlace.DealersHall,
                RoomType.FurLounge => hostel ? FurconPlace.HostelCommon : FurconPlace.LoungeHotel,
                RoomType.Lobby => hostel ? "" : FurconPlace.HotelLobby,
                _ => "",
            };
        }
        if (PosOf(peer) is not { } pos) return null;
        string? best = Site is { } site && site.DistanceTo(pos) <= site.RadiusM ? "" : null;
        double near = double.MaxValue;
        foreach (string place in OutdoorPlaces)
            if (PlaceOf(place) is { } spot && pos.HorizontalDistanceTo(spot.At) is var d && d < near && d <= Math.Max(spot.Radius, 25)) (best, near) = (place, d);
        return best;
    }

    private static readonly string[] OutdoorPlaces = [FurconPlace.Pool, FurconPlace.Campfire, FurconPlace.StationSquare, FurconPlace.Village];

    /// <summary>Authority: the page's board now. Worked out only when asked for.</summary>
    public EventBoard ReadBoard()
    {
        double hour = (Hour ?? _festivals.Hour)();
        var people = new Dictionary<string, (int People, int Bots)>(StringComparer.Ordinal);
        int all = 0;
        if (State.On)
            foreach (long peer in Bodies())
            {
                if (PlaceIn(peer) is not { } place) continue;
                bool bot = IsBotPeer(peer);
                if (!bot) all++;
                var (p, b) = people.GetValueOrDefault(place);
                people[place] = bot ? (p, b + 1) : (p + 1, b);
            }
        var rows = new List<EventRow>();
        var cards = new EventCard[StageEvents.Count];
        if (State.On)
        {
            var on = State.NowIndex.ToHashSet();
            foreach (var item in FurconProgramme.Day(State.Day, State.Halloween))
            {
                int i = Array.IndexOf(FurconProgramme.Items, item);
                var (p, b) = people.GetValueOrDefault(item.Place);
                rows.Add(new EventRow(i, FurconOverrides.PhaseOf(item, State.Day, hour, on.Contains(i), _overrides.Ended(i)), p, b));
            }
            for (int k = 0; k < cards.Length; k++)
            {
                var e = (StageEvent)k;
                if (e == StageEvent.Fireworks)
                {
                    bool show = Running is { ShowStart: > 0 };
                    cards[k] = new EventCard(show ? EventPhase.Running : State.Day == FurconProgramme.Days && hour > PartyRules.FireworksHour ? EventPhase.Over : EventPhase.Upcoming,
                        -1, show && _festivals.HandShow(FurconBrand.Id), all, 0);
                    continue;
                }
                var item = State.Now.FirstOrDefault(i => StageEvents.Of(i) == e) ?? StageEvents.RowOf(e, State.Day, State.Halloween)!;
                int at = Array.IndexOf(FurconProgramme.Items, item);
                var (p, b) = people.GetValueOrDefault(item.Place);
                cards[k] = new EventCard(FurconOverrides.PhaseOf(item, State.Day, hour, Going(e), _overrides.Ended(at)), at, _overrides.IsForced(e), p, b);
            }
        }
        else cards = [];
        var om = OccasionManager.Instance;
        var occasions = om == null ? [] : om.Status().Select(o => new OccasionRow(o.Id, OccasionRegistry.Get(o.Id).Title, o.Running, o.Started, o.Stopped)).ToArray();
        int next = State.On ? Array.IndexOf(FurconProgramme.Items, StageEvents.NextOf(OnStage, State.Day, hour, State.Halloween)) : -1;
        return new EventBoard(State.Day, hour, _overrides.Any || _musicStopped || State.On && _festivals.HandShow(FurconBrand.Id),
            _overrides.Forced >= 0 ? (int)Math.Max(0, _overrides.Until - SharedNow()) : 0, next, _musicStopped, cards, rows.ToArray(), _music.Queued.ToArray(), occasions);
    }

    // ---- /event ------------------------------------------------------------------------------------------

    /// <summary>The words of <c>/event</c>, for the completion.</summary>
    public static readonly string[] EventWords = ["list", "start", "end", "next", "normal", "go", "turn", "song"];
    public static readonly string[] SongWords = ["skip", "stop", "play", "queue"];
    private const string EventUsage = "Usage: /event [list | start <event> | end <event> | next | normal | go | turn | song skip|stop|play|queue <CD number>] [confirm]; events: contest, show, party, fireworks";

    /// <summary><c>/event</c> from the chat or the server's console: the same requests as the page's, a last word <c>confirm</c> its second yes.</summary>
    public List<string> EventCommand(long by, string[] args, bool admin)
    {
        if (!admin) return ["'/event' is an admin command."];
        if (Rounds.Playing(by)) return ["Not in a match."];
        bool yes = args.Length > 0 && args[^1].Equals("confirm", StringComparison.OrdinalIgnoreCase);
        if (yes) args = args[..^1];
        string verb = args.Length > 0 ? args[0].ToLowerInvariant() : "list", what = args.Length > 1 ? args[1].ToLowerInvariant() : "";
        if (verb == "list") return EventLines();
        int e = Array.IndexOf(StageEvents.Words, what), cd = -1;
        (EventAct Act, int Arg)? ask = verb switch
        {
            "start" when e >= 0 => (EventAct.Start, e),
            "end" when e >= 0 => (EventAct.End, e),
            "next" => (EventAct.Next, 0),
            "normal" => (EventAct.Normal, 0),
            "go" => (EventAct.ContestGo, 0),
            "turn" => (EventAct.ContestTurn, 0),
            "song" when what == "skip" => (EventAct.SongSkip, 0),
            "song" when what == "stop" => (EventAct.SongStop, 0),
            "song" when what == "play" => (EventAct.SongPlay, 0),
            "song" when what == "queue" && args.Length > 2 && int.TryParse(args[2], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out cd) => (EventAct.SongQueue, cd),
            _ => null,
        };
        if (ask is not var (act, arg)) return [EventUsage];
        var reply = Serve(by, act, arg, "", yes);
        return [reply.Status == EventStatus.Ask ? $"{reply.Text} Add \"confirm\" to do it." : reply.Text];
    }

    private List<string> EventLines()
    {
        var board = ReadBoard();
        if (board.Day < 1) return ["The convention is not on."];
        var lines = new List<string> { $"{FurconBrand.Name}, day {board.Day}, {ProgrammeItem.Clock(board.Hour)}{(board.Changed ? ", changed by hand" : "")}" };
        for (int i = 0; i < board.Cards.Length; i++)
            lines.Add($"  {StageEvents.Words[i]}: {board.Cards[i].Phase.ToString().ToLowerInvariant()}{(board.Cards[i].Forced ? " (by hand)" : "")}, {board.Cards[i].People} visitors");
        return lines;
    }

    private EventReply Serve(long by, EventAct act, int arg, string id, bool confirmed)
    {
        _asker = by;
        try { return RunEvent(by, act, arg, id, confirmed); }
        finally { _asker = 0; }
    }

    // ---- wire ----------------------------------------------------------------------------------------------

    /// <summary>The events page, open: asks for the board (once a second).</summary>
    public void AskBoard()
    {
        if (Authority) ApplyBoard(ReadBoard());
        else RpcId(1, MethodName.AskBoardRpc);
    }

    /// <summary>The events page's request; the answer is <see cref="EventAnswered"/>, then a fresh board.</summary>
    public void AskEvent(EventAct act, int arg = 0, string id = "", bool confirmed = false)
    {
        if (!Authority) { RpcId(1, MethodName.AskEventRpc, (int)act, arg, id, confirmed); return; }
        var reply = Serve(AdventureService.LocalPeer, act, arg, id, confirmed);
        ApplyBoard(ReadBoard());
        EventAnswered?.Invoke(reply, act, arg, id);
    }

    /// <summary>Server: whether the sender may run events now; a player without the right is refused and counted, whatever their own game says.</summary>
    private bool MayRun(long peer)
    {
        if (IsAdmin?.Invoke(peer) == true && !Rounds.Playing(peer)) return true;
        AdminRefusals++;
        GD.Print($"[furcon] events: peer {peer} is no admin, refused");
        return false;
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskBoardRpc()
    {
        long peer = Multiplayer.GetRemoteSenderId();
        if (!_server || !_festivals.Allowed(peer) || !MayRun(peer)) return;
        SendBoardTo(peer);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskEventRpc(int act, int arg, string id, bool confirmed)
    {
        long peer = Multiplayer.GetRemoteSenderId();
        if (!_server || !_festivals.Allowed(peer)) return;
        EventReply reply;
        if (!MayRun(peer)) reply = No("Only an admin runs the events.");
        else if (!Enum.IsDefined((EventAct)act) || arg < 0 || id == null || id.Length > MaxId) reply = No("There is no such event.");
        else
        {
            reply = Serve(peer, (EventAct)act, arg, id, confirmed);
            SendBoardTo(peer);
        }
        RpcId(peer, MethodName.TellEventReply, (int)reply.Status, reply.Text, act, arg, id is { Length: <= MaxId } ? id : "");
    }

    private void SendBoardTo(long peer) => RpcId(peer, MethodName.TellEventBoard, JsonSerializer.Serialize(ReadBoard(), BoardJson));

    private void ApplyBoard(EventBoard board)
    {
        Events = board;
        EventsChanged?.Invoke();
    }

    /// <summary>Server → an admin with the events page open: the board.</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TellEventBoard(string json)
    {
        try
        {
            if (JsonSerializer.Deserialize<EventBoard>(json, BoardJson) is { Cards: not null, Rows: not null, Queue: not null, Occasions: not null } board) ApplyBoard(board);
        }
        catch (JsonException e) { GD.PushWarning($"[furcon] unreadable events board from the server: {e.Message}"); }
    }

    /// <summary>Server → who asked: how their request went, or the question to say yes to.</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TellEventReply(int status, string text, int act, int arg, string id)
    {
        GD.Print($"[furcon] events: {(EventStatus)status}: {text}");
        EventAnswered?.Invoke(new EventReply((EventStatus)status, text), (EventAct)act, arg, id);
    }
}
