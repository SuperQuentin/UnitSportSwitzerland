using Godot;
using UnitSport.Core;
using Part = UnitSport.Terrain.StopFurniture.Part;

namespace UnitSport.Terrain;

/// <summary>
/// The dressing round the door of a housing-estate stairwell (#3145): fixed glass beside and over the door, a bell panel and
/// the letterboxes, hung on the wall. The door itself (glazed, <see cref="Interiors.DoorSpot.Entrance"/>), its step, its canopy and the wall panel behind all this are the building mesh's; this is drawn as shared
/// instances near the player only, has no collision and leaves the door's opening free. Origin at the middle of the door's sill
/// on the wall, x along the wall, y up, <b>+Z out of the wall</b>. Built once per <see cref="Shape"/>, never per frame.
///
/// <para>
/// Letterbox size from Swiss Post's leaflet (a compartment of at least 25 x 35.5 cm, a 10 cm letter part over a 15 cm deposit
/// part); the rest is estimated. Notes: <c>docs/notes/terrain/estate-entrances.md</c>.
/// </para>
/// </summary>
public static class EstateEntrance
{
    /// <summary>
    /// One entrance's form: the door it stands round, how many flats have a letterbox (0: no room outside, they stay in the
    /// lobby), whether there is wall for the side glass, and which side it is on (letterboxes always on the other).
    /// </summary>
    public readonly record struct Shape(float DoorWidth, float DoorHeight, int Boxes, bool SideGlass, bool Mirrored);

    /// <summary>The door frame's width (the building mesh draws it), the side glass's and the glass over the door's height, m.</summary>
    public const float Jamb = 0.12f, GlassWidth = 0.9f, TransomHeight = 0.17f;

    /// <summary>One letterbox's face and depth, the most of them outside, and the height of the top row's upper edge, m.</summary>
    public const float BoxWidth = 0.36f, BoxHeight = 0.30f, BoxDepth = 0.28f, BoxTop = 1.78f;
    public const int BoxColumns = 3, MaxBoxes = 12;

    /// <summary>The bell panel's face and the height of its middle, m.</summary>
    public const float BellWidth = 0.16f, BellHeight = 0.38f, BellMid = 1.4f;

    private const float Gap = 0.12f;

    /// <summary>The wall panel behind the bells and the letterboxes: how far past them it runs, and its thickness, m.</summary>
    public const float PanelEdge = 0.12f, PanelOut = 0.02f;

    /// <summary>The side glass's foot, a hair over the plinth's top, m.</summary>
    private const float Foot = BuildingMeshBuilder.PlinthOverFloor + 0.005f;

    /// <summary>The metal frame and the dark glass (sRGB), the door leaf's too (<see cref="FrameLinear"/>): one unit from the street.</summary>
    private static readonly Color Frame = new(0.20f, 0.21f, 0.23f), Pane = new(0.16f, 0.22f, 0.27f),
        Metal = new(0.66f, 0.68f, 0.70f), Shade = new(0.30f, 0.31f, 0.33f), Slot = new(0.10f, 0.10f, 0.11f),
        Steel = new(0.56f, 0.57f, 0.58f), Button = new(0.13f, 0.13f, 0.14f);

    /// <summary>The glazed door's frame, glass and handle and the wall panel, linear: the building mesh and the live leaf draw these.</summary>
    public static readonly Color FrameLinear = Frame.SrgbToLinear(), PaneLinear = Pane.SrgbToLinear(),
        HandleLinear = new Color(0.66f, 0.68f, 0.70f).SrgbToLinear(), PanelLinear = new Color(0.56f, 0.53f, 0.49f).SrgbToLinear();

    /// <summary>The glass for the building's material, which warms and greens it: measured in Cartoon to match the side glass beside it.</summary>
    public static readonly Color PaneOnBuilding = new(PaneLinear.R * 0.64f, PaneLinear.G * 0.83f, PaneLinear.B * 1.08f);

    /// <summary>The wall an entrance takes from the middle of its door to the end of the panel behind its letterboxes, m (0 boxes: to the jamb).</summary>
    public static float BoxesReach(float doorWidth, int boxes) =>
        doorWidth / 2 + Jamb + (boxes > 0 ? Gap + BoxColumns * BoxWidth + PanelEdge : 0f);

    /// <summary>The wall it takes on the other side, to the end of the panel behind its bells, m.</summary>
    public static float GlassReach(float doorWidth, bool sideGlass) =>
        doorWidth / 2 + Jamb + (sideGlass ? GlassWidth : 0f) + Gap + BellWidth + PanelEdge;

    /// <summary>The bar to pull the glazed leaf by: its lower and upper end over the sill, m.</summary>
    public const float HandleLow = 0.85f, HandleHigh = 1.45f;

    /// <summary>A glazed leaf's metal frame, along from its middle and up from its sill, m: two stiles, a top rail, a taller
    /// bottom one; from <paramref name="foot"/> up (on the facade, clear of the step).</summary>
    public static (float A0, float A1, float U0, float U1)[] LeafFrame(float width, float height, float foot)
    {
        const float stile = 0.08f, bottom = 0.30f;
        float hw = width / 2;
        return [(-hw, -hw + stile, foot, height), (hw - stile, hw, foot, height),
            (-hw + stile, hw - stile, height - stile, height), (-hw + stile, hw - stile, foot, bottom)];
    }

    /// <summary>Where the house number's plate has its middle, along +X and up from the door's sill, m: over the bells.</summary>
    public static Vector2 NumberAt(Shape s) =>
        new((s.Mirrored ? -1f : 1f) * (GlassReach(s.DoorWidth, s.SideGlass) - PanelEdge - BellWidth / 2), BellMid + BellHeight / 2 + 0.17f);

    /// <summary>The wall the panel covers at least, along +X from the door's middle, m (<see cref="BuildingMeshBuilder"/> takes in every window it touches).</summary>
    public static (float From, float To) Reach(Shape s)
    {
        float boxes = BoxesReach(s.DoorWidth, s.Boxes), glass = GlassReach(s.DoorWidth, s.SideGlass);
        return s.Mirrored ? (-glass, boxes) : (-boxes, glass);
    }

    /// <summary>The boxes of a shape, each a <see cref="Part"/>.</summary>
    public static List<Part> Parts(Shape s)
    {
        var p = new List<Part>();
        float side = s.Mirrored ? -1f : 1f, jamb = s.DoorWidth / 2 + Jamb;
        void Box(float x0, float x1, float y0, float y1, float z0, float z1, Color c) =>
            p.Add(new(new Vector3(side * (x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2), new Vector3(x1 - x0, y1 - y0, z1 - z0), c));

        // the glass over the door, a pane in its frame, as wide as the door and the side glass
        float right = jamb + (s.SideGlass ? GlassWidth : 0f), over = s.DoorHeight + Jamb;
        Box(-jamb, right, over + 0.005f, over + TransomHeight, 0f, 0.03f, Pane);
        Box(-jamb, right, over + TransomHeight, over + TransomHeight + 0.05f, 0f, 0.07f, Frame);
        // the fixed glass beside it, standing on the plinth (which is further out than the glass): a sill, a pane, a bar, the outer post
        if (s.SideGlass)
        {
            Box(jamb + 0.005f, right - 0.06f, Foot, Foot + 0.06f, 0f, 0.06f, Frame);
            Box(jamb + 0.005f, right - 0.06f, Foot + 0.06f, over - 0.06f, 0f, 0.03f, Pane);
            Box(jamb + 0.005f, right - 0.06f, 1.22f, 1.27f, 0.031f, 0.06f, Frame);
            Box(jamb + 0.005f, right, over - 0.06f, over + 0.005f, 0f, 0.06f, Frame);
            Box(right - 0.06f, right, Foot, over - 0.06f, 0f, 0.07f, Frame);
        }
        // the bell panel: a brushed steel plate, a speaker grille, two rows of dark buttons; the house number's plate is the
        // street signs' own, over it (NumberAt)
        float b0 = right + Gap, b1 = b0 + BellWidth, y0 = BellMid - BellHeight / 2;
        Box(b0, b1, y0, y0 + BellHeight, 0f, 0.03f, Steel);
        Box(b0 + 0.04f, b1 - 0.04f, y0 + BellHeight - 0.09f, y0 + BellHeight - 0.04f, 0.03f, 0.03f + StopFurniture.Layer, Slot);
        for (int row = 0; row < 4; row++)
            foreach (float x in (ReadOnlySpan<float>)[b0 + 0.05f, b1 - 0.05f])
                Box(x - 0.018f, x + 0.018f, y0 + 0.035f + row * 0.058f, y0 + 0.067f + row * 0.058f, 0.03f, 0.042f, Button);

        // the letterboxes on the other side of the door: a dark carcass, a face each, the slots a dark line along each row
        int rows = (Math.Min(s.Boxes, MaxBoxes) + BoxColumns - 1) / BoxColumns;
        if (rows > 0)
        {
            float x1 = -(jamb + Gap), x0 = x1 - BoxColumns * BoxWidth, bottom = BoxTop - rows * BoxHeight;
            Box(x0 - 0.02f, x1 + 0.02f, bottom - 0.02f, BoxTop + 0.02f, 0f, BoxDepth, Shade);
            for (int r = 0; r < rows; r++)
            {
                float top = BoxTop - r * BoxHeight;
                for (int c = 0; c < BoxColumns; c++)
                    Box(x0 + c * BoxWidth + 0.012f, x0 + (c + 1) * BoxWidth - 0.012f, top - BoxHeight + 0.012f, top - 0.012f,
                        BoxDepth + 0.001f, BoxDepth + 0.018f, Metal);
                Box(x0 + 0.04f, x1 - 0.04f, top - 0.085f, top - 0.055f, BoxDepth + 0.018f, BoxDepth + 0.018f + StopFurniture.Layer, Slot);
            }
        }
        return p;
    }

    private static readonly Dictionary<Shape, ArrayMesh> Built = new();

    /// <summary>A shape's mesh, shared by every entrance that has it.</summary>
    public static ArrayMesh Mesh(Shape s)
    {
        lock (Built) return Built.TryGetValue(s, out var m) ? m : Built[s] = StopFurniture.Build(Parts(s));
    }

    /// <summary>A shape as a node, for the model viewer.</summary>
    public static MeshInstance3D Node(Shape s)
    {
        var node = new MeshInstance3D { Name = "EstateEntrance", Mesh = Mesh(s) };
        StopFurniture.Paint(node);
        return node;
    }

    [Showcase("Terrain", "Estate entrance")]
    private static IEnumerable<(string, Func<Node3D>)> Showcase()
    {
        yield return ("Whole, 12 letterboxes", () => EstateShowcase.Entrance(new Shape(1.0f, 2.1f, 12, true, false)));
        yield return ("Mirrored, 6 letterboxes", () => EstateShowcase.Entrance(new Shape(1.0f, 2.1f, 6, true, true)));
        yield return ("Narrow wall: side glass, no letterboxes", () => EstateShowcase.Entrance(new Shape(1.0f, 2.1f, 0, true, false)));
        yield return ("Bells only", () => EstateShowcase.Entrance(new Shape(1.0f, 2.1f, 0, false, false)));
        // the leaf that swings, half open, as its lobby has it
        yield return ("Live leaf", () =>
        {
            var leaf = Interiors.DoorLeaf.Create("showcase", Transform3D.Identity, 1.0f, 2.1f, Format.BuildingKind.Apartment,
                Styles.StyleKit.Solid(new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.85f }), glazed: true);
            leaf.SetSwing(0.35f);
            return leaf;
        });
    }
}
