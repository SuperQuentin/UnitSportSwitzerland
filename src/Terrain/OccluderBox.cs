using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// The box a building hides things with (#553): the one that hides the most among those wholly inside the building (#2342).
/// Pure, Godot maths only.
///
/// <para>
/// It was the plan box of any building whose faces' area came to 85 % of it. A solid's floor counted with its roof there, so
/// buildings filling half their box passed, and the box stood in the open before their walls: the convention's hotel, of diagonal
/// wings, hid its own front door and the letters of its sign from 2.7 m before them.
/// </para>
/// </summary>
public static class OccluderBox
{
    /// <summary>
    /// How far inside its walls an occluder stands, m: never in front of anything standing against
    /// the wall (a parked car, a sign, a door's leaf), and clear of the PS1 vertex snap.
    /// </summary>
    public const float Inset = 0.5f;

    /// <summary>The roof is sampled about this far apart, m (at most <see cref="MaxSamples"/> a side), the outermost samples <see cref="Edge"/> inside the plan box: a wall is never quite straight.</summary>
    private const float Step = 1f, Edge = 0.25f;
    private const int MaxSamples = 96;

    /// <summary>The heights tried, as shares of the eave's: a wing or an annex lower than the rest still hides as far up as it goes.</summary>
    private static readonly float[] Tops = { 1f, 0.66f, 0.4f };

    private const float MinSide = 3f, MinHeight = 2.5f;

    /// <summary>The box, tile-local: its middle in plan, half its size along the plan box's two axes, its bottom and its top. Null when the building is too small to hide anything.</summary>
    public static (Vector2 Center, float HalfW, float HalfD, float Bottom, float Top)? Of(Building b, PlanBox box)
    {
        float bottom = b.MinY + Inset, w = box.Width - 2 * Edge, d = box.Depth - 2 * Edge;
        if (w < MinSide || d < MinSide || box.Eave - Inset - bottom < MinHeight) return null;
        int nu = Math.Clamp((int)MathF.Ceiling(w / Step) + 1, 4, MaxSamples), nv = Math.Clamp((int)MathF.Ceiling(d / Step) + 1, 4, MaxSamples);
        float du = w / (nu - 1), dv = d / (nv - 1);
        var roof = Roof(b, box, w, d, nu, nv);

        (Vector2, float, float, float, float)? best = null;
        float most = 0f;
        var run = new int[nu + 1];      // how many samples up from this row stand that high, per column (and a closing 0)
        var open = new Stack<int>();
        // from a sample on the plan box's edge the wall is Edge away; from one inside, the next sample is in the open
        float Low(int i, float step) => i == 0 ? Inset - Edge : i * step + Inset;
        float High(int i, int n, float step) => i == n - 1 ? (n - 1) * step - (Inset - Edge) : i * step - Inset;
        foreach (float share in Tops)
        {
            float top = bottom + (box.Eave - Inset - bottom) * share;
            if (top - bottom < MinHeight) break;
            Array.Clear(run);
            for (int v = 0; v < nv; v++)
            {
                for (int u = 0; u < nu; u++) run[u] = roof[v * nu + u] >= top ? run[u] + 1 : 0;
                // every largest rectangle of samples whose last row is this one
                open.Clear();
                for (int u = 0; u <= nu; u++)
                {
                    while (open.Count > 0 && run[open.Peek()] >= run[u])
                    {
                        int rows = run[open.Pop()];
                        if (rows == 0) continue;
                        float u0 = Low(open.Count == 0 ? 0 : open.Peek() + 1, du), u1 = High(u - 1, nu, du);
                        float v0 = Low(v - rows + 1, dv), v1 = High(v, nv, dv);
                        if (u1 - u0 < MinSide || v1 - v0 < MinSide) continue;
                        float hides = (u1 - u0 + v1 - v0) * (top - bottom);
                        if (hides <= most) continue;
                        most = hides;
                        best = (box.Center + box.AxisU * ((u0 + u1 - w) / 2) + box.AxisV * ((v0 + v1 - d) / 2), (u1 - u0) / 2, (v1 - v0) / 2, bottom, top);
                    }
                    open.Push(u);
                }
            }
        }
        return best;
    }

    /// <summary>How high the building stands at each sample (its highest roof there), -inf where it does not.</summary>
    private static float[] Roof(Building b, PlanBox box, float w, float d, int nu, int nv)
    {
        float du = w / (nu - 1), dv = d / (nv - 1);
        var roof = new float[nu * nv];
        Array.Fill(roof, float.NegativeInfinity);
        // in samples, from the first one
        Vector2 G(Vector3 p)
        {
            var q = new Vector2(p.X, p.Z) - box.Center;
            return new Vector2((q.Dot(box.AxisU) + w / 2) / du, (q.Dot(box.AxisV) + d / 2) / dv);
        }
        const float hair = 1e-3f;   // two faces share an edge: a sample on it is under one of them
        for (int t = 0; t < b.TriangleCount; t++)
        {
            var (p0, p1, p2) = b.Tri(t);
            var n = (p1 - p0).Cross(p2 - p0);
            float len = n.Length();
            if (len < 1e-6f || Math.Abs(n.Y) / len < BuildingTriangles.RoofNormalY) continue;
            Vector2 a = G(p0), e1 = G(p1) - a, e2 = G(p2) - a;
            float det = e1.Cross(e2);
            if (Math.Abs(det) < 1e-9f) continue;
            int u0 = Math.Max(0, (int)MathF.Ceiling(a.X + Math.Min(0, Math.Min(e1.X, e2.X)) - hair)), u1 = Math.Min(nu - 1, (int)MathF.Floor(a.X + Math.Max(0, Math.Max(e1.X, e2.X)) + hair));
            int v0 = Math.Max(0, (int)MathF.Ceiling(a.Y + Math.Min(0, Math.Min(e1.Y, e2.Y)) - hair)), v1 = Math.Min(nv - 1, (int)MathF.Floor(a.Y + Math.Max(0, Math.Max(e1.Y, e2.Y)) + hair));
            for (int v = v0; v <= v1; v++)
                for (int u = u0; u <= u1; u++)
                {
                    var g = new Vector2(u, v) - a;
                    float s = g.Cross(e2) / det, r = e1.Cross(g) / det;
                    if (s < -hair || r < -hair || s + r > 1 + hair) continue;
                    ref float h = ref roof[v * nu + u];
                    h = Math.Max(h, p0.Y + s * (p1.Y - p0.Y) + r * (p2.Y - p0.Y));
                }
        }
        return roof;
    }
}
