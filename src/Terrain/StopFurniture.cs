using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// The stop furniture family (#2071): one set of low-poly boxes for every mode's stop, so a bus, PostAuto, tram or rail
/// stop is the same street furniture wherever it stands (a road tile's tram stop, the adventure travel signs, the battle
/// royale's recall stops, #2064's bus stops). Each piece is a list of <see cref="Part"/>s built once, origin at its foot,
/// <b>facing +Z</b> (the road side: what an arriving vehicle and a passenger walking up see); emitted either as a cached
/// <see cref="ArrayMesh"/> (<see cref="Mesh"/>, for nodes and <see cref="MultiMesh"/>es) or straight into a road tile's
/// mesh lists (<see cref="AppendTo"/>). Nothing here runs per frame (<c>general/no-mesh-rebuild-per-frame</c>).
///
/// <para>
/// Proportions from Swiss stops: the signs sit on top of a 2.2 m pole (the plate's lower edge above a head, as the
/// <c>SSV</c> asks of signs over a footway), the timetable case at eye height on the pole, a one-bay shelter 3 m by
/// 1.5 m and 2.5 m tall, bench seats at 45 cm. Signs carry their pictogram on both faces (a stop is read from both
/// directions). Notes: <c>docs/notes/terrain/stop-furniture.md</c>.
/// </para>
/// </summary>
public static class StopFurniture
{
    /// <summary>One box of a piece, in its own frame (x right, y up, z towards the road); <see cref="Glass"/> parts are panes.</summary>
    public readonly record struct Part(Vector3 Centre, Vector3 Size, Color Colour, bool Glass = false, float Pitch = 0f, float Yaw = 0f)
    {
        /// <summary>
        /// The box's turn about its centre: <see cref="Pitch"/> radians about x (a roof pitched to the back), then <see cref="Yaw"/>
        /// about y (#2242: a wire's heading).
        /// </summary>
        public Basis Turn => Yaw != 0f ? new Basis(Vector3.Up, Yaw) * new Basis(Vector3.Right, Pitch)
            : Pitch == 0f ? Basis.Identity : new Basis(Vector3.Right, Pitch);
    }

    // ---- colours (sRGB) -------------------------------------------------------------------------

    private static readonly Color Pole = new(0.30f, 0.31f, 0.33f),        // anthracite steel
        Steel = new(0.42f, 0.44f, 0.46f), Frame = new(0.24f, 0.25f, 0.27f),
        White = new(0.95f, 0.95f, 0.93f), Black = new(0.07f, 0.07f, 0.08f), Paper = new(0.90f, 0.90f, 0.86f),
        Yellow = new(0.99f, 0.80f, 0.02f), StopGreen = new(0.05f, 0.42f, 0.24f), TramBlue = new(0.12f, 0.25f, 0.55f),
        SbbBlue = new(0.07f, 0.22f, 0.55f), Glass = new(0.70f, 0.82f, 0.88f, 0.28f),
        Slat = new(0.58f, 0.38f, 0.20f), Timber = new(0.50f, 0.33f, 0.18f), TimberDark = new(0.36f, 0.23f, 0.13f),
        Shingle = new(0.30f, 0.22f, 0.17f), BinGreen = new(0.16f, 0.33f, 0.22f), Concrete = new(0.62f, 0.61f, 0.58f);

    // ---- the pole's dimensions (m) --------------------------------------------------------------

    /// <summary>The pole's side, and the plate's lower edge (the pole's top).</summary>
    public const float PoleSide = 0.07f, PlateLower = 2.2f;
    /// <summary>The mode plate (square) and the name strip above it.</summary>
    public const float PlateSide = 0.42f, StripWidth = 0.66f, StripHeight = 0.15f, PlateDepth = 0.03f;
    /// <summary>The top of a stop pole's signs: its overall height.</summary>
    public const float PoleHeight = PlateLower + PlateSide + 0.03f + StripHeight;

    /// <summary>A piece's overall size, its foot in the middle of its bottom face (collision, placement).</summary>
    public static Aabb Bounds(StopPiece piece) => Bound[(int)piece];

    /// <summary>The parts of a piece (shared, never changed).</summary>
    public static IReadOnlyList<Part> Parts(StopPiece piece) => All[(int)piece];

    public static bool IsPole(StopPiece piece) => piece <= StopPiece.RailPole;

    private static readonly Part[][] All = Enum.GetValues<StopPiece>().Select(Build).ToArray();
    private static readonly Aabb[] Bound = All.Select(BoundsOf).ToArray();

    private static Part[] Build(StopPiece piece)
    {
        var p = new List<Part>();
        switch (piece)
        {
            case StopPiece.BusPole: StopPole(p, BusPlate, White, Black); break;
            case StopPiece.PostAutoPole: StopPole(p, PostAutoPlate, White, Black); break;
            case StopPiece.TramPole: StopPole(p, TramPlate, White, Black); break;
            case StopPiece.RailPole: StopPole(p, RailPlate, SbbBlue, White); break;
            case StopPiece.TimetableCase:
                p.Add(new(new Vector3(-0.17f, 0.6f, 0), new Vector3(0.05f, 1.2f, 0.05f), Pole));
                p.Add(new(new Vector3(0.17f, 0.6f, 0), new Vector3(0.05f, 1.2f, 0.05f), Pole));
                Case(p, new Vector3(0, 1.45f, 0.03f), facing: 1);
                break;
            case StopPiece.ShelterGlass: GlassShelter(p, bays: 1); break;
            case StopPiece.ShelterGlassLong: GlassShelter(p, bays: 2); break;
            case StopPiece.ShelterWood: WoodShelter(p); break;
            case StopPiece.Bench: Bench(p, Vector3.Zero, 1.8f, back: true); break;
            case StopPiece.Bin: Bin(p); break;
        }
        return p.ToArray();
    }

    // ---- the poles ------------------------------------------------------------------------------

    /// <summary>
    /// A stop pole: the pole up to <see cref="PlateLower"/>, the mode plate on its top, the name strip over it (its letters
    /// as bars, both faces), the timetable case on the road face at eye height.
    /// </summary>
    private static void StopPole(List<Part> p, Action<List<Part>, Vector3, float> plate, Color strip, Color ink)
    {
        p.Add(new(new Vector3(0, PlateLower * 0.5f, 0), new Vector3(PoleSide, PlateLower, PoleSide), Pole));
        var centre = new Vector3(0, PlateLower + PlateSide * 0.5f, 0);
        p.Add(new(centre, new Vector3(PlateSide, PlateSide, PlateDepth), Frame));   // the plate's body, its edge
        foreach (float side in (ReadOnlySpan<float>)[1f, -1f]) plate(p, centre, side);

        // a short neck, then the name strip
        float neck = PlateLower + PlateSide;
        p.Add(new(new Vector3(0, neck + 0.015f, 0), new Vector3(0.04f, 0.03f, 0.02f), Pole));
        var s = new Vector3(0, neck + 0.03f + StripHeight * 0.5f, 0);
        p.Add(new(s, new Vector3(StripWidth, StripHeight, PlateDepth), strip));
        foreach (float side in (ReadOnlySpan<float>)[1f, -1f])
        {
            // the stop's name: a word and a shorter one
            p.Add(Ink(s + new Vector3(-0.08f, 0.01f, 0), 0.40f, 0.045f, side, ink));
            p.Add(Ink(s + new Vector3(0.20f, 0.01f, 0), 0.10f, 0.045f, side, ink));
            p.Add(Ink(s + new Vector3(-0.15f, -0.045f, 0), 0.26f, 0.02f, side, ink));
        }
        Case(p, new Vector3(0, 1.45f, PoleSide * 0.5f + 0.03f), facing: 1);
    }

    /// <summary>A flat mark on a plate's face (<paramref name="side"/> +1 the road face, -1 the back), 4 mm proud of it.</summary>
    private static Part Ink(Vector3 at, float w, float h, float side, Color c) =>
        new(new Vector3(at.X * side, at.Y, side * (PlateDepth * 0.5f + 0.006f)), new Vector3(w, h, 0.004f), c);

    /// <summary>A mark one layer over <see cref="Ink"/> (a field on a field), 4 mm further out.</summary>
    private static Part Ink2(Vector3 at, float w, float h, float side, Color c) =>
        new(new Vector3(at.X * side, at.Y, side * (PlateDepth * 0.5f + 0.011f)), new Vector3(w, h, 0.004f), c);

    private static Part Ink3(Vector3 at, float w, float h, float side, Color c) =>
        new(new Vector3(at.X * side, at.Y, side * (PlateDepth * 0.5f + 0.016f)), new Vector3(w, h, 0.004f), c);

    /// <summary>The town bus stop: a yellow field in a green edge, a green "H".</summary>
    private static void BusPlate(List<Part> p, Vector3 c, float side)
    {
        p.Add(Ink(c, PlateSide - 0.01f, PlateSide - 0.01f, side, StopGreen));
        p.Add(Ink2(c, PlateSide - 0.06f, PlateSide - 0.06f, side, Yellow));
        p.Add(Ink3(c + new Vector3(-0.08f, 0, 0), 0.05f, 0.24f, side, StopGreen));
        p.Add(Ink3(c + new Vector3(0.08f, 0, 0), 0.05f, 0.24f, side, StopGreen));
        p.Add(Ink3(c, 0.11f, 0.045f, side, StopGreen));
    }

    /// <summary>The PostAuto stop: a yellow field, the black post horn (its bell, the tube's loop, the mouthpiece).</summary>
    private static void PostAutoPlate(List<Part> p, Vector3 c, float side)
    {
        p.Add(Ink(c, PlateSide - 0.01f, PlateSide - 0.01f, side, Yellow));
        p.Add(Ink2(c + new Vector3(-0.07f, 0, 0), 0.17f, 0.04f, side, Black));    // the tube
        p.Add(Ink2(c + new Vector3(0.045f, 0, 0), 0.05f, 0.13f, side, Black));    // the bell's throat
        p.Add(Ink2(c + new Vector3(0.115f, 0, 0), 0.08f, 0.21f, side, Black));    // the bell's mouth
        p.Add(Ink2(c + new Vector3(-0.07f, 0.06f, 0), 0.12f, 0.025f, side, Black)); // the loop over the tube
        p.Add(Ink2(c + new Vector3(-0.145f, 0.03f, 0), 0.025f, 0.085f, side, Black));
    }

    /// <summary>The tram stop (#1057's plate): a white field in a green edge, a blue tram with its pantograph.</summary>
    private static void TramPlate(List<Part> p, Vector3 c, float side)
    {
        p.Add(Ink(c, PlateSide - 0.01f, PlateSide - 0.01f, side, StopGreen));
        p.Add(Ink2(c, PlateSide - 0.06f, PlateSide - 0.06f, side, White));
        p.Add(Ink3(c + new Vector3(0, -0.02f, 0), 0.26f, 0.15f, side, TramBlue));    // the body
        p.Add(Ink3(c + new Vector3(0, 0.08f, 0), 0.02f, 0.05f, side, TramBlue));     // the pantograph
        p.Add(Ink3(c + new Vector3(0, 0.115f, 0), 0.14f, 0.02f, side, TramBlue));    // its bow
        p.Add(Ink3(c + new Vector3(-0.08f, -0.115f, 0), 0.05f, 0.035f, side, TramBlue));
        p.Add(Ink3(c + new Vector3(0.08f, -0.115f, 0), 0.05f, 0.035f, side, TramBlue));
        foreach (float x in (ReadOnlySpan<float>)[-0.08f, 0f, 0.08f])                 // the windows, white over the blue
            p.Add(new(new Vector3(x * side, c.Y + 0.01f, side * (PlateDepth * 0.5f + 0.021f)), new Vector3(0.05f, 0.05f, 0.004f), White));
    }

    /// <summary>A rail halt: a white field in a black edge, the black train's front (windscreen white).</summary>
    private static void RailPlate(List<Part> p, Vector3 c, float side)
    {
        p.Add(Ink(c, PlateSide - 0.01f, PlateSide - 0.01f, side, Black));
        p.Add(Ink2(c, PlateSide - 0.05f, PlateSide - 0.05f, side, White));
        p.Add(Ink3(c + new Vector3(0, 0.01f, 0), 0.2f, 0.24f, side, Black));
        p.Add(new(new Vector3(0, c.Y + 0.06f, side * (PlateDepth * 0.5f + 0.021f)), new Vector3(0.15f, 0.07f, 0.004f), White));
        p.Add(Ink3(c + new Vector3(-0.06f, -0.14f, 0), 0.03f, 0.04f, side, Black));
        p.Add(Ink3(c + new Vector3(0.06f, -0.14f, 0), 0.03f, 0.04f, side, Black));
    }

    /// <summary>The timetable case: a dark frame, the printed sheet behind its glass, facing +Z (or -Z with <paramref name="facing"/> -1).</summary>
    private static void Case(List<Part> p, Vector3 at, float facing)
    {
        p.Add(new(at, new Vector3(0.42f, 0.6f, 0.05f), Frame));
        p.Add(new(at + new Vector3(0, 0, facing * 0.027f), new Vector3(0.36f, 0.52f, 0.004f), Paper));
        // the sheet's columns of times, and its header
        p.Add(new(at + new Vector3(0, 0.2f, facing * 0.031f), new Vector3(0.30f, 0.05f, 0.004f), Black));
        foreach (float x in (ReadOnlySpan<float>)[-0.1f, 0f, 0.1f])
            p.Add(new(at + new Vector3(x, -0.05f, facing * 0.031f), new Vector3(0.05f, 0.34f, 0.004f), Steel));
    }

    // ---- shelters -------------------------------------------------------------------------------

    private const float ShelterBay = 3.0f, ShelterHeight = 2.5f, GlassDepth = 1.5f, Post = 0.08f;

    /// <summary>
    /// A town shelter: steel posts at the back and the front corners, a flat steel roof over a little more than the
    /// floor, glass back and side walls on a steel sill, a bench along the back wall, a timetable case inside the left
    /// wall (the long shelter's in its middle post's place, facing the road).
    /// </summary>
    private static void GlassShelter(List<Part> p, int bays)
    {
        float w = ShelterBay * bays, d = GlassDepth, h = ShelterHeight, back = -d * 0.5f, front = d * 0.5f;
        // posts: every bay's edge at the back, the two front corners
        for (int i = 0; i <= bays; i++)
        {
            float x = -w * 0.5f + i * ShelterBay;
            x = Mathf.Clamp(x, -w * 0.5f + Post * 0.5f, w * 0.5f - Post * 0.5f);
            p.Add(new(new Vector3(x, h * 0.5f, back + Post * 0.5f), new Vector3(Post, h, Post), Steel));
        }
        foreach (float x in (ReadOnlySpan<float>)[-w * 0.5f + Post * 0.5f, w * 0.5f - Post * 0.5f])
            p.Add(new(new Vector3(x, h * 0.5f, front - Post * 0.5f), new Vector3(Post, h, Post), Steel));

        // the roof: a steel slab with a dark fascia, overhanging 20 cm at the front and the sides
        p.Add(new(new Vector3(0, h + 0.06f, 0.1f), new Vector3(w + 0.3f, 0.12f, d + 0.3f), Frame));
        p.Add(new(new Vector3(0, h + 0.13f, 0.1f), new Vector3(w + 0.2f, 0.02f, d + 0.2f), Steel));

        // the walls: a sill and a head rail along each, the glass between them
        const float sill = 0.12f, pane0 = 0.15f;
        float pane1 = h - 0.08f;
        Wall(p, new Vector3(0, 0, back + 0.03f), Vector3.Right, w - Post * 2, sill, pane0, pane1);
        foreach (float x in (ReadOnlySpan<float>)[-w * 0.5f + 0.03f, w * 0.5f - 0.03f])
            Wall(p, new Vector3(x, 0, back + d * 0.4f), Vector3.Back, d * 0.8f - Post, sill, pane0, pane1);

        // the bench along the back wall, the timetable on the inside of the left wall, facing in
        Bench(p, new Vector3(bays == 1 ? 0.2f : 0f, 0, back + 0.35f), bays == 1 ? 1.8f : 3.6f, back: false);
        Case(p, new Vector3(-w * 0.5f + 0.09f, 1.45f, back + d * 0.45f), facing: 1, sideways: true);
        if (bays > 1)
            // a busy stop's map case on the back wall's middle bay, beside the bench
            p.Add(new(new Vector3(-w * 0.5f + 0.75f, 1.45f, back + 0.08f), new Vector3(1.0f, 1.3f, 0.05f), Frame));
        if (bays > 1)
            p.Add(new(new Vector3(-w * 0.5f + 0.75f, 1.45f, back + 0.107f), new Vector3(0.92f, 1.2f, 0.004f), Paper));
    }

    /// <summary>A wall's sill and head rail along <paramref name="along"/> centred on <paramref name="at"/>, the pane between.</summary>
    private static void Wall(List<Part> p, Vector3 at, Vector3 along, float length, float sill, float pane0, float pane1)
    {
        bool x = Mathf.Abs(along.X) > 0.5f;
        Vector3 Size(float l, float hgt, float t) => x ? new Vector3(l, hgt, t) : new Vector3(t, hgt, l);
        p.Add(new(at + Vector3.Up * (sill * 0.5f), Size(length, sill, 0.06f), Frame));
        p.Add(new(at + Vector3.Up * (pane1 + 0.03f), Size(length, 0.06f, 0.05f), Steel));
        p.Add(new(at + Vector3.Up * ((pane0 + pane1) * 0.5f), Size(length, pane1 - pane0, 0f), Glass, Glass: true));
    }

    /// <summary>A timetable case set into a side wall, facing across the shelter (+X).</summary>
    private static void Case(List<Part> p, Vector3 at, float facing, bool sideways)
    {
        if (!sideways) { Case(p, at, facing); return; }
        p.Add(new(at, new Vector3(0.05f, 0.6f, 0.42f), Frame));
        p.Add(new(at + new Vector3(facing * 0.027f, 0, 0), new Vector3(0.004f, 0.52f, 0.36f), Paper));
        p.Add(new(at + new Vector3(facing * 0.031f, 0.2f, 0), new Vector3(0.004f, 0.05f, 0.30f), Black));
        foreach (float z in (ReadOnlySpan<float>)[-0.1f, 0f, 0.1f])
            p.Add(new(at + new Vector3(facing * 0.031f, -0.05f, z), new Vector3(0.004f, 0.34f, 0.05f), Steel));
    }

    private const float WoodWidth = 3.2f, WoodDepth = 1.8f, WoodFront = 2.45f, WoodBack = 2.1f;

    /// <summary>
    /// A village shelter: a concrete floor, plank walls at the back and the sides on four timber posts, a shingle roof
    /// pitched down to the back, the road side open, a wooden bench along the back wall.
    /// </summary>
    private static void WoodShelter(List<Part> p)
    {
        float w = WoodWidth, d = WoodDepth, back = -d * 0.5f, front = d * 0.5f;
        p.Add(new(new Vector3(0, 0.04f, 0), new Vector3(w, 0.08f, d), Concrete));
        const float post = 0.12f;
        foreach (float x in (ReadOnlySpan<float>)[-w * 0.5f + post * 0.5f, w * 0.5f - post * 0.5f])
        {
            p.Add(new(new Vector3(x, WoodFront * 0.5f, front - post * 0.5f), new Vector3(post, WoodFront, post), TimberDark));
            p.Add(new(new Vector3(x, WoodBack * 0.5f, back + post * 0.5f), new Vector3(post, WoodBack, post), TimberDark));
        }
        // the front beam carrying the roof
        p.Add(new(new Vector3(0, WoodFront - 0.08f, front - post * 0.5f), new Vector3(w, 0.16f, post), TimberDark));

        // the back wall's planks, up to the back's eave, a dark gap between each
        const float plank = 0.18f, gap = 0.02f;
        for (float y = 0.08f; y + plank <= WoodBack - 0.05f; y += plank + gap)
            p.Add(new(new Vector3(0, y + plank * 0.5f, back + 0.04f), new Vector3(w - post * 2, plank, 0.04f), Timber));
        // the side walls, the back two thirds of the depth, up to a hand's width under the roof
        foreach (float x in (ReadOnlySpan<float>)[-w * 0.5f + 0.04f, w * 0.5f - 0.04f])
            for (float y = 0.08f; y + plank <= WoodBack - 0.05f; y += plank + gap)
                p.Add(new(new Vector3(x, y + plank * 0.5f, back + d * 0.33f), new Vector3(0.04f, plank, d * 0.66f - post), Timber));

        // the roof: shingles from the front beam down to the back wall, over both by 25 cm
        float rise = WoodFront - WoodBack, run = d;
        float slope = Mathf.Atan2(rise, run), len = Mathf.Sqrt(rise * rise + run * run) + 0.5f;
        p.Add(new(new Vector3(0, (WoodFront + WoodBack) * 0.5f + 0.08f, 0), new Vector3(w + 0.5f, 0.08f, len), Shingle, Pitch: -slope));

        Bench(p, new Vector3(0, 0.08f, back + 0.35f), 2.4f, back: false, wood: true);
        Case(p, new Vector3(-w * 0.5f + 0.09f, 1.45f, back + d * 0.4f), facing: 1, sideways: true);
    }

    // ---- bench and bin --------------------------------------------------------------------------

    /// <summary>
    /// A bench <paramref name="length"/> long centred on <paramref name="at"/> (its foot), facing +Z: three slats at 45 cm on two
    /// steel legs, and with <paramref name="back"/> two slats of backrest on the legs' uprights (a shelter's bench leans on its wall).
    /// </summary>
    private static void Bench(List<Part> p, Vector3 at, float length, bool back, bool wood = false)
    {
        const float seat = 0.45f, depth = 0.42f, slat = 0.11f;
        var legColour = wood ? TimberDark : Frame;
        foreach (float x in (ReadOnlySpan<float>)[-length * 0.5f + 0.15f, length * 0.5f - 0.15f])
        {
            p.Add(new(at + new Vector3(x, seat * 0.5f - 0.02f, 0), new Vector3(0.06f, seat - 0.04f, depth - 0.04f), legColour));
            if (back) p.Add(new(at + new Vector3(x, seat + 0.22f, -depth * 0.5f + 0.03f), new Vector3(0.05f, 0.44f, 0.04f), legColour));
        }
        for (int i = 0; i < 3; i++)
            p.Add(new(at + new Vector3(0, seat - 0.02f, -depth * 0.5f + slat * 0.5f + i * (slat + 0.035f)), new Vector3(length, 0.035f, slat), Slat));
        if (back)
            foreach (float y in (ReadOnlySpan<float>)[seat + 0.16f, seat + 0.33f])
                p.Add(new(at + new Vector3(0, y, -depth * 0.5f + 0.06f), new Vector3(length, slat, 0.03f), Slat));
    }

    /// <summary>A litter bin: a green box with a black slot on a post, its lid steel grey.</summary>
    private static void Bin(List<Part> p)
    {
        p.Add(new(new Vector3(0, 0.5f, -0.18f), new Vector3(0.06f, 1.0f, 0.06f), Pole));
        p.Add(new(new Vector3(0, 0.65f, 0), new Vector3(0.36f, 0.5f, 0.3f), BinGreen));
        p.Add(new(new Vector3(0, 0.915f, 0), new Vector3(0.38f, 0.03f, 0.32f), Steel));
        p.Add(new(new Vector3(0, 0.82f, 0.152f), new Vector3(0.24f, 0.06f, 0.004f), Black));
    }

    // ---- the meshes -----------------------------------------------------------------------------

    private static readonly ArrayMesh?[] Lit = new ArrayMesh?[All.Length], Dim = new ArrayMesh?[All.Length];
    private static StandardMaterial3D? _body, _glass;

    /// <summary>
    /// A piece's mesh, built once: its solid surface (vertex-coloured, flat normals) and, for a shelter, its panes in a
    /// second surface named <see cref="MeshScratch"/>'s glass (paint it with <see cref="Paint"/>). <paramref name="lit"/> false
    /// draws it dimmed: the adventure's locked travel signs.
    /// </summary>
    public static ArrayMesh Mesh(StopPiece piece, bool lit = true)
    {
        var cache = lit ? Lit : Dim;
        lock (cache) return cache[(int)piece] ??= BuildMesh(piece, lit);
    }

    /// <summary>The shared solid material (styled: Cartoon's toon light, PS1 flat).</summary>
    public static StandardMaterial3D BodyMaterial => _body ??= Styles.StyleKit.Solid(new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.85f });

    /// <summary>The shared glass material of the shelters' panes.</summary>
    public static StandardMaterial3D GlassMaterial => _glass ??= Avatar.CarRig.GlassMaterial();

    /// <summary>A piece as a node, its surfaces painted with the shared materials.</summary>
    public static MeshInstance3D Node(StopPiece piece, bool lit = true)
    {
        var node = new MeshInstance3D { Name = piece.ToString(), Mesh = Mesh(piece, lit) };
        Paint(node);
        return node;
    }

    /// <summary>Gives a piece's node the shared materials, the glass on its panes.</summary>
    public static void Paint(MeshInstance3D node) => Avatar.MeshScratch.Paint(node, BodyMaterial, GlassMaterial);

    [Showcase("World", "Stop furniture")]
    public static IEnumerable<(string Name, Func<Node3D> Make)> Showcase()
    {
        foreach (var piece in Enum.GetValues<StopPiece>())
            yield return (piece.ToString(), () => Node(piece));
        // a whole town stop, as #2064 places one: the long shelter, its pole at the kerb end, a bin
        yield return ("Town stop", () =>
        {
            var root = new Node3D { Name = "TownStop" };
            root.AddChild(Node(StopPiece.ShelterGlassLong));
            var pole = Node(StopPiece.BusPole);
            pole.Position = new Vector3(3.6f, 0, 0.6f);
            root.AddChild(pole);
            var bin = Node(StopPiece.Bin);
            bin.Position = new Vector3(-3.5f, 0, 0.5f);
            root.AddChild(bin);
            return root;
        });
        yield return ("Village stop", () =>
        {
            var root = new Node3D { Name = "VillageStop" };
            root.AddChild(Node(StopPiece.ShelterWood));
            var pole = Node(StopPiece.PostAutoPole);
            pole.Position = new Vector3(2.2f, 0, 0.8f);
            root.AddChild(pole);
            return root;
        });
    }

    private static ArrayMesh BuildMesh(StopPiece piece, bool lit) => Build(All[(int)piece], lit);

    /// <summary>
    /// A mesh of any parts (in a piece's frame: x right, y up, +Z the road side), as the pieces' own: a stop's totem, whose
    /// operator colour and line badges are its own (#2071). Build it when what it shows changes, never per frame.
    /// </summary>
    public static ArrayMesh Build(IReadOnlyList<Part> parts, bool lit = true)
    {
        ShowcaseTrace.Mark();
        var body = new Lists(true);
        var glass = new Lists(true);
        foreach (var part in parts)
        {
            var colour = lit ? part.Colour : Dimmed(part.Colour);
            if (part.Glass) Pane(glass, part, colour.SrgbToLinear(), part.Turn, Vector3.Zero, Vector3.Right, Vector3.Back);
            else Box(body, part, colour.SrgbToLinear(), part.Turn, Vector3.Zero, Vector3.Right, Vector3.Back, 0f);
        }
        var mesh = new ArrayMesh();
        body.AddTo(mesh, "body");
        if (glass.Vertices.Count > 0) glass.AddTo(mesh, Avatar.MeshScratch.GlassSurface);
        return mesh;
    }

    /// <summary>A locked travel sign's colours: towards a dark grey, so the lit ones stand out (#1226).</summary>
    private static Color Dimmed(Color c)
    {
        float grey = (c.R + c.G + c.B) / 3f;
        var d = new Color(c.R, c.G, c.B).Lerp(new Color(grey, grey, grey), 0.7f) * 0.55f;
        return new Color(d.R, d.G, d.B, c.A);
    }

    private static Aabb BoundsOf(Part[] parts)
    {
        var box = new Aabb(parts[0].Centre - parts[0].Size * 0.5f, parts[0].Size);
        foreach (var p in parts) box = box.Merge(new Aabb(p.Centre - p.Size * 0.5f, p.Size));
        return box;
    }

    // ---- into a road tile -----------------------------------------------------------------------

    /// <summary>
    /// Appends a piece standing at <paramref name="foot"/> to a road tile's mesh under construction, its road face along
    /// <paramref name="front"/>, its x along <paramref name="right"/> (a viewer facing it has it on their right). Parts
    /// standing on the ground run on <paramref name="sink"/> below it, so they meet whatever the lattice does. The panes go
    /// in as a tinted opaque sheet: a road tile has one opaque material.
    /// </summary>
    public static void AppendTo(StopPiece piece, Vector3 foot, Vector3 front, Vector3 right, float sink,
        List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<Vector2> uv2s, List<int> indices) =>
        AppendParts(All[(int)piece], foot, front, right, sink, vertices, colors, uvs, uv2s, indices);

    /// <summary>Any parts as <see cref="AppendTo"/> appends a piece's (#2242: Ontario's street furniture and its wires).</summary>
    public static void AppendParts(IReadOnlyList<Part> parts, Vector3 foot, Vector3 front, Vector3 right, float sink,
        List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<Vector2> uv2s, List<int> indices)
    {
        var lists = new Lists(vertices, colors, uvs, uv2s, indices);
        foreach (var part in parts)
        {
            var colour = part.Glass ? new Color(part.Colour.R, part.Colour.G, part.Colour.B) * 0.8f : part.Colour;
            if (part.Glass) Pane(lists, part, colour.SrgbToLinear(), part.Turn, foot, right, front);
            else Box(lists, part, colour.SrgbToLinear(), part.Turn, foot, right, front, sink);
        }
    }

    /// <summary>
    /// A piece's collision at <paramref name="foot"/> (frame as <see cref="AppendTo"/>), as triangles into <paramref name="faces"/>:
    /// every part with some body (posts, walls, panes as 3 cm sheets, roof, bench, bin), none of the plates' ink or the paper.
    /// Parts standing on the ground run <paramref name="sink"/> below it.
    /// </summary>
    public static void CollisionFaces(StopPiece piece, Vector3 foot, Vector3 front, Vector3 right, float sink, List<Vector3> faces)
    {
        foreach (var part in All[(int)piece])
        {
            var size = part.Glass ? new Vector3(Mathf.Max(part.Size.X, 0.03f), part.Size.Y, Mathf.Max(part.Size.Z, 0.03f)) : part.Size;
            if (!part.Glass && Mathf.Min(size.X, Mathf.Min(size.Y, size.Z)) < 0.02f) continue;
            CollisionBox(part with { Size = size }, foot, front, right, sink, faces);
        }
    }

    /// <summary>One box's twelve collision triangles, mapped as <see cref="AppendTo"/> maps a part.</summary>
    public static void CollisionBox(Part part, Vector3 foot, Vector3 front, Vector3 right, float sink, List<Vector3> faces)
    {
        var l = new Lists(true);
        Box(l, part, Colors.White, part.Turn, foot, right, front, sink);
        foreach (int i in l.Indices) faces.Add(l.Vertices[i]);
    }

    // ---- emitting -------------------------------------------------------------------------------

    /// <summary>Vertex lists to emit into: a mesh's own (with normals), or a road tile's (with its UVs, no normals).</summary>
    private readonly struct Lists
    {
        public readonly List<Vector3> Vertices;
        public readonly List<Color> Colors;
        public readonly List<Vector3>? Normals;
        public readonly List<Vector2>? Uvs, Uv2s;
        public readonly List<int> Indices;

        public Lists(bool normals)
        {
            Vertices = new(); Colors = new(); Indices = new();
            Normals = normals ? new() : null;
            Uvs = Uv2s = null;
        }

        public Lists(List<Vector3> v, List<Color> c, List<Vector2> uv, List<Vector2> uv2, List<int> i)
        {
            Vertices = v; Colors = c; Uvs = uv; Uv2s = uv2; Indices = i; Normals = null;
        }

        public void Add(Vector3 v, Color c, Vector3 n)
        {
            Vertices.Add(v); Colors.Add(c);
            Normals?.Add(n);
            Uvs?.Add(Vector2.Zero);
            Uv2s?.Add(Vector2.Zero);
        }

        public void AddTo(ArrayMesh mesh, string name)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Godot.Mesh.ArrayType.Max);
            arrays[(int)Godot.Mesh.ArrayType.Vertex] = Vertices.ToArray();
            arrays[(int)Godot.Mesh.ArrayType.Color] = Colors.ToArray();
            if (Normals != null) arrays[(int)Godot.Mesh.ArrayType.Normal] = Normals.ToArray();
            arrays[(int)Godot.Mesh.ArrayType.Index] = Indices.ToArray();
            mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetName(mesh.GetSurfaceCount() - 1, name);
        }
    }

    /// <summary>
    /// A box: six faces, each wound clockwise seen from outside (Godot's front face), mapped from the piece's frame (x
    /// right, y up, z front) to <paramref name="foot"/> + x·<paramref name="right"/> + y·up + z·<paramref name="front"/>.
    /// </summary>
    private static void Box(Lists l, Part part, Color colour, Basis turn, Vector3 foot, Vector3 right, Vector3 front, float sink)
    {
        var h = part.Size * 0.5f;
        var centre = part.Centre;
        if (sink > 0f && centre.Y - h.Y <= 0.001f)
        {
            // stands on the ground: run it on below
            centre.Y -= sink * 0.5f;
            h.Y += sink * 0.5f;
        }
        Vector3 Map(Vector3 v) => foot + right * v.X + Vector3.Up * v.Y + front * v.Z;
        Vector3 MapDir(Vector3 v) => (right * v.X + Vector3.Up * v.Y + front * v.Z).Normalized();
        ReadOnlySpan<(Vector3 N, Vector3 U, Vector3 V)> faces =
        [
            (Vector3.Right, Vector3.Back, Vector3.Up), (Vector3.Left, Vector3.Forward, Vector3.Up),
            (Vector3.Up, Vector3.Right, Vector3.Forward), (Vector3.Down, Vector3.Right, Vector3.Back),
            (Vector3.Back, Vector3.Left, Vector3.Up), (Vector3.Forward, Vector3.Right, Vector3.Up),
        ];
        foreach (var (n, u, v) in faces)
        {
            // u × v = n here: corners 0..3 run counter-clockwise from outside, emitted reversed
            float hn = Mathf.Abs(n.Dot(h)), hu = Mathf.Abs(u.Dot(h)), hv = Mathf.Abs(v.Dot(h));
            var c = n * hn;
            Vector3 P(float a, float b) => Map(centre + turn * (c + u * (a * hu) + v * (b * hv)));
            var normal = MapDir(turn * n);
            int start = l.Vertices.Count;
            l.Add(P(-1, -1), colour, normal);
            l.Add(P(1, -1), colour, normal);
            l.Add(P(1, 1), colour, normal);
            l.Add(P(-1, 1), colour, normal);
            l.Indices.Add(start); l.Indices.Add(start + 2); l.Indices.Add(start + 1);
            l.Indices.Add(start); l.Indices.Add(start + 3); l.Indices.Add(start + 2);
        }
    }

    /// <summary>A pane: one two-sided sheet across the part's thin axis (a box's far face would tint everything twice).</summary>
    private static void Pane(Lists l, Part part, Color colour, Basis turn, Vector3 foot, Vector3 right, Vector3 front)
    {
        var h = part.Size * 0.5f;
        Vector3 Map(Vector3 v) => foot + right * v.X + Vector3.Up * v.Y + front * v.Z;
        // the sheet spans the two longer axes
        (Vector3 U, Vector3 V, Vector3 Across) axes = h.X <= h.Z
            ? (Vector3.Back * h.Z, Vector3.Up * h.Y, Vector3.Right)
            : (Vector3.Right * h.X, Vector3.Up * h.Y, Vector3.Back);
        var normal = (right * axes.Across.X + Vector3.Up * axes.Across.Y + front * axes.Across.Z).Normalized();
        int start = l.Vertices.Count;
        foreach (var (a, b) in (ReadOnlySpan<(float, float)>)[(-1, -1), (1, -1), (1, 1), (-1, 1)])
            l.Add(Map(part.Centre + turn * (axes.U * a + axes.V * b)), colour, normal);
        l.Indices.Add(start); l.Indices.Add(start + 1); l.Indices.Add(start + 2);
        l.Indices.Add(start); l.Indices.Add(start + 2); l.Indices.Add(start + 3);
        l.Indices.Add(start); l.Indices.Add(start + 2); l.Indices.Add(start + 1);
        l.Indices.Add(start); l.Indices.Add(start + 3); l.Indices.Add(start + 2);
    }
}
