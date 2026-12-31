using Godot;
using UnitSport.Core;

namespace UnitSport.Player;

/// <summary>
/// A body's own way of moving on foot (<c>docs/notes/player/foot.md</c>): the walk and the run, the jump, the slide, the wall
/// jump, the pull-up onto a ledge (mantle) and the ground too steep to stand on. <see cref="Step"/> is the last of
/// <see cref="FootPlayer"/>'s physics step: whatever else moves a body (a ride, a deck, the water, a face, a duel) has had its
/// turn and returned. An NPC or a bot reads no keys here: its walk is <see cref="FootPlayer.WalkControls"/>, its jump and crouch
/// <see cref="FootPlayer.FootActions"/>. The water and the climb share the wall felt, the mantle and the keys held.
/// </summary>
public sealed class PlayerWalk(FootPlayer body)
{
    private readonly FootPlayer _body = body;

    /// <summary>Down in a slide: the body is short.</summary>
    public bool Sliding { get; private set; }

    /// <summary>Pulling up onto a ledge: nothing else moves the body.</summary>
    public bool Mantling { get; private set; }

    /// <summary>The slide, the wall jump and the pull-up started: for sounds.</summary>
    public event Action? SlideStarted, WallJumped, Mantled;

    /// <summary>The jump and crouch keys as the last step saw them, whichever way of moving read them: a press is one step's.</summary>
    internal bool JumpHeld, CrouchHeld;

    /// <summary>Ground speed is scaled down on steep ground — this is alpine terrain.</summary>
    private const float MaxClimbSlowdown = 0.45f;

    // --- steep ground (#883) ---
    /// <summary>Ground steeper than this, averaged over ±<see cref="SteepReachM"/>, cannot be stood on: it carries you down.</summary>
    internal const float StandMaxDeg = 52f;
    private const float SteepReachM = 2f;
    /// <summary>The fastest steep ground carries you down: a scramble down scree, slow enough for floor snapping to keep you on bumpy ground (at 9 m/s every crest launched you).</summary>
    private const float SteepSlideMax = 4.5f;
    private static readonly float SteepNormalY = Mathf.Cos(Mathf.DegToRad(StandMaxDeg));

    // --- slide tuning ---
    private const float SlideEntrySpeed = 2.6f;     // must be moving at least this fast to start
    private const float SlideMinSpeed = 2.0f;       // below this the slide gives out
    private const float SlideFriction = 2.4f;       // m/s² lost on flat ground
    private const float SlideSteer = 3.2f;          // lateral accel from A/D while sliding
    private const float SlideMaxTime = 3.0f;        // stops a downhill slide becoming a ski run
    private const float SlideCooldown = 0.35f;      // stops slide-spam being a movement mode

    // --- wall jump tuning ---
    /// <summary>
    /// A surface counts as a wall below this |normal.y| (~70° from horizontal). Deliberately
    /// stricter than <c>FloorMaxAngle</c>: a 55° scree slope is not floor, but bouncing off it
    /// like a climbing wall would look absurd.
    /// </summary>
    private const float WallMaxNormalY = 0.35f;
    private const int MaxWallJumps = 2;             // per airtime, reset on landing
    /// <summary>Two walls must differ by this much to both be jumpable — no ladder-climbing one flat face.</summary>
    private const float WallSimilarity = 0.85f;

    /// <summary>
    /// How long a wall is still jumpable after contact is lost. Measured, not guessed:
    /// pressed flat against a building face, the solver reports contact on roughly every
    /// other frame, so a strict same-frame test simply misses half of all attempts.
    /// </summary>
    private const float WallCoyoteTime = 0.18f;

    /// <summary>How early a jump press still counts, so arriving at a wall a frame late still works.</summary>
    private const float JumpBufferTime = 0.14f;

    // --- air momentum ---
    private const float AirSteer = 1.6f;    // how fast a launch can be aimed
    private const float AirDrag = 1.1f;     // m/s² bleeding a launch back to RunSpeed
    /// <summary>Base-jump deploy needs this much air under the feet, m.</summary>
    private const float DeployClearance = 12f;

    private float _slideTime;
    private bool _jumpSpent;
    private float _slideCooldown;

    /// <summary>
    /// Pad sprint is a click of L3 that lasts until the stick is let go, the convention on every
    /// console shooter: holding a stick button down while also steering with it is a cramp.
    /// </summary>
    private bool _sprintLatch;
    private bool _sprintHeld;

    private int _wallJumps;
    private Vector3 _lastWallNormal = Vector3.Zero;
    private float _wallCoyote;
    /// <summary>A pull-up has just ended: the wall contact is the climbed face's, from before it.</summary>
    private bool _climbed;
    private Vector3 _coyoteNormal = Vector3.Zero;
    private float _jumpBuffer;

    /// <summary>
    /// Ground coyote time: a jump pressed just after running off an edge still counts. Without
    /// it a jump timed to a lip lands a frame late and the player simply walks off the edge,
    /// the commonest "the controls ate my input" complaint there is.
    /// </summary>
    private float _groundCoyote;

    private const float GroundCoyoteTime = 0.12f;

    // --- mantle: pulling up onto a ledge ---
    private float _mantleT;
    private Vector3 _mantleFrom, _mantleRise, _mantleTo, _mantleForward;
    private float _mantleExitSpeed;
    private const float MantleMin = 0.45f;   // below this it is a step, and floor snapping takes it
    internal const float MantleMax = 2.1f;    // a hand over a wall a head taller than you
    private const float MantleTime = 0.36f;

    /// <summary>One physics step of the walk, from <paramref name="velocity"/>, the body's as the step began.</summary>
    internal void Step(float dt, Vector3 velocity, bool onFloor)
    {
        // an NPC or a bot reads no keys (#837): its walk comes from WalkControls, its jump and
        // crouch from FootActions
        bool keys = !_body.Npc;
        var acts = keys ? default : _body.FootActions?.Invoke() ?? default;
        var input = keys ? PlayerInput.Move : Vector2.Zero;
        // a steering wheel's pedals walk forward and back
        if (keys && input == Vector2.Zero) input.Y = PlayerInput.WheelWalk;
        if (_body.StunTimer > 0)
        {
            _body.StunTimer -= dt;
            input = Vector2.Zero;
        }

        bool running = Sprints(keys && PlayerInput.Held(PlayerInput.Sprint), input);
        bool crouchHeld = keys ? PlayerInput.Held(PlayerInput.CrouchSlide) : acts.Crouch;
        // a sword in hand: the pad's B is the dodge (#1371), so the pad's crouch and slide wait until it is put away
        if (keys && _body.Sword.Drawn && PlayerInput.LastDevice == InputDevice.Gamepad) crouchHeld = false;
        // a prop (#1268): walks at its cap, never runs, jumps or slides (the Sprint key is its burst, PropWalk's answer)
        // under a box (#3294): Jump takes it off, and that press does nothing else
        bool jumpKey = keys ? PlayerInput.Held(PlayerInput.Jump) : acts.Jump;
        if (_body.Boxed && jumpKey && !JumpHeld) { _body.LeaveBox(); _jumpSpent = true; }
        _jumpSpent &= jumpKey;
        float? propWalk = FootPlayer.PropWalk?.Invoke(_body) ?? (_body.InBox ? Items.CardboardBoxRules.WalkSpeed : null);
        if (propWalk != null) running = _sprintLatch = crouchHeld = false;

        // Wall jumps and slide entries need the *edge*, not the state: the ground jump below
        // polls, so holding Space bunny-hops, and a polled wall jump would rocket you up a
        // cliff one physics frame at a time.
        //
        // Ctrl is edge-triggered for a related reason found by measuring it: a spent slide
        // ends at ~2 m/s, the walk accelerates you back over the entry threshold in about a
        // second, and a held key starts the next one — so holding Ctrl became a permanent
        // 7 m/s crouch-run. A slide is one move; you re-press to take another.
        bool spaceDown = jumpKey && propWalk == null && !_jumpSpent;
        // the pad's A is the phone's while it is out (#1825): no jump (the keyboard's Space still jumps)
        if (keys && _body.PhoneState is FootPlayer.PhoneFoldedState or FootPlayer.PhoneOpenState && PlayerInput.LastDevice == InputDevice.Gamepad) spaceDown = false;
        bool jumpPressed = spaceDown && !JumpHeld;
        JumpHeld = _body.InBox ? jumpKey : spaceDown;
        // downed (#475): a crawl, nothing more
        if (_body.Downed) running = crouchHeld = spaceDown = jumpPressed = _sprintLatch = false;
        // the concert pogo's beat (#1150): the press is the QTE's, the dance does the jumping
        if (keys && _body.JumpTaken) spaceDown = jumpPressed = false;

        bool crouchPressed = crouchHeld && !CrouchHeld;
        CrouchHeld = crouchHeld;

        // A stick asks for part of the speed: tilt it halfway and you amble. The direction stays
        // unit length for the climb and wall-jump maths that use it.
        float moveAmount = Mathf.Min(input.Length(), 1f);
        // relative to the view, which is the body in first person and the camera in third
        var view = new Basis(Vector3.Up, _body.LookYaw);
        var direction = (view * new Vector3(input.X, 0, input.Y)).Normalized();
        if (_body.WalkControls?.Invoke() is { } walk)
        {
            moveAmount = Mathf.Min(walk.Wish.Length(), 1f);
            direction = moveAmount > 0.01f ? walk.Wish.Normalized() : Vector3.Zero;
            running = walk.Run;
        }
        // a duet partner walks the stage with the artist (#3058): any wish of their own wins
        if (_body.DuetCarry(dt, moveAmount > 0.01f) is var carry && carry != Vector3.Zero)
        {
            moveAmount = Mathf.Min(carry.Length(), 1f);
            direction = carry.Normalized();
            running = false;
        }
        // drunk (#1271): the intent lags and drifts, whatever made it
        if (_body.Drunk is { } drunk)
        {
            var w = drunk.Walk(direction * moveAmount, dt);
            moveAmount = Mathf.Min(w.Length(), 1f);
            direction = moveAmount > 0.01f ? w.Normalized() : Vector3.Zero;
        }
        // holding hands or roped (#1266): the soft follow constraint, on the intent (a bot's too)
        if (_body.Tethered?.Invoke((direction * moveAmount, running)) is { } tied)
        {
            moveAmount = Mathf.Min(tied.Wish.Length(), 1f);
            direction = moveAmount > 0.01f ? tied.Wish.Normalized() : Vector3.Zero;
            running = tied.Run;
        }
        if (_slideCooldown > 0) _slideCooldown -= dt;
        _body.SprintIntent = running && moveAmount > 0.1f && onFloor;
        // sprinting in a fight costs stamina (#1225); out of one it is free. Empty or winded: a run is a walk
        if (running && moveAmount > 0.1f && onFloor && _body.InCombat && !_body.SpendStamina(StaminaKind.SprintCombat, dt)) running = false;

        // Remember the last usable wall, and the last jump press, for a moment each. Contact
        // and input almost never line up on the same physics frame otherwise.
        _jumpBuffer = jumpPressed ? JumpBufferTime : Mathf.Max(0f, _jumpBuffer - dt);
        FeelWall(dt);

        // --- mantle -----------------------------------------------------------------------
        // Pushing into a wall with a ledge in reach: in the air it pulls you up on its own (jump
        // at a wall and you climb it, which is what a player means by jumping at it); on the
        // ground it takes a jump press, or walking into every garden wall would vault it.
        _groundCoyote = onFloor ? GroundCoyoteTime : Mathf.Max(0f, _groundCoyote - dt);
        if (!Sliding && IntoWall(direction) && (!onFloor || jumpPressed)
            && TryMantle(-_coyoteNormal, MathX.FlatLength(velocity)))
        {
            _jumpBuffer = 0;
            return;
        }

        // --- free climbing (#1225, FootPlayer.Climb.cs) ----------------------------------------
        // pushing into a climbable face grabs it (a low ledge still vaults, above); Space then climb-jumps
        if (_body.TryBeginClimb(dt, direction, onFloor, acts.Climb)) { _jumpBuffer = 0; return; }

        // --- enter / leave the slide -------------------------------------------------
        float flatSpeed = MathX.FlatLength(velocity);

        if (!Sliding && crouchPressed && onFloor && _slideCooldown <= 0
            && flatSpeed >= SlideEntrySpeed)
        {
            BeginSlide(ref velocity, flatSpeed);
        }

        if (Sliding)
        {
            _slideTime += dt;

            // A slide is committed movement: you steer it, you do not drive it. Only the
            // downhill pull and friction change your speed, which is the whole point —
            // it is how a descent turns into distance.
            if (onFloor)
            {
                var n = _body.GetFloorNormal();
                var downhill = new Vector3(n.X, 0, n.Z);   // horizontal part of the normal points downhill
                velocity.X += downhill.X * _body.Gravity * dt;
                velocity.Z += downhill.Z * _body.Gravity * dt;

                // lateral steering only, so you can carve round a rock without pumping speed
                var lateral = view.X * input.X;
                velocity.X += lateral.X * SlideSteer * dt;
                velocity.Z += lateral.Z * SlideSteer * dt;

                var flat = new Vector3(velocity.X, 0, velocity.Z);
                float sp = flat.Length();
                if (sp > 0.001f)
                {
                    sp = Mathf.Max(0f, sp - SlideFriction * dt);
                    flat = flat.Normalized() * sp;
                    velocity.X = flat.X;
                    velocity.Z = flat.Z;
                }
                flatSpeed = sp;
            }

            bool wantEnd = jumpPressed || !crouchHeld || !onFloor
                || flatSpeed < SlideMinSpeed || _slideTime > SlideMaxTime;

            // Ending needs headroom, so releasing Ctrl inside a culvert keeps you down
            // rather than shoving the capsule up through the roof. That also means you
            // cannot jump out of a slide you could not stand up in.
            if (wantEnd && EndSlide() && jumpPressed)
            {
                velocity.Y = _body.JumpVelocity;   // horizontal momentum is kept: only Y changes
                _body.SayJumped();
            }
        }

        // too steep to stand on: no jumping up it, and it carries you down (below)
        var steepDown = Vector3.Zero;
        bool steep = onFloor && !Sliding && TooSteep(out steepDown);

        // --- gravity and the ordinary jump -------------------------------------------
        if (!onFloor)
        {
            velocity.Y -= _body.Gravity * dt;
            _body.FallSpeed = Mathf.Max(_body.FallSpeed, -velocity.Y);

            // Base jump: Jump again while falling, with height under you, and the wingsuit opens.
            // Not against a wall (that is a wall jump) and not on the way up (that is a hop).
            if (jumpPressed && _wallCoyote <= 0 && velocity.Y < -3f && _groundCoyote <= 0
                && _body.Terrain != null && _body.Terrain.TryGetHeight(_body.GlobalPosition, out float below)
                && _body.GlobalPosition.Y - below > DeployClearance)
            {
                _body.OpenWingsuit(velocity);
                return;
            }

            // just off an edge and not already rising from a jump: still a ground jump
            if (_groundCoyote > 0 && jumpPressed && velocity.Y <= 0.5f && !Sliding)
            {
                velocity.Y = _body.JumpVelocity;
                _groundCoyote = 0;
                _jumpBuffer = 0;
                _body.SayJumped();
            }
            else if (_jumpBuffer > 0 && TryWallJump(ref velocity, direction)) _jumpBuffer = 0;
        }
        else
        {
            _wallJumps = 0;
            _lastWallNormal = Vector3.Zero;
            if (!Sliding && spaceDown && !steep)
            {
                // a friend's leg-up (#1266, Räuberleiter): a free climb-jump of 2.6 m, winded or not
                velocity.Y = jumpPressed && _body.LegUp?.Invoke() == true ? Mathf.Sqrt(2f * _body.Gravity * Adventure.Together.TogetherService.LegUpHeight) : _body.JumpVelocity;
                _groundCoyote = 0;
                // a held Space re-jumps on every landing; each is a jump worth hearing
                _body.SayJumped();
                _jumpBuffer = 0;   // spent here, so it cannot also fire a wall jump on the way up
            }
        }

        // --- ordinary walking / running ----------------------------------------------
        if (!Sliding)
        {
            // an admin's /movespeed (#1485) is in RunSpeed and WalkSpeed already
            float speed = _body.Downed ? FootPlayer.CrawlSpeed * _body.SpeedFactor * moveAmount
                : propWalk is float cap ? cap * _body.SpeedFactor * moveAmount
                : (running ? _body.RunSpeed : _body.WalkSpeed) * moveAmount * _body.Swim.WadePace(running);   // wading (#380)

            // climbing costs speed: scale by how much of the move is uphill
            if (onFloor && direction != Vector3.Zero)
            {
                var floorNormal = _body.GetFloorNormal();
                float climb = -direction.Dot(new Vector3(floorNormal.X, 0, floorNormal.Z));
                if (climb > 0)
                    speed *= Mathf.Lerp(1f, MaxClimbSlowdown, Mathf.Clamp(climb * 1.6f, 0f, 1f));
            }

            var flat = new Vector3(velocity.X, 0, velocity.Z);
            float sp = flat.Length();

            if (steep)
            {
                // it carries you down; the input only steers across it, never up
                var across = new Vector3(-steepDown.Z, 0, steepDown.X).Normalized();
                float steer = direction.Dot(across) * moveAmount;
                flat += (steepDown * _body.Gravity + across * steer * SlideSteer) * dt;
                if (flat.Length() > SteepSlideMax) flat = flat.Normalized() * SteepSlideMax;
                velocity.X = flat.X;
                velocity.Z = flat.Z;
            }
            else if (!onFloor && sp > _body.RunSpeed * 1.05f)
            {
                // Airborne above running pace means a slide launch or a wall jump is in
                // flight. Steering it must not brake it, or every launch dies in the first
                // half second and the moves are pointless. Speed bleeds back to RunSpeed on
                // its own, so this adds distance, never a new top speed.
                if (direction != Vector3.Zero)
                    flat = (flat.Normalized() + direction * AirSteer * dt).Normalized() * sp;
                sp = Mathf.MoveToward(sp, _body.RunSpeed, AirDrag * dt);
                flat = flat.Normalized() * sp;
                velocity.X = flat.X;
                velocity.Z = flat.Z;
            }
            else
            {
                // ease into the target velocity rather than snapping, so starts and stops read
                // a faster /movespeed (#1485) gets there as quickly as a normal start
                float accel = (onFloor ? 12f : 2.5f) * Mathf.Max(1f, _body.SpeedFactor);
                // along the way walked, never each axis by itself: from rest at a wall that pushed along the world's diagonal,
                // straight into a slanted wall, and the body stood there instead of sliding along it (#2871)
                var eased = flat.MoveToward(direction * speed, accel * dt);
                velocity.X = eased.X;
                velocity.Z = eased.Z;
            }
        }

        // roped (#1266): a fall is caught at the rope's length round a partner who stands
        if (!onFloor && _body.RopeHold?.Invoke(velocity, dt) is { Held: true } rope)
        {
            velocity = rope.Velocity;
            _body.FallSpeed = 0f;
        }
        _body.Velocity = velocity;
        // an open doorway: let through the building's shell to the sill, then carried across it
        var interiors = Interiors.InteriorManager.Instance;
        var before = _body.GlobalPosition;
        interiors?.BeforeMove(_body);
        _body.MoveAndSlide();
        interiors?.AfterMove(_body, before);

        // wedged in the air between steep faces (a crevice in the 1 m ground, #883): held where it
        // is, so no fall builds up, and none is owed as a landing on the way out
        if (!_body.IsOnFloor() && _body.Velocity.Y < -1f && _body.GetSlideCollisionCount() > 1 && _body.GlobalPosition.Y > before.Y - 0.005f)
        {
            _body.Velocity = _body.Velocity with { Y = 0f };
            _body.FallSpeed = 0f;
        }

        // a slide that ran into a wall has no speed left to give
        if (Sliding && MathX.FlatLength(_body.Velocity) < SlideMinSpeed * 0.5f)
            EndSlide();

        if (!_body.IsFirstPerson) _body.FaceTravel(dt, direction);
        _body.UpdateCameraFeel(dt, running, onFloor);
    }

    /// <summary>
    /// Whether the sprint is on with the key <paramref name="down"/>, and the pad's latch: set by a click, let go with the
    /// stick (<paramref name="input"/>).
    /// </summary>
    internal bool Sprints(bool down, Vector2 input)
    {
        if (down && !_sprintHeld && PlayerInput.LastDevice == InputDevice.Gamepad) _sprintLatch = true;
        _sprintHeld = down;
        if (input.LengthSquared() < 0.09f) _sprintLatch = false;   // stick let go: back to a walk
        return down || _sprintLatch;
    }

    /// <summary>Remembers the wall touched for <see cref="WallCoyoteTime"/>, on foot and in the water.</summary>
    internal void FeelWall(float dt)
    {
        _wallCoyote = Mathf.Max(0f, _wallCoyote - dt);
        // a pull-up moves the body directly, so the engine still says it is on the face it climbed
        if (_climbed) { _climbed = false; _wallCoyote = 0f; return; }
        if (!_body.IsOnWall()) return;
        var contact = _body.GetWallNormal();
        var flat = new Vector3(contact.X, 0, contact.Z);
        if (Mathf.Abs(contact.Y) > WallMaxNormalY || flat.LengthSquared() <= 0.0001f) return;
        _coyoteNormal = flat.Normalized();
        _wallCoyote = WallCoyoteTime;
    }

    /// <summary>Whether going <paramref name="direction"/> (flat, unit or zero) pushes into the wall felt last.</summary>
    private bool IntoWall(Vector3 direction) =>
        _wallCoyote > 0 && direction != Vector3.Zero && direction.Dot(-_coyoteNormal) > 0.5f;

    /// <summary>Pulls up over the wall pushed into, if it has a ledge in reach (out of the water).</summary>
    internal bool TryMantleInto(Vector3 direction, float speed) => IntoWall(direction) && TryMantle(-_coyoteNormal, speed);

    /// <summary>Up out of a slide at once, room or not: a teleport, the water or a face took the body.</summary>
    internal void DropSlide()
    {
        if (!Sliding) return;
        Sliding = false;
        _body.SetBodyHeight(FootPlayer.StandHeight);
    }

    /// <summary>A teleport: no slide, and the next one may start at once.</summary>
    internal void Teleported()
    {
        if (!Sliding) return;
        DropSlide();
        _slideCooldown = 0;
    }

    /// <summary>The pull-up is called off where it is.</summary>
    internal void DropMantle() => Mantling = false;

    /// <summary>On a face: the walls jumped off in this airtime no longer count.</summary>
    internal void ForgetWallJumps() => _wallJumps = 0;

    /// <summary>A press already used: it must not also fire a buffered jump.</summary>
    internal void SpendJump() => _jumpBuffer = 0f;

    /// <summary>Off a face with a jump of its own: no other jump is owed from the ground, a wall or an early press.</summary>
    internal void ForgetJumps() => _groundCoyote = _wallCoyote = _jumpBuffer = 0f;

    /// <summary>The floating origin moved: a pull-up in progress goes with it.</summary>
    internal void OnOriginShifted(OriginShift shift)
    {
        _mantleFrom = shift.Point(_mantleFrom);
        _mantleRise = shift.Point(_mantleRise);
        _mantleTo = shift.Point(_mantleTo);
        _mantleForward = shift.Direction(_mantleForward);
    }

    /// <summary>
    /// Whether the floor under the feet is too steep to stand on (#883), and which way is down it:
    /// the horizontal part of the facet's normal, the sine of its slope long. Both the facet and,
    /// on the terrain, the ground's slope over ±<see cref="SteepReachM"/> must be past
    /// <see cref="StandMaxDeg"/>: one steep facet in a hillside does not slide you, and neither does
    /// a cliff beside flat ground (the average alone carried a body off a cliff's top edge). Anywhere
    /// else (a roof, a rock, a prop: the feet well off the drawn ground) the facet alone.
    /// </summary>
    internal bool TooSteep(out Vector3 downhill)
    {
        var n = _body.GetFloorNormal();
        downhill = new Vector3(n.X, 0, n.Z);
        if (n.Y >= SteepNormalY) return false;
        // a deck's slopes are its stairs and ladders, built to be climbed (the shuttle's is 59°, #1493): only the floor's limit
        if (_body.Aboard) return false;
        var p = _body.GlobalPosition;
        float r = SteepReachM;
        if (_body.Terrain != null && _body.Terrain.TryGetHeight(p, out float g) && Mathf.Abs(p.Y - g) < 0.6f
            && _body.Terrain.TryGetHeight(p + new Vector3(r, 0, 0), out float east)
            && _body.Terrain.TryGetHeight(p - new Vector3(r, 0, 0), out float west)
            && _body.Terrain.TryGetHeight(p + new Vector3(0, 0, r), out float south)
            && _body.Terrain.TryGetHeight(p - new Vector3(0, 0, r), out float north))
            return new Vector3((west - east) / (2 * r), 1f, (north - south) / (2 * r)).Normalized().Y < SteepNormalY;
        return true;
    }

    /// <summary>
    /// Looks for a ledge in front: open air above it at reach height, a walkable top between
    /// <see cref="MantleMin"/> and <see cref="MantleMax"/> above the feet, and room to stand on
    /// it. Starts the pull-up when all three hold.
    /// </summary>
    internal bool TryMantle(Vector3 forward, float speed, float beyond = 0.45f)
    {
        var space = _body.Space;
        var exclude = new Godot.Collections.Array<Rid> { _body.GetRid() };
        var feet = _body.GlobalPosition;
        float reach = MantleMax + 0.25f;

        // nothing in the way at the height the hands reach over, or it is a wall, not a ledge
        var high = feet + Vector3.Up * reach;
        var over = high + forward * (FootPlayer.BodyRadius + beyond);
        if (space.IntersectRay(PhysicsRayQueryParameters3D.Create(high, over, _body.CollisionMask, exclude)).Count > 0)
            return false;

        // down onto the top
        var hit = space.IntersectRay(PhysicsRayQueryParameters3D.Create(
            over, over - Vector3.Up * (reach - MantleMin + 0.05f), _body.CollisionMask, exclude));
        if (hit.Count == 0) return false;
        var top = hit["position"].AsVector3();
        if (hit["normal"].AsVector3().Y < 0.7f) return false;   // a slope, not something to stand on
        float height = top.Y - feet.Y;
        if (height < MantleMin || height > MantleMax) return false;

        // standing room once up there
        var room = new PhysicsShapeQueryParameters3D
        {
            Shape = _body.StandProbe,
            Transform = new Transform3D(Basis.Identity, top + Vector3.Up * (FootPlayer.StandHeight * 0.5f + 0.06f)),
            CollisionMask = _body.CollisionMask,
            Exclude = exclude,
        };
        if (space.IntersectShape(room, 1).Count > 0) return false;

        // and a clear way there: the pull-up moves the body directly, so nothing else stops it.
        // Under a low ceiling (a car in a garage, a wall up to a room's ceiling) the rays above
        // start on its far side and take its top for a ledge: this sweep meets its underside.
        var rise = new Vector3(feet.X, top.Y + 0.08f, feet.Z);
        var to = top + forward * 0.3f + Vector3.Up * 0.05f;
        if (!ClearSweep(space, feet + Vector3.Up * 0.3f, rise, exclude)
            || !ClearSweep(space, rise, to, exclude))
            return false;

        Mantling = true;
        _mantleT = 0;
        _mantleForward = forward;
        _mantleFrom = feet;
        _mantleRise = rise;
        _mantleTo = to;
        _mantleExitSpeed = Mathf.Max(speed, 2.5f);
        _body.Velocity = Vector3.Zero;
        Mantled?.Invoke();
        return true;
    }

    /// <summary>
    /// Whether a standing body (radius shaved 3 cm, clear of the face it is pressed against)
    /// moves from feet at <paramref name="from"/> to feet at <paramref name="to"/> without
    /// touching anything. The start is tested on its own: a cast ignores what it starts inside.
    /// </summary>
    private bool ClearSweep(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 to,
        Godot.Collections.Array<Rid> exclude)
    {
        var sweep = new PhysicsShapeQueryParameters3D
        {
            Shape = _body.StandProbe,
            Transform = new Transform3D(Basis.Identity, from + Vector3.Up * (FootPlayer.StandHeight * 0.5f + 0.03f)),
            CollisionMask = _body.CollisionMask,
            Exclude = exclude,
        };
        if (space.IntersectShape(sweep, 1).Count > 0) return false;
        sweep.Motion = to - from;
        return space.CastMotion(sweep)[0] >= 1f;
    }

    /// <summary>
    /// The pull-up itself: straight up the face, then over the lip. Moved directly rather than
    /// through the solver: the capsule is pressed against the very wall it is climbing, which is
    /// exactly the contact MoveAndSlide exists to stop it passing.
    /// </summary>
    internal void StepMantle(float dt)
    {
        _mantleT += dt / MantleTime;
        float t = Mathf.Min(_mantleT, 1f);
        const float split = 0.6f;
        _body.GlobalPosition = t < split
            ? _mantleFrom.Lerp(_mantleRise, Smooth(t / split))
            : _mantleRise.Lerp(_mantleTo, Smooth((t - split) / (1 - split)));
        _body.Velocity = Vector3.Zero;

        if (!_body.IsFirstPerson) _body.FaceTravel(dt, _mantleForward);
        _body.UpdateCameraFeel(dt, false, false);

        if (_mantleT >= 1f)
        {
            Mantling = false;
            // up on the ledge: a jump from here is a jump off the ground, not off the face just climbed
            _climbed = true;
            _groundCoyote = GroundCoyoteTime;
            // step off the top still moving, so a mantle mid-run keeps the run going
            _body.Velocity = _mantleForward * _mantleExitSpeed;
        }

        static float Smooth(float x) => x * x * (3 - 2 * x);
    }

    /// <summary>
    /// Drops into a slide, launching at <see cref="FootPlayer.SlideSpeed"/> unless you arrived faster —
    /// a slide must never cost you speed you already had, or chaining one off a wall jump
    /// would be a downgrade.
    /// </summary>
    private void BeginSlide(ref Vector3 velocity, float flatSpeed)
    {
        Sliding = true;
        _slideTime = 0;
        SlideStarted?.Invoke();

        var flat = new Vector3(velocity.X, 0, velocity.Z);
        var dir = flatSpeed > 0.01f ? flat / flatSpeed : -_body.GlobalTransform.Basis.Z;
        float launch = Mathf.Max(flatSpeed, _body.SlideSpeed);
        velocity.X = dir.X * launch;
        velocity.Z = dir.Z * launch;

        _body.SetBodyHeight(FootPlayer.SlideHeight);
    }

    /// <summary>
    /// Stands back up. Returns false — and stays sliding — when something is in the way,
    /// which is what stops the capsule being forced through a tunnel roof or a bridge soffit.
    /// </summary>
    internal bool EndSlide()
    {
        if (!HasHeadroom()) return false;

        Sliding = false;
        _slideCooldown = SlideCooldown;
        _body.SetBodyHeight(FootPlayer.StandHeight);
        return true;
    }

    /// <summary>
    /// Tests whether a standing capsule fits where the crouched one is. The radius is shaved
    /// slightly so resting against a wall mid-slide does not read as "blocked", and the capsule
    /// is lifted off the floor: a body rests a hair inside it, which read as "no room" and left
    /// a player stuck under a box on flat ground (#3294).
    /// </summary>
    internal bool HasHeadroom()
    {
        if (_body.BodyHeight >= FootPlayer.StandHeight - 0.01f) return true;

        var query = new PhysicsShapeQueryParameters3D
        {
            Shape = _body.StandProbe,
            Transform = new Transform3D(Basis.Identity, _body.GlobalPosition + Vector3.Up * (FootPlayer.StandHeight * 0.5f + 0.06f)),
            CollisionMask = _body.CollisionMask,
            Exclude = new Godot.Collections.Array<Rid> { _body.GetRid() },
        };
        return _body.Space.IntersectShape(query, 1).Count == 0;
    }

    /// <summary>
    /// Kicks off a wall if one is being touched. Capped per airtime and refused on a wall too
    /// similar to the last one, so you cannot climb a single flat face like a ladder — but two
    /// opposing walls in a gully still chimney, which is the move worth having.
    /// </summary>
    private bool TryWallJump(ref Vector3 velocity, Vector3 lookDirection)
    {
        if (_wallJumps >= MaxWallJumps || _wallCoyote <= 0) return false;

        var away = _coyoteNormal;
        if (_lastWallNormal != Vector3.Zero && away.Dot(_lastWallNormal) > WallSimilarity) return false;

        // aim it slightly with the look/move direction, but never back into the wall
        var push = lookDirection != Vector3.Zero
            ? (away * 0.75f + lookDirection * 0.25f).Normalized()
            : away;
        if (push.Dot(away) < 0.35f) push = away;

        velocity.X = push.X * _body.WallJumpPush;
        velocity.Z = push.Z * _body.WallJumpPush;
        velocity.Y = _body.WallJumpUp;

        _wallJumps++;
        WallJumped?.Invoke();
        _lastWallNormal = away;
        _wallCoyote = 0f;  // one jump per contact — the memory must not fire twice
        _body.FallSpeed = 0f;   // the wall arrested the fall; no landing thump is owed
        return true;
    }
}
