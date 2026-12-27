using Godot;
using UnitSport.Core;

namespace UnitSport.Concert;

/// <summary>
/// One broadcast camera of a concert (#885): what carries it (<see cref="RigKind"/>), where it may go
/// (a track's two ends, a wire cam's box, a jib's base and arm), and where it is: <see cref="S"/> along a
/// track or a jib's swing, <see cref="Boom"/> a jib's height, <see cref="P"/> a free camera's position,
/// <see cref="Yaw"/>, <see cref="Pitch"/> and <see cref="Fov"/>. Stadium frame. Nobody at it, it moves
/// on its own from the clock (the same on every peer); a player operating it moves it, and its state
/// goes to everyone (<see cref="ConcertService"/>).
/// </summary>
public sealed class CameraRig
{
    public required string Name { get; init; }
    public required RigKind Kind { get; init; }
    /// <summary>A track's ends; a fixed camera's place (A); a jib's base (A); a Steadicam's and a drone's centre (A).</summary>
    public Vector3 A { get; init; }
    public Vector3 B { get; init; }
    /// <summary>A wire cam's box; a jib's arm length (Box.X); a Steadicam's deck; a drone's radius (BoxMax.X) and height range (BoxMax.Y..Z).</summary>
    public Vector3 BoxMin { get; init; }
    public Vector3 BoxMax { get; init; }
    public float Arm { get; init; }
    /// <summary>Where it looks when nobody aims it.</summary>
    public required Func<double, Vector3> Target { get; init; }
    /// <summary>Nothing of it shows (a head-cam).</summary>
    public bool Hidden { get; init; }
    /// <summary>It films the lead artist (<see cref="Target"/> is where they are): the auto-director may take close shots of the singer with it (#2501).</summary>
    public bool OnArtist { get; init; }
    /// <summary>Left to itself it looks out at the crowd: the auto-director takes it only when something happens there (#3058).</summary>
    public bool OnCrowd { get; init; }
    /// <summary>A crew member works it (#985): how far below the lens their feet are (a jib's: at its base); 0 nobody stands at it.</summary>
    public float Crewed { get; init; }
    /// <summary>
    /// A track's rails' top over the floor under them (#2059): 0 on the floor, a riser's or a trestle's height. The
    /// dolly's deck rides <see cref="Carriage"/> over the rails, its lens <see cref="Dolly"/> over the deck.
    /// </summary>
    public float Rise { get; init; }
    /// <summary>How tall a view (metres at its target) it keeps on its own: its zoom follows the distance; 0 rests at <see cref="FovRest"/>.</summary>
    public float Frame { get; init; }
    /// <summary>
    /// A wire cam's no-fly column (#2059): a round stage's rig in the middle of its box, centre (X, Z) and top (Y),
    /// <see cref="ColumnRadius"/> wide; 0 none (an end stage's box stops in front of it).
    /// </summary>
    public Vector3 Column { get; init; }
    public float ColumnRadius { get; init; }

    /// <summary>
    /// The ground it takes on the pitch (#985), stadium frame, <paramref name="margin"/> round its kit and
    /// its operator: a track's rails and dolly, a jib's whole sweep (±70°, the counterweight behind), a
    /// crewed tripod. Null for what flies, rides wires or works on the deck.
    /// </summary>
    public CrewZone? Footprint(float margin = 1f)
    {
        static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
        switch (Kind)
        {
            case RigKind.Rail:
                return CrewZone.Along(Name, Flat(A), Flat(B), 0.9f + margin, 0.9f + margin);
            case RigKind.Jib:
                var dir = Flat(B).Normalized();
                return CrewZone.Along(Name, Flat(A) - dir * (0.3f * Arm), Flat(A) + dir * Arm, Arm * MathF.Sin(Mathf.DegToRad(70f)) + margin, margin);
            case RigKind.Fixed when Crewed > 0 && !Hidden:
                return CrewZone.Along(Name, Flat(A), Flat(A), 0.9f + margin, 0.9f + margin);
            default:
                return null;
        }
    }

    /// <summary>Its lens: the widest and the tightest field of view, and the one it rests at.</summary>
    public float FovWide { get; init; } = 70f;
    public float FovTight { get; init; } = 8f;
    public float FovRest { get; init; } = 45f;

    /// <summary>
    /// A head-cam's mount, set every frame from the artist's posed head (<see cref="ConcertCameras"/>, smoothed): every
    /// peer poses the artists from the same beat, so every peer computes the same; its look is relative to it.
    /// </summary>
    public Transform3D Mount = Transform3D.Identity;

    /// <summary>
    /// The shot the auto-director has asked of it (#2501, <see cref="ConcertCameras"/>): <see cref="ShotBlend"/> 1 while it has one,
    /// <see cref="ShotAt"/> the subject, <see cref="ShotView"/> how tall a view to keep there, m, with no lens tighter than
    /// <see cref="ShotMinFov"/>. These are goals: the camera travels to them within its limits (<see cref="RigMotion"/>).
    /// </summary>
    public float ShotBlend, ShotView;
    public Vector3 ShotAt;
    /// <summary>
    /// A shot on the lead that has taken in somebody else standing in its frame (another artist or a
    /// player on the deck): 0..1 how much the framing films the two of them instead of the lead alone
    /// (<see cref="ConcertCameras"/>, which eases it and moves <see cref="ShotAt"/>/<see cref="ShotView"/>).
    /// </summary>
    public float ShotPair;
    public const float ShotMinFov = 2.4f;
    /// <summary>
    /// The tightest field of view a shot asks of this rig, degrees: a box lens on a platform goes long, a camera on a track, an arm or a cable less,
    /// a hand-carried or flying one hardly at all. The director passes a shot it cannot take from where it stands to another rig.
    /// </summary>
    public float ShotTight => Kind switch
    {
        RigKind.Rail or RigKind.Jib or RigKind.Wire => 5f, RigKind.Drone => 12f, RigKind.Steadicam => 14f, _ => ShotMinFov,
    };
    /// <summary>
    /// Where the shot wants the camera itself (#2501): a track's <see cref="S"/>, a jib's swing and boom, a wire cam's place, so a shot of the singer is
    /// taken from the front; <see cref="ShotMove"/> on while it does.
    /// </summary>
    public bool ShotMove;
    public float ShotS, ShotBoom;
    public Vector3 ShotP;
    /// <summary>Who <see cref="ShotPair"/> has taken in, eased, so a change of companion is a travel.</summary>
    public Vector3 PairAt;
    /// <summary>Whom the shot holds (<see cref="PairFraming"/>), and whether a two-shot with the guest still finds them level with the lead.</summary>
    public PairState PairState;
    public bool TwoLevel;
    /// <summary>For the checks: who the last frame's decision took in (their feet; null nobody), how much deeper than the lead they stand along the lens's axis and how deep the lead is, m.</summary>
    public Vector3? PairTaken;
    public float PairGap, PairLeadDepth;

    /// <summary>What the cut's technique adds to the shot, or to the rig's own path (<see cref="ShotGrammar"/>).</summary>
    public TechniqueMove Style = TechniqueMove.None;
    /// <summary>The lens's roll, rad.</summary>
    public float Roll;
    /// <summary>A Steadicam's place as its operator walks it (<see cref="SteadicamPlan"/>): the rig is there, and its own limits already held.</summary>
    public Vector3? Carried;
    /// <summary>The box a carried camera stays in (rig frame): its follower brakes for the deck's edges, not only for where its operator is.</summary>
    public (System.Numerics.Vector3 Min, System.Numerics.Vector3 Max)? CarryBox { get; set; }
    /// <summary>The operator is still on the way to the cut's mark.</summary>
    public bool Walking;
    /// <summary>The state an operator elsewhere sent last: the camera follows it.</summary>
    public float[]? Relay;

    private RigMotion _motion;
    private bool _held;
    /// <summary>For how long after another player's hands it may still brake as hard as they moved it, s.</summary>
    private float _loose;
    /// <summary>Its travel has ends it may not pass: each axis brakes on its own.</summary>
    private bool Bounded => Kind is RigKind.Rail or RigKind.Wire or RigKind.Jib;

    /// <summary>Whether the camera has arrived: its travel, its aim and its lens are on their goals.</summary>
    public bool Settled { get; private set; }

    /// <summary>How far from the middle of the stadium another peer's drone is believed, m.</summary>
    private const float DroneReach = 1000f;

    /// <summary>How far an operator may turn a head-cam from the way the head faces: yaw, pitch (radians).</summary>
    public const float HeadYaw = 0.6f, HeadPitch = 0.4f;

    // where it is now
    public float S, Boom = 0.5f;
    public Vector3 P;
    public float Yaw, Pitch, Fov = 45f;
    /// <summary>The player operating it (a peer id; offline 1), 0 when it runs on its own.</summary>
    public long Operator;
    /// <summary>This frame the camera looks and zooms at once where its shot wants (a cut onto it): never its place.</summary>
    public bool FramedNow;

    /// <summary>Where the lens is for the current state.</summary>
    public Vector3 Position => Kind switch
    {
        // a hair past an end is the buffer a dolly gives into: cut off there, a follower's last creep would stop dead
        RigKind.Rail => A.Lerp(B, Mathf.Clamp(S, -0.02f, 1.02f)),
        RigKind.Jib => JibHead(),
        RigKind.Fixed => A,
        RigKind.Head => Mount.Origin,
        _ => P,
    };

    private Vector3 JibHead()
    {
        // the arm swings round the base (S, -1..1 is ±70°) and booms (0 low, 1 high)
        float swing = S * Mathf.DegToRad(70f), lift = Mathf.Lerp(-0.25f, 0.9f, Boom);
        var dir = new Vector3(MathF.Sin(swing) * MathF.Cos(lift), MathF.Sin(lift), MathF.Cos(swing) * MathF.Cos(lift));
        return A + new Vector3(0, 1.8f, 0) + Turn(dir) * Arm;
    }

    /// <summary>Whether a jib looking at <paramref name="at"/> from <paramref name="lens"/> looks back along its own arm: it would film itself.</summary>
    public bool ArmInView(Vector3 lens, Vector3 at) =>
        Kind == RigKind.Jib && (A + new Vector3(0, 1.8f, 0) - lens).Normalized().Dot((at - lens).Normalized()) > MathF.Cos(Mathf.DegToRad(60f));

    /// <summary>
    /// A lead near its base is seen past the arm: the jib goes to the nearest swing from <paramref name="from"/> (where it is, so it stays on its side of
    /// them) that keeps the arm out of the picture of <paramref name="seen"/>.
    /// </summary>
    private void ClearArm(Vector3 seen, float from)
    {
        if (!ArmInView(JibHead(), seen)) return;
        float wanted = S, best = float.MaxValue, at = wanted;
        for (int k = 0; k <= 40; k++)
        {
            S = -1f + k / 20f;
            if (MathF.Abs(S - from) < best && !ArmInView(JibHead(), seen)) (best, at) = (MathF.Abs(S - from), S);
        }
        S = at;
    }

    /// <summary>A jib's arm points along B (from its base) at swing 0.</summary>
    private Vector3 Turn(Vector3 d)
    {
        float yaw = Mathf.Atan2(B.X, B.Z);
        return d.Rotated(Vector3.Up, yaw);
    }

    /// <summary>The camera's look, from its yaw and pitch (−Z forward at yaw 0).</summary>
    public Basis Basis => Kind == RigKind.Head ? Mount.Basis * Basis.FromEuler(new Vector3(Pitch, Yaw, 0)) : Basis.FromEuler(new Vector3(Pitch, Yaw, Roll));

    /// <summary>Aims it at a point (an unoperated camera follows its target).</summary>
    public void AimAt(Vector3 at) => (Yaw, Pitch) = Look(at);

    /// <summary>The yaw and pitch that look at a point from where the lens is.</summary>
    private (float, float) Look(Vector3 at)
    {
        var d = at - Position;
        if (d.LengthSquared() < 1e-4f) return (Yaw, Pitch);
        return (Mathf.Atan2(-d.X, -d.Z), Mathf.Atan2(d.Y, new Vector2(d.X, d.Z).Length()));
    }

    /// <summary>
    /// Nobody at it (#2597): works out where it should be and what it should see at <paramref name="t"/> (its own path, or the shot asked
    /// of it) and moves there within its limits; <paramref name="snap"/> (the first frame, a jump of the clock, a check's held shot) puts
    /// it there at once.
    /// </summary>
    public void Step(double t, float dt, bool snap)
    {
        _held = false;
        Relay = null;
        if (Kind == RigKind.Head)
        {
            // straight out of the artist's eyes
            Yaw = Pitch = Roll = 0f;
            Fov = FovRest;
            Settled = true;
            return;
        }
        var limits = RigMotion.Limits(Kind, Style.Whip, Style.Crash);
        if (_loose > 0f)
        {
            // just let go at speed: it brakes as hard as it was moved, or it would run off the end of its travel
            _loose -= dt;
            limits = limits with { Move = limits.Move with { Accel = RigMotion.Relayed(Kind).Move.Accel } };
        }
        float s0 = S, b0 = Boom;
        var p0 = P;
        Idle(t);
        bool shot = ShotBlend > 0f && ShotMove;
        if (shot)
            switch (Kind)
            {
                case RigKind.Rail: S = ShotS; break;
                case RigKind.Jib: S = ShotS; Boom = ShotBoom; break;
                case RigKind.Wire: P = Clear(ShotP); break;
            }
        var style = Style;
        if (Kind != RigKind.Fixed && (style.Arc != 0f || style.Slide != 0f || style.Push != 0f || style.Height != 0f))
        {
            // the technique's travel, round, along, nearer and up from where the shot (or its own path) has it, as far as the rig can go
            var subject = ShotBlend > 0f ? ShotAt : Target(t);
            var from = (Position - subject).Rotated(Vector3.Up, style.Arc);
            var right = from.Cross(Vector3.Down).Normalized();
            Reach(subject + from * (1f - style.Push) + right * style.Slide + Vector3.Up * style.Height);
        }
        if (Carried is { } c) P = c;
        if (Kind == RigKind.Jib) ClearArm(ShotBlend > 0f && ShotView > 0f ? ShotAt : Target(t), s0);
        var goal = Travel();
        (S, Boom, P) = (s0, b0, p0);
        if (snap) _motion.Reset(goal.ToNumerics(), Yaw, Pitch, Fov, Roll);
        // a carried camera follows its operator within its own limits too: whatever their feet do, the picture never jerks
        var now = Kind == RigKind.Wire && ColumnRadius > 0 ? _motion.MoveRound(Clear(goal).ToNumerics(), Column.ToNumerics(), ColumnRadius, limits.Move, dt).ToGodot()
            : _motion.Move(goal.ToNumerics(), limits.Move, dt, Bounded, Carried != null ? CarryBox : WireBox).ToGodot();
        Travelled(now);

        var at = Target(t);
        float fov = Frame > 0 ? Lens(Frame, at, FovTight) : FovRest;
        if (ShotBlend > 0f && ShotView > 0f)
        {
            // a shot on the singer or a guest, no lens tighter than the shot's own limit
            at = ShotAt;
            fov = Lens(ShotView * style.View, at, ShotTight);
        }
        else if (style.View != 1f) fov = Mathf.Clamp(Mathf.RadToDeg(2f * MathF.Atan(MathF.Tan(Mathf.DegToRad(fov) / 2f) * style.View)), FovTight, FovWide);
        // off the subject by so much of the view's height, across and up the frame
        var aim = at;
        if (style.AimX != 0f || style.AimY != 0f)
        {
            var to = at - Position;
            float high = 2f * to.Length() * MathF.Tan(Mathf.DegToRad(fov) / 2f);
            var across = to.Cross(Vector3.Up).Normalized();
            aim += across * (style.AimX * high) + Vector3.Up * (style.AimY * high);
        }
        // past the pivot no swing sees them clear of the arm: it looks on past its own head instead, out from the pivot
        if (Kind == RigKind.Jib && ArmInView(Position, aim)) aim = (Position * 2f - A) with { Y = Position.Y };
        var (yaw, pitch) = Look(aim);
        if (snap || FramedNow) _motion.ResetLook(yaw, pitch, fov, style.Roll);
        (Yaw, Pitch) = _motion.Aim(yaw, pitch, limits.Pan, dt);
        Fov = _motion.Zoom(fov, limits.Zoom, dt);
        Roll = _motion.Roll(style.Roll, limits.Roll, dt);
        Settled = !Walking && now.DistanceTo(goal) < 0.4f && MathF.Abs(MathF.IEEERemainder(yaw - Yaw, MathF.Tau)) + MathF.Abs(pitch - Pitch) < Mathf.DegToRad(Fov) * 0.2f
            && MathF.Abs(MathF.Log(Fov / fov)) < 0.1f;
    }

    private float Lens(float view, Vector3 at, float tight) =>
        Mathf.Clamp(Mathf.RadToDeg(2f * MathF.Atan(view / 2f / Math.Max(1f, at.DistanceTo(Position)))), tight, FovWide);

    /// <summary>
    /// Somebody operates it from another machine: it follows the state they last sent, within limits, never jumping to it.
    /// </summary>
    public void Follow(float dt)
    {
        if (Relay is not { } v) { Hold(); return; }
        _held = false;
        _loose = 3f;
        var limits = RigMotion.Relayed(Kind);
        float s0 = S, b0 = Boom;
        var p0 = P;
        S = Mathf.Clamp(v[0], -1.02f, 1.02f); Boom = Mathf.Clamp(v[1], 0f, 1f); P = new Vector3(v[2], v[3], v[4]);
        // a state off the wire: never out of where this camera can be
        if (Kind == RigKind.Drone) P = P.Clamp(new Vector3(-DroneReach, 3f, -DroneReach), new Vector3(DroneReach, BoxMax.Z, DroneReach));
        if (Kind == RigKind.Wire) P = Clear(P);
        if (Kind == RigKind.Steadicam) P = P.Clamp(BoxMin with { Y = P.Y }, BoxMax with { Y = P.Y });
        var goal = Travel();
        (S, Boom, P) = (s0, b0, p0);
        if (Kind != RigKind.Head)
            Travelled(Kind == RigKind.Wire && ColumnRadius > 0 ? _motion.MoveRound(goal.ToNumerics(), Column.ToNumerics(), ColumnRadius, limits.Move, dt).ToGodot()
                : _motion.Move(goal.ToNumerics(), limits.Move, dt, Bounded, WireBox).ToGodot());
        (Yaw, Pitch) = _motion.Aim(v[5], Mathf.Clamp(v[6], -1.45f, 1.2f), limits.Pan, dt);
        Fov = _motion.Zoom(Mathf.Clamp(v[7], FovTight, FovWide), limits.Zoom, dt);
        Roll = _motion.Roll(0f, limits.Roll, dt);
        Settled = false;
    }

    /// <summary>This player's hands are on it: its motion starts from wherever they leave it.</summary>
    public void Hold()
    {
        _motion.Reset(Travel().ToNumerics(), Yaw, Pitch, Fov, Roll = 0f);
        _held = true;
        Settled = true;
    }

    /// <summary>Where the camera is in the metres it travels in: a track's length, a jib tip's arcs, its place in space.</summary>
    private Vector3 Travel() => Kind switch
    {
        RigKind.Rail => new Vector3(S * A.DistanceTo(B), 0f, 0f),
        RigKind.Jib => new Vector3(S * SwingArc, Boom * BoomArc, 0f),
        RigKind.Fixed => A,
        _ => P,
    };

    private void Travelled(Vector3 v)
    {
        switch (Kind)
        {
            case RigKind.Rail: S = v.X / Math.Max(0.01f, A.DistanceTo(B)); break;
            case RigKind.Jib: S = v.X / SwingArc; Boom = v.Y / BoomArc; break;
            case RigKind.Wire: P = v.Clamp(BoxMin, BoxMax); break;
            case RigKind.Steadicam or RigKind.Drone: P = v; break;
        }
    }

    /// <summary>The metres the jib's head goes for a whole unit of its swing and of its boom.</summary>
    private float SwingArc => Arm * Mathf.DegToRad(70f);
    private float BoomArc => Arm * 1.15f;

    /// <summary>Puts its travel as near a point as its kind allows: along the track, on the jib's arm, in the wire's box.</summary>
    public void Reach(Vector3 to)
    {
        switch (Kind)
        {
            case RigKind.Rail:
                var ab = B - A;
                S = Mathf.Clamp((to - A).Dot(ab) / Math.Max(0.01f, ab.LengthSquared()), 0f, 1f);
                break;
            case RigKind.Jib:
                var v = (to - A - new Vector3(0, 1.8f, 0)).Rotated(Vector3.Up, -Mathf.Atan2(B.X, B.Z));
                S = Mathf.Clamp(Mathf.Atan2(v.X, v.Z) / Mathf.DegToRad(70f), -1f, 1f);
                Boom = Mathf.Clamp(Mathf.InverseLerp(-0.25f, 0.9f, Mathf.Atan2(v.Y, new Vector2(v.X, v.Z).Length())), 0f, 1f);
                break;
            case RigKind.Wire: P = Clear(to); break;
            case RigKind.Drone: P = to with { Y = Mathf.Clamp(to.Y, 3f, BoxMax.Z) }; break;
        }
    }

    /// <summary>Where the lens goes on its own at a moment.</summary>
    private void Idle(double t)
    {
        float s(double rate, float ph = 0) => MathF.Sin((float)(t * rate) + ph);
        switch (Kind)
        {
            case RigKind.Rail: S = 0.5f + 0.5f * s(0.12); break;
            case RigKind.Jib: S = 0.8f * s(0.17); Boom = 0.5f + 0.45f * s(0.11, 1f); break;
            case RigKind.Wire when ColumnRadius > 0:
                // round the stage's rig, never through it: an orbit that breathes in and out
                float o = (float)(t * 0.05), far = Math.Max(ColumnRadius, Math.Min(BoxMax.X - Column.X, BoxMax.Z - Column.Z));
                float rad = Mathf.Lerp(ColumnRadius, far, 0.5f + 0.5f * s(0.07));
                P = new Vector3(Column.X + rad * MathF.Cos(o), Mathf.Lerp(BoxMin.Y, BoxMax.Y, 0.5f + 0.4f * s(0.05, 2f)), Column.Z + rad * MathF.Sin(o)).Clamp(BoxMin, BoxMax);
                break;
            case RigKind.Wire:
                P = new Vector3(Mathf.Lerp(BoxMin.X, BoxMax.X, 0.5f + 0.45f * s(0.07)), Mathf.Lerp(BoxMin.Y, BoxMax.Y, 0.5f + 0.4f * s(0.05, 2f)),
                    Mathf.Lerp(BoxMin.Z, BoxMax.Z, 0.5f + 0.45f * s(0.09, 1f)));
                break;
            case RigKind.Steadicam:
                P = A;
                break;
            case RigKind.Drone:
                float a = (float)(t * 0.05);
                P = A + new Vector3(BoxMax.X * MathF.Cos(a), Mathf.Lerp(BoxMax.Y, BoxMax.Z, 0.5f + 0.5f * s(0.03)), BoxMax.X * MathF.Sin(a));
                break;
        }
    }

    private (System.Numerics.Vector3, System.Numerics.Vector3)? WireBox => Kind == RigKind.Wire ? (BoxMin.ToNumerics(), BoxMax.ToNumerics()) : null;

    /// <summary>A wire cam's point pushed out of its no-fly column (<see cref="Column"/>), then kept in its box.</summary>
    private Vector3 Clear(Vector3 p)
    {
        if (ColumnRadius > 0 && p.Y < Column.Y)
        {
            var d = new Vector2(p.X - Column.X, p.Z - Column.Z);
            if (d.LengthSquared() < ColumnRadius * ColumnRadius)
            {
                d = d.LengthSquared() < 1e-4f ? Vector2.Right : d.Normalized();
                p = new Vector3(Column.X + d.X * ColumnRadius, p.Y, Column.Z + d.Y * ColumnRadius);
            }
        }
        return p.Clamp(BoxMin, BoxMax);
    }

    /// <summary>
    /// The operator's hands for a frame: <paramref name="move"/> (x right, y forward, the stick or WASD),
    /// <paramref name="rise"/> (up −1..1), <paramref name="look"/> (yaw, pitch in radians), <paramref name="zoom"/> (in &gt; 0).
    /// Clamped to what the rig allows.
    /// </summary>
    public void Drive(Vector2 move, float rise, Vector2 look, float zoom, float dt)
    {
        if (Kind == RigKind.Head)
        {
            // a look round the way the head faces, and the zoom: the artist carries it
            Yaw = Mathf.Clamp(Yaw - look.X, -HeadYaw, HeadYaw);
            Pitch = Mathf.Clamp(Pitch - look.Y, -HeadPitch, HeadPitch);
            Fov = Mathf.Clamp(Fov * MathF.Exp(-zoom * dt * 1.2f), FovTight, FovWide);
            return;
        }
        Yaw -= look.X;
        Pitch = Mathf.Clamp(Pitch - look.Y, -1.45f, 1.2f);
        Fov = Mathf.Clamp(Fov * MathF.Exp(-zoom * dt * 1.2f), FovTight, FovWide);
        // movement relative to where the camera looks, flat
        var fwd = new Vector3(-MathF.Sin(Yaw), 0, -MathF.Cos(Yaw));
        var right = new Vector3(MathF.Cos(Yaw), 0, -MathF.Sin(Yaw));
        switch (Kind)
        {
            case RigKind.Rail:
                // along the track by the stick's push projected on it
                var track = (B - A) with { Y = 0 };
                float len = Math.Max(1f, track.Length());
                var wish = right * move.X + fwd * move.Y;
                S = Mathf.Clamp(S + wish.Dot(track / len) * 6f * dt / len, 0f, 1f);
                break;
            case RigKind.Jib:
                S = Mathf.Clamp(S + move.X * 0.6f * dt, -1f, 1f);
                Boom = Mathf.Clamp(Boom + (move.Y + rise) * 0.4f * dt, 0f, 1f);
                break;
            case RigKind.Wire:
            case RigKind.Drone:
            case RigKind.Steadicam:
                float speed = Kind == RigKind.Steadicam ? 2.5f : 9f;
                var p = P + (right * move.X + fwd * move.Y) * speed * dt + Vector3.Up * (Kind == RigKind.Steadicam ? 0 : rise * speed * 0.6f * dt);
                P = Kind switch
                {
                    RigKind.Wire => Clear(p),
                    // anywhere on the deck it was walked to, never off it
                    RigKind.Steadicam => p.Clamp(BoxMin with { Y = p.Y }, BoxMax with { Y = p.Y }),
                    _ => p with { Y = Mathf.Clamp(p.Y, BoxMax.Y, BoxMax.Z) },
                };
                break;
        }
    }

    /// <summary>The state as the wire carries it: eight floats.</summary>
    public float[] Pack() => new[] { S, Boom, P.X, P.Y, P.Z, Yaw, Pitch, Fov };

    public void Unpack(float[] v)
    {
        if (v.Length < 8) return;
        S = v[0]; Boom = v[1]; P = new Vector3(v[2], v[3], v[4]); Yaw = v[5]; Pitch = v[6]; Fov = v[7];
    }

    /// <summary>The cameras' names, by number (what <see cref="For"/> builds, in its order).</summary>
    public static readonly string[] Names =
    {
        "FOH long lens", "Pit dolly", "Side track", "Wire cam", "Jib", "Steadicam", "Crowd", "Wide FOH", "Wide far stand", "Drone", "Artist POV",
        "Steadicam 2",
    };

    /// <summary>
    /// A tripod's lens over its platform, a dolly's over the dolly's deck, and the deck over the rails' top (its
    /// wheels; <see cref="ConcertCameras"/> draws them so).
    /// </summary>
    public const float Tripod = 1.35f, Dolly = 1.29f, Carriage = 0.2f;

    /// <summary>
    /// A concert's camera rigs, placed from its stage: the order is the cameras' numbers. <paramref name="floor"/>
    /// is the floor's height at a point of the stadium frame (a stadium's protection floor, an arena's, an open
    /// air's slope; 0 without): the tracks and the jib stand on it, never sunk under it or floating over it (#2059).
    /// </summary>
    /// <remarks>
    /// <paramref name="artistAt"/> is where the lead artist is now (their head, smoothed; null until posed): what the
    /// cameras on the artist aim at, so they follow them; without it, the lead's mark on the deck.
    /// </remarks>
    public static List<CameraRig> For(StagePlan plan, Func<Vector2, float>? floor = null, Func<Vector3?>? artistAt = null)
    {
        floor ??= _ => 0f;
        float Floor(Vector3 p) => floor(new Vector2(p.X, p.Z));
        var e = plan.Event;
        var s = e.Stadium;
        float h = e.DeckHeight, hw = e.Width / 2, d = plan.Round ? 0 : e.Depth;
        Vector3 Sp(float x, float y, float z) => plan.StagePoint(x, y, z);
        var artist = Sp(0, h + 1.5f, plan.Round ? 0 : -d * 0.35f);
        Func<double, Vector3> onArtist = artistAt == null ? _ => artist : _ => artistAt() ?? artist;
        float hu = s.FrontHalfU - 4f, hv = s.FrontHalfV - 4f;
        // the deck's front edge along the stage's axis: a round deck's is half its width out
        float front = plan.Round ? hw : 0f;
        // the platforms' cameras on tripods (#985), their operators behind them
        var across = Sp(1, 0, 0) - Sp(0, 0, 0);
        var lift = new Vector3(0, Tripod, 0);
        var fohDeck = plan.FohCamera;
        // the side track beside the deck, on the floor: an arena's is narrow, its seats come close (#985)
        bool sideways = e.Layout is StageLayout.SideEast or StageLayout.SideWest;
        float track = Math.Min(hw + 6f, (sideways ? s.FrontHalfV : s.FrontHalfU) - 2.2f);
        // and short of the floor's far corners (cut off by the seats) ahead of the deck
        float trackEnd = Math.Min(plan.Round ? 30f : 45f, (plan.Round ? s.FrontHalfV : 2 * (sideways ? s.FrontHalfU : s.FrontHalfV) - 1.5f - d) - 3f - s.FrontCorner);
        // a track between two points of the floor (stage frame), its lens at least `lens` up (stage frame) and
        // `over` over the floor: the rails on the floor, or on a riser or a trestle that tall (#2059)
        CameraRig Track(string name, float x0, float z0, float x1, float z1, float lens, float over, Func<double, Vector3> target, float fov, float frame, bool onArtist = false)
        {
            Vector3 a = Sp(x0, 0, z0), b = Sp(x1, 0, z1);
            float fa = Floor(a), fb = Floor(b), under = (fa + fb) / 2;
            float rise = Math.Max(0f, Math.Max(lens, under + over) - under - Dolly - Carriage);
            float up = rise + Carriage + Dolly;
            return new CameraRig
            {
                Name = name, Kind = RigKind.Rail, A = a + Vector3.Up * (fa + up), B = b + Vector3.Up * (fb + up), Rise = rise,
                Target = target, FovRest = fov, Frame = frame, Crewed = Dolly, OnArtist = onArtist,
            };
        }
        // a thrust's catwalk runs out through the pit: the pit dolly's track keeps to stage left of it
        float pitEnd = e.Layout == StageLayout.Thrust ? -3.2f : hw - 2f;
        // the wire cam's box under the roof's underside (where its cables are anchored), clear of the stage:
        // in front of an end stage's roof, flown PA and screens, round a round stage's rig
        float underside = s.RoofInner - s.RoofThickness, top = Math.Min(26f, underside - 4f), bottom = Math.Min(7f, top - 2f);
        var lo = new Vector3(-hu, bottom, -hv);
        var hi = new Vector3(hu, top, hv);
        if (!plan.Round)
        {
            var stop = Sp(0, 0, front + 6f);
            var ahead = Sp(0, 0, 1) - Sp(0, 0, 0);
            if (MathF.Abs(ahead.X) > MathF.Abs(ahead.Z))
            {
                if (ahead.X > 0) lo.X = Math.Min(Math.Max(lo.X, stop.X), hi.X - 4f);
                else hi.X = Math.Max(Math.Min(hi.X, stop.X), lo.X + 4f);
            }
            else if (ahead.Z > 0) lo.Z = Math.Min(Math.Max(lo.Z, stop.Z), hi.Z - 4f);
            else hi.Z = Math.Max(Math.Min(hi.Z, stop.Z), lo.Z + 4f);
        }
        var centre = Sp(0, 0, 0);
        // the deck as a box of the stadium frame (the stage's axes are the pitch's): where a Steadicam walks
        Vector3 c0 = Sp(-hw, h, plan.Round ? -hw : -e.Depth), c1 = Sp(hw, h, plan.Round ? hw : 0f);
        Vector3 deckLo = new(Math.Min(c0.X, c1.X), h, Math.Min(c0.Z, c1.Z)), deckHi = new(Math.Max(c0.X, c1.X), h, Math.Max(c0.Z, c1.Z));
        CameraRig Steadicam(string name, float side) => new()
        {
            Name = name, Kind = RigKind.Steadicam, A = Sp(side * hw * 0.72f, h + 1.6f, plan.Round ? hw * 0.6f : -3f),
            BoxMin = deckLo, BoxMax = deckHi, Target = onArtist, FovRest = 60f, Crewed = 1.6f, OnArtist = true,
        };
        var list = new List<CameraRig>
        {
            new() { Name = "FOH long lens", Kind = RigKind.Fixed, A = fohDeck + lift - across * 0.7f, Target = onArtist, FovRest = 14f, FovTight = 4f, Frame = 6f, Crewed = Tripod, OnArtist = true },
            // the pit dolly's lens a metre over the deck: under it, the deck's edge hid the artist, and just over
            // it the floor lights along the edge hid their legs
            Track("Pit dolly", -hw + 2f, front + 1.3f, pitEnd, front + 1.3f, h + 1.1f, 0f, onArtist, 40f, 0f, onArtist: true),
            // the side track on a trestle, its lens over the crowd's heads looking down past them at the artist (on
            // the floor it filmed the backs of heads); its zoom keeps the artist's size from both ends
            // in the round it runs along the deck's side, between its corner towers' lines of sight
            Track("Side track", -track, plan.Round ? 3f - hw : 4f, -track, plan.Round ? hw - 3f : trackEnd, h + 4f, 6.5f, onArtist, 35f, 7f, onArtist: true),
            new()
            {
                Name = "Wire cam", Kind = RigKind.Wire, P = ((lo + hi) / 2) with { Y = Math.Clamp(16f, bottom, top) },
                BoxMin = lo, BoxMax = hi, Target = onArtist, FovRest = 55f, Frame = 10f, OnArtist = true,
                // a round stage's rig: its corner towers and flown PA (hw + 3.2 out each way) and the canopy over its grid
                Column = plan.Round ? new Vector3(centre.X, e.RoofHeight + 4f, centre.Z) : default, ColumnRadius = plan.Round ? (hw + 4f) * 1.42f : 0f,
            },
            new()
            {
                Name = "Jib", Kind = RigKind.Jib, A = Sp(hw * 0.55f, 0f, front + 7f) + Vector3.Up * Floor(Sp(hw * 0.55f, 0f, front + 7f)),
                B = Sp(0, 0, front - 1f) - Sp(hw * 0.55f, 0f, front + 7f), Arm = 9f, Target = onArtist, FovRest = 42f, Crewed = 1f, OnArtist = true,
            },
            // the steadicam works the deck's front corner, the crowd camera on the other: never between the artist and the crowd
            Steadicam("Steadicam", 1f),
            new() { Name = "Crowd", Kind = RigKind.Fixed, A = Sp(-(hw - 1.2f), h + 2.2f, plan.Round ? hw - 1.2f : -0.8f), Target = _ => Sp(0, 1.5f, 25f), FovRest = 70f, OnCrowd = true },
            new() { Name = "Wide FOH", Kind = RigKind.Fixed, A = fohDeck + lift + across * 0.7f, Target = _ => Sp(0, h + 4f, -d * 0.5f), FovRest = 50f, Crewed = Tripod },
            // on its tower out on the floor; with no room for one, on the front of house platform's middle
            new() { Name = "Wide far stand", Kind = RigKind.Fixed, A = (plan.FarCamera ?? fohDeck) + lift, Target = _ => Sp(0, h + 3f, -d * 0.5f), FovRest = 45f, Crewed = Tripod },
            new()
            {
                Name = "Drone", Kind = RigKind.Drone, A = Vector3.Zero, P = new Vector3(120f, 70f, 0),
                BoxMax = new Vector3(120f, 45f, 110f), Target = _ => new Vector3(0, 5f, 0), FovRest = 55f,
            },
            // the artist's own head-cam: nothing to see of it; it rides the lead's head (Mount), from their mark until posed
            new()
            {
                Name = "Artist POV", Kind = RigKind.Head, A = artist, Mount = new Transform3D(Basis.LookingAt(Sp(0, 0, 1) - Sp(0, 0, 0), Vector3.Up), artist),
                Target = _ => Sp(0, 2f, 30f), FovRest = 75f, Hidden = true, OnCrowd = true,
            },
            Steadicam("Steadicam 2", -1f),
        };
        foreach (var r in list)
        {
            r.Fov = r.FovRest;
            if (r.Kind == RigKind.Steadicam) r.P = r.A;
            if (r.Kind == RigKind.Wire) r.P = r.Clear(r.P);
        }
        return list;
    }
}

/// <summary>Between Godot's vectors and the plain ones <see cref="CameraMotion"/> works in.</summary>
internal static class MotionVectors
{
    public static System.Numerics.Vector3 ToNumerics(this Vector3 v) => new(v.X, v.Y, v.Z);
    public static Vector3 ToGodot(this System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
}
