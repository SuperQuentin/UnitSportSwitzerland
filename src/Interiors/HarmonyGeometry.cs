using System.Numerics;

namespace UnitSport.Interiors;

// Furnishing rules of a custom interior (#2486): the pure half (no Godot, so the unit tier runs it). HarmonyRules is the rule
// table and the scorer, HarmonyPlacer the candidate search; InteriorGenerator.Harmony turns a plan's rooms into these records.

/// <summary>What a room is for, as far as the rules go.</summary>
public enum HKind { Other, Living, Bedroom, Office, Kitchen, Dining, Bathroom, Hall }

/// <summary>What a piece is, as far as the rules go: the pieces the rules look at, and the rest by height.</summary>
public enum HRole
{
    Other, Bed, Sofa, Desk, Table, Stove, Fridge, Sink, Counter, Toilet, Tv, Mirror, Armchair, CoffeeTable, Chair, Nightstand,
    Plant, Rug, Painting, Curtain, Lamp, Candles, Vase, Clock, Shelf, Aquarium, Bowl, Cushions,
}

/// <summary>The five elements of the design tradition a piece stands for (see docs/notes/tools/custom-interiors.md).</summary>
[Flags]
public enum HElement { None = 0, Wood = 1, Fire = 2, Earth = 4, Metal = 8, Water = 16 }

/// <summary>A door, an arch or a window on a room's wall: its middle on the wall line, the way into the room, its size.</summary>
public sealed record HOpening(bool Window, bool Arch, Vector2 At, Vector2 In, float Width, float Sill, float Top)
{
    /// <summary>The wall's direction.</summary>
    public Vector2 Along => new(-In.Y, In.X);
    /// <summary>A point a step inside the room, where a person stands coming through.</summary>
    public Vector2 Inside(float d = 0.2f) => At + In * d;
}

/// <summary>A piece in the plan frame: <c>Turns</c> as in <c>FurniturePlan</c> (0: back to -Z, front toward +Z).</summary>
public sealed record HPiece(HRole Role, float X, float Z, float W, float D, float H, float Lift, int Turns, HElement Element = HElement.None)
{
    /// <summary>The way it faces (a person sits looking the other way, at it).</summary>
    public Vector2 Front => HGeo.Dir(Turns);
    public Vector2 Back => -Front;
    public Vector2 Centre => new(X, Z);
    public float HalfX => (Turns & 1) == 1 ? D / 2 : W / 2;
    public float HalfZ => (Turns & 1) == 1 ? W / 2 : D / 2;
    public HRect Rect => new(X - HalfX, Z - HalfZ, X + HalfX, Z + HalfZ);
    /// <summary>Whether it stands on the floor and is more than a mat: what a person walks round.</summary>
    public bool OnFloor => Lift < 0.05f && H > 0.05f && Role is not (HRole.Painting or HRole.Curtain or HRole.Clock or HRole.Rug);
}

/// <summary>An axis-aligned rectangle of the plan.</summary>
public readonly record struct HRect(float X0, float Z0, float X1, float Z1)
{
    public Vector2 Centre => new((X0 + X1) / 2, (Z0 + Z1) / 2);
    public bool Overlaps(HRect o, float gap = 0) => X0 < o.X1 + gap && X1 > o.X0 - gap && Z0 < o.Z1 + gap && Z1 > o.Z0 - gap;
    public bool Contains(Vector2 p, float grow = 0) => p.X >= X0 - grow && p.X <= X1 + grow && p.Y >= Z0 - grow && p.Y <= Z1 + grow;
    public HRect Grow(float g) => new(X0 - g, Z0 - g, X1 + g, Z1 + g);
    /// <summary>The gap between two rectangles, 0 where they touch or overlap.</summary>
    public float Gap(HRect o) => MathF.Sqrt(MathF.Pow(MathF.Max(0, MathF.Max(X0 - o.X1, o.X0 - X1)), 2) + MathF.Pow(MathF.Max(0, MathF.Max(Z0 - o.Z1, o.Z0 - Z1)), 2));
    /// <summary>Whether the segment a-b passes through it.</summary>
    public bool Crosses(Vector2 a, Vector2 b)
    {
        float t0 = 0, t1 = 1, dx = b.X - a.X, dz = b.Y - a.Y;
        return Clip(-dx, a.X - X0) && Clip(dx, X1 - a.X) && Clip(-dz, a.Y - Z0) && Clip(dz, Z1 - a.Y);
        bool Clip(float p, float q)
        {
            if (MathF.Abs(p) < 1e-9f) return q >= 0;
            float t = q / p;
            if (p < 0) { if (t > t1) return false; t0 = MathF.Max(t0, t); }
            else { if (t < t0) return false; t1 = MathF.Min(t1, t); }
            return true;
        }
    }
}

/// <summary>A room's plan for the rules: its core rectangle (where furniture stands), its real polygon and its openings.</summary>
public sealed class HRoom
{
    public HKind Kind;
    public float X0, Z0, X1, Z1;
    /// <summary>What the room really covers (an L, an angled wall); the rectangle when it is plain.</summary>
    public Vector2[] Poly = [];
    public List<HOpening> Openings = new();
    /// <summary>Wall stretches the room shares with a toilet or a bathroom.</summary>
    public List<(Vector2 A, Vector2 B)> ToiletWalls = new();
    /// <summary>The opening people come in by (an index into <see cref="Openings"/>); -1: the first door.</summary>
    public int MainDoor = -1;
    /// <summary>Hangs a decor piece's sill over a wall or a piece: the height of the room's ceiling.</summary>
    public float Ceiling = 2.5f;

    private Vector2? _free;

    public HRect Core => new(X0, Z0, X1, Z1);

    /// <summary>The middle of the room's free floor: the mean of the points of its core rectangle that are inside its polygon.</summary>
    public Vector2 FreeCentre()
    {
        if (_free is { } f) return f;
        Vector2 sum = Vector2.Zero;
        int n = 0;
        for (float x = X0 + 0.15f; x < X1; x += 0.3f)
            for (float z = Z0 + 0.15f; z < Z1; z += 0.3f)
                if (Contains(new Vector2(x, z))) { sum += new Vector2(x, z); n++; }
        return (_free = n == 0 ? Core.Centre : sum / n).Value;
    }
    public float Area => HGeo.Area(Poly.Length >= 3 ? Poly : HGeo.RectPoly(Core));
    public IEnumerable<HOpening> Doors => Openings.Where(o => !o.Window);
    public IEnumerable<HOpening> Windows => Openings.Where(o => o.Window);

    public HOpening? Main
    {
        get
        {
            if (MainDoor >= 0 && MainDoor < Openings.Count && !Openings[MainDoor].Window) return Openings[MainDoor];
            return Doors.FirstOrDefault(o => !o.Arch) ?? Doors.FirstOrDefault();
        }
    }

    private Vector2[] P => Poly.Length >= 3 ? Poly : HGeo.RectPoly(Core);

    public bool Contains(Vector2 p) => HGeo.Contains(P, p) || EdgeDistance(p) < 0.02f;

    public float EdgeDistance(Vector2 p)
    {
        var poly = P;
        float best = float.MaxValue;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++) best = MathF.Min(best, HGeo.SegDistance(poly[j], poly[i], p));
        return best;
    }

    /// <summary>Whether nothing of the room's own walls stands between two points (both inside it).</summary>
    public bool Los(Vector2 a, Vector2 b)
    {
        var poly = P;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            if (HGeo.Properly(a, b, poly[j], poly[i])) return false;
        return true;
    }

    /// <summary>The distance along <paramref name="dir"/> from <paramref name="o"/> to the room's wall, and where.</summary>
    public float Ray(Vector2 o, Vector2 dir, out Vector2 hit)
    {
        var poly = P;
        float best = float.MaxValue;
        hit = o;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
        {
            var a = poly[j];
            var e = poly[i] - a;
            float den = dir.X * e.Y - dir.Y * e.X;
            if (MathF.Abs(den) < 1e-9f) continue;
            var ao = a - o;
            float t = (ao.X * e.Y - ao.Y * e.X) / den, s = (ao.X * dir.Y - ao.Y * dir.X) / den;
            if (t > 1e-4f && s >= -1e-4f && s <= 1 + 1e-4f && t < best) { best = t; hit = o + dir * t; }
        }
        return best;
    }

    /// <summary>The opening whose stretch of wall holds <paramref name="p"/> (within <paramref name="reach"/> of the wall line), if any.</summary>
    public HOpening? OpeningAt(Vector2 p, float reach = 0.35f, float slack = 0.05f)
    {
        foreach (var o in Openings)
            if (MathF.Abs((p - o.At).Dot(o.Along)) <= o.Width / 2 + slack && MathF.Abs((p - o.At).Dot(o.In)) <= reach) return o;
        return null;
    }

    /// <summary>
    /// What stands along the segment a-b, <paramref name="shift"/> out of it: the share of it on a wall with no door or arch in it,
    /// and whether a window or a door is on it.
    /// </summary>
    public (float Solid, bool Window, bool Door) Cover(Vector2 a, Vector2 b, Vector2 shift)
    {
        float len = (b - a).Length();
        int n = Math.Max(3, (int)(len / 0.1f) + 1), solid = 0;
        bool window = false, door = false;
        for (int i = 0; i < n; i++)
        {
            var q = a + (b - a) * ((i + 0.5f) / n) + shift;
            bool wall = EdgeDistance(q) <= 0.22f;
            var o = OpeningAt(q, 0.4f);
            if (o is { Window: true }) window = true;
            else if (o != null) door = true;
            if (wall && o == null) solid++;
        }
        return ((float)solid / n, window, door);
    }

    /// <summary>The grid cell (column 0 left .. 2 right, row 0 near .. 2 far) of a point, laid from the main door; null with no door or off the room.</summary>
    public (int Col, int Row)? Bagua(Vector2 p)
    {
        if (Main is not { } door) return null;
        var (right, n) = Frame(door);
        var (u0, u1, v0, v1) = Span(door);
        float u = (p - door.At).Dot(right), v = (p - door.At).Dot(n);
        if (u1 - u0 < 0.3f || v1 - v0 < 0.3f) return null;
        return (Math.Clamp((int)(3 * (u - u0) / (u1 - u0)), 0, 2), Math.Clamp((int)(3 * (v - v0) / (v1 - v0)), 0, 2));
    }

    /// <summary>The middle of a Bagua cell in the plan, null when the room does not reach it (an L's missing arm).</summary>
    public Vector2? BaguaCentre(int col, int row)
    {
        if (Main is not { } door) return null;
        var (right, n) = Frame(door);
        var (u0, u1, v0, v1) = Span(door);
        float u = u0 + (u1 - u0) * (col + 0.5f) / 3, v = v0 + (v1 - v0) * (row + 0.5f) / 3;
        var q = door.At + right * u + n * v;
        return Contains(q) ? q : null;
    }

    private static (Vector2 Right, Vector2 N) Frame(HOpening door) => (new Vector2(-door.In.Y, door.In.X), door.In);

    private (float, float, float, float) Span(HOpening door)
    {
        var (right, n) = Frame(door);
        float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
        foreach (var c in P)
        {
            float u = (c - door.At).Dot(right), v = (c - door.At).Dot(n);
            u0 = MathF.Min(u0, u); u1 = MathF.Max(u1, u); v0 = MathF.Min(v0, v); v1 = MathF.Max(v1, v);
        }
        return (u0, u1, v0, v1);
    }
}

/// <summary>Small 2D helpers.</summary>
public static class HGeo
{
    /// <summary>The way a piece with these quarter turns faces: 0 toward +Z, 1 toward +X, 2 toward -Z, 3 toward -X.</summary>
    public static Vector2 Dir(int turns) => (turns & 3) switch { 0 => new(0, 1), 1 => new(1, 0), 2 => new(0, -1), _ => new(-1, 0) };

    public static float Dot(this Vector2 a, Vector2 b) => a.X * b.X + a.Y * b.Y;

    public static float DistanceTo(this Vector2 a, Vector2 b) => (a - b).Length();

    public static Vector2[] RectPoly(HRect r) => [new(r.X0, r.Z0), new(r.X1, r.Z0), new(r.X1, r.Z1), new(r.X0, r.Z1)];

    public static float Area(Vector2[] p)
    {
        float a = 0;
        for (int i = 0, j = p.Length - 1; i < p.Length; j = i++) a += p[j].X * p[i].Y - p[i].X * p[j].Y;
        return MathF.Abs(a) / 2;
    }

    public static bool Contains(Vector2[] p, Vector2 q)
    {
        bool inside = false;
        for (int i = 0, j = p.Length - 1; i < p.Length; j = i++)
            if ((p[i].Y > q.Y) != (p[j].Y > q.Y) && q.X < (p[j].X - p[i].X) * (q.Y - p[i].Y) / (p[j].Y - p[i].Y) + p[i].X)
                inside = !inside;
        return inside;
    }

    public static float SegDistance(Vector2 a, Vector2 b, Vector2 q)
    {
        var ab = b - a;
        float len2 = ab.LengthSquared();
        float t = len2 < 1e-12f ? 0 : Math.Clamp((q - a).Dot(ab) / len2, 0, 1);
        return ((a + ab * t) - q).Length();
    }

    /// <summary>Whether a-b crosses c-d through both their insides (touching ends do not count).</summary>
    public static bool Properly(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        float d1 = Cross(b - a, c - a), d2 = Cross(b - a, d - a), d3 = Cross(d - c, a - c), d4 = Cross(d - c, b - c);
        const float e = 1e-4f;
        return (d1 > e && d2 < -e || d1 < -e && d2 > e) && (d3 > e && d4 < -e || d3 < -e && d4 > e);
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    /// <summary>The angle, degrees, between two directions.</summary>
    public static float AngleBetween(Vector2 a, Vector2 b)
    {
        float d = a.Dot(b) / MathF.Max(1e-6f, a.Length() * b.Length());
        return MathF.Acos(Math.Clamp(d, -1, 1)) * 180f / MathF.PI;
    }
}
