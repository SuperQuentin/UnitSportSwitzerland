namespace UnitSport.Terrain.Format;

/// <summary>
/// A solid's needle (#3465): faces under <see cref="NeedleM"/> across seen from above whose lowest point is more than
/// <see cref="DeepM"/> under the lowest point of any wider face (the body's floor). swissBUILDINGS3D 3.0 carries such columns: a
/// Geneva tower (Meyrin, EGID 1015850) has 254 vertices on one point from its floor at 426 m down to 106 m. <c>SolidStrays</c>
/// dropped what lay over 180 m from the median face, the re-seat then stood the needle's tip on the ground and the tower hung
/// 160 m in the air.
///
/// <para>No real face does both: a wall is as wide in plan as the footprint's edge, and a narrow one (a pilaster, a jog) stands
/// on the ground with the rest; on a slope the low walls are wide ones. Applied where a solid is read (the build) and where a tile
/// or leaf is decoded (every peer alike), so leaves built before the rule are right too.</para>
/// </summary>
public static class SolidNeedles
{
    /// <summary>Widest a needle face is from above (m).</summary>
    public const double NeedleM = 1;

    /// <summary>How far under the body's floor a needle face reaches (m).</summary>
    public const double DeepM = 20;

    /// <summary>A face's lowest point and its widest extent from above, squared. Points as x, y, z triples, <paramref name="up"/>
    /// the height's index (1 in a tile, 2 in the source).</summary>
    public static (double Low, double Wide2) Measure(ReadOnlySpan<double> face, int up)
    {
        int other = up == 1 ? 2 : 1;   // the second plan axis; x is the first
        double low = double.MaxValue, wide = 0;
        int n = face.Length / 3;
        for (int i = 0; i < n; i++)
        {
            low = Math.Min(low, face[i * 3 + up]);
            for (int j = i + 1; j < n; j++)
            {
                double dx = face[i * 3] - face[j * 3], dz = face[i * 3 + other] - face[j * 3 + other];
                wide = Math.Max(wide, dx * dx + dz * dz);
            }
        }
        return (low, wide);
    }

    /// <summary>Which faces are the needle, given each one's <see cref="Measure"/>; null when none is.</summary>
    public static bool[]? Find(IReadOnlyList<(double Low, double Wide2)> faces)
    {
        double floor = double.MaxValue;
        foreach (var (low, wide) in faces) if (wide >= NeedleM * NeedleM) floor = Math.Min(floor, low);
        if (floor == double.MaxValue) return null;
        bool[]? needle = null;
        for (int i = 0; i < faces.Count; i++)
            if (faces[i].Wide2 < NeedleM * NeedleM && faces[i].Low < floor - DeepM) (needle ??= new bool[faces.Count])[i] = true;
        return needle;
    }

    /// <summary>
    /// A decoded solid without its needle, lowered so its body stands where the needle's tip was seated; the same solid when it
    /// has none. A passage's lining (the last triangles) is never a needle and is lowered with the rest.
    /// </summary>
    public static Building Trim(Building b)
    {
        var t = b.Triangles;
        int count = t.Length / 9;
        if (count < 2 || b.MaxY - b.MinY < DeepM) return b;
        var measured = new (double, double)[count];
        Span<double> face = stackalloc double[9];
        for (int i = 0; i < count; i++)
        {
            for (int k = 0; k < 9; k++) face[k] = t[i * 9 + k];
            measured[i] = i < count - b.Lining ? Measure(face, 1) : (double.MaxValue, double.MaxValue);
        }
        if (Find(measured) is not { } drop) return b;
        float low = float.MaxValue, high = float.MinValue;
        int kept = 0;
        for (int i = 0; i < count; i++)
        {
            if (drop[i]) continue;
            kept++;
            for (int k = 1; k < 9; k += 3) { low = MathF.Min(low, t[i * 9 + k]); high = MathF.Max(high, t[i * 9 + k]); }
        }
        if (kept == 0) return b;
        float down = low - b.MinY;
        var tris = new float[kept * 9];
        int w = 0;
        for (int i = 0; i < count; i++)
        {
            if (drop[i]) continue;
            for (int k = 0; k < 9; k++) tris[w + k] = k % 3 == 1 ? t[i * 9 + k] - down : t[i * 9 + k];
            w += 9;
        }
        Interlocked.Increment(ref Trimmed);
        return new Building
        {
            Kind = b.Kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors, MinY = low - down, MaxY = high - down,
            Triangles = tris, Shaft = b.Shaft, Lining = b.Lining, Dwellings = b.Dwellings, FloorLift = b.FloorLift, Estate = b.Estate, EntrancePoints = b.EntrancePoints,
        };
    }

    /// <summary>Decoding leaves needles in (a probe that trims and counts them itself); never set in the game.</summary>
    public static bool Off;

    /// <summary>Solids trimmed since the process started (a check's count).</summary>
    public static int Trimmed;
}
