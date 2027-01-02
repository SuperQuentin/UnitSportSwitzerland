using System;
using Godot;
using UnitSport.Adventure.Rewards;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using Key = UnitSport.Cinema.Key;
using Pt = UnitSport.Cinema.Pt;

namespace UnitSport.Trailer;

/// <summary>A camera of the Workshop (#3123), in the set's own metres, framed for 9:16; <paramref name="Fov"/> is vertical, degrees.</summary>
public sealed record CameraSetup(Vector3 Eye, Vector3 Look, float Fov)
{
    /// <summary>The keys of a shot <paramref name="length"/> s long, moving <paramref name="push"/> m toward what it looks at.</summary>
    public Key[] Keys(double length, float push = 0f)
    {
        var end = Eye + (Look - Eye).Normalized() * push;
        float lens = 12f / Mathf.Tan(Mathf.DegToRad(Fov) * 0.5f);   // ShotCamera.Fov, inverted
        return [new(0, At(Eye), At(Look), lens), new(length, At(end), At(Look), lens)];
    }

    private static Pt At(Vector3 p) => Pt.Set(p.X, p.Y, p.Z);
}

/// <summary>
/// The Workshop (#3123, docs/trailer/workshop.md), the explainer films' studio: a room 6 x 5 m, open at the front for the
/// camera, with a board on the back wall, a round demo table, a shelf of game objects and two film lamps.
/// Set space: metres, the floor's centre at the origin, −Z toward the back wall, +X to the right looking there.
/// </summary>
public static class WorkshopSet
{
    public const float HalfWidth = 3f, HalfDepth = 2.5f, Height = 3.4f;
    /// <summary>The walls and the ceiling stand higher than the room reads, out of a tall frame.</summary>
    private const float WallTop = 4.8f;

    /// <summary>The host's mark, on the floor.</summary>
    public static readonly Vector3 Mark = new(0f, 0f, -0.2f);
    /// <summary>The demo table's top, at its centre.</summary>
    public static readonly Vector3 Table = new(0f, 0.8f, 0.55f);
    /// <summary>Where the host stands when the table is in use: behind it.</summary>
    public static readonly Vector3 TableHost = new(0.35f, 0f, -0.55f);
    /// <summary>The board's centre, on the back wall.</summary>
    public static readonly Vector3 Board = new(0f, 2.35f, -2.44f);
    /// <summary>Where the host stands to show the board, to its right and clear of the drawing.</summary>
    public static readonly Vector3 BoardHost = new(0.9f, 0f, -1.5f);

    public static readonly CameraSetup Close = new(Mark + new Vector3(-0.14f, 1.83f, 2.8f), Mark + new Vector3(-0.14f, 1.63f, 0f), 39.9f);
    public static readonly CameraSetup TableTop = new(new Vector3(0f, 1.9f, 4.9f), new Vector3(0f, 0.8f, 0f), 44f);
    /// <summary>Close on a model on the table (0.95 m fills two thirds of the frame), the host's head and the board's middle above it.</summary>
    public static readonly CameraSetup TableClose = new(new Vector3(0f, 1.55f, 4.2f), new Vector3(0f, 1.0f, 0f), 40f);
    public static readonly CameraSetup BoardView = new(new Vector3(0.09f, 1.75f, 4.9f), new Vector3(0.09f, 1.6f, -2.4f), 42f);
    public static readonly CameraSetup Wide = new(new Vector3(0f, 2.3f, 6.8f), new Vector3(0f, 0.95f, -0.6f), 47f);

    /// <summary>The head of the lamp right of the mark: at night the warm key on the host in the wide shot.</summary>
    private static readonly Vector3 KeyLamp = new(1.45f, 2.3f, 0.1f);

    /// <summary>The board drawing's pixels (2.6 x 1.7 m).</summary>
    public static readonly Vector2I BoardPixels = new(1300, 850);

    private const float TableRadius = 0.75f;
    private static readonly Color Petrol = new("12464d"), PetrolSide = new("1a5259"), Larch = new("d9ad76"), LarchDark = new("b88a55");
    private static readonly Color Amber = new(0.98f, 0.72f, 0.10f), Rug = new("34505c"), Frame = new("23282c"), Metal = new("2a2e32");
    /// <summary>Off-white, under the lamps' blow-out.</summary>
    private static readonly Color TableWhite = new("bdb9ae");
    private static readonly string[] Planks = ["b8996e", "c2a578", "bd9f73"];

    /// <summary>Cut away (no ceiling, no side walls), so the viewer looks in.</summary>
    [Showcase("Trailer", "Workshop studio")]
    private static Node3D Showcase() => Build(cutaway: true, table: true);

    /// <summary>
    /// The room, its lamps, lights and collision. <paramref name="night"/>: blue light, the lamps low (at <paramref name="nightLight"/> of the studio's).
    /// <paramref name="table"/> stands the demo table, <paramref name="onTable"/> what is on it (origin at its foot).
    /// <paramref name="board"/> is drawn on the board at <see cref="BoardPixels"/>, again only when it redraws; null: the studio's title.
    /// </summary>
    public static Node3D Build(bool night = false, bool table = false, Func<Node3D>? onTable = null, Control? board = null, bool cutaway = false,
        float nightLight = 1f)
    {
        var root = new Node3D { Name = "WorkshopSet" };
        var s = new MeshScratch();
        Shell(s, cutaway);
        Shelf(s);
        Lamp(s, new Vector3(-1.82f, 0f, -1.2f), 2.15f);
        Lamp(s, KeyLamp with { Y = 0f }, KeyLamp.Y);
        if (table) DemoTable(s);
        // MeshScratch bakes a half turn; the set is authored in its node's own frame, so turned back
        root.AddChild(new MeshInstance3D { Name = "Room", Mesh = s.Build(), MaterialOverride = HumanMeshBuilder.Material(), Transform = Unturn });

        root.AddChild(Softbox(new Vector3(-1.82f, 2.15f, -1.2f), night ? new Color("26304c") : new Color("e6dbc2")));
        root.AddChild(Softbox(KeyLamp, night ? new Color("ffc27a") : new Color("d2d9e6")));   // the night's warm key
        Props(root);
        if (table && onTable != null)
        {
            var thing = onTable();
            thing.Position += Table;
            root.AddChild(thing);
        }
        AddBoard(root, board ?? Title(), Board);
        Lights(root, night, nightLight);
        root.AddChild(Collision(table));
        return root;
    }

    /// <summary>Undoes the half turn <see cref="MeshScratch.Build()"/> bakes in.</summary>
    private static readonly Transform3D Unturn = new(new Basis(Vector3.Up, Mathf.Pi), Vector3.Zero);

    private static void Shell(MeshScratch s, bool cutaway)
    {
        float w = HalfWidth, d = HalfDepth;
        // the floor in planks, on past the open front for the camera; 1.2 cm under the rug, whose top the host stands on
        for (int i = 0; i < 30; i++)
            s.Box(new Vector3(-w + 0.1f + i * 0.2f, -0.062f, 2f), new Vector3(0.196f, 0.1f, 9f), new Color(Planks[i % 3]));
        s.Box(new Vector3(0, -0.122f, 2f), new Vector3(2 * w, 0.02f, 9f), LarchDark);
        s.Tube(Mark + new Vector3(0, -0.012f, 0), Mark, 1.25f, Rug, 48);
        s.Ring(Mark + new Vector3(0, 0.008f, 0), Vector3.Up, 1.10f, 1.17f, 0.006f, Amber, 48);
        float top = cutaway ? Height : WallTop;
        s.Box(new Vector3(0, top * 0.5f, -d - 0.05f), new Vector3(2 * w + 0.2f, top, 0.1f), Petrol);
        s.Box(new Vector3(0, 0.05f, -d + 0.03f), new Vector3(2 * w, 0.1f, 0.04f), LarchDark);
        if (!cutaway)
        {
            s.Box(new Vector3(-w - 0.05f, top * 0.5f, 0), new Vector3(0.1f, top, 2 * d), PetrolSide);
            s.Box(new Vector3(w + 0.05f, top * 0.5f, 0), new Vector3(0.1f, top, 2 * d), PetrolSide);
            s.Box(new Vector3(0, top + 0.05f, 0), new Vector3(2 * w + 0.2f, 0.1f, 2 * d), PetrolSide);
        }
        // larch slats on the left wall
        for (float z = -d + 0.1f; z < d - 0.05f; z += 0.17f)
            s.Box(new Vector3(-w + 0.04f, Height * 0.5f, z), new Vector3(0.05f, Height, 0.1f), Larch);
        // the board's frame and its ledge
        s.Box(new Vector3(Board.X, Board.Y, -d + 0.02f), new Vector3(2.74f, 1.84f, 0.04f), Frame);
        s.Box(new Vector3(Board.X, Board.Y - 0.94f, -d + 0.07f), new Vector3(2.74f, 0.045f, 0.12f), Larch);
    }

    private const float ShelfX = 1.83f, ShelfZ = -2.3f;
    private static readonly float[] ShelfTops = { 0.45f, 0.95f, 1.45f };

    private static void Shelf(MeshScratch s)
    {
        foreach (float y in ShelfTops) s.Box(new Vector3(ShelfX, y - 0.02f, ShelfZ), new Vector3(0.8f, 0.04f, 0.36f), Larch);
        foreach (float x in new[] { -0.42f, 0.42f }) s.Box(new Vector3(ShelfX + x, 0.73f, ShelfZ), new Vector3(0.04f, 1.46f, 0.36f), LarchDark);
    }

    /// <summary>The shelf's game objects, the plants and the hard hats' rack.</summary>
    private static void Props(Node3D root)
    {
        root.AddChild(Item(ItemId.Radio, new Vector3(ShelfX, ShelfTops[2], ShelfZ), 1f, Mathf.Pi - 0.25f));
        var bell = RewardMeshes.Bell();
        root.AddChild(Standing(bell, new Vector3(ShelfX - 0.2f, ShelfTops[1], ShelfZ), 0.24f / bell.GetAabb().Size.Y, 0f));
        root.AddChild(Furniture(FurnitureType.Bookcase, new Vector3(ShelfX + 0.17f, ShelfTops[0], ShelfZ), 0.36f, 0.26f, 0.44f));
        root.AddChild(Furniture(FurnitureType.HardHatRack, new Vector3(-1.95f, 0.45f, -HalfDepth + 0.16f), 0.75f, 0.3f, 1.8f));
        root.AddChild(Furniture(FurnitureType.PlantBig, new Vector3(-1.62f, 0f, -1.75f), 0.55f, 0.55f, 1.25f, look: 0x10));
        root.AddChild(Furniture(FurnitureType.PlantBig, new Vector3(ShelfX - 0.22f, ShelfTops[2], ShelfZ), 0.2f, 0.2f, 0.36f, look: 0x20));
    }

    /// <summary>A game item standing on <paramref name="foot"/>, its real mesh as held.</summary>
    public static MeshInstance3D Item(ItemId id, Vector3 foot, float scale, float yaw) => Standing(ItemDefs.HandMesh(id)!, foot, scale, yaw);

    private static MeshInstance3D Standing(Mesh mesh, Vector3 foot, float scale, float yaw) => new()
    {
        Mesh = mesh,
        MaterialOverride = HumanMeshBuilder.Material(),
        Scale = Vector3.One * scale,
        Rotation = new Vector3(0, yaw, 0),
        Position = foot - new Vector3(0, mesh.GetAabb().Position.Y * scale, 0),
    };

    /// <summary>A piece of the interiors' furniture on its own, its back to −Z, lit as the set is (the rooms' shader reads its own lamps).</summary>
    internal static MeshInstance3D Furniture(FurnitureType type, Vector3 foot, float w, float d, float h, int look = 0)
    {
        var layout = new InteriorLayout { StoreyHeight = 3f };
        layout.Furniture.Add(new FurniturePlan { Type = type, W = w, D = d, H = h, Look = look });
        var data = InteriorMeshBuilder.Build(layout);
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetSmoothGroup(uint.MaxValue);
        for (int i = 0; i < data.Vertices.Length; i++)
        {
            st.SetColor(data.Colors[i]);
            st.AddVertex(data.Vertices[i]);
        }
        st.GenerateNormals();
        return new MeshInstance3D { Mesh = st.Commit(), MaterialOverride = HumanMeshBuilder.Material(), Position = foot };
    }

    private static void DemoTable(MeshScratch s)
    {
        Vector3 At(float y) => Table with { Y = y };
        s.Tube(At(Table.Y - 0.04f), Table, TableRadius - 0.015f, TableWhite, 48);
        s.Tube(At(Table.Y - 0.085f), At(Table.Y - 0.035f), TableRadius, Larch, 48);
        s.Tube(At(0.03f), At(Table.Y - 0.08f), 0.08f, Larch, 16);
        s.Tube(At(0f), At(0.05f), 0.42f, 0.38f, Metal, 32);
    }

    /// <summary>A film lamp's stand up to its head.</summary>
    private static void Lamp(MeshScratch s, Vector3 foot, float height)
    {
        for (int i = 0; i < 3; i++)
        {
            float a = i * Mathf.Tau / 3f + 0.5f;
            s.Tube(foot + new Vector3(Mathf.Cos(a) * 0.3f, 0.01f, Mathf.Sin(a) * 0.3f), foot + new Vector3(0, 0.45f, 0), 0.014f, Metal, 6);
        }
        s.Tube(foot + new Vector3(0, 0.2f, 0), foot + new Vector3(0, height - 0.05f, 0), 0.018f, Metal, 8);
    }

    /// <summary>A lamp's head at <paramref name="at"/>, aimed at the mark.</summary>
    private static Node3D Softbox(Vector3 at, Color face)
    {
        var head = new Node3D { Transform = new Transform3D(Basis.LookingAt(Mark + new Vector3(0, 1.2f, 0.8f) - at, Vector3.Up), at) };
        var s = new MeshScratch();
        s.Box(new Vector3(0, 0, 0.1f), new Vector3(0.16f, 0.16f, 0.12f), Frame);
        s.Box(new Vector3(0, 0, 0.01f), new Vector3(0.34f, 0.46f, 0.1f), Frame);
        head.AddChild(new MeshInstance3D { Mesh = s.Build(), MaterialOverride = HumanMeshBuilder.Material(), Transform = Unturn });
        head.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.42f, 0.56f, 0.02f) },
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = face },
            Position = new Vector3(0, 0, -0.05f),
        });
        return head;
    }

    private static void Lights(Node3D root, bool night, float level)
    {
        void Omni(Vector3 at, Color colour, float energy, float range) => root.AddChild(new OmniLight3D
        {
            Position = at, LightColor = colour, LightEnergy = energy, OmniRange = range, LightSpecular = 0f,
        });
        if (night)
        {
            var blue = new Color(0.35f, 0.47f, 0.95f);
            Omni(new Vector3(0, 3.2f, 0.6f), blue, 0.7f * level, 6.5f);
            Omni(new Vector3(-2.0f, 2.1f, -0.7f), new Color(1f, 0.75f, 0.5f), 0.35f * level, 4f);
            Omni(KeyLamp + new Vector3(-0.05f, -0.15f, 0.55f), new Color(1f, 0.7f, 0.4f), 1.4f * level, 2.6f);
            Omni(new Vector3(0, 1.9f, 2.0f), new Color(0.75f, 0.8f, 1f), 0.25f * level, 4.5f);
        }
        else
        {
            Omni(new Vector3(-1.8f, 2.3f, 0.6f), new Color(1f, 0.92f, 0.8f), 0.85f, 5.5f);
            Omni(new Vector3(1.9f, 2.5f, 0.4f), new Color(0.86f, 0.91f, 1f), 0.55f, 5.5f);
            Omni(new Vector3(0, 3.4f, -1.3f), new Color(1f, 0.88f, 0.7f), 0.9f, 5f);
            Omni(new Vector3(0, 1.7f, 2.6f), new Color(1f, 0.95f, 0.9f), 0.35f, 4.5f);
        }
    }

    /// <summary>The board's picture on a 2.6 x 1.7 m face at <paramref name="at"/>, drawn again only when <paramref name="drawing"/> redraws.</summary>
    internal static void AddBoard(Node3D root, Control drawing, Vector3 at)
    {
        var view = new SubViewport
        {
            Name = "BoardView",
            Size = BoardPixels,
            Disable3D = true,
            Msaa2D = Viewport.Msaa.Msaa4X,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once,
        };
        drawing.Size = BoardPixels;
        drawing.Draw += () => view.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        view.AddChild(drawing);
        root.AddChild(view);
        root.AddChild(new MeshInstance3D
        {
            Name = "Board",
            Mesh = new QuadMesh { Size = new Vector2(2.6f, 1.7f) },
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoTexture = view.GetTexture() },
            Position = at,
        });
    }

    /// <summary>The studio's own drawing: its name, a sun and an arrow to a moon.</summary>
    private static Control Title()
    {
        var c = new Control();
        var font = new SystemFont { FontNames = ["Montserrat Black", "Arial Black", "Segoe UI Black", "Arial"], FontWeight = 900 };
        var ink = new Color("f4f1ea");
        var paper = new Color("14262e");
        c.Draw += () =>
        {
            c.DrawRect(new Rect2(Vector2.Zero, c.Size), paper);
            void Line(string text, float baseline, int size, Color colour) =>
                c.DrawString(font, new Vector2(0, baseline), text, HorizontalAlignment.Center, c.Size.X, size, colour);
            Line("THE", 200, 100, ink);
            Line("WORKSHOP", 345, 120, Amber);
            var sun = new Vector2(380, 475);
            c.DrawCircle(sun, 48, Amber);
            for (int i = 0; i < 8; i++)
            {
                var dir = Vector2.Right.Rotated(i * Mathf.Tau / 8);
                c.DrawLine(sun + dir * 62, sun + dir * 86, Amber, 11, true);
            }
            c.DrawLine(new Vector2(500, 475), new Vector2(650, 475), ink, 13, true);
            c.DrawColoredPolygon([new Vector2(685, 475), new Vector2(640, 446), new Vector2(640, 504)], ink);
            c.DrawCircle(new Vector2(800, 475), 62, ink);
            c.DrawCircle(new Vector2(828, 458), 51, paper);
        };
        return c;
    }

    /// <summary>What the host stands on and cannot walk through: the floor, the walls and the table.</summary>
    private static StaticBody3D Collision(bool table)
    {
        var body = new StaticBody3D { Name = "SetCollision" };
        void Add(Vector3 centre, Vector3 size) =>
            body.AddChild(new CollisionShape3D { Position = centre, Shape = new BoxShape3D { Size = size } });
        float w = HalfWidth, d = HalfDepth;
        Add(new Vector3(0, -0.25f, 2f), new Vector3(2 * w, 0.5f, 9f));
        Add(new Vector3(0, Height * 0.5f, -d - 0.1f), new Vector3(2 * w, Height, 0.2f));
        Add(new Vector3(-w - 0.1f, Height * 0.5f, 0), new Vector3(0.2f, Height, 2 * d));
        Add(new Vector3(w + 0.1f, Height * 0.5f, 0), new Vector3(0.2f, Height, 2 * d));
        if (table) Add(Table with { Y = Table.Y * 0.5f }, new Vector3(2 * TableRadius * 0.8f, Table.Y, 2 * TableRadius * 0.8f));
        return body;
    }
}
