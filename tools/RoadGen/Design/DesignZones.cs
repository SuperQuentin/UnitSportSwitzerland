namespace UnitSport.Tools.RoadGen.Design;

using UnitSport.Terrain.Format;

/// <summary>
/// A design's canton zones (#1038, generalised for #2069): the canton of each km tile (null: the default zone), the borders
/// between zones, the ground band along them in the cover and the marks the network stage's tiles get where a carriageway
/// crosses one (<see cref="MarkBorders(RoadTile, Func{double, double, ValueTuple{double, double}}?)"/>, the stage's
/// <c>Decorate</c>): a purple stripe across it and a canton sign on each side.
/// </summary>
public sealed class DesignZones
{
    /// <summary>The border drawn on the ground (#1038): purple, as no Swiss marking is (bike crossings are red).</summary>
    public const uint BorderRgba = 0x8E3FB0FF;
    /// <summary>The ground band's half width (vertices within it take <see cref="CoverClass.Border"/>).</summary>
    private const double BorderBandHalf = 1.5;
    /// <summary>The stripe across a carriageway, m.</summary>
    private const float BorderStripe = 0.5f;
    // a canton sign stands this far past the border along the road, this far out from everything beside the carriageway
    private const double SignPast = 0.5, SignClear = 0.6;

    private readonly int _minE, _maxE, _minN, _maxN;
    private readonly List<Border> _borders;

    /// <summary>The canton per LV95 km tile.</summary>
    public IReadOnlyDictionary<(int E, int N), string> Tiles { get; }

    /// <summary>Zones over the area's km tiles E <paramref name="minE"/>-<paramref name="maxE"/>, N <paramref name="minN"/>-<paramref name="maxN"/> (inclusive).</summary>
    public DesignZones(int minE, int maxE, int minN, int maxN, IReadOnlyDictionary<(int E, int N), string> tiles)
    {
        (_minE, _maxE, _minN, _maxN, Tiles) = (minE, maxE, minN, maxN, tiles);
        _borders = FindBorders();
    }

    /// <summary>The canton of the zone a point lies in, null in the default zone.</summary>
    public string? CantonAt(double e, double n) => Tiles.GetValueOrDefault(((int)Math.Floor(e / 1000), (int)Math.Floor(n / 1000)));

    /// <summary>
    /// A tile edge between two zones: along N (E = <see cref="At"/>, N from <see cref="From"/> to <see cref="To"/>) or along E,
    /// the cantons on its low side (west, south) and its high side (null: the default zone).
    /// </summary>
    private readonly record struct Border(bool AlongN, double At, double From, double To, string? Low, string? High);

    private List<Border> FindBorders()
    {
        var borders = new List<Border>();
        for (int e = _minE; e <= _maxE; e++)
            for (int n = _minN; n <= _maxN; n++)
            {
                string? here = Tiles.GetValueOrDefault((e, n));
                string? east = Tiles.GetValueOrDefault((e + 1, n)), north = Tiles.GetValueOrDefault((e, n + 1));
                if (e < _maxE && east != here) borders.Add(new Border(true, (e + 1) * 1000.0, n * 1000.0, (n + 1) * 1000.0, here, east));
                if (n < _maxN && north != here) borders.Add(new Border(false, (n + 1) * 1000.0, e * 1000.0, (e + 1) * 1000.0, here, north));
            }
        return borders;
    }

    /// <summary>The borders between zones (<see cref="CoverAt"/>'s input), LV95.</summary>
    public List<(bool AlongN, double At, double From, double To)> BorderLines() => _borders.Select(b => (b.AlongN, b.At, b.From, b.To)).ToList();

    /// <summary>A tile's cover: open grass, and <see cref="CoverClass.Border"/> on the vertices within <see cref="BorderBandHalf"/> of a border.</summary>
    public byte[] BorderBand(TileId id)
    {
        var cells = new byte[CoverFormat.Size * CoverFormat.Size];
        // only the vertices round each border: all of them for every border was 38 % of a test region build (#2804)
        static (int From, int To) Near(double from, double to) =>
            (Math.Max(0, (int)Math.Floor(Math.Max(from / ChunkFormat.SpacingM, 0)) - 1),
             Math.Min(CoverFormat.Size - 1, (int)Math.Ceiling(Math.Min(to / ChunkFormat.SpacingM, CoverFormat.Size)) + 1));
        foreach (var b in _borders)
        {
            var (e0, e1) = b.AlongN ? (b.At, b.At) : (b.From, b.To);
            var (n0, n1) = b.AlongN ? (b.From, b.To) : (b.At, b.At);
            var (col0, col1) = Near(e0 - BorderBandHalf - id.MinE, e1 + BorderBandHalf - id.MinE);
            var (row0, row1) = Near(id.MaxN - n1 - BorderBandHalf, id.MaxN - n0 + BorderBandHalf);
            for (int row = row0; row <= row1; row++)
                for (int col = col0; col <= col1; col++)
                {
                    double e = id.MinE + ChunkFormat.SpacingM * col, n = id.MaxN - ChunkFormat.SpacingM * row;   // row 0 north
                    var (across, along) = b.AlongN ? (e, n) : (n, e);
                    if (Math.Abs(across - b.At) <= BorderBandHalf && along >= b.From - BorderBandHalf && along <= b.To + BorderBandHalf)
                        cells[row * CoverFormat.Size + col] = (byte)CoverClass.Border;
                }
        }
        return cells;
    }

    /// <summary>
    /// The cover at an LV95 point (#1647, the leaves' lattice): <see cref="CoverClass.Border"/> within <see cref="BorderBandHalf"/>
    /// of a border, as <see cref="BorderBand"/> gives a tile's vertices, else open grass.
    /// </summary>
    public static CoverClass CoverAt(double e, double n, IReadOnlyList<(bool AlongN, double At, double From, double To)> borders)
    {
        foreach (var b in borders)
        {
            var (across, along) = b.AlongN ? (e, n) : (n, e);
            if (Math.Abs(across - b.At) <= BorderBandHalf && along >= b.From - BorderBandHalf && along <= b.To + BorderBandHalf)
                return CoverClass.Border;
        }
        return CoverClass.Open;
    }

    /// <summary>The marks on a tile of the LV95 plane, as it is written (the stage's <c>Decorate</c>).</summary>
    public void MarkBorders(RoadTile tile) => MarkBorders(tile, null);

    /// <summary>
    /// A tile's border marks (#1038) on any plane (#1647): where a carriageway crosses a border, a stripe across it (in the tile
    /// whose piece reaches the border from the low side), and a canton sign on each side, on the right of the traffic entering
    /// that canton and facing it, each in the tile its side lies in. The tile's records are in <see cref="Geometry.Plane"/>'s
    /// tile-local frame, <paramref name="toLv95"/> a plane point to LV95, where the borders are (null: the plane is LV95's). The
    /// crossing is found in LV95 and placed on the plane by the same fraction along the piece (4 m pieces: well under a mm). The
    /// ground band is in the cover (<see cref="BorderBand"/>): the terrain blends up to the roads, a line painted at the ground's
    /// height would sink.
    /// </summary>
    public void MarkBorders(RoadTile tile, Func<double, double, (double E, double N)>? toLv95)
    {
        const double eps = 1e-3;
        if (_borders.Count == 0) return;
        double west = Geometry.Plane.West(tile.Id), north = Geometry.Plane.North(tile.Id);
        foreach (var seg in tile.Segments)
        {
            if (seg.Class is not (RoadClass.Major or RoadClass.Road or RoadClass.Minor or RoadClass.Lane)) continue;
            for (int i = 1; i < seg.PointCount; i++)
            {
                (double E, double N) q0 = (west + seg.Points[(i - 1) * 3], north - seg.Points[(i - 1) * 3 + 2]);
                (double E, double N) q1 = (west + seg.Points[i * 3], north - seg.Points[i * 3 + 2]);
                var (p0, p1) = toLv95 is null ? (q0, q1) : (toLv95(q0.E, q0.N), toLv95(q1.E, q1.N));
                foreach (var b in _borders)
                {
                    double c0 = (b.AlongN ? p0.E : p0.N) - b.At, c1 = (b.AlongN ? p1.E : p1.N) - b.At;
                    // a piece reaching the border from the low side (on to it or across), or one leaving it to the high side
                    bool fromLow = c0 < -eps && c1 > -eps || c1 < -eps && c0 > -eps;
                    bool toHigh = !fromLow && (Math.Abs(c0) <= eps && c1 > eps || Math.Abs(c1) <= eps && c0 > eps);
                    if (!fromLow && !toHigh) continue;
                    double t = -c0 / (c1 - c0);
                    double e = p0.E + (p1.E - p0.E) * t, n = p0.N + (p1.N - p0.N) * t;
                    double along = b.AlongN ? n : e;
                    if (along < b.From || along > b.To) continue;

                    // tile-local: x east, z south; the way to the high side and its right
                    bool forward = c1 > c0;
                    double dx = (q1.E - q0.E) * (forward ? 1 : -1), dz = -(q1.N - q0.N) * (forward ? 1 : -1), length = Math.Sqrt(dx * dx + dz * dz);
                    dx /= length; dz /= length;
                    double rx = -dz, rz = dx;
                    double qe = q0.E + (q1.E - q0.E) * t, qn = q0.N + (q1.N - q0.N) * t;
                    float x = (float)(qe - west), z = (float)(north - qn);
                    float y = seg.Points[(i - 1) * 3 + 1] + (seg.Points[i * 3 + 1] - seg.Points[(i - 1) * 3 + 1]) * (float)t;
                    float half = seg.Width * 0.5f;

                    if (fromLow)
                        tile.Paint.Add(new RoadPaint
                        {
                            Shape = PaintShape.Polyline, Type = PaintType.WhiteSolid, Rgba = BorderRgba, Width = BorderStripe,
                            Vertices = [x - (float)rx * half, y, z - (float)rz * half, x + (float)rx * half, y, z + (float)rz * half],
                        });
                    // the high side's sign where this tile holds the road past the border; the low side's where it holds the road before it
                    if (toHigh || Math.Max(c0, c1) > eps)
                        tile.PointProps.Add(CantonSign(b.High, forward ? seg.Attributes.Right : seg.Attributes.Left, x, y, z, half, dx, dz, rx, rz));
                    if (fromLow)
                        tile.PointProps.Add(CantonSign(b.Low, forward ? seg.Attributes.Left : seg.Attributes.Right, x, y, z, half, -dx, -dz, -rx, -rz));
                }
            }
        }
    }

    /// <summary>The sign for traffic going (dx, dz) from the border point into <paramref name="canton"/>: on its right past the street's side, facing it.</summary>
    private static RoadPointProp CantonSign(string? canton, RoadSide side, float x, float y, float z, float half, double dx, double dz, double rx, double rz)
    {
        double reach = half + side.Reach + SignClear;
        float foot = y + RoadStreetSection.HeightAt(side, side.OuterDm / 10f);
        return new RoadPointProp(PointPropType.CantonSign, RoadSigns.CantonVariant(canton), PropFlags.Solid,
            x + (float)(dx * SignPast + rx * reach), foot, z + (float)(dz * SignPast + rz * reach),
            (float)Math.Atan2(dx, dz), RoadSigns.LowerEdge + RoadSigns.CantonSignHeight);
    }
}
