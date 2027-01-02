using System;
using Godot;
using UnitSport.Core;
using UnitSport.PaintArena;
using UnitSport.Player;

namespace UnitSport.Bots;

/// <summary>
/// The bots of one paint match on the server (#2590, docs/notes/bots/paint-arena.md): a body per bot seat of the roster, run with the same paint
/// movement as a player (<see cref="PaintPlay"/> over an arena of collision only), its <see cref="PaintBrain"/> as the keys and a
/// <see cref="PaintBotSource"/> whose shots and hits go through the same <see cref="PaintMatch.Fire"/>, <see cref="PaintMatch.Claim"/> and
/// <see cref="PaintMatch.Moved"/> a client's do. The owner calls <see cref="Sync"/> before the match's tick, <see cref="Step"/> after it and
/// <see cref="Told"/> before it clears the events.
/// </summary>
public partial class PaintSquad : Node
{
    /// <summary>One bot in its seat.</summary>
    public sealed class Member
    {
        public Bot Bot = null!;
        public PaintPlay? Play;
        public PaintBrain? Brain;
        public PaintBotSource Source = null!;
        public BotProfile Profile = null!;
        /// <summary>For the reports: times it went under, and shots its source fired.</summary>
        public int Dives;
        internal bool WasDiving;
    }

    private const double FeedEvery = 1.0 / 30;
    /// <summary>Stopwatch ticks spent in every squad's keys and thinking (read by the simulation's report).</summary>
    internal static long ControlTicks, ThinkTicks;

    private readonly Member?[] _members = new Member?[PaintWire.MaxPlayers];
    private readonly System.Collections.Generic.HashSet<string> _names = new();
    private BotDirector _director = null!;
    private Node3D _players = null!;
    private GlobalPos _anchor;
    private Func<double> _now = null!;
    private ArenaNode? _arena;
    private Core.WorldOrigin? _origin;
    private Rid _space;
    private System.Threading.Tasks.Task<PaintNav> _nav = null!;
    private PaintBoard? _board;   // null until the waypoints are built
    private double _feedAt, _exceptAt, _waited;
    private int _seed;

    public PaintMatch Match { get; private set; } = null!;
    /// <summary>A skill per team in place of the match's (the simulation).</summary>
    public Func<PaintTeam, BotDifficulty>? SkillOf { get; set; }
    public Member? this[int slot] => _members[slot];

    public static PaintSquad Create(PaintMatch match, BotDirector director, Node3D players, GlobalPos anchor, Func<double> now, int seed) =>
        new() { Name = $"Squad{match.State.Id}", Match = match, _director = director, _players = players, _anchor = anchor, _now = now, _seed = seed, _nav = PaintNav.Begin(match.Layout) };

    /// <summary>Whether <paramref name="peer"/> is one of these bots.</summary>
    public bool Has(long peer)
    {
        foreach (var m in _members)
            if (m != null && m.Bot.Id == peer) return true;
        return false;
    }

    /// <summary>
    /// Bodies for the roster's bot seats and none for the rest; a new bot's seat takes its entrant id and name. True when the roster changed. Call
    /// before the match takes the roster in (<see cref="PaintMatch.Observe"/>).
    /// </summary>
    public bool Sync()
    {
        bool changed = false;
        for (int slot = 0; slot < _members.Length; slot++)
        {
            var seat = Match.State.Slot(slot);
            var m = _members[slot];
            bool wanted = seat is { Bot: true, Present: true };
            if (m != null && (!wanted || seat!.Peer != m.Bot.Id || !GodotObject.IsInstanceValid(m.Bot.Body))) { Drop(slot); m = null; }
            if (!wanted || m != null) continue;
            var profile = BotProfile.For(_seed, slot + _names.Count, SkillOf?.Invoke(seat!.Team) ?? Match.State.Skill, _names);
            var bot = _director.Add(_anchor, 0f, profile, plain: true);
            if (bot == null) continue;
            m = _members[slot] = new Member { Bot = bot, Profile = profile };
            seat!.Peer = bot.Id;
            seat.Name = profile.Name;
            changed = true;
        }
        return changed;
    }

    /// <summary>After the match's tick: a new bot is put into the arena; each body's state goes to the match, as a client's would.</summary>
    public void Step()
    {
        double now = _now();
        bool feed = now - _feedAt >= FeedEvery;
        if (feed) _feedAt = now;
        bool except = now >= _exceptAt;
        if (except) _exceptAt = now + 1.0;
        for (int slot = 0; slot < _members.Length; slot++)
        {
            if (_members[slot] is not { } m || !GodotObject.IsInstanceValid(m.Bot.Body)) continue;
            var body = m.Bot.Body;
            if (Match.VitalsOf(slot) is not { } vitals || body.Origin == null) continue;
            Stand(body);
            if (m.Play == null) Enter(slot, m);
            var play = m.Play!;
            if (play.Vitals.Alive) play.Vitals.Take(vitals.Health, vitals.Protected, vitals.Tank);
            if (body.PaintDiving && !m.WasDiving) m.Dives++;
            m.WasDiving = body.PaintDiving;
            if (except) Except(body);
            if (!feed) continue;
            if (!PaintPose.TryUnpack(body.PaintPoseBits, out var said)) said = default;
            var team = Match.State.Slot(slot)!.Team;
            Match.Moved(slot, _arena!.ToLocal(body.GlobalPosition), said with { Team = team, Slot = slot, Alive = vitals.Alive }, now);
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_board == null)
        {
            if (!_nav.IsCompletedSuccessfully) { _waited += delta; return; }
            _board = new PaintBoard(_nav.Result);
            if (_waited > 0) GD.Print($"[paint] match {Match.State.Id}: the bots stood {_waited:F1} s for their waypoints");
        }
        // what each team-mate knows of the paint, a few nodes a tick: the whole arena about twice a second
        _board.Refresh(Match.Grid, 48);
    }

    /// <summary>The arena under the bots, in their frame and physics space (a server region moves them both, #1456).</summary>
    private void Stand(FootPlayer body)
    {
        var space = body.Region?.Space ?? default;
        if (_arena != null && ReferenceEquals(_origin, body.Origin) && space == _space) return;
        if (_arena == null)
        {
            _arena = ArenaNode.Create(Match.Layout, solid: true);
            AddChild(_arena);
            _arena.UseGrid(Match.Grid);
        }
        _origin = body.Origin;
        _space = space;
        _arena.GlobalTransform = body.Origin!.SinceAnchor(_anchor.Ecef).Apply(Transform3D.Identity);
        if (body.Region != null) FootPlayer.SetSpace(_arena, space);
    }

    private void Enter(int slot, Member m)
    {
        var body = m.Bot.Body;
        var spawn = Match.SpawnOf(slot);
        m.Source = new PaintBotSource(this, slot);
        m.Play = PaintPlay.Attach(body, _arena!, hud: false, m.Source, spawn);
        m.Play.Controls = () => Control(slot);
        m.Bot.Brain = new Mind(this, slot);
        m.Bot.FullRate = true;
        m.Bot.NextThink = BotDirector.Clock + slot * 0.0125;   // the eight of them think on different ticks
    }

    private PaintSelf SelfOf(FootPlayer body) => new(_arena!.ToLocal(body.GlobalPosition), body.PaintDiving, body.PaintClimbing, body.IsOnFloor());

    private PaintIntent Control(int slot)
    {
        var m = _members[slot]!;
        var body = m.Bot.Body;
        if (m.Brain == null)
        {
            var yaw = Match.SpawnOf(slot).Yaw;
            // no waypoints yet: it stands at its spawn, looking in
            if (_board == null) return new PaintIntent(Vector2.Zero, yaw, 0f, false, false, false, false);
            m.Brain = new PaintBrain(Match, _board, slot, PaintSkill.From(m.Profile), (uint)(_seed * 31 + slot), yaw);
        }
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var intent = m.Brain.Control(SelfOf(body), m.Play!.Vitals.Tank, BotDirector.Clock, (float)body.GetPhysicsProcessDeltaTime());
        ControlTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        return intent;
    }

    private sealed class Mind(PaintSquad squad, int slot) : IBotBrain
    {
        public double Think(Bot bot, double now)
        {
            if (squad._members[slot] is not { Play: { } play } m || m.Bot != bot) return 0.5;
            if (m.Brain == null) return 0.1;
            if (play.Source.CanControl && play.Vitals.Alive && squad.Match.VitalsOf(slot) is { } v)
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                m.Brain.Think(squad.SelfOf(bot.Body), v.Health, v.Tank, now, squad._now());
                ThinkTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            }
            return 0.1;
        }

        public string Status => squad._members[slot] is { Brain: { } b } m ? $"paint slot {slot} {b.Mode} dives {m.Dives} stuck {b.StuckSeconds:F0} s" : "paint";
    }

    /// <summary>No body of the match is solid to a bot, as none is to a player (every client ghosts the others).</summary>
    private void Except(FootPlayer body)
    {
        foreach (var seat in Match.State.Members)
        {
            if (!seat.Present || _players.GetNodeOrNull<FootPlayer>(Net.PlayerReplication.NodeName(seat.Peer)) is not { } other || other == body) continue;
            body.AddCollisionExceptionWith(other);
        }
    }

    /// <summary>What the match decided about the bots, as a client would be told it.</summary>
    public void Told(System.Collections.Generic.List<PaintEvent> events)
    {
        for (int i = 0; i < events.Count; i++)
        {
            var e = events[i];
            if ((uint)e.Slot >= (uint)_members.Length || _members[e.Slot] is not { Play: { } play } m || !GodotObject.IsInstanceValid(m.Bot.Body)) continue;
            switch (e.Kind)
            {
                case PaintEventKind.PutBack:
                    m.Bot.Body.PaintEnter(_arena!.ToWorld(e.Pos) + Vector3.Up * 0.05f, Match.SpawnOf(e.Slot).Yaw);
                    break;
                case PaintEventKind.Down:
                    play.NetDown();
                    break;
                case PaintEventKind.Up:
                    var spawn = Match.SpawnOf(e.Slot);
                    play.NetUp(spawn);
                    m.Brain?.Reset(spawn.Yaw);
                    break;
                case PaintEventKind.HitTold:
                    play.NetHit(false);
                    break;
            }
        }
    }

    private void Drop(int slot)
    {
        if (_members[slot] is not { } m) return;
        _members[slot] = null;
        if (m.Play != null && GodotObject.IsInstanceValid(m.Play)) m.Play.QueueFree();
        _director.Remove(m.Bot.Id);
    }

    /// <summary>The match is over: every body freed, and the arena.</summary>
    public void Close()
    {
        for (int i = 0; i < _members.Length; i++) Drop(i);
        QueueFree();
    }

    internal double Now => _now();
}

/// <summary>A bot's <see cref="IPaintSource"/>: what <c>PaintMatchSource</c> is to a player's client, spoken straight to the server's match.</summary>
public sealed class PaintBotSource : IPaintSource
{
    private readonly PaintSquad _squad;
    private readonly int _slot;
    private ushort _seq = 1;
    private uint _rng;

    public PaintBotSource(PaintSquad squad, int slot)
    {
        _squad = squad;
        _slot = slot;
        _rng = 0xB07u + (uint)slot * 977u;
    }

    public int Shots { get; private set; }
    public int Claims { get; private set; }
    public int Refused { get; private set; }

    private PaintMatch Match => _squad.Match;
    public PaintTeam Team => Match.State.Slot(_slot)?.Team ?? PaintTeam.A;
    public PaintVitals Vitals { get; } = new() { Mirrored = true };
    public bool Offline => false;
    public bool Unseen => true;
    public bool CanControl => Match.State.Phase is PaintPhase.Countdown or PaintPhase.Playing;
    public bool CanFire => Match.State.Phase == PaintPhase.Playing && _squad.Now >= Match.State.PlayingAt;
    public int Slot => _slot;
    public PaintTeam TeamOf(long peer) => Match.State.Find(peer)?.Team ?? PaintTeam.None;
    public ArenaSpawn SpawnFor(ArenaLayout layout, int turn) => Match.SpawnOf(_slot);
    public void Paint(PaintPlay play, in PackedSplat splat) { }   // the match flies the same arc and paints it

    public void Fire(PaintPlay play, Vector3 muzzle, Vector3 dir, float charge)
    {
        dir = PaintBallistics.Spread(dir, charge > 0f ? PaintTuning.ChargeSpreadMax : PaintTuning.Spread, ref _rng);
        var msg = FireMsg.Make(_seq++, muzzle, dir, charge, (byte)play.Player.PaintEdge);
        var verdict = Match.Fire(_slot, msg, _squad.Now);
        if (verdict is not (PaintFireVerdict.Ok or PaintFireVerdict.Held)) { Refused++; return; }
        Shots++;
        play.Shots.Launch(PaintArc.Launch(msg, Team, msg.ChargeValue), msg.Seq);
    }

    public bool EnemyHit(Vector3 a, Vector3 b, out int slot, out float t)
    {
        slot = -1;
        t = 1f;
        int exposed = Match.ExposedMask(_squad.Now);
        for (int i = 0; i < PaintWire.MaxPlayers; i++)
        {
            if (i == _slot || Match.State.Slot(i) is not { } m || m.Team == Team || !Match.TryBody(i, out var feet, out var pose, out bool hidden, out bool shielded) || shielded) continue;
            if (hidden || pose.Dive && pose.InPaint && (exposed & 1 << i) == 0) continue;
            if (!PaintBallistics.SegmentHitsCapsule(a, b, feet, pose.Dive ? PaintTuning.MarmotHeight : 1.7f, pose.Dive ? PaintTuning.MarmotRadius : 0.32f, out float at) || at >= t) continue;
            t = at;
            slot = i;
        }
        return slot >= 0;
    }

    public void Claim(ushort seq, int victim, Vector3 point, int ageSteps)
    {
        var verdict = Match.Claim(_slot, new ClaimMsg(seq, (byte)victim, PaintPoint.At(point), (byte)Math.Clamp(ageSteps, 0, 255)), _squad.Now);
        if (verdict is PaintClaimVerdict.Ok or PaintClaimVerdict.Held) Claims++;
    }
}
