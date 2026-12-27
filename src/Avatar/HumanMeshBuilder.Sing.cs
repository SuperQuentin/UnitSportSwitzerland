using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// Singing along (#2501, docs/notes/concert/sing-along.md): the Sing emote's gentle sway for when no music is
/// near, the microphone arm that is laid over any move (<see cref="DanceParams.Mic"/>), the moves that can take it,
/// and the special moves of a new best pogo combo (a spin jump, a knee slide, a star jump).
/// </summary>
public static partial class HumanMeshBuilder
{
    // ---- the microphone arm --------------------------------------------------------------------

    /// <summary>
    /// Where the grille's centre is held relative to the mouth (<see cref="MouthOf"/>), in the figure's own frame (mounts face -Z, +X its right):
    /// 7 cm away, a little to the side and under the lips, so the mouth stays in sight (#2546); and relative to the chest, lowered between phrases.
    /// </summary>
    public static readonly Vector3 MicAtMouth = new(0.05f, -0.025f, -0.045f), MicAtChest = new(0.09f, 0.04f, -0.30f);

    /// <summary>The mouth in the rig's own space (+Z forward): the head's middle, down and forward (<c>FootPlayer.MouthPoint</c> is the same in mount space).</summary>
    internal static Vector3 MouthOf(Vector3 headBase, Vector3 headTop) => (headBase + headTop) * 0.5f + new Vector3(0f, -0.045f, 0.10f);

    /// <summary>A mount-space (facing -Z) offset in the rig's space (facing +Z): the half turn about the vertical.</summary>
    private static Vector3 RigOf(Vector3 mount) => new(-mount.X, mount.Y, -mount.Z);

    /// <summary>
    /// Solves the item arm backwards from the grille (#2546, rule 3 of the hand and object rules): the grille's place at the mouth gives the handle,
    /// the handle (its grip, <see cref="HandGrip.Microphone"/>, in the hand's frame) the wrist AND the hand's direction, the wrist the elbow. The hand's frame
    /// turns with the forearm, so the wrist is found by iterating wrist = grille - (grille's offset from the wrist in the frame of the arm that reaches it),
    /// a few passes of the same two-bone solve the pose uses.
    /// </summary>
    private static Vector3 MicWrist(Vector3 shoulder, Vector3 grille, float side)
    {
        var inGrip = GrilleInHand;
        var w = grille - new Vector3(0f, 0.10f, -0.04f);
        for (int i = 0; i < 10; i++)
        {
            var elbow = Limb.Solve(shoulder, w, UpperArmLength, ForearmLength, MicBend(side));
            var bone = HandBone(elbow, w, side).Basis;
            w = grille - HandMap(bone, side) * inGrip;
        }
        return w;
    }

    /// <summary>The elbow's way for the hand of <paramref name="side"/> (-1 the rig's left): out and down.</summary>
    private static Vector3 MicBend(float side) => new(0.6f * side, -0.7f, -0.2f);

    /// <summary>The grille's centre from the wrist, in the hand's own coordinates.</summary>
    private static Vector3 GrilleInHand =>
        ToGodot(HandGrip.Microphone.Centre + HandGrip.Microphone.Axis * (MicModel.HeadAt - HandGrip.Microphone.AtHandle));

    /// <summary>Where one hand passes the microphone to the other: the grille in front of the chest, on the middle line.</summary>
    private static readonly Vector3 MicMeet = new(0f, 0.07f, 0.25f);

    private static Vector3 ToGodot(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);

    /// <summary>
    /// Lays the item hand (or with <paramref name="other"/> the other one, everything mirrored; <paramref name="pass"/> brings both to it to change it over) over the move, closed on the microphone with the grille at the mouth (<see cref="MicAtMouth"/>), or lowered a little
    /// to the chest between phrases (<c>MicLow</c>), and gestures with the free hand while it is down. Both wrists are
    /// kept off the body (<see cref="ClearOfBody"/>) and in reach, the elbows re-solved.
    /// </summary>
    private static void MicArms(float micIn, float lowIn, Vector3 micAt, float wave, in Spine sp, Vector3 shoulderL, Vector3 shoulderR, Vector3 hip, Vector3 neck, Vector3 chest,
        Vector3 headBase, Vector3 headTop, ref Vector3 elbowL, ref Vector3 wristL, ref Vector3 elbowR, ref Vector3 wristR,
        float outward = 0f, Vector3 to = default, float ownHand = 0f, bool other = false, float pass = 0f)
    {
        // the hand that holds it and the free one; side as the rig's, -1 its left
        float hold = other ? 1f : -1f;
        var holdShoulder = other ? shoulderR : shoulderL;
        var freeShoulder = other ? shoulderL : shoulderR;
        ref var holdElbow = ref other ? ref elbowR : ref elbowL;
        ref var holdWrist = ref other ? ref wristR : ref wristL;
        ref var freeElbow = ref other ? ref elbowL : ref elbowR;
        ref var freeWrist = ref other ? ref wristL : ref wristR;
        // the offsets are a left hand's: across the body for the right
        Vector3 Sided(Vector3 v) => new(other ? -v.X : v.X, v.Y, v.Z);
        float mic = Mathf.Clamp(micIn, 0f, 1f), low = DSm(lowIn);
        // the aim turns with the head (a head banged forward takes the mouth, and the grille held to it, with it)
        // (the head's frame is the shoulder line and its own up, as the figure's head is built)
        var headY = (headTop - headBase).Normalized();
        var fwd = (shoulderR - shoulderL).Normalized().Cross(headY).Normalized();
        var turn = new Basis(headY.Cross(fwd), headY, fwd);
        var raised = (headBase + headTop) * 0.5f + turn * (new Vector3(0f, -0.045f, 0.10f) + Sided(RigOf(micAt == Vector3.Zero ? MicAtMouth : micAt)));
        // lowered, a head with more in front of the mouth (a muzzle, a mask's nose) is cleared by as much: the same push, forward and down
        var push = micAt == Vector3.Zero ? Vector3.Zero : micAt - MicAtMouth;
        var lowered = chest + Sided(RigOf(MicAtChest + new Vector3(0f, Mathf.Min(push.Y, 0f), push.Z)));
        // taking it out and putting it away (rules 5 and 9): the hand goes down to the back of the hip, the fist and the microphone are there (at
        // MicInHand, drawn by whoever draws them, hidden from the front by the hip), and it comes up from there; the one eased value both ways
        var pocket = MicPocket(holdShoulder, hip);
        var grille = raised.Lerp(lowered, low);
        // a stage move may carry it elsewhere (#2597): held out to the crowd, up over the head, down in a bow
        if (outward > 0.001f) grille = grille.Lerp(holdShoulder + sp.Rot(Sided(to)), DSm(outward));
        if (pass > 0f) grille = grille.Lerp(chest + MicMeet, DSm(pass));
        var target = MicWrist(holdShoulder, grille, hold);
        // coming up it swings out from the hip so the handle clears it (a bulge to the side, nothing at either end)
        float up = DSm(Mathf.Max(0f, mic - MicInHand) / (1f - MicInHand));
        float side = pocket.X >= hip.X ? 1f : -1f;
        float down = DSm(mic / MicInHand);
        var w0 = mic < MicInHand ? holdWrist.Lerp(pocket, down) + new Vector3(side * MicDipOut * Mathf.Sin(down * Mathf.Pi), 0f, 0f) : pocket.Lerp(target, up) + new Vector3(side * MicSwing * Mathf.Sin(up * Mathf.Pi), 0f, 0f);
        var w = ClearOfBody(w0, hip, neck, headBase, headTop);
        var reach = w - holdShoulder;
        if (reach.Length() > 0.50f) w = holdShoulder + reach.Normalized() * 0.50f;
        holdWrist = w;
        holdElbow = Limb.Solve(holdShoulder, w, UpperArmLength, ForearmLength, MicBend(hold));
        if (pass > 0f)
        {
            // the free hand comes to take it where the other holds it
            freeWrist = freeWrist.Lerp(MicWrist(freeShoulder, chest + MicMeet, -hold), DSm(pass));
            freeElbow = Limb.Solve(freeShoulder, freeWrist, UpperArmLength, ForearmLength, MicBend(-hold));
        }
        // between phrases the free hand opens out to the side and forward, a little up and down with the beat
        float gesture = DSm(low * DSm(Mathf.Max(0f, mic - MicInHand) / (1f - MicInHand))) * (1f - ownHand) * (1f - pass);
        if (gesture <= 0.001f) return;
        var open = freeShoulder + sp.Rot(Sided(new Vector3(0.30f, 0.08f + 0.07f * wave, 0.22f)));
        var g = ClearOfBody(freeWrist.Lerp(open, gesture), hip, neck, headBase, headTop);
        freeWrist = g;
        freeElbow = Limb.Solve(freeShoulder, g, UpperArmLength, ForearmLength, new Vector3(-0.7f * hold, -0.5f, -0.2f));
    }

    /// <summary>The microphone arm over a fixed pose (a jump on the beat is the running pose in the air): the same arm as the dance's, with the grip unchanged.</summary>
    private static Rig ApplyMic(in Rig rig, float mic, float low, Vector3 micAt = default, bool other = false)
    {
        if (mic <= 0.001f) return rig;
        var sp = new Spine(rig.TorsoLean, 0f, 0f);
        var (elbowL, wristL, elbowR, wristR) = (rig.ElbowL, rig.WristL, rig.ElbowR, rig.WristR);
        MicArms(mic, low, micAt, 0f, sp, rig.ShoulderL, rig.ShoulderR, rig.Hip, rig.Neck, rig.Chest, rig.HeadBase, rig.HeadTop, ref elbowL, ref wristL, ref elbowR, ref wristR, other: other);
        return rig with { ElbowL = elbowL, WristL = wristL, ElbowR = elbowR, WristR = wristR, HandDir = (wristL - elbowL).Normalized() };
    }

    /// <summary>The mouth in mount space (mounts face -Z): the head's middle, down and forward of it. What a light aims at and the microphone is held to.</summary>
    public static Vector3 MouthMount(in GaitMounts m) => m.Head + new Vector3(0f, -0.045f, -0.10f);

    /// <summary>
    /// The microphone node's transform in mount space, from the grip frame of the hand that holds it (the item hand, or with <paramref name="other"/> the other one) and nothing else (rule 2 of the hand and object rules): its axis
    /// along the handle, the point the fingers close on at the ring centre, scaled by <paramref name="grow"/> about it (taken out and put away).
    /// </summary>
    public static Transform3D MicNodeAt(in GaitMounts m, bool other = false)
    {
        var grip = other ? GripFrame(HandGrip.Microphone, m.HandR, m.BoneBasis, 1f) : GripFrame(HandGrip.Microphone, m.HandL, m.BoneBasisItem, -1f);
        var finger = grip.Basis.X;
        var axis = grip.Basis.Z;
        return new Transform3D(new Basis(finger, axis, finger.Cross(axis)), grip.Origin - axis * HandGrip.Microphone.AtHandle);
    }

    /// <summary>
    /// The eased microphone value (<c>DanceParams.Mic</c>, 0..1) at which it is in the hand: below it the hand is on its way down to the pocket with an
    /// open hand and no microphone, from it up the fist is closed on the microphone, at full size. The swap happens at the pocket.
    /// </summary>
    public const float MicInHand = 0.5f;

    /// <summary>How far the hand swings out to the side on its way up from the pocket, m.</summary>
    private const float MicSwing = 0.16f, MicDipOut = 0.06f;

    /// <summary>The back of the item hand's hip, where the microphone comes from and goes to: behind the trunk's side, hidden from the front by the hip.</summary>
    private static Vector3 MicPocket(Vector3 shoulderL, Vector3 hip)
    {
        float side = shoulderL.X >= hip.X ? 1f : -1f;
        return hip + new Vector3(side * 0.24f, 0.04f, -0.10f);
    }

    /// <summary>The hand's own map — (thumb, along, inward), the frame <see cref="Hand"/> builds the fist in — from
    /// <see cref="HandBone"/>'s basis: its Z column is thumb×along, which is −side·inward, so the palm's inside is
    /// −side·bone.Z. For the rig's left hand (side −1) the two agree; for its right hand (side +1) the hand's map is a
    /// mirror and HandBone's basis is not it, so a grip solved or placed through HandBone's basis alone sits off the fist
    /// by twice the grip centre's depth (#2560: the guitar and the right hand's stick floated 7 and 5 cm from their fists).</summary>
    private static Basis HandMap(Basis bone, float side) => new(bone.X, bone.Y, -side * bone.Z);

    /// <summary>The frame of a grip held in the hand whose skinned bone is <paramref name="bone"/> at <paramref name="wrist"/> (any one space): where the handle's axis meets the fingers' middle, X the way the fingers leave, Y the palm's inside, Z along the handle towards its working end. <paramref name="side"/> is the hand's side (−1 the rig's left, +1 its right) — see <see cref="HandMap"/>.</summary>
    public static Transform3D GripFrame(in HandGrip grip, Vector3 wrist, Basis bone, float side)
    {
        var map = HandMap(bone, side);
        var c = ToGodot(grip.Centre);
        var origin = wrist + map * c;
        var basis = new Basis(map * ToGodot(grip.Finger), map * new Vector3(0f, 0f, 1f), map * ToGodot(grip.Axis));
        return new Transform3D(basis, origin);
    }

    // ---- the moves -----------------------------------------------------------------------------

    /// <summary>
    /// The Sing emote with no music near: a gentle sway from foot to foot, the head tipped back a little into the
    /// note. The arms hang loose; the microphone arm is laid over the left one by <see cref="DanceParams.Mic"/>.
    /// </summary>
    private static void Sing(ref DanceCh ch, in Beat t, bool mv)
    {
        float dip = DDip(t.B), sway = DCos(t.C * 0.5f);
        ch.Px = 0.04f * sway; ch.Py = -0.025f - 0.015f * dip; ch.Tilt = 0.012f * sway;
        ch.Phi = -0.05f * sway; ch.Psi = 0.07f * t.D; ch.PhH = 0.06f * sway; ch.ThN = -0.06f + 0.04f * dip;
        Aim(ref ch, -1f, 0.20f, -0.30f, 0.12f, HLow(-1f));
        Aim(ref ch, 1f, 0.22f, -0.28f - 0.04f * dip, 0.14f, HLow(1f));
        Planted(ref ch, 0.11f, 0.15f);
        HeelUp(ref ch, -1f, 0.02f * Mathf.Max(0f, sway)); HeelUp(ref ch, 1f, 0.02f * Mathf.Max(0f, -sway));
        if (mv) MovingScale(ref ch, 0.5f, 0.4f);
    }

    /// <summary>When in a bar the spin jump leaves the ground and lands (beats): on the next bar's one.</summary>
    private const float SpinOff = 2.6f, SpinOn = 4f;

    /// <summary>
    /// A spin jump, one a bar: arms swung back and a deep crouch over beats two and three, then up and a full turn
    /// (the figure's own, <see cref="SpinYaw"/>) landing on the next bar's one; the other way round on the next bar.
    /// </summary>
    private static void SpinJump(ref DanceCh ch, in Beat t, bool mv)
    {
        float x = Mathf.Clamp((t.C - SpinOff) / (SpinOn - SpinOff), 0f, 1f);
        float air = 4f * x * (1f - x);
        float wind = DSm((t.C - 1.4f) / 1.2f) * (1f - DSm((t.C - 2.5f) / 0.2f));   // the crouch before the jump
        float land = Mathf.Exp(-Mathf.Pow((t.C - 0.15f) / 0.3f, 2f)) + (t.C > 3.8f ? DSm((t.C - 3.8f) / 0.2f) : 0f);   // the landing's give
        float h = 0.30f * air;
        ch.Py = h - 0.13f * wind - 0.07f * Mathf.Min(land, 1f);
        ch.Theta = 0.18f * wind - 0.05f * air;
        ch.ThN = 0.16f * wind - 0.10f * air;
        for (int i = 0; i < 2; i++)
        {
            float s = i * 2f - 1f;
            var back = new Vector3(s * 0.16f, -0.30f, -0.12f);
            var spread = new Vector3(s * 0.34f, 0.14f, 0.04f);
            SetArm(ref ch, s, back.Lerp(spread, DSm(air * 3f)), HOut(s));
        }
        Foot(ref ch, -1f, -0.10f, AnkleHeight + h + 0.03f * air, 0f, 0.1f, air);
        Foot(ref ch, 1f, 0.10f, AnkleHeight + h + 0.03f * air, 0f, 0.1f, air);
        if (mv) { MovingScale(ref ch, 0.5f, 1f); ch.Py = Mathf.Clamp(h, 0f, 0.04f); }
    }

    /// <summary>
    /// Star jump: on every second beat, up with the arms and legs flung out into an X at the top, in together on the way
    /// down, landing on the beat, so two a bar and the bar's last one lands on the next one's.
    /// </summary>
    private static void StarJump(ref DanceCh ch, in Beat t, bool mv)
    {
        float b2 = DFrac(t.C * 0.5f);
        float air = Air(b2, 0.12f, 0.95f);
        float give = Give(b2, 0.0f, 0.10f);
        float spread = DSm(air * 2f);
        float h = 0.24f * air;
        ch.Py = h - 0.09f * give;
        ch.Theta = 0.08f * give - 0.04f * air; ch.ThN = 0.12f * give - 0.14f * air;
        for (int i = 0; i < 2; i++)
        {
            float s = i * 2f - 1f;
            SetArm(ref ch, s, new Vector3(s * 0.12f, -0.28f, 0.10f).Lerp(new Vector3(s * 0.40f, 0.30f, 0.0f), spread), HLow(s).Lerp(HUp(s), spread));
        }
        float stance = Mathf.Lerp(0.10f, 0.40f, spread);
        Foot(ref ch, -1f, -stance, AnkleHeight + h + 0.02f * air, 0f, 0.2f, air);
        Foot(ref ch, 1f, stance, AnkleHeight + h + 0.02f * air, 0f, 0.2f, air);
        if (mv) { MovingScale(ref ch, 0.5f, 1f); ch.Py = Mathf.Clamp(h, 0f, 0.04f); }
    }

    /// <summary>
    /// The rock star's knee slide, once a bar: run on the spot for the first beat, drop onto both knees and slide
    /// forward on them (<c>Pz</c>), the back arched and the head and both arms thrown up, held for the solo, then back
    /// on the feet over the last beat so the bar lands standing.
    /// </summary>
    private static void KneeSlide(ref DanceCh ch, in Beat t, bool mv)
    {
        float drop = DSm((t.C - 0.9f) / 0.5f) * (1f - DSm((t.C - 3.3f) / 0.6f));
        float slide = DSm((t.C - 1.1f) / 1.6f) * (1f - DSm((t.C - 3.3f) / 0.5f));
        ch.Py = -0.46f * drop; ch.Pz = 0.22f * slide;
        ch.Theta = -0.30f * drop; ch.ThN = -0.30f * drop; ch.Phi = 0.04f * t.D;
        for (int i = 0; i < 2; i++)
        {
            float s = i * 2f - 1f;
            SetArm(ref ch, s, new Vector3(s * 0.14f, -0.30f, 0.12f).Lerp(new Vector3(s * 0.30f, 0.36f, 0.08f), drop), HLow(s).Lerp(HUp(s), drop));
        }
        // standing, a jog in place; down, both shins trail behind on the floor
        float jog = (1f - drop) * DSin(t.C * 0.5f);
        Foot(ref ch, -1f, -0.11f, Mathf.Lerp(AnkleHeight + 0.05f * Mathf.Max(0f, jog), 0.10f, drop), Mathf.Lerp(0f, -0.36f, drop), 0.1f, drop);
        Foot(ref ch, 1f, 0.11f, Mathf.Lerp(AnkleHeight + 0.05f * Mathf.Max(0f, -jog), 0.10f, drop), Mathf.Lerp(0f, -0.36f, drop), 0.1f, drop);
        if (mv) { MovingScale(ref ch, 0.5f, 1f); ch.Py = ch.Pz = 0f; }
    }

    // ---- what the player and the wheel ask --------------------------------------------------------

    /// <summary>
    /// How far the figure has turned about its own vertical axis, rad, for a spin jump (the move is the figure's, the
    /// turn is its transform's: <c>FootPlayer</c> applies it, nothing is rebuilt); 0 for every other move.
    /// </summary>
    public static float SpinYaw(in DanceParams d)
    {
        if (d.Weight <= 0.001f) return 0f;
        var move = Resolve(d.Style, d.Move);
        // a stage spin (#2597): once round over its first two beats
        if (move == DanceMove.StageSpin) return Mathf.Tau * DSm((d.Bar * 4f + DFrac(d.BarPhase) * 4f) / 2f);
        if (move != DanceMove.SpinJump) return 0f;
        var t = new Beat(d.BarPhase, d.Bar);
        float x = DSm((t.C - SpinOff) / (SpinOn - SpinOff));
        return (t.Par == 0 ? 1f : -1f) * Mathf.Tau * x;
    }

    /// <summary>
    /// Whether a move of the music's own picks (<see cref="DancePick"/>) leaves the microphone arm alone while singing
    /// along: a stand-up move whose body does the work. Floor and break moves, clapping, arm shapes (YMCA, the
    /// Macarena), air instruments and the like fight the arm and stay off.
    /// </summary>
    // (not the shoulder lean: it lays the head over the item shoulder, and the arm cannot keep the grille within reach of the lips there, #2546)
    public static bool SingFits(Audio.Cd.MusicStyle style, int move) => Resolve(style, move) is
        DanceMove.HipSway or DanceMove.Bounce or DanceMove.Sway or DanceMove.Twerk or DanceMove.Griddy
        or DanceMove.Moonwalk or DanceMove.RunningMan or DanceMove.TStep or DanceMove.Skank or DanceMove.Shuffle or DanceMove.Wop
        or DanceMove.Charleston or DanceMove.BodyRoll or DanceMove.HandsOnHipsSkip or DanceMove.Headbang or DanceMove.Pogo
        or DanceMove.Carlton or DanceMove.OrangeJustice or DanceMove.GangnamStyle or DanceMove.RatSwing or DanceMove.RatHeadBob
        or DanceMove.RatHop;

    private static readonly string[] SingFallbacks = { "Skank", "Shuffle", "Wop", "Charleston" };
    private static int[]? _singFallback;

    /// <summary>A move that takes the microphone arm, for a bar, when the pick does not (<see cref="SingFits"/>): off the emote table, one after the other.</summary>
    public static int SingFallback(int bar)
    {
        _singFallback ??= System.Array.ConvertAll(SingFallbacks, EmoteIndex);
        return EmoteMoves + _singFallback[Mathf.PosMod(bar >> 1, _singFallback.Length)];
    }
}
