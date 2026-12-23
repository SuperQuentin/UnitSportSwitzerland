using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Items;
using static UnitSport.Occasions.PropColors;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The dealers' den's props (#2342, phase 5), shown in the model viewer under "Furcon": the convention badge, the art print and the marmot plush (as the
/// keepsake items held in the hand, and laid out on a stall's counter), and the stall's sign board, which a dealer's desk gets behind its counter. Meshes
/// are built once; nothing in them moves, and a stall's text is a label set once. Authored in the node's own frame (front +Z), like the stage's props.
/// </summary>
public static class FurconDenModels
{
    private static readonly Color Teal = Matte(FurconBrand.Teal.R, FurconBrand.Teal.G, FurconBrand.Teal.B);
    private static readonly Color DeepTeal = Matte(FurconBrand.DeepTeal.R, FurconBrand.DeepTeal.G, FurconBrand.DeepTeal.B);
    private static readonly Color Rose = Matte(FurconBrand.Rose.R, FurconBrand.Rose.G, FurconBrand.Rose.B);
    private static readonly Color Cream = Matte(FurconBrand.Cream.R, FurconBrand.Cream.G, FurconBrand.Cream.B);
    private static readonly Color Fur = Matte(0.62f, 0.45f, 0.30f);
    private static readonly Color FurLight = Matte(0.86f, 0.74f, 0.56f);
    private static readonly Color Ink = Matte(0.08f, 0.07f, 0.09f);
    private static readonly Color Wood = Matte(0.55f, 0.38f, 0.22f);
    private static readonly Color Plum = Matte(0.18f, 0.10f, 0.25f);
    private static readonly Color Pumpkin = Matte(0.91f, 0.45f, 0.11f);

    // ---- the keepsakes (held in the hand, in the XY plane facing +Z) -------------------------------------

    /// <summary>A keepsake as the held mesh of its item: about 0.14 to 0.2 m across.</summary>
    public static void AppendWare(MeshScratch s, ItemId id)
    {
        switch (id)
        {
            case ItemId.ConBadge:
                // a round badge: a teal disc, a cream face 1 cm proud of it, a rose paw pad and four toes, a pin bar behind
                s.Tube(new Vector3(0, 0, -0.008f), new Vector3(0, 0, 0.008f), 0.075f, 0.075f, Teal, 16);
                s.Tube(new Vector3(0, 0, 0.004f), new Vector3(0, 0, 0.018f), 0.067f, 0.062f, Cream, 16);   // from inside the disc: no gap between the two
                s.Tube(new Vector3(0, -0.012f, 0.003f), new Vector3(0, -0.012f, 0.028f), 0.026f, 0.026f, Rose, 10);
                foreach (var (x, y) in new[] { (-0.034f, 0.022f), (-0.012f, 0.038f), (0.012f, 0.038f), (0.034f, 0.022f) })
                    s.Tube(new Vector3(x, y, 0.003f), new Vector3(x, y, 0.028f), 0.011f, 0.011f, Rose, 8);
                s.Box(new Vector3(0, 0, -0.016f), new Vector3(0.1f, 0.012f, 0.006f), Matte(0.62f, 0.62f, 0.66f));
                break;
            case ItemId.ArtPrint:
                // a framed picture: wooden frame, cream mat, the meadow (teal sky over a rose hill) and a tan marmot on it
                // each layer is built up in steps of 8.5 mm (z-fighting: faces closer than 8 mm that face the same way flicker)
                s.Box(new Vector3(0, 0, 0), new Vector3(0.22f, 0.28f, 0.02f), Wood);
                s.Box(new Vector3(0, 0, 0.01425f), new Vector3(0.19f, 0.25f, 0.0085f), Cream);
                s.Box(new Vector3(0, 0.03f, 0.0185f), new Vector3(0.16f, 0.14f, 0.017f), Teal);
                s.Box(new Vector3(0, -0.0625f, 0.0185f), new Vector3(0.16f, 0.045f, 0.017f), Rose);
                s.Box(new Vector3(-0.01f, -0.03f, 0.02275f), new Vector3(0.05f, 0.035f, 0.0255f), Fur);
                s.Box(new Vector3(0.025f, -0.018f, 0.0270f), new Vector3(0.025f, 0.025f, 0.034f), FurLight);
                break;
        }
    }

    /// <summary>The marmot plush for a stall's counter (the item itself is the arcade's, with its own held look): the convention's version in the event's colours.</summary>
    private static void Plush(MeshScratch s)
    {
        // a round plush: a fat body, a belly patch, a head with two ears, a muzzle and two eyes (sitting, facing +Z)
        s.RoundedBox(new Vector3(0, -0.02f, 0), new Vector3(0.14f, 0.12f, 0.11f), Fur);
        s.Box(new Vector3(0, -0.025f, 0.058f), new Vector3(0.07f, 0.07f, 0.015f), FurLight);
        s.RoundedBox(new Vector3(0, 0.06f, 0.004f), new Vector3(0.1f, 0.08f, 0.09f), Fur);
        foreach (float x in new[] { -1f, 1f })
        {
            s.Box(new Vector3(x * 0.042f, 0.108f, 0.0f), new Vector3(0.028f, 0.028f, 0.022f), Fur);
            s.Box(new Vector3(x * 0.026f, 0.066f, 0.05f), new Vector3(0.012f, 0.014f, 0.018f), Ink);
        }
        s.Box(new Vector3(0, 0.046f, 0.05f), new Vector3(0.045f, 0.03f, 0.032f), FurLight);
        s.Box(new Vector3(0, 0.049f, 0.068f), new Vector3(0.016f, 0.01f, 0.017f), Ink);
    }

    public static ArrayMesh WareMesh(ItemId id)
    {
        var s = new MeshScratch();
        if (id is ItemId.ConShirt or ItemId.HalloweenShirt) FoldedShirt(s, id == ItemId.HalloweenShirt);
        else if (id == ItemId.PlushMarmot) Plush(s);
        else AppendWare(s, id);
        return s.Build();
    }

    /// <summary>A shirt folded on a counter: a flat teal (or plum) pad, the cream collar band and a rose (or orange) print on the front.</summary>
    private static void FoldedShirt(MeshScratch s, bool halloween)
    {
        var body = halloween ? Plum : Teal;
        var print = halloween ? Pumpkin : Rose;
        s.Box(new Vector3(0, 0.03f, 0), new Vector3(0.34f, 0.06f, 0.26f), body);
        s.Box(new Vector3(0, 0.066f, -0.10f), new Vector3(0.14f, 0.012f, 0.045f), Cream);
        s.Box(new Vector3(0, 0.066f, 0.04f), new Vector3(0.1f, 0.012f, 0.09f), print);
        foreach (float x in new[] { -1f, 1f })
            s.Box(new Vector3(x * 0.185f, 0.03f, -0.07f), new Vector3(0.04f, 0.05f, 0.1f), body);
    }

    // ---- a stall (the dealers' hall's ConDesk is the counter; this is what stands behind and on it) -----------

    private static ArrayMesh? _board;
    private static readonly Dictionary<ItemId, ArrayMesh> Wares = new();

    /// <summary>The middle of a stall's sign over the floor, m: its foot is over the head of the dealer who stands behind the desk, its top under a 2.6 m ceiling.</summary>
    private const float SignY = 2.2f;

    /// <summary>The sign board: two posts and a teal board with a cream border, 1.7 m wide and standing 2.45 m, its face towards +Z.</summary>
    public static ArrayMesh Board()
    {
        if (_board != null) return _board;
        var s = new MeshScratch();
        foreach (float x in new[] { -0.82f, 0.82f })
            s.Box(new Vector3(x, (SignY - 0.265f) / 2, 0), new Vector3(0.07f, SignY - 0.265f, 0.07f), Wood);   // up to the rose strip, not through it
        s.Box(new Vector3(0, SignY, 0), new Vector3(1.74f, 0.5f, 0.05f), Cream);
        s.Box(new Vector3(0, SignY, 0.04f), new Vector3(1.64f, 0.4f, 0.03f), Teal);
        s.Box(new Vector3(0, SignY, -0.04f), new Vector3(1.64f, 0.4f, 0.03f), Teal);
        s.Box(new Vector3(0, SignY - 0.245f, 0.0f), new Vector3(1.80f, 0.04f, 0.075f), Rose);
        return _board = s.Build();
    }

    /// <summary>
    /// A stall's backdrop as one node at the desk's middle, facing +Z: the board with its sign (a label, set once) and the wares on the counter (rigid
    /// meshes, built once per item). Built when the room is dressed, never per frame.
    /// </summary>
    public static Node3D Stall(string sign, IEnumerable<ItemId> wares, float counterY = 0.95f, float width = 2.0f)
    {
        var n = new Node3D { Name = "DenStall" };
        var frame = FurconModels.FrameMaterial();
        n.AddChild(FurconStageModels.Mount("Board", Board(), frame, new Vector3(0, 0, -0.38f)));
        n.AddChild(new Label3D
        {
            Name = "Sign", Text = sign, FontSize = 56, PixelSize = 0.0027f, Modulate = new Color(0.98f, 0.94f, 0.85f), OutlineSize = 6, OutlineModulate = new Color(0.05f, 0.30f, 0.33f),
            Position = new Vector3(0, SignY, -0.38f + 0.062f), NoDepthTest = false, Shaded = false,
        });
        var list = wares.ToList();
        for (int i = 0; i < list.Count; i++)
        {
            var id = list[i];
            if (!Wares.TryGetValue(id, out var mesh)) Wares[id] = mesh = WareMesh(id);
            float x = list.Count == 1 ? 0 : (i - (list.Count - 1) / 2f) * width / Math.Max(2, list.Count);
            bool flat = id is ItemId.ConShirt or ItemId.HalloweenShirt;
            // the keepsakes stand up on the counter, a little bigger than in the hand; a shirt lies folded
            var mi = FurconStageModels.Mount("Ware" + i, mesh, frame, new Vector3(x, counterY + (flat ? 0.002f : 0.14f), 0));
            if (!flat) mi.Scale = Vector3.One * 1.6f;
            n.AddChild(mi);
        }
        return n;
    }

    [Showcase("Furcon", "Dealer's stall")]
    public static Node3D StallDemo()
    {
        var n = new Node3D { Name = "FurconDenStall" };
        n.AddChild(new MeshInstance3D
        {
            Name = "Counter", Mesh = new BoxMesh { Size = new Vector3(2.0f, 0.95f, 0.9f) }, Position = new Vector3(0, 0.465f, 0),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.55f, 0.40f, 0.26f) },
        });
        n.AddChild(Stall("Marmot plush", [ItemId.PlushMarmot, ItemId.ConBadge, ItemId.ArtPrint]));
        return n;
    }

    [Showcase("Furcon", "Folded con shirts")]
    public static Node3D ShirtsDemo()
    {
        var n = new Node3D { Name = "FurconShirts" };
        var frame = FurconModels.FrameMaterial();
        n.AddChild(FurconStageModels.Mount("Shirt", WareMesh(ItemId.ConShirt), frame, new Vector3(-0.22f, 0, 0)));
        n.AddChild(FurconStageModels.Mount("HalloweenShirt", WareMesh(ItemId.HalloweenShirt), frame, new Vector3(0.22f, 0, 0)));
        return n;
    }
}
