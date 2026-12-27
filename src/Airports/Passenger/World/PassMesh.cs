using Godot;
using UnitSport.Avatar;
using UnitSport.Items;

namespace UnitSport.Airports.Passenger;

/// <summary>A printed boarding pass in the hand (#2935): a card pinched by its stub, a coloured band, the lines and the bars. Plain lettering, no logo.</summary>
public static class PassMesh
{
    /// <summary>The card, metres: as long as a real one.</summary>
    public const float Width = 0.19f, Height = 0.082f;
    /// <summary>The card's middle over the mesh's origin, for the first person's view and the icon.</summary>
    private const float Up = 0.05f, Ahead = 0.02f;

    // how a hand has it (hand-object-rules, pinch): its stub lies on the pads of the fingers, the thumb on its corner. In the open hand's own
    // frame, from the wrist (thumb side, along the hand, towards the palm's inside): it starts past the thumb's root, leans as the finger
    // tips do, and goes on ahead of them.
    private const float FromWrist = 0.062f, FromPalm = 0.0169f, TowardsThumb = 0.02f, Lean = 0.2134f;

    /// <summary>The card in the item hand's bone frame (<c>GaitMounts.BoneBasisItem</c> at <c>HandL</c>).</summary>
    public static readonly Transform3D InHand = Held();

    private static Transform3D Held()
    {
        var ahead = new Vector3(0, Mathf.Cos(Lean), Mathf.Sin(Lean));
        // read from the wearer's side: up is the thumb's side, the far end is where the lines begin
        var basis = new Basis(-ahead, Vector3.Right, -ahead.Cross(Vector3.Right));
        return new Transform3D(basis, new Vector3(TowardsThumb, FromWrist, FromPalm) + ahead * (Width / 2) - basis * new Vector3(0, Up, -Ahead));
    }

    public static void Append(MeshScratch s)
    {
        Color paper = new(0.95f, 0.95f, 0.93f), band = new(0.16f, 0.35f, 0.62f), ink = new(0.13f, 0.14f, 0.17f), grey = new(0.62f, 0.64f, 0.67f);
        s.Box(new Vector3(0, Up, Ahead), new Vector3(Width, Height, 0.0012f), paper);
        // printed on the side its holder reads (built, the mesh is turned half round: that is +Z, and x to the right)
        void Print(float x, float y, float w, float h, Color c) => s.Box(new Vector3(-x, Up + y, Ahead - 0.0008f), new Vector3(w, h, 0.0005f), c);
        Print(0, 0.033f, Width, 0.014f, band);
        Print(0.045f, -0.007f, 0.0012f, 0.064f, grey);      // the stub
        Print(-0.062f, 0.012f, 0.05f, 0.009f, ink);         // from, to
        Print(0.002f, 0.012f, 0.05f, 0.009f, ink);
        Print(-0.072f, -0.004f, 0.03f, 0.004f, grey);
        Print(-0.032f, -0.004f, 0.03f, 0.004f, grey);
        Print(0.008f, -0.004f, 0.03f, 0.004f, grey);
        Print(0.069f, 0.012f, 0.03f, 0.009f, ink);          // the seat, on the stub
        ReadOnlySpan<float> bars = [0.003f, 0.0015f, 0.004f, 0.0015f, 0.0025f, 0.005f, 0.0015f, 0.003f, 0.002f, 0.004f, 0.0015f, 0.003f];
        float at = -0.085f;
        foreach (float b in bars) { Print(at + b / 2, -0.024f, b, 0.016f, ink); at += b + 0.0035f; }
        at = 0.054f;
        foreach (float b in bars[..6]) { Print(at + b / 2, -0.018f, b, 0.024f, ink); at += b + 0.003f; }
    }
}
