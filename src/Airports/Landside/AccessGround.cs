using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Landside;

/// <summary>What the ground in front of a terminal is to someone on foot.</summary>
public enum AccessSurface : byte
{
    Open,
    /// <summary>A path, at the ground's height.</summary>
    Walk,
    /// <summary>A street's sidewalk, a kerb over the ground.</summary>
    Sidewalk,
    Parking,
    Carriageway,
    /// <summary>A carriageway where the road's own data has a crossing painted.</summary>
    Zebra,
    Blocked,
    /// <summary>Open ground steeper than <see cref="SolidGround.Steep"/>: climbed only where there is no other way.</summary>
    Bank,
}

/// <summary>A road's centreline round an airport, on the site's plane, as the streamed tiles have it.</summary>
public sealed record AccessRoad(IReadOnlyList<SitePoint> Line, RoadClass Class, float Width, int OneWay = 0, int Layer = 0, bool Restricted = false,
    float WalkLeft = 0, float WalkRight = 0, bool Tunnel = false, bool Bridge = false)
{
    /// <summary>A car may use it.</summary>
    public bool Drivable => Class is RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp or RoadClass.Major or RoadClass.Road
        or RoadClass.Minor or RoadClass.Lane or RoadClass.Link or RoadClass.Square;

    /// <summary>Nobody walks on it or across it.</summary>
    public bool NoFeet => Class is RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp or RoadClass.Railway;
}

/// <summary>
/// The landside as a raster of square metres (#2633): what the walks from the car parks and stops are planned on. Whole numbers
/// from the drawing on, so every peer with the same data plans the same walks. Pure.
/// </summary>
public sealed class AccessGround
{
    /// <summary>The most cells a side: past it the ground is cut round the middle.</summary>
    private const int MaxSide = 1800;

    public double X0 { get; }
    public double Y0 { get; }
    public int W { get; }
    public int H { get; }
    private readonly AccessSurface[] _cells;
    /// <summary>What a step onto each cell costs, 0 for never; worked out when first asked for, and again after the ground was changed.</summary>
    private int[]? _price;

    public AccessGround(SitePoint min, SitePoint max)
    {
        (X0, Y0) = (Math.Floor(min.X), Math.Floor(min.Y));
        (W, H) = ((int)Math.Ceiling(max.X - X0) + 1, (int)Math.Ceiling(max.Y - Y0) + 1);
        if (W > MaxSide) { X0 += (W - MaxSide) / 2; W = MaxSide; }
        if (H > MaxSide) { Y0 += (H - MaxSide) / 2; H = MaxSide; }
        _cells = new AccessSurface[W * H];
    }

    public int Cell(SitePoint p)
    {
        int x = (int)Math.Floor(p.X - X0), y = (int)Math.Floor(p.Y - Y0);
        return x < 0 || y < 0 || x >= W || y >= H ? -1 : y * W + x;
    }

    public SitePoint Middle(int cell) => new(X0 + cell % W + 0.5, Y0 + cell / W + 0.5);
    public AccessSurface this[int cell] => cell < 0 ? AccessSurface.Blocked : _cells[cell];
    public AccessSurface At(SitePoint p) => this[Cell(p)];

    /// <summary>Every cell whose middle lies in the ring, and not in a hole.</summary>
    public void Fill(IReadOnlyList<SitePoint> ring, AccessSurface s, IReadOnlyList<List<SitePoint>>? holes = null)
    {
        _price = null;
        if (ring.Count < 3) return;
        int y0 = Math.Max(0, (int)Math.Floor(ring.Min(p => p.Y) - Y0)), y1 = Math.Min(H - 1, (int)Math.Ceiling(ring.Max(p => p.Y) - Y0));
        var cuts = new List<double>();
        for (int y = y0; y <= y1; y++)
        {
            double at = Y0 + y + 0.5;
            cuts.Clear();
            Cut(ring);
            if (holes != null) foreach (var h in holes) Cut(h);
            cuts.Sort();
            for (int k = 0; k + 1 < cuts.Count; k += 2)
                for (int x = Math.Max(0, (int)Math.Ceiling(cuts[k] - X0 - 0.5)); x < W && X0 + x + 0.5 <= cuts[k + 1]; x++) _cells[y * W + x] = s;

            void Cut(IReadOnlyList<SitePoint> r)
            {
                for (int i = 0; i < r.Count; i++)
                {
                    var (a, b) = (r[i], r[(i + 1) % r.Count]);
                    if (a.Y <= at == b.Y <= at) continue;
                    cuts.Add(a.X + (b.X - a.X) * (at - a.Y) / (b.Y - a.Y));
                }
            }
        }
    }

    /// <summary>A band along a line, <paramref name="from"/> to <paramref name="to"/> metres to its right (negative: left).</summary>
    public void Band(IReadOnlyList<SitePoint> line, double from, double to, AccessSurface s, Func<AccessSurface, bool>? over = null)
    {
        _price = null;
        for (int i = 1; i < line.Count; i++)
        {
            var (a, b) = (line[i - 1], line[i]);
            var d = b - a;
            double len = d.Length;
            if (len < 1e-6) continue;
            d *= 1 / len;
            var right = new SitePoint(d.Y, -d.X);
            double reach = Math.Max(Math.Abs(from), Math.Abs(to)) + 1;
            // (a little past each end: the joints of a bend)
            double past = Math.Min(1, reach / 2);
            int x0 = Math.Max(0, (int)(Math.Min(a.X, b.X) - reach - X0)), x1 = Math.Min(W - 1, (int)(Math.Max(a.X, b.X) + reach - X0) + 1);
            int y0 = Math.Max(0, (int)(Math.Min(a.Y, b.Y) - reach - Y0)), y1 = Math.Min(H - 1, (int)(Math.Max(a.Y, b.Y) + reach - Y0) + 1);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    var p = new SitePoint(X0 + x + 0.5, Y0 + y + 0.5) - a;
                    double along = SiteGeometry.Dot(p, d), across = SiteGeometry.Dot(p, right);
                    if (along < -past || along > len + past || across < from || across > to) continue;
                    ref var c = ref _cells[y * W + x];
                    if (over == null || over(c)) c = s;
                }
        }
    }

    /// <summary>A round thing in the way: a trunk, a pole.</summary>
    public void Dot(SitePoint at, double radius, AccessSurface s)
    {
        _price = null;
        for (int y = (int)Math.Floor(at.Y - radius - Y0); y <= (int)Math.Floor(at.Y + radius - Y0); y++)
            for (int x = (int)Math.Floor(at.X - radius - X0); x <= (int)Math.Floor(at.X + radius - X0); x++)
                if (x >= 0 && y >= 0 && x < W && y < H) _cells[y * W + x] = s;
    }

    /// <summary>
    /// The roads: sidewalks first, carriageways over them, then what nobody crosses. Bridges and tunnels are on another floor and leave
    /// the ground as it is.
    /// </summary>
    public void Lay(IEnumerable<AccessRoad> roads)
    {
        var all = roads.Where(r => r.Layer == 0 && !r.Tunnel && !r.Bridge && r.Line.Count > 1).ToList();
        static bool Free(AccessSurface c) => c != AccessSurface.Blocked;
        foreach (var r in all)
        {
            if (r.NoFeet) continue;
            double half = r.Width / 2;
            if (r.Class is RoadClass.Path or RoadClass.Track) { Band(r.Line, -Math.Max(half, 1), Math.Max(half, 1), AccessSurface.Walk, Free); continue; }
            if (r.WalkLeft > 0) Band(r.Line, -half - r.WalkLeft, -half, AccessSurface.Sidewalk, Free);
            if (r.WalkRight > 0) Band(r.Line, half, half + r.WalkRight, AccessSurface.Sidewalk, Free);
        }
        foreach (var r in all)
            if (r.Drivable && !r.NoFeet) Band(r.Line, -r.Width / 2, r.Width / 2, AccessSurface.Carriageway, Free);
        foreach (var r in all)
            if (r.NoFeet) Band(r.Line, -r.Width / 2 - 1, r.Width / 2 + 1, AccessSurface.Blocked);
    }

    // ---- ways -----------------------------------------------------------------------------------

    /// <summary>What a metre of each surface costs: a carriageway is crossed, not walked along.</summary>
    private static int Cost(AccessSurface s) => s switch { AccessSurface.Walk or AccessSurface.Sidewalk => 10, AccessSurface.Parking => 12, AccessSurface.Zebra => 14, AccessSurface.Open => 16, AccessSurface.Bank => 50, AccessSurface.Carriageway => 60, _ => 0 };

    private static readonly (int X, int Y, int Len)[] Steps = [(1, 0, 10), (0, 1, 10), (-1, 0, 10), (0, -1, 10), (1, 1, 14), (-1, 1, 14), (-1, -1, 14), (1, -1, 14)];

    /// <summary>The ways of every place to the nearest of some goals: <see cref="Next"/> is the neighbour on the way.</summary>
    public sealed class Ways
    {
        public required int[] Dist { get; init; }
        public required int[] To { get; init; }
        public bool Reaches(int cell) => cell >= 0 && Dist[cell] != int.MaxValue;
        public int Next(int cell) => To[cell];
        public int CostFrom(int cell) => Dist[cell];
    }

    /// <summary>
    /// Every place's cheapest way to the goals, out to <paramref name="reach"/> metres of open ground. A body is wider than a cell:
    /// one beside something solid costs three times as much, so a way hugs a wall only where there is no other.
    /// </summary>
    public Ways Toward(IEnumerable<SitePoint> goals, int reach = 1600)
    {
        var price = Prices();
        var dist = new int[_cells.Length];
        var to = new int[_cells.Length];
        Array.Fill(dist, int.MaxValue);
        Array.Fill(to, -1);
        const int most = 14 * 60 * 3;
        var buckets = new List<int>[most + 1];
        for (int i = 0; i < buckets.Length; i++) buckets[i] = [];
        int waiting = 0;
        foreach (var g in goals)
        {
            int c = Cell(g);
            if (c < 0 || _cells[c] == AccessSurface.Blocked) continue;
            dist[c] = 0;
            buckets[0].Add(c);
            waiting++;
        }
        for (int d = 0; waiting > 0 && d <= reach * 160; d++)
        {
            var now = buckets[d % buckets.Length];
            for (int k = 0; k < now.Count; k++)
            {
                int c = now[k];
                waiting--;
                if (dist[c] != d) continue;
                int x = c % W, y = c / W;
                foreach (var (sx, sy, len) in Steps)
                {
                    int nx = x + sx, ny = y + sy;
                    if (nx < 0 || ny < 0 || nx >= W || ny >= H) continue;
                    int n = ny * W + nx;
                    if (_cells[n] == AccessSurface.Blocked) continue;
                    // (never between two corners)
                    if (len == 14 && (_cells[y * W + nx] == AccessSurface.Blocked || _cells[ny * W + x] == AccessSurface.Blocked)) continue;
                    int cost = d + len * price[n];
                    if (cost >= dist[n]) continue;
                    (dist[n], to[n]) = (cost, c);
                    buckets[cost % buckets.Length].Add(n);
                    waiting++;
                }
            }
            now.Clear();
        }
        return new Ways { Dist = dist, To = to };
    }

    private int[] Prices()
    {
        if (_price is { } known) return known;
        var price = new int[_cells.Length];
        for (int c = 0; c < price.Length; c++) price[c] = Cost(_cells[c]) * (_cells[c] != AccessSurface.Blocked && Brushes(c % W, c / W) ? 3 : 1);
        return _price = price;
    }

    private bool Brushes(int x, int y)
    {
        foreach (var (sx, sy, _) in Steps)
            if (x + sx is var nx && y + sy is var ny && nx >= 0 && ny >= 0 && nx < W && ny < H && _cells[ny * W + nx] == AccessSurface.Blocked) return true;
        return false;
    }

    /// <summary>What a straight walk costs in the raster's money, and whether nothing solid is in the way.</summary>
    public (double Cost, bool Clear) Straight(SitePoint a, SitePoint b)
    {
        var price = Prices();
        double len = a.DistanceTo(b), sum = 0;
        int n = Math.Max(1, (int)Math.Ceiling(len * 2));
        for (int i = 0; i <= n; i++)
        {
            int c = Cell(a + (b - a) * ((double)i / n));
            if (this[c] == AccessSurface.Blocked) return (0, false);
            if (i > 0) sum += len / n * 10 * price[c];
        }
        return (sum, true);
    }

    /// <summary>The nearest cell of a surface to a point, within some metres; -1 for none.</summary>
    public int Nearest(SitePoint p, double within, Func<int, bool> want)
    {
        int best = -1;
        double far = within * within;
        int r = (int)Math.Ceiling(within), cx = (int)Math.Floor(p.X - X0), cy = (int)Math.Floor(p.Y - Y0);
        for (int y = Math.Max(0, cy - r); y <= Math.Min(H - 1, cy + r); y++)
            for (int x = Math.Max(0, cx - r); x <= Math.Min(W - 1, cx + r); x++)
            {
                int c = y * W + x;
                var d = Middle(c) - p;
                double q = d.X * d.X + d.Y * d.Y;
                if (q < far && want(c)) (far, best) = (q, c);
            }
        return best;
    }
}
