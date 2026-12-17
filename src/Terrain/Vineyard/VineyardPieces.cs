using Godot;
using UnitSport.Terrain.Village;

namespace UnitSport.Terrain.Vineyard;

/// <summary>
/// What a vineyard is drawn of (#2530): the terrace walls and the path steps into a tile's prop mesh (tile-local, absolute heights,
/// through <see cref="VillagePieces.Geo"/>), and the vine row module, one shared mesh the rows' MultiMeshes instance.
/// </summary>
public static class VineyardPieces
{
    private static Color C(float r, float g, float b) => new Color(r, g, b).SrgbToLinear() with { A = 0f };
    private static Color Shade(Color c, float k) => new(c.R * k, c.G * k, c.B * k, 0f);

    /// <summary>Lavaux's pale limestone and molasse; the Valais' grey schist.</summary>
    private static readonly Color StoneVaud = C(0.70f, 0.66f, 0.57f), StoneValais = C(0.52f, 0.49f, 0.45f);
    private static readonly Color Coping = C(0.76f, 0.74f, 0.69f), Concrete = C(0.72f, 0.71f, 0.67f);
    /// <summary>The top behind the coping: the next terrace's earth, close to the ground's vineyard tone.</summary>
    private static readonly Color Tread = C(0.50f, 0.52f, 0.28f);
    private static readonly Color Leaf = C(0.30f, 0.52f, 0.17f), Bark = C(0.36f, 0.27f, 0.19f), Stake = C(0.56f, 0.51f, 0.44f);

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
    public static void Wall(VillagePieces.Geo g, TerraceWall w, bool valais)
    {
        var stone = valais ? StoneValais : StoneVaud;
        var joint = Shade(stone, 0.45f);
        int n = w.Count;
        for (int i = 0; i + 1 < n; i++)
        {
            Vector2 f0 = w.Front[i], f1 = w.Front[i + 1], k0 = w.Back[i], k1 = w.Back[i + 1];
            float b0 = w.Foot[i] - Sink, b1 = w.Foot[i + 1] - Sink, t0 = w.Top[i], t1 = w.Top[i + 1];
            var out0 = (f0 - k0).Normalized();
            var out1 = (f1 - k1).Normalized();
            Vector3 P(Vector2 p, float y) => new(p.X, y, p.Y);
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
            if (!g.Mesh) continue;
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
    /// length the instance scales to its row's), each on a short trunk beside its stake, its canopy a leafy hedge 0.55-1.45 m up;
    /// metres in Y and Z. Each plant varies a little in height, girth and green.
    /// </summary>
    public static PierMeshBuilder.MeshData ModuleData()
    {
        var g = new VillagePieces.Geo { Collision = false };
        const float L = VineyardPlan.ModuleM;
        int plants = VineyardPlan.ModulePlants;
        float pitch = L / plants;
        // the canopy's profile, (z, y), round from its foot
        (float Z, float Y)[] profile = [(-0.11f, 0.55f), (-0.29f, 0.88f), (-0.24f, 1.28f), (0f, 1.45f), (0.24f, 1.28f), (0.29f, 0.88f), (0.11f, 0.55f)];
        Vector3 U(float x, float y, float z) => new(x / L, y, z);
        for (int p = 0; p < plants; p++)
        {
            float x = (p + 0.5f) * pitch;
            uint hsh = (uint)(p * 2654435761u) ^ 0x9e3779b9u;
            float hk = 0.9f + (hsh & 255) / 255f * 0.2f, wk = 0.88f + ((hsh >> 8) & 255) / 255f * 0.24f, ck = 0.9f + ((hsh >> 16) & 255) / 255f * 0.18f;
            // the trunk and the stake
            Post(g, x, 0.035f, 0.62f, Bark, U);
            Post(g, x + 0.14f, 0.022f, 1.55f, Stake, U);
            // the canopy
            float x0 = x - pitch * 0.48f, x1 = x + pitch * 0.48f;
            var leaf = Shade(Leaf, ck);
            for (int k = 0; k + 1 < profile.Length; k++)
            {
                var (za, ya) = profile[k];
                var (zb, yb) = profile[k + 1];
                za *= wk; zb *= wk;
                ya = 0.55f + (ya - 0.55f) * hk;
                yb = 0.55f + (yb - 0.55f) * hk;
                // lit from above: the top faces light, the underside dark
                float up = (yb + ya) * 0.5f > 1.2f ? 1.18f : (ya < 0.6f || yb < 0.6f) ? 0.62f : 0.92f;
                g.Quad(U(x0, ya, za), U(x1, ya, za), U(x1, yb, zb), U(x0, yb, zb), Shade(leaf, up));
            }
            // the ends: a fan over the profile, closing the canopy where the plants meet
            foreach (float xe in (ReadOnlySpan<float>)[x0, x1])
                for (int k = 1; k + 1 < profile.Length; k++)
                {
                    Vector3 Q(int j) => U(xe, 0.55f + (profile[j].Y - 0.55f) * hk, profile[j].Z * wk);
                    g.Tri(Q(0), Q(k), Q(k + 1), Shade(leaf, 0.8f));
                }
        }
        return new PierMeshBuilder.MeshData(g.Vertices.ToArray(), g.Colors.ToArray(), g.Indices.ToArray());
    }

    private static void Post(VillagePieces.Geo g, float x, float half, float height, Color col, Func<float, float, float, Vector3> u)
    {
        ReadOnlySpan<(float X, float Z)> corners = [(-1, -1), (1, -1), (1, 1), (-1, 1)];
        for (int k = 0; k < 4; k++)
        {
            var (ax, az) = corners[k];
            var (bx, bz) = corners[(k + 1) % 4];
            g.Quad(u(x + ax * half, -0.15f, az * half), u(x + bx * half, -0.15f, bz * half), u(x + bx * half, height, bz * half),
                u(x + ax * half, height, az * half), Shade(col, k % 2 == 0 ? 1f : 0.8f));
        }
    }
}
