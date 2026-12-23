using Godot;
using UnitSport.Adventure;
using UnitSport.Core;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The programme's state as every peer shows it (#2342): the festival day, whether the Halloween editions run, the items running now
/// and the next one, as indices into <see cref="FurconProgramme.Items"/> (the same table in every build of one protocol).
/// </summary>
public sealed record FurconState(int Day, bool Halloween, int[] NowIndex, int NextIndex)
{
    public static readonly FurconState Off = new(0, false, [], -1);

    /// <summary>The convention runs (a festival day).</summary>
    public bool On => Day > 0;

    public IEnumerable<ProgrammeItem> Now => NowIndex.Where(i => i >= 0 && i < FurconProgramme.Items.Length).Select(i => FurconProgramme.Items[i]);

    /// <summary>The item the HUD names first: the latest begun, or null when nothing runs.</summary>
    public ProgrammeItem? Headline => NowIndex.Length > 0 && NowIndex[0] >= 0 && NowIndex[0] < FurconProgramme.Items.Length ? FurconProgramme.Items[NowIndex[0]] : null;

    public ProgrammeItem? Next => NextIndex >= 0 && NextIndex < FurconProgramme.Items.Length ? FurconProgramme.Items[NextIndex] : null;

    /// <summary>Two states are the same programme moment (what decides a send).</summary>
    public bool SameAs(FurconState o) => Day == o.Day && Halloween == o.Halloween && NextIndex == o.NextIndex && NowIndex.SequenceEqual(o.NowIndex);
}

/// <summary>
/// The convention's service (#2342, <c>docs/notes/occasions/festival-furcon.md</c>), at <c>World/Adventure/Festivals/Furcon</c> on the server
/// and every client (RPCs route by node path; it exists exactly where <see cref="FestivalService"/> does). The authority (the dedicated server,
/// offline the client as peer 1) holds the programme's clock: once a second it reads the running festival's day, the sky hour and whether
/// Halloween is on, works out what runs now and next (<see cref="FurconProgramme"/>), and tells every adventuring peer when that changes
/// (<c>TellProgramme</c>, and a peer whose progress loads). Nothing goes on the wire per frame.
/// <para>
/// It also keeps the <b>place registry</b>: where each <see cref="FurconPlace"/> is, as a <see cref="GlobalPos"/> (and the interior a body enters to
/// reach a room). The outdoor places come from <see cref="FurconPlaces.Defaults"/> round the resolved site; the hotel's and hostel's rooms stand at
/// their building's point until the interiors (phase 2) call <see cref="RegisterPlace"/>. The later phases hang their state here (contest, meets,
/// walk, soak: the plan's Networking section), each in a partial file of its own.
/// </para>
/// </summary>
public partial class FurconService : Node
{
    public const string NodeName = "Furcon";

    /// <summary>How often the authority reads the clock, s (an item begins on the sky's minute; a second is plenty).</summary>
    private const double TickEvery = 1.0;

    public static FurconService? Instance { get; private set; }

    private FestivalService _festivals = null!;
    private AdventureService _adventure = null!;
    private bool _server, _networked;
    private double _nextTick;
    private readonly Dictionary<string, FurconSpot> _registered = new(StringComparer.Ordinal);

    private bool Authority => _server || !_networked;

    /// <summary>The sky hour the programme reads (the festival service's clock unless a check sets its own).</summary>
    public Func<double>? Hour { get; set; }

    /// <summary>The programme now (the authority's own, or what it last told this client).</summary>
    public FurconState State { get; private set; } = FurconState.Off;

    /// <summary>Raised on the main thread when <see cref="State"/> changes (an item begins or ends, the day turns, Halloween starts or stops).</summary>
    public event Action? Changed;

    /// <summary>States received or worked out since start (checks: the programme ticks).</summary>
    public int Changes { get; private set; }

    /// <summary>Authority: programme messages sent to peers since start (checks).</summary>
    public int Sent { get; private set; }

    public static FurconService Create(FestivalService festivals, AdventureService adventure, bool server, bool networked)
    {
        var s = new FurconService { Name = NodeName, _festivals = festivals, _adventure = adventure, _server = server, _networked = networked };
        festivals.AddChild(s);
        return s;
    }

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (_adventure != null) _adventure.Loaded -= OnLoaded;
        if (Instance == this) Instance = null;
    }

    public override void _Ready()
    {
        if (Authority) _adventure.Loaded += OnLoaded;
    }

    // ---- where -------------------------------------------------------------------------------------

    /// <summary>The running convention, or null.</summary>
    public RunningFestival? Running => _festivals.RunningOf(FurconBrand.Id);

    /// <summary>Where the convention is held now (null: not running, or not held in this region).</summary>
    public ResolvedSite? Site => Running?.Site;

    /// <summary>
    /// Where a programme place is: what was registered for it, else its default round the site (<see cref="FurconPlaces.Defaults"/>); null for
    /// an unknown id, or when the convention is held nowhere and nothing was registered.
    /// </summary>
    public FurconSpot? PlaceOf(string place)
    {
        if (_registered.TryGetValue(place, out var spot)) return spot;
        if (Site is not { } site) return null;
        return FurconPlaces.Defaults(site.Pos).TryGetValue(place, out var d) ? d : null;
    }

    /// <summary>
    /// A place's real spot, from what builds it: phase 2's interiors register the rooms (the room's middle and the interior's key), phase 3 the
    /// terrace's pool and campfire. On every peer that builds it (a pure function of the tiles, so they agree). Replaces the default.
    /// </summary>
    public void RegisterPlace(string place, GlobalPos at, string? interior = null, float radius = 0)
    {
        if (Array.IndexOf(FurconPlace.All, place) < 0)
        {
            GD.PushWarning($"[furcon] no place '{place}'");
            return;
        }
        _registered[place] = new FurconSpot(at, interior, radius);
    }

    /// <summary>Forgets a registered place (its interior or terrace was unloaded): the default stands again.</summary>
    public void UnregisterPlace(string place) => _registered.Remove(place);

    // ---- the clock (authority) ----------------------------------------------------------------------

    public override void _Process(double delta)
    {
        if (!Authority) return;
        double now = GameClock.Now;
        InsideTick(now);
        BotTick(now);
        if (now < _nextTick) return;
        _nextTick = now + TickEvery;
        Tick();
    }

    /// <summary>Authority: works the programme out now and tells everyone when it changed. Checks call it to step at once.</summary>
    public void Tick()
    {
        if (!Authority) return;
        var next = Overlaid(Compute(Running, (Hour ?? _festivals.Hour)(), OccasionManager.Instance?.IsActive(OccasionIds.Halloween) == true));
        if (next.SameAs(State)) return;
        Apply(next);
        if (State.Headline is { } h) GD.Print($"[furcon] day {State.Day}: now {h.Title} ({h.Hours}, {h.Where}){(State.Next is { } n ? $", next {n.Title} at {ProgrammeItem.Clock(n.From)}" : "")}{(State.Halloween ? " [halloween]" : "")}");
        else GD.Print($"[furcon] day {State.Day}: nothing on{(State.Next is { } n2 ? $", next {n2.Title} at {ProgrammeItem.Clock(n2.From)}" : "")}");
        if (_networked)
            foreach (long peer in _adventure.Peers)
                SendTo(peer);
    }

    /// <summary>The programme's state for a running convention at a sky hour (pure but for the indices).</summary>
    public static FurconState Compute(RunningFestival? run, double hour, bool halloween)
    {
        if (run == null || run.Day < 1) return FurconState.Off;
        var now = FurconProgramme.Now(run.Day, hour, halloween).Select(i => Array.IndexOf(FurconProgramme.Items, i)).ToArray();
        var next = FurconProgramme.Next(run.Day, hour, halloween);
        return new FurconState(run.Day, halloween, now, next == null ? -1 : Array.IndexOf(FurconProgramme.Items, next));
    }

    private void OnLoaded(long peer)
    {
        _denLoaded.Add(peer);
        _denSeen.Remove(peer);
        if (_networked) { SendTo(peer); SendContestTo(peer); SendShowTo(peer); SendSongTo(peer); SendRequestsTo(peer); SendPhonesTo(peer); SendDenTo(peer); SendMeetsTo(peer); }
    }

    private void SendTo(long peer)
    {
        if (!_networked || peer <= 0 || Multiplayer.MultiplayerPeer == null || !Multiplayer.GetPeers().Contains((int)peer)) return;
        RpcId(peer, MethodName.TellProgramme, State.Day, State.Halloween, State.NowIndex, State.NextIndex);
        Sent++;
    }

    private void Apply(FurconState s)
    {
        State = s;
        Changes++;
        Changed?.Invoke();
    }

    // ---- wire (protocol 119) -------------------------------------------------------------------------

    /// <summary>Server → client: the programme moved (an item began or ended), or this peer just loaded.</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TellProgramme(int day, bool halloween, int[] now, int next)
    {
        if (now.Length > 32) return;   // the table never runs that many at once: a malformed message
        var s = new FurconState(day, halloween, now, next);
        if (s.SameAs(State)) return;
        Apply(s);
    }
}
