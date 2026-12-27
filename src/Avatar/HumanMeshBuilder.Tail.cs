using Godot;

namespace UnitSport.Avatar;

// A fursuit's tail (#2178): a plump lofted shell on a chain of five extra bones, added only to looks that carry one (as a skirt's
// bones are, FigureSkin.BoneCount). It is rooted at the back of the pelvis in the hip ring's frame, so every pose that moves the
// pelvis (a seat, a ragdoll, a fall) carries it along without it leaving the body. Sway is bones only.
public static partial class HumanMeshBuilder
{
    /// <summary>The tail's bones.</summary>
    public const int TailBones = 5;
    private const int PartTail = 13;

    /// <summary>
    /// What sways a tail (set by the pose, never the check): <see cref="Live"/> 1 turns the sway on, <see cref="Walk"/> 0-1 is how
    /// hard the gait wags it, <see cref="Phase"/> the gait's cycle (rad), <see cref="Idle"/> the slow idle sway's phase (rad),
    /// <see cref="Turn"/> the lean against a turn (rad), <see cref="Tuck"/> 0-1 how far it is curled up and shrunk against the back
    /// while seated or riding (so it clips no seat, backrest or door), <see cref="Amp"/> this figure's own idle amplitude. The default is neutral: the tail rests on the pelvis.
    /// </summary>
    internal readonly record struct TailSway(float Live, float Walk, float Phase, float Idle, float Turn, float Tuck = 0f, float Amp = 1f);

    /// <summary>A look's tail at rest: its joints in the hip ring's frame, each bone's rest frame there, the joints in rest world space.</summary>
    internal sealed class TailRig
    {
        public readonly Vector3[] Local = new Vector3[TailBones];
        public readonly Transform3D[] RestFrame = new Transform3D[TailBones];
        public readonly Vector3[] World = new Vector3[TailBones];
        public float[] Radii = [];
        public float Flat = 0.9f, Length;
    }

    // (curve: five joints as back, up from the root; radii at six stations from root to tip, metres; flatness)
    private static (float[] Curve, float[] Radii, float Flat) TailOf(FursuitTail kind) => kind switch
    {
        FursuitTail.Wolf => ([0, 0, .14f, 0, .30f, -.02f, .45f, -.08f, .58f, -.18f], [.035f, .055f, .070f, .070f, .048f, .02f], 0.9f),
        FursuitTail.Dog => ([0, 0, .10f, .08f, .20f, .18f, .26f, .30f, .28f, .42f], [.035f, .048f, .052f, .046f, .036f, .02f], 0.9f),
        FursuitTail.Cat => ([0, 0, .10f, .08f, .17f, .22f, .17f, .38f, .09f, .50f], [.036f, .042f, .042f, .042f, .038f, .024f], 1f),
        FursuitTail.Bunny => ([0, 0, .04f, .02f, .08f, .04f, .11f, .06f, .14f, .08f], [.03f, .075f, .10f, .10f, .075f, .03f], 1f),
        FursuitTail.Lizard => ([0, 0, .20f, -.02f, .40f, -.02f, .60f, .04f, .80f, .14f], [.078f, .066f, .050f, .036f, .022f, .012f], 0.8f),
        FursuitTail.Horse => ([0, 0, .10f, .05f, .18f, -.04f, .22f, -.20f, .24f, -.38f], [.03f, .052f, .068f, .062f, .046f, .022f], 0.5f),
        FursuitTail.Raccoon => ([0, 0, .12f, .05f, .26f, .10f, .40f, .10f, .52f, .04f], [.045f, .075f, .085f, .085f, .065f, .03f], 0.95f),
        FursuitTail.Squirrel => ([0, 0, .08f, .12f, .12f, .28f, .08f, .44f, -.02f, .56f], [.045f, .085f, .115f, .115f, .085f, .036f], 0.95f),
        FursuitTail.Marmot => ([0, 0, .07f, -.04f, .13f, -.10f, .18f, -.16f, .23f, -.20f], [.055f, .090f, .108f, .108f, .084f, .036f], 0.9f),
        _ => ([0, 0, .14f, .06f, .30f, .14f, .46f, .16f, .60f, .10f], [.035f, .065f, .090f, .090f, .060f, .024f], 0.95f),   // Fox
    };

    /// <summary>The suit's tail at rest on <paramref name="torso"/>'s hip ring (spine 1), or null.</summary>
    private static TailRig? MakeTail(Fursuit? suit, Physique shape, in Torso torso)
    {
        if (suit == null || suit.Tail == FursuitTail.None) return null;
        var (curve, radii, flat) = TailOf(suit.Tail);
        float scale = suit.Factor(Fursuit.Tune.TailLength, 0.4f) * 1.7f;
        float fluff = suit.Factor(Fursuit.Tune.TailFluff, 0.5f);
        var rig = new TailRig { Radii = radii.Select(r => r * fluff).ToArray(), Flat = flat };
        var root = new Vector3(0f, 0.03f, -shape.HipBack * 0.78f);
        for (int i = 0; i < TailBones; i++)
            rig.Local[i] = root + new Vector3(0f, curve[i * 2 + 1] * scale, -curve[i * 2] * scale);
        for (int i = 0; i < TailBones; i++)
        {
            var d = i < TailBones - 1 ? rig.Local[i + 1] - rig.Local[i] : rig.Local[i] - rig.Local[i - 1];
            var y = d.LengthSquared() > 1e-10f ? d.Normalized() : Vector3.Back;
            var x = (Vector3.Right - y * y.X).Normalized();
            rig.RestFrame[i] = new Transform3D(new Basis(x, y, x.Cross(y)), rig.Local[i]);
            if (i > 0) rig.Length += (rig.Local[i] - rig.Local[i - 1]).Length();
        }
        var (side, up, fwd) = torso.Frame(1f);
        var o = torso.At(1f);
        for (int i = 0; i < TailBones; i++) rig.World[i] = o + side * rig.Local[i].X + up * rig.Local[i].Y + fwd * rig.Local[i].Z;
        return rig;
    }

    /// <summary>The tail's rest root and length in the figure's rest space, for the paint shader.</summary>
    internal static (Vector3 Root, float Length) FurTail(Fursuit suit)
    {
        var shape = Physique.Of(default(BodyBuild), suit);
        var tail = MakeTail(suit, shape, new Torso(RestRig, shape));
        return tail == null ? (new Vector3(0f, 0.95f, -0.1f), 0.5f) : (tail.World[0], tail.Length);
    }

    /// <summary>Draws the tail in the posed hip ring's frame (<paramref name="torso"/>): the same shell at rest and in any pose, a loft in two (body and tip).</summary>
    private static void AppendTail(MeshScratch s, Fursuit suit, TailRig tail, in Torso torso, in Rig r)
    {
        var (side, up, fwd) = torso.Frame(1f);
        var o = torso.At(1f);
        var colour = suit.Main.ToColor();
        const int stations = 10;
        Span<Vector3> centres = stackalloc Vector3[stations + 1];
        Span<Vector2> radii = stackalloc Vector2[stations + 1];
        int tipAt = 0;
        for (int i = 0; i < stations; i++)
        {
            float t = i / (stations - 1f);
            float f = t * (TailBones - 1);
            int a = Math.Min((int)f, TailBones - 2);
            var local = tail.Local[a].Lerp(tail.Local[a + 1], f - a);
            centres[i] = o + side * local.X + up * local.Y + fwd * local.Z;
            float rf = t * (tail.Radii.Length - 1);
            int ri = Math.Min((int)rf, tail.Radii.Length - 2);
            float rad = Mathf.Lerp(tail.Radii[ri], tail.Radii[ri + 1], rf - ri);
            radii[i] = new Vector2(rad, rad * tail.Flat);
            if (t < 0.72f) tipAt = i + 1;
        }
        // a last, small ring beyond the tip rounds it
        var end = centres[stations - 1] + (centres[stations - 1] - centres[stations - 2]).Normalized() * (radii[stations - 1].X * 0.7f);
        centres[stations] = end;
        radii[stations] = radii[stations - 1] * 0.45f;
        using (s.Resting(TrunkRest(r) with { Part = PartTail }))
        {
            using (s.Furring(FursuitRegion.Tail, suit))
                FurLoft(s, centres[..(tipAt + 1)], radii[..(tipAt + 1)], side, colour, 10);
            using (s.Furring(FursuitRegion.TailTip, suit))
                FurLoft(s, centres[tipAt..], radii[tipAt..], side, colour, 10);
        }
    }

    /// <summary>
    /// The tail's five bones in <paramref name="torso"/>'s posed hip ring: each rest frame carried by the chain of joint turns (yaw
    /// about the hip's up, pitch about its side), each bone's a little behind the one before, the tip's the widest. Neutral
    /// (<paramref name="sway"/> default): the bones rest on the pelvis, which is what <c>--skincheck</c> and the bind pose see.
    /// </summary>
    private static void TailPose(in Torso torso, TailRig tail, in TailSway sway, Span<Transform3D> bones)
    {
        var (side, up, fwd) = torso.Frame(1f);
        TailPose(new Transform3D(new Basis(side, up, fwd), torso.At(1f)), tail, sway, bones);
    }

    /// <summary>The tail's bones from the hip ring's frame alone: what a standing figure's idle sway recomputes alone, each frame, with no rig.</summary>
    internal static void TailPose(in Transform3D hip, TailRig tail, in TailSway sway, Span<Transform3D> bones)
    {
        var m = Transform3D.Identity;
        if (sway.Tuck > 0f)
        {
            // curled up against the back and shrunk about its root, so a seat, a backrest or a door never meets it
            float sc = Mathf.Lerp(1f, 0.4f, sway.Tuck);
            var rot = new Basis(Vector3.Right, sway.Tuck * 1.1f) * Basis.FromScale(new Vector3(sc, sc, sc));
            var root = tail.Local[0];
            m = new Transform3D(rot, root - rot * root);
        }
        float amp = sway.Amp * (1f - 0.5f * sway.Tuck);
        for (int i = 0; i < TailBones; i++)
        {
            if (sway.Live > 0f)
            {
                float k = (i + 1f) / TailBones;
                float yaw = (sway.Walk * 0.34f * Mathf.Sin(sway.Phase - 0.9f * i) + 0.30f * amp * Mathf.Sin(sway.Idle - 0.8f * i)) * (0.35f + 0.65f * k) / 1.6f
                    + sway.Turn * k * 0.45f
                    + (i == 0 ? 0.24f * amp * Mathf.Sin(sway.Idle * 0.9f) : 0f);   // the whole tail's slow swing from its root
                float pitch = (sway.Walk * 0.12f * Mathf.Sin(2f * sway.Phase - 0.9f * i) + 0.08f * amp * Mathf.Sin(sway.Idle * 0.7f - 0.6f * i)) / 1.6f
                    + (i == 0 ? 0.07f * amp * Mathf.Sin(sway.Idle * 0.6f + 1f) : 0f);
                var rot = new Basis(Vector3.Up, yaw) * new Basis(Vector3.Right, pitch);
                var pivot = tail.Local[i];
                m *= new Transform3D(rot, pivot - rot * pivot);
            }
            bones[i] = hip * m * tail.RestFrame[i];
        }
    }
}
