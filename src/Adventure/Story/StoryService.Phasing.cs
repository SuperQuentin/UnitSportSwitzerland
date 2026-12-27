using Godot;
using UnitSport.Core;

namespace UnitSport.Adventure.Story;

/// <summary>
/// Phasing (#2483, step 2 of #2393; docs/notes/adventure/story-cast.md). The server works out, at the 2 Hz watch, what each
/// player's story shows (<see cref="StoryPhasing.Fill"/>: its attempt's actors, or those waiting at its next point, and the cast
/// between missions) and sends a player its set only when it changed, to that player only (<see cref="TellActors"/>): a
/// stranger never receives another player's story actors, so it never draws them. Nobody collides with them (as the errand
/// givers): there is no body on any peer. The escorted cast member walks after its host on the server
/// (<see cref="StoryPhasing.Follow"/>), and its moves go to the attempt's players (<see cref="TellActorAt"/>); the escort step
/// and a talk's place are checked against these server positions. Offline this client plays the server's part.
/// </summary>
public partial class StoryService
{
    /// <summary>
    /// A talk with a cast member a mission placed (no <c>TalkStep.At</c>): the client cues it within <see cref="TalkCueM"/> of
    /// its copy of the actor, the server takes it within <see cref="TalkM"/> plus the slack (a moving host, the 2 Hz walk); the
    /// escort's walker follows the host by construction, so for it only <see cref="StoryPhasing.SnapM"/>.
    /// </summary>
    public const float TalkM = 8f, TalkCueM = TalkM - 1;

    private sealed class Seen
    {
        public List<PhasedActor> Sent = new();
        public List<PhasedActor> Now = new();
    }

    /// <summary>The escorted cast member of an attempt, walked by the server.</summary>
    private sealed class Walker
    {
        public GlobalPos At;
        public float Heading;
        public float Speed;
        public bool Moved, Used;
    }

    private readonly Dictionary<long, Seen> _seen = new();
    private readonly Dictionary<(long Host, string Key), Walker> _walkers = new();
    private readonly List<(long, string)> _walkersGone = new();
    private readonly HashSet<string> _castUsed = new();
    private readonly List<QuestDef> _nextScratch = new();
    private readonly List<long> _seenGone = new();

    /// <summary>The set a peer was last sent (server; offline the local player's). Checks read it.</summary>
    public IReadOnlyList<PhasedActor> PhasedFor(long peer) => _seen.TryGetValue(peer, out var s) ? s.Sent : Array.Empty<PhasedActor>();

    /// <summary>
    /// Where a cast member of a peer's phase stands on the server (where it was walked, for the escort's cast; else its place),
    /// or null when the peer's phase does not show it. <paramref name="missionOnly"/>: only a mission's actor, not the cast
    /// between missions. What logic reads: the talk's place, the escort.
    /// </summary>
    public GlobalPos? CastAt(long peer, string cast, bool missionOnly = false)
    {
        if (!_seen.TryGetValue(peer, out var s)) return null;
        foreach (var a in s.Sent)
            if (a.Cast == cast && !(missionOnly && a.Home)) return PlaceFor(peer, a);
        return null;
    }

    /// <summary>Where the mission's actor of a talk's cast stands on the server and how near the host must be, or null (none placed).</summary>
    private (GlobalPos At, double Reach)? TalkReach(long peer, string cast)
    {
        if (!_seen.TryGetValue(peer, out var s)) return null;
        foreach (var a in s.Sent)
        {
            if (a.Cast != cast || a.Home) continue;
            if (AttemptOf(peer) is { } at && _walkers.TryGetValue((at.Host, a.Key), out var w)) return (w.At, StoryPhasing.SnapM);
            return PlaceOf(a.At) is { } p ? (p, TalkM + StoryRules.SlackM) : null;
        }
        return null;
    }

    /// <summary>Where an actor of a peer's set stands on the server: its walker's place when it has one, else its target's.</summary>
    private GlobalPos? PlaceFor(long peer, in PhasedActor a) =>
        !a.Home && AttemptOf(peer) is { } at && _walkers.TryGetValue((at.Host, a.Key), out var w) ? w.At : PlaceOf(a.At);

    private GlobalPos? PlaceOf(TargetRef at) =>
        _adventure.Quests.Locate(at) is (var e, var n, _) ? GlobalPos.FromLv95(e, n, 0) : null;

    /// <summary>The escort's other half (<see cref="EscortWith"/>): the cast member walked into the area. A mission with no actor of that cast: taken to follow.</summary>
    private bool CastWithin(long peer, string cast, AreaTarget area)
    {
        if (AttemptOf(peer) is not { } a) return false;
        if (!_seen.TryGetValue(a.Host, out var s)) return true;
        foreach (var x in s.Sent)
            if (x.Follows && x.Cast == cast && _walkers.TryGetValue((a.Host, x.Key), out var w)) return Within(w.At, area, StoryRules.SlackM);
        return true;
    }

    /// <summary>Server watch, after the attempts: the followers walk, then every player's set is worked out and sent on a change.</summary>
    private void WatchPhases()
    {
        foreach (var w in _walkers.Values) w.Used = false;
        foreach (long peer in _peers) Phase(peer);
        // walkers no set shows any more (their mission's step range is over, the attempt closed)
        _walkersGone.Clear();
        foreach (var (k, w) in _walkers) if (!w.Used) _walkersGone.Add(k);
        foreach (var k in _walkersGone) _walkers.Remove(k);
        // players who left
        _seenGone.Clear();
        foreach (long peer in _seen.Keys) if (_adventure.Progress(peer) == null) _seenGone.Add(peer);
        foreach (long peer in _seenGone) _seen.Remove(peer);
    }

    private void Phase(long peer)
    {
        if (peer <= 0) return;   // bots: story actors are not for bots (#837)
        if (!_seen.TryGetValue(peer, out var seen)) _seen[peer] = seen = new Seen();
        var now = seen.Now;
        now.Clear();
        var att = AttemptOf(peer);
        if (_adventure.Active(peer) && _adventure.Progress(peer) is { } p)
        {
            var at = _adventure.PositionOf?.Invoke(peer);
            double hour = at is { } g ? Hour(g) : 12.0;
            if (att != null && _adventure.Progress(att.Host) is { } hp && _adventure.Quests.Resolve(att.Mission) is { } def)
            {
                StoryPhasing.Fill(now, def, att.State, Array.Empty<QuestDef>(), hp.Get(QuestsProgress.Section), hour, _castUsed);
                for (int i = 0; i < now.Count; i++)
                    if (!now[i].Home) Walk(att, def, now[i]);
            }
            else
            {
                var q = p.Get(QuestsProgress.Section);
                _nextScratch.Clear();
                foreach (var chain in _adventure.Quests.Chains)
                    if (chain.Next(q) is { } next) _nextScratch.Add(next);
                StoryPhasing.Fill(now, null, null, _nextScratch, q, hour, _castUsed);
            }
            // a place the map cannot find (a POI this map lacks): the actor is left out, never put at the Earth's centre
            for (int i = now.Count - 1; i >= 0; i--)
                if (PlaceOf(now[i].At) == null) now.RemoveAt(i);
        }
        if (!StoryPhasing.Same(now, seen.Sent))
        {
            (seen.Sent, seen.Now) = (now, seen.Sent);
            Send(peer, seen.Sent);
        }
        // a follower's walk goes to every player of the attempt each pass it moved
        if (att == null) return;
        foreach (var a in seen.Sent)
            if (!a.Home && _walkers.TryGetValue((att.Host, a.Key), out var w) && w.Moved) SendMove(peer, a.Key, w);
    }

    /// <summary>
    /// A mission actor of an attempt, once per pass whoever's set reaches it first: one that follows (the escort's cast) gets a
    /// walker that steps toward the host, and keeps walking with the host for the rest of its step range (the talk after the
    /// escort happens beside the host). An attempt opened again on one of those steps has lost its walker: it gets one from where
    /// the escort led (<see cref="StoryPhasing.WalksFrom"/>). A mission that wants it left at the destination gives it a new actor there.
    /// </summary>
    private void Walk(Attempt a, QuestDef def, in PhasedActor actor)
    {
        var key = (a.Host, actor.Key);
        if (!_walkers.TryGetValue(key, out var w))
        {
            if (StoryPhasing.WalksFrom(def, a.State.Step, actor.Cast) is not { } from || PlaceOf(from) is not { } start) return;
            _walkers[key] = w = new Walker { At = start, Heading = actor.Heading };
        }
        if (w.Used) return;
        w.Used = true;
        w.Moved = false;
        if (_adventure.PositionOf?.Invoke(a.Host) is not { } host)
        {
            w.Moved = w.Speed != 0;
            w.Speed = 0;
            return;
        }
        var (toE, toN, _) = w.At.WithAlt(host.Alt).OffsetTo(host);
        var (e, n, speed) = StoryPhasing.Follow(toE, toN, WatchEvery);
        bool was = w.Speed != 0;
        w.Speed = (float)speed;
        if (e == 0 && n == 0)
        {
            w.Moved = was;   // it stopped: once more, at speed 0
            return;
        }
        w.At = w.At.Moved(e, n).WithAlt(0);
        w.Heading = Mathf.RadToDeg((float)Math.Atan2(e, n));
        w.Moved = true;
    }

    // ---- the wire -------------------------------------------------------------------------------------------

    private readonly List<string> _wKeys = new(), _wCasts = new();
    private readonly List<double> _wPos = new();
    private readonly List<float> _wHeadings = new();
    private readonly List<int> _wFlags = new();

    private void Send(long peer, List<PhasedActor> set)
    {
        _wKeys.Clear(); _wCasts.Clear(); _wPos.Clear(); _wHeadings.Clear(); _wFlags.Clear();
        foreach (var a in set)
        {
            if (PlaceFor(peer, a) is not { } place) continue;
            var (x, y, z) = place.ToWire();
            _wKeys.Add(a.Key); _wCasts.Add(a.Cast); _wPos.Add(x); _wPos.Add(y); _wPos.Add(z);
            _wHeadings.Add(a.Heading);
            _wFlags.Add((int)a.Idle | (a.Follows ? FollowsBit : 0));
        }
        if (Connected(peer)) RpcId(peer, MethodName.TellActors, _wKeys.ToArray(), _wCasts.ToArray(), _wPos.ToArray(), _wHeadings.ToArray(), _wFlags.ToArray());
        else if (!_networked) Received(_wKeys.ToArray(), _wCasts.ToArray(), _wPos.ToArray(), _wHeadings.ToArray(), _wFlags.ToArray());
    }

    private void SendMove(long peer, string key, Walker w)
    {
        var (x, y, z) = w.At.ToWire();
        // the stop (speed 0) goes reliably: a lost one would leave the figure walking a step behind where it stands
        if (Connected(peer) && w.Speed == 0) RpcId(peer, MethodName.TellActorStop, key, x, y, z, w.Heading);
        else if (Connected(peer)) RpcId(peer, MethodName.TellActorAt, key, x, y, z, w.Heading, w.Speed);
        else if (!_networked) Moved(key, GlobalPos.FromWire(x, y, z), w.Heading, w.Speed);
    }

    private const int FollowsBit = 1 << 8;

    /// <summary>The story off: every player's set goes empty.</summary>
    private void ClearPhases()
    {
        foreach (var (peer, s) in _seen)
        {
            if (s.Sent.Count == 0) continue;
            s.Sent.Clear();
            Send(peer, s.Sent);
        }
        _walkers.Clear();
    }

    // ---- the client's copy ---------------------------------------------------------------------------------

    /// <summary>A story actor as this client draws it: who, where (ECEF on the ground's line, altitude 0), heading, idle, a follower's speed.</summary>
    public sealed class ShownActor
    {
        public required string Key { get; init; }
        public required string Cast { get; init; }
        /// <summary>The cast between missions (<c>home/…</c>), not a mission's actor.</summary>
        public bool Home { get; init; }
        public GlobalPos At;
        public float Heading;
        public float Speed;
        public CastIdle Idle;
        public bool Follows;
        /// <summary>Bumped on every move or new place: the drawer eases toward it (a follower) or puts it there.</summary>
        public int Moves;
        /// <summary>Bumped when the idle changes (sitting, still, circling): the drawer builds it again.</summary>
        public int Looks;
    }

    private readonly Dictionary<string, ShownActor> _shown = new(StringComparer.Ordinal);

    /// <summary>The story actors this client's player sees now (phasing: the server sent them to this player only).</summary>
    public IReadOnlyDictionary<string, ShownActor> Shown => _shown;

    /// <summary>The set changed (an actor came or went). Moves do not raise it.</summary>
    public event Action? ActorsChanged;

    /// <summary>The shown actor of a cast member, or null (a talk's or a cutscene's way to the cast; the drawer has the node).</summary>
    public ShownActor? ShownCast(string cast)
    {
        foreach (var a in _shown.Values) if (a.Cast == cast) return a;
        return null;
    }

    /// <summary>The shown actor of a cast member that a mission placed (not its place between missions), or null: a talk's partner.</summary>
    public ShownActor? ShownMissionCast(string cast)
    {
        foreach (var a in _shown.Values) if (a.Cast == cast && !a.Home) return a;
        return null;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TellActors(string[] keys, string[] casts, double[] pos, float[] headings, int[] flags)
    {
        if (_server) return;
        Received(keys, casts, pos, headings, flags);
    }

    private readonly HashSet<string> _keep = new(StringComparer.Ordinal);
    private readonly List<string> _drop = new();

    private void Received(string[] keys, string[] casts, double[] pos, float[] headings, int[] flags)
    {
        _keep.Clear();
        for (int i = 0; i < keys.Length && i < casts.Length && 3 * i + 2 < pos.Length; i++)
        {
            _keep.Add(keys[i]);
            var at = GlobalPos.FromWire(pos[3 * i], pos[3 * i + 1], pos[3 * i + 2]);
            bool fresh = !_shown.TryGetValue(keys[i], out var s) || s.Cast != casts[i];
            if (fresh) _shown[keys[i]] = s = new ShownActor { Key = keys[i], Cast = casts[i], Home = keys[i].StartsWith(StoryPhasing.HomeKey + "/", StringComparison.Ordinal) };
            float heading = i < headings.Length ? headings[i] : 0;
            int f = i < flags.Length ? flags[i] : 0;
            var idle = (CastIdle)(f & 0xFF);
            // the same key at a new place, heading or idle (a home place by the hour, step 6's moves): placed or built again
            if (!fresh && s!.Idle != idle) s.Looks++;
            if (fresh || s!.At.HorizontalDistanceSquaredTo(at) > 0.01 || s.Heading != heading) s!.Moves++;
            s!.At = at;
            s.Heading = heading;
            s.Idle = idle;
            s.Follows = (f & FollowsBit) != 0;
        }
        _drop.Clear();
        foreach (var k in _shown.Keys) if (!_keep.Contains(k)) _drop.Add(k);
        foreach (var k in _drop) _shown.Remove(k);
        GD.Print($"[story] actors: {(_shown.Count == 0 ? "none" : string.Join(", ", _shown.Keys))}");
        ActorsChanged?.Invoke();
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered)]
    private void TellActorAt(string key, double x, double y, double z, float heading, float speed)
    {
        if (_server) return;
        Moved(key, GlobalPos.FromWire(x, y, z), heading, speed);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TellActorStop(string key, double x, double y, double z, float heading)
    {
        if (_server) return;
        Moved(key, GlobalPos.FromWire(x, y, z), heading, 0);
    }

    private void Moved(string key, GlobalPos at, float heading, float speed)
    {
        if (!_shown.TryGetValue(key, out var s)) return;
        s.At = at;
        s.Heading = heading;
        s.Speed = speed;
        s.Moves++;
    }
}
