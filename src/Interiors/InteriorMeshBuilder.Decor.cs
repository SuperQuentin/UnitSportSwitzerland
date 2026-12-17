using Godot;

namespace UnitSport.Interiors;

/// <summary>
/// The looks of a custom interior's decor (#2486): six palettes of three colours, shared by a room's cushions, rug, curtains,
/// paintings and vases, and the picture, plant shape or rug pattern a piece's <c>Look</c> picks (palette in its low 4 bits, shape
/// or motif in the next 4). Plain numbers, so the furnishing code can read the element of a look without Godot.
/// </summary>
public static class DecorLook
{
    /// <summary>A palette's name, and its main, accent and light colours (sRGB).</summary>
    public sealed record Palette(string Name, (float R, float G, float B) Main, (float R, float G, float B) Accent, (float R, float G, float B) Light);

    public static readonly Palette[] Palettes =
    [
        new("sea", (0.20f, 0.42f, 0.56f), (0.88f, 0.70f, 0.30f), (0.90f, 0.93f, 0.92f)),
        new("terracotta", (0.70f, 0.34f, 0.22f), (0.90f, 0.78f, 0.52f), (0.95f, 0.91f, 0.84f)),
        new("forest", (0.28f, 0.44f, 0.30f), (0.80f, 0.54f, 0.26f), (0.92f, 0.92f, 0.84f)),
        new("plum", (0.46f, 0.24f, 0.40f), (0.86f, 0.62f, 0.52f), (0.94f, 0.90f, 0.90f)),
        new("sand", (0.74f, 0.62f, 0.44f), (0.34f, 0.46f, 0.52f), (0.96f, 0.94f, 0.88f)),
        new("slate", (0.40f, 0.44f, 0.50f), (0.90f, 0.78f, 0.28f), (0.92f, 0.93f, 0.94f)),
    ];

    public const int Motifs = 7, Plants = 3;

    public static int PaletteOf(int look) => look & 15;
    public static int ShapeOf(int look) => (look >> 4) & 15;
    public static int Make(int palette, int shape) => (palette & 15) | ((shape & 15) << 4) | 0x100;   // never 0: 0 is a plain piece

    /// <summary>The element a decor piece stands for in the tradition: a plant wood, a lamp or candles fire, a vase earth, a clock metal, water a tank or a blue picture.</summary>
    public static HElement ElementOf(FurnitureType t, int look) => t switch
    {
        FurnitureType.Plant or FurnitureType.PlantBig => HElement.Wood,
        FurnitureType.FloorLamp or FurnitureType.TableLamp or FurnitureType.Candles => HElement.Fire,
        FurnitureType.Vase or FurnitureType.Bowl or FurnitureType.RoundRug or FurnitureType.RunnerRug or FurnitureType.Rug => HElement.Earth,
        FurnitureType.WallClock => HElement.Metal,
        FurnitureType.Aquarium or FurnitureType.Mirror => HElement.Water,
        FurnitureType.Painting => ShapeOf(look) switch
        {
            0 or 5 => HElement.Earth, 1 => HElement.Water, 2 or 6 => HElement.Metal, 3 => HElement.Fire, _ => HElement.Wood,
        },
        FurnitureType.Cushions or FurnitureType.Curtains => PaletteOf(look) switch { 0 => HElement.Water, 2 => HElement.Wood, 1 or 3 => HElement.Fire, 5 => HElement.Metal, _ => HElement.Earth },
        _ => HElement.None,
    };

    /// <summary>Whether the piece is drawn by <see cref="InteriorMeshBuilder"/>'s decor code.</summary>
    public static bool Is(FurnitureType t) => (int)t >= 400 && (int)t < 500;

    /// <summary>Decor that hangs on a wall, lies on the floor or stands on a surface: it may overlap what is under or before it, so the validator leaves it out of the overlap check.</summary>
    public static bool Overlays(FurnitureType t) => Is(t) && t is not (FurnitureType.FloorLamp or FurnitureType.PlantBig or FurnitureType.Aquarium);

    /// <summary>Decor nobody bumps into: hung, set on a surface or too slight to stop a body; the aquarium on its cabinet does stop one.</summary>
    public static bool IsSoft(FurnitureType t) => Is(t) && t != FurnitureType.Aquarium;
}

public static partial class InteriorMeshBuilder
{
    private static Color Pal((float R, float G, float B) c, float k = 1f) => C(c.R * k, c.G * k, c.B * k);

    /// <summary>One of the custom interiors' decor pieces (#2486). Authored like the rest: back to -Z, centred on the origin, W x D x H.</summary>
    private static void DecorPiece(Scratch s, FurniturePlan p, Vector3 at, Basis basis)
    {
        float w = p.W / 2, d = p.D / 2, H = p.H;
        var pal = DecorLook.Palettes[DecorLook.PaletteOf(p.Look) % DecorLook.Palettes.Length];
        int shape = DecorLook.ShapeOf(p.Look);
        var main = Pal(pal.Main);
        var accent = Pal(pal.Accent);
        var light = Pal(pal.Light);
        var wood = C(0.52f, 0.36f, 0.22f);
        var darkWood = C(0.34f, 0.22f, 0.14f);
        var metal = C(0.66f, 0.62f, 0.50f);
        // a lamp's shade or a flame is lit by itself: alpha 0.3 is the interior shader's self-lit colour
        Color Lit(Color c) => c with { A = 0.3f };
        Vector3 P(float x, float y, float z) => at + basis * new Vector3(x, y, z);
        void B(float xa, float ya, float za, float xb, float yb, float zb, Color col) =>
            s.Box(at + new Vector3(xa, ya, za), at + new Vector3(xb, yb, zb), col, false, basis, at);
        void T(Vector3 a, Vector3 b, Vector3 c, Color col) => s.Tri(a, b, c, col, false);
        // a low-poly cone or frustum round the vertical axis through (cx, cz): a pot, a shade, a vase, a bowl, a crown
        void Cyl(float cx, float cz, float r0, float r1, float y0, float y1, int n, Color col, bool top = true)
        {
            for (int i = 0; i < n; i++)
            {
                float a0 = i * Mathf.Tau / n, a1 = (i + 1) * Mathf.Tau / n;
                var b0 = P(cx + MathF.Cos(a0) * r0, y0, cz + MathF.Sin(a0) * r0);
                var b1 = P(cx + MathF.Cos(a1) * r0, y0, cz + MathF.Sin(a1) * r0);
                var t0 = P(cx + MathF.Cos(a0) * r1, y1, cz + MathF.Sin(a0) * r1);
                var t1 = P(cx + MathF.Cos(a1) * r1, y1, cz + MathF.Sin(a1) * r1);
                var shade = (col * (0.82f + 0.18f * MathF.Cos(a0 + a1 - 1f))) with { A = col.A };
                s.Quad(b0, b1, t1, t0, shade, false);
                if (top && r1 > 0.001f) T(P(cx, y1, cz), t0, t1, col);
            }
        }
        // a flat disc, face up
        void Disc(float cx, float cz, float r, float y, int n, Color col) => Cyl(cx, cz, r, r * 0.001f + 0.0005f, y, y + 0.0005f, n, col, false);
        void Tri(float x0, float y0, float x1, float y1, float x2, float y2, float z, Color col) => T(P(x0, y0, z), P(x1, y1, z), P(x2, y2, z), col);
        // a flat disc on the wall plane (x, y), at depth z
        void Fan(float cx, float cy, float r, float z, Color col, int n = 8)
        {
            for (int i = 0; i < n; i++)
            {
                float a0 = i * Mathf.Tau / n, a1 = (i + 1) * Mathf.Tau / n;
                Tri(cx, cy, cx + MathF.Cos(a0) * r, cy + MathF.Sin(a0) * r, cx + MathF.Cos(a1) * r, cy + MathF.Sin(a1) * r, z, col);
            }
        }

        switch (p.Type)
        {
            case FurnitureType.Painting:
            {
                // four bars for the frame, the picture recessed behind its front; the motif is flat plates 10 mm apart, back to front
                // (never two faces within 8 mm of each other: docs/notes/general/zfight.md), no plate hiding the back of another
                float f = MathF.Min(0.05f, H * 0.12f);
                var frame = shape % 2 == 0 ? darkWood : metal;
                B(-w, 0, -d, w, f, d, frame); B(-w, H - f, -d, w, H, d, frame);
                B(-w, f - 0.012f, -d, -w + f, H - f + 0.012f, d, frame); B(w - f, f - 0.012f, -d, w, H - f + 0.012f, d, frame);   // sunk into the bars
                float x0 = -w + f, x1 = w - f, y0 = f, y1 = H - f, zb = d - 0.034f;
                float iw = x1 - x0, ih = y1 - y0;
                float L(int k) => zb + 0.01f * k;
                void Q(float xa, float ya, float xb, float yb, float z, Color col) => s.Quad(P(xa, ya, z), P(xb, ya, z), P(xb, yb, z), P(xa, yb, z), col, false);
                var snow = C(0.96f, 0.97f, 0.98f);
                var rock = C(0.46f, 0.52f, 0.62f);
                var meadow = C(0.36f, 0.58f, 0.30f);
                var sky = C(0.62f, 0.78f, 0.92f);
                switch (shape % DecorLook.Motifs)
                {
                    case 0: // the Alps: two peaks with their caps over a meadow
                        Q(x0, y0, x1, y1, L(0), sky);
                        Tri(x0, y0 + ih * 0.2f, x0 + iw * 0.55f, y1 - ih * 0.1f, x0 + iw * 1.0f, y0 + ih * 0.2f, L(1), rock);
                        Tri(x0 + iw * 0.3f, y0 + ih * 0.2f, x0 + iw * 0.72f, y1 - ih * 0.32f, x1, y0 + ih * 0.2f, L(2), rock * 0.85f);
                        Tri(x0 + iw * 0.47f, y1 - ih * 0.3f, x0 + iw * 0.55f, y1 - ih * 0.1f, x0 + iw * 0.63f, y1 - ih * 0.3f, L(3), snow);
                        Q(x0, y0, x1, y0 + ih * 0.2f, L(3), meadow);
                        break;
                    case 1: // a lake under a sun
                        Q(x0, y0 + ih * 0.4f, x1, y1, L(0), light);
                        Fan(x0 + iw * 0.7f, y1 - ih * 0.28f, ih * 0.16f, L(1), accent);
                        Tri(x0, y0 + ih * 0.4f, x0 + iw * 0.3f, y0 + ih * 0.72f, x0 + iw * 0.6f, y0 + ih * 0.4f, L(1), rock);
                        Q(x0, y0, x1, y0 + ih * 0.4f, L(0), main);
                        break;
                    case 2: // abstract blocks
                        Q(x0, y0, x1, y1, L(0), light);
                        Q(x0 + iw * 0.10f, y0 + ih * 0.10f, x0 + iw * 0.38f, y0 + ih * 0.70f, L(1), main);
                        Q(x0 + iw * 0.42f, y0 + ih * 0.10f, x0 + iw * 0.68f, y0 + ih * 0.45f, L(1), accent);
                        Q(x0 + iw * 0.42f, y0 + ih * 0.50f, x0 + iw * 0.90f, y0 + ih * 0.90f, L(1), main * 0.8f);
                        break;
                    case 3: // circles
                        Q(x0, y0, x1, y1, L(0), light);
                        Fan(x0 + iw * 0.32f, y0 + ih * 0.5f, ih * 0.30f, L(1), main);
                        Fan(x0 + iw * 0.62f, y0 + ih * 0.42f, ih * 0.20f, L(2), accent);
                        Fan(x0 + iw * 0.78f, y0 + ih * 0.72f, ih * 0.11f, L(3), main * 0.7f);
                        break;
                    case 4: // hills with a tree
                        Q(x0, y0 + ih * 0.42f, x1, y1, L(0), sky);
                        Q(x0, y0, x1, y0 + ih * 0.42f, L(1), meadow * 1.15f);
                        Tri(x0, y0 + ih * 0.42f, x0 + iw * 0.5f, y0 + ih * 0.62f, x1, y0 + ih * 0.42f, L(1), meadow);
                        Q(x0 + iw * 0.66f, y0 + ih * 0.30f, x0 + iw * 0.70f, y0 + ih * 0.48f, L(2), darkWood);
                        Tri(x0 + iw * 0.58f, y0 + ih * 0.48f, x0 + iw * 0.68f, y0 + ih * 0.82f, x0 + iw * 0.78f, y0 + ih * 0.48f, L(2), C(0.18f, 0.40f, 0.22f));
                        break;
                    case 5: // a single sharp peak against the evening
                        Q(x0, y0, x1, y1, L(0), accent);
                        Tri(x0 + iw * 0.12f, y0, x0 + iw * 0.5f, y1 - ih * 0.06f, x0 + iw * 0.88f, y0, L(1), main * 0.75f);
                        Tri(x0 + iw * 0.40f, y1 - ih * 0.30f, x0 + iw * 0.5f, y1 - ih * 0.06f, x0 + iw * 0.6f, y1 - ih * 0.30f, L(2), snow);
                        break;
                    default: // stripes
                        for (int i = 0; i < 6; i++)
                            Q(x0 + iw * i / 6, y0, x0 + iw * (i + 1) / 6, y1, L(0), i % 2 == 0 ? main : i % 4 == 1 ? accent : light);
                        break;
                }
                break;
            }
            case FurnitureType.Curtains:
            {
                // a rod at the top, and a panel either side of the window, gathered in folds and tied back; the glass between stays clear.
                // Parts that meet are sunk 10 mm into each other, never face to face (docs/notes/general/zfight.md)
                float panel = MathF.Min(0.34f, w * 0.45f);
                B(-w, H - 0.04f, -0.03f, w, H, 0.03f, darkWood);
                foreach (float sx in new[] { -1f, 1f })
                {
                    float xa = sx < 0 ? -w : w - panel, xb = sx < 0 ? -w + panel : w;
                    B(xa, 0, -d, xb, H - 0.03f, d, main);
                    for (int k = 1; k < 3; k++) B(xa + panel * k / 3 - 0.012f, 0.1f, d - 0.01f, xa + panel * k / 3 + 0.012f, H - 0.09f, d + 0.012f, main * 0.8f);
                    B(xa + 0.012f, 0.9f, d - 0.01f, xb - 0.012f, 0.96f, d + 0.026f, accent);
                }
                break;
            }
            case FurnitureType.FloorLamp:
                Cyl(0, 0, w * 0.55f, w * 0.5f, 0, 0.03f, 8, darkWood);
                B(-0.012f, 0.03f, -0.012f, 0.012f, H - 0.3f, 0.012f, metal);
                Cyl(0, 0, w * 0.5f, w * 0.78f, H - 0.32f, H, 8, Lit(C(0.98f, 0.88f, 0.66f)), true);
                break;
            case FurnitureType.TableLamp:
                Cyl(0, 0, w * 0.5f, w * 0.4f, 0, 0.12f, 8, accent);
                B(-0.01f, 0.12f, -0.01f, 0.01f, H - 0.17f, 0.01f, metal);
                Cyl(0, 0, w * 0.55f, w * 0.85f, H - 0.18f, H, 8, Lit(C(0.98f, 0.88f, 0.66f)), true);
                break;
            case FurnitureType.Vase:
            {
                Cyl(0, 0, w * 0.55f, w * 0.85f, 0, H * 0.45f, 8, accent);
                Cyl(0, 0, w * 0.85f, w * 0.5f, H * 0.45f, H * 0.62f, 8, accent);
                // flowers: stems, and a small bloom on each in the room's colours
                var bloom = new[] { main, light * 0.97f, accent * 1.05f };
                for (int i = 0; i < 5; i++)
                {
                    float a = i * Mathf.Tau / 5, rr = w * 0.55f * (i % 2 == 0 ? 0.4f : 1f), top = H * (0.86f + 0.1f * ((i * 3) % 4) / 3f);
                    B(MathF.Cos(a) * rr * 0.5f - 0.005f, H * 0.6f, MathF.Sin(a) * rr * 0.5f - 0.005f, MathF.Cos(a) * rr * 0.5f + 0.005f, top, MathF.Sin(a) * rr * 0.5f + 0.005f, C(0.28f, 0.52f, 0.26f));
                    Cyl(MathF.Cos(a) * rr, MathF.Sin(a) * rr, 0.045f, 0.01f, top - 0.03f, top + 0.05f, 6, bloom[i % 3]);
                }
                break;
            }
            case FurnitureType.Candles:
            {
                // three candles of different height on a small dish, a flame on each
                Cyl(0, 0, d * 0.95f, d * 0.95f, 0, 0.012f, 8, metal);
                for (int i = 0; i < 3; i++)
                {
                    float cx = (i - 1) * w * 0.55f, h = H * (0.55f + 0.2f * ((i * 2) % 3));
                    Cyl(cx, 0, 0.022f, 0.022f, 0.012f, h, 6, light);
                    Cyl(cx, 0, 0.012f, 0.002f, h, h + 0.04f, 4, Lit(C(1f, 0.78f, 0.28f)));
                }
                break;
            }
            case FurnitureType.WallClock:
            {
                // a round plate on the wall: a metal rim, a pale face 20 mm out of it, two hands and the four hours sunk into the face
                float r = w, cy = H / 2;
                Fan(0, cy, r, -0.02f, metal, 12);
                Fan(0, cy, r * 0.85f, 0.0f, light, 12);
                B(-0.008f, cy - 0.005f, -0.009f, 0.008f, cy + r * 0.55f, 0.012f, darkWood);
                B(-0.006f, cy - 0.007f, -0.009f, r * 0.4f, cy + 0.007f, 0.024f, darkWood);
                B(-r * 0.04f, cy - r * 0.78f, -0.009f, r * 0.04f, cy - r * 0.62f, 0.012f, darkWood);
                B(-r * 0.04f, cy + r * 0.62f, -0.009f, r * 0.04f, cy + r * 0.78f, 0.012f, darkWood);
                B(-r * 0.78f, cy - r * 0.04f, -0.009f, -r * 0.62f, cy + r * 0.04f, 0.012f, darkWood);
                B(r * 0.62f, cy - r * 0.04f, -0.009f, r * 0.78f, cy + r * 0.04f, 0.012f, darkWood);
                break;
            }
            case FurnitureType.WallShelf:
            {
                // a board on two brackets, a row of books of the room's colours and a small plant or a bowl at one end
                B(-w, 0, -d, w, 0.03f, d, wood);
                B(-w * 0.8f, -0.06f, -d, -w * 0.8f + 0.03f, 0, -d + 0.1f, darkWood); B(w * 0.8f - 0.03f, -0.06f, -d, w * 0.8f, 0, -d + 0.1f, darkWood);
                float x = -w + 0.05f;
                var cols = new[] { main, accent, main * 0.7f, light * 0.9f, accent * 0.8f };
                for (int i = 0; x < w * 0.45f; i++)
                {
                    float bw = 0.035f + 0.02f * (i % 3), bh = 0.16f + 0.05f * ((i * 5) % 4);
                    B(x, 0.02f, -d + 0.03f, x + bw, 0.03f + MathF.Min(bh, H - 0.03f), d - 0.03f, cols[i % cols.Length]);
                    x += bw + 0.004f;
                }
                Cyl(w * 0.72f, 0, 0.07f, 0.05f, 0.02f, 0.11f, 8, accent);
                Cyl(w * 0.72f, 0, 0.07f, 0.01f, 0.11f, 0.24f, 6, C(0.28f, 0.52f, 0.26f));
                break;
            }
            case FurnitureType.Bowl:
                // a ceramic bowl in the room's accent: a base, the belly, a rim, and fruit or a few stones in it
                Cyl(0, 0, w * 0.35f, w * 0.35f, 0, 0.02f, 8, accent * 0.8f);
                Cyl(0, 0, w * 0.35f, w * 0.95f, 0.02f, H, 8, accent);
                for (int i = 0; i < 3; i++) Cyl((i - 1) * w * 0.3f, (i % 2 - 0.5f) * w * 0.25f, w * 0.2f, w * 0.1f, H * 0.5f, H * 0.5f + w * 0.3f, 6, i == 0 ? C(0.80f, 0.26f, 0.20f) : i == 1 ? C(0.88f, 0.72f, 0.22f) : C(0.40f, 0.62f, 0.26f));
                break;
            case FurnitureType.Aquarium:
            {
                // a cabinet under a glass tank: gravel, a plant, a few fish, a lid. The water is glass; boxes that meet are sunk 10 mm
                float cab = H * 0.42f;
                B(-w, 0, -d, w, cab, d, darkWood);
                B(-w - 0.01f, cab - 0.01f, -d - 0.01f, w + 0.01f, cab + 0.03f, d + 0.01f, wood);
                var water = Lit(C(0.30f, 0.62f, 0.78f)) with { A = 0.15f };
                B(-w + 0.04f, cab + 0.06f, -d + 0.04f, w - 0.04f, H - 0.08f, d - 0.04f, water);
                B(-w + 0.03f, cab + 0.02f, -d + 0.03f, w - 0.03f, cab + 0.07f, d - 0.03f, Lit(C(0.84f, 0.76f, 0.56f)));
                B(-w - 0.01f, H - 0.07f, -d - 0.01f, w + 0.01f, H, d + 0.01f, darkWood);
                Cyl(-w * 0.55f, -d * 0.2f, 0.05f, 0.02f, cab + 0.07f, cab + 0.34f, 5, C(0.20f, 0.52f, 0.28f));
                Cyl(w * 0.4f, d * 0.2f, 0.04f, 0.015f, cab + 0.07f, cab + 0.26f, 5, C(0.24f, 0.56f, 0.30f));
                for (int i = 0; i < 3; i++)
                {
                    float fx = (i - 1) * w * 0.5f, fy = cab + 0.2f + 0.07f * i;
                    B(fx - 0.04f, fy, -0.02f, fx + 0.04f, fy + 0.04f, 0.02f, Lit(i == 1 ? C(0.96f, 0.46f, 0.12f) : C(0.96f, 0.80f, 0.20f)));
                }
                break;
            }
            case FurnitureType.Cushions:
            {
                // two or three cushions on a seat, each a little askew in its colour
                int n = Math.Max(2, (int)(p.W / 0.4f));
                for (int i = 0; i < n; i++)
                {
                    float cx = -w + p.W * (i + 0.5f) / n, cw = p.W / n * 0.42f;
                    float lean = (i % 2 == 0 ? 1 : -1) * 0.04f;
                    var col = i % 3 == 0 ? main : i % 3 == 1 ? accent : main * 1.2f;
                    B(cx - cw, 0, -d + 0.02f + lean * 0.5f, cx + cw, H, -d + 0.02f + d * 1.05f, col);
                }
                break;
            }
            case FurnitureType.PlantBig:
            {
                var pot = C(0.62f, 0.38f, 0.26f);
                var leaf = C(0.22f, 0.48f, 0.26f);
                var leaf2 = C(0.30f, 0.58f, 0.30f);
                float potH = MathF.Min(0.4f, H * 0.28f);
                Cyl(0, 0, w * 0.62f, w * 0.78f, 0, potH, 8, pot);
                Cyl(0, 0, w * 0.74f, w * 0.74f, potH - 0.02f, potH + 0.01f, 8, pot * 0.8f);
                switch (shape % DecorLook.Plants)
                {
                    case 0: // a palm: a slim trunk and fronds fanned out at the top
                        B(-0.025f, potH, -0.025f, 0.025f, H - 0.2f, 0.025f, darkWood);
                        for (int i = 0; i < 6; i++)
                        {
                            float a = i * Mathf.Tau / 6;
                            var tip = new Vector3(MathF.Cos(a) * w * 1.15f, H - 0.12f, MathF.Sin(a) * w * 1.15f);
                            var e0 = new Vector3(-MathF.Sin(a) * 0.07f, H - 0.12f, MathF.Cos(a) * 0.07f);
                            T(P(0, H - 0.04f, 0), P(tip.X, tip.Y, tip.Z), P(e0.X, e0.Y + 0.03f, e0.Z), i % 2 == 0 ? leaf : leaf2);
                            T(P(0, H - 0.04f, 0), P(tip.X, tip.Y, tip.Z), P(-e0.X, e0.Y + 0.03f, -e0.Z), i % 2 == 0 ? leaf * 0.9f : leaf2 * 0.9f);
                        }
                        break;
                    case 1: // a rubber plant: a stem and leaf clusters at different heights, each a pair of cones
                        B(-0.02f, potH, -0.02f, 0.02f, H * 0.88f, 0.02f, darkWood);
                        for (int k = 0; k < 5; k++)
                        {
                            float a = k * 2.4f, y = H * (0.4f + 0.11f * k), rr = w * (0.3f + 0.08f * (k % 2));
                            float cx = MathF.Cos(a) * rr, cz = MathF.Sin(a) * rr, lr = w * 0.3f;
                            Cyl(cx, cz, 0.01f, lr, y, y + H * 0.05f, 5, k % 2 == 0 ? leaf : leaf2);
                            Cyl(cx, cz, lr, 0.0f, y + H * 0.05f, y + H * 0.13f, 5, k % 2 == 0 ? leaf2 : leaf);
                        }
                        Cyl(0, 0, 0.01f, w * 0.26f, H * 0.86f, H * 0.91f, 5, leaf);
                        Cyl(0, 0, w * 0.26f, 0.0f, H * 0.91f, H, 5, leaf2);
                        break;
                    default: // a fern: a bush of upright blades
                        for (int i = 0; i < 9; i++)
                        {
                            float a = i * Mathf.Tau / 9, r0 = w * 0.1f, r1 = w * (0.7f + 0.2f * (i % 3) / 2f);
                            float top = H * (0.62f + 0.38f * ((i * 5) % 3) / 2f);
                            T(P(MathF.Cos(a) * r0, potH, MathF.Sin(a) * r0), P(MathF.Cos(a) * r1 - MathF.Sin(a) * 0.05f, top, MathF.Sin(a) * r1 + MathF.Cos(a) * 0.05f),
                                P(MathF.Cos(a) * r1 + MathF.Sin(a) * 0.05f, top, MathF.Sin(a) * r1 - MathF.Cos(a) * 0.05f), i % 2 == 0 ? leaf : leaf2);
                        }
                        break;
                }
                break;
            }
            case FurnitureType.RoundRug:
            {
                // two rings of the room's colours round a middle, no thicker than a mat: layers 10 mm apart
                float r = MathF.Min(w, d);
                Cyl(0, 0, r, r, 0.001f, 0.010f, 12, main);
                Cyl(0, 0, r * 0.78f, r * 0.78f, 0.010f, 0.020f, 12, light);
                Cyl(0, 0, r * 0.5f, r * 0.5f, 0.020f, 0.030f, 12, accent);
                break;
            }
            case FurnitureType.Rug:
            case FurnitureType.RunnerRug:
            {
                // a mat with a border and a stripe down the middle, along its length (local Z); the room's plain rug in its colours
                B(-w, 0.001f, -d, w, 0.010f, d, main);
                B(-w * 0.78f, 0.010f, -d + 0.08f, w * 0.78f, 0.020f, d - 0.08f, light);
                B(-w * 0.26f, 0.020f, -d + 0.14f, w * 0.26f, 0.030f, d - 0.14f, accent);
                break;
            }
        }
    }
}
