using System.Runtime.InteropServices;
using Godot;
using UnitSport.Audio;
using UnitSport.Combat;
using UnitSport.Core;
using UnitSport.Items;

namespace UnitSport.Player;

/// <summary>
/// The sword in the hand (#1371, <c>docs/notes/combat/sword-combat.md</c>): the local player's <see cref="SwordMachine"/> (the
/// combo, the charge, the plunge, the dodge), the lunge and dodge steps, the soft and hard lock-on, the blow's trace against
/// the dummies and bodies this peer draws, and what the blow does to the body it lands on. Every peer draws a swing from
/// <see cref="Shown"/>, which the owner sets itself and the server's relay sets on the copies (<see cref="Seen"/>).
/// <list type="bullet">
/// <item>Intent, not input: <see cref="Intent"/> is the held buttons (<c>ItemController</c> fills it); the machine and the
/// steps below act on it and on the body's own state, never on a key. A bot's hands (<c>Bots/BotHands</c>) run the same machine
/// on the server.</item>
/// <item>Nothing here builds a mesh: the sword is the hand's rigid node, turned (<c>HeldItemVisual</c> reads <see cref="WristNow"/>).</item>
/// </list>
/// </summary>
public sealed class PlayerSword
{
    private readonly FootPlayer _body;

    public PlayerSword(FootPlayer body) => _body = body;

    /// <summary>The sword is in the hand, on foot (every peer: <see cref="FootPlayer.HeldItemId"/> is replicated).</summary>
    public bool Drawn => _body.HeldItemId == (int)ItemId.Sword && _body.Vehicle == null && !_body.Ragdolled;

    /// <summary>The buttons held this frame (the intent seam): the attack, the dodge. Set by <c>ItemController</c>, empty without a sword.</summary>
    public SwordInput Intent;

    /// <summary>The local player's machine: the HUD reads its stamina, the probes its moves.</summary>
    public SwordMachine Machine => _machine;

    /// <summary>The move this body is drawn in (the arc of the blade), <see cref="SwordMove.None"/> when at rest.</summary>
    public SwordMove Shown { get; private set; }

    /// <summary>Camera shake added by a landed blow, scaled by the screen-shake setting (decays by itself).</summary>
    public float Shake { get; private set; }

    /// <summary>Degrees the view is punched in by a landed finisher or full charge (decays by itself, 0.2 s).</summary>
    public float FovKick { get; private set; }

    /// <summary>When a dodge or a charge was last refused for want of stamina (game clock): the HUD blinks.</summary>
    public double RefusedAt { get; private set; } = double.NegativeInfinity;

    /// <summary>A target is locked (hard lock-on).</summary>
    public bool Locked => _lockSet;

    /// <summary>The yaw the body is held to while swinging; null when it faces as it walks.</summary>
    public float? FaceYaw { get; private set; }

    /// <summary>The body turns to <see cref="FaceYaw"/> at once (a spin slash's whole turn is the pose's).</summary>
    public bool FaceSnap { get; private set; }

    private readonly SwordMachine _machine = new();
    private int _variant, _seed, _count, _code, _chain;
    private SwordMove _poseMove;
    private float _weight, _lungeDone, _lungeMoved;
    private double _shownAt;
    private float _shownHold;
    private float _yaw;
    private Vector3 _push, _dodgeDir;
    private float _stagger;
    private bool _lockSet, _gather2;
    private SwordTargetKind _lockKind;
    private long _lockId;
    private readonly HashSet<long> _hit = new();
    private readonly List<SwordService.Reach> _reach = new();
    private readonly List<SwordRules.Candidate> _cands = new();

    /// <summary>
    /// Once a physics step before the walk: the push of a blow taken, and, for the local player, the machine, the facing, the
    /// steps and the trace. A bot's body only takes the push (its hands run its machine).
    /// </summary>
    public void Step(float dt, bool onFloor)
    {
        if (!_body.IsMultiplayerAuthority() || _body.Npc && !_body.Bot) return;
        PushStep(dt);
        if (_body.Bot || _body.CameraOrNull == null) return;

        Shake = Mathf.MoveToward(Shake, 0f, dt * 0.12f);
        FovKick = Mathf.MoveToward(FovKick, 0f, dt * 25f);
        _stagger = Mathf.Max(0f, _stagger - dt);
        bool drawn = Drawn && !_body.Downed && !_body.KnockedOut && !_body.InDuel && !_body.Eliminated;
        if (!drawn)
        {
            if (_machine.Busy || _machine.Charging || Shown != SwordMove.None) PutAway();
            FaceYaw = null;
            _lockSet = false;
            return;
        }

        double now = GameClock.Now;
        var input = Intent;
        if (_stagger > 0f) { input.Attack = false; input.Dodge = false; }
        input.Airborne = !onFloor;
        input.Falling = !onFloor && _body.Velocity.Y < -SwordRules.PlungeFall;
        input.Grounded = onFloor;
        _machine.Step(now, input);

        LockStep(dt);
        // the charge first: letting go into the charged blow is one announcement (the blow's), not two
        if (_machine.ChargeChanged && (_machine.Charging || !_machine.Began))
        {
            Shown = _machine.Charging ? SwordMove.Charge : SwordMove.None;
            if (_machine.Charging) _poseMove = SwordMove.Charge;
            _shownAt = now;
            _shownHold = 0f;
            if (_machine.Charging) _body.PlayAt(_body.GlobalPosition + Vector3.Up * 1.2f, SwordSounds.Charge, -8f);
            SwordService.Instance?.SendAct(_machine.Charging ? SwordMove.Charge : SwordMove.None, _yaw);
        }
        if (_machine.Began) Began(now);
        if (_machine.Busy)
        {
            var d = SwordRules.Def(_machine.Move);
            // the arc follows the machine's clock, so a hit-stop holds the blade too; a plunge's dive holds its raised pose
            _shownAt = _machine.Move == SwordMove.Plunge && _machine.Phase(now) == SwordPhase.Startup ? now : _machine.MoveAt;
            Motion(dt, now, d);
        }
        else if (!_machine.Charging) Shown = SwordMove.None;

        // the blow: the blade's capsule swept through this frame's span of the swing against the targets' own shapes (a hit is the blade touching)
        if (_machine.Busy) SweepStep(now);

        // the body turns to the blow's yaw while the hands are busy; the lock keeps it facing its target
        FaceSnap = false;
        if (_machine.Busy && _machine.Move != SwordMove.Dodge)
        {
            // a spin slash turns the whole body: the pose's turn on top of the blow's yaw, set at once
            float spin = SwordPoses.Sample(_machine.Move, _variant, _seed, _machine.Progress(now)).Spin;
            FaceYaw = _yaw + spin;
            FaceSnap = spin != 0f;
        }
        else if (_machine.Charging) FaceYaw = _yaw;
        else FaceYaw = _lockSet && LockYaw() is { } ly ? ly : null;
        if (_machine.Refused)
        {
            RefusedAt = now;
            Core.PlayerInput.Rumble(0.15f, 0f, 0.05f);
        }
    }

    /// <summary>A knockback's push eased out, applied as a step (the walk's own motion goes on beside it).</summary>
    private void PushStep(float dt)
    {
        if (_push.LengthSquared() < 0.01f) { _push = Vector3.Zero; return; }
        _body.MoveAndCollide(_push * dt);
        _push *= Mathf.Exp(-6f * dt);
    }

    /// <summary>A move began (the machine's say): its facing, its announcement to the server, its sound.</summary>
    private void Began(double now)
    {
        var move = _machine.Move;
        CaptureChain(now);
        _seed = _count++ & 15;
        _lungeDone = 0f;
        _lungeMoved = 0f;
        _sweepP = -1f;
        // the set a combo swing is drawn from: the advancing one on the move, the planted one standing
        _variant = SwordPoses.VariantFor(MathX.FlatLength(_body.Velocity) > 2f || Core.PlayerInput.Move.LengthSquared() > 0.09f);
        if (move is SwordMove.Charged or SwordMove.Plunge) _variant = 0;
        if (move == SwordMove.Dodge)
        {
            // along the stick; with the stick still, back from where the body faces
            var stick = Core.PlayerInput.Move;
            var view = new Basis(Vector3.Up, _body.LookYaw);
            var wish = view * new Vector3(stick.X, 0, stick.Y);
            _dodgeDir = wish.LengthSquared() > 0.04f ? wish.Normalized() : _body.GlobalBasis.Z with { Y = 0 };
            _dodgeDir = _dodgeDir.LengthSquared() > 0.01f ? _dodgeDir.Normalized() : Vector3.Back;
            _yaw = _body.Rotation.Y;
            // a roll forward, a backstep or a sidestep: by the dash against where the body faces
            _variant = SwordPoses.DodgeVariant(_dodgeDir.Dot(-_body.GlobalBasis.Z), _dodgeDir.Dot(_body.GlobalBasis.X));
            _body.PlayAt(_body.GlobalPosition + Vector3.Up, SwordSounds.Dodge, -5f);
        }
        else
        {
            _yaw = Aim(move);
            _hit.Clear();
            _gather2 = false;
            bool heavy = move is SwordMove.Slash5 or SwordMove.Charged or SwordMove.Plunge;
            _body.PlayAt(_body.GlobalPosition + Vector3.Up * 1.3f, heavy ? SwordSounds.Heavy : SwordSounds.Swish, heavy ? -3f : -6f);
            if (move == SwordMove.Plunge) _body.SoftLanding = true;   // the blow is the landing's work
        }
        Shown = _poseMove = move;
        _shownAt = now;
        _shownHold = move == SwordMove.Plunge ? 0.6f : 0f;
        _code = SwordPoses.Code(_variant, _seed);
        SwordService.Instance?.SendAct(move, _yaw, _code);
    }

    /// <summary>
    /// Where a blow faces: at the locked target; else the target nearest the view inside the soft lock's cone (the swing turns
    /// to it); else where the view looks.
    /// </summary>
    private float Aim(SwordMove move)
    {
        float view = _body.LookYaw;
        _aimSet = false;
        if (_lockSet && LockYaw() is { } locked)
        {
            _aimSet = true;
            _aimKind = _lockKind;
            _aimId = _lockId;
            return locked;
        }
        if (SwordService.Instance is not { } svc) return view;
        _reach.Clear();
        svc.Targets(_body, _reach);
        _cands.Clear();
        for (int i = 0; i < _reach.Count; i++)
            _cands.Add(new SwordRules.Candidate(_reach[i].Position.X, _reach[i].Position.Z, i));
        float fx = -Mathf.Sin(view), fz = -Mathf.Cos(view);
        int best = SwordRules.Best(CollectionsMarshal.AsSpan(_cands), _body.GlobalPosition.X, _body.GlobalPosition.Z, fx, fz,
            SwordRules.SoftRange, SwordRules.SoftConeDeg);
        if (best < 0) return view;
        var near = _reach[(int)_cands[best].Id];
        _aimSet = true;
        _aimKind = near.Kind;
        _aimId = near.Id;
        var p = near.Position;
        return Mathf.Atan2(-(p.X - _body.GlobalPosition.X), -(p.Z - _body.GlobalPosition.Z));
    }

    /// <summary>The yaw towards the locked target, or null when it is gone (the lock lets go).</summary>
    private float? LockYaw()
    {
        if (SwordService.Instance?.PositionOf(_lockKind, _lockId) is not { } p) { _lockSet = false; return null; }
        var d = p - _body.GlobalPosition;
        if (d.X * d.X + d.Z * d.Z > SwordRules.HardRange * SwordRules.HardRange * 1.7f) { _lockSet = false; return null; }
        return Mathf.Atan2(-d.X, -d.Z);
    }

    /// <summary>The hard lock: the camera eases round to the target, never past a body behind.</summary>
    private void LockStep(float dt)
    {
        if (!_lockSet || LockYaw() is not { } yaw) return;
        float off = Mathf.Abs(Mathf.AngleDifference(_body.LookYaw, yaw));
        if (off > 2.2f) { _lockSet = false; return; }   // it went behind: let go
        _body.LookYaw = Mathf.LerpAngle(_body.LookYaw, yaw, MathX.Damp(5f, dt));
    }

    /// <summary>
    /// Locks onto the target nearest the view within <see cref="SwordRules.HardRange"/>, or lets go. Called by the lock
    /// action (and a bot, if it ever wants one).
    /// </summary>
    public void ToggleLock()
    {
        if (_lockSet) { _lockSet = false; return; }
        if (SwordService.Instance is not { } svc) return;
        _reach.Clear();
        svc.Targets(_body, _reach);
        _cands.Clear();
        for (int i = 0; i < _reach.Count; i++)
            _cands.Add(new SwordRules.Candidate(_reach[i].Position.X, _reach[i].Position.Z, i));
        float fx = -Mathf.Sin(_body.LookYaw), fz = -Mathf.Cos(_body.LookYaw);
        int best = SwordRules.Best(CollectionsMarshal.AsSpan(_cands), _body.GlobalPosition.X, _body.GlobalPosition.Z, fx, fz, SwordRules.HardRange, 80f);
        if (best < 0) return;
        var r = _reach[(int)_cands[best].Id];
        _lockSet = true;
        _lockKind = r.Kind;
        _lockId = r.Id;
    }

    /// <summary>Where the lock is, for the HUD's marker (world); null without one.</summary>
    public Vector3? LockPoint() =>
        _lockSet && SwordService.Instance?.PositionOf(_lockKind, _lockId) is { } p ? p + Vector3.Up * 1.1f : null;

    /// <summary>The lunge of a blow and the dodge's dash, as steps along the ground this frame.</summary>
    private void Motion(float dt, double now, SwordMoveDef d)
    {
        var step = Vector3.Zero;
        if (_machine.Move == SwordMove.Dodge)
        {
            float k = Mathf.Clamp(1f - (float)_machine.Into(now) / d.Total, 0f, 1f);
            step = _dodgeDir * (SwordRules.DodgeSpeed * k * dt);
        }
        else if (SwordPoses.Lunge(_machine.Move, _variant) is var metres and > 0f)
        {
            // the step, at most 1.2 m, eased over the wind-up and the strike. With a target in view it is as long as it takes to bring the blade's
            // real reach (this move's: the thrust reaches further, the spin is a circle) onto it, no more: the body never glides across the map
            float done = SwordPoses.LungeDone(_machine.Move, _machine.Progress(now));
            var fwd = new Vector3(-Mathf.Sin(_yaw), 0, -Mathf.Cos(_yaw));
            float want = metres;
            if (_aimSet && SwordService.Instance?.PositionOf(_aimKind, _aimId) is { } at)
            {
                var to = at - _body.GlobalPosition;
                to.Y = 0;
                // retarget while it winds up: turn to the target (the facing damps in well inside the wind-up) and aim the step at it
                if (_machine.Phase(now) == SwordPhase.Startup && to.LengthSquared() > 0.01f) _yaw = Mathf.Atan2(-to.X, -to.Z);
                // the move's own forward reach (the thrust reaches furthest), to the target's surface: its radius is the dummy's torso or a body's
                var track = Items.SwordBlade.Get(_machine.Move, _variant, _seed);
                float radius = _aimKind == SwordTargetKind.Dummy ? 0.28f : SwordSweep.BodyRadius;
                float reach = _variant == 1 && _machine.Move == SwordMove.Slash3 || track.Forward < 0.3f ? track.Reach * 0.7f : track.Forward;   // the spin is a circle round the body; a cut that never crosses the centre line is measured by its reach
                want = Mathf.Clamp(_lungeMoved + to.Length() - radius - Mathf.Clamp(reach * 0.6f, 0.45f, 0.7f), 0f, 1.2f);   // what is left to close, on top of what was stepped
            }
            if (_lungeDone < 0.999f)
            {
                float next = (want - _lungeMoved) * (done - _lungeDone) / (1f - _lungeDone);
                if (next > 0f) { step = fwd * next; _lungeMoved += next; }
            }
            _lungeDone = Mathf.Max(_lungeDone, done);
        }
        else if (_machine.Move == SwordMove.Plunge && _machine.Phase(now) == SwordPhase.Startup)
            _body.Velocity = new Vector3(0, -SwordRules.PlungeSpeed, 0);
        if (step != Vector3.Zero) _body.MoveAndCollide(step);
    }

    private float _sweepP = -1f;
    private SwordTargetKind _aimKind;
    private long _aimId;
    private bool _aimSet;
    /// <summary>The blade's own geometry, for the debug draw: the last frame's swept capsule (world) and whether it touched.</summary>
    public (Vector3 Hilt, Vector3 Tip, bool Touched, double At) BladeLast { get; private set; }

    /// <summary>
    /// A hit is the blade reaching the body (#1371): through the blow's active frames, each physics frame sweeps the blade's capsule (hilt to tip,
    /// 5 cm thick, <see cref="SwordBlade"/>'s samples turned and moved by where this body really is) from where it was last frame to where it is
    /// now, in substeps, against the body shape of each target this peer sees (the dummy's own parts, a body's cylinder). A target touched is named
    /// to the server once per swing, at the moment of contact.
    /// </summary>
    private void SweepStep(double now)
    {
        var move = _machine.Move;
        if (!SwordRules.IsBlow(move) || SwordService.Instance is not { } svc) return;
        float p1 = _machine.Progress(now);
        var track = Items.SwordBlade.Get(move, _variant, _seed);
        var (_, tA, tS, _) = SwordPoses.Times(move, _seed);
        if (p1 < track.From) return;
        float end = Mathf.Min(p1, track.To);
        float p0 = _sweepP < 0f ? track.From : _sweepP;
        _ = tS;
        if (end <= p0) return;
        _sweepP = end;
        _reach.Clear();
        svc.Targets(_body, _reach);
        var xf = _body.GlobalTransform;
        float step = (track.To - track.From) / (Items.SwordBlade.Count - 1);
        int n = Mathf.Max(1, Mathf.CeilToInt((end - p0) / step));
        System.Span<Combat.Capsule> shape = stackalloc Combat.Capsule[4];
        Items.SwordBlade.At(track, p0, out var h0, out var t0);
        var ha = xf * h0;
        var ta = xf * t0;
        bool touched = false;
        for (int i = 1; i <= n; i++)
        {
            Items.SwordBlade.At(track, Mathf.Lerp(p0, end, i / (float)n), out var h1, out var t1);
            var hb = xf * h1;
            var tb = xf * t1;
            foreach (var r in _reach)
            {
                if (_hit.Count >= SwordGuard.MaxTargets) break;
                long key = r.Kind == SwordTargetKind.Dummy ? -1_000_000 - r.Id : r.Id;
                if (_hit.Contains(key)) continue;
                var feet = new System.Numerics.Vector3(r.Position.X, r.Position.Y, r.Position.Z);
                int count = r.Kind == SwordTargetKind.Dummy ? SwordSweep.DummyShape(feet, r.Yaw, shape) : SwordSweep.BodyShape(feet, shape);
                if (!SwordSweep.Sweep(new(ha.X, ha.Y, ha.Z), new(ta.X, ta.Y, ta.Z), new(hb.X, hb.Y, hb.Z), new(tb.X, tb.Y, tb.Z), shape[..count], 0f, out _, out _)) continue;
                _hit.Add(key);
                touched = true;
                svc.SendHit(move, r.Kind, r.Id);
            }
            ha = hb;
            ta = tb;
        }
        if (_reach.Count > 0 && CmdArgs.Has("--swordtrace")) GD.Print($"[swordtrace] {move} p {p0:F2}-{end:F2} hilt {ha} tip {ta} target {_reach[0].Position} me {_body.GlobalPosition}");
        BladeLast = (ha, ta, touched || BladeLast.Touched && now - BladeLast.At < 0.25, now);
    }

    /// <summary>The sword is put away (or the body went down): the hands let go of everything.</summary>
    private void PutAway()
    {
        bool had = _machine.Charging || _machine.Busy;
        _machine.Reset();
        Shown = SwordMove.None;
        if (had) SwordService.Instance?.SendAct(SwordMove.None, _yaw);
    }

    // ---- what a blow does to this body -------------------------------------------------------------------------

    /// <summary>
    /// A blow of <paramref name="move"/> from <paramref name="attacker"/> landed on this body (the server's word, on the victim's
    /// own machine): the health, the push, the rocking, the shake. Nothing inside a dodge's window.
    /// </summary>
    public void Hurt(long attacker, float damage, Vector3 knock, SwordMove move)
    {
        if (_machine.Invulnerable(GameClock.Now)) return;
        _body.ShotHit(damage, attacker);
        Knocked(knock);
        bool heavy = move is SwordMove.Slash5 or SwordMove.Charged or SwordMove.Plunge;
        _body.Flinch(knock, heavy ? 1.1f : 0.6f);
        Shake = Mathf.Max(Shake, heavy ? 0.03f : 0.015f);
        Core.PlayerInput.Rumble(0.6f, heavy ? 0.8f : 0.4f, heavy ? 0.3f : 0.12f);
    }

    /// <summary>
    /// Pushed by a blow (<paramref name="knock"/>, metres per second, world axes): a step back eased out, a stagger in which no
    /// blow or dodge starts, and a hard blow breaks the swing it landed in.
    /// </summary>
    public void Knocked(Vector3 knock)
    {
        knock.Y = 0;
        _push += knock;
        _stagger = Mathf.Clamp(0.12f + knock.Length() * 0.03f, 0.12f, 0.45f);
        if (knock.Length() >= 5f && !_body.Bot && (_machine.Busy || _machine.Charging)) PutAway();
    }

    /// <summary>
    /// A new move begins: the swing still settling (not yet home) is the one it flows out of. Kept as bits for the pose
    /// (<see cref="SwordPoses.Chain"/>); the same on the owner and on a copy, from each one's own clock.
    /// </summary>
    private void CaptureChain(double now)
    {
        _chain = 0;
        var m = _poseMove;
        if (m == SwordMove.None || _weight < 0.05f) return;
        float progress;
        if (m == SwordMove.Charge) progress = Mathf.Clamp((float)((now - _shownAt) / SwordRules.ChargeMax), 0f, 1f);
        else
        {
            float total = m == SwordMove.Dodge ? 0.45f : SwordRules.Def(m).Total;
            progress = (float)(now - _shownAt - _shownHold) / Mathf.Max(0.01f, total);
            if (progress >= 0.99f) return;
        }
        _chain = SwordPoses.PackChain(new SwordPoses.Chain(m, _variant, _seed, Mathf.Max(0f, progress)));
    }

    /// <summary>A dash (a bot's dodge): <paramref name="velocity"/> in metres per second along the ground, eased out like a push, with no stagger.</summary>
    public void Dash(Vector3 velocity) => _push += new Vector3(velocity.X, 0, velocity.Z);

    /// <summary>
    /// This body's blow landed (the server's word on the swinger's machine): the hands stop for the move's hit-stop, the screen
    /// shakes with the damage and the pad rumbles.
    /// </summary>
    public void Landed(SwordMove move, bool down)
    {
        var d = SwordRules.Def(move);
        _machine.Freeze(GameClock.Now, d.HitStop * (down ? 1.6f : 1f));
        Shake = Mathf.Max(Shake, (0.004f + d.Damage * 0.0005f) * (move is SwordMove.Slash5 or SwordMove.Plunge ? 1.7f : 1f));
        Core.PlayerInput.Rumble(0.3f + d.Damage * 0.01f, 0.2f + d.Damage * 0.015f, 0.06f + d.HitStop);
        // the impact frame: the finisher's and the charged blow's hits only (the setting and VR decide inside)
        if (move is SwordMove.Slash5 or SwordMove.Charged && Core.GameSettings.Current.ImpactFrames && !XR.XrSession.Active)
        {
            SwordImpact.Instance?.Flash();
            FovKick = 5f;
        }
    }

    // ---- drawing, every peer -----------------------------------------------------------------------------------

    /// <summary>
    /// The server's relay of another body's move (<see cref="SwordService.Acted"/>): drawn from now, with its sound. A
    /// <see cref="SwordMove.None"/> clears it.
    /// </summary>
    public void Seen(SwordMove move, float yaw, int code = 0)
    {
        if (move != SwordMove.None) CaptureChain(GameClock.Now);
        Shown = move;
        if (move != SwordMove.None) { _poseMove = move; _code = code; _variant = SwordPoses.VariantOf(code); _seed = SwordPoses.SeedOf(code); }
        _shownAt = GameClock.Now;
        _shownHold = move == SwordMove.Plunge ? 0.6f : 0f;
        if (move is SwordMove.None or SwordMove.Dodge) { if (move == SwordMove.Dodge) _body.PlayAt(_body.GlobalPosition + Vector3.Up, SwordSounds.Dodge, -5f); return; }
        if (move == SwordMove.Charge) { _body.PlayAt(_body.GlobalPosition + Vector3.Up * 1.2f, SwordSounds.Charge, -8f); return; }
        bool heavy = move is SwordMove.Slash5 or SwordMove.Charged or SwordMove.Plunge;
        _body.PlayAt(_body.GlobalPosition + Vector3.Up * 1.3f, heavy ? SwordSounds.Heavy : SwordSounds.Swish, heavy ? -3f : -6f);
    }

    /// <summary>
    /// The sword's angle on the hand this frame (every peer): the neutral cock and the wrist's whip, from <see cref="SwordPoses.Wrist"/> at the
    /// progress of the move being drawn: (pitch, yaw, roll) radians and the metres forward. The same function the blade's hit samples and the
    /// trail are built with. A copy's finished blow clears itself here.
    /// </summary>
    public void WristNow(out float pitch, out float yaw, out float roll, out float forward)
    {
        var move = Drawn ? Shown : SwordMove.None;
        float p = 0f;
        if (move != SwordMove.None && move != SwordMove.Charge)
        {
            float total = move == SwordMove.Dodge ? 0.45f : Math.Max(0.01f, SwordRules.Def(move).Total);
            p = (float)Math.Max(0.0, GameClock.Now - _shownAt - _shownHold) / total;
            if (p > 1.02f)
            {
                if (!_body.IsMultiplayerAuthority()) Shown = SwordMove.None;
                move = SwordMove.None;
            }
        }
        (pitch, yaw, roll, forward) = SwordPoses.Wrist(move, Math.Min(p, 1f));
    }

    /// <summary>
    /// The blade's trail now (every peer): the swing being drawn, how far along the arc it is revealed (0..1 over the active frames) and its
    /// fade (1, then 0 over <see cref="Items.SwordTrails.FadeSeconds"/> after the strike). False when there is nothing to show.
    /// </summary>
    public bool TrailState(out SwordMove move, out int variant, out int seed, out float reveal, out float fade)
    {
        move = Shown; variant = _variant; seed = _seed; reveal = 0f; fade = 0f;
        if (!Drawn || !SwordRules.IsBlow(Shown)) return false;
        float total = Math.Max(0.01f, SwordRules.Def(Shown).Total);
        float p = (float)(GameClock.Now - _shownAt - _shownHold) / total;
        if (p < 0f) return false;
        var (r0, r1) = SwordPoses.TrailWindow(Shown, _seed);
        reveal = Mathf.Clamp((p - r0) / Mathf.Max(0.001f, r1 - r0), 0f, 1f);
        fade = p <= r1 ? 1f : Mathf.Clamp(1f - (p - r1) * total / Items.SwordTrails.FadeSeconds, 0f, 1f);
        return reveal > 0f && fade > 0f;
    }

    /// <summary>The variant of the swing being drawn (the trail's mirror, the probes).</summary>
    public int VariantShown => _variant;
    public int SeedShown => _seed;

    /// <summary>
    /// The sword's whole-body pose (every peer): the move being drawn, its variant and seed, how far through it. Blends in over a
    /// tenth of a second and out over a quarter, so walking does not snap. Null when nothing is drawn.
    /// </summary>
    internal Avatar.DanceParams? StepPose(float dt)
    {
        bool active = Drawn && Shown != SwordMove.None;
        _weight = Mathf.MoveToward(_weight, active ? 1f : 0f, dt * (active ? 10f : 4f));
        if (_weight <= 0.001f) { _weight = 0f; return null; }
        double now = GameClock.Now;
        var move = _poseMove;
        float p;
        if (move == SwordMove.Charge) p = Mathf.Clamp((float)((now - _shownAt) / SwordRules.ChargeMax), 0f, 0.999f);
        else if (Shown == SwordMove.None) p = 0.999f;
        else
        {
            var d = SwordRules.Def(move);
            p = Mathf.Clamp((float)(now - _shownAt - _shownHold) / Mathf.Max(0.01f, d.Total), 0f, 0.999f);
            // a copy's blow is over: it settles into the stance and out
            if (!_body.IsMultiplayerAuthority() && p >= 0.999f) Shown = SwordMove.None;
        }
        return new Avatar.DanceParams(Audio.Cd.MusicStyle.Pop, Avatar.HumanMeshBuilder.SwordMoves, 0f, p,
            Avatar.HumanMeshBuilder.SwordCode(move, _variant, _seed, _chain), _weight);
    }
}
