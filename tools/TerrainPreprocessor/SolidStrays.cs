using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Which faces of a swissBUILDINGS3D solid are not its building's. Some solids of 3.0 carry faces kilometres from the building:
/// nationwide, 798 "single houses" span more than 200 m, the worst 4.3 km. Left in, they inflate the bounding box, so the 3x3
/// ground sample lands on a distant hillside (re-seat shifts of 700 m) and the stray triangles render as slivers across the
/// landscape.
///
/// <para>A face is far when any vertex lies further from the median face centre than max(<see cref="MinM"/>, <see cref="Factor"/> x
/// the median face distance). A far face is stray unless it is <b>joined</b> to the near ones, corner to corner, through faces no
/// further than <see cref="JoinedM"/> (#2938): the median centre sits where the small faces are, so a pier of 277 m with a tower
/// at one end, or a hall of 170 m whose roof is a few long triangles, lost its roof to distance alone. Over 103 building sheets
/// (163,725 solids) the two never mix: every real roof cut was joined (up to 306 m out), every far face of another place (341 m
/// to 4 km) shared no corner with the house.</para>
///
/// <para>The same happens vertically, joined or not (a face 320 m under a house in flat Geneva), so a vertex more than
/// <see cref="VerticalM"/> from the median face height goes: the tallest Swiss tower is 205 m, its roof about 100 m from its
/// median face.</para>
///
/// <para>A needle goes too (#3465, <see cref="UnitSport.Terrain.Format.SolidNeedles"/>): a face under 1 m across from above whose
/// lowest point is over 20 m under the body's floor. The vertical limit cut a Geneva tower's 320 m column at 180 m, and the
/// re-seat stood what was left on the ground.</para>
/// </summary>
public static class SolidStrays
{
    public const double MinM = 150, Factor = 4, JoinedM = 600, VerticalM = 180;

    /// <summary>One flag a face, true when it is stray; null when none is. A face is its ring's x, y, z triples (metres, z up).</summary>
    public static bool[]? Find(IReadOnlyList<double[]> faces)
    {
        int n = faces.Count;
        if (n < 3) return null;
        var cx = new double[n];
        var cy = new double[n];
        var cz = new double[n];
        for (int f = 0; f < n; f++)
        {
            var p = faces[f];
            for (int i = 0; i + 2 < p.Length; i += 3) { cx[f] += p[i]; cy[f] += p[i + 1]; cz[f] += p[i + 2]; }
            int count = Math.Max(1, p.Length / 3);
            cx[f] /= count; cy[f] /= count; cz[f] /= count;
        }
        double mx = Median(cx), my = Median(cy), mz = Median(cz);
        var dist = new double[n];
        for (int f = 0; f < n; f++) dist[f] = Math.Sqrt((cx[f] - mx) * (cx[f] - mx) + (cy[f] - my) * (cy[f] - my));
        double limit = Math.Max(MinM, Factor * Median(dist));

        var stray = new bool[n];
        var joinable = new List<int>();
        bool any = false;
        for (int f = 0; f < n; f++)
        {
            var p = faces[f];
            double far = 0;
            bool off = false;
            for (int i = 0; i + 2 < p.Length; i += 3)
            {
                double dx = p[i] - mx, dy = p[i + 1] - my;
                far = Math.Max(far, dx * dx + dy * dy);
                off |= Math.Abs(p[i + 2] - mz) > VerticalM;
            }
            if (!off && far <= limit * limit) continue;
            stray[f] = any = true;
            if (!off && far <= JoinedM * JoinedM) joinable.Add(f);
        }
        // a needle (#3465, SolidNeedles): narrow faces reaching far under the body, which the vertical limit above leaves in part
        var measured = new List<(double, double)>(n);
        for (int f = 0; f < n; f++) measured.Add(stray[f] ? (double.MaxValue, double.MaxValue) : SolidNeedles.Measure(faces[f], 2));
        if (SolidNeedles.Find(measured) is { } needle)
            for (int f = 0; f < n; f++)
                if (needle[f]) stray[f] = any = true;
        if (!any) return null;
        if (joinable.Count == 0) return stray;

        // outward from the near faces' corners, a far face at a time, until no more joins
        var corners = new HashSet<(long, long, long)>();
        for (int f = 0; f < n; f++)
            if (!stray[f]) AddCorners(corners, faces[f]);
        for (bool grew = true; grew;)
        {
            grew = false;
            for (int j = joinable.Count - 1; j >= 0; j--)
            {
                int f = joinable[j];
                if (!Touches(corners, faces[f])) continue;
                stray[f] = false;
                AddCorners(corners, faces[f]);
                joinable.RemoveAt(j);
                grew = true;
            }
        }
        return Array.IndexOf(stray, true) < 0 ? null : stray;
    }

    /// <summary>A corner to the centimetre: the source writes a shared corner alike in every face.</summary>
    private static (long, long, long) Corner(double[] p, int i) =>
        ((long)Math.Round(p[i] * 100), (long)Math.Round(p[i + 1] * 100), (long)Math.Round(p[i + 2] * 100));

    private static void AddCorners(HashSet<(long, long, long)> corners, double[] p)
    {
        for (int i = 0; i + 2 < p.Length; i += 3) corners.Add(Corner(p, i));
    }

    private static bool Touches(HashSet<(long, long, long)> corners, double[] p)
    {
        for (int i = 0; i + 2 < p.Length; i += 3)
            if (corners.Contains(Corner(p, i))) return true;
        return false;
    }

    private static double Median(double[] values)
    {
        var sorted = (double[])values.Clone();
        Array.Sort(sorted);
        return sorted[sorted.Length / 2];
    }
}
