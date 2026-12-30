using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace UnitSport.Terrain;

/// <summary>
/// A door and the windows of its wall (#3267). The shader draws the windows from a grid baked into the wall, which knows no doors:
/// a door set anywhere in it left half a window beside its frame. Here a door is centred on a window's axis, and every window its
/// frame touches goes away whole, under a patch of the same wall. Plain arithmetic, unit-tested; the grids come from
/// <see cref="BuildingMeshBuilder.WindowGrids(Format.Building, HouseRowRule.House[], uint)"/>, the patch's own from the mesh the shader reads.
/// </summary>
public static class DoorWindows
{
    /// <summary>The door frame's width beside and over its opening (<c>AppendDoor</c>), and how far the patch stands off the wall, m.</summary>
    public const float Jamb = 0.12f, StandOff = 0.015f;

    /// <summary>A window's sill and head in its storey, as shares of it: a little more than building.gdshaderinc's wlo.y and whi.y.</summary>
    public const float Sill = 0.29f, Head = 0.78f;

    /// <summary>A door wider than this may also stand on the pier between two windows, where it touches neither, m.</summary>
    public const float WideDoor = 1.5f;

    /// <summary>The window columns of a stretch of wall along a line: where they start, one's width, how many, and a window's sides as shares of its column.</summary>
    public readonly record struct Columns(float From, float Width, int Count, float Lo, float Hi);

    /// <summary>How many windows the stretch from <paramref name="from"/> to <paramref name="to"/> touches.</summary>
    public static int Touched(IReadOnlyList<Columns> walls, float from, float to)
    {
        int n = 0;
        foreach (var w in walls)
            for (int c = 0; c < w.Count; c++)
                if (w.From + (c + w.Hi) * w.Width > from && w.From + (c + w.Lo) * w.Width < to) n++;
        return n;
    }

    /// <summary>
    /// Where a door meant for <paramref name="at"/> may stand so that it leaves no half window, nearest first: on a window's axis, or, a
    /// wide one, on a pier it fits. Within <paramref name="reach"/>; empty on a wall without windows.
    /// </summary>
    public static List<float> Places(IReadOnlyList<Columns> walls, float at, float doorWidth, float reach)
    {
        var places = new List<float>();
        float half = doorWidth / 2 + Jamb;
        foreach (var w in walls)
        {
            for (int c = 0; c < w.Count; c++) places.Add(w.From + (c + 0.5f) * w.Width);
            for (int c = 1; doorWidth > WideDoor && c < w.Count; c++)
                if (w.From + c * w.Width is var pier && Touched(walls, pier - half, pier + half) == 0) places.Add(pier);
        }
        return places.Where(p => MathF.Abs(p - at) <= reach).OrderBy(p => MathF.Abs(p - at)).ThenBy(p => p).ToList();
    }

    /// <summary>A door in its wall's own window grid: u metres along it (the shader's, stretched), v storeys. The frame's outer edges, and the opening the patch leaves free.</summary>
    public readonly record struct InGrid(float U0, float U1, float V0, float V1, float Open0, float Open1, float OpenTop);

    /// <summary>
    /// The rectangles of the grid (u0, u1, v0, v1) that hide every window the door's frame touches: those windows' whole cells, but for the
    /// door's own opening, and nothing outside <paramref name="free"/> (another shop's glass on the same wall). Empty when it touches none.
    /// </summary>
    public static List<(float U0, float U1, float V0, float V1)> Patches(InGrid d, float pitch, float lo, float hi, (float From, float To) free)
    {
        var patches = new List<(float, float, float, float)>();
        int first = int.MaxValue, last = int.MinValue, low = int.MaxValue, high = int.MinValue;
        for (int c = (int)MathF.Floor(d.U0 / pitch); c <= (int)MathF.Floor(d.U1 / pitch); c++)
            if ((c + hi) * pitch > d.U0 && (c + lo) * pitch < d.U1) (first, last) = (Math.Min(first, c), Math.Max(last, c));
        for (int r = Math.Max(0, (int)MathF.Floor(d.V0)); r <= (int)MathF.Floor(d.V1); r++)
            if (r + Head > d.V0 && r + Sill < d.V1) (low, high) = (Math.Min(low, r), Math.Max(high, r));
        if (last < first || high < low) return patches;
        float u0 = MathF.Max(first * pitch, free.From), u1 = MathF.Min((last + 1) * pitch, free.To), v0 = low + 0.02f, v1 = high + 0.98f;
        Add(u0, MathF.Min(u1, d.Open0), v0, v1);
        Add(MathF.Max(u0, d.Open1), u1, v0, v1);
        Add(MathF.Max(u0, d.Open0), MathF.Min(u1, d.Open1), MathF.Max(v0, d.OpenTop), v1);
        return patches;

        void Add(float a, float b, float c, float e) { if (b - a > 1e-3f && e - c > 1e-3f) patches.Add((a, b, c, e)); }
    }

    /// <summary>The part of a wall triangle inside a rectangle of its grid, as a convex polygon; empty when none is.</summary>
    public static List<(Vector3 P, Vector2 Uv)> Clip((Vector3 P, Vector2 Uv) a, (Vector3 P, Vector2 Uv) b, (Vector3 P, Vector2 Uv) c, (float U0, float U1, float V0, float V1) r)
    {
        var poly = new List<(Vector3 P, Vector2 Uv)> { a, b, c };
        Cut(p => p.X - r.U0); Cut(p => r.U1 - p.X); Cut(p => p.Y - r.V0); Cut(p => r.V1 - p.Y);
        return poly.Count < 3 ? [] : poly;

        void Cut(Func<Vector2, float> inside)
        {
            var kept = new List<(Vector3, Vector2)>(poly.Count + 1);
            for (int i = 0; i < poly.Count; i++)
            {
                var (p, q) = (poly[i], poly[(i + 1) % poly.Count]);
                float dp = inside(p.Uv), dq = inside(q.Uv);
                if (dp >= 0) kept.Add(p);
                if (dp >= 0 != dq >= 0) { float s = dp / (dp - dq); kept.Add((p.P.Lerp(q.P, s), p.Uv.Lerp(q.Uv, s))); }
            }
            poly = kept;
        }
    }
}
