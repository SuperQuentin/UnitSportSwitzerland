using Godot;
using UnitSport.Core;

namespace UnitSport.Avatar;

public enum LuggageKind : byte
{
    /// <summary>A checked case and a cabin one, upright on four wheels with the handle up: the origin on the floor under the handle's middle.</summary>
    Case, Cabin,
    /// <summary>The same lying flat with the handle in: the origin under its middle, its length along the way it goes.</summary>
    CaseFlat, CabinFlat,
    /// <summary>An airport's trolley, the origin on the floor between its uprights where the hands close.</summary>
    Cart,
    /// <summary>A security tray, and what lies in one.</summary>
    Tray, Coat,
    /// <summary>Boards with a name (<see cref="LuggageModel.Names"/>) of who waits in an arrivals hall (#3251), the origin on the floor between the two uprights the hands
    /// close round, as at the trolley.</summary>
    BoardA, BoardB, BoardC, BoardD, BoardE, BoardF, BoardG, BoardH, BoardI, BoardJ, BoardK, BoardL, BoardM, BoardN, BoardO, BoardP,
}

/// <summary>
/// Luggage (#2609), author space (+Z ahead): shared meshes, white where an instance's colour is the case's own. The handles are where
/// <see cref="HumanMeshBuilder.PoseLuggage"/> closes the hands, as thick as <see cref="HandGrip.Case"/> and <see cref="HandGrip.Cart"/> say.
/// </summary>
public static class LuggageModel
{
    private static readonly ArrayMesh?[] Made = new ArrayMesh?[Enum.GetValues<LuggageKind>().Length];
    private static readonly Color Dark = new("26282c"), Steel = new("a9adb2"), Rubber = new("1c1c1e"), Orange = new("e07a1f"), Grey = new("8d9298"), Shell = Colors.White, Groove = new("b4b4b4");
    /// <summary>The trolley's deck: over the floor, and its middle ahead of the hands, m.</summary>
    public const float DeckY = 0.21f, DeckZ = 0.56f;

    /// <summary>How far a rib or a base plate stands out of the shell, m: under 8 mm the two faces flicker (<c>--zfightcheck</c>).</summary>
    private const float Rib = 0.011f;

    /// <summary>What the name boards say: names many people have in the countries of the airports and those next to them, one for each of the crowd's boards.</summary>
    public static readonly string[] Names =
        ["MARTIN", "KELLER", "ROSSI", "SMITH", "FAVRE", "WEBER", "BIANCHI", "TREMBLAY", "DUBOIS", "MEIER", "WILSON", "ROCHAT", "FISCHER", "LEROY", "BROWN", "FONTANA"];

    /// <summary>A name board by its number.</summary>
    public static LuggageKind BoardOf(int number) => (LuggageKind)((byte)LuggageKind.BoardA + (byte)(number % Names.Length));

    public static readonly Color[] Colours =
    [
        new("1f2a44"), new("2a2c30"), new("8a1f2b"), new("35586e"), new("6d7278"), new("c9a227"), new("2f5a44"), new("b9bec4"), new("d0603a"), new("57406b"), new("1c1c1e"), new("7fa8c4"),
    ];

    /// <summary>Shared: do not change it.</summary>
    public static ArrayMesh Mesh(LuggageKind kind) => Made[(int)kind] ??= Build(kind);

    private static ArrayMesh Build(LuggageKind kind)
    {
        var s = new MeshScratch();
        switch (kind)
        {
            case LuggageKind.Case: Upright(s, new Vector3(0.27f, 0.62f, 0.43f)); break;
            case LuggageKind.Cabin: Upright(s, new Vector3(0.22f, 0.47f, 0.35f)); break;
            case LuggageKind.CaseFlat: Flat(s, new Vector3(0.43f, 0.27f, 0.62f)); break;
            case LuggageKind.CabinFlat: Flat(s, new Vector3(0.35f, 0.22f, 0.47f)); break;
            case LuggageKind.Cart: Trolley(s); break;
            case >= LuggageKind.BoardA: Board(s, Names[kind - LuggageKind.BoardA]); break;
            case LuggageKind.Tray:
                s.Box(new Vector3(0, 0.01f, 0), new Vector3(0.4f, 0.02f, 0.58f), Grey);
                foreach (int side in new[] { -1, 1 })
                {
                    s.Box(new Vector3(side * 0.195f, 0.06f, 0), new Vector3(0.016f, 0.1f, 0.6f), Grey);
                    s.Box(new Vector3(0, 0.06f, side * 0.292f), new Vector3(0.4f, 0.1f, 0.016f), Grey);
                }
                break;
            case LuggageKind.Coat:
                s.RoundedBox(new Vector3(-0.03f, 0.07f, -0.08f), new Vector3(0.27f, 0.1f, 0.33f), Shell);
                s.RoundedBox(new Vector3(-0.02f, 0.13f, -0.06f), new Vector3(0.2f, 0.05f, 0.24f), Groove);
                s.Box(new Vector3(0.07f, 0.035f, 0.18f), new Vector3(0.075f, 0.012f, 0.15f), Dark);
                break;
        }
        return s.Build();
    }

    private static void Board(MeshScratch s, string name)
    {
        const float x = HumanMeshBuilder.CartHandX, y = 1.345f, w = 2 * x + 0.05f, h = 0.27f, thick = 0.014f;
        foreach (int side in new[] { -1, 1 }) s.Tube(new Vector3(side * x, 1.04f, 0), new Vector3(side * x, y + h / 2 - 0.02f, 0), HandGrip.Cart.HandleRadius, Dark, 12);
        // before the uprights, the name on its front
        float z = HandGrip.Cart.HandleRadius + thick / 2;
        s.Box(new Vector3(0, y, z), new Vector3(w, h, thick), Shell);
        const float high = 0.11f, stroke = 0.016f;
        // the strokes stand out by a rib and end 5 mm inside: their backs over 8 mm from the board's back, which flickered (#3255)
        const float sunk = 0.005f;
        float wide = Math.Min(0.07f, 0.48f / name.Length - 0.016f);
        foreach (var (x0, y0, x1, y1, width) in Airports.Airfield.PaintFont.Lay(name, high, wide, 0.018, stroke, stroke))
        {
            var (a, b) = (new Vector2((float)x0, (float)y0), new Vector2((float)x1, (float)y1));
            var mid = (a + b) / 2;
            s.Box(new Vector3(mid.X, y - high / 2 + mid.Y, z + thick / 2 + (Rib - sunk) / 2), new Vector3(a.DistanceTo(b), (float)width, Rib + sunk), Dark, new Basis(Vector3.Back, MathF.Atan2(b.Y - a.Y, b.X - a.X)));
        }
    }

    private static void Upright(MeshScratch s, Vector3 size)
    {
        const float wheels = 0.06f;
        s.RoundedBox(new Vector3(0, wheels + size.Y / 2, 0), size, Shell);
        // the ribs of the shell, on both faces
        for (int k = -1; k <= 1; k++)
            foreach (int side in new[] { -1, 1 })
                s.Box(new Vector3(side * size.X / 2, wheels + size.Y / 2, k * size.Z * 0.24f), new Vector3(2 * Rib, size.Y * 0.78f, 0.02f), Groove);
        foreach (int x in new[] { -1, 1 })
            foreach (int z in new[] { -1, 1 })
                s.Tube(new Vector3(x * (size.X / 2 - 0.045f) - 0.012f, 0.03f, z * (size.Z / 2 - 0.05f)), new Vector3(x * (size.X / 2 - 0.045f) + 0.012f, 0.03f, z * (size.Z / 2 - 0.05f)), 0.03f, Rubber, 8);
        s.Box(new Vector3(0, wheels, 0), new Vector3(size.X - 0.04f, 2 * Rib, size.Z * 0.85f), Dark);
        // the pulled-up handle: two rods and the bar between them, where the hand closes
        foreach (int z in new[] { -1, 1 }) s.Tube(new Vector3(0, wheels + size.Y - 0.02f, z * 0.075f), new Vector3(0, HumanMeshBuilder.CaseHandleY, z * 0.075f), 0.007f, Steel, 6);
        s.Tube(new Vector3(0, HumanMeshBuilder.CaseHandleY, -0.085f), new Vector3(0, HumanMeshBuilder.CaseHandleY, 0.085f), HandGrip.Case.HandleRadius, Dark, 12);
    }

    private static void Flat(MeshScratch s, Vector3 size)
    {
        s.RoundedBox(new Vector3(0, size.Y / 2, 0), size, Shell);
        for (int k = -1; k <= 1; k++) s.Box(new Vector3(k * size.X * 0.24f, size.Y, 0), new Vector3(0.02f, 2 * Rib, size.Z * 0.78f), Groove);
        s.Box(new Vector3(0, size.Y * 0.62f, size.Z / 2 + 0.012f), new Vector3(0.14f, 0.022f, 0.024f), Dark);
        foreach (int x in new[] { -1, 1 })
            foreach (int y in new[] { 0, 1 })
                s.Box(new Vector3(x * (size.X / 2 - 0.05f), 0.045f + y * (size.Y - 0.09f), -size.Z / 2 - 0.02f), new Vector3(0.03f, 0.05f, 0.05f), Rubber);
    }

    private static void Trolley(MeshScratch s)
    {
        const float x = HumanMeshBuilder.CartHandX, top = 1.215f, rear = 0.13f, front = 0.98f;
        foreach (int side in new[] { -1, 1 })
        {
            // upright where it is held, then forward over the feet to the deck
            s.Tube(new Vector3(side * x, 0.86f, 0), new Vector3(side * x, top, 0), HandGrip.Cart.HandleRadius, Steel, 12);
            s.Tube(new Vector3(side * x, 0.87f, 0), new Vector3(side * x, DeckY - 0.03f, rear), HandGrip.Cart.HandleRadius, Steel, 8);
            s.Tube(new Vector3(side * x, DeckY - 0.03f, rear), new Vector3(side * x * 0.8f, DeckY - 0.03f, front), 0.014f, Steel, 6);
            s.Tube(new Vector3(side * x - 0.015f, 0.05f, rear + 0.05f), new Vector3(side * x + 0.015f, 0.05f, rear + 0.05f), 0.05f, Rubber, 8);
            s.Tube(new Vector3(side * x * 0.7f - 0.012f, 0.05f, front - 0.1f), new Vector3(side * x * 0.7f + 0.012f, 0.05f, front - 0.1f), 0.05f, Rubber, 8);
            // the wheels' struts end on top of them: beside them the two faces were 2 mm apart
            s.Box(new Vector3(side * x * 0.7f, 0.1325f, front - 0.1f), new Vector3(0.02f, 0.075f, 0.03f), Steel);
            s.Box(new Vector3(side * x, 0.1275f, rear + 0.05f), new Vector3(0.02f, 0.065f, 0.03f), Steel);
        }
        s.Tube(new Vector3(-x - 0.03f, top, 0), new Vector3(x + 0.03f, top, 0), 0.02f, Orange, 8);
        s.Box(new Vector3(0, 0.62f, 0.05f), new Vector3(2 * x, 0.02f, 0.02f), Steel);
        s.Box(new Vector3(0, DeckY - 0.015f, DeckZ), new Vector3(0.44f, 0.02f, 0.8f), Grey);
        s.Box(new Vector3(0, DeckY + 0.05f, front - 0.01f), new Vector3(0.42f, 0.12f, 0.02f), Steel);
    }

    /// <summary>Luggage in the model viewer: each kind, then walkers with a case and a trolley.</summary>
    [Showcase("Airport")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseLuggage()
    {
        foreach (var kind in Enum.GetValues<LuggageKind>()) yield return ($"Luggage: {kind}", () => ModelViewer.Shaded(Mesh(kind)));
        foreach (bool cart in new[] { false, true })
            foreach (float speed in new[] { 0f, 1.35f })
                yield return ($"{(cart ? "Pushing a trolley" : "Rolling a case")}{(speed > 0 ? ", walking" : "")}", () =>
                {
                    var root = new Node3D();
                    var f = new SkinnedFigure();
                    f.Show(StreetPeople.Unbagged(StreetPeople.Adult(3)).Look with { Grip = cart ? GripId.Cart : GripId.Case });
                    var at = HumanMeshBuilder.PoseLuggage(f, speed, 0.2f, cart);
                    root.AddChild(ModelViewer.Shaded(f.Baked(), figure: true));
                    f.Free();
                    var thing = ModelViewer.Shaded(Mesh(cart ? LuggageKind.Cart : LuggageKind.Case));
                    thing.Transform = at;
                    root.AddChild(thing);
                    return root;
                });
    }
}
