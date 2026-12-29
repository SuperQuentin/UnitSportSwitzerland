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
    public static readonly Transform3D CardInHand = Held(CardLong, 0.0212f, 0.027f);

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
        s.Box(Vector3.Zero, new Vector3(CardLong, CardHigh, CardThick), body);
        // the band, the photo and the name stand proud of the card by half a millimetre (general/zfight), on both faces the band
        foreach (float z in new[] { -1f, 1f })
            s.Box(new Vector3(0, 0.017f, z * (CardThick / 2 + 0.0004f)), new Vector3(CardLong - 0.004f, 0.012f, 0.0008f), band);
        s.Box(new Vector3(0.022f, -0.008f, CardThick / 2 + 0.0004f), new Vector3(0.022f, 0.026f, 0.0008f), ink);
        s.Box(new Vector3(-0.014f, -0.014f, CardThick / 2 + 0.0004f), new Vector3(0.036f, 0.005f, 0.0008f), ink);
    }
}
