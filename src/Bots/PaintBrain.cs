using System;
using Godot;
using UnitSport.PaintArena;

namespace UnitSport.Bots;

// Plain C#, no Godot nodes: linked into the unit tests (docs/notes/bots/paint-arena.md).

/// <summary>What the bots of one match share: the arena's graph, whose paint is at each node (read a few nodes a tick), and where each team-mate is and goes.</summary>
public sealed class PaintBoard
{
    public PaintNav Nav { get; }
    public PaintTeam[] Owner { get; }
    /// <summary>By slot: the feet of each bot and the place it is heading for.</summary>
    public readonly Vector3[] Feet = new Vector3[PaintWire.MaxPlayers], Goal = new Vector3[PaintWire.MaxPlayers];
    private int _next;

    public PaintBoard(PaintNav nav)
    {
        Nav = nav;
        Owner = new PaintTeam[nav.Count];
    }

    /// <summary>Reads the next <paramref name="count"/> nodes' paint.</summary>
    public void Refresh(PaintGrid grid, int count)
    {
        for (int i = 0; i < count && Owner.Length > 0; i++)
        {
            Owner[_next] = grid.Near(Nav[_next] + Vector3.Up * 0.08f, Vector3.Up, 0.3f, out _);
            _next = (_next + 1) % Owner.Length;
        }
    }
}

/// <summary>The bot's own body as the brain reads it: the feet (arena-local) and what a player sees of their own state.</summary>
public readonly record struct PaintSelf(Vector3 Feet, bool Diving, bool Climbing, bool OnFloor);

/// <summary>What a paint bot is doing.</summary>
public enum PaintBotMode : byte { Paint, Fight, Retreat }

/// <summary>
/// One paint bot's mind (#2590): <see cref="Think"/> (about 10 times a second) looks, chooses what to do and where to go; <see cref="Control"/>
/// (every physics tick) turns that into the <see cref="PaintIntent"/> a player's keys would give. It learns of enemies only from
/// <see cref="PaintTactics.Sees"/> and never reads a swimmer hidden in paint.
/// </summary>
public sealed class PaintBrain
{
    private struct Seen
    {
        public double First, Last;
        public Vector3 Aim, Feet, Velocity;
        public bool Now;
    }

    private readonly PaintMatch _match;
    private readonly PaintBoard _board;
    private readonly int _slot;
    public PaintSkill Skill { get; }
    private readonly Seen[] _seen = new Seen[PaintWire.MaxPlayers];
    private readonly Vector3[] _mates = new Vector3[PaintWire.MaxPlayers * 2], _threats = new Vector3[PaintWire.MaxPlayers];
    private int _threatCount;
    private uint _rng;

    private readonly int[] _path = new int[96];
    private int _pathLength, _at, _goal = -1, _from = -1, _banFrom = -1, _banTo = -1;
    private double _goalUntil, _spotAt, _aimAt, _strafeAt, _chargeUntil, _chargeNext, _burstAt, _lookBackUntil, _climbSince = -1, _jumpUntil, _stuckAt, _banUntil;
    private bool _burst = true;
    private int _spot = -1, _target = -1, _stuckCount;
    private float _strafe = 1f, _errYaw, _errPitch, _yaw, _pitch, _health = PaintTuning.HealthMax;
    private Vector3 _stuckFrom;
    private bool _wanted;

    public PaintBotMode Mode { get; private set; }
    /// <summary>For the reports: seconds spent wanting to move and not moving, climbs ended on top, enemies first seen.</summary>
    public double StuckSeconds { get; private set; }
    public int Climbs { get; private set; }
    /// <summary>For the reports: seconds on its feet and not going anywhere, wanted or not.</summary>
    public double StillSeconds { get; private set; }
    public int Sightings { get; private set; }

    public PaintBrain(PaintMatch match, PaintBoard board, int slot, PaintSkill skill, uint seed, float yaw)
    {
        _match = match;
        _board = board;
        _slot = slot;
        Skill = skill;
        _rng = seed * 2654435761u + 1u;
        _yaw = yaw;
    }

    private Vector3 _side;
    private double _sideAt;

    private float Roll() => (PaintBallistics.Next(ref _rng) % 10000) / 10000f;

    private PaintTeam Team => _match.State.Slot(_slot)?.Team ?? PaintTeam.A;

    /// <summary>Back at a spawn (or into a new round): what it planned is stale.</summary>
    public void Reset(float yaw)
    {
        _pathLength = _at = 0;
        _goal = _target = _spot = -1;
        _goalUntil = 0;
        _climbSince = -1;
        _chargeUntil = 0;
        _sideAt = 0;
        _yaw = yaw;
        _pitch = 0f;
        _health = PaintTuning.HealthMax;
        Array.Clear(_seen);
        Mode = PaintBotMode.Paint;
    }

    // ---- looking and choosing --------------------------------------------------------------------------------------

    public void Think(in PaintSelf self, float health, float tank, double now, double matchNow)
    {
        var nav = _board.Nav;
        var team = Team;
        _board.Feet[_slot] = self.Feet;
        Look(self, now, matchNow);
        if (health < _health - 5f && _target < 0) _lookBackUntil = now + 0.8;   // hit from somewhere it did not see: it turns round, as a player would
        _health = health;

        bool was = Mode == PaintBotMode.Retreat;
        bool retreat = PaintTactics.Retreat(was, health, tank, Skill);
        var mode = retreat ? PaintBotMode.Retreat : _target >= 0 ? PaintBotMode.Fight : PaintBotMode.Paint;
        if (mode != Mode) { Mode = mode; _goalUntil = 0; }

        if (now >= _goalUntil || (_at >= _pathLength && mode == PaintBotMode.Paint && now >= _goalUntil - 4.5))
        {
            switch (mode)
            {
                case PaintBotMode.Paint:
                {
                    int n = 0;
                    for (int i = 0; i < PaintWire.MaxPlayers; i++)
                    {
                        if (i == _slot || _match.State.Slot(i) is not { Present: true } m || m.Team != team) continue;
                        if (m.Bot) { _mates[n++] = _board.Feet[i]; _mates[n++] = _board.Goal[i]; }
                        else if (_match.TryBody(i, out var f, out _, out _, out _)) _mates[n++] = f;
                    }
                    _goal = PaintTactics.ChooseGround(nav, _board.Owner, team, self.Feet, _mates.AsSpan(0, n), _goal);
                    _goalUntil = now + 6.0;
                    break;
                }
                case PaintBotMode.Fight:
                    var s = _seen[_target];
                    bool far = !s.Now || (s.Feet - self.Feet).LengthSquared() > 100f;
                    _goal = far ? nav.Nearest(s.Feet) : -1;
                    _goalUntil = now + 0.8;
                    break;
                default:
                    _goal = PaintTactics.Refuge(nav, _board.Owner, team, self.Feet, _threats.AsSpan(0, _threatCount));
                    _goalUntil = now + 2.0;
                    break;
            }
            Plan(self, now);
        }
        _board.Goal[_slot] = _goal >= 0 ? nav[_goal] : self.Feet;

        if (now >= _spotAt && (_spot < 0 || _board.Owner[_spot] == team || (nav[_spot] - self.Feet).LengthSquared() > 110f || Roll() < 0.3f))
        {
            _spotAt = now + 0.35;
            var ahead = _at < _pathLength ? PaintTactics.YawTo(self.Feet, nav[_path[_at]]) : _yaw;
            _spot = PaintTactics.PaintSpot(nav, _board.Owner, team, self.Feet, ahead + MathF.Sin((float)now * 2.3f + _slot) * 0.6f, _rng);
        }
        Stuck(self, now);
    }

    private void Look(in PaintSelf self, double now, double matchNow)
    {
        var eye = self.Feet + Vector3.Up * (self.Diving ? 0.45f : PaintTactics.Eye);
        var team = Team;
        int exposed = _match.ExposedMask(matchNow);
        _threatCount = 0;
        int best = -1;
        float bd = float.MaxValue;
        for (int i = 0; i < PaintWire.MaxPlayers; i++)
        {
            ref var s = ref _seen[i];
            s.Now = false;
            if (_match.State.Slot(i) is not { Present: true } m || m.Team == team || !_match.TryBody(i, out var feet, out var pose, out bool hidden, out bool shielded)) { s = default; continue; }
            // a swimmer in its paint that the server backs is not there to anybody else
            hidden |= pose.Dive && pose.InPaint && (exposed & 1 << i) == 0;
            if (!hidden && PaintTactics.Sees(_match.Layout, eye, _yaw, feet, pose.Dive, out var aim))
            {
                if (s.First == 0 || now - s.Last > 2.0) { s.First = now; s.Velocity = default; Sightings++; }
                else if (now > s.Last) s.Velocity = s.Velocity.Lerp((feet - s.Feet) / (float)(now - s.Last), 0.5f);
                if (s.Velocity.LengthSquared() > 100f) s.Velocity = default;   // a respawn, not a run
                s.Last = now;
                s.Feet = feet;
                s.Aim = aim;
                s.Now = !shielded;
            }
            if (s.First == 0 || now - s.Last > 2.5) continue;
            _threats[_threatCount++] = s.Feet;
            float d = (s.Feet - self.Feet).Length() + (s.Now ? 0f : 8f);
            if (d < bd && d <= Skill.FightRange && !shielded) { bd = d; best = i; }
        }
        _target = best;
    }

    private void Plan(in PaintSelf self, double now)
    {
        var nav = _board.Nav;
        _at = _pathLength = 0;
        _climbSince = -1;
        if (_goal < 0) return;
        _from = nav.Nearest(self.Feet);
        if (now >= _banUntil) _banFrom = _banTo = -1;
        _pathLength = nav.Path(_from, _goal, _path, _banFrom, _banTo);
    }

    private void Stuck(in PaintSelf self, double now)
    {
        if (now < _stuckAt) return;
        double span = 1.0;
        _stuckAt = now + span;
        bool moved = (self.Feet - _stuckFrom).LengthSquared() > 0.16f;
        _stuckFrom = self.Feet;
        if (!moved && !self.Diving && _climbSince < 0) StillSeconds += span;
        if (!_wanted || moved || _climbSince >= 0) { _stuckCount = 0; return; }
        StuckSeconds += span;
        _stuckCount++;
        if (_stuckCount == 1) _jumpUntil = now + 0.15;
        else
        {
            if (_at < _pathLength) { _banFrom = _at == 0 ? _from : _path[_at - 1]; _banTo = _path[_at]; _banUntil = now + 8.0; }
            _goalUntil = 0;
            _strafe = -_strafe;
        }
    }

    // ---- the keys ----------------------------------------------------------------------------------------------

    /// <summary>The intent of this physics step, for a body at <paramref name="self"/>.</summary>
    public PaintIntent Control(in PaintSelf self, float tank, double now, float dt)
    {
        var nav = _board.Nav;
        var team = Team;
        var grid = _match.Grid;
        Vector3 wish = Vector3.Zero;
        bool fire = false, dive = false, jump = now < _jumpUntil, charge = false;
        float wantYaw = _yaw, wantPitch = 0f;
        var pivot = self.Feet + Vector3.Up * PaintTactics.Pivot;

        // ---- the way ------------------------------------------------------------------------------------------
        var step = PaintStep.Walk;
        Vector3 next = self.Feet;
        while (_at < _pathLength)
        {
            next = nav[_path[_at]];
            int prev = _at == 0 ? _from : _path[_at - 1];
            step = prev >= 0 ? nav.StepBetween(prev, _path[_at]) : PaintStep.Walk;
            var d = next - self.Feet;
            bool near = d.X * d.X + d.Z * d.Z < 0.25f && MathF.Abs(d.Y) < 0.7f && !self.Climbing;
            // past it already, on a plain walk: on to the one after
            bool past = step == PaintStep.Walk && _at + 1 < _pathLength && nav.StepBetween(_path[_at], _path[_at + 1]) == PaintStep.Walk
                        && (nav[_path[_at + 1]] - self.Feet).LengthSquared() < (nav[_path[_at + 1]] - next).LengthSquared() && MathF.Abs(d.Y) < 0.4f;
            if (!near && !past) break;
            if (step == PaintStep.Climb && near) Climbs++;
            _climbSince = -1;
            _at++;
        }
        bool moving = _at < _pathLength;
        if (moving)
        {
            var d = next - self.Feet;
            var flat = new Vector3(d.X, 0, d.Z);
            wish = flat.LengthSquared() > 0.01f ? flat.Normalized() : Vector3.Zero;
            wantYaw = PaintTactics.YawTo(self.Feet, next);
        }

        // ---- up a wall ----------------------------------------------------------------------------------------
        if (moving && step == PaintStep.Climb && (next.Y - self.Feet.Y > 0.25f || self.Climbing || !self.OnFloor))
        {
            var from = nav[_at == 0 ? _from : _path[_at - 1]];
            if (_climbSince < 0) _climbSince = now;
            if (now - _climbSince > 9.0)
            {
                _banFrom = _at == 0 ? _from : _path[_at - 1]; _banTo = _path[_at]; _banUntil = now + 10.0;
                _goalUntil = 0; _pathLength = 0; _climbSince = -1;
            }
            var dir = new Vector3(next.X - from.X, 0, next.Z - from.Z).Normalized();
            wantYaw = MathF.Atan2(-dir.X, -dir.Z);
            _wanted = false;
            if (self.Climbing || !self.OnFloor) return Out(dir, wantYaw, 0f, false, self.Diving || self.Climbing, false, false, dt);
            var back = new Vector3(from.X - self.Feet.X, 0, from.Z - self.Feet.Z);
            if (back.Length() > 0.3f && !self.Diving) return Out(back.Normalized(), wantYaw, 0f, false, false, false, false, dt);
            // is the wall painted all the way up, and the ground to sink into at its foot?
            if (_match.Layout.Raycast(self.Feet + Vector3.Up * 0.3f, self.Feet + Vector3.Up * 0.3f + dir * 1.3f, out var hit, out var n, out _))
            {
                for (float y = from.Y + 0.25f; y < next.Y; y += 0.5f)
                {
                    var on = new Vector3(hit.X, Math.Min(y, next.Y - 0.15f), hit.Z);
                    if (grid.Near(on + n * 0.05f, n, 0.12f, out _) == team) continue;
                    var at = on + n * 0.01f;
                    bool aimed = MathF.Abs(MathF.IEEERemainder(wantYaw - _yaw, MathF.Tau)) < 0.2f;
                    return Out(Vector3.Zero, PaintTactics.YawTo(self.Feet, at), PaintTactics.PitchTo(pivot, at), aimed, false, false, false, dt);
                }
            }
            if (!self.Diving && PaintDiveRules.OwnFraction(grid, self.Feet, team) < 0.6f)
                return Out(Vector3.Zero, wantYaw, -1.35f, _pitch < -0.9f, false, false, false, dt);
            return Out(dir, wantYaw, 0f, false, true, false, false, dt);
        }

        // ---- what the mode wants of the hands -------------------------------------------------------------------
        bool ownHere = grid.Near(self.Feet + Vector3.Up * 0.08f, Vector3.Up, 0.3f, out _) == team;
        bool swim = Skill.SwimTravel && moving && _pathLength - _at >= 4 && ownHere && OwnAhead(team, 4);
        if (now >= _aimAt)
        {
            _aimAt = now + 0.3 + Roll() * 0.3;
            _errYaw = (Roll() * 2f - 1f) * Skill.AimDeg * MathF.PI / 180f;
            _errPitch = (Roll() * 2f - 1f) * Skill.AimDeg * 0.4f * MathF.PI / 180f;
        }
        if (now >= _burstAt)
        {
            _burst = !_burst || Skill.FireShare >= 1f;
            _burstAt = now + (_burst ? Skill.FireShare : 1f - Skill.FireShare) * 1.4 + 0.05;
        }

        if (Mode == PaintBotMode.Fight && _target >= 0)
        {
            var s = _seen[_target];
            float dist = (s.Feet - self.Feet).Length();
            var aim = s.Aim + s.Velocity * (dist / PaintTuning.ShotSpeed * Math.Min(1f, 0.25f / Math.Max(0.1f, Skill.Reaction)));
            wantYaw = PaintTactics.YawTo(self.Feet, aim) + _errYaw;
            wantPitch = PaintTactics.PitchTo(pivot, aim) + _errPitch;
            bool ready = s.Now && now - s.First >= Skill.Reaction;
            if (now >= _strafeAt)
            {
                _strafeAt = now + 0.5 + Roll() * 0.8;
                _strafe = Roll() < 0.5f ? -1f : 1f;
            }
            if (!moving || dist < 10f && s.Now)
            {
                // side to side, a step back when very close; the floor is asked ten times a second, not every step (it walks every box)
                if (now >= _sideAt)
                {
                    _sideAt = now + 0.1;
                    var to = new Vector3(s.Feet.X - self.Feet.X, 0, s.Feet.Z - self.Feet.Z).Normalized();
                    var side = new Vector3(-to.Z, 0, to.X) * _strafe - to * (dist < 4f ? 0.7f : 0f);
                    side = side.Normalized();
                    if (!PaintNav.CanWalk(_match.Layout, self.Feet, self.Feet + side * 0.6f))
                    {
                        _strafe = -_strafe;
                        side = PaintNav.CanWalk(_match.Layout, self.Feet, self.Feet - side * 0.6f) ? -side : Vector3.Zero;
                    }
                    _side = side;
                }
                wish = _side;
            }
            bool onTarget = MathF.Abs(MathF.IEEERemainder(wantYaw - _yaw, MathF.Tau)) < 0.25f;
            if (ready && dist > 8f && dist < 22f && now >= _chargeNext && Skill.ChargeChance > 0f && tank > 30f)
            {
                _chargeNext = now + 3.0;
                if (Roll() < Skill.ChargeChance) _chargeUntil = now + PaintTuning.ChargeSeconds + 0.05;
            }
            if (now < _chargeUntil) charge = true;
            else fire = ready && onTarget && _burst && dist < 17f;
        }
        else if (Mode == PaintBotMode.Retreat)
        {
            bool safeHere = ownHere && PaintDiveRules.OwnFraction(grid, self.Feet, team) >= PaintTuning.DiveEnterFraction;
            if (self.Diving && !moving) dive = true;
            else if (moving) dive = safeHere && OwnAhead(team, 2) || self.Diving && ownHere;
            else if (safeHere) dive = true;
            else if (_goal < 0 || !moving)
            {
                // no paint of its own to reach: it throws some at its feet and sinks into it
                wantPitch = -1.25f;
                fire = _pitch < -0.8f && tank >= PaintTuning.TankPerShot;
            }
        }
        else
        {
            if (_spot >= 0 && _board.Owner[_spot] != team && !(swim && _pathLength - _at > 9))
            {
                var at = nav[_spot];
                wantYaw = PaintTactics.YawTo(self.Feet, at) + _errYaw;
                wantPitch = PaintTactics.PitchTo(pivot, at) + _errPitch * 0.5f;
                fire = _burst && MathF.Abs(MathF.IEEERemainder(wantYaw - _yaw, MathF.Tau)) < 0.35f;
            }
            else if (swim) dive = true;
        }
        if (now < _lookBackUntil && Mode != PaintBotMode.Fight) { wantYaw = _yaw + 3f; fire = false; }
        _wanted = wish.LengthSquared() > 0.25f;
        return Out(wish, wantYaw, wantPitch, fire, dive, jump, charge, dt);
    }

    private bool OwnAhead(PaintTeam team, int nodes)
    {
        for (int i = _at; i < _pathLength && i < _at + nodes; i++)
            if (_board.Owner[_path[i]] != team) return false;
        return true;
    }

    /// <summary>The view turns at the bot's own speed; the stick is the world wish seen from it.</summary>
    private PaintIntent Out(Vector3 wish, float yaw, float pitch, bool fire, bool dive, bool jump, bool charge, float dt)
    {
        float step = Skill.TurnDegPerSecond * MathF.PI / 180f * dt;
        _yaw = PaintTactics.Turn(_yaw, yaw, step);
        _pitch = PaintTactics.Turn(_pitch, Math.Clamp(pitch, -1.4f, 1.2f), step);
        return new PaintIntent(PaintTactics.Stick(wish, _yaw), _yaw, _pitch, jump, dive, fire, charge);
    }
}
