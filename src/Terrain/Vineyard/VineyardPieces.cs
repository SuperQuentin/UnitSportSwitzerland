using Godot;
using UnitSport.Terrain.Village;

namespace UnitSport.Terrain.Vineyard;

/// <summary>
/// What a vineyard is drawn of (#2530): the terrace walls and the path steps into a tile's prop mesh (tile-local, absolute heights,
/// through <see cref="VillagePieces.Geo"/>), and the vine row module, one shared mesh the rows' MultiMeshes instance.
/// </summary>
public static partial class VineyardPieces
{
    private static Color C(float r, float g, float b) => new Color(r, g, b).SrgbToLinear() with { A = 0f };
    private static Color Shade(Color c, float k) => new(c.R * k, c.G * k, c.B * k, 0f);

    /// <summary>Lavaux's pale limestone and molasse; the Valais' grey schist.</summary>
    private static readonly Color StoneVaud = C(0.60f, 0.57f, 0.50f), StoneValais = C(0.52f, 0.49f, 0.45f);
    private static readonly Color Coping = C(0.68f, 0.66f, 0.62f), Concrete = C(0.72f, 0.71f, 0.67f);
    /// <summary>The top behind the coping: the next terrace's earth, close to the ground's vineyard tone.</summary>
    private static readonly Color Tread = C(0.50f, 0.52f, 0.28f);
    private static readonly Color Leaf = C(0.25f, 0.44f, 0.14f), Bark = C(0.36f, 0.27f, 0.19f), Stake = C(0.50f, 0.40f, 0.28f);
    /// <summary>The canopy's foot over the ground, m.</summary>
    private const float Foot = 0.42f;

    /// <summary>The face goes this far under the foot, so it meets the ground whatever the lattice does between its points.</summary>
    public const float Sink = 0.3f;
    /// <summary>The coping along the top's front, m; the top behind it is earth.</summary>
    public const float CopingM = 0.45f;
    private const float CapLift = 0.05f;

    /// <summary>
    /// A terrace wall: its face on the front line, from under the foot to the top, joints dark with the stones laid over them in
    /// courses following the wall; the top from the face back to the upper terrace, a stone coping then earth; the ends closed.
    /// Collided as its face and its top, so a walker or a car meets the wall and stands on the terrace above it.
    /// </summary>
    /// <param name="body">The face, the top and the ends (drawn far, and collided).</param>
    /// <param name="stones">The stones over the face (drawn near only).</param>
    public static void Wall(VillagePieces.Geo g, TerraceWall w, bool valais, bool body = true, bool stones = true)
    {
        var stone = valais ? StoneValais : StoneVaud;
        // the face's own colour: the joints' near, and the whole wall's from afar, where the stones are not drawn
        var joint = Shade(stone, 0.62f);
        int n = w.Count;
        for (int i = 0; i + 1 < n; i++)
        {
            Vector2 f0 = w.Front[i], f1 = w.Front[i + 1], k0 = w.Back[i], k1 = w.Back[i + 1];
            float b0 = w.Foot[i] - Sink, b1 = w.Foot[i + 1] - Sink, t0 = w.Top[i], t1 = w.Top[i + 1];
            var out0 = (f0 - k0).Normalized();
            var out1 = (f1 - k1).Normalized();
            Vector3 P(Vector2 p, float y) => new(p.X, y, p.Y);
            if (body)
            {
            // the face
            g.Quad(P(f0, b0), P(f1, b1), P(f1, t1), P(f0, t0), joint);
            if (g.Collision) Face(g, P(f0, b0), P(f1, b1), P(f1, t1 + CapLift), P(f0, t0 + CapLift));
            // the top: the coping, then the earth back to the upper terrace
            var c0 = f0 - out0 * Math.Min(CopingM, f0.DistanceTo(k0) * 0.6f);
            var c1 = f1 - out1 * Math.Min(CopingM, f1.DistanceTo(k1) * 0.6f);
            g.Quad(P(f0, t0 + CapLift), P(f1, t1 + CapLift), P(c1, t1 + CapLift), P(c0, t0 + CapLift), Coping);
            g.Quad(P(c0, t0 + CapLift), P(c1, t1 + CapLift), P(k1, t1 + CapLift), P(k0, t0 + CapLift), Tread);
            g.Quad(P(f0, t0), P(f1, t1), P(f1, t1 + CapLift), P(f0, t0 + CapLift), Shade(Coping, 0.8f));
            if (g.Collision) Face(g, P(f0, t0 + CapLift), P(f1, t1 + CapLift), P(k1, t1 + CapLift), P(k0, t0 + CapLift));
            }
            if (!g.Mesh || !stones) continue;
            // the stones: courses about 0.4 m, stones 0.5-0.9 m, staggered, 2 cm proud of the face
            float len = f0.DistanceTo(f1);
            if (len < 0.2f) continue;
            float tall = ((t0 - b0) + (t1 - b1)) * 0.5f;
            int courses = Math.Max(1, (int)MathF.Round(tall / 0.42f));
            var proud0 = out0 * 0.02f;
            var proud1 = out1 * 0.02f;
            int salt = (int)(f0.X * 7.3f) * 31 + (int)(f0.Y * 5.1f);
            for (int course = 0; course < courses; course++)
            {
                float v0 = (course + 0.06f) / courses, v1 = (course + 0.94f) / courses;
                float x = (course & 1) == 0 ? 0f : 0.3f;
                for (int k = 0; x < len - 0.1f; k++)
                {
                    int r = (k * 7 + course * 5 + salt) & 0x7fffffff;
                    float sw = 0.5f + (r % 5) * 0.1f;
                    float x1 = Math.Min(x + sw, len - 0.03f);
                    float u0 = x / len, u1 = x1 / len;
                    Vector3 At(float u, float v)
                    {
                        var p = f0.Lerp(f1, u) + proud0.Lerp(proud1, u);
                        float bot = Mathf.Lerp(b0, b1, u), top = Mathf.Lerp(t0, t1, u);
                        return new Vector3(p.X, Mathf.Lerp(bot, top, v), p.Y);
                    }
                    g.Quad(At(u0, v0), At(u1, v0), At(u1, v1), At(u0, v1), Shade(stone, 0.74f + (r % 4) * 0.08f));
                    x = x1 + 0.04f;
                }
            }
        }
        // the ends: the riser's ramp under the top, seen from the side
        if (body)
        foreach (int i in (ReadOnlySpan<int>)[0, n - 1])
        {
            var f = w.Front[i];
            var k = w.Back[i];
            g.Tri(new Vector3(f.X, w.Foot[i] - Sink, f.Y), new Vector3(f.X, w.Top[i] + CapLift, f.Y), new Vector3(k.X, w.Top[i] + CapLift, k.Y),
                Shade(stone, 0.6f));
        }
    }

    private static void Face(VillagePieces.Geo g, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        g.Faces.Add(a); g.Faces.Add(b); g.Faces.Add(c);
        g.Faces.Add(a); g.Faces.Add(c); g.Faces.Add(d);
    }

    /// <summary>Concrete steps up a steep path's stretch (not collided: the path's ramp under them is).</summary>
    public static void Steps(VillagePieces.Geo g, VineSteps s)
    {
        if (!g.Mesh) return;
        int n = Math.Clamp((int)MathF.Round(s.Length / 0.32f), 1, 64);
        float run = s.Length / n, step = s.Rise / n;
        var right = new Vector2(-s.Up.Y, s.Up.X) * (s.Width * 0.5f);
        var foot = s.At - s.Up * (s.Length * 0.5f);
        Vector3 P(Vector2 p, float y) => new(p.X, s.Y + y, p.Y);
        for (int k = 0; k < n; k++)
        {
            var a = foot + s.Up * (k * run);
            var b = a + s.Up * run;
            float top = (k + 1) * step, low = k * step - 0.06f;
            var col = (k & 1) == 0 ? Concrete : Shade(Concrete, 1.05f);
            g.Quad(P(a - right, top), P(a + right, top), P(b + right, top), P(b - right, top), Shade(col, 1.1f));
            g.Quad(P(a - right, low), P(a + right, low), P(a + right, top), P(a - right, top), Shade(col, 0.72f));
            // the sides, over the ramp
            g.Quad(P(a - right, low), P(b - right, top - 0.06f), P(b - right, top), P(a - right, top), Shade(col, 0.85f));
            g.Quad(P(a + right, low), P(b + right, top - 0.06f), P(b + right, top), P(a + right, top), Shade(col, 0.85f));
        }
    }

    // ---- the vine row module -----------------------------------------------------------------------------------------------------

    /// <summary>
    /// The vine row module's geometry: <see cref="VineyardPlan.ModulePlants"/> plants trained on wires along +X from 0 to 1 (a unit
    /// length the instance scales to its row's), each on a short trunk beside its stake; their canopy one leafy hedge 0.42-1.32 m up,
    /// fuller and higher over each plant and pinched between them, varying a little in height, girth and green; metres in Y and Z.
    /// About 150 triangles.
    /// </summary>
    public static PierMeshBuilder.MeshData ModuleData()
    {
        var g = new VillagePieces.Geo { Collision = false };
        const float L = VineyardPlan.ModuleM;
        int plants = VineyardPlan.ModulePlants;
        float pitch = L / plants;
        // the canopy's profile, (z, y), round from its foot
        (float Z, float Y)[] profile = [(-0.09f, Foot), (-0.25f, 0.84f), (0f, 1.32f), (0.25f, 0.84f), (0.09f, Foot)];
        Vector3 U(float x, float y, float z) => new(x / L, y, z);
        // the rings along the hedge: each plant's middle full, the gaps between plants pinched
        int rings = plants * 2 + 1;
        var rx = new float[rings];
        var rh = new float[rings];
        var rw = new float[rings];
        var rc = new float[rings];
        for (int k = 0; k < rings; k++)
        {
            uint hsh = (uint)(k * 2654435761u) ^ 0x9e3779b9u;
            float j = (hsh & 255) / 255f, j2 = ((hsh >> 8) & 255) / 255f, j3 = ((hsh >> 16) & 255) / 255f;
            rx[k] = k * pitch * 0.5f;
            bool middle = (k & 1) == 1;
            rh[k] = middle ? 0.92f + j * 0.16f : 0.78f + j * 0.08f;
            rw[k] = middle ? 0.9f + j2 * 0.25f : 0.7f + j2 * 0.12f;
            rc[k] = 0.86f + j3 * 0.2f;
        }
        Vector3 Ring(int k, int p) => U(rx[k], Foot + (profile[p].Y - Foot) * rh[k], profile[p].Z * rw[k]);
        for (int k = 0; k + 1 < rings; k++)
        {
            var leaf = Shade(Leaf, (rc[k] + rc[k + 1]) * 0.5f);
            for (int p = 0; p + 1 < profile.Length; p++)
            {
                float y = (profile[p].Y + profile[p + 1].Y) * 0.5f;
                // lit from above: the top faces light, the underside dark
                float up = y > 1.0f ? 1.15f : 0.7f;
                g.Quad(Ring(k, p), Ring(k + 1, p), Ring(k + 1, p + 1), Ring(k, p + 1), Shade(leaf, up));
            }
        }
        // the hedge's ends
        foreach (int k in (ReadOnlySpan<int>)[0, rings - 1])
            for (int p = 1; p + 1 < profile.Length; p++)
                g.Tri(Ring(k, 0), Ring(k, p), Ring(k, p + 1), Shade(Leaf, 0.75f));
        // the trunks and stakes
        for (int p = 0; p < plants; p++)
        {
            float x = (p + 0.5f) * pitch;
            Post(g, x, 0.04f, Foot + 0.05f, Bark, U);
            Post(g, x + 0.14f, 0.03f, 1.45f, Stake, U);
        }
        return new PierMeshBuilder.MeshData(g.Vertices.ToArray(), g.Colors.ToArray(), g.Indices.ToArray());
    }

    /// <summary>A post as two crossed quads (the prop material draws both faces): four triangles where a box is eight.</summary>
    private static void Post(VillagePieces.Geo g, float x, float half, float height, Color col, Func<float, float, float, Vector3> u)
    {
        g.Quad(u(x - half, -0.15f, 0), u(x + half, -0.15f, 0), u(x + half, height, 0), u(x - half, height, 0), col);
        g.Quad(u(x, -0.15f, -half), u(x, -0.15f, half), u(x, height, half), u(x, height, -half), Shade(col, 0.8f));
    }
}
