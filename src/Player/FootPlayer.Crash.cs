using Godot;
using UnitSport.Avatar;
using UnitSport.Core;

namespace UnitSport.Player;

/// <summary>
/// Thrown out of a vehicle in a crash (#214): through the windscreen of a car, over the bars of a
/// bike, as a <see cref="Player.Ragdoll"/>, with a crash camera that follows the body and bones
/// that crack when it lands. See <c>docs/notes/player/crash-ragdoll.md</c>.
/// </summary>
public partial class FootPlayer
{
    /// <summary>
    /// On foot and limp. <see cref="Anim"/> then carries the launch — xyz the velocity, w the
    /// tumble rate plus <see cref="RagdollMark"/> — and every peer simulates its own copy from it.
    /// </summary>
    public const int PoseRagdoll = 3;
    /// <summary>Added to the spin in Anim.w: a ride's own Anim still in flight never reads as a launch.</summary>
    private const float RagdollMark = 100f;
    /// <summary>Speed (m/s) a vehicle has to lose against something solid to throw its rider: about 43 km/h.</summary>
    private const float ThrowSpeed = 12f;
    /// <summary>The most bones one crash breaks: past this, the cracks are only thuds.</summary>
    private const int MaxBreaks = 8;

    private Ragdoll? _ragdoll;
    private SkinnedFigure? _ragdollMesh;
    private float _ragdollClock, _crackCooldown;
    private int _bonesBroken;
    private readonly Random _crashRng = new();

    // a remote copy: the driver's seat as last drawn, so its ragdoll starts where the figure sat
    private DriverSeat? _seenSeat;
    private Transform3D _seenSeatFrame;
    private double _seenSeatAt;

    // the crash camera, owner only
    private bool _crashCam;
    private float _crashTime, _crashOut, _crashFromFov;
    private Vector3 _crashAnchor, _crashLook, _crashSide;
    private Transform3D _crashFrom;
    // in VR: a still spot to stand and watch from, cut to behind a blink
    private Camera3D? _vrEye;
    private float _vrSinceCut, _vrBlind, _vrCheck;

    /// <summary>Limp after a crash: no control until the body comes to rest.</summary>
    public bool Ragdolled => _ragdoll != null;
    /// <summary>Bones broken in the last crash (checks).</summary>
    public int CrashBones => _bonesBroken;
    /// <summary>This copy's ragdoll hips, or null (checks).</summary>
    public Vector3? RagdollPelvis => _ragdoll?.Pelvis;

    private uint RagdollMask => CollisionMask & ~Hurtbox.Layer;

    /// <summary>
    /// The owner's vehicle stopped dead (<see cref="RidePhysics"/>): the machine stays where it
    /// hit, the rider goes on. A car throws its driver through the windscreen. A motorbike's
    /// wheelie taken over the top (<paramref name="loopOut"/>, #410) drops its rider off the back.
    /// </summary>
    private void ThrowFromVehicle(float hit, bool loopOut = false)
    {
        var fwd = (-GlobalTransform.Basis.Z with { Y = 0 }).Normalized();
        bool car = _visual is CarRig or HeavyRig;
        // the joints before the visual goes with the ride
        var joints = SeatedJoints();
        var state = CaptureVehicle(wrecked: false) with { Velocity = Vector3.Zero };
        Vehicles?.Park(state);
        // an NPC or a bot goes limp too (#916): the other players, the trailer's and the movie's
        // cameras watch it fall; it has no camera, so it gets no crash camera
        Announced?.Invoke(car ? "THROUGH THE WINDSCREEN!" : loopOut ? "LOOPED OUT!" : "THROWN OFF!", false);
        // on at most of the speed it hit at, and up: over a low wall, into a tree; off the back of
        // a looped wheelie, on with the bike's speed and only a little up
        var launch = loopOut ? fwd * hit * 0.7f + Vector3.Up * 2f : fwd * hit * 0.75f + Vector3.Up * (3f + hit * 0.18f);
        ApplyRide(RideKind.OnFoot, launch);
        StartRagdoll(joints, launch, Mathf.Clamp(hit * 0.35f, 3f, 10f), car);
        BeginCrashCamera(fwd);
        TakeDamage(Mathf.Max(loopOut ? 10f : 0f, (hit - 8f) * 2f), 0, DamageCause.Crash);
    }

    /// <summary>Speed (m/s) a vehicle has to be doing into someone on foot to knock them over: faster than a brisk walk.</summary>
    [Core.Tunable("m/s a vehicle must be doing into someone on foot to knock them over; 1.5-6")]
    public static float KnockSpeed = 2.5f;

    private PhysicsShapeQueryParameters3D? _knockQuery;
    // where each vehicle touching us was last step: a copy's motion, which its own Velocity does not carry
    private readonly Dictionary<ulong, (Vector3 At, ulong Frame)> _knockSeen = new();
    private float _knockCooldown, _knockLook;
    private readonly PhysicsPointQueryParameters3D _lensPoint = new();

    /// <summary>Half the width of the crash camera's frame round the body while it holds still, metres (was 1.6: too tight, #751 playtest).</summary>
    [Core.Tunable("m either side of the body the crash camera frames while it holds; 1-5")]
    public static float CrashFraming = 2.6f;
    /// <summary>How far off the body the crash camera chases from, metres (was 5.5).</summary>
    [Core.Tunable("m off the body the crash camera chases from; 4-12")]
    public static float CrashChase = 7.5f;
    private bool _knockNear;

    /// <summary>
    /// On foot, a vehicle driven or rolling into this body knocks it over (#751 playtest: a bus
    /// rolling into a walker only shoved the capsule, which glitched inside it): limp, thrown on
    /// a little faster than the vehicle and up, hurt by its speed. The owner judges it, from the
    /// vehicles as it sees them, as with every other hit to its own body.
    /// </summary>
    private bool KnockedByVehicle(float dt)
    {
        if (_knockCooldown > 0f) { _knockCooldown -= dt; return false; }
        if (!IsMultiplayerAuthority() || Aboard || Swim.Active || Npc) return false;
        // the shape query only with a vehicle about: looked for four times a second, not every step
        if ((_knockLook -= dt) <= 0f)
        {
            _knockLook = 0.25f;
            _knockNear = false;
            foreach (var p in PlayerSnapshot.Of(GetTree()))
                _knockNear |= p.Player != this && p.Ride != RideKind.OnFoot && p.Pos.DistanceSquaredTo(GlobalPosition) < 15f * 15f;
            if (!_knockNear && Vehicles is { } manager)
                foreach (var child in manager.GetChildren())
                    _knockNear |= child is UnitSport.Vehicles.VehicleBody vb && vb.GlobalPosition.DistanceSquaredTo(GlobalPosition) < 15f * 15f;
            // the traffic too, the client's own or the server's (#2062 P5)
            _knockNear |= World.Traffic.Current?.VehicleNear(GlobalPosition, 15f) == true;
        }
        if (!_knockNear) return false;
        _knockQuery ??= new PhysicsShapeQueryParameters3D { Shape = _capsule, Margin = 0.08f };
        _knockQuery.CollisionMask = RagdollMask;
        _knockQuery.Exclude = SelfExclude;
        _knockQuery.Transform = _body.GlobalTransform;
        var hits = Space.IntersectShape(_knockQuery, 6);
        ulong frame = Engine.GetPhysicsFrames();
        Vector3 worst = Vector3.Zero;
        bool harmless = false;
        foreach (var hit in hits)
        {
            var what = hit["collider"].AsGodotObject();
            if (what is Node3D { } n && n.GetParent() is UnitSport.Vehicles.VehicleBody section && n is not UnitSport.Vehicles.VehicleBody) what = section;
            Vector3 v;
            if (what is UnitSport.Vehicles.VehicleBody vb)
            {
                // a vehicle walked into or stood against at a stop is a wall, not a hit: only its own motion counts
                ulong id = vb.GetInstanceId();
                var at = vb.GlobalPosition;
                v = vb.IsMultiplayerAuthority() ? vb.Velocity
                    : _knockSeen.TryGetValue(id, out var seen) && frame - seen.Frame == 1 ? (at - seen.At) / dt : Vector3.Zero;
                _knockSeen[id] = (at, frame);
            }
            else if (what is FootPlayer { Ride: not RideKind.OnFoot } driver && driver != this) v = driver.WorldVelocity;
            // a traffic car, bus or tram (#2062 P5): as its sim moves it, or as the server's is drawn here
            else if (what is GodotObject o && World.Traffic.Current?.VelocityOf(o.GetInstanceId()) is { } traffic) v = traffic;
            else continue;
            v = v with { Y = 0 };
            var toMe = (GlobalPosition - ((Node3D)what).GlobalPosition) with { Y = 0 };
            // an airport's aircraft brakes for people and hurts nobody it does touch: tumbled out of its way (#2916)
            if (v.Length() > worst.Length() && v.Length() > KnockSpeed && v.Dot(toMe) > 0f) (worst, harmless) = (v, what is UnitSport.Vehicles.VehicleBody { OnRails: true });
        }
        if (_knockSeen.Count > 16) _knockSeen.Clear();
        if (worst == Vector3.Zero) return false;

        float speed = worst.Length();
        var fwd = worst / speed;
        Announced?.Invoke(harmless ? "WATCH OUT!" : "RUN OVER!", false);
        GD.Print($"[crash] knocked over by a vehicle at {speed:0.0} m/s");
        // on ahead of it, faster than it goes, so the body clears the front instead of going under
        var launch = worst * 1.15f + Vector3.Up * (1.5f + speed * 0.12f);
        Velocity = Vector3.Zero;
        StartRagdoll(PoseWorldJoints(), launch, Mathf.Clamp(speed * 0.5f, 3f, 9f), false, passesVehicles: false);
        BeginCrashCamera(fwd);
        PlayAt(GlobalPosition + Vector3.Up, Audio.SfxSynth.ImpactBank, 0f);
        PlayerInput.Rumble(1f, 1f, 0.3f);
        if (!harmless) TakeDamage(Mathf.Max(0f, (speed - 2f) * 4f), 0, DamageCause.Crash);
        _knockCooldown = 1f;
        return true;
    }

    // each vehicle struck, and when it was last: once per blow per vehicle (a bus takes three cars at once)
    private readonly Dictionary<ulong, double> _shoved = new();

    /// <summary>
    /// Driven into a parked vehicle (#756): this one gives up its share of the momentum by mass,
    /// the other takes the rest (<c>VehicleBody.TakeShove</c>). <paramref name="mine"/> is the
    /// velocity before the move: after it, MoveAndSlide has both reading as stopped. Once per
    /// blow: pressed against a heavy one, the wall logic holds the speed to what it can push.
    /// </summary>
    private void ShoveInto(float dt, Vector3 mine)
    {
        if (_ride is not { IsVehicle: true } ride || ride is Flyer or Boat) return;
        for (int i = 0; i < GetSlideCollisionCount(); i++)
        {
            var c = GetSlideCollision(i);
            var other = c.GetCollider() as Node;
            if (other is not UnitSport.Vehicles.VehicleBody && other?.GetParent() is UnitSport.Vehicles.VehicleBody section) other = section;
            if (other is not UnitSport.Vehicles.VehicleBody parked || parked.Wrecked) continue;
            if (mine.LengthSquared() < 0.01f || (-c.GetNormal()).Dot(mine) <= 0f) continue;
            // on along the way this one goes, and out to the side it was hit off-centre: a car
            // caught by a bus's corner was only pushed ahead of it, and wedged it (#751 playtest)
            var fwd = mine.Normalized();
            var rel = (parked.GlobalPosition - GlobalPosition) with { Y = 0 };
            var lateral = rel - fwd * rel.Dot(fwd);
            var n = lateral.LengthSquared() > 1e-4f
                ? (fwd + lateral.Normalized() * Mathf.Clamp(lateral.Length() / 2f, 0f, 1.2f)).Normalized() : fwd;
            float closing = (mine - parked.Velocity with { Y = 0 }).Dot(n);
            if (closing < 0.3f) continue;
            float md = UnitSport.Vehicles.VehicleBody.MassOf(ride), m = UnitSport.Vehicles.VehicleBody.MassOf(parked.Ride);
            ulong id = parked.GetInstanceId();
            if (_shoved.TryGetValue(id, out double last) && GameClock.Now - last < 0.3) continue;
            if (_shoved.Count > 16) _shoved.Clear();
            _shoved[id] = GameClock.Now;
            float share = (1f + UnitSport.Vehicles.VehicleBody.ShoveRestitution) * closing / (md + m);
            parked.TakeShove(n * (share * md), c.GetPosition());
            _motion.Speed = Mathf.Sign(_motion.Speed) * Mathf.Max(0f, Mathf.Abs(_motion.Speed) - share * m);
            GD.Print($"[shove] {ride.Label} into {parked.Ride.Label} closing {closing:0.0} m/s: it takes {share * md:0.0}, this loses {share * m:0.0}");
        }
    }

    /// <summary>
    /// Probes (#380): thrown from <paramref name="at"/> as if off a bike that hit something, on foot,
    /// with <paramref name="launch"/>: the ragdoll, its replication and the crash camera as in a crash.
    /// </summary>
    internal void DebugThrow(Vector3 at, Vector3 launch)
    {
        if (!IsMultiplayerAuthority() || _ride != null) return;
        if (Swim.Active) Swim.End();
        GlobalPosition = at;
        Velocity = Vector3.Zero;
        var fwd = (launch with { Y = 0 }).Normalized();
        Rotation = new Vector3(0, Mathf.Atan2(-fwd.X, -fwd.Z), 0);
        StartRagdoll(PoseWorldJoints(), launch, 6f, false);
        BeginCrashCamera(fwd);
    }

    /// <summary>
    /// The origin moved (#185) mid-crash: the ragdoll's points, the crash camera's spots and the
    /// last seat drawn are world positions kept across frames. (The ragdoll's mesh and the VR eye
    /// are top-level nodes, which the shifter moves itself.)
    /// </summary>
    private void ShiftCrash(OriginShift shift)
    {
        _ragdoll?.Apply(shift);
        _crashAnchor = shift.Point(_crashAnchor);
        _crashLook = shift.Point(_crashLook);
        _crashSide = shift.Direction(_crashSide);
        _crashFrom = shift.Apply(_crashFrom);
        _seenSeatFrame = shift.Apply(_seenSeatFrame);
    }

    /// <summary>The figure as it sits in the vehicle, world space: the driver's seat in a car or a cab, a rider's crouch otherwise.</summary>
    private Vector3[] SeatedJoints() => _visual switch
    {
        CarRig rig => DriverWorldJoints(rig.DriverSeat, GlobalTransform * _visual.Transform * rig.DriverFrame),
        // a truck or bus: from its cab, not from the middle of an 18 m body (#751 playtest)
        HeavyRig { Driver: var (seat, frame) } => DriverWorldJoints(seat, GlobalTransform * _visual.Transform * frame),
        _ => PoseWorldJoints(),
    };

    private static Vector3[] DriverWorldJoints(DriverSeat seat, Transform3D frame)
    {
        var joints = HumanMeshBuilder.DriverJoints(seat);
        for (int i = 0; i < joints.Length; i++) joints[i] = frame * Flip(joints[i]);
        return joints;
    }

    private Vector3[] PoseWorldJoints()
    {
        var joints = HumanMeshBuilder.PoseJoints(HumanPose.Cycling);
        for (int i = 0; i < joints.Length; i++) joints[i] = GlobalTransform * Flip(joints[i]);
        return joints;
    }

    /// <summary>Author space (+Z forward) to a node's (−Z forward), and back: a half turn about Y.</summary>
    private static Vector3 Flip(Vector3 v) => new(-v.X, v.Y, -v.Z);

    private static bool StaysIn(Vector3 launch) => (Mathf.RoundToInt(launch.X * 1000f) & 1) == 0;

    private void StartRagdoll(Vector3[] joints, Vector3 launch, float spin, bool throughGlass, bool passesVehicles = true)
    {
        // tumbling forward: head over heels about the axis square to the throw
        var axis = Vector3.Up.Cross(launch with { Y = 0 });
        if (axis.LengthSquared() < 1e-4f) axis = GlobalTransform.Basis.X;
        // half the crashes leave the body in the vehicle it breaks into, half send it on through: read
        // from the launch, which every peer has (Anim), so every copy picks the same; the owner flips
        // the coin and nudges the launch by a millimetre a second to say which (#751 playtest)
        // a film pins the coin (#924): the same crash goes the same way every render
        var coin = RunSeeds.Pinned ? RunSeeds.Rng($"crash/{Name}") : _crashRng;
        if (IsMultiplayerAuthority() && StaysIn(launch) != (coin.Next(2) == 0)) launch.X += 0.001f;
        bool staysIn = StaysIn(launch);
        _ragdoll = new Ragdoll(joints, launch, axis.Normalized() * spin, GetRid(), RagdollMask) { StaysIn = staysIn, PassesVehicles = passesVehicles };
        if (IsMultiplayerAuthority()) GD.Print($"[crash] thrown at {launch.Length():0.0} m/s, {(staysIn ? "stays in" : "goes through")} what it breaks into");
        _ragdoll.Struck += OnRagdollStruck;
        _ragdoll.BrokeInto += OnRagdollBrokeInto;
        _ragdollClock = 0f;
        Swim.RagdollStarted();
        _crackCooldown = 0.15f;
        _bonesBroken = 0;
        if (IsMultiplayerAuthority())
        {
            PoseKind = PoseRagdoll;
            Anim = new Vector4(launch.X, launch.Y, launch.Z, spin + RagdollMark);
            BodyPose = Transform3D.Identity;
            // not a safe place to wake up at, and no control: held until the body is still
            _stunTimer = Mathf.Max(_stunTimer, 0.5f);
        }
        if (_ragdollMesh == null)
        {
            _ragdollMesh = new SkinnedFigure { Name = "Ragdoll", TopLevel = true, MaterialOverride = HumanMeshBuilder.FigureMaterial() };
            // thrown off: seeing stars the whole way (#657)
            Avatar.Face.FaceAnimator.Apply(_ragdollMesh, Avatar.Face.FaceExpressions.Of(Avatar.Face.FaceExpression.Dizzy));
            AddChild(_ragdollMesh);
        }
        _ragdollMesh.Visible = true;

        var head = joints[(int)HumanMeshBuilder.Joint.HeadBase];
        PlayAt(head, Audio.SfxSynth.BoneBreakBank, 0f);
        if (!throughGlass) return;
        var fwd = (launch with { Y = 0 }).Normalized();
        PlayAt(head + fwd * 0.4f, Audio.SfxSynth.GlassBank, 2f);
        SpawnGlass(head + fwd * 0.5f, launch);
    }

    /// <summary>
    /// The ragdoll's frame, on every peer: a remote copy starts and stops with the owner's
    /// <see cref="PoseKind"/>; each copy steps, is drawn, and a remote one is steered onto where
    /// the owner's body is. False when there is no ragdoll.
    /// </summary>
    private bool TickRagdoll(float dt)
    {
        if (!IsMultiplayerAuthority())
        {
            bool want = PoseKind == PoseRagdoll && RideKindId == (int)RideKind.OnFoot;
            if (want && _ragdoll == null && Anim.W > RagdollMark)
            {
                bool car = _seenSeat != null && GameClock.Now - _seenSeatAt < 0.5;
                var joints = car ? DriverWorldJoints(_seenSeat!, _seenSeatFrame) : PoseWorldJoints();
                StartRagdoll(joints, new Vector3(Anim.X, Anim.Y, Anim.Z), Anim.W - RagdollMark, car);
            }
            else if (!want && _ragdoll != null) EndRagdoll();
        }
        if (_ragdoll == null || _ragdollMesh == null) return false;

        _ragdollClock += dt;
        _crackCooldown -= dt;
        _ragdoll.Step(dt * SlowMotion(_ragdollClock), Space, GroundAt, Indoors ? null : PlayerSwim.RagdollWater);
        if (!IsMultiplayerAuthority())
        {
            // the owner's body is pinned to its hips, so the replicated position is where they are
            var off = GlobalPosition - _ragdoll.Pelvis;
            _ragdoll.Shift(off.LengthSquared() > 64f ? off : off * MathX.Damp(2f, dt));
        }

        // into the water: a splash on every peer; in deep water it floats limp, then comes round swimming (#301, #380)
        Swim.RagdollSplash(_ragdoll);
        if (IsMultiplayerAuthority() && Swim.RagdollComesRound(_ragdoll, dt)) return false;

        if (IsMultiplayerAuthority() && _ragdoll.Resting && !Swim.RagdollInWater) { EndRagdoll(); return true; }
        // the dedicated server draws nothing (#842): a bot it runs falls without a mesh rebuilt every frame
        if (Net.NetworkManager.DedicatedServer) return true;
        var pelvis = _ragdoll.Pelvis;
        var points = _ragdoll.Points;
        Span<Vector3> local = stackalloc Vector3[HumanMeshBuilder.JointCount];
        // relative to the hips, and pre-flipped: the mesh builder turns everything a half turn on the way out
        for (int i = 0; i < local.Length; i++) local[i] = Flip(points[i] - pelvis);
        // its look built once (#1202), the joints its bones every frame
        if (_ragdollMesh.Skin == null || _ragdollMesh.Skin.Look.Hat != Hat || _ragdollMesh.Skin.Look.Detail != HumanMeshBuilder.DetailFor(_ragdollMesh.Skin.Look.Palette))
            _ragdollMesh.Show(new FigureLook(FigurePalette(RiderIndex()), Hat: Hat));
        HumanMeshBuilder.PoseJoints(_ragdollMesh, local);
        _ragdollMesh.GlobalTransform = new Transform3D(Basis.Identity, pelvis);
        if (_walker != null) _walker.Visible = false;
        return true;
    }

    /// <summary>
    /// A beat of slow motion as the body leaves the car, the same on every peer: real time at
    /// first (through the glass), a third of it for the flight's first half second, then back.
    /// </summary>
    private static float SlowMotion(float t) =>
        t < 0.12f ? 1f : t < 0.55f ? 0.3f : Mathf.Lerp(0.3f, 1f, Mathf.Clamp((t - 0.55f) / 0.45f, 0f, 1f));

    private float? GroundAt(Vector3 p) =>
        !Indoors && Terrain != null && Terrain.TryGetHeight(p, out float h) ? h : null;

    /// <summary>
    /// Back in control: lying where the body came to rest, head where its head is, then up after
    /// a moment — the stunned figure flat on the ground the game already had.
    /// </summary>
    internal void EndRagdoll()
    {
        if (_ragdoll == null) return;
        var rag = _ragdoll;
        _ragdoll = null;
        rag.Struck -= OnRagdollStruck;
        rag.BrokeInto -= OnRagdollBrokeInto;
        if (_ragdollMesh != null) _ragdollMesh.Visible = false;
        if (_walker != null) _walker.Visible = true;
        if (!IsMultiplayerAuthority()) return;

        var pelvis = rag.Pelvis;
        var up = rag.Points[(int)HumanMeshBuilder.Joint.HeadTop] - pelvis;
        Velocity = Vector3.Zero;
        if (up.Y > 0.45f)
        {
            // came to rest upright (slumped against a wall, on its feet): stood where its feet are
            var p = rag.Points;
            float feet = Mathf.Min(Mathf.Min(p[(int)HumanMeshBuilder.Joint.AnkleL].Y, p[(int)HumanMeshBuilder.Joint.AnkleR].Y),
                Mathf.Min(p[(int)HumanMeshBuilder.Joint.ToeL].Y, p[(int)HumanMeshBuilder.Joint.ToeR].Y));
            GlobalPosition = pelvis with { Y = feet - 0.06f };
            _stunTimer = 0.8f;
        }
        else
        {
            var head = up with { Y = 0 };
            head = head.LengthSquared() > 1e-4f ? head.Normalized() : -GlobalTransform.Basis.Z;
            // lying down (PublishFootPose) puts the head 0.95 m along the body's −Z from its feet
            Rotation = new Vector3(0, Mathf.Atan2(-head.X, -head.Z), 0);
            GlobalPosition = pelvis - head * 0.95f + Vector3.Down * 0.1f;
            _downRot = -1.45f;
            _stunTimer = 1.6f;
        }
        PoseKind = PoseStride;
        Anim = default;
        GD.Print($"[crash] at rest: pelvis {pelvis}, stood at {GlobalPosition}, {(up.Y > 0.45f ? "upright" : "lying")}");
        GetTree().CreateTimer(0.5).Timeout += () => GD.Print($"[crash] 0.5 s later at {GlobalPosition}, aboard '{DeckOn}'");
        if (_bonesBroken > 0) Announced?.Invoke(_bonesBroken == 1 ? "1 BONE BROKEN" : $"{_bonesBroken} BONES BROKEN", false);
        EndCrashCamera();
    }

    /// <summary>The body broke into a vehicle on its way (the one it hit, a bus's side): its glass bursts there.</summary>
    private void OnRagdollBrokeInto(Vector3 at, Vector3 velocity)
    {
        if (velocity.LengthSquared() < 9f) return;
        PlayAt(at, Audio.SfxSynth.GlassBank, 2f);
        SpawnGlass(at, velocity);
    }

    /// <summary>A point of the body hit something: a crack and real damage when hard, a thud when not.</summary>
    private void OnRagdollStruck(Vector3 at, float speed)
    {
        if (_crackCooldown > 0f) return;
        bool owner = IsMultiplayerAuthority();
        if (speed > 7f && _bonesBroken < MaxBreaks)
        {
            _crackCooldown = 0.14f;
            _bonesBroken++;
            PlayAt(at, Audio.SfxSynth.BoneBreakBank, Mathf.Clamp(speed - 12f, -6f, 3f));
            PlayAt(at, Audio.SfxSynth.ImpactBank, -6f);
            if (!owner) return;
            Shaken?.Invoke(Mathf.Clamp(speed / 16f, 0.45f, 0.95f));
            PlayerInput.Rumble(0.7f, 1f, 0.2f);
            TakeDamage(Mathf.Min(3f + speed * 0.3f, 9f));
        }
        else
        {
            _crackCooldown = 0.08f;
            PlayAt(at, Audio.SfxSynth.ImpactBank, Mathf.Clamp(-16f + speed * 1.5f, -16f, -2f));
            if (owner) Shaken?.Invoke(0.3f);
        }
    }

    /// <summary>A one-shot where it happened, heard by everyone near: every peer runs its own ragdoll and plays its own.</summary>
    internal void PlayAt(Vector3 at, Audio.SfxBank bank, float volumeDb)
    {
        var (stream, pitch, db) = bank.Pick(_crashRng);
        var voice = new AudioStreamPlayer3D
        {
            Stream = stream, PitchScale = pitch, VolumeDb = volumeDb + db,
            UnitSize = 10f, MaxDistance = 250f, Bus = Audio.SfxBus.Name,
            TopLevel = true, Position = at, Autoplay = true,
        };
        voice.Finished += voice.QueueFree;
        AddChild(voice);
    }

    /// <summary>The windscreen's shards, flung on with the body.</summary>
    private void SpawnGlass(Vector3 at, Vector3 launch)
    {
        float speed = launch.Length();
        var shards = new CpuParticles3D
        {
            Name = "Glass", TopLevel = true, Position = at,
            Amount = 80, Lifetime = 1.8f, OneShot = true, Explosiveness = 0.95f, Emitting = true,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Box, EmissionBoxExtents = new Vector3(0.6f, 0.25f, 0.1f),
            Direction = launch.Normalized(), Spread = 30f,
            InitialVelocityMin = speed * 0.35f, InitialVelocityMax = speed * 0.85f,
            Gravity = new Vector3(0, -9.8f, 0), DampingMin = 0.5f, DampingMax = 1.5f,
            ScaleAmountMin = 0.5f, ScaleAmountMax = 1.5f,
            Mesh = new BoxMesh { Size = new Vector3(0.07f, 0.006f, 0.05f) },
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.78f, 0.92f, 1f, 0.75f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            },
        };
        AddChild(shards);
        GetTree().CreateTimer(2.5).Timeout += shards.QueueFree;
    }

    // ---- the crash camera ----

    /// <summary>
    /// A cut to beside the crash, low and a few metres out, watching the body come through the
    /// glass and zooming to keep it the same size as it flies off; then a chase behind where it
    /// tumbles; then, when it lies still, a blend back to the normal view.
    /// </summary>
    private void BeginCrashCamera(Vector3 fwd)
    {
        if (_camera == null || !IsMultiplayerAuthority() || _ragdoll == null) return;
        if (XR.XrSession.Active) { BeginVrCrashView(fwd); return; }
        var body = _ragdoll.Centre;
        var side = Vector3.Up.Cross(fwd).Normalized();
        var space = Space;
        // either side, whichever has room; behind and above if neither does
        var tries = new[]
        {
            (Spot: body + side * 5.5f - fwd * 2f + Vector3.Up * 1.3f, Side: side),
            (Spot: body - side * 5.5f - fwd * 2f + Vector3.Up * 1.3f, Side: -side),
            (Spot: body - fwd * 7f + Vector3.Up * 3.5f, Side: side),
        };
        float best = -1f;
        foreach (var (spot, s) in tries)
        {
            var reach = CameraReach(space, body, spot);
            float d = reach.DistanceTo(body);
            if (d > best) { best = d; _crashAnchor = reach; _crashSide = s; }
            if (d > 3.5f) break;
        }
        _crashLook = body;
        _crashTime = 0f;
        _crashOut = 0f;
        _crashCam = true;
    }

    /// <summary>As far toward <paramref name="to"/> as the lens can go from <paramref name="from"/>: stopped short of a wall or a tree.</summary>
    private Vector3 CameraReach(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 to)
    {
        var hit = _camRay.Cast(space, from, to, RagdollMask, SelfExclude);
        if (hit.Count == 0) return to;
        var at = hit["position"].AsVector3();
        return at + (from - at).Normalized() * 0.4f;
    }

    private bool Sees(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 to) =>
        _camRay.Cast(space, from, to, RagdollMask, SelfExclude).Count == 0;

    private void UpdateCrashCamera(float dt)
    {
        if (_vrEye != null) { UpdateVrCrashView(dt); return; }
        if (!_crashCam || _camera == null || _ragdoll == null) return;
        _crashTime += dt;
        var body = _ragdoll.Centre;
        _crashLook = _crashLook.Lerp(body, MathX.Damp(12f, dt));
        float dist = _crashAnchor.DistanceTo(body);
        float fov;
        if (_crashTime < 1.8f && dist < 15f)
        {
            // held where it cut to, zooming to keep the body about two metres across the frame
            fov = Mathf.Clamp(Mathf.RadToDeg(2f * Mathf.Atan(CrashFraming / Mathf.Max(dist, 0.5f))), 24f, 70f);
        }
        else
        {
            // then a chase from the side it is already watching from: five metres off and a little
            // above, never straight down on the body, pulled in short of walls
            var side = (_crashAnchor - body) with { Y = 0 };
            side = side.LengthSquared() > 0.04f ? side.Normalized() : _crashSide;
            var from = body + Vector3.Up * 0.8f;
            var wanted = CameraReach(Space, from, body + side * CrashChase + Vector3.Up * 2.2f);
            var space = Space;
            if (wanted.DistanceTo(body) < 3f)
            {
                // boxed in on this side (a wall, the car): swing round a quarter turn and try again
                var round = new Vector3(-side.Z, 0, side.X);
                wanted = CameraReach(space, from, body + round * CrashChase + Vector3.Up * 2.2f);
            }
            // the body down behind something (the bonnet, a kerb): look down on it from higher up
            if (!Sees(space, wanted, body))
                wanted = CameraReach(space, from, body + side * 3.5f + Vector3.Up * 4.5f);
            _crashAnchor = _crashAnchor.Lerp(wanted, MathX.Damp(2.5f, dt));
            fov = 55f;
        }
        // the vehicle that threw or hit the body rolls on, through where the lens was held: never
        // inside it (#751 playtest, the inside of a bus): up over the body instead
        var physics = Space;
        _lensPoint.Position = _crashAnchor;
        _lensPoint.CollisionMask = RagdollMask;
        _lensPoint.Exclude = SelfExclude;
        if (physics.IntersectPoint(_lensPoint, 1).Count > 0)
            _crashAnchor = CameraReach(physics, body + Vector3.Up * 0.8f, body + Vector3.Up * 6f + (_crashAnchor - body) with { Y = 0 });
        _camera.Fov = Mathf.Lerp(_camera.Fov, fov, MathX.Damp(5f, dt));
        var look = _crashLook - _crashAnchor;
        if (look.LengthSquared() > 0.01f && Mathf.Abs(look.Normalized().Y) < 0.99f)
            _camera.GlobalTransform = new Transform3D(Basis.Identity, _crashAnchor).LookingAt(_crashLook, Vector3.Up);
    }

    /// <summary>The body is still: the normal view takes over, blended from where the crash camera was.</summary>
    private void EndCrashCamera()
    {
        if (_vrEye != null) { EndVrCrashView(); return; }
        if (!_crashCam || _camera == null) { _crashCam = false; return; }
        _crashCam = false;
        _crashFrom = _camera.GlobalTransform;
        _crashFromFov = _camera.Fov;
        _crashOut = 1f;
        // third person picks up looking the way the crash camera did; first person, along the body
        var f = -_crashFrom.Basis.Z;
        _viewYaw = _thirdPerson ? Mathf.Atan2(-f.X, -f.Z) : Rotation.Y;
        _lookYaw = 0f;
        _pitch = _thirdPerson ? Mathf.Clamp(Mathf.Asin(Mathf.Clamp(f.Y, -1f, 1f)), -0.7f, 0.3f) : 0f;
    }

    /// <summary>After the normal camera has placed itself this frame: eased in from the crash camera's last shot.</summary>
    private void BlendOutCrashCamera(float dt)
    {
        if (_crashOut <= 0f || _camera == null) return;
        _crashOut = Mathf.Max(0f, _crashOut - dt / 0.9f);
        float t = 1f - _crashOut;
        t = Mathf.SmoothStep(0f, 1f, t);   // t is already in [0, 1] (_crashOut runs 1 to 0): the clamp changes nothing
        _camera.GlobalTransform = _crashFrom.InterpolateWith(_camera.GlobalTransform, t);
        _camera.Fov = Mathf.Lerp(_crashFromFov, _camera.Fov, t);
    }

    // ---- the crash in VR ----
    //
    // The flat crash camera flies, zooms and shakes: in a headset any of those is a lurch the inner
    // ear does not agree with. In VR the player is instead stood at a still spot beside the crash,
    // level, at standing eye height, facing the body, and watches it go with their own head — the
    // rig takes a camera that is not a player's as an anchor followed in position only, with the
    // heading it had when adopted. Every change of spot happens behind a blink (XrRig.Blink).

    private void BeginVrCrashView(Vector3 fwd)
    {
        if (_ragdoll == null || _camera == null) return;
        var body = _ragdoll.Centre;
        var side = Vector3.Up.Cross(fwd).Normalized();
        _vrEye = new Camera3D { Name = "CrashEye", Far = _camera.Far, Near = _camera.Near };
        // not under the player: the rig would take it for the player's own eye and turn it with the head
        var holder = new Node3D { Name = "CrashView", TopLevel = true };
        AddChild(holder);
        holder.AddChild(_vrEye);
        PlaceVrEye(body, new[] { side, -side, -fwd });
        _vrEye.Current = true;
        XR.XrSession.Rig?.Blink();
    }

    /// <summary>
    /// Stands the eye 5.5 m from the body in the first of <paramref name="sides"/> with a clear
    /// view, the ground under it plus standing eye height, turned (yaw only) to face the body.
    /// </summary>
    private void PlaceVrEye(Vector3 body, Vector3[] sides)
    {
        if (_vrEye == null) return;
        var space = Space;
        Vector3 best = body + sides[0] * 5.5f + Vector3.Up * 1.65f;
        float bestRoom = -1f;
        foreach (var side in sides)
        {
            var flat = (side with { Y = 0 }).Normalized();
            var spot = CameraReach(space, body + Vector3.Up * 0.8f, body + flat * 5.5f + Vector3.Up * 0.8f);
            spot.Y = (GroundAt(spot) ?? body.Y - 0.8f) + 1.65f;
            float room = spot.DistanceTo(body);
            bool sees = Sees(space, spot, body);
            if (sees && room > 3f) { best = spot; break; }
            if ((sees ? room + 100f : room) > bestRoom) { bestRoom = sees ? room + 100f : room; best = spot; }
        }
        var look = (body - best) with { Y = 0 };
        float yaw = look.LengthSquared() > 1e-4f ? Mathf.Atan2(-look.X, -look.Z) : Rotation.Y;
        _vrEye.GetParent<Node3D>().GlobalTransform = new Transform3D(new Basis(Vector3.Up, yaw), best);
        _vrSinceCut = 0f;
        _vrBlind = 0f;
    }

    /// <summary>The eye never moves on its own; it cuts (behind a blink) when the body flies too far or out of sight.</summary>
    private void UpdateVrCrashView(float dt)
    {
        if (_vrEye == null || _ragdoll == null) return;
        // a menu or the spectator took the view: give it back to them and stop
        if (GetViewport().GetCamera3D() != _vrEye && !_vrEye.Current) return;
        _vrSinceCut += dt;
        _vrCheck += dt;
        if (_vrCheck < 0.1f) return;
        var body = _ragdoll.Centre;
        var eye = _vrEye.GlobalPosition;
        _vrBlind = Sees(Space, eye, body) ? 0f : _vrBlind + _vrCheck;
        _vrCheck = 0f;
        if (_vrSinceCut < 1.2f || (eye.DistanceTo(body) < 14f && _vrBlind < 0.5f)) return;
        // beside it again, from the side we were on, then round the other ways
        var from = (eye - body) with { Y = 0 };
        var back = from.LengthSquared() > 1e-4f ? from.Normalized() : -GlobalTransform.Basis.Z;
        var round = new Vector3(-back.Z, 0, back.X);
        PlaceVrEye(body, new[] { back, round, -round, -back });
        XR.XrSession.Rig?.Blink();
    }

    /// <summary>The body is still: back into the player's own eyes, behind a blink.</summary>
    private void EndVrCrashView()
    {
        if (_vrEye == null) return;
        _vrEye.GetParent().QueueFree();
        _vrEye = null;
        // first person in VR: the eyes follow the body's heading, which now points along it
        _viewYaw = Rotation.Y;
        _lookYaw = 0f;
        _pitch = 0f;
        if (_camera != null) _camera.Current = true;
        XR.XrSession.Rig?.Blink();
    }
}
