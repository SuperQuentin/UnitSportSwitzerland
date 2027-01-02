using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// The one clasp of the film (#3150), for <see cref="SlippingHands"/> and <see cref="HeldHands"/>: a grown right hand down from
/// the top, its palm to the reader, holds a child's right hand coming from the lower left, palm against palm and across it. The
/// grown fingers go behind the child's hand, under it and up on its back, the grown thumb lies over it, the child's fingers curl
/// round the grown hand's edge. Frame: x to the reader's right, y up, z to the reader; metres. The angles were fitted
/// numerically so that the skins touch without crossing.
/// </summary>
internal static class HandClasp
{
    internal const float ChildScale = 0.72f, ChildGirth = 1.12f;

    // directions of the fingers, degrees from x; the child's hand a little tilted (radians); its wrist in the grown hand's frame
    private const float GrownAngle = 258.344f, ChildAngle = 11.083f;
    private static readonly Vector3 ChildTilt = new(0.076f, 0.081f, -0.143f), ChildWrist = new(0.003f, 0.032f, -0.092f);
    // the middle of the clasp in the grown hand's frame, and where it sits above the piece's origin (the captions are below)
    private static readonly Vector3 Middle = new(-0.035f, 0.029f, -0.08f), Lift = new(0f, 0.025f, 0f);

    // per finger: spread, knuckle, middle joint, tip; per thumb joint: toward the palm, out
    private static readonly Vector4[] GrownHeld = [new(-0.041f, 0.15f, 0.893f, 0.658f), new(-0.025f, 0.337f, 1.279f, 0.804f), new(0.013f, 0.421f, 1.466f, 0.786f), new(0.055f, 0.175f, 1.155f, 0.776f)];
    private static readonly Vector2[] GrownThumbHeld = [new(0.628f, 0.167f), new(0.349f, -0.517f), new(0.349f, -0.441f)];
    private static readonly Vector4[] ChildHeld = [new(-0.001f, 0.902f, 1.111f, 0.685f), new(0.001f, 1.033f, 1.197f, 0.704f), new(0.002f, 1.053f, 1.203f, 0.703f), new(0.002f, 1.028f, 1.133f, 0.671f)];
    private static readonly Vector2[] ChildThumbHeld = [new(0.189f, 0.424f), new(0.199f, -0.22f), new(0.151f, -0.201f)];
    private static readonly Vector3[] GrownOpen = [new(0.05f, 0.35f, 0.2f), new(0.08f, 0.4f, 0.22f), new(0.1f, 0.45f, 0.25f), new(0.12f, 0.5f, 0.28f)];
    private static readonly Vector2[] GrownThumbOpen = [new(0.6f, 0.7f), new(0.1f, 0f), new(0.1f, 0f)];
    private static readonly Vector4[] ChildOpen = [new(-0.07f, 0.1f, 0.2f, 0.12f), new(-0.02f, 0.12f, 0.25f, 0.15f), new(0.03f, 0.15f, 0.28f, 0.17f), new(0.09f, 0.18f, 0.3f, 0.2f)];
    private static readonly Vector2[] ChildThumbOpen = [new(0.05f, 0.6f), new(0f, 0f), new(0f, 0f)];

    // out of the clasp: metres apart; then the child's hand toward the reader and up (metres); how closed the grown knuckles,
    // middle joints, tips and thumb are, and the child's hand. Fitted like the clasp, each row and the steps between.
    private static readonly float[][] Way =
    [
        [0f, 0f, 0f, 1f, 1f, 1f, 1f, 1f],
        [0.005f, -0.001f, -0.001f, 0.916f, 0.85f, 0.981f, 0.833f, 1f],
        [0.01f, -0.001f, -0.005f, 0.512f, 0.483f, 0.968f, 0.64f, 0.853f],
        [0.016f, 0f, -0.007f, 0.449f, 0.418f, 0.968f, 0.4f, 0.802f],
        [0.024f, 0.001f, -0.01f, 0.418f, 0.35f, 0.963f, 0.286f, 0.699f],
        [0.029f, 0.004f, -0.018f, 0.27f, -0.1f, 0.663f, 0.214f, 0.613f],
        [0.033f, 0.01f, -0.02f, 0.27f, -0.097f, 0.663f, 0.193f, 0.521f],
        [0.036f, 0.01f, -0.02f, 0.27f, -0.097f, 0.663f, 0.185f, 0.483f],
        [0.039f, 0.01f, -0.02f, 0.27f, -0.097f, 0.663f, 0.177f, 0.44f],
        [0.042f, 0.012f, -0.02f, 0.27f, -0.097f, 0.663f, 0.17f, 0.399f],
        [0.044f, 0.013f, -0.02f, 0.27f, -0.097f, 0.663f, 0.165f, 0.38f],
        [0.047f, 0.015f, -0.02f, 0.27f, -0.097f, 0.663f, 0.158f, 0.351f],
        [0.05f, 0.017f, -0.021f, 0.27f, -0.098f, 0.663f, 0.15f, 0.327f],
        [0.056f, 0.017f, -0.021f, 0.27f, -0.098f, 0.663f, 0.135f, 0.236f],
        [0.062f, 0.017f, -0.021f, 0.269f, -0.1f, 0.663f, 0.12f, 0.155f],
        [0.072f, 0.045f, -0.02f, 0.266f, -0.1f, 0.663f, 0.097f, 0.049f],
        [0.085f, 0.045f, -0.019f, 0.259f, -0.1f, 0.663f, 0.075f, 0f],
        [0.1f, 0.045f, -0.019f, 0.259f, -0.1f, 0.663f, 0.05f, 0f],
        [0.12f, 0.045f, -0.019f, 0.259f, -0.1f, 0.663f, 0.033f, 0f],
        [0.16f, 0.045f, -0.019f, 0.259f, -0.1f, 0.663f, 0f, 0f],
    ];

    /// <summary>The way the child's fingers point: it comes along this and slips away against it.</summary>
    internal static Vector3 Along { get; } = -ChildBasis().Z;

    private static Basis GrownBasis()
    {
        float a = Mathf.DegToRad(GrownAngle);
        var z = new Vector3(-Mathf.Cos(a), -Mathf.Sin(a), 0f);
        return new Basis(Vector3.Back.Cross(z), Vector3.Back, z);
    }

    private static Basis ChildBasis()
    {
        float a = Mathf.DegToRad(ChildAngle);
        var z = new Vector3(-Mathf.Cos(a), -Mathf.Sin(a), 0f);
        return new Basis(Vector3.Forward.Cross(z), Vector3.Forward, z) * Basis.FromEuler(ChildTilt);
    }

    /// <summary>Both hands as clasped, each under its own node, which moves it away.</summary>
    internal static void Place(FilmHand grown, Node3D grownSide, FilmHand child, Node3D childSide)
    {
        var basis = GrownBasis();
        var wrist = Lift - basis * Middle;
        grown.Transform = new Transform3D(basis, wrist);
        child.Transform = new Transform3D(ChildBasis().Scaled(Vector3.One * ChildScale), wrist + basis * ChildWrist);
        grownSide.AddChild(grown);
        childSide.AddChild(child);
    }

    /// <summary>The two hands <paramref name="apart"/> metres from the clasp (0 holding), along the child's fingers: the one way
    /// in and out on which neither goes through the other.</summary>
    internal static void At(FilmHand grown, FilmHand child, Node3D childSide, float apart)
    {
        int i = 0;
        while (i + 2 < Way.Length && Way[i + 1][0] < apart) i++;
        float[] a = Way[i], b = Way[i + 1];
        float u = Mathf.Clamp((apart - a[0]) / (b[0] - a[0]), 0f, 1f);
        float V(int c) => Mathf.Lerp(a[c], b[c], u);
        childSide.Position = -Along * apart + new Vector3(0f, V(2), V(1));

        System.Span<Vector4> fingers = stackalloc Vector4[4];
        System.Span<Vector2> thumb = stackalloc Vector2[3];
        for (int f = 0; f < 4; f++)
        {
            var (open, held) = (GrownOpen[f], GrownHeld[f]);
            fingers[f] = new Vector4(held.X, Mathf.Lerp(open.X, held.Y, V(3)), Mathf.Lerp(open.Y, held.Z, V(4)), Mathf.Lerp(open.Z, held.W, V(5)));
        }
        for (int j = 0; j < 3; j++) thumb[j] = GrownThumbOpen[j].Lerp(GrownThumbHeld[j], V(6));
        grown.PoseJoints(fingers, thumb);
        for (int f = 0; f < 4; f++) fingers[f] = ChildOpen[f].Lerp(ChildHeld[f], V(7));
        for (int j = 0; j < 3; j++) thumb[j] = ChildThumbOpen[j].Lerp(ChildThumbHeld[j], V(7));
        child.PoseJoints(fingers, thumb);
    }
}
