using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace UnitSport.Avatar;

/// <summary>How finely the realistic heavy vehicles (#2967) are sampled at a <see cref="CarDetail"/>.</summary>
internal readonly record struct RealFineness(CarDetail Detail)
{
    public bool Full => Detail == CarDetail.Full;
    /// <summary>A traffic model's mid level: shut, nobody inside, no shut lines.</summary>
    public bool Closed => Detail is CarDetail.Distant or CarDetail.DistantLight;
    /// <summary>The longest step round a corner, along a flank, and up it.</summary>
    public float End => Detail switch { CarDetail.Full => 0.07f, CarDetail.Medium => 0.16f, CarDetail.Distant => 0.2f, _ => 0.4f };
    public float Side => Detail switch { CarDetail.Full => 0.3f, CarDetail.Medium => 0.9f, CarDetail.Distant => 1.2f, _ => 2f };
    public float Up => Detail switch { CarDetail.Full => 0.12f, CarDetail.Medium => 0.35f, CarDetail.Distant => 0.5f, _ => 0.9f };
    /// <summary>Steps round half an arch, round a tyre, round a lamp.</summary>
    public int Arch => Detail switch { CarDetail.Full => 12, CarDetail.Medium => 6, CarDetail.Distant => 5, _ => 3 };
    public int Tyre => Detail switch { CarDetail.Full => 40, CarDetail.Medium => 20, CarDetail.Distant => 14, _ => 10 };
    public int Lamp => Detail switch { CarDetail.Full => 20, CarDetail.Medium => 12, CarDetail.Distant => 8, _ => 6 };

    /// <summary>What the applied style draws a vehicle somebody can walk up to with.</summary>
    public static RealFineness Near => new(Styles.StyleKit.Applied == Styles.VisualStyle.RealisticHigh ? CarDetail.Full : CarDetail.Medium);
    public static RealFineness Far => new(Styles.StyleKit.Applied == Styles.VisualStyle.RealisticHigh ? CarDetail.Distant : CarDetail.DistantLight);
}

/// <summary>A piece of a <see cref="RealSkin"/>, between two columns and two rows.</summary>
internal readonly record struct Patch(float U0, float U1, float V0, float V1)
{
    public bool Has(float u, float v) => u > U0 && u < U1 && v > V0 && v < V1;
}

/// <summary>
/// A curved skin over (u, v) with a column or a row at every edge something ends on, so what is cut out of it, let into it or
/// painted on it is exact: one half of a symmetrical vehicle, authored +Z forward, drawn on either side or both.
/// </summary>
internal sealed class RealSkin
{
    public readonly float[] U, V;
    public readonly CarSheet Sheet;

    public RealSkin(IEnumerable<float> mustU, Func<float, float> stepU, IEnumerable<float> mustV, Func<float, float> stepV, Func<float, float, Vector3> at, Vector3 behind)
    {
        (U, V) = (Filled(mustU, stepU), Filled(mustV, stepV));
        var (us, vs) = (U, V);
        Sheet = new CarSheet(V.Length, U.Length, (r, c) => at(us[c], vs[r]), behind);
    }

    /// <summary>The values sorted, near twins dropped, and filled in where two are further apart than the step there.</summary>
    public static float[] Filled(IEnumerable<float> must, Func<float, float> step)
    {
        var all = new List<float>();
        foreach (float v in must.OrderBy(x => x))
        {
            if (all.Count > 0)
            {
                float from = all[^1];
                if (v - from < 0.0004f) continue;
                int n = Mathf.CeilToInt((v - from) / step((from + v) * 0.5f) - 0.001f);
                for (int i = 1; i < n; i++) all.Add(Mathf.Lerp(from, v, i / (float)n));
            }
            all.Add(v);
        }
        return all.ToArray();
    }

    private static int Near(float[] all, float x)
    {
        int best = 0;
        for (int i = 1; i < all.Length; i++) if (Mathf.Abs(all[i] - x) < Mathf.Abs(all[best] - x)) best = i;
        return best;
    }

    public void Draw(MeshScratch m, Func<float, float, Color?> colour, int sides = 0, float lift = 0f, bool back = false, bool glass = false) =>
        Sheet.Draw(m, (r, c) => colour((U[c] + U[c + 1]) * 0.5f, (V[r] + V[r + 1]) * 0.5f), sides, lift, back, glass);

    /// <summary>A pane, seen from outside and (<paramref name="inside"/>) from within.</summary>
    public void Glass(MeshScratch m, Func<float, float, Color?> colour, bool inside, int sides = 0, float lift = 0f)
    {
        Draw(m, colour, sides, lift, glass: true);
        if (inside) Draw(m, colour, sides, lift, back: true, glass: true);
    }

    /// <summary>The patch's own points, <paramref name="deep"/> under the skin.</summary>
    public CarSheet Under(Patch p, float deep)
    {
        int c0 = Near(U, p.U0), c1 = Near(U, p.U1), r0 = Near(V, p.V0), r1 = Near(V, p.V1);
        return new CarSheet(r1 - r0 + 1, c1 - c0 + 1, (r, c) => Sheet[r0 + r, c0 + c] - Sheet.Normal(r0 + r, c0 + c) * deep,
            // the way in between both ends' normals: a patch may go round a corner
            Middle(p) - (Sheet.Normal(r0, c0) + Sheet.Normal(r1, c1)).Normalized() * 50f);
    }

    public Vector3 Middle(Patch p) => Sheet[Near(V, (p.V0 + p.V1) * 0.5f), Near(U, (p.U0 + p.U1) * 0.5f)];
    public Vector3 Way(Patch p) => Sheet.Normal(Near(V, (p.V0 + p.V1) * 0.5f), Near(U, (p.U0 + p.U1) * 0.5f));

    /// <summary>
    /// The four walls round a patch, from the skin in by <paramref name="deep"/>: of the hole it leaves, or (<paramref name="leaf"/>)
    /// of the piece that was in it.
    /// </summary>
    public void Walls(MeshScratch m, Patch p, float deep, Color colour, int sides = 0, bool leaf = false, float from = 0f)
    {
        int c0 = Near(U, p.U0), c1 = Near(U, p.U1), r0 = Near(V, p.V0), r1 = Near(V, p.V1);
        Vector3 At(int r, int c, int k) => Sheet[r, c] - Sheet.Normal(r, c) * Mathf.Lerp(from, deep, k);
        var middle = (At(r0, c0, 1) + At(r1, c1, 1) + At(r0, c1, 1) + At(r1, c0, 1)) * 0.25f;
        foreach (int c in new[] { c0, c1 })
        {
            if (Sheet[r0, c].X < 1e-3f && Sheet[r1, c].X < 1e-3f) continue;   // the middle of the vehicle: it goes on, mirrored
            var edge = (At(r0, c, 1) + At(r1, c, 1)) * 0.5f;
            new CarSheet(r1 - r0 + 1, 2, (r, k) => At(r0 + r, c, k), leaf ? middle : edge + (edge - middle).Normalized() * 9f).Draw(m, (_, _) => colour, sides);
        }
        foreach (int r in new[] { r0, r1 })
        {
            var edge = (At(r, c0, 1) + At(r, c1, 1)) * 0.5f;
            new CarSheet(2, c1 - c0 + 1, (k, c) => At(r, c0 + c, k), leaf ? middle : edge + (edge - middle).Normalized() * 9f).Draw(m, (_, _) => colour, sides);
        }
    }

    /// <summary>A hole <paramref name="deep"/> in the skin with a floor.</summary>
    public void Recess(MeshScratch m, Patch p, float deep, Color floor, Color wall, int sides = 0)
    {
        Under(p, deep).Draw(m, (_, _) => floor, sides);
        Walls(m, p, deep, wall, sides);
    }

    /// <summary>A shut line along a column (<paramref name="column"/>) or a row, from one row or column to another.</summary>
    public void Seam(MeshScratch m, bool column, float at, float from, float to, Color under, int sides = 0)
    {
        var line = new List<(Vector3, Vector3, Color)>();
        int k = Near(column ? U : V, at), a = Near(column ? V : U, from), b = Near(column ? V : U, to);
        for (int i = a; i <= b; i++)
            line.Add(column ? (Sheet[i, k], Sheet.Normal(i, k), under) : (Sheet[k, i], Sheet.Normal(k, i), under));
        CarSheet.Seam(m, line, sides);
    }

    public void SeamRound(MeshScratch m, Patch p, Color under, int sides = 0)
    {
        if (p.U0 > U[0] + 1e-3f) Seam(m, true, p.U0, p.V0, p.V1, under, sides);
        if (p.U1 < U[^1] - 1e-3f) Seam(m, true, p.U1, p.V0, p.V1, under, sides);
        Seam(m, false, p.V0, p.U0, p.U1, under, sides);
        Seam(m, false, p.V1, p.U0, p.U1, under, sides);
    }
}

/// <summary>A wheel's place in a hull: its hub (authored z, height), the arch's radius, how far in the housing goes.</summary>
internal readonly record struct RealArch(float Z, float Y, float R, float Tub);

/// <summary>
/// The skin round a heavy vehicle's outline (#2967): a wall of (length round the outline, height) that follows a top line, stands
/// back by <c>inset</c>, and is cut round the wheels. Rows are heights at the reference top; over <c>pivot</c> they follow the top line.
/// </summary>
internal sealed class RealHull
{
    public readonly CarPlanLine Line;
    public readonly RealSkin Skin;
    public readonly RealArch[] Arches;
    public readonly float Bottom, Top;
    private readonly float _pivot;
    private readonly Func<float, float> _top;
    private readonly Func<float, float, float> _inset;
    private readonly RealFineness _q;

    /// <param name="top">The upper edge's height at an authored z; null: level.</param>
    /// <param name="inset">How far in the skin is at a length round the outline and a height.</param>
    public RealHull(CarPlanLine line, RealArch[] arches, float bottom, float pivot, float topAt, Func<float, float>? top,
        Func<float, float, float> inset, IEnumerable<float> mustU, IEnumerable<float> mustV, RealFineness q)
    {
        (Line, Arches, Bottom, Top, _pivot, _q) = (line, arches, bottom, topAt, pivot, q);
        _top = top ?? (_ => topAt);
        _inset = inset;
        var us = new List<float>(mustU) { 0f, line.SideFrom, line.SideTo, line.Length };
        foreach (var a in arches)
        {
            us.Add(line.AtZ(a.Z - a.R - 0.001f));
            us.Add(line.AtZ(a.Z + a.R + 0.001f));
            for (int i = -q.Arch; i <= q.Arch; i++) us.Add(line.AtZ(a.Z + (a.R - 0.0005f) * Mathf.Sin(i / (float)q.Arch * Mathf.Pi * 0.5f)));
        }
        Skin = new RealSkin(us, u => u < line.SideFrom + 0.02f || u > line.SideTo - 0.02f ? q.End : q.Side,
            new List<float>(mustV) { bottom, pivot, topAt }, _ => q.Up, At, new Vector3(0, (bottom + topAt) * 0.5f, 0));
    }

    public float ZOf(float u) => Line[u].At.Y;
    public float TopOf(float z) => _top(z);

    /// <summary>The height a row stands at.</summary>
    public float YOf(float u, float v)
    {
        float y = v <= _pivot ? v : _pivot + (v - _pivot) * (_top(ZOf(u)) - _pivot) / (Top - _pivot);
        return Mathf.Max(y, Foot(u));
    }

    private float Foot(float u)
    {
        var (at, way) = Line[u];
        if (way.X < 0.4f) return -1f;
        foreach (var a in Arches)
            if (Mathf.Abs(at.Y - a.Z) < a.R) return a.Y + Mathf.Sqrt(a.R * a.R - (at.Y - a.Z) * (at.Y - a.Z));
        return -1f;
    }

    /// <summary>The skin at a length and a real height, <paramref name="deeper"/> in from it.</summary>
    public Vector3 Point(float u, float y, float deeper = 0f)
    {
        var (at, way) = Line[u];
        float inset = _inset(u, y) + deeper;
        return new Vector3(Mathf.Max(at.X - way.X * inset, 0f), y, at.Y - way.Y * inset);
    }

    private Vector3 At(float u, float v) => Point(u, YOf(u, v));
    public Vector3 Edge(float u) => Point(u, _top(ZOf(u)));
    public Vector3 Way(float u) => new(Line[u].Out.X, 0f, Line[u].Out.Y);

    /// <summary>
    /// Round every wheel: the edge turned in, its housing, and (<paramref name="flare"/> wide, <paramref name="proud"/> out) the
    /// moulding over it.
    /// </summary>
    public void DrawArches(MeshScratch m, Color flareColour, float flare, float proud, Color housing, Func<RealArch, bool>? which = null, int sides = 0)
    {
        foreach (var a in Arches)
        {
            if (which != null && !which(a)) continue;
            // from the sill ahead of the wheel, over it, to the sill behind
            var path = new List<(Vector2 At, Vector2 Out)>();
            float low = Bottom - a.Y, start = low > 0f ? Mathf.Asin(Mathf.Min(low / a.R, 0.9f)) : 0f;
            int n = _q.Arch * 2;
            if (low < -0.01f) path.Add((new(a.Z + a.R, Bottom), new(1, 0)));
            for (int i = 0; i <= n; i++)
            {
                float t = Mathf.Lerp(start, Mathf.Pi - start, i / (float)n);
                var way = new Vector2(Mathf.Cos(t), Mathf.Sin(t));
                path.Add((new Vector2(a.Z, a.Y) + way * a.R, way));
            }
            if (low < -0.01f) path.Add((new(a.Z - a.R, Bottom), new(-1, 0)));
            Vector3 On(int i, float wide, float outBy)
            {
                var p = path[i].At + path[i].Out * wide;
                return Point(Line.AtZ(p.X), Mathf.Max(p.Y, Bottom), -outBy);
            }
            var hub = new Vector3(0, a.Y, a.Z);
            float lip = flare > 0f ? proud : 0f;
            if (flare > 0f)
            {
                // out from the body, over, and back to the wheel
                var profile = _q.Closed ? new[] { (flare, 0f), (flare * 0.55f, proud), (0f, proud) }
                    : new[] { (flare, 0f), (flare * 0.9f, proud * 0.5f), (flare * 0.6f, proud * 0.93f), (flare * 0.25f, proud), (0f, proud * 0.96f) };
                new CarSheet(profile.Length, path.Count, (r, i) => On(i, profile[r].Item1, profile[r].Item2), hub).Draw(m, (_, _) => flareColour, sides);
                lip = profile[^1].Item2;
            }
            new CarSheet(2, path.Count, (r, i) => r == 0 ? On(i, 0f, lip) : On(i, 0f, -0.03f), new Vector3(0, 9f, a.Z)).Draw(m, (_, _) => flare > 0f ? flareColour : housing, sides);
            new CarSheet(2, path.Count, (r, i) => r == 0 ? On(i, 0f, -0.03f) : On(i, 0f, 0f) with { X = a.Tub }, new Vector3(0, 9f, a.Z)).Draw(m, (_, _) => housing, sides);
            new CarSheet(2, path.Count, (r, i) => On(i, 0f, 0f) with { X = a.Tub, Y = r == 0 ? Mathf.Max(path[i].At.Y, Bottom) : Bottom }, new Vector3(-9f, a.Y, a.Z)).Draw(m, (_, _) => housing, sides);
        }
    }

    /// <summary>
    /// The roof: from the hull's upper edge to the middle, <paramref name="crown"/> higher there. Columns run along the outline's ends
    /// only, its sides being straight.
    /// </summary>
    public void Cap(MeshScratch m, float crown, int across, Color colour)
    {
        var u = Skin.U.Where(s => s < Line.SideFrom + 0.01f || s > Line.SideTo - 0.01f).ToArray();
        float zf = Edge(0f).Z, zb = Edge(Line.Length).Z, half = Edge((Line.SideFrom + Line.SideTo) * 0.5f).X;
        new CarSheet(u.Length, across + 1, (r, c) =>
        {
            float f = Mathf.Pow(c / (float)across, 1.6f);
            var e = Edge(u[r]);
            float middle = u[r] <= Line.SideFrom + 0.01f ? Mathf.Lerp(zf, e.Z, u[r] / Line.SideFrom) : Mathf.Lerp(zb, e.Z, (Line.Length - u[r]) / (Line.Length - Line.SideTo));
            float x = e.X * (1f - f);
            return c == 0 ? e : new Vector3(x, e.Y + crown * (1f - Mathf.Pow(Mathf.Min(x / half, 1f), 2.4f)), Mathf.Lerp(middle, e.Z, (1f - f) * (1f - f)));
        }, new Vector3(0, -9f, 0)).Draw(m, (_, _) => colour);
    }

    /// <summary>The underside, as wide as the body but for the wheels.</summary>
    public void Belly(MeshScratch m, float y, Color colour)
    {
        var z = new List<float> { ZOf(0f) - 0.12f, ZOf(Line.Length) + 0.08f };
        foreach (var a in Arches) z.AddRange(new[] { a.Z - a.R - 0.001f, a.Z - a.R, a.Z + a.R, a.Z + a.R + 0.001f });
        z.Sort();
        new CarSheet(z.Count, 2, (r, c) =>
        {
            var arch = Arches.FirstOrDefault(a => Mathf.Abs(z[r] - a.Z) <= a.R + 0.0002f);
            float x = arch.R > 0f ? arch.Tub : Mathf.Max(Point(Line.AtZ(z[r]), Bottom).X - 0.015f, 0.2f);
            return new Vector3(c == 0 ? 0f : x, y, z[r]);
        }, new Vector3(0, 9f, 0)).Draw(m, (_, _) => colour);
    }

    /// <summary>
    /// A bumper round one end, from the middle to <paramref name="to"/> along the outline: a rounded beam <paramref name="proud"/> of the
    /// skin between two heights.
    /// </summary>
    public void Bumper(MeshScratch m, bool front, float to, float y0, float y1, float proud, Color colour, float round = 0.03f)
    {
        float from = front ? 0f : Line.Length;
        var u = RealSkin.Filled(new[] { Mathf.Min(from, to), Mathf.Max(from, to), Mathf.Clamp(front ? Line.SideFrom : Line.SideTo, Mathf.Min(from, to), Mathf.Max(from, to)) }, _ => _q.End);
        (float Y, float Out)[] profile = _q.Closed
            ? new[] { (y1, -0.05f), (y1, proud - round), (y1 - round, proud), (y0 + round, proud), (y0, proud - round), (y0, -0.05f) }
            : new[] { (y1, -0.05f), (y1, proud - round), (y1 - round * 0.3f, proud - round * 0.3f), (y1 - round, proud), (y0 + round, proud), (y0 + round * 0.3f, proud - round * 0.3f), (y0, proud - round), (y0, -0.05f) };
        var body = new CarSheet(profile.Length, u.Length, (r, c) =>
        {
            // drawn in at its end, so it does not stop as a cut plank
            float near = Mathf.Clamp(Mathf.Abs(u[c] - to) / 0.05f, 0f, 1f);
            return Point(u[c], Mathf.Clamp(profile[r].Y, Bottom, _top(ZOf(u[c]))), -(profile[r].Out * Mathf.Sqrt(1f - (1f - near) * (1f - near)))) with { Y = profile[r].Y };
        }, Point(from, (y0 + y1) * 0.5f, 0.6f));
        body.Draw(m, (_, _) => colour);
    }
}

/// <summary>Round and small parts the realistic vehicles share.</summary>
internal static class RealParts
{
    /// <summary>A small rounded piece, as finely as the level asks: a plain box on a far traffic model.</summary>
    public static void Round(MeshScratch m, Vector3 at, Vector3 size, Color colour, RealFineness q, Basis? turn = null)
    {
        if (q.Closed) m.Box(at, size, colour, turn);
        else m.RoundedBox(at, size, colour, turn, q.Full ? 6 : 4, q.Full ? 12 : 8);
    }

    /// <summary>A closed profile turned about X in <paramref name="frame"/>, drawn on both faces: a tyre, a rim. Points are (out along the axle, radius).</summary>
    public static void Lathe(MeshScratch m, Transform3D frame, int n, Color colour, bool bothFaces, params (float X, float R)[] half)
    {
        var c = colour.SrgbToLinear();
        foreach (float side in bothFaces ? new[] { 1f, -1f } : new[] { 1f })
            for (int k = 0; k + 1 < half.Length; k++)
            {
                var (a, b) = (half[k], half[k + 1]);
                Vector2 One(int q)
                {
                    var (u, v) = (half[Mathf.Clamp(q, 0, half.Length - 2)], half[Mathf.Clamp(q + 1, 1, half.Length - 1)]);
                    return new Vector2(u.R - v.R, v.X - u.X).Normalized();
                }
                var own = One(k);
                var points = new int[(n + 1) * 2];
                for (int i = 0; i <= n; i++)
                {
                    float t = Mathf.Tau * i / n;
                    var way = new Vector3(0, Mathf.Cos(t), Mathf.Sin(t));
                    for (int e = 0; e < 2; e++)
                    {
                        var p = e == 0 ? a : b;
                        var next = e == 0 ? One(k - 1) : One(k + 1);
                        var nn = own.Dot(next) > 0.6f ? (own + next).Normalized() : own;
                        points[i * 2 + e] = m.Point(frame * (new Vector3(side * p.X, 0, 0) + way * p.R), frame.Basis * (new Vector3(side * nn.X, 0, 0) + way * nn.Y), c);
                    }
                }
                for (int i = 0; i < n; i++)
                {
                    m.Join(points[i * 2], points[i * 2 + 1], points[i * 2 + 3]);
                    m.Join(points[i * 2], points[i * 2 + 3], points[i * 2 + 2]);
                }
            }
    }

    /// <summary>A round thing at <paramref name="at"/> facing <paramref name="way"/>, domed (or dished, under 0) by <paramref name="dish"/>; on both sides of the vehicle, or one.</summary>
    public static void Dish(MeshScratch m, Vector3 at, Vector3 way, float radius, float dish, Color colour, int n, int rings = 1, int sides = 0)
    {
        var right = (Mathf.Abs(way.Y) > 0.95f ? Vector3.Right : Vector3.Up.Cross(way)).Normalized();
        var up = way.Cross(right);
        var c = colour.SrgbToLinear();
        for (int side = 1; side >= -1; side -= 2)
        {
            if (sides != 0 && sides != side) continue;
            var points = new int[(rings + 1) * n];
            for (int r = 0; r <= rings; r++)
                for (int i = 0; i < n; i++)
                {
                    float a = Mathf.Tau * i / n, f = r / (float)rings;
                    var radial = right * Mathf.Cos(a) + up * Mathf.Sin(a);
                    var p = at + radial * (radius * f) + way * (dish * (1f - f * f));
                    var nrm = (way * radius + radial * (2f * dish * f)).Normalized();
                    points[r * n + i] = m.Point(new Vector3(p.X * side, p.Y, p.Z), new Vector3(nrm.X * side, nrm.Y, nrm.Z), c);
                }
            for (int r = 0; r < rings; r++)
                for (int i = 0; i < n; i++)
                {
                    int a = points[r * n + i], b = points[r * n + (i + 1) % n], d = points[(r + 1) * n + i], e = points[(r + 1) * n + (i + 1) % n];
                    m.Join(a, d, e);
                    m.Join(a, e, b);
                }
        }
    }

    /// <summary>A lens that does not light with the lamp it is part of (<c>shaders/real_car_lamp.gdshader</c>).</summary>
    public static Color Unlit(Color lens, RealFineness q) => q.Closed ? lens : lens with { A = 0.5f };
}

/// <summary>What a heavy vehicle's wheel looks like.</summary>
internal enum RealWheelKind { OffroadAlloy, OffroadSteel, Lorry }

/// <summary>The realistic styles' heavy wheels (#2967), at the sizes of <see cref="HeavyMesh.Wheels"/>.</summary>
internal static class RealWheels
{
    private static readonly Dictionary<(string, bool, RealWheelKind, CarDetail), ArrayMesh> _known = new();
    private static readonly Color Alloy = new(0.72f, 0.72f, 0.74f), Dark = new(0.2f, 0.2f, 0.22f), Iron = new(0.45f, 0.46f, 0.5f);

    /// <summary>The wheels of a section, each where the Cartoon one is.</summary>
    public static HeavyWheel[] Of(Player.SectionSpec s, float cg, RealWheelKind kind, RealFineness q) =>
        HeavyMesh.Wheels(s, cg).Select((w, i) => w with { Mesh = Mesh(s.Axles[i / 2].Tyre, s.Axles[i / 2].Twin, kind, q) }).ToArray();

    private static ArrayMesh Mesh(string tyre, bool twin, RealWheelKind kind, RealFineness q)
    {
        lock (_known)
            if (_known.TryGetValue((tyre, twin, kind, q.Detail), out var known)) return known;
        var m = new MeshScratch { Smooth = true };
        Draw(m, Transform3D.Identity, tyre, twin, kind, q);
        var made = m.Build();
        lock (_known) return _known[(tyre, twin, kind, q.Detail)] = made;
    }

    public static void Draw(MeshScratch m, Transform3D at, string tyre, bool twin, RealWheelKind kind, RealFineness q)
    {
        float r = Tyre.Radius(tyre) * 0.97f, w = Tyre.Width(tyre), rim = Tyre.RimRadius(tyre);
        int n = q.Tyre;
        // from afar a pair of tyres is one wide one
        if (q.Closed && twin) Tread(m, at, r, w + 0.015f, rim, n, kind, q);
        else foreach (float cx in twin ? new[] { -(w * 0.5f + 0.015f), w * 0.5f + 0.015f } : new[] { 0f })
        {
            var here = at * new Transform3D(Basis.Identity, new Vector3(cx, 0, 0));
            Tread(m, here, r, w * 0.5f, rim, n, kind, q);
        }
        float face = twin ? w + 0.015f : w * 0.5f;   // the outer sidewall
        if (kind == RealWheelKind.OffroadAlloy) Spokes(m, at, rim, face, n, q);
        else Disc(m, at, rim, face, n, kind, twin, q);
    }

    private static void Tread(MeshScratch m, Transform3D at, float r, float h, float rim, int n, RealWheelKind kind, RealFineness q)
    {
        bool rough = kind != RealWheelKind.Lorry;
        if (q.Closed)
        {
            RealParts.Lathe(m, at, n, HeavyMesh.Rubber, true, (0f, r), (h * 0.85f, r - 0.006f), (h, Mathf.Lerp(rim, r, 0.6f)), (h * 0.9f, rim));
            return;
        }
        float tread = rough && q.Full ? r - 0.012f : r;
        if (rough)
            RealParts.Lathe(m, at, n, HeavyMesh.Rubber, true, (0f, tread), (h * 0.8f, tread - 0.003f), (h * 0.95f, tread - 0.02f), (h * 1.03f, Mathf.Lerp(rim, r, 0.62f)),
                (h * 1.04f, Mathf.Lerp(rim, r, 0.4f)), (h * 0.98f, Mathf.Lerp(rim, r, 0.12f)), (h * 0.88f, rim));
        else
            // a lorry's: ribs round it, a square shoulder
            RealParts.Lathe(m, at, n, HeavyMesh.Rubber, true, (0f, r), (h * 0.24f, r), (h * 0.27f, r - 0.012f), (h * 0.33f, r - 0.012f), (h * 0.36f, r), (h * 0.62f, r - 0.001f),
                (h * 0.65f, r - 0.012f), (h * 0.71f, r - 0.012f), (h * 0.74f, r - 0.002f), (h * 0.94f, r - 0.006f), (h, r - 0.03f), (h * 1.03f, Mathf.Lerp(rim, r, 0.5f)),
                (h * 0.97f, Mathf.Lerp(rim, r, 0.12f)), (h * 0.88f, rim));
        if (!rough || !q.Full) return;
        // an all-terrain tread: two rows of blocks and the shoulder's lugs, staggered
        const int blocks = 30;
        for (int i = 0; i < blocks; i++)
            foreach (var (x, wide, shift, turn) in new[] { (-0.24f, 0.4f, 0f, 0.35f), (0.24f, 0.4f, 0.5f, -0.35f), (-0.78f, 0.42f, 0.5f, 0f), (0.78f, 0.42f, 0f, 0f) })
            {
                float t = Mathf.Tau * (i + shift) / blocks;
                var basis = new Basis(Vector3.Right, t) * new Basis(Vector3.Up, turn);
                float deep = Mathf.Tau * r / blocks * 0.66f, up = r - 0.012f - (Mathf.Abs(x) > 0.5f ? 0.004f : 0f);
                m.Box(at * (new Basis(Vector3.Right, t) * new Vector3(x * h, up, 0)), new Vector3(wide * h, 0.024f, deep), HeavyMesh.Rubber, at.Basis * basis);
            }
    }

    private static void Spokes(MeshScratch m, Transform3D at, float rim, float face, int n, RealFineness q)
    {
        bool light = q.Detail == CarDetail.DistantLight;   // the fewest triangles: a wheel is a tenth of the whole model
        if (light) RealParts.Lathe(m, at, n, Alloy, true, (face * 0.92f, rim + 0.006f), (face * 0.88f, rim - 0.022f));
        else RealParts.Lathe(m, at, n, Alloy, true, (face * 0.9f, rim + 0.006f), (face * 0.94f, rim - 0.004f), (face * 0.88f, rim - 0.022f));
        RealParts.Lathe(m, at, n, Dark, true, (face * 0.88f, rim - 0.022f), (0f, rim - 0.035f));
        if (!q.Closed) RealParts.Lathe(m, at, n * 2 / 3, Iron, true, (face * 0.24f, rim * 0.8f), (face * 0.24f, 0.05f));
        if (light) RealParts.Lathe(m, at, 6, Dark, true, (face * 0.7f, 0.085f), (face * 0.76f, 0f));
        else RealParts.Lathe(m, at, Mathf.Max(n / 2, 8), Dark, true, (face * 0.62f, 0.085f), (face * 0.74f, 0.07f), (face * 0.76f, 0f));
        int spokes = light ? 5 : 6;
        foreach (float side in new[] { 1f, -1f })
            for (int i = 0; i < spokes; i++)
                foreach (float off in q.Closed ? new[] { 0f } : new[] { -0.17f, 0.17f })   // a far one: a pair as one
                {
                    var rings = new List<Vector3[]>();
                    int steps = q.Full ? 3 : 1;
                    for (int k = 0; k <= steps; k++)
                    {
                        float t = k / (float)steps, rad = Mathf.Lerp(0.07f, rim - 0.014f, t), half = Mathf.Lerp(0.022f, 0.026f, t) * (q.Closed ? 2.1f : 1f);
                        float x = face * Mathf.Lerp(0.68f, 0.87f, t), turn = Mathf.Tau * i / spokes + off * Mathf.Lerp(0.55f, 1.15f, t);
                        Vector3 way = new(0, Mathf.Cos(turn), Mathf.Sin(turn)), across = new(0, -Mathf.Sin(turn), Mathf.Cos(turn));
                        Vector3 P(float u, float d) => at * (new Vector3(side * (x - d), 0, 0) + way * rad + across * u);
                        rings.Add(q.Closed ? new[] { P(-half, 0f), P(half, 0f), P(half * 0.8f, 0.045f), P(-half * 0.8f, 0.045f) } : new[] { P(-half, 0.01f), P(-half * 0.6f, 0f), P(half * 0.6f, 0f), P(half, 0.01f), P(half * 0.8f, 0.045f), P(-half * 0.8f, 0.045f) });
                    }
                    m.Loft(rings, Enumerable.Repeat(Alloy, rings[0].Length).ToArray(), Alloy, averaged: true);
                }
        if (!q.Closed) Nuts(m, at, 6, 0.05f, face * 0.75f, 0.012f, 0.009f);
    }

    /// <summary>A pressed steel wheel: the dished disc with its round holes, the hub and the nuts; a lorry's bulges out in front and is deep on a twin.</summary>
    private static void Disc(MeshScratch m, Transform3D at, float rim, float face, int n, RealWheelKind kind, bool twin, RealFineness q)
    {
        var metal = kind == RealWheelKind.Lorry ? new Color(0.66f, 0.67f, 0.7f) : HeavyMesh.Trim;
        float lip = face - 0.012f;
        // how deep the disc lies: a twin's outer wheel is a bowl, a front wheel's middle stands out nearly to the tyre
        float seat = kind != RealWheelKind.Lorry ? face * 0.55f : twin ? face - 0.155f : face - 0.075f, hub = kind != RealWheelKind.Lorry ? face * 0.72f : twin ? face - 0.06f : face - 0.015f;
        float bolt = rim * (kind == RealWheelKind.Lorry ? 0.58f : 0.42f);
        if (q.Closed && kind == RealWheelKind.Lorry)
        {
            RealParts.Lathe(m, at, n, metal, true, (lip, rim + 0.008f), (seat - 0.02f, rim - 0.036f), (seat, bolt));
            RealParts.Lathe(m, at, 8, HeavyMesh.Steel, true, (seat, bolt), (hub, bolt * 0.4f), (hub, 0f));
            return;
        }
        RealParts.Lathe(m, at, n, metal, true, (lip - 0.01f, rim + 0.008f), (lip, rim), (lip - 0.012f, rim - 0.012f), (lip - 0.05f, rim - 0.03f), (seat - 0.03f, rim - 0.036f));
        RealParts.Lathe(m, at, n, metal, true, (seat - 0.03f, rim - 0.036f), (seat - 0.01f, rim * 0.84f), (seat + 0.012f, rim * 0.72f), (seat, bolt), (seat, bolt * 0.55f));
        // the hub's cap
        RealParts.Lathe(m, at, Mathf.Max(n * 2 / 3, 8), kind == RealWheelKind.Lorry ? HeavyMesh.Steel : metal, true, (seat, bolt * 0.62f), (hub - 0.02f, bolt * 0.52f), (hub - 0.004f, bolt * 0.42f), (hub, 0f));
        if (q.Closed) return;
        int holes = kind == RealWheelKind.Lorry ? 10 : 8;
        foreach (float side in new[] { 1f, -1f })
            for (int i = 0; i < holes; i++)
            {
                // a hole is a black disc on the slope of the wheel's
                float t = Mathf.Tau * (i + 0.5f) / holes, rad = rim * 0.79f;
                var way = new Vector3(0, Mathf.Cos(t), Mathf.Sin(t));
                var n0 = new Vector3(side, 0, 0) + way * 0.18f;
                RealParts.Dish(m, at * (new Vector3(side * (seat + 0.005f), 0, 0) + way * rad), (at.Basis * n0).Normalized(), rim * (kind == RealWheelKind.Lorry ? 0.085f : 0.1f), 0f, HeavyMesh.Rubber, q.Full ? 12 : 8, sides: 1);
            }
        Nuts(m, at, kind == RealWheelKind.Lorry ? 10 : 5, bolt * 0.82f, seat, kind == RealWheelKind.Lorry ? 0.026f : 0.014f, 0.014f, q.Full ? 6 : 5);
    }

    private static void Nuts(MeshScratch m, Transform3D at, int count, float radius, float x, float high, float r, int sides = 6)
    {
        var was = m.Smooth;
        m.Smooth = false;
        foreach (float side in new[] { 1f, -1f })
            for (int i = 0; i < count; i++)
            {
                float t = Mathf.Tau * (i + 0.5f) / count;
                var p = new Vector3(side * x, radius * Mathf.Cos(t), radius * Mathf.Sin(t));
                m.Tube(at * (p - new Vector3(side * 0.004f, 0, 0)), at * (p + new Vector3(side * high, 0, 0)), r, HeavyMesh.Steel, sides);
            }
        m.Smooth = was;
    }
}
