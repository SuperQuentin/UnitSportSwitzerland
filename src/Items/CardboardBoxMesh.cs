using Godot;
using UnitSport.Avatar;
using UnitSport.Core;

namespace UnitSport.Items;

/// <summary>
/// The cardboard box's meshes (#3294), built once: the box over a player (bottom open, a slot to look through in
/// front), one shoe under it, and the flat-packed box held in the hand. Authored facing +Z (<see cref="MeshScratch"/>):
/// a node turned like its body has the slot in front (-Z).
/// </summary>
public static class CardboardBoxMesh
{
    private static readonly Color Kraft = new(0.68f, 0.51f, 0.31f);
    private static readonly Color KraftDark = new(0.55f, 0.40f, 0.23f);
    private static readonly Color Inside = new(0.34f, 0.25f, 0.15f);
    private static readonly Color Tape = new(0.82f, 0.71f, 0.48f);
    private static readonly Color Ink = new(0.20f, 0.14f, 0.10f);
    private static readonly Color Shoe = new(0.16f, 0.14f, 0.13f);
    private static readonly Color Sock = new(0.45f, 0.47f, 0.52f);

    /// <summary>The slot: its width, and its bottom and top over the feet, m.</summary>
    public const float SlotWidth = 0.40f, SlotLow = 0.80f, SlotHigh = 0.93f;
    private const float Wall = 0.014f;

    private static ArrayMesh? _box, _foot;

    public static ArrayMesh Box => _box ??= BuildBox(new MeshScratch());
    public static ArrayMesh Foot => _foot ??= BuildFoot(new MeshScratch());

    // the builders take their scratch, so the model viewer lists the box once (Show), not under "Unlisted" too
    private static ArrayMesh BuildBox(MeshScratch s)
    {
        const float w = CardboardBoxRules.Width, d = CardboardBoxRules.Depth, y0 = CardboardBoxRules.Bottom, y1 = CardboardBoxRules.Top;
        float h = y1 - y0, mid = (y0 + y1) * 0.5f, hw = w * 0.5f, hd = d * 0.5f;
        // a wall and its darker liner just inside it, so the eye inside sees card, not the sky
        void Panel(Vector3 at, Vector3 size, Vector3 inward)
        {
            s.Box(at, size, Kraft);
            var thin = new Vector3(inward.X != 0 ? 0.002f : size.X - 0.06f, size.Y - 0.03f, inward.Z != 0 ? 0.002f : size.Z - 0.06f);
            s.Box(at + inward * (Wall * 0.5f + 0.013f), thin, Inside);
        }
        Panel(new Vector3(0, mid, -hd), new Vector3(w, h, Wall), Vector3.Back);
        Panel(new Vector3(-hw, mid, 0), new Vector3(Wall, h, d), Vector3.Right);
        Panel(new Vector3(hw, mid, 0), new Vector3(Wall, h, d), Vector3.Left);
        // the front, round the slot
        float side = (w - SlotWidth) * 0.5f;
        Panel(new Vector3(0, (y0 + SlotLow) * 0.5f, hd), new Vector3(w, SlotLow - y0, Wall), Vector3.Forward);
        Panel(new Vector3(0, (SlotHigh + y1) * 0.5f, hd), new Vector3(w, y1 - SlotHigh, Wall), Vector3.Forward);
        foreach (int k in new[] { -1, 1 })
            Panel(new Vector3(k * (hw - side * 0.5f), (SlotLow + SlotHigh) * 0.5f, hd), new Vector3(side, SlotHigh - SlotLow, Wall), Vector3.Forward);
        // the lid: two flaps a little apart, the tape over the seam. Every face stands 1 cm or more off the next (zfight)
        foreach (int k in new[] { -1, 1 })
            s.Box(new Vector3(k * (w * 0.25f + 0.008f), y1 + 0.006f, 0), new Vector3(w * 0.5f + 0.012f, 0.012f, d + 0.040f), k < 0 ? Kraft : KraftDark);
        s.Box(new Vector3(0, y1 + 0.020f, 0), new Vector3(0.09f, 0.008f, d + 0.064f), Tape);
        const float Off = Wall * 0.5f;   // a wall's outer face over its centre plane
        foreach (int k in new[] { -1, 1 })
            s.Box(new Vector3(0, y1 - 0.06f, k * (hd + Off + 0.006f)), new Vector3(0.09f, 0.12f, 0.012f), Tape);
        // worn edges, "this side up" arrows on the flanks and a label at the back
        foreach (int x in new[] { -1, 1 })
            foreach (int z in new[] { -1, 1 })
                s.Box(new Vector3(x * hw, mid, z * hd), new Vector3(0.036f, h - 0.04f, 0.036f), KraftDark);
        foreach (int k in new[] { -1, 1 })
            foreach (float z in new[] { -0.12f, 0.12f })
            {
                float x = k * (hw + Off + 0.006f);
                s.Box(new Vector3(x, 0.52f, z), new Vector3(0.012f, 0.20f, 0.035f), Ink);
                foreach (int a in new[] { -1, 1 })
                    s.Box(new Vector3(k * (hw + Off + 0.012f + (a < 0 ? 0f : 0.006f)), 0.60f, z + a * 0.033f),
                        new Vector3(0.024f + (a < 0 ? 0f : 0.012f), 0.10f, 0.030f), Ink, new Basis(Vector3.Right, -a * 0.75f));
            }
        s.Box(new Vector3(0, 0.66f, -(hd + Off + 0.006f)), new Vector3(0.30f, 0.18f, 0.012f), new Color(0.93f, 0.91f, 0.85f));
        for (int i = 0; i < 3; i++)
            s.Box(new Vector3(-0.02f, 0.70f - i * 0.045f, -(hd + Off + 0.012f)), new Vector3(0.22f - i * 0.04f, 0.012f, 0.024f), Ink);
        return s.Build();
    }

    /// <summary>A shoe with the ankle going up into the box, its sole on the ground, toe at authored +Z.</summary>
    private static ArrayMesh BuildFoot(MeshScratch s)
    {
        s.RoundedBox(new Vector3(0, 0.050f, 0.035f), new Vector3(0.12f, 0.10f, 0.25f), Shoe);
        s.Tube(new Vector3(0, 0.08f, -0.03f), new Vector3(0, CardboardBoxRules.Bottom + 0.06f, -0.03f), 0.050f, 0.058f, Sock, 8);
        return s.Build();
    }

    /// <summary>The folded box in the hand, m: a small flat carton, pinched by its near end (hand-object-rules), as thin as that grip takes.</summary>
    private const float HeldLength = 0.24f, HeldHeight = 0.082f, HeldThick = 0.002f;

    /// <summary>Its place in the item hand's bone frame.</summary>
    public static readonly Transform3D InHand = Airports.Passenger.PassMesh.Pinched(HeldLength);

    /// <summary>The box in the hand: folded flat, a strip of tape across it. Built about the boarding pass's middle, so one grip serves both.</summary>
    public static void AppendHeld(MeshScratch s)
    {
        const float tape = 0.04f, side = (HeldLength - tape) / 2;
        var middle = new Vector3(0, 0.05f, 0.02f);
        s.Box(middle, new Vector3(tape, HeldHeight, HeldThick), Tape);
        foreach (int e in stackalloc[] { -1, 1 })
            s.Box(middle + new Vector3(e * (tape + side) / 2, 0, 0), new Vector3(side, HeldHeight, HeldThick), Kraft);
    }

    [Showcase("Items", "Cardboard box, over a player")]
    private static Node3D Show()
    {
        var root = new Node3D();
        root.AddChild(new MeshInstance3D { Mesh = Box, MaterialOverride = HumanMeshBuilder.Material() });
        foreach (int k in new[] { -1, 1 })
            root.AddChild(new MeshInstance3D { Mesh = Foot, MaterialOverride = HumanMeshBuilder.Material(), Position = new Vector3(k * 0.14f, 0, 0) });
        return root;
    }
}
