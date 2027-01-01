using Godot;
using UnitSport.Airports.Terminal;

namespace UnitSport.Airports.People;

/// <summary>What somebody in a terminal does from one moment to the next.</summary>
public enum CrowdAct : byte
{
    /// <summary>Not to be seen: in the toilets, on the aircraft.</summary>
    Hidden,
    Walk, Stand,
    /// <summary>In a line, shifting from foot to foot.</summary>
    Queue,
    /// <summary>Carried by a moving stair.</summary>
    Ride,
    Sit,
    /// <summary>Hands busy at something in front: a kiosk, a desk's scale, a tray.</summary>
    Busy,
    /// <summary>Behind a counter, sitting on its stool or standing at it.</summary>
    ClerkSits, ClerkStands,
}

/// <summary>What they have with them.</summary>
public enum CrowdCarry : byte
{
    None, Cabin, Case, Cart, LoadedCart,
    /// <summary>A board with a name on it, held up by who waits for somebody (#3251).</summary>
    Board,
}

/// <summary>From <see cref="T"/> until the next key somebody does this, moving straight to the next key's place.</summary>
public struct CrowdKey
{
    /// <summary>Milliseconds from the day's start (<see cref="CrowdPlan.When"/>).</summary>
    public int T;
    /// <summary>The plan's frame, <see cref="Y"/> over the ground floor.</summary>
    public float X, Y, Z;
    /// <summary>Where they look (<see cref="Terminal.Turn.Facing"/>); NaN: where they walk.</summary>
    public float Yaw;
    public CrowdAct Act;
    public CrowdCarry Carry;
}

/// <summary>Where a track is at a moment.</summary>
public struct CrowdPose
{
    public Vector3 At;
    public float Yaw;
    /// <summary>Metres a second it moves, and the metres it has walked since its way began: for the stride.</summary>
    public float Speed, Gone;
    public CrowdAct Act;
    public CrowdCarry Carry;
}

/// <summary>A way through time: a person's, a bag's or a tray's.</summary>
public sealed class CrowdTrack
{
    /// <summary>Which it is among all, the same on every peer: its looks come from it.</summary>
    public required ulong Id { get; init; }
    public required CrowdKey[] Keys { get; init; }
    /// <summary>Metres gone at each key.</summary>
    private float[]? _gone;

    public int From => Keys[0].T;
    public int To => Keys[^1].T;

    /// <summary>Where it is at <paramref name="t"/>; false before and after it. <paramref name="hint"/> is where the last search ended.</summary>
    public bool At(int t, ref int hint, out CrowdPose pose)
    {
        pose = default;
        var k = Keys;
        if (t < k[0].T || t >= k[^1].T) return false;
        if (hint < 0 || hint >= k.Length - 1 || k[hint].T > t) hint = 0;
        if (k[hint + 1].T <= t)
        {
            int lo = hint + 1, hi = k.Length - 1;
            while (hi - lo > 1) { int mid = (lo + hi) / 2; if (k[mid].T <= t) lo = mid; else hi = mid; }
            hint = lo;
        }
        ref readonly var a = ref k[hint];
        ref readonly var b = ref k[hint + 1];
        float span = (b.T - a.T) / 1000f, u = span > 0 ? (t - a.T) / 1000f / span : 0;
        float dx = b.X - a.X, dz = b.Z - a.Z, len = MathF.Sqrt(dx * dx + dz * dz);
        pose.At = new Vector3(a.X + dx * u, a.Y + (b.Y - a.Y) * u, a.Z + dz * u);
        pose.Act = a.Act;
        pose.Carry = a.Carry;
        pose.Speed = span > 0 ? len / span : 0;
        pose.Gone = Gone[hint] + len * u;
        pose.Yaw = !float.IsNaN(a.Yaw) ? a.Yaw : len > 0.01f ? Terminal.PlanMath.Atan2(dx, dz) : Heading(hint);
        return true;
    }

    private float[] Gone
    {
        get
        {
            if (_gone != null) return _gone;
            var g = new float[Keys.Length];
            for (int i = 1; i < g.Length; i++)
            {
                float dx = Keys[i].X - Keys[i - 1].X, dz = Keys[i].Z - Keys[i - 1].Z;
                g[i] = g[i - 1] + MathF.Sqrt(dx * dx + dz * dz);
            }
            return _gone = g;
        }
    }

    /// <summary>Standing still without a way to look: as they came.</summary>
    private float Heading(int i)
    {
        for (; i > 0; i--)
        {
            if (!float.IsNaN(Keys[i - 1].Yaw)) return Keys[i - 1].Yaw;
            float dx = Keys[i].X - Keys[i - 1].X, dz = Keys[i].Z - Keys[i - 1].Z;
            if (dx * dx + dz * dz > 1e-4f) return Terminal.PlanMath.Atan2(dx, dz);
        }
        return 0;
    }
}

/// <summary>Dice every peer throws the same: whole numbers only (splitmix64).</summary>
public struct CrowdDice(ulong seed)
{
    private ulong _s = seed;

    public ulong Roll()
    {
        ulong z = _s += 0x9E3779B97F4A7C15;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
        return z ^ (z >> 31);
    }

    /// <summary>0 to <paramref name="n"/> - 1.</summary>
    public int Next(int n) => n <= 1 ? 0 : (int)(Roll() % (ulong)n);
    public int Between(int a, int b) => a + Next(b - a + 1);
    public bool Chance(int percent) => Next(100) < percent;

    /// <summary>A number of a text's, the same on every platform.</summary>
    public static ulong Seed(string s, int more = 0)
    {
        ulong h = 14695981039346656037;
        foreach (char c in s) h = (h ^ c) * 1099511628211;
        return new CrowdDice(h + (ulong)(uint)more * 0x9E3779B97F4A7C15).Roll();
    }
}

/// <summary>The floor somebody standing takes (#3255): their body, and beside or before it what they hold.</summary>
public readonly record struct CrowdStand(Vector2 At, float Yaw, CrowdCarry Carry)
{
    /// <summary>A body's half width, and how near two people stand, m.</summary>
    public const float Body = 0.22f, Apart = 0.55f;

    /// <summary>What is held, from who holds it: to the right and ahead, m. The game's check compares it with the models.</summary>
    public static Rect2? Held(CrowdCarry carry) => carry switch
    {
        CrowdCarry.Cart or CrowdCarry.LoadedCart => new Rect2(-0.32f, 0.2f, 0.64f, 1.3f),
        CrowdCarry.Case or CrowdCarry.Cabin => new Rect2(0.2f, -0.27f, 0.32f, 0.6f),
        _ => null,
    };

    // (the same sums on every peer)
    private Vector2 Ahead => new Turn(default, Yaw).AxisZ;
    private Vector2 Right => -new Turn(default, Yaw).AxisX;

    /// <summary>The four corners of what is held, on the floor.</summary>
    public Vector2[] Corners()
    {
        if (Held(Carry) is not { } r) return [];
        var (at, x, z) = (At, Right, Ahead);
        return [.. new[] { r.Position, new Vector2(r.End.X, r.Position.Y), r.End, new Vector2(r.Position.X, r.End.Y) }.Select(c => at + x * c.X + z * c.Y)];
    }

    /// <summary>How far a point is from what is held; infinite when that is nothing.</summary>
    public float Off(Vector2 p)
    {
        if (Held(Carry) is not { } r) return float.PositiveInfinity;
        var d = p - At;
        var q = new Vector2(d.Dot(Right), d.Dot(Ahead));
        return q.DistanceTo(q.Clamp(r.Position, r.End));
    }

    /// <summary>Whether both have their room: no body in the other, none in what the other holds, and the two things apart.</summary>
    public bool Clear(in CrowdStand o) => At.DistanceTo(o.At) >= Apart && Off(o.At) >= Body && o.Off(At) >= Body && !Cross(Corners(), o.Corners());

    private static bool Cross(Vector2[] a, Vector2[] b)
    {
        if (a.Length == 0 || b.Length == 0) return false;
        foreach (var c in new[] { a, b })
            for (int i = 0; i < 2; i++)
            {
                var axis = c[i + 1] - c[i];
                if (a.Max(p => p.Dot(axis)) < b.Min(p => p.Dot(axis)) || b.Max(p => p.Dot(axis)) < a.Min(p => p.Dot(axis))) return false;
            }
        return true;
    }
}
