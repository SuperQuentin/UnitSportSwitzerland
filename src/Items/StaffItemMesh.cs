using Godot;
using UnitSport.Avatar;

namespace UnitSport.Items;

/// <summary>
/// The staff key and the staff card of a shop or bank (#3301) in the hand: pinched as the car key and the boarding pass
/// are (hand-object-rules; <c>CarKeyMesh</c>, <c>PassMesh</c>), the blade and the card going on ahead of the fingers.
/// </summary>
public static class StaffItemMesh
{
    /// <summary>A key's head with its cover, and a bank card, metres.</summary>
    public const float KeyHead = 0.034f, CardLong = 0.086f, CardHigh = 0.054f;
    private const float KeyThick = 0.008f, CardThick = 0.0012f;
    private const float FromWrist = 0.062f, Lean = 0.2134f;

    public static readonly Transform3D KeyInHand = Held(KeyHead + 0.012f, 0.019f, 0.030f);
    public static readonly Transform3D CardInHand = Held(CardLong, 0.0208f, 0.028f);

    private static Transform3D Held(float along, float fromPalm, float towardsThumb)
    {
        var ahead = new Vector3(0, Mathf.Cos(Lean), Mathf.Sin(Lean));
        var basis = new Basis(-ahead, Vector3.Right, -ahead.Cross(Vector3.Right));
        return new Transform3D(basis, new Vector3(towardsThumb, FromWrist, fromPalm) + ahead * (along / 2));
    }

    // away from the wrist is +x here (built, the mesh is turned half round)
    public static void AppendKey(MeshScratch s)
    {
        Color cover = new(0.62f, 0.14f, 0.12f), brass = new(0.79f, 0.62f, 0.25f), ring = new(0.72f, 0.74f, 0.77f);
        s.Box(Vector3.Zero, new Vector3(KeyHead, 0.034f, KeyThick), cover);
        s.Box(new Vector3(KeyHead / 2 + 0.019f, 0, 0), new Vector3(0.038f, 0.007f, 0.0024f), brass);
        foreach (float x in new[] { 0.022f, 0.031f }) s.Box(new Vector3(KeyHead / 2 + x, -0.0055f, 0), new Vector3(0.004f, 0.004f, 0.0024f), brass);
        s.Box(new Vector3(-KeyHead / 2 - 0.005f, 0, 0), new Vector3(0.01f, 0.012f, 0.002f), ring);
    }

    public static void AppendCard(MeshScratch s)
    {
        Color body = new(0.93f, 0.94f, 0.95f), band = new(0.12f, 0.45f, 0.38f), ink = new(0.14f, 0.15f, 0.18f);
        const float w = CardLong / 2, h = CardHigh / 2, t = CardThick / 2;
        // each face is cut along its print and every piece is one colour: ink on a card lies in its plane, not over it
        // (general/zfight; PassMesh does the same)
        ReadOnlySpan<float> xs = [-w, -w + 0.002f, -0.032f, 0.004f, 0.011f, 0.033f, w - 0.002f, w], ys = [-h, -0.0215f, -0.0165f, -0.011f, 0.005f, 0.011f, 0.023f, h];
        foreach (int way in stackalloc[] { -1, 1 })
            for (int j = 0; j + 1 < ys.Length; j++)
                for (int i = 0; i + 1 < xs.Length; i++)
                {
                    float x0 = xs[i], x1 = xs[i + 1], y0 = ys[j], y1 = ys[j + 1], x = (x0 + x1) / 2, y = (y0 + y1) / 2, z = way * t;
                    // the band on both faces; the photo and the name on the front
                    var c = y > 0.011f && y < 0.023f && x > -w + 0.002f && x < w - 0.002f ? band
                        : way > 0 && x > 0.011f && x < 0.033f && y > -0.0215f && y < 0.005f ? ink
                        : way > 0 && x > -0.032f && x < 0.004f && y > -0.0165f && y < -0.011f ? ink : body;
                    s.Face([new(x0, y0, z), new(x1, y0, z), new(x1, y1, z), new(x0, y1, z)], new Vector3(0, 0, way), c);
                }
        foreach (int e in stackalloc[] { -1, 1 })
        {
            s.Face([new(e * w, -h, -t), new(e * w, h, -t), new(e * w, h, t), new(e * w, -h, t)], new Vector3(e, 0, 0), body);
            s.Face([new(-w, e * h, -t), new(w, e * h, -t), new(w, e * h, t), new(-w, e * h, t)], new Vector3(0, e, 0), body);
        }
    }
}
