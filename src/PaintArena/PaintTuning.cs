namespace UnitSport.PaintArena;

/// <summary>
/// Every number of the feel prototype in one place (#2408, phase 1): tuning is this file. Metres, seconds, m/s.
/// The plan's section 1 and 2 hold the starting values; the player side reads them, nothing else keeps a copy.
/// </summary>
public static class PaintTuning
{
    // ---- marker and tank ---------------------------------------------------------------------------------------
    /// <summary>Seconds between two shots of a held trigger.</summary>
    public const float FireInterval = 0.16f;
    public const float TankMax = 100f;
    public const float TankPerShot = 1f;
    /// <summary>The shot's launch speed, and how long it flies almost straight (its useful reach is about 12 m) before it drops.</summary>
    public const float ShotSpeed = 30f;
    public const float ShotFloatTime = 0.4f;
    public const float ShotFloatGravity = 2f, ShotDropGravity = 34f;
    /// <summary>Half angle of the cone a plain shot is spread into, radians (about 0.6 degrees: a hair, never felt as a miss).</summary>
    public const float Spread = 0.01f;
    public const float ShotLifetime = 1.6f;
    /// <summary>A drip lands every this many metres of path, when a floor is within <see cref="DripReach"/> under the shot.</summary>
    public const float DripSpacing = 0.7f;
    public const float DripReach = 3.5f;
    public const float DripRadius = 0.35f;
    public const float ImpactRadius = 0.8f;
    /// <summary>Shots that can be in the air at once (a pool: nothing is allocated while firing).</summary>
    public const int ShotPool = 48;

    // ---- on foot, diving, climbing -----------------------------------------------------------------------------
    public const float RunSpeed = 5f, RunSpeedFiring = 3.8f;
    public const float SwimSpeed = 9f, SwimAccel = 55f;
    /// <summary>A marmot on bare ground, or on enemy paint, and how fast it gives up the speed it came with.</summary>
    public const float MarmotBareSpeed = 2f, MarmotBareDecel = 7f;
    public const float ClimbSpeed = 6f, ClimbAccel = 60f;
    public const float WalkAccel = 45f, AirAccel = 9f, AirAccelSwim = 6f;
    /// <summary>Leaving a wall's top: the hop up and out, m/s.</summary>
    public const float LipHopUp = 3.2f, LipHopOut = 3.4f;
    public const float Gravity = 24f;
    /// <summary>Jump speeds (apex = v^2 / 2g): standing 1.0 m, a marmot's leap 1.17 m (under the 1.25 m middle and the 1.5 m spawn platforms), in enemy paint 0.3 m.</summary>
    public const float JumpStand = 6.5f, JumpLeap = 7.5f, JumpEnemy = 3.8f;
    /// <summary>Under this speed (m/s) a swimmer in paint shows nothing at all; above it a bump and ripples.</summary>
    public const float BumpSpeed = 3f;
    public const float RippleIntervalSlow = 0.22f, RippleIntervalFast = 0.08f;
    /// <summary>Seconds of the squash going under, and of the stretch flash coming up.</summary>
    public const float DiveSquashSeconds = 0.16f, DivePopSeconds = 0.14f;
    /// <summary>The standing body is the player's; the marmot's capsule is this radius and height.</summary>
    public const float MarmotRadius = 0.26f, MarmotHeight = 0.52f;
    /// <summary>A shot is ready this long after popping up.</summary>
    public const float PopUpReady = 0.1f;
    /// <summary>Shooting with the dive key held pops the marmot out; after the last shot it stays up this long (a tap of fire does not flicker figure and marmot), and the swim speed it brings eases down at this rate (m/s^2) to the firing run.</summary>
    public const float ShootStayUp = 0.2f, ShootPopDecel = 14f;
    /// <summary>A wall must be this far in front, along the wish, to be grabbed; the grab ray is this long from the body's centre.</summary>
    public const float WallGrabReach = 0.55f;
    /// <summary>Seconds a wall cannot be grabbed again after letting go or hopping off its top.</summary>
    public const float RegrabDelay = 0.25f;

    // ---- the camera (#2408 tuning): a shoulder camera, rigid to the view ------------------------------------------------
    /// <summary>Standing: metres from the shoulder pivot back to the lens, the lens' offset to the shoulder's side, and the pivot's height over the feet.
    /// The figure is cut off about the hips at the left of the picture, its head and shoulder clear of the cross-hair.</summary>
    public const float CameraArm = 1.3f, CameraShoulder = 0.55f, CameraHeight = 1.6f;
    /// <summary>The same two while diving as a marmot (it needs to see the surroundings): a longer arm, a wider offset, eased in and out.</summary>
    public const float CameraArmDive = 2.3f, CameraShoulderDive = 0.85f;
    /// <summary>The arm while climbing (the wall's face is a body's width away; this backs off it).</summary>
    public const float CameraArmClimb = 3.9f;

    // ---- aiming (#2408 tuning): the paint lands on the cross-hair ---------------------------------------------------
    /// <summary>The most a shot's launch is lifted above the straight line to the cross-hair's point (rad) to make up for its drop; it is as effective as a lift
    /// of this size reaches (about 20 m for the plain shot), past that it drops as before.</summary>
    public const float AimMaxLift = 0.1f;
    /// <summary>Distance (m) under which the launch is not solved (the straight line is already right).</summary>
    public const float AimSolveMin = 1.5f;

    // ---- the marker in the hands (#2408 tuning) ----------------------------------------------------------------------
    /// <summary>The most the marker tips with the view (rad); the middle of its two sockets in the figure's frame (x right, y up, -z ahead, from the feet),
    /// which it tips about; and the distance between the grip's socket and the fore-end's (m).</summary>
    public const float MarkerTiltMax = 0.96f, MarkerSocketGap = 0.2f;
    public static readonly Godot.Vector3 MarkerPivotBody = new(0.12f, 1.27f, -0.33f);
    /// <summary>The slant of both handles from the horizontal (deg), the fist's own (<c>HandGrip.DiagonalDeg</c> from the thumb's side: a raked grip), and the paint tank's place on the back.</summary>
    public const float MarkerHandleSlantDeg = 40f;
    public static readonly Godot.Vector3 TankOnBack = new(0f, 1.1f, 0.17f);
    public const float TankScale = 0.67f;

    // ---- diving needs paint (#2408 tuning) ----------------------------------------------------------------------
    /// <summary>The share (0..1) of a small disc under the feet (13 cells, 0.5 m across) that must be own paint: to dive, and to stay under.</summary>
    public const float DiveEnterFraction = 0.5f, DiveStayFraction = 0.25f;
    /// <summary>Seconds under the stay share before the dive lets go, and the seconds the swimming speed takes to ease between its two states.</summary>
    public const float DiveGraceSeconds = 0.3f, DiveBlendSeconds = 0.16f;
    /// <summary>How fast a marmot on bare ground steers, m/s^2 (a swimmer's is <see cref="SwimAccel"/>).</summary>
    public const float MarmotBareAccel = 25f;
    /// <summary>Seconds between two "not enough paint" cues.</summary>
    public const float DiveRefuseCue = 0.7f;

    // ---- jumping at and on a wall (#2408 tuning) ---------------------------------------------------------------
    /// <summary>A jump while diving grabs a painted wall this close (m) ahead along the move or the view, pulled in at this speed (m/s) for this long (s); the climb then takes over.</summary>
    public const float JumpGrabReach = 1.0f, JumpGrabPull = 8f, JumpGrabPullSeconds = 0.3f;
    /// <summary>A jump on the wall hops this much faster upward (m/s), for this many seconds, and kicks off only when the move pulls away (dot with the wall's normal).</summary>
    public const float ClimbHopBoost = 5f, ClimbHopSeconds = 0.22f, KickOffPull = 0.4f;

    // ---- the charged shot (#2408 tuning) -----------------------------------------------------------------------
    /// <summary>Seconds of holding for a full charge, and the share of it that is a useful shot (under it the release fizzles for free).</summary>
    public const float ChargeSeconds = 0.9f, ChargeMin = 0.25f;
    /// <summary>Damage at the minimum and at the full charge (a full one never takes a whole bar: two of them are the floor).</summary>
    public const float ChargeDamageMin = 35f, ChargeDamageMax = 70f;
    /// <summary>The tank a full charge costs, as a share of it (a partial one costs its share of this).</summary>
    public const float ChargeTankShare = 0.12f;
    /// <summary>Speed, float time, spread (rad), blob size, splash radius and trail drip radius of a shot, at the minimum and at the full charge.</summary>
    public const float ChargeSpeedMin = 34f, ChargeSpeedMax = 46f;
    public const float ChargeFloatMin = 0.5f, ChargeFloatMax = 0.8f;
    public const float ChargeSpreadMax = 0.005f;
    public const float ChargeBlobMin = 0.3f, ChargeBlobMax = 0.5f;
    public const float ChargeSplashMin = 1.3f, ChargeSplashMax = 2.3f;
    public const float ChargeDripMin = 0.45f, ChargeDripMax = 0.7f, ChargeDripSpacing = 0.5f;
    /// <summary>Walking speed while charging, and the pause after a charged shot.</summary>
    public const float ChargeWalkSpeed = 2.6f, ChargeRecover = 0.35f;
    public const float ChargeRange = 40f;

    // ---- health, tank refills, enemy paint ---------------------------------------------------------------------
    public const float HealthMax = 100f;
    public const float HealthFloorInEnemyPaint = 40f;
    public const float EnemyPaintDamage = 10f, EnemyPaintSpeed = 2f;
    /// <summary>Seconds unhurt before health comes back, and how fast (per second) standing and swimming.</summary>
    public const float HealRest = 3f, HealStand = 20f, HealSwim = 55f;
    public const float TankRefillSwimSeconds = 3f, TankRefillStandSeconds = 10f;
    /// <summary>The tank does not refill for this long after a shot.</summary>
    public const float TankRefillAfterFire = 0.35f;
    public const float SplatBurstRadius = 2.5f;
    public const float RespawnSeconds = 5f, ProtectSeconds = 2f;

    // ---- targets -----------------------------------------------------------------------------------------------
    public const float DamageNear = 34f, DamageFar = 26f;
    /// <summary>Distance up to which a hit does <see cref="DamageNear"/>, and from which <see cref="DamageFar"/>.</summary>
    public const float DamageNearDist = 5f, DamageFarDist = 12f;
    public const float DummyHealth = 100f, DummyReturnSeconds = 5f, DummyRadius = 0.42f, DummyHeight = 1.75f;
    public const float DummySlideSpeed = 2f;
    public const float DummyShotSpeed = 13f, DummyShotInterval = 2.4f, DummyShotRange = 22f;

    // ---- the optional timer ------------------------------------------------------------------------------------
    public const float MatchSeconds = 180f;
}
