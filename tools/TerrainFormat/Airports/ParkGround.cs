namespace UnitSport.Terrain.Format.Airports;

/// <summary>
/// The even ground of an open car park (#3363): the survey's own slope without its bumps and pits, over the airport's plane, on a square
/// grid of nodes. Found once, where the region is read, and kept with the site, so every peer has the same. Pure.
/// </summary>
public sealed class ParkGround
{
    /// <summary>No even ground here: a bank down to a street, a deck, a terminal's own ground.</summary>
    private const int None = int.MinValue;
    /// <summary>Between two nodes, and how far past the car park's edge it goes over into the ground round it, metres.</summary>
    public const double Step = 2, Fade = 4;
    /// <summary>Ground further than this off the even surface and going on so outside the car park is a bank and stays, metres.</summary>
    private const double Bank = 0.5;

    /// <summary>The node in the south-west.</summary>
    public SitePoint From { get; set; }
    /// <summary>Nodes in a row, west to east; the rows go north.</summary>
    public int Wide { get; set; }
    public int High { get; set; }
    /// <summary>
    /// The nodes that have a height, stretch by stretch along the rows: the row, the first node in it, that one's height over the plane in
    /// centimetres, then what each next one is higher than the one before it (the site goes to every client as text).
    /// </summary>
    public List<int[]> Runs { get; set; } = new();

    // (made of the runs as somebody first asks; two threads make the same)
    private int[]? _up;

    private int[] Nodes()
    {
        var up = new int[Wide * High];
        Array.Fill(up, None);
        foreach (var r in Runs)
            for (int i = 2, sum = 0; i < r.Length; i++) up[r[0] * Wide + r[1] + i - 2] = sum += r[i];
        return _up = up;
    }

    private static List<int[]> InRuns(int[] up, int wide)
    {
        var runs = new List<int[]>();
        for (int k = 0; k < up.Length; k++)
        {
            if (up[k] == None) continue;
            var run = new List<int> { k / wide, k % wide, up[k] };
            for (; (k + 1) % wide != 0 && up[k + 1] != None; k++) run.Add(up[k + 1] - up[k]);
            runs.Add([.. run]);
        }
        return runs;
    }

    /// <summary>The even height at a place; NaN where there is none.</summary>
    public double At(SitePoint p)
    {
        if (Wide < 2 || High < 2) return double.NaN;
        var up = _up ?? Nodes();
        double x = (p.X - From.X) / Step, y = (p.Y - From.Y) / Step;
        if (!(x >= 0 && y >= 0 && x <= Wide - 1 && y <= High - 1)) return double.NaN;
        int i = Math.Min((int)x, Wide - 2), j = Math.Min((int)y, High - 2), k = j * Wide + i;
        if (up[k] == None || up[k + 1] == None || up[k + Wide] == None || up[k + Wide + 1] == None) return double.NaN;
        (x, y) = (x - i, y - j);
        return ((up[k] * (1 - x) + up[k + 1] * x) * (1 - y) + (up[k + Wide] * (1 - x) + up[k + Wide + 1] * x) * y) / 100;
    }

    /// <summary>What a place at a height comes to: on the even ground inside the car park, its own again <see cref="Fade"/> past its edge.</summary>
    public double Settled(SiteArea park, SitePoint p, double up)
    {
        if (At(p) is var even && double.IsNaN(even)) return up;
        double part = Part(park, p);
        return up + (even - up) * part;
    }

    /// <summary>How much of the even ground a place has.</summary>
    public static double Part(SiteArea park, SitePoint p)
    {
        if (SiteGeometry.InRing(park.Outer, p)) return 1;
        double t = 1 - SiteGeometry.NearestOnRing(park.Outer, p).Distance / Fade;
        return t <= 0 ? 0 : t * t * (3 - 2 * t);
    }

    /// <summary>
    /// The same ground with the low banks of the streets beside it: where they lay a node at most <see cref="Bank"/> up or down, it lies there
    /// from the start. (Laid over it later, they took it from under the bays; a bay kept off them left whole rows of Geneva's P33 empty.)
    /// </summary>
    /// <param name="laid">What the streets make of a place at a height.</param>
    public ParkGround Banked(Func<SitePoint, double, double> laid)
    {
        int[] up = [.. _up ?? Nodes()];
        for (int k = 0; k < up.Length; k++)
        {
            if (up[k] == None) continue;
            double was = up[k] / 100.0, to = laid(new SitePoint(From.X + k % Wide * Step, From.Y + k / Wide * Step), was);
            if (Math.Abs(to - was) <= Bank) up[k] = (int)Math.Round(to * 100);
        }
        return new ParkGround { From = From, Wide = Wide, High = High, Runs = InRuns(up, Wide) };
    }

    /// <summary>The even ground of a car park; null where the ground is not known.</summary>
    /// <param name="ground">The ground over the plane, NaN unknown.</param>
    /// <param name="keep">What has a ground of its own.</param>
    public static ParkGround? Of(SiteArea park, Func<SitePoint, double> ground, Func<SitePoint, bool>? keep = null)
    {
        const double Round = Fade + 2 * Step;
        var ring = park.Outer;
        if (ring.Count < 3) return null;
        var from = new SitePoint(Math.Floor((ring.Min(p => p.X) - Round) / Step) * Step, Math.Floor((ring.Min(p => p.Y) - Round) / Step) * Step);
        int wide = (int)Math.Ceiling((ring.Max(p => p.X) + Round - from.X) / Step) + 1, high = (int)Math.Ceiling((ring.Max(p => p.Y) + Round - from.Y) / Step) + 1;
        int n = wide * high;
        var (has, inside, near) = (new double[n], new bool[n], new bool[n]);
        for (int k = 0; k < n; k++)
        {
            var p = new SitePoint(from.X + k % wide * Step, from.Y + k / wide * Step);
            inside[k] = SiteGeometry.InRing(ring, p);
            near[k] = inside[k] || SiteGeometry.NearestOnRing(ring, p).Distance < Round;
            has[k] = !near[k] || keep?.Invoke(p) == true ? double.NaN : ground(p);
        }
        var samples = Enumerable.Range(0, n).Where(k => inside[k] && double.IsFinite(has[k])).ToList();
        if (samples.Count < 4) return null;
        double middle = samples.Select(k => has[k]).Order().ElementAt(samples.Count / 2);
        var even = new double[n];
        Array.Fill(even, middle);
        // wide first, for the slope a pit cannot bend, then closer: each pass is a plane round every node through what is left, what stands off counting less
        foreach (var (reach, every, off, times) in new[] { (60.0, 4, 1.5, 6), (24.0, 2, 0.5, 4), (10.0, 1, 0.25, 3) })
            for (int t = 0; t < times; t++) Fit(reach / Step, every, off);

        // a bank: ground off the surface that goes on outside the car park, on the same side
        var bank = new bool[n];
        var open = new Stack<int>();
        int Side(int k) => !double.IsFinite(has[k]) || Math.Abs(has[k] - even[k]) < Bank ? 0 : Math.Sign(has[k] - even[k]);
        for (int k = 0; k < n; k++) if (near[k] && !inside[k] && Side(k) != 0) { bank[k] = true; open.Push(k); }
        while (open.Count > 0)
        {
            int k = open.Pop(), i = k % wide, j = k / wide;
            for (int b = Math.Max(0, j - 1); b <= Math.Min(high - 1, j + 1); b++)
                for (int a = Math.Max(0, i - 1); a <= Math.Min(wide - 1, i + 1); a++)
                    if (b * wide + a is var o && !bank[o] && Side(o) == Side(k)) { bank[o] = true; open.Push(o); }
        }
        var up = Enumerable.Range(0, n).Select(k => near[k] && !bank[k] && double.IsFinite(has[k]) ? (int)Math.Round(even[k] * 100) : None).ToArray();
        return new ParkGround { From = from, Wide = wide, High = high, Runs = InRuns(up, wide) };

        void Fit(double reach, int every, double off)
        {
            // (as smooth as it is wide: worked out where the samples lie, and straight between those)
            int r = (int)reach, across = (wide + every - 2) / every + 1, rows = (high + every - 2) / every + 1;
            var (more, asked) = (new double[across * rows], new bool[across * rows]);
            for (int k = 0; k < n; k++)
            {
                if (!near[k]) continue;
                var (i, j) = (k % wide, k / wide);
                for (int b = j / every; b <= (j + every - 1) / every; b++) for (int a = i / every; a <= (i + every - 1) / every; a++) asked[b * across + a] = true;
            }
            var weight = new double[n];
            foreach (int k in samples)
            {
                double u = (has[k] - even[k]) / off;
                weight[k] = 1 / (1 + u * u * u * u);
            }
            Parallel.For(0, rows, row =>
            {
                for (int col = 0; col < across; col++)
                {
                    if (!asked[row * across + col]) continue;
                    var (i, j) = (col * every, row * every);
                    double s = 1e-3, sx = 0, sy = 0, sxx = 1e-1, sxy = 0, syy = 1e-1, sz = 0, sxz = 0, syz = 0;
                    // (samples on the grid's own multiples, so two nodes side by side see the same ones)
                    for (int b = Math.Max(0, (j - r + every - 1) / every * every); b <= Math.Min(high - 1, j + r); b += every)
                        for (int a = Math.Max(0, (i - r + every - 1) / every * every); a <= Math.Min(wide - 1, i + r); a += every)
                        {
                            int o = b * wide + a;
                            if (weight[o] == 0) continue;
                            double x = (a - i) / reach, y = (b - j) / reach, d = 1 - x * x - y * y;
                            if (d <= 0) continue;
                            double w = d * d * weight[o], z = has[o] - even[o];
                            s += w; sx += w * x; sy += w * y; sxx += w * x * x; sxy += w * x * y; syy += w * y * y;
                            sz += w * z; sxz += w * x * z; syz += w * y * z;
                        }
                    // the plane's height at the node itself
                    double det = s * (sxx * syy - sxy * sxy) - sx * (sx * syy - sxy * sy) + sy * (sx * sxy - sxx * sy);
                    more[row * across + col] = Math.Abs(det) < 1e-12 ? 0 : (sz * (sxx * syy - sxy * sxy) - sx * (sxz * syy - sxy * syz) + sy * (sxz * sxy - sxx * syz)) / det;
                }
            });
            for (int k = 0; k < n; k++)
            {
                if (!near[k]) continue;
                var (i, j) = (k % wide, k / wide);
                int a = i / every, b = j / every, east = (i + every - 1) / every - a, north = ((j + every - 1) / every - b) * across, c = b * across + a;
                double x = (double)(i % every) / every, y = (double)(j % every) / every;
                even[k] += (more[c] * (1 - x) + more[c + east] * x) * (1 - y) + (more[c + north] * (1 - x) + more[c + north + east] * x) * y;
            }
        }
    }
}
