using Godot;
using UnitSport.Airports.Bridges;
using UnitSport.Core;

namespace UnitSport.Interiors;

/// <summary>
/// A terminal's jet bridges (#424), a mesh for each part that moves by itself: the outside, which the sun lights, what is seen from
/// within, lit by its own lamps, and the panes. In the frames of <see cref="BridgeParts"/>; what is solid is <see cref="BridgeSolids"/>.
/// </summary>
public static partial class InteriorMeshBuilder
{
    public sealed record BridgeMesh(MeshData Outside, MeshData Inside, MeshData Glass);

    private static readonly Color BridgePanel = C(0.64f, 0.67f, 0.69f), BridgeRib = C(0.54f, 0.57f, 0.60f), BridgeSteel = C(0.42f, 0.45f, 0.48f), BridgeFloor = C(0.33f, 0.36f, 0.40f).As(HallSurface.Rubber),
        BridgeHood = C(0.13f, 0.14f, 0.16f), BridgeWall = C(0.88f, 0.88f, 0.86f).As(HallSurface.Paint);

    /// <summary>Half a tunnel's inside, its outside, and how far its floor lies under the corridor's: each slides in the next.</summary>
    public static float TunnelIn(int i) => BridgeSize.Walk + 0.02f + 0.12f * i;
    public static float TunnelOut(int i) => TunnelIn(i) + 0.08f;
    private static float TunnelFloor(int i) => -0.012f - 0.02f * i;
    private static float TunnelTop(int i) => BridgeSize.Room + 0.05f + 0.10f * i;

    /// <summary>Faces turned to where they are seen from: the outside's material hides backs.</summary>
    private sealed class BridgeScratch
    {
        public readonly Scratch Out = new(), In = new(), Glass = new();

        public void Skin(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 toward, Color col)
        {
            if ((b - a).Cross(c - a).Dot(toward) > 0) (b, d) = (d, b);
            // (the figures' material reads the alpha as a finish)
            Out.Quad(a, b, c, d, HallSurfaces.Bare(col), false);
        }

        public void Box(Transform3D at, Vector3 lo, Vector3 hi, Color col)
        {
            Vector3 P(int k) => at * new Vector3((k & 1) != 0 ? hi.X : lo.X, (k & 2) != 0 ? hi.Y : lo.Y, (k & 4) != 0 ? hi.Z : lo.Z);
            void Face(int a, int b, int c, int d, Vector3 n, float shade) => Skin(P(a), P(b), P(c), P(d), at.Basis * n, (col * shade) with { A = 1 });
            Face(0, 2, 6, 4, Vector3.Left, 0.88f);
            Face(1, 5, 7, 3, Vector3.Right, 0.88f);
            Face(0, 4, 5, 1, Vector3.Down, 0.65f);
            Face(2, 3, 7, 6, Vector3.Up, 1);
            Face(0, 1, 3, 2, Vector3.Forward, 0.82f);
            Face(4, 6, 7, 5, Vector3.Back, 0.82f);
        }

        public BridgeMesh Done()
        {
            static MeshData Data(Scratch s) => new(s.V.ToArray(), s.C.ToArray(), []);
            return new BridgeMesh(Data(Out), Data(In), Data(Glass));
        }
    }

    /// <summary>
    /// A piece of corridor, z along it: floor, walls with panes between their posts, ceiling with a line of light, handrails, and its skin.
    /// <paramref name="at"/> may be sheared (a flight's walls stay upright). <paramref name="left"/>, <paramref name="right"/>: whether that wall is there.
    /// </summary>
    private static void Passage(BridgeScratch s, Transform3D at, float z0, float z1, float half, float outer, float floor, float top, float windows, bool left = true, bool right = true, bool deck = true)
    {
        float len = z1 - z0, roof = top + 0.08f;
        if (len < 0.02f) return;
        const float under = -0.32f, sill = 0.95f, head = 1.95f;
        Vector3 P(float x, float y, float z) => at * new Vector3(x, y, z);
        var (r, u) = (at.Basis.X, at.Basis.Y);
        if (deck) s.In.Quad(P(-half, floor, z0), P(half, floor, z0), P(half, floor, z1), P(-half, floor, z1), BridgeFloor, false);
        s.In.Quad(P(-half, top, z0), P(half, top, z0), P(half, top, z1), P(-half, top, z1), TermCeiling, false);
        s.In.Quad(P(-0.12f, top - 0.012f, z0 + 0.1f), P(0.12f, top - 0.012f, z0 + 0.1f), P(0.12f, top - 0.012f, z1 - 0.1f), P(-0.12f, top - 0.012f, z1 - 0.1f), LampGlow, false);
        s.Skin(P(-outer, roof, z0), P(outer, roof, z0), P(outer, roof, z1), P(-outer, roof, z1), u, ShellRoof.Dim(1.15f));
        s.Skin(P(-outer, under, z0), P(outer, under, z0), P(outer, under, z1), P(-outer, under, z1), -u, BridgeSteel.Dim(0.7f));
        // the panes: as many as fit with a metre of wall between them
        int n = windows > 0 ? (int)MathF.Floor((len - 0.8f) / (windows + 0.8f)) : 0;
        float gap = n > 0 ? (len - n * windows) / (n + 1) : len;
        foreach (int side in new[] { -1, 1 })
        {
            if (!(side < 0 ? left : right)) continue;
            float x = side * half, o = side * outer;
            void Inner(float a, float b, float ya, float yb) => s.In.Quad(P(x, ya, a), P(x, ya, b), P(x, yb, b), P(x, yb, a), BridgeWall, false);
            void Outer(float a, float b, float ya, float yb, Color col) => s.Skin(P(o, ya, a), P(o, ya, b), P(o, yb, b), P(o, yb, a), r * side, col);
            void Both(float a, float b, float ya, float yb) { Inner(a, b, ya, yb); Outer(a, b, ya, yb, BridgePanel); }
            Inner(z0, z1, floor, sill);
            Outer(z0, z1, under, 0.05f, BridgeSteel);
            Outer(z0, z1, 0.05f, 0.35f, BridgeRib);
            Outer(z0, z1, 0.35f, sill, BridgePanel);
            Inner(z0, z1, head, top);
            Outer(z0, z1, head, roof, BridgePanel);
            for (int i = 0; i <= n; i++)
            {
                float a = z0 + i * (gap + windows), b = a + gap;
                Both(a, b, sill, head);
                if (i == n) break;
                float c = b + windows;
                s.Glass.Quad(P((x + o) / 2, sill, b), P((x + o) / 2, sill, c), P((x + o) / 2, head, c), P((x + o) / 2, head, b), PaneTint, false);
                s.In.Quad(P(x, sill, b), P(o, sill, b), P(o, sill, c), P(x, sill, c), TermFrame, false);
                s.In.Quad(P(x, head, b), P(o, head, b), P(o, head, c), P(x, head, c), TermFrame, false);
                foreach (float z in new[] { b, c }) s.In.Quad(P(x, sill, z), P(o, sill, z), P(o, head, z), P(x, head, z), TermFrame, false);
            }
            // the handrail stands where the corridor ends, whatever the tunnel's width
            float h = side * (BridgeSize.Walk - 0.02f);
            Rod(s.In, P(h, 0.95f, z0 + 0.02f), P(h, 0.95f, z1 - 0.02f), 0.025f, TermMetal);
            Rod(s.In, P(h, 0.12f, z0 + 0.02f), P(h, 0.12f, z1 - 0.02f), 0.02f, TermFrame);
        }
    }

    /// <summary>A frame round a corridor's cross-section, z0..z1: from its inside half to its outside, its under side to its top.</summary>
    private static void Portal(BridgeScratch s, Transform3D at, float z0, float z1, float half, float outer, float inTop, float outTop, float under, Color col)
    {
        // (it stands a little into the corridor: its faces would share the walls')
        (half, inTop) = (half - 0.014f, inTop - 0.014f);
        s.Box(at, new(-outer, under, z0), new(-half, outTop, z1), col);
        s.Box(at, new(half, under, z0), new(outer, outTop, z1), col);
        s.Box(at, new(-half, inTop, z0), new(half, outTop, z1), col);
        s.Box(at, new(-half, under, z0), new(half, -0.09f, z1), col);
    }

    public static BridgeMesh BridgeTunnel(int i, int of, float length)
    {
        var s = new BridgeScratch();
        float half = TunnelIn(i), outer = TunnelOut(i), floor = TunnelFloor(i), top = TunnelTop(i);
        Passage(s, Transform3D.Identity, 0, length, half, outer, floor, top, 1.7f);
        // ribs, and a rim at each end; the inner one closes the gap to the tunnel that slides in it
        for (float z = 0.6f; z < length - 0.3f; z += 1.25f)
            foreach (int side in new[] { -1, 1 })
            {
                s.Box(Transform3D.Identity, new(Math.Min(side * outer, side * (outer + 0.02f)), 0.06f, z), new(Math.Max(side * outer, side * (outer + 0.02f)), 0.9f, z + 0.07f), BridgeRib);
            }
        float inner = i > 0 ? TunnelOut(i - 1) + 0.026f : half + 0.03f, innerTop = i > 0 ? TunnelTop(i - 1) + 0.092f : top;
        Portal(s, Transform3D.Identity, -0.05f, 0.04f, inner, outer + 0.03f, innerTop, top + 0.11f, -0.36f, BridgeSteel);
        if (i < of - 1)
        {
            // a rubber lip down onto the next one's floor
            s.In.Quad(new(-half, floor, length), new(half, floor, length), new(half, TunnelFloor(i + 1) + 0.002f, length + 0.14f), new(-half, TunnelFloor(i + 1) + 0.002f, length + 0.14f), TermYellow.Dim(0.8f), false);
            foreach (int side in new[] { -1, 1 }) s.In.Quad(new(side * half, floor, length), new(side * outer, floor, length), new(side * outer, top, length), new(side * half, top, length), TermFrame, false);
            s.In.Quad(new(-outer, top, length), new(outer, top, length), new(outer, top + 0.08f, length), new(-outer, top + 0.08f, length), TermFrame, false);
        }
        return s.Done();
    }

    private const int DrumSides = 32;
    private const float DrumOut = BridgeSize.Drum + 0.22f;

    /// <summary>A round room without its wall: the same however the tunnel turns. The rotunda stands on a pillar; the cab has its front.</summary>
    public static BridgeMesh BridgeRoom()
    {
        var s = new BridgeScratch();
        const float top = BridgeSize.Room + 0.04f, roof = BridgeSize.Room + 0.5f, under = -0.42f;
        static Vector3 R(float r, float y, int i) => new(r * MathF.Sin(MathF.Tau * i / DrumSides), y, r * MathF.Cos(MathF.Tau * i / DrumSides));
        for (int i = 0; i < DrumSides; i++)
        {
            void Disc(Scratch t, float r, float y, Color col) => t.Tri(new(0, y, 0), R(r, y, i), R(r, y, i + 1), col, false);
            Disc(s.In, BridgeSize.Drum + 0.05f, 0, BridgeFloor.Dim(0.92f));
            Disc(s.In, BridgeSize.Drum + 0.05f, top, TermCeiling);
            Disc(s.In, 0.55f, top - 0.012f, LampGlow);
            var out1 = (R(1, 0, i) + R(1, 0, i + 1)) / 2;
            void Up(float r, float y, bool up, Color col) => s.Skin(new(0, y, 0), R(r, y, i), R(r, y, i + 1), R(r, y, i + 1), up ? Vector3.Up : Vector3.Down, col);
            Up(DrumOut, roof, true, ShellRoof.Dim(1.15f));
            Up(DrumOut, under, false, BridgeSteel.Dim(0.7f));
            s.Skin(R(DrumOut, top - 0.02f, i), R(DrumOut, top - 0.02f, i + 1), R(DrumOut, roof, i + 1), R(DrumOut, roof, i), out1, BridgePanel);
            s.Skin(R(DrumOut, under, i), R(DrumOut, under, i + 1), R(DrumOut, -0.075f, i + 1), R(DrumOut, -0.075f, i), out1, BridgeSteel);
            s.Skin(R(BridgeSize.Drum - 0.05f, top - 0.02f, i), R(DrumOut, top - 0.02f, i), R(DrumOut, top - 0.02f, i + 1), R(BridgeSize.Drum - 0.05f, top - 0.02f, i + 1), Vector3.Down, BridgeSteel);
            s.Skin(R(BridgeSize.Drum - 0.05f, -0.075f, i), R(DrumOut, -0.075f, i), R(DrumOut, -0.075f, i + 1), R(BridgeSize.Drum - 0.05f, -0.075f, i + 1), Vector3.Up, BridgeSteel);
        }
        return s.Done();
    }

    /// <summary>One strip of a round room's curtain, ahead of its middle: its outside and its inside.</summary>
    public static (MeshData Outside, MeshData Inside) BridgeStrip()
    {
        var s = new BridgeScratch();
        const float r = BridgeSize.Drum + 0.05f, y0 = -0.09f, y1 = BridgeSize.Room + 0.05f;
        float w = r * MathF.Tan(MathF.PI / BridgeSolids.Strips);
        // each a little hollow: the curtain reads as slats
        s.Skin(new(-w, y0, r), new(0, y0, r + 0.025f), new(0, y1, r + 0.025f), new(-w, y1, r), Vector3.Back, BridgePanel);
        s.Skin(new(0, y0, r + 0.025f), new(w, y0, r), new(w, y1, r), new(0, y1, r + 0.025f), Vector3.Back, BridgeRib);
        s.In.Quad(new(-w, y0, r - 0.01f), new(0, y0, r + 0.01f), new(0, y1, r + 0.01f), new(-w, y1, r - 0.01f), BridgeWall.Dim(0.94f), false);
        s.In.Quad(new(0, y0, r + 0.01f), new(w, y0, r - 0.01f), new(w, y1, r - 0.01f), new(0, y1, r + 0.01f), BridgeWall.Dim(0.86f), false);
        var m = s.Done();
        return (m.Outside, m.Inside);
    }

    /// <summary>The frame that turns with a round room's opening, z out through it, for a corridor of a half width inside and outside.</summary>
    public static BridgeMesh BridgeOpening(float half, float outer, float top)
    {
        var s = new BridgeScratch();
        float z0 = MathF.Sqrt(BridgeSize.Drum * BridgeSize.Drum - (outer + 0.1f) * (outer + 0.1f)) - 0.12f, z1 = DrumOut + 0.06f;
        Portal(s, Transform3D.Identity, z0, z1, half, outer + 0.1f, Math.Min(top, BridgeSize.Room + 0.01f), Math.Max(top + 0.14f, BridgeSize.Room + 0.2f), -0.4f, BridgeSteel.Dim(1.15f));
        foreach (int side in new[] { -1, 1 })
            Rod(s.In, new(side * (BridgeSize.Walk - 0.02f), 0.95f, z0 + 0.02f), new(side * (BridgeSize.Walk - 0.02f), 0.95f, z1 - 0.02f), 0.025f, TermMetal);
        return s.Done();
    }

    /// <summary>The cab before its round room: the front the shutter closes, the operator's desk and windows, a lamp under the roof's edge.</summary>
    public static BridgeMesh BridgeCab()
    {
        var s = new BridgeScratch();
        const float half = BridgeSize.Walk + 0.02f, outer = 1.12f, z0 = 1.45f, z1 = BridgeSize.Front, top = BridgeSize.Room + 0.02f;
        var at = Transform3D.Identity;
        Passage(s, at, z0, z1 - 0.1f, half, outer, -0.013f, top - 0.012f, 0);
        Portal(s, at, z1 - 0.1f, z1, half, outer + 0.08f, top, top + 0.3f, -0.36f, BridgeSteel);
        s.In.Quad(new(-half, -0.004f, z1 - 0.1f), new(half, -0.004f, z1 - 0.1f), new(half, -0.004f, z1), new(-half, -0.004f, z1), TermYellow.Dim(0.8f), false);
        // the desk, on the wall by the front, and the operator's window over it, dark from outside
        s.In.Quad(new(half - 0.012f, 1.05f, 1.85f), new(half - 0.012f, 1.05f, 2.25f), new(half - 0.012f, 1.4f, 2.25f), new(half - 0.012f, 1.4f, 1.85f), TermStep, false);
        s.In.Quad(new(half - 0.032f, 1.28f, 1.9f), new(half - 0.032f, 1.28f, 2.2f), new(half - 0.032f, 1.36f, 2.2f), new(half - 0.032f, 1.36f, 1.9f), new Color(0.35f, 0.9f, 0.5f, 0.35f), false);
        foreach (int side in new[] { -1, 1 })
            s.Skin(new(side * (outer + 0.02f), 1.15f, 1.75f), new(side * (outer + 0.02f), 1.15f, 2.2f), new(side * (outer + 0.02f), 1.9f, 2.2f), new(side * (outer + 0.02f), 1.9f, 1.75f), Vector3.Right * side, BlindTint);
        // stripes low on the front: a driver on the apron sees it
        for (int i = 0; i < 6; i++)
        {
            float a = -0.97f + i * 0.32f;
            s.Skin(new(a, -0.34f, z1 + 0.02f), new(a + 0.19f, -0.34f, z1 + 0.02f), new(a + 0.33f, -0.08f, z1 + 0.02f), new(a + 0.14f, -0.08f, z1 + 0.02f), Vector3.Back, TermYellow);
        }
        return s.Done();
    }

    /// <summary>The cab's roller shutter, hanging from its top (y 0) down: raised by scaling.</summary>
    public static BridgeMesh BridgeShutter()
    {
        var s = new BridgeScratch();
        const float half = BridgeSize.Walk + 0.015f, high = BridgeSize.Room;
        const int n = 12;
        for (int i = 0; i < n; i++)
        {
            float a = -high * (i + 1) / n, b = -high * i / n;
            var col = i % 2 == 0 ? BridgeRib : BridgeRib.Dim(0.88f);
            s.Skin(new(-half, a, 0.02f), new(half, a, 0.02f), new(half, b, 0.02f), new(-half, b, 0.02f), Vector3.Back, col);
            s.In.Quad(new(-half, a, 0), new(half, a, 0), new(half, b, 0), new(-half, b, 0), col, false);
        }
        return s.Done();
    }

    /// <summary>The flap to the sill, from its hinge out.</summary>
    public static BridgeMesh BridgeFlap()
    {
        var s = new BridgeScratch();
        const float w = BridgeSize.Walk - 0.03f, run = BridgeSize.Flap;
        s.Box(Transform3D.Identity, new(-w, -0.035f, 0), new(w, -0.013f, run), BridgeSteel.Dim(1.3f));
        s.Skin(new(-w, -0.001f, run - 0.06f), new(w, -0.001f, run - 0.06f), new(w, -0.001f, run - 0.01f), new(-w, -0.001f, run - 0.01f), Vector3.Up, TermYellow);
        return s.Done();
    }

    /// <summary>How far the hood's edge has to come from the cab's front at a height to lie on a round fuselage at its door.</summary>
    private static float HoodAt(float y)
    {
        const float r = 1.975f, middle = 0.6f, gap = BridgeSize.Flap - BridgeSize.FlapOver;
        float d = Math.Clamp(y - middle, -1.2f, 1.7f);
        return gap + r - MathF.Sqrt(r * r - d * d) + 0.04f;
    }

    /// <summary>The hood, folds of rubber round three sides, spread: drawn back by scaling its z.</summary>
    public static BridgeMesh BridgeHoodMesh()
    {
        var s = new BridgeScratch();
        const float half = 1.0f, thick = 0.12f, top = BridgeSize.Room + 0.12f, low = -0.3f;
        const int folds = 5, up = 6;
        // the section as a line round: up one side, across, down the other
        var line = new List<(Vector2 In, Vector2 Way)>();
        for (int i = 0; i <= up; i++) line.Add((new(-half, Mathf.Lerp(low, top, (float)i / up)), i == up ? new Vector2(-1, 1) : new(-1, 0)));
        for (int i = 0; i <= up; i++) line.Add((new(half, Mathf.Lerp(top, low, (float)i / up)), i == 0 ? new Vector2(1, 1) : new(1, 0)));
        for (int k = 0; k + 1 < line.Count; k++)
            for (int f = 0; f < folds * 2; f++)
            {
                Vector3 Q(int at, int fold, bool inside)
                {
                    var (p, way) = line[at];
                    var q = p + way * ((inside ? 0.05f : thick) + (fold % 2 == 0 ? 0 : inside ? -0.05f : 0.05f));
                    return new Vector3(q.X, q.Y, HoodAt(p.Y) * fold / (folds * 2));
                }
                var col = f % 2 == 0 ? BridgeHood : BridgeHood.Dim(1.5f);
                var middle = (line[k].Way + line[k + 1].Way) / 2;
                s.Skin(Q(k, f, false), Q(k + 1, f, false), Q(k + 1, f + 1, false), Q(k, f + 1, false), new(middle.X, middle.Y, 0), col);
                s.In.Quad(Q(k, f, true), Q(k + 1, f, true), Q(k + 1, f + 1, true), Q(k, f + 1, true), col.Dim(1.2f), false);
                if (f == folds * 2 - 1) s.Skin(Q(k, f + 1, true), Q(k + 1, f + 1, true), Q(k + 1, f + 1, false), Q(k, f + 1, false), Vector3.Back, BridgeHood.Dim(0.8f));
            }
        return s.Done();
    }

    /// <summary>The posts' sleeves under the last tunnel, from its underside (y 0) down.</summary>
    public static BridgeMesh BridgeSleeves()
    {
        var s = new BridgeScratch();
        s.Box(Transform3D.Identity, new(-1.15f, -0.16f, -0.3f), new(1.15f, 0.12f, 0.3f), BridgeSteel);
        foreach (int side in new[] { -1, 1 }) s.Box(new Transform3D(Basis.Identity, new(side * 0.85f, 0, 0)), new(-0.2f, -1.25f, -0.2f), new(0.2f, -0.1f, 0.2f), BridgePanel);
        return s.Done();
    }

    /// <summary>Both posts, a metre high from the bogie: stretched by scaling.</summary>
    public static BridgeMesh BridgeLegs()
    {
        var s = new BridgeScratch();
        foreach (int side in new[] { -1, 1 }) s.Box(new Transform3D(Basis.Identity, new(side * 0.85f, 0, 0)), new(-0.14f, 0, -0.14f), new(0.14f, 1, 0.14f), BridgeSteel.Dim(1.25f));
        return s.Done();
    }

    /// <summary>The bogie on the apron: two pairs of wheels that roll along z.</summary>
    public static BridgeMesh BridgeBogie()
    {
        var s = new BridgeScratch();
        s.Box(Transform3D.Identity, new(-1.1f, 0.42f, -0.22f), new(1.1f, 0.72f, 0.22f), TermYellow.Dim(0.9f));
        const int n = 14;
        const float r = 0.42f;
        foreach (float x in new[] { -1.0f, -0.62f, 0.62f, 1.0f })
            for (int i = 0; i < n; i++)
            {
                Vector3 W(float dx, float rr, int k) => new(x + dx, r + rr * MathF.Cos(MathF.Tau * k / n), rr * MathF.Sin(MathF.Tau * k / n));
                var way = (W(0, 1, i) + W(0, 1, i + 1)) / 2 - W(0, 0, 0);
                s.Skin(W(-0.14f, r, i), W(0.14f, r, i), W(0.14f, r, i + 1), W(-0.14f, r, i + 1), way, TermRubber);
                foreach (int e in new[] { -1, 1 })
                {
                    s.Skin(W(e * 0.14f, 0.2f, i), W(e * 0.14f, r, i), W(e * 0.14f, r, i + 1), W(e * 0.14f, 0.2f, i + 1), Vector3.Right * e, TermRubber.Dim(1.4f));
                    s.Skin(W(e * 0.15f, 0, i), W(e * 0.15f, 0.2f, i), W(e * 0.15f, 0.2f, i + 1), W(e * 0.15f, 0.2f, i + 1), Vector3.Right * e, TermMetal);
                }
            }
        return s.Done();
    }

    /// <summary>The fixed link in the building's frame: the housing of the gate's door, the way to the rotunda, its pillars.</summary>
    public static BridgeMesh BridgeLink(BridgePlan p)
    {
        var s = new BridgeScratch();
        const float half = BridgeSize.Walk + 0.02f, outer = half + 0.08f, top = BridgeSize.Room + 0.05f, floor = -0.013f, thick = outer - half;
        var door = BridgeParts.Level(p.DoorAt, p.DoorY, p.DoorOut);
        // the leaves slide aside in here: a box on the wall, open in the middle
        Portal(s, door, 0.0f, 0.26f, half, 1.78f, BridgeSize.Room + 0.02f, BridgeSize.Room + 0.38f, -0.36f, BridgePanel);
        s.In.Quad(door * new Vector3(-half, 0.002f, 0), door * new Vector3(half, 0.002f, 0), door * new Vector3(half, 0.002f, 0.26f), door * new Vector3(-half, 0.002f, 0.26f), TermMetal, false);
        if (p.Turn == 0) Passage(s, door, 0.26f, BridgeSize.Landing, half, outer, floor, top, 0);
        else
        {
            bool right = new Vector2(door.Basis.X.X, door.Basis.X.Z).Dot(p.LinkOut) > 0;
            float end = p.Off + half, open = p.Off - half;
            Passage(s, door, 0.26f, open, half, outer, floor, top, 1.2f);
            // round the corner: the far wall, the wall opposite, and the roof over both
            Passage(s, door, open, end, half, outer, floor, top, 0, left: right, right: !right);
            Vector3 P(float x, float y, float z) => door * new Vector3(x, y, z);
            float a = -outer, b = outer, z = end + thick;
            s.In.Quad(P(-half, floor, end), P(half, floor, end), P(half, top, end), P(-half, top, end), BridgeWall, false);
            var way = door.Basis.Z;
            s.Skin(P(a, -0.32f, z), P(b, -0.32f, z), P(b, 0.05f, z), P(a, 0.05f, z), way, BridgeSteel);
            s.Skin(P(a, 0.05f, z), P(b, 0.05f, z), P(b, top + 0.08f, z), P(a, top + 0.08f, z), way, BridgePanel);
            s.Skin(P(a, top + 0.08f, end), P(b, top + 0.08f, end), P(b, top + 0.08f, z), P(a, top + 0.08f, z), Vector3.Up, ShellRoof.Dim(1.15f));
            s.Skin(P(a, -0.32f, end), P(b, -0.32f, end), P(b, -0.32f, z), P(a, -0.32f, z), Vector3.Down, BridgeSteel.Dim(0.7f));
            float o = right ? -outer : outer;
            s.Skin(P(o, -0.32f, end), P(o, -0.32f, z), P(o, top + 0.08f, z), P(o, top + 0.08f, end), door.Basis.X * MathF.Sign(o), BridgePanel);
        }
        var flight = BridgeParts.Level(p.FlightAt, p.DoorY, p.LinkOut);
        if (p.Run > 0.01f)
        {
            // walls that stand upright along the slope
            var sheared = new Transform3D(new Basis(flight.Basis.X, Vector3.Up, flight.Basis.Z + Vector3.Up * (p.Rise / p.Run)), flight.Origin);
            Passage(s, sheared, 0, p.Run, half, p.Turn == 0 ? outer : outer + 0.012f, floor, top, p.HasSteps ? 0 : 1.7f, deck: !p.HasSteps);
            if (p.HasSteps)
            {
                int n = Math.Max(2, (int)MathF.Round(MathF.Abs(p.Rise) / 0.165f));
                float run = p.Run / n, rise = p.Rise / n;
                for (int i = 0; i < n; i++)
                {
                    // the treads' middles lie on the slope one walks on
                    float y = rise * (i + 0.5f), z = run * i;
                    Vector3 F(float x, float yy, float zz) => flight * new Vector3(x, yy, zz);
                    // the yellow edge is a strip of the step itself, the tread begins behind it: one over the other flickers
                    const float strip = 0.04f;
                    float edge = rise > 0 ? z : z + run - strip, tread = rise > 0 ? z + strip : z;
                    s.In.Quad(F(-half, y, tread), F(half, y, tread), F(half, y, tread + run - strip), F(-half, y, tread + run - strip), BridgeFloor.Dim(i % 2 == 0 ? 1 : 0.94f), false);
                    s.In.Quad(F(-half, y, edge), F(half, y, edge), F(half, y, edge + strip), F(-half, y, edge + strip), TermYellow.Dim(0.8f), false);
                    s.In.Quad(F(-half, y - rise, z), F(half, y - rise, z), F(half, y, z), F(-half, y, z), BridgeFloor.Dim(0.7f), false);
                }
                s.In.Quad(flight * new Vector3(-half, p.Rise - rise / 2, p.Run), flight * new Vector3(half, p.Rise - rise / 2, p.Run), flight * new Vector3(half, p.Rise, p.Run), flight * new Vector3(-half, p.Rise, p.Run), BridgeFloor.Dim(0.7f), false);
            }
        }
        var level = BridgeParts.Level(p.FlightAt + p.LinkOut * p.Run, p.RotundaY, p.LinkOut);
        Passage(s, level, 0, p.Level + 0.02f, half, outer, floor, top, 1.7f);
        // the rotunda's pillar and its foot, and one under a long link
        void Pillar(Vector2 at, float up, float r)
        {
            var f = BridgeParts.Level(at, 0, p.LinkOut);
            s.Box(f, new(-r, p.Ground - 0.3f, -r), new(r, up, r), BridgePanel);
            s.Box(f, new(-r - 0.25f, p.Ground - 0.4f, -r - 0.25f), new(r + 0.25f, p.Ground + 0.25f, r + 0.25f), BridgeSteel);
        }
        if (!p.Ends) Pillar(p.Rotunda, p.RotundaY - 0.42f, 0.38f);
        float all = p.Run + p.Level;
        if (all > 7) Pillar(p.FlightAt + p.LinkOut * (all / 2), BridgeParts.FlightY(p, all / 2) - 0.32f, 0.2f);
        return s.Done();
    }

    /// <summary>One leaf of the gate's door to a bridge, from its shut edge at x 0 outward: glass in a frame.</summary>
    public static BridgeMesh BridgeGateLeaf(float w = GateLeaf, float tall = BridgeSize.Room + 0.03f)
    {
        var s = new BridgeScratch();
        const float t = 0.02f;
        float h = tall;
        void Bar(float x0, float y0, float x1, float y1) => s.Box(Transform3D.Identity, new(x0, y0, -t), new(x1, y1, t), TermFrame.Dim(1.3f));
        Bar(0.004f, 0.01f, 0.06f, h);
        Bar(w - 0.06f, 0.01f, w, h);
        Bar(0.06f, 0.01f, w - 0.06f, 0.14f);
        Bar(0.06f, h - 0.1f, w - 0.06f, h);
        Bar(0.06f, 1.0f, w - 0.06f, 1.06f);
        s.Glass.Quad(new(0.06f, 0.14f, 0), new(w - 0.06f, 0.14f, 0), new(w - 0.06f, h - 0.1f, 0), new(0.06f, h - 0.1f, 0), PaneTint, false);
        return s.Done();
    }

    /// <summary>A gate door's leaf, m wide.</summary>
    public const float GateLeaf = 0.86f;

    /// <summary>The bridges as they wait and as they stand at a door: a level one straight out, one with steps up round a corner. And a gate's stairs to the apron.</summary>
    [Showcase("Airport")]
    private static IEnumerable<(string Name, Func<Node3D> Make)> JetBridges()
    {
        foreach (var (name, plan) in new[] { ("Jet bridge", Airports.Terminal.JetBridge.Example(false)), ("Jet bridge, along the wall", Airports.Terminal.JetBridge.Example(true)) })
            foreach (bool docked in new[] { false, true })
                yield return ($"{name}, {(docked ? "docked" : "waiting")}", () => Airports.Terminal.JetBridge.Shown(plan, docked));
        yield return ("Gate stairs", Airports.Terminal.GateStairs.Shown);
    }
}
