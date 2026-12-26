using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// Half of a car's outline seen from above (#310), from the middle of the nose round the right-hand side (+X authored) to
/// the middle of the tail: a rounded end, a side whose half width follows the car, a rounded end. Walked by length.
/// </summary>
internal sealed class CarPlanLine
{
    private readonly Vector2[] _at;   // (x, z)
    private readonly Vector2[] _out;
    private readonly float[] _s;
    /// <summary>Where the side starts behind the nose's corner and ends before the tail's, by length.</summary>
    public readonly float SideFrom, SideTo;
    public float Length => _s[^1];

    /// <param name="half">Half the width at z.</param>
    /// <param name="nose">The foremost z, and how long the rounded end is.</param>
    /// <param name="tail">The rearmost z, and how long the rounded end is.</param>
    /// <param name="noseSquare">2 an ellipse, 4 nearly a box.</param>
    public CarPlanLine(Func<float, float> half, float nose, float noseLength, float noseSquare, float tail, float tailLength, float tailSquare)
    {
        const int end = 72, side = 160;
        var at = new List<Vector2>();
        float front = nose - noseLength, back = tail + tailLength;
        for (int i = 0; i <= end; i++)
        {
            // denser toward the middle of the end, where the superellipse's x runs away from the angle
            float a = Mathf.Pi * 0.5f * Mathf.Pow(i / (float)end, noseSquare * 0.5f);
            float z = front + noseLength * Mathf.Pow(Mathf.Max(Mathf.Cos(a), 0f), 2f / noseSquare);
            at.Add(new Vector2(half(z) * Mathf.Pow(Mathf.Sin(a), 2f / noseSquare), i == end ? front : z));
        }
        int from = at.Count - 1;
        for (int i = 1; i <= side; i++)
        {
            float z = Mathf.Lerp(front, back, i / (float)side);
            at.Add(new Vector2(half(z), z));
        }
        int to = at.Count - 1;
        for (int i = end - 1; i >= 0; i--)
        {
            float a = Mathf.Pi * 0.5f * Mathf.Pow(i / (float)end, tailSquare * 0.5f);
            float z = back - tailLength * Mathf.Pow(Mathf.Max(Mathf.Cos(a), 0f), 2f / tailSquare);
            at.Add(new Vector2(half(z) * Mathf.Pow(Mathf.Sin(a), 2f / tailSquare), z));
        }
        _at = at.ToArray();
        _s = new float[_at.Length];
        _out = new Vector2[_at.Length];
        for (int i = 1; i < _at.Length; i++) _s[i] = _s[i - 1] + _at[i].DistanceTo(_at[i - 1]);
        for (int i = 0; i < _at.Length; i++)
        {
            var along = _at[Mathf.Min(i + 1, _at.Length - 1)] - _at[Mathf.Max(i - 1, 0)];
            _out[i] = new Vector2(-along.Y, along.X).Normalized();
        }
        _out[0] = new Vector2(0, 1);
        _out[^1] = new Vector2(0, -1);
        SideFrom = _s[from];
        SideTo = _s[to];
    }

    /// <summary>The point (x, z) at length <paramref name="s"/> and the way out of the car there.</summary>
    public (Vector2 At, Vector2 Out) this[float s]
    {
        get
        {
            s = Mathf.Clamp(s, 0f, Length);
            int lo = 0, hi = _s.Length - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (_s[mid] <= s) lo = mid; else hi = mid;
            }
            float t = _s[hi] > _s[lo] ? (s - _s[lo]) / (_s[hi] - _s[lo]) : 0f;
            return (_at[lo].Lerp(_at[hi], t), _out[lo].Lerp(_out[hi], t).Normalized());
        }
    }

    /// <summary>The length at which the outline is at z (its first point there from the nose).</summary>
    public float AtZ(float z)
    {
        for (int i = 1; i < _at.Length; i++)
            if (_at[i].Y <= z)
                return Mathf.Lerp(_s[i - 1], _s[i], Mathf.Clamp((_at[i - 1].Y - z) / Mathf.Max(_at[i - 1].Y - _at[i].Y, 1e-6f), 0f, 1f));
        return Length;
    }

    /// <summary>The length at which the nose's end is <paramref name="x"/> off the middle.</summary>
    public float NoseX(float x)
    {
        for (int i = 1; i < _at.Length && _s[i] <= SideFrom; i++)
            if (_at[i].X >= x)
                return Mathf.Lerp(_s[i - 1], _s[i], (x - _at[i - 1].X) / Mathf.Max(_at[i].X - _at[i - 1].X, 1e-6f));
        return SideFrom;
    }

    /// <summary>The same on the tail's end.</summary>
    public float TailX(float x)
    {
        for (int i = _at.Length - 2; i >= 0 && _s[i] >= SideTo; i--)
            if (_at[i].X >= x)
                return Mathf.Lerp(_s[i + 1], _s[i], (x - _at[i + 1].X) / Mathf.Max(_at[i].X - _at[i + 1].X, 1e-6f));
        return SideTo;
    }
}

/// <summary>
/// A sheet of points in rows and columns (#310), with the normals its faces give: one half of a symmetrical panel,
/// emitted on either side of the car, quad by quad in the colour asked for (none: a hole).
/// </summary>
internal sealed class CarSheet
{
    public readonly int Rows, Columns;
    public readonly Vector3[] P, Normals;

    /// <param name="at">The point of a row and column.</param>
    /// <param name="outward">A point behind the sheet: its normals point away from it, on the whole.</param>
    /// <param name="whole">Not half of a mirrored panel but a piece of its own, anywhere across the car.</param>
    public CarSheet(int rows, int columns, Func<int, int, Vector3> at, Vector3 behind, bool whole = false)
    {
        (Rows, Columns) = (rows, columns);
        P = new Vector3[rows * columns];
        Normals = new Vector3[rows * columns];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < columns; c++) P[r * columns + c] = at(r, c);
        for (int r = 0; r + 1 < rows; r++)
            for (int c = 0; c + 1 < columns; c++)
            {
                int a = r * columns + c, b = a + 1, d = a + columns, e = d + 1;
                var n = (P[e] - P[a]).Cross(P[d] - P[b]);
                Normals[a] += n; Normals[b] += n; Normals[d] += n; Normals[e] += n;
            }
        float facing = 0f;
        for (int i = 0; i < P.Length; i++) facing += Normals[i].Dot(P[i] - behind);
        for (int i = 0; i < P.Length; i++)
        {
            var n = facing < 0f ? -Normals[i] : Normals[i];
            if (!whole && P[i].X < 1e-4f) n.X = 0f;   // it goes on, mirrored, across the middle
            Normals[i] = n.LengthSquared() > 1e-16f ? n.Normalized() : (P[i] - behind).Normalized();
        }
    }

    public Vector3 this[int r, int c] => P[r * Columns + c];
    public Vector3 Normal(int r, int c) => Normals[r * Columns + c];

    /// <summary>
    /// A shut line through <paramref name="points"/> (position, normal, the sRGB paint under the stretch that starts there), on the side
    /// or sides asked for as in <see cref="Draw"/>.
    /// </summary>
    public static void Seam(MeshScratch m, IReadOnlyList<(Vector3 P, Vector3 Normal, Color Under)> points, int sides = 0, Vector3 origin = default)
    {
        if (points.Count < 2) return;
        for (int side = 1; side >= -1; side -= 2)
            if (sides == 0 || sides == side)
                m.Seam(points.Select(p => new Vector3(p.P.X * side, p.P.Y, p.P.Z) - origin).ToArray(),
                    points.Select(p => new Vector3(p.Normal.X * side, p.Normal.Y, p.Normal.Z)).ToArray(),
                    points.SkipLast(1).Select(p => p.Under.SrgbToLinear()).ToArray());
    }

    /// <summary>The middle between two points of the sheet.</summary>
    public (Vector3 P, Vector3 Normal, Color Under) Between(int r, int c, int r2, int c2, Color under) =>
        ((this[r, c] + this[r2, c2]) * 0.5f, (Normal(r, c) + Normal(r2, c2)).Normalized(), under);

    /// <summary>
    /// Draws the quads <paramref name="colour"/> gives a colour (sRGB). <paramref name="sides"/>: +1 the side it is built on, −1 its
    /// mirror, 0 both. <paramref name="lift"/>: that far out along the normals. <paramref name="back"/>: seen from behind instead.
    /// </summary>
    public void Draw(MeshScratch m, Func<int, int, Color?> colour, int sides = 0, float lift = 0f, bool back = false, bool glass = false, Vector3 origin = default)
    {
        var index = new int[P.Length];
        var painted = new Color[P.Length];
        for (int side = 1; side >= -1; side -= 2)
        {
            if (sides != 0 && sides != side) continue;
            Array.Fill(index, -1);
            int Corner(int i, Color c)
            {
                if (index[i] >= 0 && painted[i] == c) return index[i];
                var p = P[i] + Normals[i] * lift;
                var n = back ? -Normals[i] : Normals[i];
                painted[i] = c;
                return index[i] = m.Point(new Vector3(p.X * side, p.Y, p.Z) - origin, new Vector3(n.X * side, n.Y, n.Z), c, glass);
            }
            for (int r = 0; r + 1 < Rows; r++)
                for (int k = 0; k + 1 < Columns; k++)
                {
                    if (colour(r, k) is not { } srgb) continue;
                    var c = srgb.SrgbToLinear();
                    int a = r * Columns + k, b = a + 1, d = a + Columns, e = d + 1;
                    int pa = Corner(a, c), pb = Corner(b, c), pd = Corner(d, c), pe = Corner(e, c);
                    m.Join(pa, pb, pe, glass);
                    m.Join(pa, pe, pd, glass);
                }
        }
    }
}
