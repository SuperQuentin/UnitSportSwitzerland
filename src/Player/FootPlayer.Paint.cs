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
    private float _pRegrab, _pCoyote, _pJumpBuffer, _pCamDrop;
    private CapsuleShape3D? _pProbe;

    /// <summary>Diving: a marmot (in paint hidden, off it small and slow).</summary>
    public bool PaintDiving => _pDive;
    /// <summary>On a painted wall.</summary>
    public bool PaintClimbing => _pClimb;
    /// <summary>Own paint under the body (floor) or on the wall it climbs.</summary>
    public bool PaintInPaint => _pInPaint;
    /// <summary>The floor under the body is the other team's paint.</summary>
    public bool PaintOnEnemy => _pOnEnemy;
    /// <summary>The wall's outward normal while climbing (arena-local, the arena is not turned).</summary>
    public Vector3 PaintWall => _pWall;

    /// <summary>Puts the body down (feet) at a world position facing <paramref name="yaw"/>, still, standing (spawn, respawn, reset).</summary>
    public void PaintPlace(Vector3 at, float yaw)
    {
        GlobalPosition = at;
        Velocity = Vector3.Zero;
        _viewYaw = yaw;
        Rotation = new Vector3(0, yaw, 0);
        _pitch = 0f;
        _pClimb = false;
        if (_pDive) PaintLeaveDive();
        _pJumpBuffer = _pCoyote = 0f;
    }

    /// <summary>The view yaw (what the intent is relative to) and pitch: the keys and the pad turn them.</summary>
    public (float Yaw, float Pitch) PaintView => (_viewYaw, _pitch);

    /// <summary>The camera's ray for aiming: from the lens to where the cross-hair points, starting level with the player.</summary>
    public (Vector3 Origin, Vector3 Dir) PaintAimRay(PaintIntent intent)
    {
        var pivot = GlobalPosition + Vector3.Up * (_pDive ? 0.4f : 1.45f);
        // a person aims with the cross-hair, the camera's ray; an intent from a check or a bot aims from the body along its look
        if (PaintMode?.Controls == null && _camera != null && _camera.IsInsideTree() && _thirdPerson && DisplayServer.GetName() != "headless")
        {
            var dir = -_camera.GlobalBasis.Z;
            float t = Mathf.Max(0f, (pivot - _camera.GlobalPosition).Dot(dir));
            return (_camera.GlobalPosition + dir * t, dir);
        }
        return (pivot, intent.Look);
    }

    /// <summary>One step of the arena body. False (and nothing done) outside a paint match.</summary>
    private bool PaintPhysics(float dt, bool onFloor)
    {
        if (PaintMode is not { } play) return false;
        var intent = play.Begin(dt);
        if (!play.Vitals.Alive)
        {
            // splatted: the burst is the picture; the body waits for its respawn
            Velocity = Vector3.Zero;
            if (_pDive) PaintLeaveDive();
            _pClimb = false;
            play.End(dt, intent);
            return true;
        }
        if (play.Controls != null) { _viewYaw = intent.Yaw; _pitch = intent.Pitch; }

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
        bool wantDive = intent.Dive;
        if (!_pDive)
        {
            if (wantDive && !(onFloor && enemyFloor)) PaintEnterDive(play);
        }
        else if (!wantDive) PaintTryPop(play);
        else if (!_pClimb && onFloor && enemyFloor) PaintTryPop(play);   // no diving in enemy paint
        _pRegrab = Mathf.Max(0f, _pRegrab - dt);

        var v = Velocity;
        bool jumpPressed = intent.Jump && !_pJumpHeld;
        _pJumpHeld = intent.Jump;
        _pJumpBuffer = jumpPressed ? 0.12f : Mathf.Max(0f, _pJumpBuffer - dt);

        // ---- on a wall ---------------------------------------------------------------------------------------
        bool wasClimbing = _pClimb;
        if (_pClimb && !PaintClimbStep(play, ref v, intent, local, wishDir, amount, dt, jumpPressed))
            _pClimb = false;
        else if (!_pClimb && _pDive && PaintTryGrab(play, local, wishDir, amount)) { _pInPaint = true; }

        if (_pClimb)
        {
            _pInPaint = true;
            Velocity = v;
            MoveAndSlide();
            PaintFace(dt, play, intent, Velocity);
            play.End(dt, intent);
            return true;
        }

        // ---- ground and air ----------------------------------------------------------------------------------
        if (wasClimbing) onFloor = false;   // a hop or a drop off the wall: in the air whatever the last step said
        _pInPaint = _pDive && ownFloor;
        var flat = new Vector3(v.X, 0, v.Z);
        float speed = flat.Length();
        if (onFloor)
        {
            if (_pDive && ownFloor) flat = flat.MoveToward(wish * PaintTuning.SwimSpeed, PaintTuning.SwimAccel * dt);
            else if (_pDive)
            {
                // bare ground: a marmot walks at 2 m/s and gives up the speed it arrived with, steering on the way
                var target = wish * PaintTuning.MarmotBareSpeed;
                if (speed > PaintTuning.MarmotBareSpeed + 0.05f)
                {
                    float keep = Mathf.Max(PaintTuning.MarmotBareSpeed, speed - PaintTuning.MarmotBareDecel * dt);
                    var dir = amount > 0.05f ? (flat / speed + wishDir * Mathf.Min(1f, 2.5f * dt)).Normalized() : flat / speed;
                    flat = dir * keep;
                }
                else flat = flat.MoveToward(target, 25f * dt);
            }
            else
            {
                float cap = enemyFloor ? PaintTuning.EnemyPaintSpeed : intent.Fire ? PaintTuning.RunSpeedFiring : PaintTuning.RunSpeed;
                if (speed > cap + 0.05f && amount < 0.05f) flat = flat.MoveToward(Vector3.Zero, PaintTuning.WalkAccel * dt);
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
        Velocity = v;
        MoveAndSlide();
        PaintFace(dt, play, intent, Velocity);
        play.End(dt, intent);
        return true;
    }

    // ---- dive ------------------------------------------------------------------------------------------------

    private void PaintEnterDive(PaintPlay play)
    {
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
        _pDive = _pClimb = _pInPaint = false;
        _capsule.Radius = BodyRadius;
        SetBodyHeight(StandHeight);
    }

    // ---- walls -----------------------------------------------------------------------------------------------

    /// <summary>Swimming into a wall of own paint: the grab. The ray is the arena's own (pure), the paint is read with <c>Near</c>.</summary>
    private bool PaintTryGrab(PaintPlay play, Vector3 local, Vector3 wishDir, float amount)
    {
        if (_pRegrab > 0f || amount < 0.3f) return false;
        var from = local + Vector3.Up * (PaintTuning.MarmotHeight * 0.5f);
        if (!play.Arena.Layout.Raycast(from, from + wishDir * (PaintTuning.MarmotRadius + PaintTuning.WallGrabReach), out var hit, out var n, out _)) return false;
        if (Mathf.Abs(n.Y) > 0.2f || wishDir.Dot(-n) < 0.35f) return false;
        if (play.Arena.Grid.Near(hit + n * 0.05f, n, 0.12f, out _) != play.Team) return false;
        _pClimb = true;
        _pWall = n;
        Velocity = Velocity with { Y = Mathf.Max(Velocity.Y, 0f) };
        play.OnBody(PaintBodyEvent.Grab);
        return true;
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
            Velocity = v;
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
        if (jumpPressed || _pJumpBuffer > 0f)
        {
            // off the wall: a leap away and up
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
        var target = tangent * (along * PaintTuning.ClimbSpeed) + Vector3.Up * (up * PaintTuning.ClimbSpeed) - n * 1.6f;
        if (IsOnFloor() && target.Y <= 0.1f) return false;   // walked back down to the floor
        v = v.MoveToward(target, PaintTuning.ClimbAccel * dt);
        return true;
    }

    // ---- facing and the camera ------------------------------------------------------------------------------

    /// <summary>The body faces the view when shooting, else where it goes; the third-person camera orbits on its own.</summary>
    private void PaintFace(float dt, PaintPlay play, PaintIntent intent, Vector3 velocity)
    {
        float want = Rotation.Y;
        if (_pClimb) want = Mathf.Atan2(_pWall.X, _pWall.Z);
        else if (intent.Fire && !_pDive) want = _viewYaw;
        else if (MathX.FlatLength(velocity) > 0.6f) want = Mathf.Atan2(-velocity.X, -velocity.Z);
        Rotation = new Vector3(0, Mathf.LerpAngle(Rotation.Y, want, MathX.Damp(_pDive ? 16f : 14f, dt)), 0);
    }

    private float _pCamClimb, _pCamArm, _pCamDt;

    /// <summary>The third-person camera's pivot sinks while a marmot (eased), so the view is at its height; it rises again while climbing.</summary>
    private float PaintCameraDrop(float dt)
    {
        bool on = PaintMode != null;
        _pCamDt = dt;
        _pCamClimb = Mathf.Lerp(_pCamClimb, on && _pClimb ? 1f : 0f, MathX.Damp(3.2f, dt));
        float target = !on || !_pDive ? 0f : Mathf.Lerp(0.7f, -0.1f, _pCamClimb);
        _pCamDrop = Mathf.Lerp(_pCamDrop, target, MathX.Damp(7f, dt));
        return _pCamDrop;
    }

    // While climbing the camera backs off the wall: out along its normal (the pivot would otherwise sit a body's width
    // from it), a longer arm, a little looking down, all eased by one blend that rises on the grab and falls over the lip.
    // The arm still shortens at cover behind (ArmReach, snap in and ease out), so nothing pops.
    private Vector3 PaintCameraPivot => _pCamClimb > 0.001f ? _pWall * (0.9f * _pCamClimb) : Vector3.Zero;
    // looking down with room behind; with cover close behind (a short arm) it looks up instead, to show the wall's top edge
    private float PaintCameraPitch => _pCamClimb * Mathf.Lerp(0.32f, -0.22f, Mathf.Clamp((DebugArm.Blend * _pCamArm - 1.5f) / 2f, 0f, 1f));
    private float PaintCameraArm(float distance)
    {
        if (PaintMode == null) return distance;
        float target = _pCamClimb > 0.001f ? Mathf.Lerp(distance, Mathf.Max(distance, 3.9f), _pCamClimb) : distance;
        // the arm's speed term (a swimmer at 9 m/s pulls it back by a metre) would collapse in one frame at a wall: smoothed here
        _pCamArm = _pCamArm <= 0f ? target : Mathf.Lerp(_pCamArm, target, MathX.Damp(5f, _pCamDt));
        return _pCamArm;
    }

    /// <summary>The figure's arms while the marker is up: hanging ready, or raised and aiming while the trigger is held.</summary>
    private Avatar.ItemArmPose? PaintArmPose() =>
        PaintMode is { } p && !_pDive && p.Vitals.Alive ? (p.Firing ? Avatar.ItemArmPose.ShoulderAim : Avatar.ItemArmPose.Hold) : null;
}
