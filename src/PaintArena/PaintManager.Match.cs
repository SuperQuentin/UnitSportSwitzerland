using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.PaintArena;

/// <summary>
/// The server's arenas (#2408 phase 2, step 10): one <see cref="PaintMatch"/> per game from its countdown, standing in the sky (<see cref="PaintSite"/>), the
/// entrants sent in at the countdown and back at the end, on leaving, or when the link goes. The server keeps every entrant's return place from the moment it
/// is sent in (and in <c>user://paint_returns.json</c> for a crash), so a disconnect mid-match lays the sleeper there and never in the sky.
/// </summary>
public partial class PaintManager
{
    private const string ReturnsPath = "user://paint_returns.json";

    /// <summary>One match the server runs: the game, its arena's place in the sky.</summary>
    private sealed class Live
    {
        public PaintMatch Match = null!;
        public int Slot;
        public GlobalPos Anchor;
        public FrameAxes Axes = null!;
        public double SplatAcc, VitalsAcc, CheckAcc, PeakMs, OpenedAt;
        public int Cloak = -1;
        public PaintPhase Phase;
        public long CostTicks, Bytes;
        public int Ticks;
        /// <summary>The match's bots (#2590): their bodies and brains. Null on a server with no bot director.</summary>
        public Bots.PaintSquad? Squad;
        public long BotTicks;
    }

    /// <summary>One entrant: its game, where it goes back to, and the last state of its body the match took in.</summary>
    private sealed class Inside
    {
        public int GameId, Slot;
        public GlobalPos Return;
        public float ReturnYaw;
        public string Key = "";
        public double LastState, LastSnap = -99;
        public bool Arrived, SnapSent, SnapDue;
        /// <summary>Splats of the match's log this entrant was sent (the number of the next one).</summary>
        public int Sent;
        public PaintMsgBucket Bucket;
    }

    private readonly Dictionary<int, Live> _live = new();
    private readonly Dictionary<long, Inside> _inside = new();
    private readonly bool[] _sites = new bool[PaintSite.Slots];
    private readonly Dictionary<string, PaintReturn> _returns = new();
    private Sleepers? _sleepers;

    /// <summary>Server: the sleeper book, for the return places (and what a crashed server left behind).</summary>
    public void UseSleepers(Sleepers sleepers, Func<double, double, double?> groundAt)
    {
        _sleepers = sleepers;
        sleepers.Away = _inside.ContainsKey;
        _groundAt = groundAt;
        RestoreReturns();
    }

    private Func<double, double, double?> _groundAt = (_, _) => null;

    /// <summary>Server: where <paramref name="peer"/> goes back to (a disconnect asks this before its sleeper is laid), or null when it is in no arena.</summary>
    public (GlobalPos At, float Yaw)? ReturnPlaceOf(long peer) => _inside.TryGetValue(peer, out var i) ? (i.Return, i.ReturnYaw) : null;

    /// <summary>Server: the match <paramref name="peer"/> is inside (0: none).</summary>
    public int InsideOf(long peer)
    {
        if (_inside.TryGetValue(peer, out var i)) return i.GameId;
        if (peer < 0)
            foreach (var (id, live) in _live)
                if (live.Squad?.Has(peer) == true) return id;
        return 0;
    }

    /// <summary>Server: <paramref name="viewer"/> does not get <paramref name="target"/> (exactly one is in a match, or two different ones). Wins over every rule that shows nearby players.</summary>
    public bool Withheld(long viewer, long target) => InsideOf(viewer) != InsideOf(target);

    /// <summary>Server: both in one match: the 30 Hz relay whatever the distance.</summary>
    public bool Together(long a, long b) => InsideOf(a) is int g && g != 0 && g == InsideOf(b);

    // ---- every frame -----------------------------------------------------------------------------------------------

    private void MatchTick(float dt)
    {
        double now = Now;
        _lag.Pump(now);
        foreach (var live in _live.Values)
        {
            FillSeats(live);   // before the match takes the roster in
            live.Match.Tick(dt, now);
        }
        foreach (var g in _lobbies.Games)
        {
            if (g.Phase is not (PaintPhase.Countdown or PaintPhase.Playing) || _live.ContainsKey(g.Id)) continue;
            Open(g, now);
        }
        // who is in, who is out
        _ids.Clear();
        foreach (int key in _live.Keys) _ids.Add(key);
        foreach (int id in _ids)
        {
            var live = _live[id];
            var g = live.Match.State;
            bool over = !_lobbies.Games.Contains(g) || g.Phase is PaintPhase.Lobby or PaintPhase.Closed;
            if (over)
            {
                ReleaseGame(id);
                ReportCost(id, live);
                live.Squad?.Close();
                _sites[live.Slot] = false;
                _live.Remove(id);
                GD.Print($"[paint] match {id}: arena slot {live.Slot} freed");
                continue;
            }
            live.Match.Observe(now);
            long b0 = System.Diagnostics.Stopwatch.GetTimestamp();
            live.Squad?.Step();
            live.BotTicks += System.Diagnostics.Stopwatch.GetTimestamp() - b0;
            foreach (var m in g.Humans)
            {
                if (!_inside.ContainsKey(m.Peer)) TryEnter(live, id, m);
                else Follow(live, m, now);
            }
            _peers.Clear();
            foreach (var (peer, inside) in _inside) if (inside.GameId == id && g.Find(peer) is not { Present: true }) _peers.Add(peer);
            foreach (long peer in _peers) Release(peer);
            Traffic(live, id, dt, now);
        }
        _told2.Clear();
        if (_refusals.Drain(now, _told2)) GD.Print($"[paint] refused again within {PaintRefusals.Every:F0} s: {_told2}");
    }

    /// <summary>The Reveal's counts: what the match's own grid holds (zero for a game with no match: until the next task shares the paint, the grid stays empty).</summary>
    private (int A, int B) CountsOf(PaintMatchState g) =>
        _live.TryGetValue(g.Id, out var l) ? (l.Match.Grid.Count(PaintTeam.A), l.Match.Grid.Count(PaintTeam.B)) : (0, 0);

    private PaintPlayerStat[]? StatsOf(PaintMatchState g) => _live.TryGetValue(g.Id, out var l) ? l.Match.Final().Players : null;

    private void Open(PaintMatchState g, double now)
    {
        long o0 = System.Diagnostics.Stopwatch.GetTimestamp();
        int slot = PaintSite.FreeSlot(_sites);
        if (slot < 0) { GD.PushWarning($"[paint] game {g.Id}: no arena slot free"); return; }
        var layout = ArenaLayout.ById(g.Layout);
        if (layout == null) return;
        long o1 = System.Diagnostics.Stopwatch.GetTimestamp();
        var anchor = GlobalPos.FromLv95(SpawnPoint.DefaultLv95E, SpawnPoint.DefaultLv95N, PaintSite.AltitudeM).Moved(PaintSite.EastOf(slot), 0);
        var live = new Live { Match = new PaintMatch(g, layout), Slot = slot, Anchor = anchor, Axes = FrameAxes.Enu(anchor.Ecef), OpenedAt = now };
        if (g.Bots && Bots.BotDirector.Instance is { } director && _players != null)
        {
            live.Squad = Bots.PaintSquad.Create(live.Match, director, _players, anchor, () => Now, (int)(Now * 1000) + g.Id);
            AddChild(live.Squad);
            long b = System.Diagnostics.Stopwatch.GetTimestamp();
            FillSeats(live);
            GD.Print($"[paint] match {g.Id}: bots in (squad {(b - o1) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F0} ms, bodies {System.Diagnostics.Stopwatch.GetElapsedTime(b).TotalMilliseconds:F0} ms, waypoints {(PaintNav.Begin(layout).IsCompleted ? "ready" : "still building")})");
        }
        live.Match.Observe(now);
        _sites[slot] = true;
        _live[g.Id] = live;
        long o2 = System.Diagnostics.Stopwatch.GetTimestamp();
        GD.Print($"[paint] match {g.Id}: arena slot {slot} at {anchor} (layout {(o1 - o0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F0} ms, match {(o2 - o1) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F0} ms)");
    }

    private readonly HashSet<string> _botsPrepared = new();

    /// <summary>The bots' waypoints, started once on a worker as soon as a server or a lobby has bots on; never waited for (#2590).</summary>
    private void PrepareBots(string layoutId)
    {
        if (!_botsPrepared.Add(layoutId)) return;
        System.Threading.Tasks.Task.Run(() =>
        {
            if (ArenaLayout.ById(layoutId) is not { } layout) return;
            long t = System.Diagnostics.Stopwatch.GetTimestamp();
            PaintNav.Begin(layout).ContinueWith(n => GD.Print($"[paint] bots' waypoints {(n.IsCompletedSuccessfully ? "built" : "FAILED: " + n.Exception)} in {System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds:F0} ms, off the main thread"));
        });
    }

    /// <summary>Bodies for the roster's bot seats; a seat that took its bot's id and name is told to everyone.</summary>
    private void FillSeats(Live live)
    {
        if (live.Squad?.Sync() == true) Push();
    }

    /// <summary>Sends one member in: the return place kept, then <c>Enter</c>. Waits for a body that has sent its first state; refuses a rider.</summary>
    private void TryEnter(Live live, int id, PaintMember m)
    {
        if (_players?.GetNodeOrNull<FootPlayer>(PlayerReplication.NodeName(m.Peer)) is not { } body || body.NetTime <= 0 || !Connected(m.Peer)) return;
        if (body.Ride != RideKind.OnFoot || body.RidingAlong)
        {
            _lobbies.Leave(m.Peer, Now);
            _chat?.Tell(m.Peer, "Get off your ride: the paint arena is played on foot.", ChatKind.System);
            Push();
            return;
        }
        var at = body.NetGlobal;
        // inside a building the body is under the ground: it goes back to the ground there, outside (as a sleeper's does)
        var (ae, an, _) = at.Lv95;
        if (body.Indoors && _groundAt(ae, an) is { } ground) at = at.WithAlt(ground);
        var inside = new Inside { GameId = id, Slot = m.Slot, Return = at, ReturnYaw = body.GlobalYaw, Key = _sleepers?.KeyOf(m.Peer) ?? "" };
        _inside[m.Peer] = inside;
        if (inside.Key.Length > 0)
        {
            var (x, y, z) = at.ToWire();
            _returns[inside.Key] = new PaintReturn { Key = inside.Key, Name = m.Name, X = x, Y = y, Z = z, Yaw = inside.ReturnYaw, Outfit = body.OutfitBits, Appearance = body.AppearanceBits, Headwear = body.HeadwearId };
            SaveReturns();
        }
        var spawn = live.Match.SpawnOf(m.Slot);
        var (ax, ay, az) = live.Anchor.ToWire();
        var (rx, ry, rz) = at.ToWire();
        var g = live.Match.State;
        RpcId(m.Peer, MethodName.Enter, id, m.Slot, (int)m.Team, g.Layout, ax, ay, az, rx, ry, rz, inside.ReturnYaw,
            spawn.Position.X, spawn.Position.Y, spawn.Position.Z, spawn.Yaw, g.PlayingAt, g.EndsAt);
        GD.Print($"[paint] match {id}: {m.Name} in (slot {m.Slot}, team {m.Team}), back to {at}");
    }

    /// <summary>The body's last state, into the match: the validated history, and the body put back when it leaves the bounds.</summary>
    private void Follow(Live live, PaintMember m, double now)
    {
        if (_players?.GetNodeOrNull<FootPlayer>(PlayerReplication.NodeName(m.Peer)) is not { } body) return;
        var inside = _inside[m.Peer];
        if (body.NetTime <= inside.LastState) return;
        inside.LastState = body.NetTime;
        var (x, y, z) = live.Axes.FromEcef(body.NetGlobal.Ecef);
        // a body not yet in the arena (the client's fade, its first states still on the ground) is not judged; once there, it always is
        bool near = Math.Abs(x) < 200 && Math.Abs(z) < 200 && Math.Abs(y) < 200;
        inside.Arrived |= near;
        if (!inside.Arrived) return;
        // the pose the body says (dive, climb, trigger): its own bits and nothing else; the team, the seat and whether it lives are the server's
        if (!PaintPose.TryUnpack(body.PaintPoseBits, out var said)) said = default;
        bool alive = live.Match.TryVitals(m.Slot, out var vitals) && vitals.Alive;
        var pose = said with { Team = m.Team, Slot = m.Slot, Alive = alive };
        live.Match.Moved(m.Slot, new Vector3((float)x, (float)y, (float)z), pose, now);
    }

    // ---- going back --------------------------------------------------------------------------------------------------

    /// <summary>Server: <paramref name="peer"/> is out of its arena: the return place forgotten, the client told. Idempotent.</summary>
    private void Release(long peer)
    {
        if (!_inside.Remove(peer, out var inside)) return;
        if (inside.Key.Length > 0 && _returns.Remove(inside.Key)) SaveReturns();
        if (Connected(peer)) { RpcId(peer, MethodName.Release); _sleepers?.SendList(peer); }   // the sleepers it was not sent while it played
        GD.Print($"[paint] match {inside.GameId}: peer {peer} released");
    }

    private void SaveReturns()
    {
        try { JsonStore.SaveAsync(WorldChoice.SavePath(ReturnsPath), _returns.Values.ToList()); }
        catch (Exception ex) { GD.PushWarning($"[paint] {ReturnsPath}: {ex.Message}"); }
    }

    /// <summary>At boot: whoever a crashed or killed server left in an arena lies down at their return place, and the file is emptied.</summary>
    private void RestoreReturns()
    {
        string path = ProjectSettings.GlobalizePath(WorldChoice.SavePath(ReturnsPath));
        if (_sleepers == null || !File.Exists(path)) return;
        try
        {
            var list = PaintReturns.Parse(File.ReadAllText(path));
            foreach (var e in list)
                _sleepers.Lay(e.Key, e.Name, GlobalPos.FromWire(e.X, e.Y, e.Z), e.Yaw, e.Outfit, e.Appearance, e.Headwear);
            GD.Print($"[paint] {list.Count} player(s) left in an arena by the last run lie down at their return place");
            File.Delete(path);
        }
        catch (Exception ex) { GD.PushWarning($"[paint] {path}: {ex.Message}"); }
    }

    /// <summary>Server: the sleepers' book and the returns are the only things a restart keeps; the matches are lost.</summary>
    private void CloseMatches()
    {
        _peers.Clear();
        _peers.AddRange(_inside.Keys);
        foreach (long peer in _peers) Release(peer);
        foreach (var live in _live.Values) live.Squad?.Close();
        _live.Clear();
    }

    private void ReleaseGame(int id)
    {
        _peers.Clear();
        foreach (var (peer, inside) in _inside) if (inside.GameId == id) _peers.Add(peer);
        foreach (long peer in _peers) Release(peer);
    }

    private readonly List<int> _ids = new();
    private readonly List<long> _peers = new();
}
