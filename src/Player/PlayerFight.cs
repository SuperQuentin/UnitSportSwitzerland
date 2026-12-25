using Godot;
using UnitSport.Combat;
using UnitSport.Core;
using UnitSport.Net;

namespace UnitSport.Player;

/// <summary>
/// A fist fight (#495, <see cref="FightManager"/>): the local fighter's body on the arena line,
/// its moves and reactions, the side-on camera, and the replicated <see cref="FootPlayer.FightPose"/> every
/// peer draws (<c>Avatar/HumanMeshBuilder.Fight.cs</c>).
/// <list type="bullet">
/// <item>Steps along the line through the arena's centre, square to the opponent; walls at
/// <see cref="FightRules.HalfLength"/>, never through the other body.</item>
/// <item>Keyboard and pad: left / right on the screen step (the camera is side-on), up jumps, down
/// crouches; punch, kick and the held guard are their own actions. VR keeps the head's view (no
/// camera swap, no body turn under the headset): the stick's forward is towards the opponent, a
/// real crouch crouches, B guards.</item>
/// <item>The server judges each strike; this side reports it when its active frames begin with
/// the opponent in reach as drawn here, and plays the stun, push and knockdown it is told.</item>
/// </list>
/// </summary>
public sealed class PlayerFight(FootPlayer body) : PlayerDuel(body)
{
    private const float FightWalk = 2.3f, FightBackWalk = 1.8f, FightJump = 5.4f, FightMinGap = 0.8f;

    private readonly FightInput _input = new();
    private FightManager? _hooked;
    private int _round = -1;
    private FightMove _move;
    private double _moveAt;
    private bool _sent;
    private FightKey _queued;
    private double _queuedAt = double.NegativeInfinity;
    private float _stun;
    private FightStance _stunAs;
    private float _push;
    private bool _punchHeld, _kickHeld, _upHeld, _downHeld;
    private int _stepHeld;
    private float _camSide;

    /// <summary>
    /// The local fighter's step, in place of the walk. False when not fighting (and on the way out
    /// of a fight, once: the pose cleared and the view handed back).
    /// </summary>
    internal bool Physics(float dt, bool onFloor)
    {
        if (Body.Npc || !Body.HasCamera || FightManager.Client is not { } fights) return false;
        if (fights.Current is not { } v)
        {
            if (Body.FightPose != 0) Leave();
            return false;
        }
        if (v.Id != Id) Enter(fights, v);
        FindRival(v.Opponent);
        if (Body.Origin is not { } origin) return false;

        var centre = origin.ToWorld(v.Centre);
        var axis = new Basis(Vector3.Up, v.Yaw) * Vector3.Forward;   // A to B
        float mySide = v.IsA ? -1f : 1f;
        double now = GameClock.Now;

        // a new round: both set down on their marks, facing each other
        if (v.Round != _round)
        {
            _round = v.Round;
            var mark = centre + axis * (mySide * FightRules.StartGap * 0.5f);
            float y = Body.Terrain != null && Body.Terrain.TryGetSurface(mark, out float g) ? g + 0.05f : Body.GlobalPosition.Y;
            Body.GlobalPosition = new Vector3(mark.X, Mathf.Max(y, mark.Y - 3f), mark.Z);
            Body.Velocity = Vector3.Zero;
            _move = FightMove.None;
            _stun = 0f;
            _push = 0f;
            _input.Reset();
        }

        // towards the opponent as drawn here; along the arena line when on top of each other
        var toThem = Rival is { } opp ? opp.GlobalPosition - Body.GlobalPosition : axis * -mySide;
        toThem.Y = 0;
        float gap = toThem.Length();
        var forward = gap > 0.1f ? toThem / gap : axis * -mySide;
        if (!XR.XrSession.Active) Body.Rotation = new Vector3(0, Mathf.Atan2(-forward.X, -forward.Z), 0);

        // ---- input --------------------------------------------------------------------
        bool control = v.Phase == FightPhase.Live || (v.Phase == FightPhase.FinishHim && v.Winner == v.Me);
        var stick = PlayerInput.Move;
        // which way "right" is: the screen's, side-on; in VR, the stick's forward is at them
        float toward = XR.XrSession.Active ? -stick.Y
            : stick.X * Mathf.Sign(_camRight.Dot(forward) == 0 ? 1f : _camRight.Dot(forward));
        bool up = XR.XrSession.Active ? PlayerInput.Held(PlayerInput.Jump) : stick.Y < -0.6f || PlayerInput.Held(PlayerInput.Jump);
        bool down = XR.XrSession.Active ? XR.XrPad.RealCrouch || stick.Y > 0.6f
            : stick.Y > 0.6f || (PlayerInput.LastDevice != InputDevice.Gamepad && PlayerInput.Held(PlayerInput.CrouchSlide));
        bool block = XR.XrSession.Active ? XR.XrPad.RightB : PlayerInput.Held(PlayerInput.FightBlock);
        bool punch = PlayerInput.Held(PlayerInput.FightPunch), kick = PlayerInput.Held(PlayerInput.FightKick);
        int step = toward > 0.4f ? 1 : toward < -0.4f ? -1 : 0;

        if (!control) up = down = block = punch = kick = false;
        if (down && !_downHeld) _input.Direction(FightKey.Down, now);
        if (step != 0 && step != _stepHeld) _input.Direction(step > 0 ? FightKey.Forward : FightKey.Back, now);
        if (punch && !_punchHeld) { _queued = FightKey.Punch; _queuedAt = now; }
        if (kick && !_kickHeld) { _queued = FightKey.Kick; _queuedAt = now; }
        bool jumpPressed = up && !_upHeld;
        _punchHeld = punch; _kickHeld = kick; _upHeld = up; _downHeld = down; _stepHeld = step;

        // ---- the move in progress -------------------------------------------------------
        if (_stun > 0f) _stun -= dt;
        var def = FightRules.Def(_move);
        double into = now - _moveAt;
        if (_move != FightMove.None)
        {
            if (!_sent && into >= def.Startup)
            {
                _sent = true;
                // in reach as drawn here: the server checks its own copies again
                if (gap <= def.Reach + FightRules.BodyRadius) fights.SendStrike(_move);
            }
            bool landedEarly = _move == FightMove.JumpKick && onFloor && into > 0.1;
            if (into >= def.Total || landedEarly || _stun > 0f) _move = FightMove.None;
        }
        // a buffered press starts when the hands are free (a jab's recovery may be cut by the next jab or the string's kick)
        bool free = _stun <= 0f && (_move == FightMove.None
            || _move == FightMove.Jab && into >= def.Startup + def.Active);
        if (control && free && now - _queuedAt < 0.2 && !block)
        {
            bool finishing = v.Phase == FightPhase.FinishHim;
            var move = _input.Press(_queued, now, down && onFloor, !onFloor, finishing);
            _queuedAt = double.NegativeInfinity;
            if (move != FightMove.None)
            {
                _move = move;
                _moveAt = now;
                _sent = false;
                def = FightRules.Def(move);
                Body.PlayAt(Body.GlobalPosition + Vector3.Up, Audio.SfxSynth.WhooshBank, def.Damage >= 9 ? -4f : -9f);
            }
        }

        // ---- the body --------------------------------------------------------------------
        bool busy = _move != FightMove.None || _stun > 0f || !control;
        float speed = 0f;
        if (onFloor && !busy && !down)
            speed = step > 0 ? FightWalk : step < 0 ? -FightBackWalk : 0f;
        if (block && onFloor) speed *= 0.35f;
        // the push from a blow, eased out
        _push = Mathf.MoveToward(_push, 0f, dt * 9f);
        var along = forward * (speed - _push);
        var vel = Body.Velocity;
        if (onFloor)
        {
            vel.X = along.X;
            vel.Z = along.Z;
            vel.Y = jumpPressed && !busy && !down ? FightJump : Mathf.Min(vel.Y, 0f);
        }
        else
            vel.Y -= Body.Gravity * dt;
        // never into the other body
        if (gap < FightMinGap && new Vector3(vel.X, 0, vel.Z).Dot(forward) > 0f)
        {
            float into_ = new Vector3(vel.X, 0, vel.Z).Dot(forward);
            vel -= forward * into_;
        }
        Body.Velocity = vel;
        Body.MoveAndSlide();

        // the arena: back onto the line, inside its ends
        var rel = Body.GlobalPosition - centre;
        rel.Y = 0;
        float a = Mathf.Clamp(rel.Dot(axis), -FightRules.HalfLength, FightRules.HalfLength);
        var side = rel - axis * rel.Dot(axis);
        var onLine = centre + axis * a + side * Mathf.Exp(-6f * dt);
        Body.GlobalPosition = new Vector3(onLine.X, Body.GlobalPosition.Y, onLine.Z);

        Body.FightPose = PoseNow(v, onFloor, down, block);
        return true;
    }

    /// <summary>The floating origin moved: the camera's place and its right with it.</summary>
    internal override void OnOriginShifted(OriginShift shift)
    {
        base.OnOriginShifted(shift);
        _camRight = shift.Direction(_camRight);
    }

    /// <summary>The camera's screen-right, for the step input: set by the fight camera each frame.</summary>
    private Vector3 _camRight = Vector3.Right;

    private int PoseNow(FightManager.View v, bool onFloor, bool down, bool block)
    {
        bool lost = v.Winner != 0 && v.Winner != v.Me;
        switch (v.Phase)
        {
            case FightPhase.RoundOver when v.End is FightEnd.Ko or FightEnd.Perfect:
                return (int)(lost ? FightStance.Down : FightStance.Victory);
            case FightPhase.FinishHim when lost:
                return (int)FightStance.Dazed;
            case FightPhase.Done:
                return (int)(v.Winner == 0 ? FightStance.Stand : lost ? FightStance.Down : FightStance.Victory);
        }
        if (_stun > 0f) return (int)_stunAs;
        if (_move != FightMove.None) return FightRules.PoseOf(_move);
        if (!onFloor) return (int)FightStance.Air;
        if (down) return (int)(block ? FightStance.GuardLow : FightStance.Crouch);
        return (int)(block ? FightStance.GuardHigh : FightStance.Stand);
    }

    private void Enter(FightManager fights, FightManager.View v)
    {
        Begin(v.Id);
        _round = -1;
        _camSide = 0f;
        if (_hooked != fights)
        {
            if (_hooked != null) _hooked.StruckEvent -= OnStruck;
            fights.StruckEvent += OnStruck;
            _hooked = fights;
        }
    }

    private void Leave()
    {
        Body.FightPose = 0;
        _move = FightMove.None;
        _stun = 0f;
        End();
    }

    /// <summary>A strike the server judged: the victim's stun, push and knockdown; the attacker's rumble.</summary>
    private void OnStruck(long attacker, FightMove move, StrikeOutcome outcome)
    {
        if (FightManager.Client?.Current is not { } v || outcome is StrikeOutcome.Refused or StrikeOutcome.Whiff) return;
        var def = FightRules.Def(move);
        var at = (Rival is { } o && attacker == v.Me ? o.GlobalPosition : Body.GlobalPosition) + Vector3.Up * 1.3f;
        Body.PlayAt(at, outcome == StrikeOutcome.Blocked ? Audio.SfxSynth.TickBank : Audio.SfxSynth.ImpactBank,
            outcome == StrikeOutcome.Blocked ? -2f : def.Knockdown ? 3f : 0f);
        if (attacker == v.Me)
        {
            PlayerInput.Rumble(outcome == StrikeOutcome.Hit ? 0.5f : 0.2f, outcome == StrikeOutcome.Hit ? 0.3f : 0f, 0.08f);
            return;
        }
        bool blocked = outcome == StrikeOutcome.Blocked;
        _move = FightMove.None;
        _stun = blocked ? def.BlockStun : def.HitStun;
        _stunAs = blocked ? FightStance.BlockStun : def.Knockdown ? FightStance.Down : FightStance.HitStun;
        // the push, as a speed eased out over ~0.15 s
        _push = (blocked ? def.Push * 0.5f : def.Push) * 6f;
        if (move == FightMove.Finisher && !blocked)
            Body.Velocity += new Vector3(0, 7f, 0);
        if (!blocked)
        {
            if (Rival is { } opp) Body.Flinch(Body.GlobalPosition - opp.GlobalPosition, def.Knockdown ? 1.2f : 0.6f);
            Body.CameraShake = def.Knockdown ? 0.03f : 0.015f;
            if (def.Knockdown) Body.PlayAt(Body.GlobalPosition + Vector3.Up, Audio.SfxSynth.OofBank, 0f);
            PlayerInput.Rumble(0.6f, def.Knockdown ? 0.8f : 0.4f, def.Knockdown ? 0.3f : 0.12f);
        }
    }

    /// <summary>
    /// The fight's view, from <c>_Process</c>: side-on, both fighters framed, the local one on the
    /// left as P1 is; in VR the head keeps its own view. True while it owns the camera.
    /// </summary>
    internal bool View(float dt)
    {
        if (!Body.Fighting || FightManager.Client?.Current is not { } v) return false;
        // nothing else sets the shake while the items are off: a blow's dies away here
        Body.CameraShake = Mathf.MoveToward(Body.CameraShake, 0f, dt * 0.12f);
        // side-on, out of the head: the camera sees the body even in first person (#833)
        if (!Body.ShowDuelBody()) return true;

        var other = Rival?.GlobalPosition ?? Body.GlobalPosition - Body.Basis.Z * 2f;
        var mid = (Body.GlobalPosition + other) * 0.5f;
        var across = other - Body.GlobalPosition;
        across.Y = 0;
        float gap = Mathf.Max(across.Length(), 0.5f);
        var perp = new Basis(Vector3.Up, v.Yaw) * Vector3.Right;
        // the side the camera stands on is picked once, so the local fighter starts on the left
        // (screen right points at the opponent), and it never swaps when they jump over each other
        if (_camSide == 0f) _camSide = (v.IsA ? 1f : -1f);
        float distance = Mathf.Clamp(2.6f + gap * 0.75f, 3.6f, 8f);
        var target = mid + Vector3.Up * 1.05f;
        var wanted = target + perp * (_camSide * distance) + Vector3.Up * 0.35f;
        var lens = PlaceCamera(target, wanted, 6f, MathX.Damp(8f, dt), (float)Time.GetTicksMsec() / 1000f);
        _camRight = new Vector3(lens.Basis.X.X, 0, lens.Basis.X.Z).Normalized();
        return true;
    }

    /// <summary>
    /// The fight pose to draw (every peer), or null: the replicated <see cref="FootPlayer.FightPose"/> through
    /// the dance layer. A move plays from when this copy saw it start, over its frame data; a stance
    /// loops; a change flows over 80 ms.
    /// </summary>
    internal Avatar.DanceParams? StepPose(float dt)
    {
        if (!StepDrawn(Body.FightPose, dt, out float el)) return null;
        var move = FightRules.MoveOf((byte)Drawn);
        float phase = move != FightMove.None ? Mathf.Clamp(el / FightRules.Def(move).Total, 0f, 0.999f)
            : (FightStance)Drawn is FightStance.HitStun or FightStance.BlockStun or FightStance.Down
                ? Mathf.Clamp(el / 0.45f, 0f, 0.999f)
                : (el / 1.2f) % 1f;
        float blend = Mathf.Clamp(el / 0.08f, 0f, 1f);
        int prev = Prev > 0 ? Avatar.HumanMeshBuilder.FightMoves + Prev : -1;
        return new Avatar.DanceParams(Audio.Cd.MusicStyle.Pop, Avatar.HumanMeshBuilder.FightMoves + Drawn,
            0f, phase, 0, Weight, prev, blend);
    }

    /// <summary>
    /// The other player on foot the local player is looking at, close enough to challenge (or to
    /// answer): within 3.5 m, inside a narrow cone of the camera's view, nearest the centre.
    /// </summary>
    public FootPlayer? Pointed()
    {
        if (Body.Lens is not { } lens || Body.Ride != RideKind.OnFoot || Body.InDuel || Body.Downed) return null;
        var look = -lens.GlobalTransform.Basis.Z;
        look.Y = 0;
        if (look.LengthSquared() < 1e-4f) return null;
        look = look.Normalized();
        FootPlayer? best = null;
        float bestAngle = 0.4f;
        foreach (var s in PlayerSnapshot.Of(Body.GetTree()))
        {
            var p = s.Player;
            if (p == Body || p.Npc || s.Ride != RideKind.OnFoot || p.Down != 0 || p.InDuel || !p.Visible) continue;
            var d = s.Pos - Body.GlobalPosition;
            d.Y = 0;
            float dist = d.Length();
            if (dist > 3.5f || dist < 0.05f) continue;
            float angle = look.AngleTo(d / dist);
            if (angle < bestAngle)
            {
                bestAngle = angle;
                best = p;
            }
        }
        return best;
    }

    /// <summary>E at another player: challenge, or accept its challenge. Online only.</summary>
    internal bool TryEngage()
    {
        if (FightManager.Client is not { } fights || !NetLink.Online(Body) || Pointed() is not { } p) return false;
        if (FootPlayer.NetId(p.Name) is not { } peer || peer <= 0) return false;
        // a breathalyzer in hand (#1271): E offers them a test, not a fight
        if (Items.ItemController.Instance?.Inventory.HeldId == Items.ItemId.Breathalyzer && Adventure.Alcohol.AlcoholService.Instance is { } alcohol)
        {
            alcohol.AskTest(peer);
            return true;
        }
        // their birthday today, not wished yet (#1423): E wishes them a happy birthday, the fight's challenge after
        if (Occasions.Birthdays.BirthdayService.Instance is { } birthdays && birthdays.CanWish(peer))
        {
            birthdays.Wish(peer);
            return true;
        }
        // they challenged you to an aura battle (#914): E takes that; otherwise E is the fight's
        if (AuraManager.Client?.AcceptFrom(peer) == true) return true;
        // a party member (#1266): holding E asks to hold hands, a tap stays the fight's challenge
        if (Body.BeginTogetherHold(peer, () => fights.Engage(peer))) return true;
        fights.Engage(peer);
        return true;
    }
}
