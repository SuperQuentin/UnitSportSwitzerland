using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// The band's instruments played by the hand-object rules (docs/notes/avatar/hand-object-rules.md, #2560):
/// the arms solved to the instrument the way the microphone's are (<c>MicArms</c>), the instrument placed
/// from the hand's grip frame (<c>GripFrame</c>, rule 2: one description builds the fist and places the
/// object), and the playing motion on the beat. A guitarist: the fretting hand (the figure's left, the
/// rig's right) closed on the neck (<see cref="HandGrip.Guitar"/>) at a point of the chest's frame, the
/// strumming hand hovering over the strings near the bridge and moving across them on the beat. A drummer:
/// seated at the kit (<see cref="DrummerRig"/>), both fists on sticks (<see cref="HandGrip.Stick"/>), each
/// wrist solved backwards from its stick's tip on the drum (<c>MicWrist</c>'s iteration, rule 3), so the
/// hand sits where the arm reaches and the tip lands on the head. The kit itself stands on the floor, a
/// child of the figure, not held.
/// </summary>
public static partial class HumanMeshBuilder
{
    /// <summary>Which instrument a figure plays.</summary>
    public enum InstrumentKind { Guitar, Bass, Drums }

    /// <summary>An instrument's arms over a pose: the kind, and the beat as a float (its fraction drives the playing motion).</summary>
    public readonly record struct InstrumentPlay(InstrumentKind Kind, float Beat);

    /// <summary>The neck's grip point in mount space from the chest (x the figure's right, y up, z back): well to the figure's
    /// left, a little down, forward — solved (#2560) so the body hangs at the right hip clear of the
    /// belly and the neck runs up to the figure's left, only slightly forward.</summary>
    private static readonly Vector3 FretFromChest = new(-0.382f, -0.027f, -0.324f);

    /// <summary>A roll about the neck's axis that turns the guitar's face (its -Z, the strings' side) forward and up, towards
    /// the audience, as a held guitar's soundboard faces (#2560, swept with the model viewer). The neck is a tube of the
    /// grip's radius, so the roll keeps the fist on it.</summary>
    private const float GuitarRoll = 3.00f;

    /// <summary>The elbow's bend hint for the fretting arm (the rig's right): solved (#2560) so the
    /// forearm — and the neck it holds — points up and out to the figure's left, only slightly forward.</summary>
    private static readonly Vector3 FretBend = new(-0.171f, -0.089f, 0.039f);

    /// <summary>The elbow's bend hint for the strumming arm (the rig's left): out and down.</summary>
    private static readonly Vector3 StrumBend = new(-0.6f, -0.6f, -0.2f);

    /// <summary>
    /// The wrist that puts a grip's ring centre at <paramref name="at"/>: iterated like the microphone's
    /// (<c>MicWrist</c>), because the hand's frame turns with the forearm, so the wrist is found by a few
    /// passes of the same two-bone solve the pose uses. The anchor is the mesh's origin (<see cref="HandGrip.AtHandle"/> back along the axis from the fingers' middle).
    /// </summary>
    private static Vector3 InstrumentWrist(Vector3 shoulder, Vector3 at, in HandGrip grip, float side, Vector3 bend)
    {
        var inGrip = ToGodot(grip.Centre - grip.Axis * grip.AtHandle);
        var w = at - new Vector3(0f, 0.10f, -0.04f);
        for (int i = 0; i < 10; i++)
        {
            var elbow = Limb.Solve(shoulder, w, UpperArmLength, ForearmLength, bend);
            var map = HandMap(HandBone(elbow, w, side).Basis, side);
            w = at - map * inGrip;
        }
        return w;
    }

    /// <summary>The instrument's arms laid over a pose: both wrists solved to the instrument, the elbows re-solved, the wrists kept off the body. Null: the pose's own arms.</summary>
    private static Rig ApplyInstrument(in Rig rig, InstrumentPlay? play)
    {
        if (play is not { } p) return rig;
        var (elbowL, wristL, elbowR, wristR) = (rig.ElbowL, rig.WristL, rig.ElbowR, rig.WristR);
        if (p.Kind is InstrumentKind.Guitar or InstrumentKind.Bass)
            GuitarArms(rig, p.Beat, ref elbowR, ref wristR, ref elbowL, ref wristL);
        else
            DrumArms(rig, p.Beat, ref elbowL, ref wristL, ref elbowR, ref wristR);
        return rig with
        {
            ElbowL = elbowL, WristL = wristL, ElbowR = elbowR, WristR = wristR,
            HandDir = (wristL - elbowL).Normalized(),
        };
    }

    /// <summary>
    /// The guitarist's arms: the fretting wrist solved backwards from the neck's grip point (rule 3), then the
    /// strumming wrist to a point over the strings of the guitar as the fretting hand actually holds it,
    /// oscillating across them on the beat.
    /// </summary>
    private static void GuitarArms(in Rig rig, float beat, ref Vector3 elbowR, ref Vector3 wristR, ref Vector3 elbowL, ref Vector3 wristL)
    {
        var grip = HandGrip.Guitar;
        // the fretting hand (the figure's left, the rig's right, side +1): the grip's ring centre at the chest's point
        var at = rig.Chest + RigOf(FretFromChest);
        var w = InstrumentWrist(rig.ShoulderR, at, grip, +1f, FretBend);
        w = ClearOfBody(w, rig.Hip, rig.Neck, rig.HeadBase, rig.HeadTop);
        var reach = w - rig.ShoulderR;
        if (reach.Length() > 0.50f) w = rig.ShoulderR + reach.Normalized() * 0.50f;
        wristR = w;
        elbowR = Limb.Solve(rig.ShoulderR, w, UpperArmLength, ForearmLength, FretBend);
        // the guitar as the fretting hand holds it: the node frame the placement uses (GuitarNodeAt), in rig space
        var bone = HandBone(elbowR, wristR, +1f).Basis;
        var frame = GripFrame(grip, wristR, bone, +1f);
        var finger = frame.Basis.X;
        var axis = frame.Basis.Z;
        var node = new Basis(finger, axis, finger.Cross(axis)) * Basis.FromEuler(new Vector3(0f, GuitarRoll, 0f));
        // the strumming hand (the figure's right, the rig's left): over the strings by the bridge
        // (mesh y -0.58), off the face (mesh z -0.10), moving across the strings (mesh x) on the beat,
        // biased out to the figure's right and up (mount +X +Y, rig -X +Y) so the wrist clears the trunk
        float strum = MathF.Sin(beat * MathF.PI * 4f) * 0.035f;
        var over = frame.Origin + node * new Vector3(strum, -0.58f, -0.10f) + new Vector3(-0.07f, 0.06f, 0.02f);
        var wl = Reach(rig.ShoulderL, over, 0.50f);
        wl = ClearOfBody(wl, rig.Hip, rig.Neck, rig.HeadBase, rig.HeadTop);
        wristL = wl;
        elbowL = Limb.Solve(rig.ShoulderL, wl, UpperArmLength, ForearmLength, StrumBend);
    }

    // ---- the drummer ---------------------------------------------------------------------

    /// <summary>The kit's drum tops in mount space (the kit is a child of the figure, authored in the mesh's frame): where the sticks' tips land.</summary>
    private static readonly Vector3 SnareAt = new(0f, 0.62f, -0.50f), HiHatAt = new(-0.48f, 0.85f, -0.55f);

    /// <summary>The stick mesh's tip along its +Y from the origin (the fingers' middle), metres.</summary>
    private const float StickTipAt = 0.262f;

    /// <summary>How far a stick's tip hovers above its drum between hits, metres.</summary>
    private const float StickLift = 0.06f;

    /// <summary>The drum arms' elbow bend hints (rig space), swept with the probe (#2560): the snare arm's tucked in, up
    /// and back; the hi-hat arm's out, up and back — each puts its stick's tip on its drum within a centimetre through
    /// the whole beat, the stick extending along the forearm.</summary>
    private static readonly Vector3 DrumBendItem = new(-0.2f, 0.3f, -0.9f), DrumBendOther = new(0.5f, 0.5f, -0.7f);

    /// <summary>The drummer's seat (the throne's top, perched at its front edge), right hand's rest and right foot's pedal, in mount space from the kit's origin.</summary>
    private static readonly Vector3 DrummerSeatMount = new(0f, 0.43f, 0.05f), DrummerGripMount = new(0.12f, 0.88f, -0.30f), DrummerPegMount = new(0.20f, 0.04f, -0.50f);

    /// <summary>The drummer's back angle above level, rad (near upright, a slight slouch over the kit).</summary>
    private const float DrummerBackAngle = 1.35f;

    /// <summary>The drummer's seated base rig: the pelvis on the throne, the feet on the pedals, the back near upright — author space, like every rig.</summary>
    private static Rig DrummerRig() =>
        RiderRig(RigOf(DrummerSeatMount), RigOf(DrummerGripMount), RigOf(DrummerPegMount), backAngle: DrummerBackAngle);

    /// <summary>The drummer posed at the kit, its arms solved to the sticks on <paramref name="play"/>'s beat.</summary>
    public static void PoseDrummer(SkinnedFigure f, InstrumentPlay play) =>
        PoseRig(f, ApplyInstrument(DrummerRig(), play), Vector3.Zero);

    /// <summary>The mounts of <see cref="PoseDrummer"/>'s figure: what the sticks are placed from.</summary>
    public static GaitMounts MountsForDrummer(InstrumentPlay play) =>
        MountsForRig(ApplyInstrument(DrummerRig(), play));

    /// <summary>How far a hand drops onto its drum within its half beat: 0 up, 1 down (a sine over the half beat's first half).</summary>
    private static float HitDrop(float fraction) => MathF.Sin(MathF.PI * Math.Clamp(fraction / 0.5f, 0f, 1f));

    /// <summary>
    /// The drummer's arms: the item hand (the figure's right) on the snare on every beat, the other on the
    /// hi-hat on every half beat. Each wrist is solved backwards from its stick's tip on the drum head
    /// (rule 3, <c>MicWrist</c>'s iteration), so the hand sits where the arm reaches and the tip lands on the head.
    /// </summary>
    private static void DrumArms(in Rig rig, float beat, ref Vector3 elbowL, ref Vector3 wristL, ref Vector3 elbowR, ref Vector3 wristR)
    {
        float drop = HitDrop(beat - MathF.Floor(beat));
        wristL = DrumWrist(rig.ShoulderL, RigOf(SnareAt + new Vector3(0f, StickLift * (1f - drop), 0f)), -1f, DrumBendItem, ref elbowL, rig);
        float half = beat * 2f;
        float drop2 = HitDrop(half - MathF.Floor(half));
        wristR = DrumWrist(rig.ShoulderR, RigOf(HiHatAt + new Vector3(0f, StickLift * (1f - drop2), 0f)), +1f, DrumBendOther, ref elbowR, rig);
    }

    /// <summary>One drum hand: the wrist searched on the arm's reach sphere for the one whose stick tip lands nearest
    /// <paramref name="tipAt"/> (rig space) — the arm solved backwards from the object (rule 3), robust where
    /// <c>MicWrist</c>'s iteration has no close branch to converge to — then the elbow re-solved, the wrist kept off the body.</summary>
    private static Vector3 DrumWrist(Vector3 shoulder, Vector3 tipAt, float side, Vector3 bend, ref Vector3 elbow, in Rig rig)
    {
        var grip = HandGrip.Stick;
        // the tip in the hand's frame: along the grip's axis past the fingers' middle (MicWrist's own formula), mapped
        // through the hand's own map (HandMap) — HandBone's basis alone would sit the stick off the right hand's fist
        var inGrip = ToGodot(grip.Centre + grip.Axis * (StickTipAt - grip.AtHandle));
        float TipError(Vector3 w)
        {
            var e = Limb.Solve(shoulder, w, UpperArmLength, ForearmLength, bend);
            var map = HandMap(HandBone(e, w, side).Basis, side);
            return (w + map * inGrip).DistanceTo(tipAt);
        }
        // a fibonacci sphere of wrist directions at five arm radii: the best is the branch the iteration would find
        Vector3 best = shoulder + Vector3.Down * 0.4f;
        float bestErr = float.MaxValue;
        const int n = 256;
        foreach (float radius in new[] { 0.30f, 0.36f, 0.42f, 0.48f, 0.50f })
            for (int i = 0; i < n; i++)
            {
                float y = 1f - 2f * (i + 0.5f) / n, r = MathF.Sqrt(MathF.Max(0f, 1f - y * y)), a = i * 2.399963f;
                var w = shoulder + new Vector3(MathF.Cos(a) * r, y, MathF.Sin(a) * r) * radius;
                float err = TipError(w) + 2f * w.DistanceTo(ClearOfBody(w, rig.Hip, rig.Neck, rig.HeadBase, rig.HeadTop));
                if (err < bestErr) { bestErr = err; best = w; }
            }
        // polish: MicWrist's iteration from the best sample, kept only while it improves
        var w2 = best;
        for (int i = 0; i < 6; i++)
        {
            var e = Limb.Solve(shoulder, w2, UpperArmLength, ForearmLength, bend);
            var map = HandMap(HandBone(e, w2, side).Basis, side);
            var next = tipAt - map * inGrip;
            if (TipError(next) >= TipError(w2)) break;
            w2 = next;
        }
        var w3 = Reach(shoulder, w2, 0.50f);
        w3 = ClearOfBody(w3, rig.Hip, rig.Neck, rig.HeadBase, rig.HeadTop);
        elbow = Limb.Solve(shoulder, w3, UpperArmLength, ForearmLength, bend);
        return w3;
    }

    /// <summary>
    /// The guitar's node transform in mount space, from the fretting hand's grip frame and nothing else (rule 2):
    /// the mesh's +Y along the neck towards the headstock, its origin at the fingers' middle (<see cref="HandGrip.AtHandle"/> 0),
    /// rolled about the neck by <see cref="GuitarRoll"/>. The fretting hand is the figure's left, the rig's right
    /// (<see cref="GaitMounts.HandR"/> with <see cref="GaitMounts.BoneBasis"/>).
    /// </summary>
    public static Transform3D GuitarNodeAt(in GaitMounts m)
    {
        var grip = HandGrip.Guitar;
        var frame = GripFrame(grip, m.HandR, m.BoneBasis, +1f);
        var finger = frame.Basis.X;
        var axis = frame.Basis.Z;
        return new Transform3D(new Basis(finger, axis, finger.Cross(axis)) * Basis.FromEuler(new Vector3(0f, GuitarRoll, 0f)),
            frame.Origin - axis * grip.AtHandle);
    }

    /// <summary>
    /// A drumstick's node transform in mount space, from one hand's grip frame (rule 2): the mesh's +Y towards the
    /// tip, its origin at the fingers' middle. <paramref name="itemHand"/>: the rig's left (the figure's right,
    /// <see cref="GaitMounts.HandL"/> with <see cref="GaitMounts.BoneBasisItem"/>), else the rig's right.
    /// </summary>
    public static Transform3D StickNodeAt(in GaitMounts m, bool itemHand) => RodNodeAt(HandGrip.Stick, m, itemHand);

    /// <summary>The same for any rod in one fist, by its grip.</summary>
    public static Transform3D RodNodeAt(in HandGrip grip, in GaitMounts m, bool itemHand)
    {
        var frame = itemHand ? GripFrame(grip, m.HandL, m.BoneBasisItem, -1f) : GripFrame(grip, m.HandR, m.BoneBasis, +1f);
        var finger = frame.Basis.X;
        var axis = frame.Basis.Z;
        return new Transform3D(new Basis(finger, axis, finger.Cross(axis)), frame.Origin - axis * grip.AtHandle);
    }
}
