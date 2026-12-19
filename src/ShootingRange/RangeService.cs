using Godot;
using UnitSport.Adventure;
using UnitSport.Combat;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Terrain.Format;

namespace UnitSport.ShootingRange;

/// <summary>A player's best series at each distance (#2407), in the adventure store: the key is the distance in metres; and the best result of each programme (#2499), by <see cref="RangeProgramme.Key"/>.</summary>
public sealed class RangeBests
{
    public Dictionary<string, int> Best { get; set; } = new();
    public Dictionary<string, int> Programmes { get; set; } = new();
}

/// <summary>The programmes' clock (#2499): real time, or <c>--rangeclock n</c> times as fast for the checks, given to the server and its clients alike. The gun's own pace stays real.</summary>
public static class RangeClock
{
    private static readonly double Pace = CmdArgs.Value("--rangeclock") is { } v && double.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, out double n) && n > 0 ? n : 1;
    public static double Now => RealClock.Now * Pace;
}

/// <summary>
/// What a peer was told of a programme being shot (#2499): where it stands, how many shots of the string are gone (never where they went, before its end), the points shown so far per stage,
/// the zeros and the shots on the bust. <see cref="Since"/> is when the phase began on this process's <see cref="RangeClock"/>.
/// </summary>
public sealed record RunState(RangeProgramme Programme, int Stage, int Round, int Fired, double Since, int Zeros, int Figures, int[] Points)
{
    public ProgrammeStage Exercise => Programme.Stages[Stage];
    public TargetFace Face => TargetFace.Of(Exercise.Target);

    /// <summary>The string being shot or coming; the stage's last once all are shot.</summary>
    public ProgrammeString Now => Exercise.Strings[Math.Min(Round, Exercise.Strings.Length - 1)];

    /// <summary>The stage is shot: only its result stands.</summary>
    public bool StageOver => Round >= Exercise.Strings.Length;

    public int Total { get; } = Points.Sum();
    public double Elapsed => RangeClock.Now - Since;

    // over the wire: the numbers in one array, the time gone in milliseconds
    internal static int[] Pack(ProgrammeRun r) =>
        [(int)r.Programme.Id, r.Stage, r.Round, r.Fired, (int)Math.Min(int.MaxValue, (RangeClock.Now - r.Since) * 1000), r.Zeros, r.Figures, .. r.Points];

    internal static RunState? Unpack(int[] v) =>
        v.Length > 7 && v[0] is > 0 and < 256 && RangeProgramme.Of((ProgrammeId)v[0]) is { } p && v.Length == 7 + p.Stages.Length && v[1] >= 0 && v[1] < p.Stages.Length && v[2] >= 0
            ? new RunState(p, v[1], v[2], v[3], RangeClock.Now - v[4] / 1000.0, v[5], v[6], v[7..]) : null;
}

/// <summary>What a peer was told of a lane: who shoots there, with what, and what they have hit. <see cref="Holder"/> 0 is a lane let go of.</summary>
public sealed record LaneState(LaneKey Key, long Holder, RangePhase Phase, ItemId Gun, bool Borrowed, IReadOnlyList<RangeMark> Marks, RunState? Run = null)
{
    public int Total { get; } = Run?.Total ?? RangeSeries.Sum(Marks);
}

/// <summary>
/// The shooting ranges' lanes (#2407, <c>docs/notes/terrain/shooting-ranges.md</c>): <c>World/Ranges</c> on the server, every client and offline, so the
/// RPCs route by path, like <c>World/Sword</c>. The server owns who holds a lane, the series and the scores (<see cref="RangeBook"/>); a client asks for a
/// lane, tells where its shot met which card (it traces its own shots, as in PvP) and is told the result, never the other way round. A lane's whole
/// state goes in one message, on every change and when a peer first comes near, to the peers near the range only. Offline the same methods run here.
/// A programme (#2499) is run here too: its commands, its clock and its points (<see cref="ProgrammeRun"/>), advanced every frame.
/// A bot calls <see cref="ServerTake"/>, <see cref="ServerStart"/>, <see cref="ServerNext"/>, <see cref="ServerShoot"/> and <see cref="ServerLeave"/>: the same checks, no RPC.
/// </summary>
public partial class RangeService : Node
{
    public const string NodeName = "Ranges";

    /// <summary>The best series per distance.</summary>
    public static readonly SectionKey<RangeBests> Bests = new("ranges", Version: 1);

    /// <summary>The client's (or offline) service.</summary>
    public static RangeService? Instance { get; private set; }

    /// <summary>A peer this near either end of a lane hears of it, m, and stops hearing <see cref="FarSlack"/> further out.</summary>
    private const double NearM = 500, FarSlack = 100;
    private const double TickSeconds = 0.25;
    /// <summary>The asks a peer may make: three at once, then this far apart, s.</summary>
    private const float AskInterval = 0.3f;
    private const int MaxLayouts = 64;

    /// <summary>Client: a lane changed (taken, a shot, a new part, let go).</summary>
    public event Action<LaneState>? Changed;
    /// <summary>Client: a lane asked for was not given.</summary>
    public event Action<RangeTake>? Refused;
    /// <summary>Client: a programme asked for did not start (#2499).</summary>
    public event Action<RangeStart>? NotStarted;
    /// <summary>Client: the lane held was taken back.</summary>
    public event Action<RangeRelease>? Released;

    private bool _server;

    // the server's truth (offline too)
    private readonly RangeBook _book = new();
    private readonly Dictionary<string, RangeLayout> _layouts = new();
    private readonly Dictionary<LaneKey, HashSet<long>> _told = new();
    private readonly Dictionary<long, HitGuard> _asks = new();
    private readonly List<(long Who, RangeRelease Why)> _going = new();
    private readonly List<LaneHold> _moved = new();
    private double _tickAt;

    // what this client was told
    private readonly Dictionary<LaneKey, LaneState> _lanes = new();

    /// <summary>The held lanes this client knows of.</summary>
    public IReadOnlyDictionary<LaneKey, LaneState> Lanes => _lanes;

    /// <summary>The server's book (checks, bots).</summary>
    public RangeBook Book => _book;

    public static RangeService Create(Node world, bool server)
    {
        RangeFixture.Use();
        var s = new RangeService { Name = NodeName, _server = server };
        world.AddChild(s);
        return s;
    }

    private bool Online => Multiplayer.MultiplayerPeer is { } peer and not OfflineMultiplayerPeer
        && peer.GetConnectionStatus() == MultiplayerPeer.ConnectionStatus.Connected;

    private bool Authority => _server || !Online;

    public long MyPeer => Online ? Multiplayer.GetUniqueId() : 1;

    public override void _EnterTree()
    {
        if (!_server) Instance = this;
    }

    public override void _Ready()
    {
        if (_server) Multiplayer.PeerDisconnected += OnPeerGone;
    }

    public override void _ExitTree()
    {
        if (_server) Multiplayer.PeerDisconnected -= OnPeerGone;
        if (Instance == this) Instance = null;
    }

    private FootPlayer? BodyOf(long id) =>
        // offline the one body is the one the camera rides (its node is not named after a peer)
        !Online && id == 1 ? GetViewport().GetCamera3D()?.GetParent() as FootPlayer
            : GetNodeOrNull<FootPlayer>("../Players/" + PlayerReplication.NodeName(id));

    private static RangeBody BodyNow(FootPlayer? p) => p == null ? default
        : new RangeBody(true, p.Global.Ecef, p.Ride == RideKind.OnFoot && p.RidingWith == 0, p.Down == 0 && !p.Eliminated);

    // ---- the server --------------------------------------------------------------------------------------------------

    private void OnPeerGone(long peer)
    {
        Release(peer, RangeRelease.Gone);
        _asks.Remove(peer);
        foreach (var told in _told.Values) told.Remove(peer);
    }

    /// <summary>Whether a peer may ask again: every ask can cost a message to everyone near.</summary>
    private bool MayAsk(long peer)
    {
        if (!_asks.TryGetValue(peer, out var guard)) _asks[peer] = guard = new HitGuard();
        return guard.TryShot(peer, 0, AskInterval, 1, 0, RealClock.Now);
    }

    /// <summary>The layout of a row standing near a place; null for a row that is not.</summary>
    private RangeLayout? LayoutNear(string row, EcefPos at)
    {
        ShootingRangeRecord? found = null;
        foreach (var r in RangePlacement.Source(at, NearReach)) if (r.Id == row) { found = r; break; }
        return found == null ? null : LayoutOf(found);
    }

    /// <summary>A row's layout, kept for the rows used lately.</summary>
    public RangeLayout LayoutOf(ShootingRangeRecord row)
    {
        if (_layouts.TryGetValue(row.Id, out var l) && ReferenceEquals(l.Row, row)) return l;
        if (_layouts.Count >= MaxLayouts) _layouts.Clear();
        return _layouts[row.Id] = RangeLayout.Of(row);
    }

    /// <summary>How near a row's lines must pass to be one a body can stand at, m.</summary>
    internal const double NearReach = 40;

    /// <summary>
    /// Server (a bot's hands, offline): <paramref name="who"/> takes a lane, or changes the gun on the one it holds. <paramref name="own"/>: with the gun in
    /// its hand, else the range lends one. A bot's body here lies down (or stands) at the lane and holds the lent gun.
    /// </summary>
    public RangeTake ServerTake(long who, string row, int lane, bool own)
    {
        if (!Authority) return RangeTake.Busy;
        var body = BodyOf(who);
        if (body == null) return RangeTake.Busy;
        var now = BodyNow(body);
        var layout = LayoutNear(row, now.At);
        var verdict = _book.Take(who, layout, lane, own, (ItemId)body.HeldItemId, now, RealClock.Now);
        if (verdict != RangeTake.Ok) return verdict;
        var hold = _book.Of(who)!;
        if (body.Bot && body.IsMultiplayerAuthority())
        {
            body.HeldItemId = (int)hold.Gun;
            if (!body.AtRange) Settle(body, layout!, hold.Lane, body.GlobalPosition.Y + (float)hold.Lane.PadLift + PadTop);
        }
        GD.Print(FormattableString.Invariant($"[ranges] {who} holds lane {lane} of {row} with {(hold.Borrowed ? "the range's" : "its own")} {hold.Gun}"));
        Tell(hold);
        return RangeTake.Ok;
    }

    /// <summary>How far a pad's top stands over its ground and lift, m.</summary>
    public const float PadTop = 0.05f;

    /// <summary>A shooter lying down has the eye this far ahead of the firing point, so the feet are still on the pad, m.</summary>
    private const double ProneAhead = 0.45;

    /// <summary>Puts a body at a lane with its feet at height <paramref name="y"/>, facing the lane's target.</summary>
    internal static void Settle(FootPlayer body, RangeLayout l, RangeLane lane, float y)
    {
        if (lane.Firing is not { } f || body.Origin is not { } origin) return;
        bool prone = RangeBook.Prone(l.Row.DistanceM);
        var at = origin.Frame.FromEcef(l.ToEcef(new RangePoint(f.X, f.Y, f.Z - (prone ? ProneAhead : 0)))) with { Y = y };
        var to = origin.Frame.FromEcef(l.ToEcef(lane.Target)) - at;
        body.TakeRangePose(at, Mathf.Atan2(-to.X, -to.Z), prone);
    }

    /// <summary>Server: the lane <paramref name="who"/> holds is let go of, and a bot's body gets up.</summary>
    public bool ServerLeave(long who) => Authority && Release(who, RangeRelease.Left);

    /// <summary>Server: <paramref name="who"/> begins a programme on the lane it holds (#2499), with the gun in its hand.</summary>
    public RangeStart ServerStart(long who, ProgrammeId programme)
    {
        if (!Authority || BodyOf(who) is not { } body) return RangeStart.NoLane;
        var (now, clock) = AdvanceClock();
        var verdict = _book.Start(who, programme, (ItemId)body.HeldItemId, now, clock);
        if (verdict != RangeStart.Ok) return verdict;
        GD.Print($"[ranges] {who} begins {programme}");
        Tell(_book.Of(who)!);
        return verdict;
    }

    /// <summary>The programmes' clock: commands follow each other, strings end. Nothing to do with no lane held; no allocation with nothing changed. The moment it was moved to, for what comes next:
    /// read again, a string could end in between and nobody would be told.</summary>
    private (double Now, double Clock) AdvanceClock()
    {
        double now = RealClock.Now, clock = RangeClock.Now;
        if (_book.Holds.Count == 0) return (now, clock);
        _moved.Clear();
        _book.Advance(now, clock, _moved);
        foreach (var h in _moved)
        {
            if (h.Phase == RangePhase.Done) Finished(h);
            Tell(h);
        }
        return (now, clock);
    }

    /// <summary>A series or a programme is shot to its end: logged, and kept when it is the shooter's best.</summary>
    private static void Finished(LaneHold hold)
    {
        GD.Print(hold.Run is { } run ? $"[ranges] {hold.Holder} shot {run.Total} of {run.Programme.Most} in {run.Programme.Id} ({run.Zeros} zeros)" : $"[ranges] {hold.Holder} shot {hold.Series.Total} at {hold.Layout.Row.DistanceM} m");
        KeepBest(hold.Holder, hold);
    }

    /// <summary>Server: the shooter's go: from the sighting shots to the series, from a finished series to sighting shots; in a programme to the next string or stage.</summary>
    public bool ServerNext(long who)
    {
        if (!Authority) return false;
        var (now, clock) = AdvanceClock();
        if (!_book.Next(who, now, clock)) return false;
        Tell(_book.Of(who)!);
        return true;
    }

    /// <summary>
    /// Server: <paramref name="who"/>'s shot met <paramref name="target"/>'s card (0: none) at (<paramref name="right"/>, <paramref name="up"/>) m of its middle. Everything is
    /// checked and the ring worked out here (<see cref="RangeBook.Shoot"/>).
    /// </summary>
    public RangeShot ServerShoot(long who, float right, float up, int target)
    {
        if (!Authority || BodyOf(who) is not { } body) return RangeShot.NoLane;
        var gun = (ItemId)body.HeldItemId;
        var (now, clock) = AdvanceClock();   // a string whose time is over ends first, and everybody hears of it: the shot came too late
        var run = _book.Of(who)?.Run;
        var verdict = _book.Shoot(who, gun, Weapons.Get(gun)?.Interval ?? 1f, right, up, target, now, clock);
        if (verdict != RangeShot.Ok)
        {
            if (_book.Of(who) is { } left && !ReferenceEquals(left.Run, run)) Tell(left);   // another gun in the hand ended the programme
            return verdict;   // no log line: a client could fill the disk with them
        }
        var hold = _book.Of(who)!;
        if (hold.Phase == RangePhase.Done) Finished(hold);
        Tell(hold);
        return verdict;
    }

    private static void KeepBest(long who, LaneHold hold)
    {
        if (AdventureService.Instance is not { } store || store.Progress(who) is not { } progress) return;
        var bests = hold.Run != null ? progress.Get(Bests).Programmes : progress.Get(Bests).Best;
        string key = hold.Run?.Programme.Key ?? hold.Layout.Row.DistanceM.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (bests.GetValueOrDefault(key) >= hold.Total) return;
        bests[key] = hold.Total;
        progress.Touch(Bests);
    }

    /// <summary>Server: whether <paramref name="who"/> shoots with a gun the range lent: its shots hurt nobody (<see cref="ItemEvents"/> refuses the hit).</summary>
    public bool ShootsBorrowed(long who) => _book.Of(who) is { Borrowed: true };

    private bool Release(long who, RangeRelease why)
    {
        if (_book.Release(who) is not { } hold) return false;
        GD.Print($"[ranges] {who} lets go of lane {hold.Key.Lane} of {hold.Key.Row} ({why})");
        if (BodyOf(who) is { Bot: true, AtRange: true } bot) bot.LeaveRangePose();
        if (!Online)
        {
            Apply(new LaneState(hold.Key, 0, RangePhase.Sighting, ItemId.None, false, []));
            if (why != RangeRelease.Left) Released?.Invoke(why);
            return true;
        }
        if (_told.Remove(hold.Key, out var told))
            foreach (long peer in told) SendFree(peer, hold.Key);
        if (why != RangeRelease.Left && who > 0 && Multiplayer.GetPeers().Contains((int)who)) RpcId(who, MethodName.TakenBack, (int)why);
        return true;
    }

    public override void _Process(double delta)
    {
        if (!Authority) return;
        AdvanceClock();
        if (RealClock.Now < _tickAt) return;
        _tickAt = RealClock.Now + TickSeconds;
        if (_book.Holds.Count == 0) return;
        _going.Clear();
        foreach (var h in _book.Holds)
            if (RangeBook.Check(h, BodyNow(BodyOf(h.Holder)), RealClock.Now) is var why and not RangeRelease.None) _going.Add((h.Holder, why));
        foreach (var (who, why) in _going) Release(who, why);
        if (Online) foreach (var h in _book.Holds) TellNear(h, changed: false);
    }

    private void Tell(LaneHold h)
    {
        if (Online) TellNear(h, changed: true);
        else Apply(new LaneState(h.Key, h.Holder, h.Phase, h.Gun, h.Borrowed, h.Marks.ToArray(), h.Run == null ? null : RunState.Unpack(RunState.Pack(h.Run))));
    }

    /// <summary>Tells the peers near a lane how it stands: those who know it only when it changed, those who came near at once, those who went away that it is gone.</summary>
    private void TellNear(LaneHold h, bool changed)
    {
        if (!_told.TryGetValue(h.Key, out var told)) _told[h.Key] = told = new HashSet<long>();
        var firing = h.Layout.ToEcef(h.Lane.Firing!.Value);
        var target = h.Layout.ToEcef(h.Lane.Target);
        foreach (int peer in Multiplayer.GetPeers())
        {
            bool knows = told.Contains(peer);
            double reach = knows ? NearM + FarSlack : NearM;
            bool near = peer == h.Holder || BodyOf(peer) is { } b && (b.Global.Ecef.DistanceTo(firing) <= reach || b.Global.Ecef.DistanceTo(target) <= reach);
            if (!near)
            {
                if (knows && told.Remove(peer)) SendFree(peer, h.Key);
                continue;
            }
            if (knows && !changed) continue;
            told.Add(peer);
            var marks = h.Marks;
            var places = new float[marks.Count * 2];
            var rings = new byte[marks.Count];
            for (int i = 0; i < marks.Count; i++)
                (places[i * 2], places[i * 2 + 1], rings[i]) = (marks[i].OnCard ? marks[i].Right : float.NaN, marks[i].Up, marks[i].Rings);
            RpcId(peer, MethodName.Lane, h.Key.Row, h.Key.Lane, h.Holder, (int)h.Phase, (int)h.Gun, h.Borrowed, places, rings, h.Run == null ? [] : RunState.Pack(h.Run));
        }
    }

    private void SendFree(long peer, LaneKey key)
    {
        if (Multiplayer.GetPeers().Contains((int)peer))
            RpcId(peer, MethodName.Lane, key.Row, key.Lane, 0L, 0, 0, false, Array.Empty<float>(), Array.Empty<byte>(), Array.Empty<int>());
    }

    // ---- what a client asks ------------------------------------------------------------------------------------------

    public void SendTake(LaneKey key, bool own)
    {
        if (Online) RpcId(1, MethodName.AskTake, key.Row, key.Lane, own);
        else if (ServerTake(1, key.Row, key.Lane, own) is var v and not RangeTake.Ok) Refused?.Invoke(v);
    }

    public void SendLeave()
    {
        if (Online) RpcId(1, MethodName.AskLeave); else ServerLeave(1);
    }

    public void SendNext()
    {
        if (Online) RpcId(1, MethodName.AskNext); else ServerNext(1);
    }

    public void SendStart(ProgrammeId programme)
    {
        if (Online) RpcId(1, MethodName.AskStart, (int)programme);
        else if (ServerStart(1, programme) is var v and not RangeStart.Ok) NotStarted?.Invoke(v);
    }

    public void SendShot(float right, float up, int target)
    {
        if (Online) RpcId(1, MethodName.ToldShot, right, up, target); else ServerShoot(1, right, up, target);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskTake(string row, int lane, bool own)
    {
        if (!_server || row.Length > 64) return;
        long who = Multiplayer.GetRemoteSenderId();
        var verdict = MayAsk(who) ? ServerTake(who, row, lane, own) : RangeTake.Busy;
        if (verdict != RangeTake.Ok) RpcId(who, MethodName.NotGiven, (int)verdict);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskLeave()
    {
        if (_server) ServerLeave(Multiplayer.GetRemoteSenderId());
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskNext()
    {
        if (_server && MayAsk(Multiplayer.GetRemoteSenderId())) ServerNext(Multiplayer.GetRemoteSenderId());
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ToldShot(float right, float up, int target)
    {
        if (_server) ServerShoot(Multiplayer.GetRemoteSenderId(), right, up, target);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskStart(int programme)
    {
        if (!_server) return;
        long who = Multiplayer.GetRemoteSenderId();
        var verdict = !MayAsk(who) ? RangeStart.Busy : programme is > 0 and < 256 ? ServerStart(who, (ProgrammeId)programme) : RangeStart.NotHere;
        if (verdict != RangeStart.Ok) RpcId(who, MethodName.Unstarted, (int)verdict);
    }

    // ---- what a client is told ---------------------------------------------------------------------------------------

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Lane(string row, int lane, long holder, int phase, int gun, bool borrowed, float[] places, byte[] rings, int[] run)
    {
        if (_server || places.Length != rings.Length * 2) return;
        var marks = new RangeMark[rings.Length];
        for (int i = 0; i < marks.Length; i++)
            marks[i] = float.IsFinite(places[i * 2]) ? new RangeMark(places[i * 2], places[i * 2 + 1], rings[i], true) : new RangeMark(0, 0, rings[i], false);
        Apply(new LaneState(new LaneKey(row, lane), holder, (RangePhase)phase, (ItemId)gun, borrowed, marks, RunState.Unpack(run)));
    }

    private void Apply(LaneState state)
    {
        if (state.Holder == 0) _lanes.Remove(state.Key);
        else _lanes[state.Key] = state;
        Changed?.Invoke(state);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void NotGiven(int why) => Refused?.Invoke((RangeTake)why);

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Unstarted(int why) => NotStarted?.Invoke((RangeStart)why);

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TakenBack(int why) => Released?.Invoke((RangeRelease)why);
}
