using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using TermLink = UnitSport.Airports.Terminal.LinkKind;

namespace UnitSport.Interiors;

/// <summary>
/// A terminal's furniture (#2579), one builder a <see cref="AnchorKind"/>, in the anchor's frame: x across, its front +z,
/// the floor at 0. What is solid is what <see cref="TerminalFootprint.Solids"/> says, so the plan's walk holds in the game.
/// Boards and signs are blank: what stands on them is phase 6's, at the anchors. Two parts never share a plane (they would
/// flicker, <c>general/zfight</c>): one goes 2 cm into the other, lies on it without an underside, or stands 1 cm proud.
/// </summary>
public static partial class InteriorMeshBuilder
{
    private static readonly Color FitWhite = C(0.88f, 0.89f, 0.90f).As(HallSurface.Paint), FitDark = C(0.16f, 0.18f, 0.21f).As(HallSurface.Plastic), FitSteel = C(0.66f, 0.68f, 0.70f).As(HallSurface.Metal), FitBlue = C(0.12f, 0.32f, 0.52f).As(HallSurface.Paint);
    private static readonly Color FitWood = C(0.62f, 0.46f, 0.31f).As(HallSurface.Wood), FitRubber = C(0.11f, 0.11f, 0.12f).As(HallSurface.Rubber), FitSeat = C(0.17f, 0.24f, 0.34f).As(HallSurface.Seat), FitOrange = C(0.86f, 0.46f, 0.12f).As(HallSurface.Paint);
    private static readonly Color FitEarth = C(0.20f, 0.15f, 0.11f), FitLeaf = C(0.27f, 0.47f, 0.24f);
    private static readonly Color FitGrey = C(0.46f, 0.49f, 0.52f).As(HallSurface.Plastic), FitTray = C(0.55f, 0.60f, 0.66f).As(HallSurface.Plastic), FitGlass = new(0.70f, 0.82f, 0.88f, 0f);
    // (alpha between 0.2 and 0.5: lit by themselves in the interior shader)
    private static readonly Color GlowScreen = C(0.30f, 0.55f, 0.78f) with { A = 0.35f }, GlowGreen = C(0.20f, 0.80f, 0.35f) with { A = 0.35f }, GlowBlank = C(0.05f, 0.07f, 0.11f) with { A = 0.35f };

    /// <summary>What an anchor draws and stops people with, into a section: <paramref name="ceiling"/> is over its floor.</summary>
    private static void TerminalFitting(Scratch s, Scratch glass, List<TerminalSteps> steps, TerminalAnchor a, float y0, float ceiling)
    {
        var (t, g, m) = (new Scratch(), new Scratch(), new List<TerminalSteps>());
        Fitting(t, g, m, a.Kind, a.W, a.D, a.Y, ceiling, a.Ref);
        var frame = a.Frame;
        Vector3 P(Vector3 p) => V3(frame.Out(new Vector2(p.X, p.Z)), p.Y + y0);
        Vector3 R(Vector3 p) => P(p) - P(Vector3.Zero);
        foreach (var v in t.V) s.V.Add(P(v));
        s.C.AddRange(t.C);
        foreach (var v in g.V) glass.V.Add(P(v));
        glass.C.AddRange(g.C);
        foreach (var v in t.Col) s.Col.Add(P(v));
        foreach (var r in m) steps.Add(r with { Mesh = r.Mesh with { Vertices = r.Mesh.Vertices.Select(P).ToArray() }, Pitch = R(r.Pitch), Pivot = P(r.Pivot) });
        // (a cabin is solid by its own walls: one walks in)
        if (a.Kind is AnchorKind.Board or AnchorKind.Shuttle or AnchorKind.Sign && a.Ref != "barrier") return;
        foreach (var r in TerminalFootprint.Solids(a))
        {
            // (a tape is a cell wide for the plan's walk, and as thin as it is for a body)
            float high = TerminalFootprint.High(a.Kind), thin = a.Kind == AnchorKind.Queue ? r.W / 2 - 0.05f : 0;
            Vector3[] c = [new(r.X0 + thin, 0, r.Z0), new(r.X1 - thin, 0, r.Z0), new(r.X1 - thin, 0, r.Z1), new(r.X0 + thin, 0, r.Z1)];
            var up = Vector3.Up * high;
            for (int i = 0; i < 4; i++)
            {
                var (p, q) = (P(c[i]), P(c[(i + 1) % 4]));
                s.Col.AddRange([p, q, q + up, p, q + up, p + up]);
            }
            s.Col.AddRange([P(c[0]) + up, P(c[1]) + up, P(c[2]) + up, P(c[0]) + up, P(c[2]) + up, P(c[3]) + up]);
        }
    }

    private static void Fitting(Scratch s, Scratch glass, List<TerminalSteps> steps, AnchorKind kind, float w, float d, float y, float ceiling, string? name)
    {
        float x = w / 2, z = d / 2;
        void B(float x0, float y0, float z0, float x1, float y1, float z1, Color c) => s.Box(new Vector3(x0, y0, z0), new Vector3(x1, y1, z1), c, false);
        // lies flush on what is drawn under it: no underside, which would share that one's top
        void On(float x0, float y0, float z0, float x1, float y1, float z1, Color c) => s.Laid(new Vector3(x0, y0, z0), new Vector3(x1, y1, z1), c);
        // the same over two things with a way between them, from u0 to u1, where its underside is seen
        void Lintel(float x0, float y0, float z0, float x1, float y1, float z1, float u0, float u1, Color c)
        {
            On(x0, y0, z0, x1, y1, z1, c);
            s.Quad(new(u0, y0, z0), new(u0, y0, z1), new(u1, y0, z1), new(u1, y0, z0), c.Dim(0.6f), false);
        }
        // a slab leaning back: its lower front edge and its upper back edge
        void Lean(float x0, float x1, float ya, float za, float yb, float zb, Color c) => s.Quad(new(x0, ya, za), new(x1, ya, za), new(x1, yb, zb), new(x0, yb, zb), c, false);
        // a screen on a foot, its picture toward the sign of face
        void Monitor(float cx, float cy, float cz, float mw, float mh, int face)
        {
            B(cx - 0.02f, cy - 0.02f, cz - 0.02f, cx + 0.02f, cy + 0.12f, cz + 0.02f, FitDark);
            B(cx - mw / 2, cy + 0.1f, cz - 0.02f, cx + mw / 2, cy + 0.1f + mh, cz + 0.02f, FitDark);
            float f = cz + face * 0.031f;
            s.Quad(new(cx - mw / 2 + 0.02f, cy + 0.12f, f), new(cx + mw / 2 - 0.02f, cy + 0.12f, f), new(cx + mw / 2 - 0.02f, cy + 0.08f + mh, f), new(cx - mw / 2 + 0.02f, cy + 0.08f + mh, f), GlowScreen, false);
        }
        void Pane(Vector3 a, Vector3 b, float high) => glass.Quad(a, b, b + Vector3.Up * high, a + Vector3.Up * high, PaneTint, false);
        void Post(float px, float pz, float high) { B(px - 0.17f, 0, pz - 0.17f, px + 0.17f, 0.03f, pz + 0.17f, FitDark); B(px - 0.03f, 0, pz - 0.03f, px + 0.03f, high, pz + 0.03f, FitSteel); }
        // rollers across a run of table
        void Rollers(float x0, float x1, float h, float z0, float z1) { for (float r = z0 + 0.08f; r < z1 - 0.05f; r += 0.16f) On(x0, h, r - 0.035f, x1, h + 0.035f, r + 0.035f, FitSteel); }
        void Tray(float cx, float h, float cz) { B(cx - 0.3f, h, cz - 0.2f, cx + 0.3f, h + 0.02f, cz + 0.2f, FitTray); B(cx - 0.3f, h, cz - 0.2f, cx + 0.3f, h + 0.1f, cz - 0.18f, FitTray); B(cx - 0.3f, h, cz + 0.18f, cx + 0.3f, h + 0.1f, cz + 0.2f, FitTray); B(cx - 0.3f, h, cz - 0.18f, cx - 0.28f, h + 0.1f, cz + 0.18f, FitTray); B(cx + 0.28f, h, cz - 0.18f, cx + 0.3f, h + 0.1f, cz + 0.18f, FitTray); }
        void Counter(float x0, float x1, float z0, float z1, Color front, float high = 1.1f)
        {
            B(x0, 0, z0, x1, high - 0.03f, z1 - 0.06f, FitWhite);
            B(x0 + 0.02f, 0.08f, z1 - 0.08f, x1 - 0.02f, high - 0.03f, z1 - 0.02f, front);
            B(x0 + 0.01f, 0, z1 - 0.1f, x1 - 0.01f, 0.1f, z1 - 0.05f, FitDark);
            B(x0 - 0.01f, high - 0.05f, z0 - 0.02f, x1 + 0.01f, high, z1 + 0.04f, FitGrey);
        }
        void Stool(float cx, float cz) { B(cx - 0.2f, 0, cz - 0.2f, cx + 0.2f, 0.04f, cz + 0.2f, FitDark); B(cx - 0.03f, 0, cz - 0.03f, cx + 0.03f, 0.62f, cz + 0.03f, FitSteel); B(cx - 0.21f, 0.6f, cz - 0.2f, cx + 0.21f, 0.68f, cz + 0.2f, FitDark); B(cx - 0.19f, 0.74f, cz - 0.22f, cx + 0.19f, 1.1f, cz - 0.17f, FitDark); }

        switch (kind)
        {
            case AnchorKind.Desk:
            {
                // the counter on the left hand, the scale and the belt that takes the bag back on the right
                Counter(-x + 0.03f, 0.02f, z - 0.75f, z, FitBlue);
                Monitor(-x + 0.36f, 1.1f, z - 0.5f, 0.42f, 0.3f, -1);
                On(-0.36f, 1.1f, z - 0.5f, -0.14f, 1.22f, z - 0.25f, FitDark);                              // the bag tag printer
                B(0.10f, 0, z - 0.95f, x - 0.08f, 0.24f, z, FitSteel);
                On(0.14f, 0.24f, z - 0.9f, x - 0.12f, 0.265f, z - 0.04f, FitRubber);                        // the scale
                B(0.10f, 0, -z + 0.8f, x - 0.08f, 0.32f, z - 0.98f, FitSteel);
                B(0.14f, 0.30f, -z + 0.75f, x - 0.12f, 0.345f, z - 1.0f, FitRubber);                       // the belt behind it
                B(0.03f, 0, -z + 0.8f, 0.09f, 0.75f, z, FitWhite);
                B(x - 0.07f, 0, -z + 0.8f, x, 0.75f, z, FitWhite);
                On(0.04f, 0.75f, z - 0.12f, 0.08f, 1.15f, z - 0.08f, FitDark);
                s.Quad(new(-0.06f, 1.15f, z - 0.065f), new(0.2f, 1.15f, z - 0.065f), new(0.2f, 1.32f, z - 0.065f), new(-0.06f, 1.32f, z - 0.065f), GlowGreen, false);   // the kilos
                B(-0.08f, 1.13f, z - 0.12f, 0.22f, 1.34f, z - 0.075f, FitDark);
                Stool(-0.5f, z - 1.25f);
                // the collecting belt along the back of the row
                B(-x, 0, -z, x, 0.42f, -z + 0.72f, FitSteel);
                On(-x, 0.42f, -z + 0.06f, x, 0.445f, -z + 0.66f, FitRubber);
                break;
            }
            case AnchorKind.BagDrop:
            {
                // the passenger does it alone: a hooded belt between two cheeks and a screen
                B(-x + 0.05f, 0, -z + 0.8f, -x + 0.35f, 1.35f, z - 0.2f, FitWhite);
                B(x - 0.35f, 0, -z + 0.8f, x - 0.05f, 1.35f, z - 0.2f, FitWhite);
                B(-x + 0.33f, 0, -z + 0.81f, x - 0.33f, 0.3f, z, FitSteel);
                B(-x + 0.4f, 0.28f, -z + 0.75f, x - 0.4f, 0.33f, z - 0.05f, FitRubber);
                Lintel(-x + 0.05f, 1.35f, -z + 0.8f, x - 0.05f, 1.6f, z - 0.9f, -x + 0.35f, x - 0.35f, FitBlue);
                s.Quad(new(-x + 0.35f, 0.34f, z - 0.95f), new(x - 0.35f, 0.34f, z - 0.95f), new(x - 0.35f, 1.35f, z - 0.95f), new(-x + 0.35f, 1.35f, z - 0.95f), FitRubber, false);
                Lean(-x + 0.08f, -x + 0.32f, 1.36f, z - 0.22f, 1.62f, z - 0.4f, GlowScreen);
                On(-x + 0.06f, 1.35f, z - 0.45f, -x + 0.34f, 1.64f, z - 0.41f, FitDark);
                On(x - 0.3f, 1.35f, z - 0.4f, x - 0.1f, 1.45f, z - 0.25f, FitDark);
                B(-x, 0, -z, x, 0.42f, -z + 0.72f, FitSteel);
                On(-x, 0.42f, -z + 0.06f, x, 0.445f, -z + 0.66f, FitRubber);
                break;
            }
            case AnchorKind.Kiosk:
                B(-x + 0.05f, 0, -z + 0.1f, x - 0.05f, 0.05f, z - 0.05f, FitDark);
                B(-0.2f, 0, -0.16f, 0.2f, 0.97f, 0.08f, FitWhite);
                B(-0.24f, 0.95f, -0.18f, 0.24f, 1.55f, -0.05f, FitBlue);
                Lean(-0.2f, 0.2f, 1.0f, 0.134f, 1.5f, -0.024f, GlowScreen);
                s.Quad(new(-0.24f, 0.95f, 0.14f), new(0.24f, 0.95f, 0.14f), new(0.24f, 1.55f, -0.05f), new(-0.24f, 1.55f, -0.05f), FitDark, false);
                foreach (int side in new[] { -1, 1 }) s.Tri(new(side * 0.24f, 0.95f, 0.14f), new(side * 0.24f, 1.55f, -0.05f), new(side * 0.24f, 0.95f, -0.05f), FitBlue, false);
                B(-0.12f, 0.72f, 0.06f, 0.12f, 0.76f, 0.13f, FitDark);
                B(-0.16f, 0.84f, 0.06f, 0.16f, 0.9f, 0.11f, FitOrange);
                break;
            case AnchorKind.Lane:
            {
                // trays, rollers, the X-ray's tunnel, rollers again: +z is the way the passenger goes
                float x0 = -x + 0.35f, x1 = -x + 1.35f, h = 0.78f;
                foreach (var (a, b) in new[] { (-z, -1.28f), (1.28f, z) })
                {
                    B(x0, h - 0.08f, a, x1, h, b, FitGrey);
                    for (float p = a + 0.2f; p < b; p += Math.Max(1.2f, (b - a - 0.4f) / 3)) { B(x0 + 0.04f, 0, p - 0.03f, x0 + 0.1f, h - 0.06f, p + 0.03f, FitSteel); B(x1 - 0.1f, 0, p - 0.03f, x1 - 0.04f, h - 0.06f, p + 0.03f, FitSteel); }
                    Rollers(x0 + 0.1f, x1 - 0.1f, h, a, b);
                }
                B(x0 - 0.05f, 0, -1.3f, x1 + 0.05f, h - 0.05f, 1.3f, FitWhite);
                On(x0 - 0.05f, h - 0.05f, -1.3f, x0 + 0.1f, 1.35f, 1.3f, FitWhite);
                On(x1 - 0.1f, h - 0.05f, -1.3f, x1 + 0.05f, 1.35f, 1.3f, FitWhite);
                Lintel(x0 - 0.05f, 1.35f, -1.3f, x1 + 0.05f, 1.62f, 1.3f, x0 + 0.1f, x1 - 0.1f, FitBlue);
                foreach (float f in new[] { -1.25f, 1.25f }) for (float q = x0 + 0.1f; q < x1 - 0.12f; q += 0.1f) B(q + 0.01f, h + 0.03f, f - 0.01f, q + 0.09f, 1.37f, f + 0.01f, FitRubber);
                Monitor(x0 + 0.5f, 1.62f, 0.2f, 0.6f, 0.36f, -1);
                // (a tray's ends come between two rollers, 16 cm apart, never in one's side)
                for (float q = -z + 0.52f; q < -1.7f; q += 0.8f) Tray((x0 + x1) / 2, h + 0.025f, q);
                for (int i = 0; i < 6; i++) Tray((x0 + x1) / 2, h + 0.025f + i * 0.055f, 1.48f + MathF.Floor((z - 1.83f) / 0.16f) * 0.16f);
                // the arch and the glass that closes both its sides
                float ax = TerminalFootprint.ArchX(new TerminalAnchor(kind, 0, 0, default, 0, w, d)), half = TerminalFootprint.ArchHalf;
                foreach (int side in new[] { -1, 1 }) B(ax + side * (half + 0.09f) - 0.09f, 0, -0.32f, ax + side * (half + 0.09f) + 0.09f, 2.1f, 0.32f, FitWhite);
                Lintel(ax - half - 0.18f, 2.1f, -0.32f, ax + half + 0.18f, 2.42f, 0.32f, ax - half, ax + half, FitBlue);
                s.Quad(new(ax - 0.12f, 2.2f, -0.332f), new(ax + 0.12f, 2.2f, -0.332f), new(ax + 0.12f, 2.32f, -0.332f), new(ax - 0.12f, 2.32f, -0.332f), GlowGreen, false);
                foreach (var (a, b) in new[] { (x1 + 0.03f, ax - half - 0.16f), (ax + half + 0.16f, x) })
                    if (b - a > 0.1f) { Pane(new(a, 0, 0), new(b, 0, 0), 1.9f); B(a, 1.9f, -0.02f, b, 1.94f, 0.02f, FitSteel); B(a, 0, -0.03f, b, 0.08f, 0.03f, FitDark); }
                // where the passenger stands to be searched, and a bin
                B(ax - 0.4f, 0, 1.3f, ax + 0.4f, 0.02f, 2.1f, FitOrange);
                B(x1 + 0.12f, 0, -z + 0.1f, x1 + 0.5f, 0.85f, -z + 0.48f, FitGrey);
                break;
            }
            case AnchorKind.Queue:
                foreach (var r in TerminalFootprint.Solids(new TerminalAnchor(kind, 0, 0, default, 0, w, d)))
                {
                    float rx = r.Center.X;
                    int n = Math.Max(1, (int)MathF.Round((r.D - 0.3f) / 1.8f));
                    for (int i = 0; i <= n; i++) Post(rx, Mathf.Lerp(r.Z0 + 0.15f, r.Z1 - 0.15f, (float)i / n), 0.98f);
                    B(rx - 0.006f, 0.86f, r.Z0 + 0.15f, rx + 0.006f, 0.92f, r.Z1 - 0.15f, FitBlue);
                }
                break;
            case AnchorKind.Seat:
            {
                bool two = d > 1;
                int n = Math.Max(1, (int)MathF.Round(w / TerminalNorms.SeatPitch));
                float pitch = w / n;
                foreach (int side in two ? new[] { -1, 1 } : [1])
                {
                    // the seat's front toward side·z, its back at the middle of the block
                    float back = two ? side * 0.06f : -z + 0.06f, front = two ? side * (z - 0.08f) : z - 0.06f, dir = side;
                    for (int i = 0; i < n; i++)
                    {
                        float a = -x + i * pitch + 0.052f, b = -x + (i + 1) * pitch - 0.052f, bs = back + dir * 0.1f;
                        B(a, 0.38f, Math.Min(bs, front), b, 0.45f, Math.Max(bs, front), FitSeat);
                        s.Quad(new(a, 0.42f, bs), new(b, 0.42f, bs), new(b, 0.92f, back), new(a, 0.92f, back), FitSeat.Dim(1.15f), false);
                        s.Quad(new(a, 0.42f, bs - dir * 0.05f), new(b, 0.42f, bs - dir * 0.05f), new(b, 0.92f, back - dir * 0.04f), new(a, 0.92f, back - dir * 0.04f), FitSeat.Dim(0.8f), false);
                    }
                    for (int i = 0; i <= n; i++)
                    {
                        float a = Math.Clamp(-x + i * pitch, -x + 0.025f, x - 0.025f), za = back + dir * 0.12f, zb = front - dir * 0.08f;
                        B(a - 0.025f, 0.6f, Math.Min(za, zb), a + 0.025f, 0.635f, Math.Max(za, zb), FitDark);
                        B(a - 0.015f, 0.42f, Math.Min(zb - dir * 0.06f, zb - dir * 0.01f), a + 0.015f, 0.62f, Math.Max(zb - dir * 0.06f, zb - dir * 0.01f), FitSteel);
                    }
                }
                B(-x + 0.07f, 0.3f, two ? -0.05f : -0.03f, x - 0.07f, 0.40f, two ? 0.05f : 0.05f, FitSteel);
                int legs = Math.Max(2, (int)MathF.Round(w / 1.8f) + 1);
                for (int i = 0; i < legs; i++)
                {
                    float a = Mathf.Lerp(-x + 0.35f, x - 0.35f, (float)i / (legs - 1));
                    B(a - 0.03f, 0, -z + 0.12f, a + 0.03f, 0.05f, z - 0.12f, FitSteel);
                    B(a - 0.03f, 0, -0.035f, a + 0.03f, 0.32f, 0.035f, FitSteel);
                }
                break;
            }
            case AnchorKind.Planter:
            {
                // four boards, earth, and leaves that rise from it in tufts: low enough to look over from a seat's far side
                const float board = 0.06f, rim = 0.5f;
                B(-x + 0.04f, 0, -z + 0.04f, x - 0.04f, 0.06f, z - 0.04f, FitDark);
                B(-x, 0.06f, -z, x, rim, -z + board, FitWood);
                B(-x, 0.06f, z - board, x, rim, z, FitWood);
                B(-x, 0.06f, -z + board, -x + board, rim, z - board, FitWood.Dim(0.92f));
                B(x - board, 0.06f, -z + board, x, rim, z - board, FitWood.Dim(0.92f));
                s.Quad(new(-x + board, rim - 0.07f, z - board), new(x - board, rim - 0.07f, z - board), new(x - board, rim - 0.07f, -z + board), new(-x + board, rim - 0.07f, -z + board), FitEarth, false);
                int nx = Math.Max(1, (int)MathF.Round((w - 0.2f) / 0.7f)), nz = Math.Max(1, (int)MathF.Round((d - 0.2f) / 0.7f));
                for (int i = 0; i < nx; i++)
                    for (int j = 0; j < nz; j++)
                    {
                        // the taller ones in the middle
                        float px = -x + 0.1f + (i + 0.5f) * (w - 0.2f) / nx, pz = -z + 0.1f + (j + 0.5f) * (d - 0.2f) / nz;
                        int seed = i * 7 + j * 13;
                        float high = 0.55f + 0.35f * (1 - Math.Max(Math.Abs(px) / x, Math.Abs(pz) / z)) + 0.05f * (seed % 4);
                        const int blades = 6;
                        for (int b = 0; b < blades; b++)
                        {
                            float turn = Mathf.Tau * b / blades + seed;
                            var way = new Vector3(MathF.Cos(turn), 0, MathF.Sin(turn));
                            var wide = new Vector3(-way.Z, 0, way.X) * 0.055f;
                            Vector3 foot = new(px, rim - 0.08f, pz), knee = foot + way * 0.13f + Vector3.Up * (high * 0.65f), tip = foot + way * 0.27f + Vector3.Up * (high * (b % 2 == 0 ? 1 : 0.85f));
                            var leaf = FitLeaf.Dim(0.85f + 0.06f * ((b + seed) % 5));
                            s.Quad(foot - wide * 0.4f, foot + wide * 0.4f, knee + wide, knee - wide, leaf, false);
                            s.Quad(knee + wide, foot + wide * 0.4f, foot - wide * 0.4f, knee - wide, leaf.Dim(0.8f), false);
                            s.Quad(knee - wide, knee + wide, tip + wide * 0.1f, tip - wide * 0.1f, leaf, false);
                            s.Quad(tip + wide * 0.1f, knee + wide, knee - wide, tip - wide * 0.1f, leaf.Dim(0.8f), false);
                        }
                    }
                break;
            }
            case AnchorKind.GateDesk or AnchorKind.TicketDesk or AnchorKind.RentalDesk:
            {
                var front = kind switch { AnchorKind.GateDesk => FitBlue, AnchorKind.TicketDesk => FitWood, _ => (name?[^1] ?? '1') switch { '1' => C(0.80f, 0.62f, 0.10f).As(HallSurface.Paint), '2' => C(0.16f, 0.46f, 0.26f).As(HallSurface.Paint), _ => C(0.68f, 0.18f, 0.16f).As(HallSurface.Paint) } };
                Counter(-x, x, -z + 0.1f, z, front);
                for (float m = -x + 0.45f; m < x - 0.2f; m += 0.95f) Monitor(m, 1.1f, 0, 0.44f, 0.3f, -1);
                if (kind == AnchorKind.GateDesk) On(x - 0.3f, 1.1f, -0.1f, x - 0.1f, 1.24f, 0.12f, FitDark);
                break;
            }
            case AnchorKind.InfoDesk:
                // an island: counters on three sides round its keeper
                Counter(-x, x, z - 0.6f, z, FitOrange);
                foreach (int side in new[] { -1, 1 })
                {
                    float a = side * x, b = side * (x - 0.55f);
                    B(Math.Min(a, b), 0, -z, Math.Max(a, b), 1.07f, z - 0.6f, FitWhite);
                    B(Math.Min(a, b) - 0.01f, 1.05f, -z - 0.01f, Math.Max(a, b) + 0.01f, 1.1f, z - 0.6f, FitGrey);
                }
                Monitor(-0.7f, 1.1f, z - 0.35f, 0.46f, 0.32f, -1);
                Monitor(0.7f, 1.1f, z - 0.35f, 0.46f, 0.32f, -1);
                foreach (int side in new[] { -1, 1 }) On(side * (x - 0.2f) - 0.04f, 1.1f, z - 0.34f, side * (x - 0.2f) + 0.04f, 2.52f, z - 0.26f, FitSteel);
                B(-x + 0.1f, 2.5f, z - 0.38f, x - 0.1f, 2.95f, z - 0.22f, FitOrange);
                Stool(0, -0.1f);
                break;
            case AnchorKind.GateReader:
                B(-x + 0.02f, 0, -z + 0.1f, x - 0.02f, 0.04f, z - 0.02f, FitDark);
                B(-0.1f, 0, -0.12f, 0.1f, 0.94f, 0.08f, FitWhite);
                B(-0.15f, 0.92f, -0.2f, 0.15f, 1.02f, 0.2f, FitDark);
                s.Quad(new(-0.1f, 1.032f, -0.02f), new(0.1f, 1.032f, -0.02f), new(0.1f, 1.032f, 0.16f), new(-0.1f, 1.032f, 0.16f), GlowGreen, false);
                Lean(-0.11f, 0.11f, 1.03f, -0.05f, 1.2f, -0.14f, GlowScreen);
                break;
            case AnchorKind.Belt:
                Carousel(s, steps, w, d);
                break;
            case AnchorKind.PassportBooth:
            {
                // the officer's glass box on the left, the way past it on the right; passengers come toward +z
                float a = -x + 0.03f, b = x - 2 * TerminalFootprint.ArchHalf;
                B(a, 0, -z + 0.03f, b, 0.97f, z - 0.03f, FitWhite);
                B(b - 0.02f, 0.2f, -z + 0.1f, b + 0.012f, 0.85f, z - 0.1f, FitBlue);
                B(b - 0.32f, 0.95f, -z + 0.04f, b + 0.12f, 1.0f, z - 0.4f, FitGrey);
                foreach (var (px, pz) in new[] { (a + 0.03f, -z + 0.06f), (b - 0.03f, -z + 0.06f), (a + 0.03f, z - 0.06f), (b - 0.03f, z - 0.06f) }) On(px - 0.03f, 0.97f, pz - 0.03f, px + 0.03f, 2.27f, pz + 0.03f, FitSteel);
                B(a - 0.02f, 2.25f, -z, b + 0.02f, 2.4f, z, FitBlue);
                Pane(new(a, 0.97f, -z + 0.06f), new(b, 0.97f, -z + 0.06f), 1.28f);
                Pane(new(a, 0.97f, z - 0.06f), new(b, 0.97f, z - 0.06f), 1.28f);
                Pane(new(a + 0.03f, 0.97f, -z + 0.06f), new(a + 0.03f, 0.97f, z - 0.06f), 1.28f);
                Pane(new(b - 0.03f, 1.25f, -z + 0.06f), new(b - 0.03f, 1.25f, z - 0.06f), 1.0f);
                Monitor((a + b) / 2, 0.97f, 0.1f, 0.44f, 0.3f, 1);
                // where one lays the passport: its glass lights green as it is read (BorderLamp)
                On(b - 0.02f, 1.0f, -0.36f, b + 0.11f, 1.04f, -0.14f, FitDark);
                s.Quad(new(b, 1.052f, -0.34f), new(b + 0.09f, 1.052f, -0.34f), new(b + 0.09f, 1.052f, -0.16f), new(b, 1.052f, -0.16f), GlowScreen, false);
                s.Quad(new((a + b) / 2 - 0.12f, 2.28f, -z - 0.012f), new((a + b) / 2 + 0.12f, 2.28f, -z - 0.012f), new((a + b) / 2 + 0.12f, 2.37f, -z - 0.012f), new((a + b) / 2 - 0.12f, 2.37f, -z - 0.012f), GlowGreen, false);
                break;
            }
            case AnchorKind.EGate:
                foreach (int side in new[] { -1, 1 })
                {
                    float a = side * (x - 0.01f), b = side * TerminalFootprint.ArchHalf;
                    B(Math.Min(a, b), 0, -z, Math.Max(a, b), 1.02f, z, FitWhite);
                    On(Math.Min(a, b), 1.02f, -z, Math.Max(a, b), 1.06f, z, FitDark);
                    // the flaps, folded open along the cabinets
                    foreach (float f in new[] { -0.35f, 0.35f }) { Pane(new(b - side * 0.012f, 0.12f, f), new(b - side * 0.035f, 0.12f, f + 0.5f), 1.3f); B(b - 0.025f, 0.1f, f - 0.03f, b + 0.025f, 1.45f, f + 0.03f, FitSteel); }
                }
                Lean(x - 0.18f, x - 0.02f, 1.08f, -z + 0.2f, 1.3f, -z + 0.4f, GlowScreen);
                s.Quad(new(-x + 0.03f, 1.072f, -z + 0.15f), new(-x + 0.17f, 1.072f, -z + 0.15f), new(-x + 0.17f, 1.072f, -z + 0.45f), new(-x + 0.03f, 1.072f, -z + 0.45f), GlowScreen, false);
                On(x - 0.14f, 1.06f, 0.55f, x - 0.06f, 1.95f, 0.63f, FitDark);
                break;
            case AnchorKind.CustomsBench:
                B(-x, 0.82f, -z, x, 0.88f, z, FitSteel);
                foreach (var (px, pz) in new[] { (-x + 0.06f, -z + 0.06f), (x - 0.06f, -z + 0.06f), (-x + 0.06f, z - 0.06f), (x - 0.06f, z - 0.06f) }) B(px - 0.03f, 0, pz - 0.03f, px + 0.03f, 0.84f, pz + 0.03f, FitGrey);
                B(-x + 0.05f, 0.25f, -z + 0.05f, x - 0.05f, 0.28f, z - 0.05f, FitGrey);
                On(-x, 0.88f, -z, x, 1.2f, -z + 0.03f, FitSteel);
                break;
            case AnchorKind.Shuttle:
                ShuttleCabin(s, glass, w);
                break;
            case AnchorKind.Trolleys:
                // pushed into each other, a hand's width a trolley
                for (float p = -x + 0.55f; p < x - 0.35f; p += 0.24f) Trolley(p);
                foreach (int side in new[] { -1, 1 }) { B(-x, 0.0f, side * (z - 0.05f) - 0.03f, x, 0.12f, side * (z - 0.05f) + 0.03f, FitOrange); }
                break;
            case AnchorKind.Board:
            {
                float h = TerminalFootprint.BoardHeight(w);
                B(-x - 0.05f, y - 0.05f, -0.06f, x + 0.05f, y + h + 0.05f, 0.055f, FitDark);
                s.Quad(new(-x, y, 0.065f), new(x, y, 0.065f), new(x, y + h, 0.065f), new(-x, y + h, 0.065f), GlowBlank, false);
                Hang(x * 0.7f, y + h + 0.05f);
                break;
            }
            case AnchorKind.Sign when name == "barrier":
                Pane(new(-x, 0, 0), new(x, 0, 0), 2.0f);
                B(-x, 0, -0.05f, x, 0.1f, 0.05f, FitDark);
                B(-x, 2.0f, -0.03f, x, 2.05f, 0.03f, FitSteel);
                break;
            case AnchorKind.Sign:
                if (w < 0.3f) break;
                B(-x, y, -0.05f, x, y + TerminalFootprint.SignHeight, 0.05f, FitDark);
                Hang(x * 0.7f, y + TerminalFootprint.SignHeight);
                break;
            case AnchorKind.Speaker:
                B(-0.14f, y - 0.03f, -0.14f, 0.14f, y + 0.1f, 0.14f, FitGrey);
                break;
        }

        // two rods up to the ceiling, or a short bracket to the wall when it is far
        void Hang(float at, float from)
        {
            float to = ceiling - 0.02f;
            if (to - from < 0.05f || to - from > 9) return;
            foreach (int side in new[] { -1, 1 }) B(side * at - 0.02f, from, -0.02f, side * at + 0.02f, to, 0.02f, FitSteel);
        }

        void Trolley(float p)
        {
            foreach (int side in new[] { -1, 1 })
            {
                float q = side * 0.27f;
                B(p - 0.5f, 0.16f, q - 0.015f, p + 0.4f, 0.19f, q + 0.015f, FitSteel);
                s.Quad(new(p - 0.5f, 0.19f, q - 0.015f), new(p - 0.5f, 0.19f, q + 0.015f), new(p - 0.62f, 1.0f, q + 0.015f), new(p - 0.62f, 1.0f, q - 0.015f), FitSteel, false);
                s.Quad(new(p - 0.46f, 0.19f, q), new(p - 0.49f, 0.19f, q), new(p - 0.61f, 1.0f, q), new(p - 0.58f, 1.0f, q), FitSteel, false);
                B(p - 0.46f, 0, q - 0.02f, p - 0.36f, 0.1f, q + 0.02f, FitRubber);
            }
            B(p + 0.3f, 0, -0.03f, p + 0.4f, 0.1f, 0.03f, FitRubber);
            B(p - 0.45f, 0.19f, -0.24f, p + 0.38f, 0.21f, 0.24f, FitGrey);
            B(p - 0.65f, 0.98f, -0.3f, p - 0.6f, 1.03f, 0.3f, FitOrange);
        }
    }

    /// <summary>
    /// A baggage carousel: an oval belt a metre wide round an island. The belt is still; what goes round are its lines, along
    /// the sides and round the ends, each set moved by less than one gap and back.
    /// </summary>
    private static void Carousel(Scratch s, List<TerminalSteps> steps, float w, float d)
    {
        // along the longer side
        bool turned = w > d;
        Vector3 P(float x, float y, float z) => turned ? new Vector3(z, y, -x) : new Vector3(x, y, z);
        float r = Math.Min(w, d) / 2, half = Math.Max(w, d) / 2 - r, inner = r - 1, high = 0.42f, low = 0.36f;
        // the outline from +x, up the +z end, down the other side and round
        const int arc = 12;
        var dirs = new List<(Vector2 D, float Z)>();
        for (int i = 0; i <= arc; i++) dirs.Add((Vector2.Right.Rotated(MathF.PI * i / arc), half));
        for (int i = 0; i <= arc; i++) dirs.Add((Vector2.Right.Rotated(MathF.PI * (1 + (float)i / arc)), -half));
        Vector3 Ring(int i, float radius, float y) { var (dir, z) = dirs[i % dirs.Count]; return P(dir.X * radius, y, dir.Y * radius + z); }
        for (int i = 0; i < dirs.Count; i++)
        {
            var side = FitSteel.Dim(0.82f + 0.18f * Math.Abs(dirs[i].D.X));
            s.Quad(Ring(i, r, 0), Ring(i + 1, r, 0), Ring(i + 1, r, low), Ring(i, r, low), side, false);
            s.Quad(Ring(i, r, low), Ring(i + 1, r, low), Ring(i + 1, r - 0.08f, low + 0.02f), Ring(i, r - 0.08f, low + 0.02f), FitSteel, false);
            s.Quad(Ring(i, r - 0.08f, low), Ring(i + 1, r - 0.08f, low), Ring(i + 1, inner, high), Ring(i, inner, high), FitRubber, false);
            s.Quad(Ring(i, inner, high - 0.05f), Ring(i + 1, inner, high - 0.05f), Ring(i + 1, inner, 0.72f), Ring(i, inner, 0.72f), FitWhite.Dim(0.9f).As(HallSurface.Metal), false);
        }
        // the island's top, and the hatch the bags come out of
        for (int i = 1; i + 1 < dirs.Count; i++) s.Tri(Ring(0, inner, 0.72f), Ring(i, inner, 0.72f), Ring(i + 1, inner, 0.72f), FitGrey.As(HallSurface.Metal), false);
        float hw = Math.Min(0.55f, inner - 0.1f), hz = Math.Min(1.4f, half + 0.3f);
        void Hood(float x0, float y0, float z0, float x1, float y1, float z1, Color c)
        {
            var (a, b) = (P(x0, y0, z0), P(x1, y1, z1));
            s.Laid(a.Min(b), a.Max(b), c);
        }
        Hood(-hw, 0.72f, -hz, hw, 1.35f, hz, FitBlue);
        foreach (int side in new[] { -1, 1 })
        {
            float f = side * (hz + 0.012f);
            s.Quad(P(-hw + 0.08f, 0.76f, f), P(hw - 0.08f, 0.76f, f), P(hw - 0.08f, 1.25f, f), P(-hw + 0.08f, 1.25f, f), FitRubber, false);
        }
        // the lines
        const float gap = 0.45f, speed = 0.45f, wide = 0.012f, proud = 0.012f;
        var line = FitGrey.Dim(0.75f);
        static MeshData Data(Scratch t) => new(t.V.ToArray(), t.C.ToArray(), []);
        int n = (int)MathF.Round(2 * half / gap);
        if (n > 0)
            foreach (int side in new[] { -1, 1 })
            {
                // +x side runs toward +z, the other back
                float pitch = 2 * half / n * side;
                var t = new Scratch();
                for (int i = 0; i < n; i++)
                {
                    float z = -half * side + i * pitch;
                    t.Quad(P(side * (r - 0.1f), low + proud, z - wide), P(side * inner, high + proud, z - wide), P(side * inner, high + proud, z + wide), P(side * (r - 0.1f), low + proud, z + wide), line, false);
                }
                steps.Add(new TerminalSteps(Data(t), P(0, 0, pitch), speed));
            }
        int k = Math.Max(4, (int)MathF.Round(MathF.PI * (r - 0.5f) / gap));
        foreach (int side in new[] { -1, 1 })
        {
            var t = new Scratch();
            for (int i = 0; i < k; i++)
            {
                var dir = Vector2.Right.Rotated(MathF.PI * ((float)i / k + (side > 0 ? 0 : 1)));
                var off = new Vector2(-dir.Y, dir.X) * wide;
                Vector3 Q(float radius, float y, int e) => P(dir.X * radius + e * off.X, y, dir.Y * radius + e * off.Y + side * half);
                t.Quad(Q(r - 0.1f, low + proud, -1), Q(inner, high + proud, -1), Q(inner, high + proud, 1), Q(r - 0.1f, low + proud, 1), line, false);
            }
            // x toward z: against the engine's turn about up
            steps.Add(new TerminalSteps(Data(t), Vector3.Zero, speed / (r - 0.5f)) { Turn = -MathF.PI / k, Pivot = P(0, 0, side * half) });
        }
    }

    /// <summary>For the viewer, whose material hides the backs of faces: every triangle both ways round, as the interiors' shader draws them.</summary>
    private static ArrayMesh Shown(IReadOnlyList<Vector3> v, IReadOnlyList<Color> c)
    {
        var (vs, cs) = (new Vector3[v.Count * 2], new Color[v.Count * 2]);
        for (int i = 0; i < v.Count; i++)
        {
            int back = i % 3 == 0 ? i : i % 3 == 1 ? i + 1 : i - 1;
            (vs[i], cs[i], vs[v.Count + i], cs[v.Count + i]) = (v[i], HallSurfaces.Bare(c[i]), v[back], HallSurfaces.Bare(c[back]));
        }
        return InteriorNode.BuildMesh(new MeshData(vs, cs, []), Avatar.HumanMeshBuilder.Material());
    }

    /// <summary>Half the doorway of a cabin to another building, its height, and the planes its door leaves slide in (the second pair behind the first), metres.</summary>
    public const float ShuttleDoor = 2, ShuttleDoorTop = 2.3f, ShuttleLeafZ = 2.62f, ShuttleLeafZ2 = 2.56f;
    /// <summary>How far to both sides of a cabin's middle a lamp of the tunnel is seen behind its windows, metres.</summary>
    public const float ShuttleWindow = 2.45f;

    /// <summary>
    /// The cabin to another building (#2977), in the frame of its anchor: its doorway toward +z, windows on the other three sides with
    /// the dark of the tunnel behind them. Its doors and the lamps that go by move (<see cref="ShuttleParts"/>).
    /// </summary>
    private static void ShuttleCabin(Scratch s, Scratch glass, float size)
    {
        float o = size / 2, i = o - 0.4f, door = ShuttleDoor, top = 3.05f, head = 2.45f, front = o - 0.02f;
        void B(float x0, float y0, float z0, float x1, float y1, float z1, Color c) => s.Box(new Vector3(x0, y0, z0), new Vector3(x1, y1, z1), c, false);
        void On(float x0, float y0, float z0, float x1, float y1, float z1, Color c) => s.Laid(new Vector3(x0, y0, z0), new Vector3(x1, y1, z1), c);
        void Wall(float x0, float z0, float x1, float z1) => s.Collider(new Vector3(x0, 0, z0), new Vector3(x1, top, z1));
        // (no two faces in one plane: each piece goes a little into the next, or stands a centimetre off it)
        const float lip = 0.012f;
        // the house round it
        B(-o, 0, -o, -o + 0.06f, top, front - 0.25f, FitWhite);
        B(o - 0.06f, 0, -o, o, top, front - 0.25f, FitWhite);
        B(-o + 0.06f, 0, -o, o - 0.06f, top, -o + 0.06f, FitWhite);
        On(-o - 0.03f, top, -o - 0.03f, o + 0.03f, top + 0.08f, front + 0.03f, FitGrey);
        // its front: a frame round the doorway, the line's colour over it
        foreach (int side in new[] { -1, 1 })
        {
            float a = side * door, b = side * o, wide = side * (o + lip);
            B(Math.Min(a, wide), 0, front - 0.3f, Math.Max(a, wide), top + 0.02f, front, FitWhite.Dim(0.96f));
            B(side > 0 ? door - lip : -door - 0.08f, 0, front - 0.04f, side > 0 ? door + 0.08f : -door + lip, ShuttleDoorTop + 0.02f, front + 0.02f, FitBlue);
            Wall(Math.Min(a, b), front - 0.3f, Math.Max(a, b), front);
            // the pocket its leaves go into, closed toward the cabin
            B(Math.Min(a, side * i), 0, ShuttleLeafZ2 - 0.14f, Math.Max(a, side * i), head, ShuttleLeafZ2 - 0.09f, FitWhite);
            Wall(Math.Min(side * i, b), -o, Math.Max(side * i, b), front - 0.3f);
        }
        B(-door, ShuttleDoorTop, front - 0.3f, door, top + 0.02f, front, FitWhite.Dim(0.96f));
        B(-door - 0.08f, ShuttleDoorTop - lip, front - 0.01f, door + 0.08f, ShuttleDoorTop + 0.12f, front + 0.02f, FitBlue);
        Wall(-i, -o, i, -i);
        s.Collider(new Vector3(-door, ShuttleDoorTop, front - 0.3f), new Vector3(door, top, front));
        // inside: the floor, the sill, the ceiling with its lamps
        B(-i - 0.02f, -0.02f, -i - 0.02f, i + 0.02f, 0.022f, front - 0.28f, FitDark);
        B(-door - 0.02f, -0.035f, front - 0.31f, door + 0.02f, 0.036f, front - lip, FitSteel);
        B(-i, head, -i, i, head + 0.05f, front - 0.28f, FitWhite);
        foreach (float x in new[] { -1.35f, 1.35f })
        {
            s.Quad(new(x - 0.13f, head - 0.012f, -i + 0.3f), new(x + 0.13f, head - 0.012f, -i + 0.3f), new(x + 0.13f, head - 0.012f, i - 0.5f), new(x - 0.13f, head - 0.012f, i - 0.5f), LampGlow, false);
            // a rail to hold on to, on three hangers
            Rod(s, new Vector3(x * 0.6f, 2.06f, -i + 0.25f), new Vector3(x * 0.6f, 2.06f, i - 0.45f), 0.018f, FitSteel);
            foreach (float z in new[] { -i + 0.5f, -0.1f, i - 0.7f }) B(x * 0.6f - 0.007f, 2.06f, z - 0.007f, x * 0.6f + 0.007f, head + 0.02f, z + 0.007f, FitSteel);
        }
        // three walls with a window each: the wall under and over it, the dark behind it
        const float sill = 0.95f, over = 2.02f;
        for (int k = 0; k < 3; k++)
        {
            var f = new Turn(Vector2.Zero, (k - 1) * MathF.PI / 2);
            float l = k == 1 ? i : i - 0.02f, skirt = k == 1 ? l - lip : l + 0.01f;
            void W(float x0, float y0, float z0, float x1, float y1, float z1, Color c)
            {
                var (p, q) = (f.Out(new Vector2(x0, z0)), f.Out(new Vector2(x1, z1)));
                B(Math.Min(p.X, q.X), y0, Math.Min(p.Y, q.Y), Math.Max(p.X, q.X), y1, Math.Max(p.Y, q.Y), c);
            }
            W(-l, -0.035f, -i - 0.05f, l, sill, -i, FitWhite);
            W(-skirt, -0.01f, -i - 0.03f, skirt, 0.14f, -i + 0.02f, FitGrey);
            W(-l, over, -i - 0.05f, l, head, -i, FitWhite);
            W(-l, sill - lip, -i - 0.05f, -l + 0.2f, over + lip, -i, FitWhite);
            W(l - 0.2f, sill - lip, -i - 0.05f, l, over + lip, -i, FitWhite);
            W(-l, sill - 0.05f, -o + 0.07f, l, over + 0.05f, -o + 0.09f, FitRubber.Dim(0.4f));
            var (a, b) = (f.Out(new Vector2(-l + 0.2f, -i - 0.02f)), f.Out(new Vector2(l - 0.2f, -i - 0.02f)));
            glass.Quad(new(a.X, sill, a.Y), new(b.X, sill, b.Y), new(b.X, over, b.Y), new(a.X, over, a.Y), PaneTint, false);
        }
    }

    /// <summary>What moves at a cabin to another building: one leaf of its doors (closed at x 0..1, the other one of its side beyond it), and a lamp of the tunnel behind both side windows.</summary>
    public static (MeshData Leaf, MeshData Glass, MeshData Lamp) ShuttleParts(float size)
    {
        var (leaf, glass, lamp) = (new Scratch(), new Scratch(), new Scratch());
        const float w = ShuttleDoor / 2, h = ShuttleDoorTop + 0.03f;
        void B(float x0, float y0, float x1, float y1, Color c) => leaf.Box(new Vector3(x0, y0, -0.02f), new Vector3(x1, y1, 0.02f), c, false);
        B(0.004f, 0.03f, w, 0.32f, FitSteel);
        B(0.004f, h - 0.16f, w, h, FitSteel);
        B(0.004f, 0.32f, 0.08f, h - 0.16f, FitSteel);
        B(w - 0.06f, 0.32f, w, h - 0.16f, FitSteel);
        glass.Quad(new(0.08f, 0.32f, 0), new(w - 0.06f, 0.32f, 0), new(w - 0.06f, h - 0.16f, 0), new(0.08f, h - 0.16f, 0), PaneTint, false);
        leaf.Collider(new Vector3(0, 0, -0.03f), new Vector3(w, h, 0.03f));
        float x = size / 2 - 0.12f;
        foreach (int side in new[] { -1, 1 }) lamp.Box(new Vector3(side * x - 0.012f, 1.2f, -0.05f), new Vector3(side * x + 0.012f, 1.75f, 0.05f), LampGlow, false);
        static MeshData Data(Scratch t) => new(t.V.ToArray(), t.C.ToArray(), t.Col.ToArray());
        return (Data(leaf), Data(glass), Data(lamp));
    }

    /// <summary>Every fitting of a terminal at the sizes the planner gives them.</summary>
    [Showcase("Airport")]
    private static IEnumerable<(string Name, Func<Node3D> Make)> TerminalFittings()
    {
        (string, AnchorKind, float W, float D, float Y, string? Ref)[] all =
        [
            ("Check-in desk", AnchorKind.Desk, 1.88f, 3.1f, 0, "1"), ("Bag drop", AnchorKind.BagDrop, 1.88f, 3.1f, 0, "8"), ("Kiosk", AnchorKind.Kiosk, 0.7f, 0.6f, 0, "1"),
            ("Security lane", AnchorKind.Lane, 4.6f, 12, 0, "1"), ("Queue", AnchorKind.Queue, 8, 5, 0, "security"), ("Seats", AnchorKind.Seat, 4.8f, 1.4f, 0, null),
            ("Planter, square", AnchorKind.Planter, 2.4f, 2.4f, 0, null), ("Planter, long", AnchorKind.Planter, 6, 1.4f, 0, null),
            ("Gate desk", AnchorKind.GateDesk, 1.8f, 0.8f, 0, "1"), ("Gate reader", AnchorKind.GateReader, 0.35f, 0.5f, 0, "1"), ("Baggage carousel", AnchorKind.Belt, 5.4f, 14, 0, "1"),
            ("Passport booth", AnchorKind.PassportBooth, 2.4f, 1.8f, 0, "1"), ("E-gate", AnchorKind.EGate, 1.6f, 1.8f, 0, "2"), ("Customs bench", AnchorKind.CustomsBench, 2.4f, 0.8f, 0, null),
            ("Ticket desk", AnchorKind.TicketDesk, 2.2f, 0.8f, 0, "1"), ("Car rental desk", AnchorKind.RentalDesk, 2.2f, 0.8f, 0, "1"), ("Information desk", AnchorKind.InfoDesk, 3.6f, 1.6f, 0, null),
            ("Trolleys", AnchorKind.Trolleys, 4, 1, 0, null), ("Board, blank", AnchorKind.Board, 4, 0.2f, 0.4f, "departures"), ("Sign, blank", AnchorKind.Sign, 3, 0.1f, 0.4f, "exit"),
            ("Barrier", AnchorKind.Sign, 2, 0.3f, 0, "barrier"), ("Loudspeaker", AnchorKind.Speaker, 0.3f, 0.3f, 0.1f, null),
            ("Cabin to another building", AnchorKind.Shuttle, TerminalNorms.Station, TerminalNorms.Station, 0, null),
        ];
        foreach (var (label, kind, w, d, y, name) in all)
            yield return (label, () =>
            {
                var (s, glass, steps) = (new Scratch(), new Scratch(), new List<TerminalSteps>());
                Fitting(s, glass, steps, kind, w, d, y, 0, name);
                var node = new Node3D();
                node.AddChild(new MeshInstance3D { Mesh = Shown(s.V, s.C) });
                foreach (var t in steps) node.AddChild(new MeshInstance3D { Mesh = Shown(t.Mesh.Vertices, t.Mesh.Colors) });
                if (glass.V.Count > 0) node.AddChild(new MeshInstance3D { Mesh = InteriorNode.BuildMesh(new MeshData(glass.V.ToArray(), glass.C.ToArray(), []), TerminalGlass()) });
                return node;
            });
        yield return ("Lift cabin", () =>
        {
            var (cabin, glass, leaf) = TerminalLift(2.4f, 2.4f);
            var node = new Node3D();
            node.AddChild(new MeshInstance3D { Mesh = Shown(cabin.Vertices, cabin.Colors) });
            node.AddChild(new MeshInstance3D { Mesh = InteriorNode.BuildMesh(glass, TerminalGlass()) });
            foreach (int side in new[] { -1, 1 }) node.AddChild(new MeshInstance3D { Mesh = Shown(leaf.Vertices, leaf.Colors), Position = new Vector3(side * 0.4f, 0, 0.14f), Scale = new Vector3(side, 1, 1) });
            return node;
        });
        foreach (var (label, kind, run, rise) in new[] { ("Escalator", TermLink.EscalatorUp, TerminalNorms.EscalatorRun(3.4f), 3.4f), ("Travelator", TermLink.Travelator, 14f, 0f), ("Stairs", TermLink.Stairs, TerminalNorms.EscalatorRun(3.4f), 3.4f) })
            yield return (label, () =>
            {
                var (s, glass, steps) = (new Scratch(), new Scratch(), new List<TerminalSteps>());
                Link(s, glass, [], steps, 0, 3, new TerminalLink(kind, 0, 1, 0, 0, Turn.None, kind == TermLink.Stairs ? TerminalNorms.StairsWidth : TerminalNorms.EscalatorWidth, run, rise, false));
                var node = new Node3D();
                node.AddChild(new MeshInstance3D { Mesh = Shown(s.V, s.C) });
                foreach (var t in steps) node.AddChild(new MeshInstance3D { Mesh = Shown(t.Mesh.Vertices, t.Mesh.Colors) });
                node.AddChild(new MeshInstance3D { Mesh = InteriorNode.BuildMesh(new MeshData(glass.V.ToArray(), glass.C.ToArray(), []), TerminalGlass()) });
                return node;
            });
    }
}
