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
    public static readonly Transform3D InHand = Pinched(Width);

    /// <summary>A flat thing <paramref name="length"/> long, built about the card's middle, pinched by its near end as the pass is
    /// (also the folded cardboard box, #3294).</summary>
    public static Transform3D Pinched(float length)
    {
        var ahead = new Vector3(0, Mathf.Cos(Lean), Mathf.Sin(Lean));
        // read from the wearer's side: up is the thumb's side, the far end is where the lines begin
        var basis = new Basis(-ahead, Vector3.Right, -ahead.Cross(Vector3.Right));
        return new Transform3D(basis, new Vector3(TowardsThumb, FromWrist, FromPalm) + ahead * (length / 2) - basis * new Vector3(0, Up, -Ahead));
    }

    public static void Append(MeshScratch s)
    {
        Color paper = new(0.95f, 0.95f, 0.93f), band = new(0.16f, 0.35f, 0.62f), ink = new(0.13f, 0.14f, 0.17f), grey = new(0.62f, 0.64f, 0.67f);
        var printed = new List<(float X0, float X1, float Y0, float Y1, Color Ink)> { (-Width / 2, Width / 2, -Height / 2, Height / 2, paper) };
        void Print(float x, float y, float w, float h, Color c) => printed.Add((x - w / 2, x + w / 2, y - h / 2, y + h / 2, c));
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

        // printed on the side its holder reads (built, the mesh is turned half round: that is +Z, and x to the right). One face cut along the
        // print, each piece in the colour of what was printed last there: ink on paper lies in its plane, not over it (general/zfight).
        const float thick = 0.0012f;
        float[] xs = Cuts(printed.SelectMany(p => new[] { p.X0, p.X1 }), Width / 2), ys = Cuts(printed.SelectMany(p => new[] { p.Y0, p.Y1 }), Height / 2);
        for (int j = 0; j + 1 < ys.Length; j++)
            for (int i = 0, to; i + 1 < xs.Length; i = to)
            {
                var ink0 = InkAt(i, j);
                for (to = i + 1; to + 1 < xs.Length && InkAt(to, j) == ink0; to++) { }
                Side(xs[i], xs[to], ys[j], ys[j + 1], -1, ink0);
            }
        Side(-Width / 2, Width / 2, -Height / 2, Height / 2, 1, paper);
        foreach (int e in stackalloc[] { -1, 1 })
        {
            float x = e * Width / 2, y = Up + e * Height / 2, z0 = Ahead - thick / 2, z1 = Ahead + thick / 2;
            s.Face([new(x, Up - Height / 2, z0), new(x, Up + Height / 2, z0), new(x, Up + Height / 2, z1), new(x, Up - Height / 2, z1)], new Vector3(e, 0, 0), paper);
            s.Face([new(-Width / 2, y, z0), new(Width / 2, y, z0), new(Width / 2, y, z1), new(-Width / 2, y, z1)], new Vector3(0, e, 0), paper);
        }

        void Side(float x0, float x1, float y0, float y1, int way, Color c)
        {
            float z = Ahead + way * thick / 2;
            s.Face([new(-x0, Up + y0, z), new(-x1, Up + y0, z), new(-x1, Up + y1, z), new(-x0, Up + y1, z)], new Vector3(0, 0, way), c);
        }
        Color InkAt(int i, int j)
        {
            float x = (xs[i] + xs[i + 1]) / 2, y = (ys[j] + ys[j + 1]) / 2;
            return printed.FindLast(p => x > p.X0 && x < p.X1 && y > p.Y0 && y < p.Y1).Ink;
        }
        // (the cuts in order, none twice nor off the card)
        static float[] Cuts(IEnumerable<float> at, float half)
        {
            var all = new List<float>();
            foreach (float v in at.Select(v => Math.Clamp(v, -half, half)).Order())
                if (all.Count == 0 || v - all[^1] > 1e-5f) all.Add(v);
            return [.. all];
        }
    }
}
