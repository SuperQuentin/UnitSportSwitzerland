using System;
using Godot;
using UnitSport.Core;
using UnitSport.PaintArena;

namespace UnitSport.Player;

/// <summary>
/// The paint arena's body (#2408, <c>docs/notes/combat/paint-arena.md</c>): an on-foot state entered only while <see cref="PaintMode"/> is set
/// (by the arena sandbox or the check, never anywhere else), one dispatch line in <c>PhysicsStep</c> like swimming has. Standing it runs
/// and shoots (the marker is <see cref="PaintPlay"/>'s); held, the dive key turns the body into a marmot that swims in own paint
/// at 9 m/s, keeps its speed over bare ground and in the air, climbs painted walls at 6 m/s and hops over their top. Enemy paint
/// slows it. Everything acts on a <see cref="PaintIntent"/>, so a check or a bot can drive it. Numbers: <see cref="PaintTuning"/>.
/// Nothing here is replicated yet (phase 2).
/// </summary>
public partial class FootPlayer
{
    /// <summary>The paint match this body plays, or null (the whole game outside the arena).</summary>
    public PaintPlay? PaintMode { get; set; }

    private bool _pDive, _pClimb, _pInPaint, _pOnEnemy, _pJumpHeld;
    private Vector3 _pWall = Vector3.Forward;
    private float _pRegrab, _pCoyote, _pJumpBuffer, _pCamDrop, _pHop, _pRefuseCue, _pReach;
    private PaintDiveState _pDiveState;
    private float _pDiveFraction;
    private CapsuleShape3D? _pProbe;

    /// <summary>
    /// The body's state in a match as <see cref="PaintArena.PaintPose"/> packed into one int, replicated on change (#2408 phase 2): the server reads it for its
    /// dive, hit and fire rules, a remote client for what it shows of this body. 0 outside a match.
    /// </summary>
    [Export] public int PaintPoseBits { get; set; }

    /// <summary>A check's forgery: this value goes out in place of the true pose (null: the true one).</summary>
    public int? PaintPoseOverride { get; set; }

    /// <summary>One more (mod 16) each time the body goes under or comes up, 0 on entering a match: it rides in <see cref="PaintPoseBits"/> and in each fire message, so the server orders a shot with the pose (<c>PaintRules.ShotEdge</c>).</summary>
    public int PaintEdge { get; set; }

    private void PaintPublishPose(PaintPlay play)
    {
        if (play.Source.Offline) return;
        int wall = PaintRemote.WallDir(_pWall);   // 0..3: the side of its wall the body is on
        int bits = PaintPoseOverride ?? PaintArena.PaintPose.WithAim(new PaintArena.PaintPose(play.Team, _pDive, _pInPaint, _pClimb, wall, play.Firing, play.Charging, play.Vitals.Alive, play.Source.Slot, PaintEdge).Pack(),
            PaintRemote.EncodeAim(_pitch));
        if (bits != PaintPoseBits) PaintPoseBits = bits;
    }

    /// <summary>A remote body of the match the local player is in is not solid: a swimmer hidden in paint must not be found by walking into it.</summary>
    public bool PaintGhost { get; set; }

    /// <summary>
    /// What the local player's client hides of this body (#2408 phase 2, step 13), set every frame by <c>PaintManager</c> from the pose and the server's word: a swimmer hidden in paint or a
    /// splatted body is <see cref="PaintConcealed"/> (no name tag, bubble, footsteps, party marker or compass pip), an enemy's tag is never shown (<see cref="PaintTagHidden"/>), a marmot is silent.
    /// </summary>
    public bool PaintConcealed { get; set; }
    public bool PaintTagHidden { get; set; }
    public bool PaintSilent { get; set; }

    /// <summary>The view pitch of a remote body, smoothed from the pose's steps (<c>PaintRemoteViews</c>): what its arms aim by.</summary>
    public float PaintAimShown { get; set; }

    /// <summary>The team this body plays for in the match the local client is in: its own, or the pose's of a remote body (None outside a match).</summary>
    public PaintArena.PaintTeam PaintKitTeam =>
        PaintMode?.Team ?? (PaintGhost && PaintArena.PaintPose.TryUnpack(PaintPoseBits, out var pose) ? pose.Team : PaintArena.PaintTeam.None);

    /// <summary>The team kit the figure now drawn was built in (None outside a match).</summary>
    public PaintArena.PaintTeam PaintKitBuilt => _visualKit;

    /// <summary>
    /// The team kit (#2408): in a match the jersey, shorts and helmet are the team's colours (orange for A, blue for B) over whatever the player chose, so a team reads at a glance from the
    /// front and the back; the shape (triangle or disc) is on the chest and the tank (<c>PaintBodyView</c>). The figure is rebuilt once when the kit changes, and again on leaving.
    /// </summary>
    private Avatar.HumanPalette PaintKit(Avatar.HumanPalette p)
    {
        var team = PaintKitTeam;
        if (team == PaintArena.PaintTeam.None) return p;
        var c = PaintArena.PaintMeshes.TeamColour(team);
        return p with { Jersey = c, Shorts = c.Darkened(0.6f), Helmet = c.Lightened(0.35f), TopTint = c, BottomTint = c.Darkened(0.6f) };
    }

    /// <summary>The figure is in a match, so both fists close on the marker (own or another's).</summary>
    private bool PaintFist => PaintMode != null || (PaintGhost && PaintKitTeam != PaintArena.PaintTeam.None);

    /// <summary>The marker is up in this body's hands (alive, not diving) and the pitch its arms aim by: the own view's, or the remote pose's.</summary>
    private bool PaintHolding(out float pitch)
    {
        pitch = _pitch;
        if (PaintMode is { } p) return !_pDive && p.Vitals.Alive;
        if (!PaintGhost || !PaintArena.PaintPose.TryUnpack(PaintPoseBits, out var pose) || pose.Team == PaintArena.PaintTeam.None) return false;
        pitch = PaintAimShown;
        return pose.Alive && !pose.Dive;
    }

    /// <summary>
    /// Leaves the match (#2408 phase 2): the body is the walking game's again, standing, with no dive, no climb and its capsule back. The pictures are
    /// <see cref="PaintPlay"/>'s and go with it.
    /// </summary>
    public void PaintLeave()
    {
        if (_pDive) PaintLeaveDive();
        _pClimb = _pInPaint = _pOnEnemy = false;
        _pDiveState = default;
        _pCamDrop = _pCamClimb = _pCamArm = 0f;
        PaintMode = null;
        PaintEdge = 0;
        PaintPoseBits = 0;
        PaintPoseOverride = null;
    }

    /// <summary>Diving: a marmot (in paint hidden, off it small and slow).</summary>
    public bool PaintDiving => _pDive;
    /// <summary>On a painted wall.</summary>
    public bool PaintClimbing => _pClimb;
    /// <summary>Own paint under the body (floor) or on the wall it climbs.</summary>
    public bool PaintInPaint => _pInPaint;
    /// <summary>The floor under the body is the other team's paint.</summary>
    public bool PaintOnEnemy => _pOnEnemy;
    /// <summary>The wall's outward normal while climbing (arena-local).</summary>
    public Vector3 PaintWall => _pWall;
    /// <summary>The velocity in the arena's own axes (a turned arena, a body at any yaw: the same numbers).</summary>
    public Vector3 PaintVelocity => PaintB.Transposed() * Velocity;
    /// <summary>How far the swimming state has eased in (0 a bare marmot, 1 a swimmer): speed and the pictures follow it.</summary>
    public float PaintSwimBlend => _pDiveState.Blend;
    /// <summary>The share of own paint in the disc under the feet while the dive key is held or diving, for a check and the HUD.</summary>
    public float PaintDiveFraction => _pDiveFraction;

    /// <summary>
    /// The arena's turn into the world (#2408 phase 2: the arena stands at any yaw in a peer's world, so every direction of the match is arena-local and
    /// converted here). Identity outside a match. Only a turn about up: the origin shift keeps the arena's up exact.
    /// </summary>
    private Basis PaintB => PaintMode is { } p ? p.Arena.GlobalBasis : Basis.Identity;

    /// <summary>The world yaw of the arena's forward.</summary>
    private float PaintYaw
    {
        get { var f = PaintB * Vector3.Forward; return MathF.Atan2(-f.X, -f.Z); }
    }

    /// <summary>Puts the body down (feet) at a world position facing the arena-local <paramref name="yaw"/>, still, standing (spawn, respawn, reset).</summary>
    public void PaintPlace(Vector3 at, float yaw)
    {
        yaw += PaintYaw;
        GlobalPosition = at;
        Velocity = Vector3.Zero;
        _viewYaw = yaw;
        Rotation = new Vector3(0, yaw, 0);
        _pitch = 0f;
        _pClimb = false;
        if (_pDive) PaintLeaveDive();
        _pDiveState = default;
        _pJumpBuffer = _pCoyote = _pHop = 0f;
    }

    /// <summary>
    /// Enters the arena (#2408 phase 2): puts the body down at a world position facing the arena-local yaw with the placement pass done, so it never waits for
    /// terrain under an arena that stands in the sky (the void rescue is off while <see cref="PaintMode"/> is set).
    /// </summary>
    public void PaintEnter(Vector3 at, float yaw)
    {
        _placed = true;
        _fallSpeed = 0f;
        PaintPlace(at, yaw);
    }

    /// <summary>The view yaw (arena-local, what the intent is relative to) and pitch: the keys and the pad turn them.</summary>
    public (float Yaw, float Pitch) PaintView => (_viewYaw - PaintYaw, _pitch);

    /// <summary>The body's facing, arena-local (what a check compares with <see cref="PaintView"/>).</summary>
    public float PaintBodyYaw => Rotation.Y - PaintYaw;

    /// <summary>
    /// The cross-hair's ray of this instant (arena-local): from the lens (as the camera places it from the view yaw and pitch now, not from the last rendered frame), advanced to the
    /// body's depth, along the view. An intent from a check or a bot (no camera) aims from the body along its look.
    /// </summary>
    public (Vector3 Origin, Vector3 Dir) PaintAimRay(PaintIntent intent)
    {
        var arena = PaintMode!.Arena;
        var pivot = GlobalPosition + Vector3.Up * (_pDive ? 0.4f : 1.45f);
        // VR: the shot leaves the hand that holds the marker, along it (the gun's own rule, #460)
        if (PaintMode?.Controls == null && XR.XrSession.ItemHand is { } hand)
            return (arena.ToLocal(hand.Origin), PaintB.Transposed() * -hand.Basis.Z);
        // a person aims with the cross-hair, the camera's ray; an intent from a check or a bot aims from the body along its look
        if ((PaintMode?.Controls == null || PaintMode.ForceCameraAim) && _camera != null && _camera.IsInsideTree() && _thirdPerson && DisplayServer.GetName() != "headless")
        {
            var view = PaintViewBasis();
            var lens = PaintLens(PaintCameraPivotNow(), view, _pLensOffset, _pLensDistance, _armBlend);
            var dir = -view.Z;
            float t = Mathf.Max(0f, (pivot - lens).Dot(dir));
            return (arena.ToLocal(lens + dir * t), PaintB.Transposed() * dir);
        }
        return (arena.ToLocal(pivot), intent.Look);
    }

    /// <summary>The camera's orientation from the view now (yaw, pitch, recoil, the climb's tilt): the one the lens is placed with and the shots are aimed along.</summary>
    private Basis PaintViewBasis() => new Basis(Vector3.Up, _viewYaw) * new Basis(Vector3.Right, _pitch + _punch + PaintCameraPitch);

    /// <summary>The lens: the pivot, moved the shoulder's offset sideways and the arm's length back along the view, by the share the arm has not been pulled in.</summary>
    private static Vector3 PaintLens(Vector3 pivot, Basis view, float sideOffset, float distance, float armBlend) =>
        pivot + (view.X * sideOffset + view.Z * distance) * armBlend;

    // the offset and arm the camera used last (kept for the aim ray, which must place the lens the same way between two frames)
    private float _pLensOffset, _pLensDistance;
    /// <summary>Backed against a wall the arm is pulled in to the head: the figure then shows as a shadow only (the lens would sit in its head), with a margin so it never flickers.</summary>
    private bool _pLensInBody;
    private void PaintLensClose(Vector3 lens) =>
        _pLensInBody = PaintMode != null && !_pDive && (lens - (GlobalPosition + Vector3.Up * 1.5f)).Length() < (_pLensInBody ? 0.85f : 0.65f);

    private void PaintLensKeep(float sideOffset, float distance) { _pLensOffset = sideOffset; _pLensDistance = distance; }

    /// <summary>The camera's pivot with the body where it is now (the pivot's own height is the camera's eased one).</summary>
    private Vector3 PaintCameraPivotNow() => new Vector3(GlobalPosition.X, float.IsNaN(_pivotY) ? GlobalPosition.Y + PaintTuning.CameraHeight : _pivotY, GlobalPosition.Z) + PaintCameraPivot;

    /// <summary>One step of the arena body. False (and nothing done) outside a paint match.</summary>
    private bool PaintPhysics(float dt, bool onFloor)
    {
        if (PaintMode is not { } play) return false;
        var intent = play.Begin(dt);
        PaintPublishPose(play);
        if (!play.Vitals.Alive)
        {
            // splatted: the burst is the picture; the body waits for its respawn
            Velocity = Vector3.Zero;
            if (_pDive) PaintLeaveDive();
            _pClimb = false;
            play.End(dt, intent);
            return true;
        }
        var turn = PaintB;
        var unturn = turn.Transposed();
        float ay = PaintYaw;
        if (play.Controls != null) { _viewYaw = intent.Yaw + ay; _pitch = intent.Pitch; }

        var arena = play.Arena;
        var grid = arena.Grid;
        var local = arena.ToLocal(GlobalPosition);
        var team = play.Team;
        var enemyTeam = team == PaintTeam.A ? PaintTeam.B : PaintTeam.A;
        var under = grid.Near(local + Vector3.Up * 0.08f, Vector3.Up, 0.3f, out _);
        bool ownFloor = under == team, enemyFloor = under == enemyTeam;
        _pOnEnemy = enemyFloor;
        var wish = intent.Wish;
        float amount = Mathf.Min(wish.Length(), 1f);
        var wishDir = amount > 0.01f ? wish / amount : Vector3.Zero;

        // ---- dive and pop up ---------------------------------------------------------------------------------
        // going under needs a share of own paint over a small disc under the feet, staying under needs less (a wall counts as full)
        bool wantDive = intent.Dive;   // PaintPlay.Begin already held it back for a shot (PaintShootDive); a plain dive cancels a charge, for free
        _pDiveFraction = _pClimb ? 1f : wantDive || _pDive ? PaintDiveRules.OwnFraction(grid, local, team) : 0f;
        var diveEvent = PaintDiveRules.Step(ref _pDiveState, _pDiveFraction, wantDive, dt);
        _pRefuseCue = Mathf.Max(0f, _pRefuseCue - dt);
        if (!_pDive)
        {
            if (_pDiveState.Submerged) PaintEnterDive(play);
            else if (diveEvent == PaintDiveEvent.Refused && _pRefuseCue <= 0f)
            {
                _pRefuseCue = PaintTuning.DiveRefuseCue;
                play.OnBody(PaintBodyEvent.Refuse);   // too little paint: a cue, no marmot
            }
        }
        else if (!wantDive) PaintTryPop(play);
        else if (!_pClimb && onFloor && enemyFloor) PaintTryPop(play);   // no diving in enemy paint
        _pRegrab = Mathf.Max(0f, _pRegrab - dt);
        _pHop = Mathf.Max(0f, _pHop - dt);
        _pReach = Mathf.Max(0f, _pReach - dt);

        var v = unturn * Velocity;
        bool jumpPressed = intent.Jump && !_pJumpHeld;
        _pJumpHeld = intent.Jump;
        _pJumpBuffer = jumpPressed ? 0.12f : Mathf.Max(0f, _pJumpBuffer - dt);

        // ---- on a wall ---------------------------------------------------------------------------------------
        bool wasClimbing = _pClimb;
        // a jump at a painted wall while diving grabs it with a small boost up (the first press is a jump, not a kick-off)
        if (!_pClimb && _pDive && jumpPressed && PaintTryJumpGrab(play, local, wishDir, amount, intent.Yaw))
        {
            _pJumpBuffer = 0f;
            jumpPressed = false;
            _pHop = PaintTuning.ClimbHopSeconds;
            play.OnBody(PaintBodyEvent.Hop);
        }
        if (_pClimb && !PaintClimbStep(play, ref v, intent, local, wishDir, amount, dt, jumpPressed))
            _pClimb = false;
        else if (!_pClimb && _pDive && PaintTryGrab(play, local, wishDir, amount)) { _pInPaint = true; }

        if (_pClimb)
        {
            _pInPaint = true;
            Velocity = turn * v;
            MoveAndSlide();
            PaintFace(dt, play, intent, unturn * Velocity);
            play.End(dt, intent);
            return true;
        }

        // ---- ground and air ----------------------------------------------------------------------------------
        if (wasClimbing) onFloor = false;   // a hop or a drop off the wall: in the air whatever the last step said
        _pInPaint = _pDive && _pDiveState.Submerged && _pDiveFraction >= PaintTuning.DiveStayFraction && (onFloor || _pCoyote > 0f);   // hidden only over paint (a gap forgiven by the grace shows the marmot)
        var flat = new Vector3(v.X, 0, v.Z);
        float speed = flat.Length();
        if (onFloor)
        {
            if (_pDive)
            {
                // a swimmer in own paint runs at 9 m/s; bare, a marmot walks at 2 m/s and gives up the speed it arrived with, steering on
                // the way. Between the two the speed eases with the dive's blend, never a step when one cell of paint is missing
                var swim = flat.MoveToward(wish * PaintTuning.SwimSpeed, PaintTuning.SwimAccel * dt);
                var bare = flat.MoveToward(wish * PaintTuning.MarmotBareSpeed, PaintTuning.MarmotBareAccel * dt);
                if (speed > PaintTuning.MarmotBareSpeed + 0.05f)
                {
                    float keep = Mathf.Max(PaintTuning.MarmotBareSpeed, speed - PaintTuning.MarmotBareDecel * dt);
                    var dir = amount > 0.05f ? (flat / speed + wishDir * Mathf.Min(1f, 2.5f * dt)).Normalized() : flat / speed;
                    bare = dir * keep;
                }
                float blend = _pDiveState.Blend;
                flat = blend >= 1f ? swim : blend <= 0f ? bare : bare.Lerp(swim, blend);
            }
            else
            {
                float cap = enemyFloor ? PaintTuning.EnemyPaintSpeed : intent.Charge ? PaintTuning.ChargeWalkSpeed : intent.Fire ? PaintTuning.RunSpeedFiring : PaintTuning.RunSpeed;
                if (speed > cap + 0.05f && play.ShootingFromDive)
                {
                    // popped out of a swim to shoot: the speed eases down to the run, steering on, never a sudden stop
                    var dir = amount > 0.05f ? (flat / speed + wishDir * Mathf.Min(1f, 2.5f * dt)).Normalized() : flat / speed;
                    flat = dir * Mathf.Max(cap, speed - PaintTuning.ShootPopDecel * dt);
                }
                else if (speed > cap + 0.05f && amount < 0.05f) flat = flat.MoveToward(Vector3.Zero, PaintTuning.WalkAccel * dt);
                else flat = flat.MoveToward(wish * cap, PaintTuning.WalkAccel * dt);
            }
        }
        else if (amount > 0.05f)
        {
            // in the air: steer, never gain speed past what it has (a leap keeps what it left with)
            float cap = Mathf.Max(speed, _pDive ? PaintTuning.MarmotBareSpeed : intent.Fire ? PaintTuning.RunSpeedFiring : PaintTuning.RunSpeed);
            flat += wish * ((_pDive ? PaintTuning.AirAccelSwim : PaintTuning.AirAccel) * dt);
            if (flat.Length() > cap) flat = flat.Normalized() * cap;
        }
        v.X = flat.X;
        v.Z = flat.Z;

        // ---- jump and gravity --------------------------------------------------------------------------------
        _pCoyote = onFloor ? 0.1f : Mathf.Max(0f, _pCoyote - dt);
        if (_pJumpBuffer > 0f && _pCoyote > 0f)
        {
            v.Y = enemyFloor ? PaintTuning.JumpEnemy : _pDive ? PaintTuning.JumpLeap : PaintTuning.JumpStand;
            _pCoyote = _pJumpBuffer = 0f;
            play.OnBody(PaintBodyEvent.Jump);
        }
        else if (onFloor) v.Y = Mathf.Min(v.Y, -1f);
        else v.Y -= PaintTuning.Gravity * dt;
        Velocity = turn * v;
        MoveAndSlide();
        PaintFace(dt, play, intent, unturn * Velocity);
        play.End(dt, intent);
        return true;
    }

    // ---- dive ------------------------------------------------------------------------------------------------

    private void PaintEnterDive(PaintPlay play)
    {
        if (!_pDive) PaintEdge = (PaintEdge + 1) & 15;
        _pDive = true;
        _sliding = false;
        _capsule.Radius = PaintTuning.MarmotRadius;
        SetBodyHeight(PaintTuning.MarmotHeight);
        play.OnBody(PaintBodyEvent.Dive);
    }

    /// <summary>Stands up if there is room above (a marmot under a low ceiling stays a marmot).</summary>
    private void PaintTryPop(PaintPlay play)
    {
        _pProbe ??= new CapsuleShape3D { Radius = 0.2f, Height = StandHeight };
        var query = new PhysicsShapeQueryParameters3D
        {
            Shape = _pProbe,
            Transform = new Transform3D(Basis.Identity, GlobalPosition + Vector3.Up * (StandHeight * 0.5f + 0.03f)),
            CollisionMask = CollisionMask,
            Exclude = new Godot.Collections.Array<Rid> { GetRid() },
        };
        if (Space.IntersectShape(query, 1).Count > 0) return;
        PaintLeaveDive();
        play.OnBody(PaintBodyEvent.Pop);
    }

    private void PaintLeaveDive()
    {
        if (_pDive) PaintEdge = (PaintEdge + 1) & 15;
        _pDive = _pClimb = _pInPaint = false;
        _pDiveState.Submerged = false;
        _pDiveState.Grace = 0f;
        _capsule.Radius = BodyRadius;
        SetBodyHeight(StandHeight);
    }

    // ---- walls -----------------------------------------------------------------------------------------------

    /// <summary>Swimming into a wall of own paint: the grab. The ray is the arena's own (pure), the paint is read with <c>Near</c>.</summary>
    private bool PaintTryGrab(PaintPlay play, Vector3 local, Vector3 wishDir, float amount, float reach = PaintTuning.WallGrabReach, bool quiet = false)
    {
        if (_pRegrab > 0f || amount < 0.3f) return false;
        var from = local + Vector3.Up * (PaintTuning.MarmotHeight * 0.5f);
        if (!play.Arena.Layout.Raycast(from, from + wishDir * (PaintTuning.MarmotRadius + reach), out var hit, out var n, out _)) return false;
        if (Mathf.Abs(n.Y) > 0.2f || wishDir.Dot(-n) < 0.35f) return false;
        if (play.Arena.Grid.Near(hit + n * 0.05f, n, 0.12f, out _) != play.Team) return false;
        _pClimb = true;
        _pWall = n;
        Velocity = Velocity with { Y = Mathf.Max(Velocity.Y, 0f) };
        if (!quiet) play.OnBody(PaintBodyEvent.Grab);
        return true;
    }

    /// <summary>A jump while diving: the wall ahead along the move, or along the view when standing still, within <see cref="PaintTuning.JumpGrabReach"/>.</summary>
    private bool PaintTryJumpGrab(PaintPlay play, Vector3 local, Vector3 wishDir, float amount, float yaw)
    {
        var view = new Basis(Vector3.Up, yaw) * Vector3.Forward;
        bool grabbed = amount >= 0.3f && PaintTryGrab(play, local, wishDir, 1f, PaintTuning.JumpGrabReach, quiet: true)
            || PaintTryGrab(play, local, view, 1f, PaintTuning.JumpGrabReach, quiet: true);
        if (grabbed) _pReach = PaintTuning.JumpGrabPullSeconds;   // the wall may be a body-length off: pulled in to it while the boost lifts
        return grabbed;
    }

    /// <summary>
    /// One tick on the wall: finds it again (it can turn at a corner), checks the paint under the body, steers up and sideways, and at
    /// the top hops over keeping the speed. False when the climb is over (no paint, no wall, the floor, a jump off).
    /// </summary>
    private bool PaintClimbStep(PaintPlay play, ref Vector3 v, PaintIntent intent, Vector3 local, Vector3 wishDir, float amount, float dt, bool jumpPressed)
    {
        var layout = play.Arena.Layout;
        var centre = local + Vector3.Up * (PaintTuning.MarmotHeight * 0.5f);
        var n = _pWall;
        bool found = layout.Raycast(centre + n * 0.12f, centre - n * 0.7f, out var hit, out var wn, out _) && Mathf.Abs(wn.Y) <= 0.2f;
        if (!found && _pReach > 0f)
        {
            v = v.MoveToward(-n * PaintTuning.JumpGrabPull + Vector3.Up * PaintTuning.ClimbHopBoost, PaintTuning.ClimbAccel * 2f * dt);
            return true;
        }
        if (!found)
        {
            // no wall at the body's centre: just over its top (a hop), or no wall at all (let go)
            var low = centre - Vector3.Up * 0.3f;
            bool top = layout.Raycast(low + n * 0.12f, low - n * 0.7f, out _, out var tn, out _) && Mathf.Abs(tn.Y) <= 0.2f && intent.Move.Y < 0.5f;
            _pRegrab = PaintTuning.RegrabDelay;
            if (!top) return false;
            var tangent0 = Vector3.Up.Cross(n).Normalized();
            float along0 = wishDir.Dot(tangent0) * amount;
            v = tangent0 * along0 * PaintTuning.ClimbSpeed * 0.6f - n * PaintTuning.LipHopOut + Vector3.Up * Mathf.Max(v.Y * 0.6f, PaintTuning.LipHopUp);
            Velocity = PaintB * v;
            play.OnBody(PaintBodyEvent.Lip);
            return false;
        }
        _pWall = n = wn;
        if (play.Arena.Grid.Near(hit + n * 0.05f, n, 0.12f, out _) != play.Team)
        {
            _pRegrab = PaintTuning.RegrabDelay;
            v += n * 1.5f;   // the paint under you is gone: you drop away from the wall
            return false;
        }
        if ((jumpPressed || _pJumpBuffer > 0f) && !(amount > 0.3f && wishDir.Dot(n) > PaintTuning.KickOffPull))
        {
            // a jump pushing on (or standing still): a hop up the wall, never a detach
            _pHop = PaintTuning.ClimbHopSeconds;
            _pJumpBuffer = 0f;
            play.OnBody(PaintBodyEvent.Hop);
        }
        else if (jumpPressed || _pJumpBuffer > 0f)
        {
            // pulling away from the wall: off it, a leap away and up
            v = n * 5.5f + Vector3.Up * PaintTuning.JumpLeap + Vector3.Up.Cross(n).Normalized() * (wishDir.Dot(Vector3.Up.Cross(n)) * amount * 3f);
            _pRegrab = PaintTuning.RegrabDelay;
            _pJumpBuffer = 0f;
            play.OnBody(PaintBodyEvent.Jump);
            return false;
        }

        var tangent = Vector3.Up.Cross(n).Normalized();
        var fwd = new Basis(Vector3.Up, intent.Yaw) * Vector3.Forward;
        float facing = Mathf.Clamp(fwd.Dot(-n) * 2f, 0f, 1f);
        float up = Mathf.Clamp(-intent.Move.Y * facing + wishDir.Dot(-n) * amount * (1f - facing), -1f, 1f);
        float along = Mathf.Clamp(wishDir.Dot(tangent) * amount, -1f, 1f);
        var target = tangent * (along * PaintTuning.ClimbSpeed) + Vector3.Up * (up * PaintTuning.ClimbSpeed + (_pHop > 0f ? PaintTuning.ClimbHopBoost : 0f)) - n * 1.6f;
        if (IsOnFloor() && target.Y <= 0.1f) return false;   // walked back down to the floor
        v = v.MoveToward(target, PaintTuning.ClimbAccel * dt);
        return true;
    }

    // ---- facing and the camera ------------------------------------------------------------------------------

    /// <summary>
    /// Standing, the body always faces the view, at once (the gun points where the cross-hair does whatever the feet do: it strafes and backpedals);
    /// a marmot turns toward its travel, a climber to its wall.
    /// </summary>
    private void PaintFace(float dt, PaintPlay play, PaintIntent intent, Vector3 velocity)
    {
        float ay = PaintYaw;   // the velocity and the wall are arena-local
        if (_pClimb) { Rotation = new Vector3(0, Mathf.LerpAngle(Rotation.Y, Mathf.Atan2(_pWall.X, _pWall.Z) + ay, MathX.Damp(14f, dt)), 0); return; }
        if (!_pDive) { Rotation = new Vector3(0, _viewYaw, 0); return; }
        float want = MathX.FlatLength(velocity) > 0.6f ? Mathf.Atan2(-velocity.X, -velocity.Z) + ay : Rotation.Y;
        Rotation = new Vector3(0, Mathf.LerpAngle(Rotation.Y, want, MathX.Damp(16f, dt)), 0);
    }

    /// <summary>The render frame's share of facing the view (the keys and the mouse turn the view between two physics ticks): standing and alive, the body turns with the view at once.</summary>
    private void PaintFaceFrame()
    {
        if (PaintMode is { } p && !_pDive && !_pClimb && p.Vitals.Alive) Rotation = new Vector3(0, _viewYaw, 0);
    }

    /// <summary>Moving against where the body faces (backpedalling): the legs' cycle runs backwards.</summary>
    private bool PaintBackpedal()
    {
        if (PaintMode == null || _pDive) return false;
        var fwd = new Vector3(-Mathf.Sin(Rotation.Y), 0f, -Mathf.Cos(Rotation.Y));
        return Velocity.Dot(fwd) < -0.3f * MathX.FlatLength(Velocity) && MathX.FlatLength(Velocity) > 0.5f;
    }

    private float _pCamClimb, _pCamArm, _pCamDt, _pCamDive;

    /// <summary>The third-person camera's pivot sinks while a marmot (eased), so the view is at its height; it rises again while climbing. Standing it is at <see cref="PaintTuning.CameraHeight"/>.</summary>
    private float PaintCameraDrop(float dt)
    {
        bool on = PaintMode != null;
        _pCamDt = dt;
        _pCamClimb = Mathf.Lerp(_pCamClimb, on && _pClimb ? 1f : 0f, MathX.Damp(3.2f, dt));
        _pCamDive = Mathf.Lerp(_pCamDive, on && _pDive ? 1f : 0f, MathX.Damp(5f, dt));
        float rise = on ? PaintTuning.CameraHeight - ShoulderHeight : 0f;
        float target = !on ? 0f : Mathf.Lerp(-rise, Mathf.Lerp(0.7f, -0.1f, _pCamClimb), _pCamDive);
        _pCamDrop = Mathf.Lerp(_pCamDrop, target, MathX.Damp(7f, dt));
        return _pCamDrop;
    }

    // While climbing the camera backs off the wall: out along its normal (the pivot would otherwise sit a body's width
    // from it), a longer arm, a little looking down, all eased by one blend that rises on the grab and falls over the lip.
    // The arm still shortens at cover behind (ArmReach, snap in and ease out), so nothing pops.
    private Vector3 PaintCameraPivot => _pCamClimb > 0.001f ? PaintB * _pWall * (0.9f * _pCamClimb) : Vector3.Zero;
    // looking down with room behind; with cover close behind (a short arm) it looks up instead, to show the wall's top edge
    private float PaintCameraPitch => _pCamClimb * Mathf.Lerp(0.32f, -0.22f, Mathf.Clamp((DebugArm.Blend * _pCamArm - 1.5f) / 2f, 0f, 1f));
    // In the arena the camera is fixed (#2408 tuning): a shoulder camera rigid to the view (the same arm whatever the speed), no zoom (the player's
    // own zoom is never read nor written there, so it is as they left it). Standing it is close; diving and climbing back off, eased.
    private float PaintCameraArm(float distance)
    {
        if (PaintMode == null) { _pCamArm = 0f; return distance; }
        float target = Mathf.Lerp(Mathf.Lerp(PaintTuning.CameraArm, PaintTuning.CameraArmDive, _pCamDive), PaintTuning.CameraArmClimb, _pCamClimb);
        _pCamArm = _pCamArm <= 0f ? target : Mathf.Lerp(_pCamArm, target, MathX.Damp(5f, _pCamDt));
        return _pCamArm;
    }

    /// <summary>The lens' offset off the body toward the shoulder side: the figure stands left of the cross-hair, cut off at the hips; wider as a marmot.</summary>
    private float PaintCameraShoulder(float offset) => PaintMode == null ? offset : Mathf.Lerp(PaintTuning.CameraShoulder, PaintTuning.CameraShoulderDive, _pCamDive);

    /// <summary>The figure's arms while the marker is up: both hands on it at the ready, whatever the figure does (#2408 tuning).</summary>
    private Avatar.ItemArmPose? PaintArmPose() => PaintHolding(out _) ? Avatar.ItemArmPose.TwoHandReady : null;

    /// <summary>The fists' real centres against the marker's sockets in the figure's current pose (the check's proof that both palms hold it), or null.</summary>
    public (float Miss, Vector3 Right, Vector3 Left)? PaintFistReport()
    {
        if (PaintGripArms() is not { } grip) return null;
        var (r, l) = Avatar.HumanMeshBuilder.FistCentres(Anim.X, _stridePhase, PoseKind == PoseAir ? Avatar.HumanPose.Running : null, grip);
        return (MathF.Max((r - grip.Right).Length(), (l - grip.Left).Length()), r, l);
    }

    /// <summary>
    /// Where both fists must be while the marker is up (#2408), from the view's pitch alone (what every peer has): the marker's two sockets in the figure's frame
    /// (<c>PaintGrip</c>), rounded to 5 mm so a still aim re-poses nothing. Null off the arena, diving or splatted.
    /// </summary>
    private Avatar.HumanMeshBuilder.GripArms? PaintGripArms()
    {
        if (!PaintHolding(out float pitch)) return null;
        var (grip, fore) = PaintArena.PaintGrip.Sockets(pitch);
        return new Avatar.HumanMeshBuilder.GripArms(PaintArena.PaintGrip.Snap(grip), PaintArena.PaintGrip.Snap(fore));
    }
}
