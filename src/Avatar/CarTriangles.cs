using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace UnitSport.Avatar;

/// <summary>A corner of a traffic car's triangle: where, its normal, its colour (linear) as <c>Rest + Paint × the car's paint</c>, and which lamp it is of.</summary>
public readonly record struct CarCorner(Vector3 At, Vector3 Normal, Color Rest, float Paint, float Lamp = 0f);

/// <summary>
/// A traffic car's triangles, three corners each (#2746): the model's own, and the simpler levels <see cref="Simplify"/> makes of
/// them. Plain arithmetic, any thread, no engine objects: <see cref="CarLevels"/> reads the model and builds the meshes.
/// </summary>
public sealed partial class CarTriangles
{
    /// <summary>What a mesh without normals is lit by (Godot's default for a missing normal), so every level is lit as the model is.</summary>
    public static readonly Vector3 NoNormal = new(0f, 0f, 1f);

    public readonly List<CarCorner> Solid = new(), Glass = new(), Head = new(), Tail = new();
    public readonly List<(List<CarCorner> Tris, Vector3 Hub)> Wheels = new();
    /// <summary>The model built coarser for the mid level, where its builder can (the realistic bodies, #2952): with none, mid is cut from the model.</summary>
    public CarTriangles? Coarse;
    /// <summary>The model carries normals of its own (a rounded body in a lit style).</summary>
    public bool Lit;
    public readonly List<CarCorner> Mid = new(), Far = new(), Speck = new(), LampsReal = new(), LampsMid = new(), LampsFar = new();

    /// <summary>Makes the further levels from the model's own triangles.</summary>
    public void Simplify()
    {
        // the whole car, the wheels in place, the glass as it looks over a dark cabin
        var (body, wheelsFrom) = Whole();
        // Mid: everything outside
        var from = Coarse?.Whole().Tris ?? body;
        var seenFrom = CarRaster.Seen(from.Select(c => c.At).ToArray());
        var keep = DropSpecks(from, seenFrom, 0.05f);
        for (int t = 0; t < keep.Length; t++)
            if (keep[t]) for (int k = 0; k < 3; k++) Mid.Add(from[t * 3 + k] with { Rest = from[t * 3 + k].Rest with { A = 1f } });

        // the lamps: the model's own, and as plates in the ends' planes further off; indicators at their outer edges
        var solid = body.Take(wheelsFrom).ToList();
        var outline = new CarOutline(solid.Select(c => c.At).ToArray(), solid.Select(c => (c.Rest, c.Paint)).ToArray());
        AddLamps(LampsReal, LampsFar, Head, outline.FrontZ, -1f, 0f);
        AddLamps(LampsReal, LampsFar, Tail, outline.BackZ, 1f, 1f);
        if (Coarse == null) LampsMid.AddRange(LampsReal);
        else
        {
            AddLamps(LampsMid, null, Coarse.Head, outline.FrontZ, -1f, 0f);
            AddLamps(LampsMid, null, Coarse.Tail, outline.BackZ, 1f, 1f);
        }
        Hull(Far, outline, 0.03f, ring: 4, Lit);
        Hull(Speck, outline, 0.09f, ring: 3, Lit);
        foreach (var (tris, hub) in Wheels)
        {
            FarWheel(Far, tris, hub, outline, 8, rim: true);
            FarWheel(Speck, tris, hub, outline, 6, rim: false);
        }
    }

    private (List<CarCorner> Tris, int WheelsFrom) Whole()
    {
        var body = new List<CarCorner>(Solid);
        foreach (var c in Glass)
        {
            float a = Mathf.Clamp(c.Rest.A, 0f, 1f);
            var seen = new Color(c.Rest.R * a + 0.012f * (1f - a), c.Rest.G * a + 0.012f * (1f - a), c.Rest.B * a + 0.013f * (1f - a));
            body.Add(c with { Rest = seen });
        }
        int wheelsFrom = body.Count;
        foreach (var (tris, hub) in Wheels) body.AddRange(tris.Select(c => c with { At = c.At + hub }));
        return (body, wheelsFrom);
    }

    /// <summary>Leaves out what is not <paramref name="seen"/> and the loose bits smaller than <paramref name="least"/> (m) every way.</summary>
    private static bool[] DropSpecks(List<CarCorner> tris, bool[] seen, float least)
    {
        // the parts: triangles joined at a corner (welded to the millimetre)
        var ids = new Dictionary<Vector3I, int>();
        var up = new List<int>();
        int Root(int i) { while (up[i] != i) i = up[i] = up[up[i]]; return i; }
        var at = new int[tris.Count];
        for (int i = 0; i < tris.Count; i++)
        {
            var key = (Vector3I)(tris[i].At * 1000f).Round();
            if (!ids.TryGetValue(key, out int id)) { ids[key] = id = up.Count; up.Add(id); }
            at[i] = id;
        }
        for (int i = 0; i < tris.Count; i += 3) { up[Root(at[i])] = Root(at[i + 1]); up[Root(at[i + 1])] = Root(at[i + 2]); }
        var box = new Dictionary<int, Aabb>();
        for (int i = 0; i < tris.Count; i++)
        {
            int r = Root(at[i]);
            box[r] = box.TryGetValue(r, out var b) ? b.Expand(tris[i].At) : new Aabb(tris[i].At, Vector3.Zero);
        }
        var keep = new bool[tris.Count / 3];
        for (int t = 0; t < keep.Length; t++) keep[t] = seen[t] && box[Root(at[t * 3])].GetLongestAxisSize() >= least;
        return keep;
    }

    private static readonly Color Amber = new Color(1f, 0.55f, 0.06f).SrgbToLinear();

    /// <summary>One end's lamps: a plate over each side's lamp in <paramref name="plates"/> (the far levels'), and an indicator at its outer edge in both.</summary>
    private static void AddLamps(List<CarCorner> to, List<CarCorner>? plates, List<CarCorner> lamps, float end, float outward, float role)
    {
        if (lamps.Count == 0) return;
        var real = lamps.ConvertAll(c => c with { Lamp = role, Paint = 0f });
        foreach (float side in new[] { -1f, 1f })
        {
            // the model's lamps on this side, as one box (a third brake lamp in the middle is on neither); weighed by triangle
            Aabb? box = null;
            var mean = new Color(0f, 0f, 0f);
            int n = 0;
            for (int i = 0; i < lamps.Count; i += 3)
            {
                var mid = (lamps[i].At + lamps[i + 1].At + lamps[i + 2].At) / 3f;
                if (mid.X * side < 0.2f) continue;
                for (int k = 0; k < 3; k++)
                {
                    var p = lamps[i + k].At;
                    box = box is { } b ? b.Expand(p) : new Aabb(p, Vector3.Zero);
                }
                mean += lamps[i].Rest;
                n++;
            }
            if (box is not { } on || n == 0) continue;
            mean /= n;
            float inner = side < 0 ? on.End.X : on.Position.X, outer = side < 0 ? on.Position.X : on.End.X;
            float y0 = on.Position.Y, y1 = Mathf.Min(on.End.Y, y0 + 0.3f);
            if (y1 - y0 < 0.06f) (y0, y1) = ((y0 + y1) * 0.5f - 0.03f, (y0 + y1) * 0.5f + 0.03f);
            if (Mathf.Abs(outer - inner) > 0.5f) inner = outer - side * 0.5f;
            if (plates != null) Plate(plates, inner, outer, y0, y1, end + outward * 0.02f, outward, mean, role);
            // the indicator: the outer third, at least 7 cm
            float blink = outer - side * Mathf.Max(0.07f, Mathf.Abs(outer - inner) * 0.33f);
            float lamp = side < 0 ? 2f : 3f;
            real = Blinker(real, side, blink, lamp);
            if (plates != null) Plate(plates, blink, outer, y0, y1, end + outward * 0.03f, outward, Amber, lamp);
        }
        to.AddRange(real);
    }

    /// <summary>
    /// One side's indicator on the model's own lamp: its triangles cut at <paramref name="from"/> across, the outer part amber and of the
    /// indicator's role. The lamp keeps its shape, however it is swept or rounded.
    /// </summary>
    private static List<CarCorner> Blinker(List<CarCorner> tris, float side, float from, float role)
    {
        var to = new List<CarCorner>(tris.Count + 24);
        var part = new List<CarCorner>(4);
        for (int t = 0; t < tris.Count; t += 3)
            foreach (bool outer in new[] { false, true })
            {
                part.Clear();
                for (int k = 0; k < 3; k++)
                {
                    CarCorner a = tris[t + k], b = tris[t + (k + 1) % 3];
                    float u = a.At.X * side - from * side, v = b.At.X * side - from * side;
                    if (u >= 0f == outer) part.Add(a);
                    if (u >= 0f != v >= 0f) part.Add(a with { At = a.At.Lerp(b.At, u / (u - v)) });
                }
                for (int k = 1; k + 1 < part.Count; k++)
                    foreach (var c in new[] { part[0], part[k], part[k + 1] })
                        to.Add(outer ? c with { Rest = Amber, Lamp = role } : c);
            }
        return to;
    }

    private static void Plate(List<CarCorner> to, float x0, float x1, float y0, float y1, float z, float outward, Color colour, float lamp)
    {
        if (x0 > x1) (x0, x1) = (x1, x0);
        Quad(to, new(x0, y0, z), new(x1, y0, z), new(x1, y1, z), new(x0, y1, z), new Vector3(0f, 0f, outward), (colour, 0f), lit: false, lamp);
    }

    /// <summary>Two triangles facing <paramref name="outward"/>, whichever way round the corners were given.</summary>
    private static void Quad(List<CarCorner> to, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward, (Color Rgb, float Paint) colour,
        bool lit, float lamp = 0f)
    {
        void Tri(Vector3 p, Vector3 q, Vector3 r)
        {
            // clockwise seen from outside is the front: its normal is (r - p) x (q - p)
            var n = (r - p).Cross(q - p);
            if (n.LengthSquared() < 1e-9f) return;
            if (n.Dot(outward) < 0f) { (q, r) = (r, q); n = -n; }
            var normal = lit ? n.Normalized() : NoNormal;
            to.Add(new CarCorner(p, normal, colour.Rgb, colour.Paint, lamp));
            to.Add(new CarCorner(q, normal, colour.Rgb, colour.Paint, lamp));
            to.Add(new CarCorner(r, normal, colour.Rgb, colour.Paint, lamp));
        }
        Tri(a, b, c);
        Tri(a, c, d);
    }

    /// <summary>
    /// A closed hull through the outline's stations (kept to <paramref name="tolerance"/> m of the side line), each a ring of
    /// <paramref name="ring"/> points a side: the sill, the flank, the belt, the roof's edge.
    /// </summary>
    private static void Hull(List<CarCorner> to, CarOutline o, float tolerance, int ring, bool lit)
    {
        var stations = o.Stations(tolerance);
        var rings = stations.Select(z => o.Ring(z, ring)).ToArray();
        for (int i = 0; i + 1 < rings.Length; i++)
        {
            Vector2[] a = rings[i], b = rings[i + 1];
            float za = stations[i], zb = stations[i + 1];
            for (int k = 0; k + 1 < ring; k++)
            {
                var colour = o.SideColour(za, zb, a[k].Y, a[k + 1].Y, b[k].Y, b[k + 1].Y);
                foreach (float s in new[] { -1f, 1f })
                    Quad(to, new(s * a[k].X, a[k].Y, za), new(s * a[k + 1].X, a[k + 1].Y, za), new(s * b[k + 1].X, b[k + 1].Y, zb), new(s * b[k].X, b[k].Y, zb),
                        new Vector3(s, 0.05f, 0f), colour, lit);
            }
            int top = ring - 1;
            Quad(to, new(-a[top].X, a[top].Y, za), new(a[top].X, a[top].Y, za), new(b[top].X, b[top].Y, zb), new(-b[top].X, b[top].Y, zb),
                Vector3.Up, o.TopColour(za, zb), lit);
        }
        foreach (bool front in new[] { true, false })
        {
            int at = front ? 0 : rings.Length - 1;
            var r = rings[at];
            float z = stations[at];
            for (int k = 0; k + 1 < ring; k++)
                Quad(to, new(-r[k].X, r[k].Y, z), new(r[k].X, r[k].Y, z), new(r[k + 1].X, r[k + 1].Y, z), new(-r[k + 1].X, r[k + 1].Y, z),
                    new Vector3(0f, 0f, front ? -1f : 1f), o.EndColour(front, r[k].Y, r[k + 1].Y), lit);
        }
    }

    /// <summary>A wheel in the distance: its outer face as a disc of <paramref name="sides"/>, the rim's mean colour within the tyre's, and the tread under the sill.</summary>
    private static void FarWheel(List<CarCorner> to, List<CarCorner> tris, Vector3 hub, CarOutline o, int sides, bool rim)
    {
        float radius = tris.Max(c => new Vector2(c.At.Y, c.At.Z).Length());
        float side = Mathf.Sign(hub.X), width = tris.Max(c => Mathf.Abs(c.At.X)) * 2f;
        // the mean colour of what is seen from beside it, within the rim and past it; between the spokes it is as dark as the tyre
        const float pixel = 0.01f;
        int n = (int)(radius * 2f / pixel) + 1;
        var depth = new float[n * n];
        var shown = new Color[n * n];
        Array.Fill(depth, float.MinValue);
        for (int i = 0; i < tris.Count; i += 3)
        {
            if ((tris[i + 2].At - tris[i].At).Cross(tris[i + 1].At - tris[i].At).X * side <= 0f) continue;
            Vector3 P(int k) => new(tris[i + k].At.Z, tris[i + k].At.Y, tris[i + k].At.X * side);
            var colour = tris[i].Rest;
            CarRaster.Fill(P(0), P(1), P(2), -radius, -radius, n, n, pixel, (at, z) =>
            {
                if (z > depth[at]) (depth[at], shown[at]) = (z, colour);
            });
        }
        (Color C, int Count) inner = (new(0f, 0f, 0f), 0), outer = inner;
        int disc = 0;
        for (int i = 0; i < n * n; i++)
        {
            float r = new Vector2((i % n + 0.5f) * pixel - radius, (i / n + 0.5f) * pixel - radius).Length();
            bool within = r < radius * 0.66f;
            if (within) disc++;
            if (depth[i] == float.MinValue) continue;
            if (within) inner = (inner.C + shown[i], inner.Count + 1);
            else outer = (outer.C + shown[i], outer.Count + 1);
        }
        var tyre = outer.Count > 0 ? outer.C / outer.Count : new Color(0.006f, 0.006f, 0.007f);
        var metal = tyre.Lerp(inner.Count > 0 ? inner.C / inner.Count : tyre, inner.Count / (float)Math.Max(1, disc));
        if (!rim) metal = tyre = tyre.Lerp(metal, 0.4f);
        float x = hub.X + side * width * 0.5f;
        // proud of the hull, whose flank runs straight across the arch: by its widest behind the disc, or the two flicker (#2954)
        float flank = o.HalfWidth(hub.Z, hub.Y);
        foreach (float z in new[] { hub.Z - radius, hub.Z, hub.Z + radius })
            foreach (var p in o.Ring(z, 4)[..2]) flank = Mathf.Max(flank, p.X);
        x = side * Mathf.Max(Mathf.Abs(x), flank + 0.012f);
        void Disc(float r, float at, Color colour)
        {
            Vector3 P(int k) => new(at, hub.Y + r * Mathf.Cos(k * Mathf.Tau / sides), hub.Z + r * Mathf.Sin(k * Mathf.Tau / sides));
            for (int k = 1; k + 2 <= sides; k += 2)
                Quad(to, P(0), P(k), P(k + 1), P(Math.Min(k + 2, sides)), new Vector3(side, 0f, 0f), (colour with { A = 1f }, 0f), lit: false);
        }
        Disc(radius, x, tyre);
        if (rim) Disc(radius * 0.66f, x + side * 0.012f, metal);
        // below the sill, from ahead and behind
        float low = hub.Y - radius, half = radius * 0.6f, deep = side * width;
        foreach (float s in new[] { -1f, 1f })
            Quad(to, new(x, low + 0.02f, hub.Z + s * half * 0.6f), new(x - deep, low + 0.02f, hub.Z + s * half * 0.6f),
                new(x - deep, hub.Y, hub.Z + s * radius * 0.95f), new(x, hub.Y, hub.Z + s * radius * 0.95f), new Vector3(0f, 0f, s), (tyre with { A = 1f }, 0f), lit: false);
    }
}
