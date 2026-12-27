using Godot;
using UnitSport.Items;
using UnitSport.Core;

namespace UnitSport.Avatar;

/// <summary>
/// Fingers that open and close (docs/notes/avatar/finger-bones.md): a look asked for with <see cref="FigureLook.Fingers"/> has two bones in
/// each finger and one in the thumb, after its other bones. The mesh is built once, the hand as every figure's; a pose turns the bones.
/// Bare hands and gloves only: a closed grip, a paw and a pointing hand keep their own, and so does a realistic body (one skin, no finger bones).
/// </summary>
public static partial class HumanMeshBuilder
{
    /// <summary>How open a hand hangs, 0 a fist .. 1 fingers straight and spread: the hand every other figure has.</summary>
    public const float RelaxedHand = 0.75f;

    /// <summary>Bones of one hand: the four fingers' first joints, their second ones, the thumb.</summary>
    private const int FingerBones = 9;
    private const int PartFinger = 32;   // MeshScratch.RestMap.Part: this and the 17 after it, the rig's left hand first
    private const float KnuckleAt = 0.078f, FirstJoint = 0.033f;

    /// <summary>Whether the figure being built has them (<see cref="BuildSkin"/>).</summary>
    [ThreadStatic] private static bool _jointed;

    private static bool CanBendFingers(in FigureLook look) =>
        look.Fingers && look.Real == RealNone && !look.Point && look.Grip is GripId.None or GripId.Microphone or GripId.MicrophoneOther && !CarriedBag(look.Bag.Kind) && look.Palette.Fursuit == null
        && look.Palette.Outfit[WearSlot.Hands] is not { Shape: GarmentShape.Paws };

    /// <summary>
    /// The frames of one hand's finger bones from its hand bone (<see cref="HandBone"/>): origin at the joint, Y along the finger.
    /// <paramref name="side"/>: -1 the rig's left hand, +1 its right.
    /// </summary>
    private static void FingerFrames(in Transform3D hand, float side, float k, float open, Span<Transform3D> bones)
    {
        open = Mathf.Clamp(open, 0f, 1f);
        // from a fist to the hanging hand the two joints straighten; from there to an open hand the rest goes and the fingers spread
        float loose = Mathf.Min(open / RelaxedHand, 1f), wide = Mathf.Max(0f, (open - RelaxedHand) / (1f - RelaxedHand));
        float knuckle = Mathf.Lerp(1.35f, 0.35f, loose) - 0.33f * wide, middle = Mathf.Lerp(1.55f, 0f, loose);
        var inward = new Vector3(0f, 0f, -side);
        for (int i = 0; i < 4; i++)
        {
            float across = 1.5f - i, fan = across * 0.13f * wide;
            var along = new Vector3(Mathf.Sin(fan), Mathf.Cos(fan), 0f);
            var x = new Vector3(along.Y, -along.X, 0f);
            Vector3 Way(float bend) => along * Mathf.Cos(bend) + inward * Mathf.Sin(bend);
            var root = new Vector3(across * 0.0168f * k, KnuckleAt * k, 0f);
            var first = Way(knuckle);
            var second = Way(knuckle + middle);
            bones[i] = hand * new Transform3D(new Basis(x, first, x.Cross(first)), root);
            bones[4 + i] = hand * new Transform3D(new Basis(x, second, x.Cross(second)), root + first * (FirstJoint * k));
        }
        // the thumb: over the fingers, along the hand, out to the side
        var rest = new Vector3(0.5f, 0.65f, 0f) + inward * 0.45f;
        var over = new Vector3(-0.45f, 0.55f, 0f) + inward * 0.85f;
        var o = new Vector3(0.95f, 0.45f, 0f) + inward * 0.15f;
        var way = (loose < 1f ? over.Lerp(rest, loose) : rest.Lerp(o, wide)).Normalized();
        var tx = way.Cross(inward).Normalized();
        bones[8] = hand * new Transform3D(new Basis(tx, way, tx.Cross(way)), new Vector3(0.028f, 0.022f, 0f) * k);
    }

    /// <summary>The fingers of a hanging hand, each piece on its own bone (the rest rig's hand: <see cref="BuildSkin"/>).</summary>
    private static void BendingFingers(MeshScratch s, Vector3 elbow, Vector3 wrist, float side, float k, Color colour)
    {
        Span<Transform3D> bones = stackalloc Transform3D[FingerBones];
        FingerFrames(HandBone(elbow, wrist, side), side, k, RelaxedHand, bones);
        int part = PartFinger + (side < 0f ? 0 : FingerBones);
        var was = s.Rest ?? MeshScratch.RestMap.Rigid(Transform3D.Identity);
        ReadOnlySpan<float> lengths = [0.066f, 0.072f, 0.068f, 0.054f];
        for (int i = 0; i < 4; i++)
        {
            float first = FirstJoint * k, second = lengths[i] * k - first;
            // the first piece goes a little into the second, so a bent finger has no hole at its joint
            using (s.Resting(was with { Part = part + i }))
                s.Box(bones[i] * new Vector3(0f, first * 0.5f + 0.003f * k, 0f), new Vector3(0.0145f * k, first + 0.006f * k, 0.019f * k), colour, bones[i].Basis);
            using (s.Resting(was with { Part = part + 4 + i }))
                s.Box(bones[4 + i] * new Vector3(0f, second * 0.5f, 0f), new Vector3(0.0142f * k, second, 0.0186f * k), colour, bones[4 + i].Basis);
        }
        using (s.Resting(was with { Part = part + 8 }))
            s.Tube(bones[8].Origin, bones[8] * new Vector3(0f, 0.055f * k, 0f), 0.013f * k, 0.009f * k, colour, 5);
    }

    /// <summary>How far the middle finger's tip is from the wrist as last posed, m: for the checks. 0 without finger bones.</summary>
    internal static float FingerReachOf(SkinnedFigure f, bool left)
    {
        if (f.Skin is not { Body: { Fingers: true } body }) return 0f;
        int at = body.FingersAt + (left ? 0 : FingerBones);
        return f.TipOf(at + 5, 0.039f * body.Shape.Hand).DistanceTo(f.BoneAt(left ? BoneHandL : BoneHandR));
    }

    [Showcase("Figures", "Hands that open and close", Figure = true)]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseFingers()
    {
        foreach (var (name, open) in new[] { ("Fist", 0f), ("Half open", 0.4f), ("Hanging", RelaxedHand), ("Open", 1f) })
            yield return (name, () =>
            {
                var figure = new SkinnedFigure { MaterialOverride = FigureMaterial() };
                figure.Show(new FigureLook(HumanPalette.ForRider(2)) { Fingers = true });
                figure.SetFingers(open, open);
                PosePosed(figure, HumanPose.Standing);
                return figure;
            });
    }
}
