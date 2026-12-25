using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Avatar;

/// <summary>Which triangles of a car show from outside (#2746): drawn into a depth buffer from round it. Plain arithmetic, any thread.</summary>
public static class CarRaster
{
    /// <summary>A pixel of the views (m).</summary>
    private const float Pixel = 0.02f;

    /// <summary>
    /// For each triangle of <paramref name="at"/> (three corners each, clockwise from outside) whether an eye outside sees it: twelve
    /// ways round at the height of a driver's eye, twelve from a first floor, and from straight above.
    /// </summary>
    public static bool[] Seen(Vector3[] at)
    {
        var seen = new bool[at.Length / 3];
        foreach (float up in new[] { 0.06f, 0.6f })
            for (int k = 0; k < 12; k++)
                From(at, seen, new Basis(Vector3.Up, k * Mathf.Tau / 12f + 0.13f) * new Vector3(0f, Mathf.Sin(up), Mathf.Cos(up)));
        From(at, seen, new Vector3(0.01f, 1f, 0.01f).Normalized());
        return seen;
    }

    private static void From(Vector3[] at, bool[] seen, Vector3 toEye)
    {
        var right = Vector3.Up.Cross(toEye).Normalized();
        var up = toEye.Cross(right);
        var p = new Vector3[at.Length];
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        for (int i = 0; i < at.Length; i++)
        {
            var v = new Vector3(at[i].Dot(right), at[i].Dot(up), at[i].Dot(toEye));
            p[i] = v;
            (minX, maxX, minY, maxY) = (Mathf.Min(minX, v.X), Mathf.Max(maxX, v.X), Mathf.Min(minY, v.Y), Mathf.Max(maxY, v.Y));
        }
        int w = (int)((maxX - minX) / Pixel) + 2, h = (int)((maxY - minY) / Pixel) + 2;
        var depth = new float[w * h];
        var by = new int[w * h];
        Array.Fill(depth, float.MinValue);
        Array.Fill(by, -1);
        for (int t = 0; t < seen.Length; t++)
        {
            Vector3 a = p[t * 3], b = p[t * 3 + 1], c = p[t * 3 + 2];
            // clockwise from the eye: the front
            if ((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X) >= 0f) continue;
            Fill(a, b, c, minX, minY, w, h, Pixel, (i, z) =>
            {
                if (z <= depth[i]) return;
                (depth[i], by[i]) = (z, t);
            });
        }
        foreach (int t in by)
            if (t >= 0) seen[t] = true;
        // a sliver falls between the pixels: seen if its middle is in front of what was drawn there
        for (int t = 0; t < seen.Length; t++)
        {
            if (seen[t]) continue;
            Vector3 a = p[t * 3], b = p[t * 3 + 1], c = p[t * 3 + 2];
            if ((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X) >= 0f) continue;
            var mid = (a + b + c) / 3f;
            int x = (int)((mid.X - minX) / Pixel), y = (int)((mid.Y - minY) / Pixel);
            if (mid.Z >= depth[y * w + x] - 0.004f) seen[t] = true;
        }
    }

    /// <summary>The pixels whose middles a triangle covers, each with its depth there.</summary>
    internal static void Fill(Vector3 a, Vector3 b, Vector3 c, float minX, float minY, int w, int h, float pixel, Action<int, float> put)
    {
        float area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (Mathf.Abs(area) < 1e-9f) return;
        int x0 = Math.Max(0, (int)((Mathf.Min(a.X, Mathf.Min(b.X, c.X)) - minX) / pixel - 0.5f)), x1 = Math.Min(w - 1, (int)((Mathf.Max(a.X, Mathf.Max(b.X, c.X)) - minX) / pixel + 0.5f));
        int y0 = Math.Max(0, (int)((Mathf.Min(a.Y, Mathf.Min(b.Y, c.Y)) - minY) / pixel - 0.5f)), y1 = Math.Min(h - 1, (int)((Mathf.Max(a.Y, Mathf.Max(b.Y, c.Y)) - minY) / pixel + 0.5f));
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float px = minX + (x + 0.5f) * pixel, py = minY + (y + 0.5f) * pixel;
                float u = ((b.X - px) * (c.Y - py) - (b.Y - py) * (c.X - px)) / area;
                float v = ((c.X - px) * (a.Y - py) - (c.Y - py) * (a.X - px)) / area;
                if (u < 0f || v < 0f || u + v > 1f) continue;
                put(y * w + x, u * a.Z + v * b.Z + (1f - u - v) * c.Z);
            }
    }
}

/// <summary>
/// A car's outline, measured from its own triangles (#2746): its side, its top and its two ends rastered at 2 cm, each pixel how far
/// out the car is there and what colour. What the far levels' hulls are drawn through and coloured from. Node space (−Z the front).
/// </summary>
public sealed class CarOutline
{
    private const float Pixel = 0.02f;

    private sealed class Face
    {
        public required float U0, V0;
        public required int W, H;
        public required float[] Out;
        public required (Color Colour, float Paint)[] Colour;

        public int At(float u, float v)
        {
            int x = (int)((u - U0) / Pixel), y = (int)((v - V0) / Pixel);
            return x < 0 || y < 0 || x >= W || y >= H || Out[y * W + x] == float.MinValue ? -1 : y * W + x;
        }
    }

    /// <summary>A slit this high (pixels) is a window's edge, not the air under a wing.</summary>
    private const int Gap = 4;

    private readonly Face _side, _top, _front, _back;
    private readonly float[] _line, _sill;
    public float FrontZ { get; }
    public float BackZ { get; }
    public float Bottom { get; }
    /// <summary>Where the side windows start (m).</summary>
    public float Belt { get; }

    public CarOutline(Vector3[] at, (Color, float)[] colour)
    {
        // from the car's left; both sides are alike
        _side = Draw(at, colour, p => new Vector3(p.Z, p.Y, -p.X));
        _top = Draw(at, colour, p => new Vector3(p.X, p.Z, p.Y));
        _front = Draw(at, colour, p => new Vector3(p.X, p.Y, -p.Z));
        _back = Draw(at, colour, p => new Vector3(p.X, p.Y, p.Z));
        // the side line: up from the flank to the first gap (under a wing), so a wing is not a wall
        _line = new float[_side.W];
        _sill = new float[_side.W];
        float height = _side.H * Pixel;
        int first = -1, last = -1;
        for (int x = 0; x < _side.W; x++)
        {
            int y = Nearest(x, _side.H / 2);
            if (y < 0) { _line[x] = float.NaN; continue; }
            int up = y, down = y;
            for (int over = up + 1; over <= up + Gap; over++) if (Hit(x, over)) up = over;
            for (int under = down - 1; under >= down - Gap; under--) if (Hit(x, under)) down = under;
            _line[x] = _side.V0 + (up + 1) * Pixel;
            _sill[x] = _side.V0 + down * Pixel;
            // the ends are the body's: not the number plate's, an exhaust's or a spare wheel's, which stand proud of it
            if ((up - down) * Pixel < 0.2f || !Wide(x)) continue;
            if (first < 0) first = x;
            last = x;
        }
        FrontZ = _side.U0 + first * Pixel;
        BackZ = _side.U0 + (last + 1) * Pixel;
        for (int x = first; x <= last; x++)
            if (float.IsNaN(_line[x])) (_line[x], _sill[x]) = (_line[x - 1], _sill[x - 1]);
        Close(_line, first, last);
        var sills = _sill[first..(last + 1)];
        Array.Sort(sills);
        Bottom = sills[sills.Length / 3];
        // the belt: over the middle of the car, the height at which the body draws in to the glasshouse the most
        float best = 0f;
        Belt = Bottom + 0.6f * (height + _side.V0 - Bottom);
        float roof = 0f;
        for (int x = first; x <= last; x++) roof = Mathf.Max(roof, _line[x]);
        for (float y = Bottom + 0.35f * (roof - Bottom); y < roof - 0.2f; y += Pixel)
        {
            float step = 0f;
            for (float z = Mathf.Lerp(FrontZ, BackZ, 0.4f); z < Mathf.Lerp(FrontZ, BackZ, 0.62f); z += 0.1f)
                step += HalfWidth(z, y - 0.03f) - HalfWidth(z, y + 0.05f);
            if (step > best) (best, Belt) = (step, y);
        }
    }

    /// <summary>Fills the notches in the side line narrower than a quarter of a metre (between a pillar and its window): the highest near, then the lowest of those.</summary>
    private static void Close(float[] line, int first, int last)
    {
        const int reach = 6;
        var high = new float[line.Length];
        for (int x = first; x <= last; x++)
        {
            high[x] = line[x];
            for (int k = Math.Max(first, x - reach); k <= Math.Min(last, x + reach); k++) high[x] = Mathf.Max(high[x], line[k]);
        }
        for (int x = first; x <= last; x++)
        {
            float low = float.MaxValue;
            for (int k = Math.Max(first, x - reach); k <= Math.Min(last, x + reach); k++) low = Mathf.Min(low, high[k]);
            line[x] = low;
        }
    }

    /// <summary>From above, the car is at this column of the side view over half as wide as it gets, its bumpers left out (under a third of its height).</summary>
    private bool Wide(int column)
    {
        float least = _side.V0 + _side.H * Pixel * 0.35f;
        int y = (int)((_side.U0 + (column + 0.5f) * Pixel - _top.V0) / Pixel), n = 0;
        if (y < 0 || y >= _top.H) return false;
        for (int x = 0; x < _top.W; x++)
            if (_top.Out[y * _top.W + x] > least) n++;
        return n * 2 > _top.W;
    }

    private bool Hit(int x, int y) => y >= 0 && y < _side.H && _side.Out[y * _side.W + x] != float.MinValue;

    private int Nearest(int x, int y)
    {
        for (int d = 0; d < _side.H; d++)
        {
            if (Hit(x, y + d)) return y + d;
            if (Hit(x, y - d)) return y - d;
        }
        return -1;
    }

    private static Face Draw(Vector3[] at, (Color, float)[] colour, Func<Vector3, Vector3> to)
    {
        var p = new Vector3[at.Length];
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        for (int i = 0; i < at.Length; i++)
        {
            var v = p[i] = to(at[i]);
            (minX, maxX, minY, maxY) = (Mathf.Min(minX, v.X), Mathf.Max(maxX, v.X), Mathf.Min(minY, v.Y), Mathf.Max(maxY, v.Y));
        }
        int w = (int)((maxX - minX) / Pixel) + 1, h = (int)((maxY - minY) / Pixel) + 1;
        var face = new Face { U0 = minX, V0 = minY, W = w, H = h, Out = new float[w * h], Colour = new (Color, float)[w * h] };
        Array.Fill(face.Out, float.MinValue);
        for (int t = 0; t < at.Length; t += 3)
        {
            Vector3 a = p[t], b = p[t + 1], c = p[t + 2];
            // only what faces the way the view looks from
            var n = (at[t + 2] - at[t]).Cross(at[t + 1] - at[t]);
            if (to(n).Z <= 0f) continue;
            var paint = colour[t];
            CarRaster.Fill(a, b, c, minX, minY, w, h, Pixel, (i, z) =>
            {
                if (z > face.Out[i]) (face.Out[i], face.Colour[i]) = (z, paint);
            });
        }
        return face;
    }

    /// <summary>Half the car's width at <paramref name="z"/>, <paramref name="y"/> (m): the nearest measured point's where that one is a hole.</summary>
    public float HalfWidth(float z, float y)
    {
        for (int d = 0; d < 30; d++)
            foreach (var (u, v) in new[] { (z, y - d * Pixel), (z, y + d * Pixel), (z - d * Pixel, y), (z + d * Pixel, y) })
                if (_side.At(u, v) is var i and >= 0 && _side.Out[i] > 0.1f) return _side.Out[i];
        return 0.6f;
    }

    public float TopAt(float z) => _line[Math.Clamp((int)((z - _side.U0) / Pixel), Math.Max(0, (int)((FrontZ - _side.U0) / Pixel)), Math.Min(_line.Length - 1, (int)((BackZ - _side.U0) / Pixel) - 1))];

    /// <summary>The stations a hull needs to keep to <paramref name="tolerance"/> (m) of the side line, front to back (Douglas-Peucker).</summary>
    public float[] Stations(float tolerance)
    {
        int n = Math.Max(2, (int)((BackZ - FrontZ) / Pixel));
        float Z(int i) => Mathf.Lerp(FrontZ + 0.005f, BackZ - 0.005f, i / (float)n);
        var keep = new SortedSet<int> { 0, n };
        void Split(int a, int b)
        {
            float ya = TopAt(Z(a)), yb = TopAt(Z(b)), worst = tolerance;
            int at = -1;
            for (int i = a + 1; i < b; i++)
            {
                float off = Mathf.Abs(TopAt(Z(i)) - Mathf.Lerp(ya, yb, (i - a) / (float)(b - a)));
                if (off > worst) (worst, at) = (off, i);
            }
            if (at < 0) return;
            keep.Add(at);
            Split(a, at);
            Split(at, b);
        }
        Split(0, n);
        var z = new List<float>();
        // two close together are both kept only where the line steps between them
        foreach (int i in keep)
            if (z.Count == 0 || i == n || Z(i) - z[^1] > 0.05f || Mathf.Abs(TopAt(Z(i)) - TopAt(z[^1])) > tolerance) z.Add(Z(i));
        return z.ToArray();
    }

    /// <summary>The car's half section at <paramref name="z"/>, sill first: (half width, height), three points or four.</summary>
    public Vector2[] Ring(float z, int points)
    {
        float inside = Mathf.Clamp(z, FrontZ + 0.05f, BackZ - 0.05f), top = TopAt(z);
        float belt = Mathf.Min(Belt, top - 0.05f), sill = Mathf.Min(Bottom, belt - 0.1f);
        float roof = HalfWidth(inside, top - 0.06f);
        if (top < Belt + 0.12f) roof = Mathf.Max(0.3f, HalfWidth(inside, belt) - 0.05f);
        var low = new Vector2(Flank(inside, sill + 0.12f), sill);
        var high = new Vector2(HalfWidth(inside, belt - 0.03f), belt);
        var over = new Vector2(Mathf.Min(roof, high.X), top);
        if (points == 3) return new[] { low, high, over };
        float mid = (sill + belt) * 0.5f;
        return new[] { low, new Vector2(Flank(inside, mid), mid), high, over };
    }

    /// <summary>As <see cref="HalfWidth"/>, the wheel arches bridged: the widest half a metre round that is not at the car's end.</summary>
    private float Flank(float z, float y)
    {
        float here = HalfWidth(z, y), most = here;
        for (int k = -5; k <= 5; k++)
            if (z + k * 0.1f is var at && at > FrontZ && at < BackZ) most = Mathf.Max(most, HalfWidth(at, y));
        // a rounded corner draws in a little; an arch opens on the inside of the body
        return here > most - 0.12f ? here : most;
    }

    /// <summary>
    /// The colour of a patch: the mean of its larger part, the painted or the rest. A window's frame greys it otherwise, and a
    /// white car's glasshouse fades at the switch.
    /// </summary>
    private static (Color, float) Mean(Face f, float u0, float u1, Func<float, (float, float)> span)
    {
        var (painted, rest) = ((Sum: new Color(0f, 0f, 0f), Paint: 0f, Count: 0), (Sum: new Color(0f, 0f, 0f), Paint: 0f, Count: 0));
        if (u0 > u1) (u0, u1) = (u1, u0);
        for (float u = u0 + Pixel * 0.5f; u < u1; u += Pixel)
        {
            var (v0, v1) = span(u);
            for (float v = v0 + Pixel * 0.5f; v < v1; v += Pixel)
                if (f.At(u, v) is var i and >= 0)
                {
                    ref var into = ref rest;
                    if (f.Colour[i].Paint > 0.5f) into = ref painted;
                    into = (into.Sum + f.Colour[i].Colour, into.Paint + f.Colour[i].Paint, into.Count + 1);
                }
        }
        var most = painted.Count >= rest.Count ? painted : rest;
        if (most.Count == 0) return (new Color(0.02f, 0.02f, 0.02f), 0f);
        var mean = most.Sum / most.Count;
        return (new Color(mean.R, mean.G, mean.B), most.Paint / most.Count);
    }

    /// <summary>The mean colour of the flank between two stations and two lines from the first to the second.</summary>
    public (Color, float) SideColour(float za, float zb, float a0, float a1, float b0, float b1) =>
        Mean(_side, za, zb, z => { float t = (z - za) / (zb - za); return (Mathf.Lerp(a0, b0, t), Mathf.Lerp(a1, b1, t)); });

    public (Color, float) TopColour(float za, float zb) => Mean(_top, -0.5f, 0.5f, _ => (za, zb));

    public (Color, float) EndColour(bool front, float y0, float y1) => Mean(front ? _front : _back, -0.85f, 0.85f, _ => (y0, y1));
}
