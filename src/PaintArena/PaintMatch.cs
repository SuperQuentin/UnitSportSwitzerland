using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.PaintArena;

// Plain C#, no Godot nodes: linked into the unit tests (docs/plans/paint-arena-phase2.md sections 3 and 6).

public enum PaintFireVerdict { Ok, NotPlaying, NoSuchPlayer, Dead, Duplicate, Rate, Charge, Diving, Muzzle, Tank,
    /// <summary>Not a refusal: the replicated pose has not reached the shot's dive edge yet, the shot waits for it (<see cref="PaintRules.ShotHoldMax"/>).</summary>
    Held }

public enum PaintClaimVerdict { Ok, NotPlaying, NoSuchPlayer, Dead, BadVictim, UnknownShot, UsedShot, TooLate, Path, VictimFar, Hidden, Protected,
    /// <summary>Not a refusal: the shot this claim is about is still held for the pose, the claim waits with it.</summary>
    Held }

/// <summary>What the manager must tell its peers, in the order it happened.</summary>
public enum PaintEventKind : byte
{
    /// <summary>An accepted shot, for everyone but its shooter: <c>Slot</c> shooter, <c>Shot</c> as clamped.</summary>
    Shot,
    /// <summary>A hit, to the shooter (<c>Slot</c>) and the victim (<c>Other</c>): <c>Value</c> damage, <c>Seq</c> the shot.</summary>
    HitTold,
    /// <summary><c>Slot</c> was splatted by <c>Other</c> at <c>Time</c>.</summary>
    Down,
    /// <summary><c>Slot</c> is back at spawn <c>Value</c>, at <c>Pos</c>, protected.</summary>
    Up,
    /// <summary><c>Slot</c> is put back at <c>Pos</c> (it broke a movement rule three times, or left the arena).</summary>
    PutBack,
    /// <summary>Something the server decided about <c>Slot</c> that is no event for anyone but the log: <c>Value</c> is a <see cref="PaintNote"/>.</summary>
    Note,
    /// <summary>A shot or claim that was held for the pose ended in a refusal: <c>Slot</c> the player, <c>Value</c> a <see cref="PaintFireVerdict"/> (<c>Seq</c> set) or, with <c>Other</c> = 1, a <see cref="PaintClaimVerdict"/>.</summary>
    Refused,
}

/// <summary>What a <see cref="PaintEventKind.Note"/> says: a decision on a message that was not a refusal, or a refusal of a pose.</summary>
public enum PaintNote { ChargeClamped, DiveNoPaint, MoveTooFast, MoveTooHigh, MoveThroughWall, MoveOutOfBounds, PutBackStrikes }

public struct PaintEvent
{
    public PaintEventKind Kind;
    public int Slot, Other, Value;
    public ushort Seq;
    public double Time;
    public Vector3 Pos;
    public ShotMsg Shot;
}

/// <summary>
/// One match on the server, pure: the roster and phases (<see cref="State"/>), the grid, every player's vitals, history and fire budget, the
/// shots in the air and the numbered log of splats that is the paint. The manager calls <see cref="Fire"/>, <see cref="Claim"/> and
/// <see cref="Moved"/> as messages arrive and <see cref="Tick"/> with the game's time, and sends what <see cref="Events"/> and <see cref="Log"/>
/// gained. Time is passed in (<c>ClockSync.SimNow</c> seconds), never read; a player is its slot (<see cref="PaintMember.Slot"/>).
/// </summary>
public sealed class PaintMatch
{
    private const int RingSize = 16;

    private struct Shot
    {
        public ushort Seq;
        public bool Valid, Used;
        public double At;
        public Vector3 Muzzle, Dir;
        public float Charge;
    }

    private sealed class Player
    {
        /// <summary>Whose seat this is: a bot taking a leaver's place, or a late joiner a bot's, starts anew.</summary>
        public long Peer;
        public readonly PaintVitals Vitals = new();
        public readonly PaintHistory History = new();
        public PaintRules.FireBucket Bucket;
        public double LastShotAt = -99, NoCheckUntil, PaintAt = -99, LastLieAt = -99;
        public float EnemyFor;
        public PaintPose Pose;
        public bool Hidden, Gone;
        public double LyingSince = double.MaxValue;   // since when the pose says hidden in paint and the server's grid says no
        public readonly Shot[] Ring = new Shot[RingSize];
        public int RingNext, Spawn, SpawnTurn, StrikeNext;
        public readonly double[] Strikes = new double[PaintRules.StrikesAllowed];
        public int Painted, Hits, Downs;
        // the dive edges the replicated pose showed: whether each was diving, when its successor first showed (#2408, PaintRules.ShotEdge)
        public Player() => Array.Fill(EdgeSeen, -99.0);
        public int LastEdge;
        public readonly bool[] EdgeDive = new bool[16];
        public readonly double[] EdgeSeen = new double[16];
        public readonly Held[] Waiting = new Held[HeldMax];
        public int WaitingCount;
    }

    private const int HeldMax = 4;

    /// <summary>A shot (or the claim for one) waiting for the pose to reach its dive edge, in the order it came.</summary>
    private struct Held
    {
        public bool Claim;
        public FireMsg Fire;
        public ClaimMsg Hit;
        public double At;
    }

    private struct Flight
    {
        public int Slot;
        public PaintArc Arc;
    }

    private readonly Player?[] _p = new Player?[PaintWire.MaxPlayers];
    private readonly List<Flight> _flights = new(64);
    private readonly List<PackedSplat> _drips = new(16);

    public PaintMatchState State { get; }
    public ArenaLayout Layout { get; }
    public PaintGrid Grid { get; }
    /// <summary>The paint: every splat in the order applied; a splat's number is its index. Cleared when a match starts.</summary>
    public List<PackedSplat> Log { get; } = new(4096);
    /// <summary>What happened since the manager last cleared it.</summary>
    public List<PaintEvent> Events { get; } = new();

    public PaintMatch(PaintMatchState state, ArenaLayout layout)
    {
        State = state;
        Layout = layout;
        Grid = new PaintGrid(layout);
    }

    // ---- the roster ----------------------------------------------------------------------------------------------

    public PaintJoin Join(long peer, string name, int party, double now)
    {
        var r = State.Join(peer, name, party, now);
        if (r != PaintJoin.Joined) return r;
        var m = State.Find(peer)!;
        _p[m.Slot] = new Player { Peer = peer };
        Place(m.Slot, now);
        return r;
    }

    public bool Leave(long peer, double now)
    {
        var m = State.Find(peer);
        var before = State.Phase;
        if (m == null || !State.Leave(peer, now)) return false;
        if (State.Slot(m.Slot) == null) _p[m.Slot] = null;
        else if (_p[m.Slot] is { } p) p.Gone = true;
        Sync(before, now);
        return true;
    }

    public bool Start(long peer, double now)
    {
        var before = State.Phase;
        if (!State.Start(peer, now)) return false;
        Sync(before, now);
        return true;
    }

    /// <summary>The spawn a player was last placed at (its team's spawns in turn): where an Enter or an Up puts it.</summary>
    public ArenaSpawn SpawnOf(int slot) => Spawn(State.Slot(slot)?.Team ?? PaintTeam.A, _p[slot]?.Spawn ?? 0);

    private ArenaSpawn Spawn(PaintTeam team, int index)
    {
        var list = team == PaintTeam.B ? Layout.SpawnsB : Layout.SpawnsA;
        return list.Count == 0 ? new ArenaSpawn(Vector3.Zero, 0f) : list[index % list.Count];
    }

    /// <summary>The next spawn for a player: its rank in its team, then one further each time.</summary>
    private Vector3 NextSpawn(int slot)
    {
        var p = _p[slot]!;
        var team = State.Slot(slot)?.Team ?? PaintTeam.A;
        int rank = 0;
        foreach (var m in State.Members)
            if (m.Team == team && m.Slot < slot) rank++;
        p.Spawn = rank + p.SpawnTurn++;
        return Spawn(team, p.Spawn).Position;
    }

    /// <summary>Puts a player at its next spawn with a clean history, and the movement checks paused for a second.</summary>
    private void Place(int slot, double now)
    {
        var p = _p[slot]!;
        PutBack(slot, p, NextSpawn(slot), now, false);
        p.Pose = default;
        p.EnemyFor = 0f;
    }

    // ---- phases --------------------------------------------------------------------------------------------------

    private void Sync(PaintPhase before, double now)
    {
        var after = _seen = State.Phase;
        if (after == before) return;
        if (after == PaintPhase.Countdown)
        {
            Grid.Clear();
            Log.Clear();
            _flights.Clear();
            for (int i = 0; i < _p.Length; i++)
            {
                _p[i] = State.Slot(i) is { Present: true } m ? new Player { Peer = m.Peer } : null;
                if (_p[i] != null) Place(i, now);
            }
        }
        else if (after == PaintPhase.Playing)
        {
            foreach (var p in _p) p?.Vitals.Reset();
        }
        else if (after == PaintPhase.Reveal)
        {
            _flights.Clear();
            State.Conclude(Grid.Count(PaintTeam.A), Grid.Count(PaintTeam.B));
        }
        else if (after == PaintPhase.Lobby)
        {
            for (int i = 0; i < _p.Length; i++)
                if (State.Slot(i) == null) _p[i] = null;
        }
    }

    private bool Playing => State.Phase == PaintPhase.Playing;

    private PaintPhase _seen = PaintPhase.Lobby;

    /// <summary>
    /// Takes in what happened to the shared <see cref="State"/> since the last call (the lobbies run its commands and its clock, not this match): a phase
    /// that changed runs its <c>Sync</c>, a player who joined while it ran gets a body and a spawn, one who left is gone.
    /// </summary>
    public void Observe(double now)
    {
        Sync(_seen, now);
        for (int i = 0; i < _p.Length; i++)
        {
            var m = State.Slot(i);
            if (m == null) _p[i] = null;
            else if (!m.Present) { if (_p[i] is { } gone) gone.Gone = true; }
            else if ((_p[i] == null || _p[i]!.Peer != m.Peer) && State.Phase != PaintPhase.Lobby) { _p[i] = new Player { Peer = m.Peer }; Place(i, now); }
        }
    }

    // ---- the messages --------------------------------------------------------------------------------------------

    public PaintFireVerdict Fire(int slot, in FireMsg m, double now) => Fire(slot, m, now, false);

    private PaintFireVerdict Fire(int slot, in FireMsg m, double now, bool replay)
    {
        if (!Playing) return PaintFireVerdict.NotPlaying;
        if ((uint)slot >= (uint)_p.Length || _p[slot] is not { Gone: false } p || State.Slot(slot) is not { } member) return PaintFireVerdict.NoSuchPlayer;
        if (!p.Vitals.Alive) return PaintFireVerdict.Dead;
        for (int i = 0; i < RingSize; i++)
            if (p.Ring[i].Valid && p.Ring[i].Seq == m.Seq) return PaintFireVerdict.Duplicate;
        var call = PaintRules.ShotEdge(m.Edge, p.LastEdge, p.EdgeDive, p.EdgeSeen, now);
        if (call == PaintEdgeCall.Diving) return PaintFireVerdict.Diving;
        if (call == PaintEdgeCall.Hold)
        {
            if (p.WaitingCount >= HeldMax) return PaintFireVerdict.Rate;
            if (!replay) p.Waiting[p.WaitingCount++] = new Held { Fire = m, At = now };
            return PaintFireVerdict.Held;
        }
        if (!p.Bucket.TryTake(now)) return PaintFireVerdict.Rate;
        float charge = 0f;
        if (m.Charge > 0)
        {
            charge = PaintRules.ClampCharge(m.ChargeValue, now - p.LastShotAt);
            if (charge < PaintTuning.ChargeMin) return PaintFireVerdict.Charge;
        }
        if (!PaintRules.MuzzleOk(Layout, p.History, m.Muzzle.ToVector(), now)) return PaintFireVerdict.Muzzle;
        float cost = charge > 0f ? PaintCharge.TankCost(charge) : PaintTuning.TankPerShot;
        if (!p.Vitals.TryPay(cost, PaintRules.TankSlack)) return PaintFireVerdict.Tank;

        // the quantised charge the shooter's own arc is made from, as far as the server let it
        byte sent = charge > 0f ? (byte)Math.Min((int)m.Charge, (int)MathF.Round(charge * 255f)) : (byte)0;
        charge = sent / 255f;
        if (m.Charge > sent) Events.Add(new PaintEvent { Kind = PaintEventKind.Note, Slot = slot, Value = (int)PaintNote.ChargeClamped, Time = now });
        p.LastShotAt = now;
        p.Ring[p.RingNext] = new Shot { Seq = m.Seq, Valid = true, At = now, Muzzle = m.Muzzle.ToVector(), Dir = m.Dir, Charge = charge };
        p.RingNext = (p.RingNext + 1) % RingSize;
        _flights.Add(new Flight { Slot = slot, Arc = PaintArc.Launch(m.Muzzle.ToVector(), m.Dir, member.Team, charge) });
        Events.Add(new PaintEvent { Kind = PaintEventKind.Shot, Slot = slot, Time = now, Shot = new ShotMsg((byte)slot, m.Muzzle, m.DirX, m.DirY, sent) });
        return PaintFireVerdict.Ok;
    }

    public PaintClaimVerdict Claim(int slot, in ClaimMsg c, double now) => Claim(slot, c, now, false);

    private PaintClaimVerdict Claim(int slot, in ClaimMsg c, double now, bool replay)
    {
        if (!Playing) return PaintClaimVerdict.NotPlaying;
        if ((uint)slot >= (uint)_p.Length || _p[slot] is not { Gone: false } p || State.Slot(slot) is not { } member) return PaintClaimVerdict.NoSuchPlayer;
        if (!p.Vitals.Alive) return PaintClaimVerdict.Dead;
        if (c.Victim == slot || c.Victim >= _p.Length || _p[c.Victim] is not { Gone: false } v || State.Slot(c.Victim) is not { } vm
            || vm.Team == member.Team || !v.Vitals.Alive) return PaintClaimVerdict.BadVictim;
        int k = -1;
        for (int i = 0; i < RingSize; i++)
            if (p.Ring[i].Valid && p.Ring[i].Seq == c.Seq) { k = i; break; }
        if (k < 0)
        {
            // the shot this is about may still be waiting for the pose: the claim waits behind it
            bool waiting = false;
            for (int i = 0; i < p.WaitingCount && !waiting; i++) waiting = !p.Waiting[i].Claim && p.Waiting[i].Fire.Seq == c.Seq;
            if (!waiting || replay || p.WaitingCount >= HeldMax) return PaintClaimVerdict.UnknownShot;
            p.Waiting[p.WaitingCount++] = new Held { Claim = true, Hit = c, At = now };
            return PaintClaimVerdict.Held;
        }
        ref var shot = ref p.Ring[k];
        if (shot.Used) return PaintClaimVerdict.UsedShot;
        if (!PaintRules.ClaimInTime(shot.At, now, c.Age)) return PaintClaimVerdict.TooLate;
        var point = c.Point.ToVector();
        if (!PaintRules.PathOk(Layout, shot.Muzzle, shot.Dir, member.Team, shot.Charge, c.Age, point)) return PaintClaimVerdict.Path;
        if (PaintRules.VictimHidden(v.History, now)) return PaintClaimVerdict.Hidden;
        if (!PaintRules.VictimThere(v.History, point, now)) return PaintClaimVerdict.VictimFar;
        if (v.Vitals.Protected > 0f) return PaintClaimVerdict.Protected;

        shot.Used = true;
        float damage = shot.Charge > 0f ? PaintCharge.Damage(shot.Charge) : PaintBallistics.DamageAt((point - shot.Muzzle).Length());
        p.Hits++;
        Events.Add(new PaintEvent { Kind = PaintEventKind.HitTold, Slot = slot, Other = c.Victim, Value = (int)MathF.Round(damage), Seq = c.Seq, Time = now });
        if (v.Vitals.Hit(damage)) Splatted(c.Victim, slot, member.Team, now);
        return PaintClaimVerdict.Ok;
    }

    private void Splatted(int victim, int attacker, PaintTeam team, double now)
    {
        var v = _p[victim]!;
        v.Downs++;
        v.Pose = default;
        v.Hidden = false;
        Events.Add(new PaintEvent { Kind = PaintEventKind.Down, Slot = victim, Other = attacker, Time = now });
        // the burst: the attacker's colour, where the victim stood
        Apply(PackedSplat.At(v.History.Last.Feet + Vector3.Up * 0.02f, PaintKind.Burst, team), attacker);
    }

    /// <summary>A body's state arrived: <paramref name="feet"/> arena-local, the replicated pose. Returns the verdict on the move; a refused pose is not recorded.</summary>
    public PaintMoveVerdict Moved(int slot, Vector3 feet, PaintPose pose, double now)
    {
        if ((uint)slot >= (uint)_p.Length || _p[slot] is not { Gone: false } p || State.Slot(slot) is not { } member) return PaintMoveVerdict.Ok;
        var verdict = Playing && now >= p.NoCheckUntil ? PaintRules.CheckMove(Layout, p.History, feet, now) : PaintMoveVerdict.Ok;
        if (verdict != PaintMoveVerdict.Ok)
            Events.Add(new PaintEvent { Kind = PaintEventKind.Note, Slot = slot, Time = now, Value = (int)(verdict switch
            {
                PaintMoveVerdict.TooFast => PaintNote.MoveTooFast, PaintMoveVerdict.TooHigh => PaintNote.MoveTooHigh,
                PaintMoveVerdict.ThroughWall => PaintNote.MoveThroughWall, _ => PaintNote.MoveOutOfBounds,
            }) });
        if (verdict == PaintMoveVerdict.OutOfBounds)
        {
            PutBack(slot, p, NextSpawn(slot), now);
            return verdict;
        }
        if (verdict != PaintMoveVerdict.Ok)
        {
            p.Strikes[p.StrikeNext] = now;
            p.StrikeNext = (p.StrikeNext + 1) % p.Strikes.Length;
            double oldest = double.MaxValue;
            foreach (double t in p.Strikes) oldest = Math.Min(oldest, t);
            if (now - oldest <= PaintRules.StrikeWindow)
            {
                Array.Fill(p.Strikes, -99.0);
                Events.Add(new PaintEvent { Kind = PaintEventKind.Note, Slot = slot, Time = now, Value = (int)PaintNote.PutBackStrikes });
                PutBack(slot, p, p.History.Count > 0 ? p.History.Last.Feet : NextSpawn(slot), now);
            }
            return verdict;
        }
        bool dive = pose.Dive && pose.Team == member.Team && p.Vitals.Alive;
        if (dive && PaintRules.DivePainted(Grid, feet, member.Team, pose.Climbing, pose.WallDir)) p.PaintAt = now;
        p.Hidden = dive && now - p.PaintAt <= PaintRules.DiveGrace;
        if (pose.Dive && pose.InPaint && !p.Hidden && now - p.LastLieAt > 1.0)
        {
            p.LastLieAt = now;   // it says it is hiding in paint and the server's grid has none there: an exposed marmot, told once a second
            Events.Add(new PaintEvent { Kind = PaintEventKind.Note, Slot = slot, Time = now, Value = (int)PaintNote.DiveNoPaint });
        }
        bool lying = pose.Dive && pose.InPaint && !p.Hidden && p.Vitals.Alive;
        p.LyingSince = !lying ? double.MaxValue : p.LyingSince == double.MaxValue ? now : p.LyingSince;
        p.History.Add(now, feet, dive, p.Hidden);
        p.Pose = pose;
        int edge = pose.Edge & 15;
        if (edge != p.LastEdge) { p.LastEdge = edge; p.EdgeSeen[edge] = now; }
        p.EdgeDive[edge] = pose.Dive;
        return verdict;
    }

    /// <summary>The body is at <paramref name="at"/> now: a clean history, the checks paused for a second.</summary>
    private void PutBack(int slot, Player p, Vector3 at, double now, bool tell = true)
    {
        p.History.Clear();
        p.History.Add(now, at, false, false);
        p.NoCheckUntil = now + PaintRules.MovePause;
        p.Hidden = false;
        if (tell) Events.Add(new PaintEvent { Kind = PaintEventKind.PutBack, Slot = slot, Pos = at, Time = now });
    }

    // ---- the clock -----------------------------------------------------------------------------------------------

    public void Tick(float dt, double now)
    {
        State.Update(now);
        Observe(now);
        if (State.Phase != PaintPhase.Playing) return;

        for (int i = _flights.Count - 1; i >= 0; i--)
        {
            var f = _flights[i];
            _drips.Clear();
            bool hit = f.Arc.Advance(Layout, dt, _drips, out var impact);
            foreach (var d in _drips) Apply(d, f.Slot);
            if (hit) Apply(f.Arc.ImpactSplat(impact), f.Slot);
            if (f.Arc.Ended) { _flights[i] = _flights[^1]; _flights.RemoveAt(_flights.Count - 1); }
            else _flights[i] = f;
        }

        for (int i = 0; i < _p.Length; i++)
        {
            if (_p[i] is { WaitingCount: > 0 } w) Replay(i, w, now);
            if (_p[i] is not { Gone: false } p || State.Slot(i) is not { } member) continue;
            var feet = p.History.Count > 0 ? p.History.Last.Feet : Vector3.Zero;
            bool hidden = p.Hidden && now - p.PaintAt <= PaintRules.DiveGrace;
            p.Hidden = hidden;
            var enemy = member.Team == PaintTeam.A ? PaintTeam.B : PaintTeam.A;
            bool onEnemy = !hidden && Grid.Near(feet, Vector3.Up, 0.3f, out _) == enemy;
            p.EnemyFor = onEnemy ? p.EnemyFor + dt : 0f;
            if (p.Vitals.Tick(dt, p.EnemyFor >= PaintRules.EnemyPaintDelay, hidden, p.Pose.Trigger)) Respawned(i, p, now);
        }
    }

    /// <summary>The shots and claims that waited for the pose: each judged again in its order once the pose reached its edge, refused when it never did in <see cref="PaintRules.ShotHoldMax"/>.</summary>
    private void Replay(int slot, Player p, double now)
    {
        int n = p.WaitingCount, kept = 0;
        bool stop = false;
        for (int i = 0; i < n; i++)
        {
            var h = p.Waiting[i];
            if (stop) { p.Waiting[kept++] = h; continue; }
            if (h.Claim)
            {
                var v = Claim(slot, h.Hit, now, true);
                if (v != PaintClaimVerdict.Ok) Events.Add(new PaintEvent { Kind = PaintEventKind.Refused, Slot = slot, Other = 1, Value = (int)v, Time = now });
                continue;
            }
            var r = Fire(slot, h.Fire, now, true);
            if (r == PaintFireVerdict.Held)
            {
                if (now - h.At <= PaintRules.ShotHoldMax) { p.Waiting[kept++] = h; stop = true; continue; }
                r = PaintFireVerdict.Diving;
            }
            if (r != PaintFireVerdict.Ok) Events.Add(new PaintEvent { Kind = PaintEventKind.Refused, Slot = slot, Value = (int)r, Time = now });
        }
        p.WaitingCount = kept;
    }

    private void Respawned(int slot, Player p, double now)
    {
        var at = NextSpawn(slot);
        PutBack(slot, p, at, now, false);
        Events.Add(new PaintEvent { Kind = PaintEventKind.Up, Slot = slot, Value = p.Spawn, Pos = at, Time = now });
    }

    private void Apply(in PackedSplat s, int owner)
    {
        int gained = Grid.Apply(s.ToSplat());
        Log.Add(s);
        if ((uint)owner < (uint)_p.Length && _p[owner] is { } p) p.Painted += gained;
    }

    // ---- what a peer is told -------------------------------------------------------------------------------------

    /// <summary>A player's own vitals for its <see cref="VitalsMsg"/>.</summary>
    public bool TryVitals(int slot, out VitalsMsg msg)
    {
        msg = default;
        if ((uint)slot >= (uint)_p.Length || _p[slot] is not { } p) return false;
        ushort last = 0;
        double at = double.MinValue;
        foreach (var s in p.Ring)
            if (s.Valid && s.At > at) { at = s.At; last = s.Seq; }
        msg = new VitalsMsg(last, (byte)Math.Clamp((int)MathF.Round(p.Vitals.Health), 0, 100), (byte)Math.Clamp((int)MathF.Round(p.Vitals.Tank), 0, 100),
            (byte)Math.Clamp((int)MathF.Round(p.Vitals.Protected * 10f), 0, 255), p.Vitals.Alive);
        return true;
    }

    /// <summary>
    /// The seats (bit per slot) whose pose says "hidden in paint" while this server's grid has no paint of theirs there, for more than <see cref="PaintRules.ExposedAfter"/> seconds:
    /// the others draw and shoot them as the marmot they are, so a forged hidden bit buys nothing (phase 2 step 13).
    /// </summary>
    public int ExposedMask(double now)
    {
        int mask = 0;
        for (int i = 0; i < _p.Length; i++)
            if (_p[i] is { } p && now - p.LyingSince >= PaintRules.ExposedAfter) mask |= 1 << i;
        return mask;
    }

    public bool IsHidden(int slot) => (uint)slot < (uint)_p.Length && _p[slot] is { } p && p.Hidden;

    /// <summary>
    /// What the server knows of a living body of the match, for a bot's eyes (#2590): where it last was, its pose, whether it is hidden in its paint and
    /// whether it is protected. False for a seat with nobody up.
    /// </summary>
    public bool TryBody(int slot, out Vector3 feet, out PaintPose pose, out bool hidden, out bool shielded)
    {
        feet = default; pose = default; hidden = shielded = false;
        if ((uint)slot >= (uint)_p.Length || _p[slot] is not { Gone: false } p || !p.Vitals.Alive || p.History.Count == 0) return false;
        feet = p.History.Last.Feet;
        pose = p.Pose;
        hidden = p.Hidden;
        shielded = p.Vitals.Protected > 0f;
        return true;
    }

    /// <summary>A seat's vitals as the server holds them (null: nobody there). Read only: the match alone changes them.</summary>
    public PaintVitals? VitalsOf(int slot) => (uint)slot < (uint)_p.Length ? _p[slot]?.Vitals : null;

    /// <summary>The end of the match: the scoring cells and each player's tally.</summary>
    public PaintFinal Final()
    {
        var list = new List<PaintPlayerStat>();
        for (int i = 0; i < _p.Length; i++)
            if (_p[i] is { } p && State.Slot(i) is { } m)
                list.Add(new PaintPlayerStat((byte)i, m.Team, p.Painted, (ushort)Math.Min(p.Hits, ushort.MaxValue), (ushort)Math.Min(p.Downs, ushort.MaxValue)));
        return new PaintFinal(Grid.Count(PaintTeam.A), Grid.Count(PaintTeam.B), list.ToArray());
    }

    /// <summary>The grid snapshot a late joiner or a client that lost count asks for, with the number of the next splat.</summary>
    public byte[] Snapshot() => PaintWire.PackSnapshot((uint)Log.Count, Grid);

    /// <summary>Splats from number <paramref name="first"/> on, for a client that is behind.</summary>
    public ReadOnlySpan<PackedSplat> LogFrom(int first) => first >= Log.Count ? default : System.Runtime.InteropServices.CollectionsMarshal.AsSpan(Log)[Math.Max(0, first)..];
}
