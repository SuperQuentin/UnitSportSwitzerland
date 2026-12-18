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
    /// Lays the item hand over the move, up at the mouth with the microphone's grip under the chin, or lowered a little
    /// to the chest between phrases (<c>MicLow</c>), and gestures with the free hand while it is down. Both wrists are
    /// kept off the body (<see cref="ClearOfBody"/>) and in reach, the elbows re-solved.
    /// </summary>
    private static void MicArms(in DanceCh ch, float we, in Spine sp, Vector3 shoulderL, Vector3 shoulderR, Vector3 hip, Vector3 neck, Vector3 chest,
        Vector3 headBase, Vector3 headTop, ref Vector3 elbowL, ref Vector3 wristL, ref Vector3 elbowR, ref Vector3 wristR)
    {
        float mic = DSm(ch.Mic * we), low = DSm(ch.MicLow);
        // the item hand is the rig's -X one (the figure's right once the mesh faces -Z); the grip sits under the chin, to its side
        var up = headBase + new Vector3(-0.10f, -0.19f, 0.17f);
        var down = chest + new Vector3(-0.13f, 0.03f, 0.27f);
        var w = ClearOfBody(wristL.Lerp(up.Lerp(down, low), mic), hip, neck, headBase, headTop);
        var reach = w - shoulderL;
        if (reach.Length() > 0.50f) w = shoulderL + reach.Normalized() * 0.50f;
        wristL = w;
        elbowL = Limb.Solve(shoulderL, w, UpperArmLength, ForearmLength, new Vector3(-0.6f, -0.7f, -0.2f));
        // between phrases the free hand opens out to the side and forward, a little up and down with the beat
        float gesture = DSm(low * mic);
        if (gesture <= 0.001f) return;
        var open = shoulderR + sp.Rot(new Vector3(0.30f, 0.08f + 0.07f * ch.Wave, 0.22f));
        var g = ClearOfBody(wristR.Lerp(open, gesture), hip, neck, headBase, headTop);
        wristR = g;
        elbowR = Limb.Solve(shoulderR, g, UpperArmLength, ForearmLength, new Vector3(0.7f, -0.5f, -0.2f));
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
        if (Resolve(d.Style, d.Move) != DanceMove.SpinJump || d.Weight <= 0.001f) return 0f;
        var t = new Beat(d.BarPhase, d.Bar);
        float x = DSm((t.C - SpinOff) / (SpinOn - SpinOff));
        return (t.Par == 0 ? 1f : -1f) * Mathf.Tau * x;
    }

    /// <summary>
    /// Whether a move of the music's own picks (<see cref="DancePick"/>) leaves the microphone arm alone while singing
    /// along: a stand-up move whose body does the work. Floor and break moves, clapping, arm shapes (YMCA, the
    /// Macarena), air instruments and the like fight the arm and stay off.
    /// </summary>
    public static bool SingFits(Audio.Cd.MusicStyle style, int move) => Resolve(style, move) is
        DanceMove.HipSway or DanceMove.Bounce or DanceMove.Sway or DanceMove.ShoulderLean or DanceMove.Twerk or DanceMove.Griddy
        or DanceMove.Moonwalk or DanceMove.RunningMan or DanceMove.TStep or DanceMove.Skank or DanceMove.Shuffle or DanceMove.Wop
        or DanceMove.Charleston or DanceMove.BodyRoll or DanceMove.HandsOnHipsSkip or DanceMove.Headbang or DanceMove.Pogo
        or DanceMove.Carlton or DanceMove.OrangeJustice or DanceMove.GangnamStyle or DanceMove.RatSwing or DanceMove.RatHeadBob
        or DanceMove.RatHop;

    private static readonly string[] SingFallbacks = { "Shoulder lean", "Skank", "Shuffle", "Wop", "Charleston" };
    private static int[]? _singFallback;

    /// <summary>A move that takes the microphone arm, for a bar, when the pick does not (<see cref="SingFits"/>): off the emote table, one after the other.</summary>
    public static int SingFallback(int bar)
    {
        _singFallback ??= System.Array.ConvertAll(SingFallbacks, EmoteIndex);
        return EmoteMoves + _singFallback[Mathf.PosMod(bar >> 1, _singFallback.Length)];
    }
}
