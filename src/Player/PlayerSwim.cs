using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.World;

namespace UnitSport.Player;

/// <summary>
/// Swimming, diving and the air reserve (#301), on the <see cref="WaterField"/> of #299.
///
/// <para>
/// An on-foot state, entered when the water at the chest is deeper than standing depth (or on
/// falling into water deep enough) and left by wading out or climbing out (the mantle). At the
/// surface the body floats with its feet <see cref="SwimFloat"/> under the moving surface and the
/// water's own velocity added, so a swell lifts and carries it. Crouch dives, Jump rises (a lunge
/// at the surface), and under water the stroke goes where the view looks; idle, buoyancy brings
/// the swimmer back up. Water drag (linear and quadratic) brakes a plunge, so a high dive into
/// deep water is free and one into shallow water still hits the bed hard.
/// </para>
///
/// <para>
/// <see cref="Physics"/> is the water's turn in <see cref="FootPlayer"/>'s physics step, before the walk. For the boats (#302):
/// <see cref="FootPlayer.IsSwimming"/> (on every peer), <see cref="Start"/> and <see cref="StartAtSurface"/>.
/// </para>
/// </summary>
public sealed class PlayerSwim(FootPlayer body)
{
    private readonly FootPlayer _body = body;

    /// <summary>Feet under the surface while floating: the eye 0.26 m clear of it, the back at the waterline when prone.</summary>
    private const float SwimFloat = 1.42f;
    /// <summary>Feet this deep under the surface: off them, swimming (the chest is under).</summary>
    private const float SwimEnter = Wading.SwimEnter;
    /// <summary>Standing on the bed with the water no deeper than this over the feet: wading again.</summary>
    private const float SwimLeave = 1.15f;
    /// <summary>The height above the feet the figure is laid down about: the chest, at the waterline.</summary>
    private const float SwimPivot = 1.25f;
    /// <summary>Water drag on the velocity relative to where the stroke and the water want it: 1/s and 1/m.</summary>
    private const float SwimDragLinear = 2.5f, SwimDragQuad = 0.25f;
    private const float DiveSpeed = 1.5f, RiseSpeed = 1.7f, IdleRise = 0.45f;
    /// <summary>Jump at the surface: a kick up out of the water, for a ledge just out of reach.</summary>
    private const float LungeSpeed = 2.6f, LungeTime = 0.55f;
    /// <summary>Hitting the bed faster than this hurts, as a landing does (<see cref="FootPlayer.UpdateCameraFeel"/>).</summary>
    private const float HardBed = 11f;

    /// <summary>Seconds of air in a full breath (the reserve while the head is under, <see cref="AirReserve"/>).</summary>
    public const float AirMax = AirReserve.Max;

    /// <summary>Stroke pace, m/s: Game swims faster, as it runs faster; times an admin's <see cref="FootPlayer.SpeedFactor"/> (#1485).</summary>
    public float Speed => (Rideable.Arcade ? 1.5f : 1.15f) * _body.SpeedFactor;
    /// <summary>The sprint stroke (Sprint held).</summary>
    public float SprintSpeed => (Rideable.Arcade ? 2.4f : 1.9f) * _body.SpeedFactor;

    /// <summary>In the water, swimming, as the owner has it (<see cref="FootPlayer.IsSwimming"/> on any peer).</summary>
    public bool Active { get; private set; }
    private float _swimLunge;
    private float _swimLay;
    private float _swimPhase;
    private float _swimMove;
    /// <summary>Where the swimmer strokes (m/s, not what the water or a plunge does to it): what the figure lies along.</summary>
    private Vector3 _swimIntent;
    private AirReserve _air = AirReserve.Full;
    private bool _wasSwimFloor;
    private bool _swimSprint;
    private float _swimDrawPhase, _swimSeenPhase = float.NaN;
    private ulong _swimDrawnFrame;
    private static readonly System.Random SwimRng = new(301);

    /// <summary>Seconds of air left (owner only): drains with the head under water, refills above it.</summary>
    public float Air => _air.Seconds;

    /// <summary>The eye is under the surface (owner only).</summary>
    public bool HeadUnderwater { get; private set; }

    /// <summary>Metres from the surface down to the feet while swimming (owner only), 0 otherwise.</summary>
    public float Depth { get; private set; }

    /// <summary>Seconds since this swim began (owner only).</summary>
    public float Time { get; private set; }

    /// <summary>Metres from the moving surface down to the feet while on foot and not swimming (owner); 0 out of the water.</summary>
    public float WadeDepth { get; private set; }

    /// <summary>The walk's pace in the water (<see cref="Wading.SpeedFactor"/>): 1 out of it.</summary>
    internal float WadePace(bool running) => Wading.SpeedFactor(WadeDepth, running);

    /// <summary>Went into the water, 0 (waded in) .. 1 (a big plunge). Owner only.</summary>
    public event Action<float>? Splashed;
    /// <summary>A stroke's hand went in (owner only): the swish.</summary>
    public event Action? Stroked;
    /// <summary>Back at the surface after a long time under (owner only): the gasp.</summary>
    public event Action? Gasped;

    /// <summary>
    /// Puts this player in the water at <paramref name="at"/> (feet), swimming from the next physics
    /// step, with <paramref name="velocity"/>. For whatever drops a player into water: falling off a
    /// jetski, a capsized boat, a sunk car. Gets off any ride first. False (and nothing changes) when
    /// there is no water there, or this peer does not own the player, or it is a seated passenger.
    /// </summary>
    public bool Start(Vector3 at, Vector3 velocity)
    {
        if (!_body.IsMultiplayerAuthority() || _body.RidingWith != 0) return false;
        if (!WaterField.TryLevelAt(at, out float level)) return false;
        if (_body.Vehicle != null) _body.ApplyRide(RideKind.OnFoot, velocity);
        if (_body.Ragdolled) _body.EndRagdoll();
        _body.Walk.DropMantle();
        _body.GlobalPosition = at;
        _body.Velocity = velocity;
        Begin(level, velocity);
        return true;
    }

    /// <summary><see cref="Start(Vector3, Vector3)"/> at the surface over <paramref name="at"/>, floating, still.</summary>
    public bool StartAtSurface(Vector3 at) =>
        WaterField.TryLevelAt(at, out float level) && Start(at with { Y = level - SwimFloat }, Vector3.Zero);

    /// <summary>Probes: the air left, as if this long had been spent under already.</summary>
    internal void DebugSetAir(float seconds) => _air.Seconds = Mathf.Clamp(seconds, 0f, AirMax);

    /// <summary>On foot under water (thrown out of a seat, put back at a spot): up to the surface, swimming.</summary>
    internal void SurfaceIfIn()
    {
        if (!_body.IsMultiplayerAuthority() || _body.Vehicle != null || _body.RidingWith != 0) return;
        if (WaterField.TryLevelAt(_body.GlobalPosition, out float level) && level - _body.GlobalPosition.Y > SwimEnter && DepthAt(level) > SwimEnter)
            Start(_body.GlobalPosition with { Y = level - SwimFloat }, _body.Velocity with { Y = 0 });
    }

    /// <summary>Water depth (surface to the ground under it) at this player, or a lake's worth when nothing is loaded.</summary>
    private float DepthAt(float level) =>
        _body.Terrain != null && _body.Terrain.TryGetHeight(_body.GlobalPosition, out float bed) ? level - bed : 100f;

    private void Begin(float level, Vector3 velocity)
    {
        _body.Walk.DropSlide();
        Active = true;
        WadeDepth = 0f;
        Time = 0f;
        _swimLunge = 0f;
        _body.FallSpeed = 0f;
        _wasSwimFloor = false;
        _swimLay = 0f;
        _body.DanceId = 0;
        _body.FloorSnapLength = 0f;
        // a plunge throws spray; wading in, hardly any
        float strength = Mathf.Clamp((-velocity.Y - 1.5f) / 9f + velocity.Length() * 0.01f, 0f, 1f);
        if (strength > 0.04f)
        {
            Splashed?.Invoke(strength);
            SplashAt(_body.GlobalPosition with { Y = level }, strength, sound: false);
        }
    }

    /// <summary>Out of the water (or onto a ride): the walk takes over.</summary>
    internal void End()
    {
        if (!Active) return;
        Active = false;
        HeadUnderwater = false;
        Depth = 0f;
        if (_body.Vehicle == null) _body.FloorSnapLength = 0.5f;
        _body.PoseKind = FootPlayer.PoseStride;
        _body.BodyPose = Transform3D.Identity;
        _body.Anim = default;
    }

    /// <summary>Getting onto a ride ends the swim; the next breath is a full one.</summary>
    internal void Leave()
    {
        End();
        WadeDepth = 0f;
        _air = AirReserve.Full;
    }

    /// <summary>
    /// The water's turn in the on-foot physics, before the walk: true while swimming (the walk must
    /// not run). Starts the swim when the water is deep enough, ends it on wading or climbing out.
    /// </summary>
    internal bool Physics(float dt, bool onFloor)
    {
        if (_body.Indoors) { End(); WadeDepth = 0f; return false; }
        bool wet = WaterField.TryLevelAt(_body.GlobalPosition, out float level);
        float sub = wet ? level - _body.GlobalPosition.Y : float.NegativeInfinity;
        if (!Active)
        {
            TickAir(dt, false, false);
            StepWade(wet, sub);   // #380
            if (!wet) return false;
            bool fallingIn = !onFloor && _body.Velocity.Y < -1f && sub > 0.05f && DepthAt(level) > SwimEnter;
            if (sub <= SwimEnter && !fallingIn) return false;
            Begin(level, _body.Velocity);
        }
        else if (!wet || sub < -0.6f || (onFloor && sub < SwimLeave))
        {
            // off the water's edge, thrown clear of it, or standing in the shallows: walking
            End();
            return false;
        }
        Step(dt, level, sub);
        return true;
    }

    /// <summary>The owner's depth this physics step (from <see cref="Physics"/>), and no sliding deeper than the knees.</summary>
    private void StepWade(bool wet, float sub)
    {
        WadeDepth = wet && sub > 0f ? sub : 0f;
        if (_body.Walk.Sliding && WadeDepth > Wading.Knee) _body.Walk.EndSlide();
    }

    private void Step(float dt, float level, float sub)
    {
        Time += dt;
        bool limp = _body.KnockedOut || _body.Npc;
        var input = limp ? Vector2.Zero : PlayerInput.Move;
        if (_body.StunTimer > 0) { _body.StunTimer -= dt; input = Vector2.Zero; }
        bool sprint = _body.Walk.Sprints(!limp && PlayerInput.Held(PlayerInput.Sprint), input);
        bool dive = !limp && PlayerInput.Held(PlayerInput.CrouchSlide);
        bool jumpDown = !limp && PlayerInput.Held(PlayerInput.Jump);
        bool jumpPressed = jumpDown && !_body.Walk.JumpHeld;
        _body.Walk.JumpHeld = jumpDown;
        _body.Walk.CrouchHeld = dive;

        float amount = Mathf.Min(input.Length(), 1f);
        var yaw = new Basis(Vector3.Up, _body.LookYaw);
        var flat = amount > 0.01f ? (yaw * new Vector3(input.X, 0, input.Y)).Normalized() : Vector3.Zero;
        bool scripted = false;
        if (_body.WalkControls?.Invoke() is { } walk)
        {
            amount = Mathf.Min(walk.Wish.Length(), 1f);
            flat = amount > 0.01f ? walk.Wish.Normalized() : Vector3.Zero;
            sprint = walk.Run;
            scripted = true;
        }

        // the sprint stroke and a sprinted dive are muscles (#1225): empty, the easy stroke only
        if (sprint && (amount > 0.1f || dive) && !_body.SpendStamina(dive ? StaminaKind.SwimDive : StaminaKind.SwimSprint, dt)) sprint = false;

        float eye = _body.GlobalPosition.Y + FootPlayer.EyeHeight;
        bool under = eye < level - (HeadUnderwater ? 0f : 0.08f);
        bool deep = sub > SwimFloat + 0.3f;
        float pace = (sprint ? SprintSpeed : Speed) * amount;

        // the stroke: flat at the surface; under water, or heading down from it looking down, along the look
        bool lookSteers = !scripted && amount > 0.01f && (deep || under || (input.Y < -0.3f && _body.LookPitch < -0.6f));
        var wish = lookSteers
            ? (yaw * new Basis(Vector3.Right, _body.LookPitch) * new Vector3(input.X, 0, input.Y)).Normalized() * pace
            : flat * pace;
        wish = _body.ClearOfHull(wish);   // #378, FootPlayer.Boat.cs

        // --- climbing out: push into a ledge in reach and the mantle pulls you up --------
        _body.Walk.FeelWall(dt);
        if (!deep && !limp && _body.Walk.TryMantleInto(flat, Mathf.Max(pace, 1.5f)))
        {
            End();
            return;
        }

        // --- up and down ------------------------------------------------------------------
        var v = _body.Velocity;
        _swimLunge = Mathf.Max(0f, _swimLunge - dt);
        if (jumpPressed && !deep && _swimLunge <= 0f)
        {
            v.Y = LungeSpeed;
            _swimLunge = LungeTime;
            Stroked?.Invoke();
        }
        var water = WaterField.Velocity(_body.GlobalPosition.X, _body.GlobalPosition.Z, WaterField.Now);
        // the water carries a body at its surface; deeper down the waves' orbits die away
        float surfaceW = Mathf.Clamp(1f - (sub - SwimFloat) / 1.5f, 0f, 1f);
        float spring = (level - SwimFloat - _body.GlobalPosition.Y) * 2.5f + water.Y;
        float wishY;
        bool vertical = true;
        if (dive) wishY = Mathf.Min(wish.Y, -DiveSpeed * _body.SpeedFactor * (sprint ? 1.4f : 1f));
        else if (jumpDown && sub > SwimFloat + 0.15f) wishY = Mathf.Max(wish.Y, RiseSpeed * _body.SpeedFactor);
        else if (lookSteers && Mathf.Abs(wish.Y) > 0.2f) wishY = wish.Y;
        else
        {
            // floating: on the waves at the surface, rising slowly back to it from below; just under
            // it (a crest went over), catching up with it, or a rising swell would leave it behind
            vertical = false;
            wishY = sub <= SwimFloat + 0.35f ? spring : Mathf.Max(IdleRise, Mathf.Min(spring, 1.5f) * surfaceW);
        }
        // nobody swims up out of the water: at the surface an upward stroke stops at it
        if (vertical && sub <= SwimFloat + 0.35f) wishY = Mathf.Min(wishY, spring);

        var target = new Vector3(wish.X + water.X * surfaceW, wishY, wish.Z + water.Z * surfaceW);
        // the water brakes a plunge from the moment the feet are in; a body bobbing up out of it falls back
        if (_swimLunge > 0f || (sub < SwimFloat - 0.35f && v.Y > -1.5f))
        {
            // out of the water (a lunge, a bob over a crest): falling, steering only
            v.Y -= _body.Gravity * dt;
            float k = 1f - Mathf.Exp(-SwimDragLinear * dt);
            v.X += (target.X - v.X) * k;
            v.Z += (target.Z - v.Z) * k;
        }
        else
        {
            var rel = v - target;
            rel *= Mathf.Exp(-(SwimDragLinear + SwimDragQuad * rel.Length()) * dt);
            v = target + rel;
        }

        float vyBefore = v.Y;
        _body.Velocity = v;
        _body.MoveAndSlide();
        _body.OutFromUnderHull();   // #378, FootPlayer.Boat.cs

        // a plunge into shallow water ends on the bed: as hard as the water has not braked it
        bool floor = _body.IsOnFloor();
        if (floor && !_wasSwimFloor && -vyBefore > HardBed && !_body.SoftLanding)   // #3293: nor after a balloon
        {
            _body.SayLanded(-vyBefore);
            _body.TakeDamage((-vyBefore - HardBed) * 9f, 0, DamageCause.Fall);
        }
        _wasSwimFloor = floor;
        _body.FallSpeed = 0f;

        // what the figure shows: its own stroke, not the water carrying it
        var own = _body.Velocity - water * surfaceW;
        _swimMove = new Vector2(own.X, own.Z).Length();
        _swimIntent = new Vector3(wish.X, vertical ? wishY : 0f, wish.Z);
        _swimSprint = sprint && amount > 0.1f;

        HeadUnderwater = under;
        Depth = sub;
        TickAir(dt, under, _swimSprint);

        if (!_body.IsFirstPerson) _body.FaceTravel(dt, flat != Vector3.Zero ? flat : new Vector3(wish.X, 0, wish.Z));
        _body.UpdateCameraFeel(dt, sprint, false);
    }

    /// <summary>The reserve (<see cref="AirReserve"/>): drowning damage once it is empty, a gasp coming up.</summary>
    private void TickAir(float dt, bool under, bool sprinting)
    {
        var (damage, gasp) = _air.Step(dt, under, sprinting);
        if (gasp) Gasped?.Invoke();
        if (damage > 0f) _body.TakeDamage(damage, 0, DamageCause.Drown);
    }

    /// <summary>
    /// The owner's swimming pose, published like the walk's (<see cref="FootPlayer.PublishFootPose"/>): the
    /// style from what the swimmer does, the stroke phase, and the body laid down along its travel.
    /// </summary>
    internal void PublishPose(float dt)
    {
        _body.DanceId = 0;
        bool under = HeadUnderwater && Depth > SwimFloat + 0.3f;
        // under water and going nowhere (rising on its own): hands sculling, upright
        // (from the stroke asked for, not the motion: a swell carries a floating body about)
        bool stroking = _swimIntent.Length() > 0.3f;
        var style = _body.KnockedOut ? SwimStyle.Tread
            : under && stroking ? SwimStyle.Under
            : new Vector2(_swimIntent.X, _swimIntent.Z).Length() > 0.35f ? SwimStyle.Crawl
            : SwimStyle.Tread;
        float before = _swimPhase;
        if (!_body.KnockedOut) _swimPhase = HumanMeshBuilder.AdvanceSwim(_swimPhase, style, _swimMove, dt);
        // a hand goes in twice a crawl cycle, once a breaststroke one
        if (style == SwimStyle.Crawl && Mathf.FloorToInt(before * 2f) != Mathf.FloorToInt(_swimPhase * 2f)) Stroked?.Invoke();
        else if (style == SwimStyle.Under && before < 0.15f && _swimPhase >= 0.15f) Stroked?.Invoke();

        float lay = style switch
        {
            SwimStyle.Crawl => -1.45f,
            // along its stroke: diving straight down is head down, rising straight up is upright; a
            // plunge it is not stroking (feet first off a bridge) stays as it fell
            SwimStyle.Under => _swimIntent.Length() > 0.3f
                ? Mathf.Atan2(_swimIntent.Y, new Vector2(_swimIntent.X, _swimIntent.Z).Length()) - Mathf.Pi * 0.5f
                : -0.35f,
            // floating face down, out cold; treading water, nearly upright
            _ => _body.KnockedOut ? -1.5f : -0.12f,
        };
        _swimLay = Mathf.Lerp(_swimLay, lay, 1f - Mathf.Exp(-5f * dt));
        ShowLaid(style);
    }

    /// <summary>
    /// The swim's pose for a body afloat in free fall (#1493): <paramref name="move"/> its speed, <paramref name="lay"/> how it is laid.
    /// </summary>
    internal void PublishFloating(SwimStyle style, float move, float lay, float dt)
    {
        _swimMove = move;
        _swimPhase = HumanMeshBuilder.AdvanceSwim(_swimPhase, style, Mathf.Max(_swimMove, 0.4f), dt);
        _swimLay = Mathf.Lerp(_swimLay, lay, 1f - Mathf.Exp(-3f * dt));
        ShowLaid(style);
    }

    private void ShowLaid(SwimStyle style)
    {
        _body.PoseKind = FootPlayer.PoseSwim;
        _body.Anim = new Vector4(_swimMove, _swimPhase, (float)style, 0f);
        var pivot = new Vector3(0, SwimPivot, 0);
        _body.BodyPose = new Transform3D(Basis.Identity, pivot) * new Transform3D(new Basis(Vector3.Right, _swimLay), Vector3.Zero)
                   * new Transform3D(Basis.Identity, -pivot);
    }

    /// <summary>
    /// The stroke's phase to draw this frame, owner and remote alike. A remote copy integrates it between
    /// updates, splashes when it goes in and is heard stroking.
    /// </summary>
    internal float DrawnPhase(SwimStyle style, float dt)
    {
        ulong frame = Engine.GetProcessFrames();
        bool fresh = _swimDrawnFrame != 0 && frame - _swimDrawnFrame > 3;
        _swimDrawnFrame = frame;
        if (_body.IsMultiplayerAuthority()) _swimDrawPhase = _swimPhase;
        else
        {
            float before = _swimDrawPhase;
            if (_body.Anim.Y != _swimSeenPhase) _swimDrawPhase = _swimSeenPhase = _body.Anim.Y;
            else _swimDrawPhase = HumanMeshBuilder.AdvanceSwim(_swimDrawPhase, style, _body.Anim.X, dt);
            if (fresh && WaterField.TryLevelAt(_body.GlobalPosition, out float level)) SplashAt(_body.GlobalPosition with { Y = level }, 0.6f, sound: true);
            else if (style == SwimStyle.Crawl && Mathf.FloorToInt(before * 2f) != Mathf.FloorToInt(_swimDrawPhase * 2f))
                PlayWaterAt(_body.GlobalPosition + Vector3.Up * SwimFloat, Audio.SfxSynth.StrokeBank, -10f);
        }
        return _swimDrawPhase;
    }

    // ---- getting into the water from a ride or a crash ----------------------------------------

    /// <summary>
    /// A wingsuit or a canopy coming down onto water deep enough to swim in: off it and swimming,
    /// the plunge braked by the water (no crash). False otherwise: the flight goes on.
    /// </summary>
    internal bool FlyerInto(Flyer flyer)
    {
        if (flyer.IsVehicle || !WaterField.TryLevelAt(_body.GlobalPosition, out float level) || level - _body.GlobalPosition.Y < 0.2f) return false;
        if (DepthAt(level) < SwimEnter) return false;   // a puddle: the ground's, as before
        var velocity = _body.Flight.Velocity;
        _body.ApplyRide(RideKind.OnFoot, velocity);
        Begin(level, velocity);
        _body.Announce("SPLASHDOWN", true);
        return true;
    }

    /// <summary>A bike or skis ridden into water deeper than the chest: off, swimming. False otherwise.</summary>
    internal bool RideInto()
    {
        if (_body.Vehicle is not (Bicycle or SnowRide) || !WaterField.TryLevelAt(_body.GlobalPosition, out float level)) return false;
        if (level - _body.GlobalPosition.Y <= SwimEnter) return false;
        var velocity = _body.Velocity;
        _body.ApplyRide(RideKind.OnFoot, velocity);
        Begin(level, velocity);
        _body.Announce("SPLASH!", false);
        return true;
    }

    /// <summary>
    /// A crash ragdoll floats limp at the surface at least this long (s), and at most this long,
    /// before it comes round; and it comes round after <see cref="RagdollWaterMax"/> in deep water whatever.
    /// </summary>
    private const float RagdollFloatMin = 2.5f, RagdollFloatMax = 6f, RagdollWaterMax = 10f;

    /// <summary>Seconds the crash ragdoll has been in deep water, and floating at its surface (owner); 0 out of it.</summary>
    private float _ragdollInWater, _ragdollAfloat;
    private bool _ragdollWet;

    /// <summary>The crash ragdoll is in deep water (owner): resting does not end it there.</summary>
    internal bool RagdollInWater => _ragdollInWater > 0f;

    /// <summary>A new ragdoll: not in the water yet.</summary>
    internal void RagdollStarted()
    {
        _ragdollInWater = _ragdollAfloat = 0f;
        _ragdollWet = false;
    }

    /// <summary>What <see cref="Ragdoll.Step"/> asks the water with.</summary>
    internal static readonly Ragdoll.WaterProbe RagdollWater = RagdollWaterAt;

    /// <summary>The ragdoll's view of the water (#380): the surface over a point and the water's motion there.</summary>
    private static bool RagdollWaterAt(Vector3 p, out float level, out Vector3 flow)
    {
        flow = Vector3.Zero;
        if (!WaterField.TryLevelAt(p, out level)) return false;
        flow = WaterField.Velocity(p.X, p.Z, WaterField.Now);
        return true;
    }

    /// <summary>
    /// A crash ragdoll in deep water (#380): it plunges, comes back up and floats limp, buoyed and
    /// carried by the water (<see cref="Ragdoll"/>), the same on every peer. The owner comes round
    /// swimming once it has floated <see cref="RagdollFloatMin"/> and drifts with the water, or after
    /// <see cref="RagdollFloatMax"/> whatever it does. True once it swims.
    /// </summary>
    internal bool RagdollComesRound(Ragdoll ragdoll, float dt)
    {
        var pelvis = ragdoll.Pelvis;
        bool deep = ragdoll.Age >= 0.25f && WaterField.TryLevelAt(pelvis, out float level) && level - pelvis.Y > -0.3f
                    && !(_body.Terrain != null && _body.Terrain.TryGetHeight(pelvis, out float bed) && level - bed < SwimEnter);
        if (!deep) { _ragdollInWater = _ragdollAfloat = 0f; return false; }
        _ragdollInWater += dt;
        // the hips back up by the surface (a plunge goes a couple of metres down first)
        WaterField.TryLevelAt(pelvis, out level);
        float down = level - pelvis.Y;
        if (down < 0.6f) _ragdollAfloat += dt;
        else if (down > 1f) _ragdollAfloat = 0f;
        float settled = (ragdoll.Velocity - ragdoll.Flow).Length();
        bool round = _ragdollInWater >= RagdollWaterMax || _ragdollAfloat >= RagdollFloatMax
                     || (_ragdollAfloat >= RagdollFloatMin && settled < 0.9f);
        if (!round) return false;
        var velocity = ragdoll.Flow with { Y = 0f };
        _ragdollInWater = _ragdollAfloat = 0f;
        _body.EndRagdoll();
        _body.StunTimer = Mathf.Max(_body.StunTimer, 0.8f);
        Start(pelvis with { Y = Mathf.Min(pelvis.Y - 0.95f, level - SwimFloat) }, velocity);
        return true;
    }

    /// <summary>The ragdoll going into the water: spray and the splash, by how fast (every peer, its own copy).</summary>
    internal void RagdollSplash(Ragdoll ragdoll)
    {
        bool wet = ragdoll.Wet >= 4;
        if (wet && !_ragdollWet && WaterField.TryLevelAt(ragdoll.Pelvis, out float level))
            SplashAt(ragdoll.Pelvis with { Y = level }, Mathf.Clamp(ragdoll.Velocity.Length() / 14f, 0.25f, 1f), sound: true);
        _ragdollWet = wet;
    }

    // ---- splash and sound ------------------------------------------------------------------

    private static StandardMaterial3D? _sprayMaterial;
    private static QuadMesh? _sprayMesh;

    /// <summary>
    /// Spray thrown up where a body went in (every peer, its own copy), and with <paramref name="sound"/>
    /// the splash heard there (the owner hears its own through <c>PlayerFeel</c>, not spatial).
    /// </summary>
    private void SplashAt(Vector3 at, float strength, bool sound)
    {
        if (DisplayServer.GetName() == "headless" || !_body.IsInsideTree()) return;
        _sprayMaterial ??= new StandardMaterial3D
        {
            AlbedoColor = new Color(0.86f, 0.94f, 1f, 0.85f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
        };
        _sprayMesh ??= new QuadMesh { Size = new Vector2(0.07f, 0.07f) };
        var spray = new CpuParticles3D
        {
            Name = "Splash", TopLevel = true, Position = at + Vector3.Up * 0.05f,
            Amount = 40 + (int)(160 * strength), Lifetime = 0.6f + 0.7f * strength, OneShot = true, Explosiveness = 0.9f,
            Emitting = true,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Ring, EmissionRingAxis = Vector3.Up,
            EmissionRingRadius = 0.45f + 0.4f * strength, EmissionRingInnerRadius = 0.15f, EmissionRingHeight = 0.05f,
            Direction = Vector3.Up, Spread = 22f + 18f * (1f - strength),
            InitialVelocityMin = 1.5f + 3f * strength, InitialVelocityMax = 3f + 7f * strength,
            Gravity = new Vector3(0, -9.8f, 0), DampingMin = 0.3f, DampingMax = 1.2f,
            ScaleAmountMin = 0.6f, ScaleAmountMax = 1.4f,
            Mesh = _sprayMesh, MaterialOverride = _sprayMaterial,
        };
        _body.AddChild(spray);
        _body.GetTree().CreateTimer(2.5).Timeout += spray.QueueFree;
        if (sound) PlayWaterAt(at, Audio.SfxSynth.SplashBank, Mathf.LinearToDb(0.35f + 0.65f * strength));
    }

    /// <summary>A water sound where it happened, heard spatially by this peer.</summary>
    private void PlayWaterAt(Vector3 at, Audio.SfxBank bank, float volumeDb)
    {
        if (DisplayServer.GetName() == "headless" || !_body.IsInsideTree()) return;
        var (stream, pitch, db) = bank.Pick(SwimRng);
        var voice = new AudioStreamPlayer3D
        {
            Stream = stream, PitchScale = pitch, VolumeDb = volumeDb + db,
            UnitSize = 8f, MaxDistance = 120f, Bus = Audio.SfxBus.Name,
            TopLevel = true, Position = at, Autoplay = true,
        };
        voice.Finished += voice.QueueFree;
        _body.AddChild(voice);
    }
}
