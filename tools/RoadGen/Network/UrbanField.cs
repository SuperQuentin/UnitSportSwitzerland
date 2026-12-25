namespace UnitSport.Tools.RoadGen.Network;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;

/// <summary>
/// How built-up a place is, from the building walls around it alone (#119): on a lattice of
/// <see cref="Cell"/> nodes on the plane, a node is <i>near</i> a building when a wall stands within
/// <see cref="NearM"/> of it (a square). Two shares of near nodes are taken: within
/// <see cref="WindowM"/> (local: a village street) and within <see cref="CityWindowM"/> (a city:
/// a quay along a river, a street past a park or a station square has no wall at hand, but is in
/// town all the same). The density is the larger, the city share scaled so that
/// <see cref="CityAt"/> of it counts as <see cref="UrbanAt"/>. The value at a point depends on nothing but the position and
/// the walls around it, so both sides of a tile seam, every arm of a junction and every piece of a
/// split line see the same number at the same place. The street planner calls a street urban at
/// <see cref="UrbanAt"/>, and the network stage lowers roads by <see cref="Weight"/> (the road at
/// the ground less a kerb in town, a little above the ground outside).
/// A box average of a 0/1 mask changes by at most about 1/WindowM per metre, so a weight ramp
/// over 0.25 of density takes at least ~12 m of road: the transition grade stays gentle.
/// </summary>
public sealed class UrbanField(Facades facades)
{
    private readonly IUnits _units = facades.Units;   // the walls' tiles (#1507)
    public const double Cell = 2.0;
    public const double NearM = 18.0, WindowM = 25.0, CityWindowM = 150.0;
    /// <summary>The city share at which a place is urban, whatever is at hand.</summary>
    public const double CityAt = 0.45;
    /// <summary>Urban at this density (a street gets sidewalks, the road is fully lowered).</summary>
    public const double UrbanAt = 0.4;
    /// <summary>The road starts to lower toward the town's height at this density.</summary>
    public const double RuralBelow = 0.15;

    private readonly int PerTile = (int)(facades.Units.TileSizeM / Cell);   // cells per tile side
    private const int Near = (int)(NearM / Cell);            // 9
    private const int Window = (int)(WindowM / Cell);       // 12: +-24 m
    private const int City = (int)(CityWindowM / Cell);       // 75: +-150 m
    private const int Margin = Near + City;
    private readonly Dictionary<(long, long), float[]> _density = new();

    /// <summary>Density at a plane point, bilinear between lattice nodes.</summary>
    public double Density(double e, double n)
    {
        double gx = e / Cell, gy = n / Cell;   // global lattice coordinates, y north
        long x0 = (long)Math.Floor(gx), y0 = (long)Math.Floor(gy);
        double fx = gx - x0, fy = gy - y0;
        double v00 = Node(x0, y0), v10 = Node(x0 + 1, y0), v01 = Node(x0, y0 + 1), v11 = Node(x0 + 1, y0 + 1);
        return (v00 * (1 - fx) + v10 * fx) * (1 - fy) + (v01 * (1 - fx) + v11 * fx) * fy;
    }

    /// <summary>
    /// How much of a town a place is part of (#2258): the mean <see cref="Density"/> at a 3 x 3 grid <see cref="TownStep"/> apart round
    /// it (each already a ±150 m box), so about a 1 km square. A village core is as dense as a city street at hand, but fields lie
    /// within half a kilometre of it; a town's quarters run on. A stand-in for S1's settlement class (#2252) until that is in RoadGen.
    /// </summary>
    public double Town(double e, double n)
    {
        double sum = 0;
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                sum += Density(e + dx * TownStep, n + dy * TownStep);
        return sum / 9;
    }

    public const double TownStep = 350.0;

    /// <summary>
    /// A place is a town (not a village) from this <see cref="Town"/> measure: Lausanne's and Geneva's quarters read 0.8-0.95,
    /// Riddes' centre 0.55-0.69 (the field's walls count within 18 m, so a village core is as dense at hand as a city's).
    /// </summary>
    public const double TownAt = 0.7;

    /// <summary>0 rural, 1 urban: a smoothstep of the density between <see cref="RuralBelow"/> and <see cref="UrbanAt"/>.</summary>
    public double Weight(double e, double n)
    {
        double t = Math.Clamp((Density(e, n) - RuralBelow) / (UrbanAt - RuralBelow), 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>
    /// The density at global lattice node (x east, y north). It is a function of the node and the walls round it alone,
    /// so it is computed in square blocks of <see cref="NodeBlock"/> nodes, where a line asks for it (#1699): a tile's
    /// whole square with its 168 m margin cost the frame's leaves, whose 1 km squares overlap, ~5 times the ground.
    /// </summary>
    private double Node(long x, long y)
    {
        var key = (x >> NodeBlockBits, y >> NodeBlockBits);
        if (!_density.TryGetValue(key, out var d))
            _density[key] = d = Build(key.Item1 << NodeBlockBits, key.Item2 << NodeBlockBits, NodeBlock);
        return d[(int)(y & (NodeBlock - 1)) * NodeBlock + (int)(x & (NodeBlock - 1))];
    }

    private const int NodeBlockBits = 7, NodeBlock = 1 << NodeBlockBits;   // 256 m

    /// <summary>Densities of a square of <paramref name="side"/> nodes from (<paramref name="westNode"/>, <paramref name="southNode"/>) (row r north, column c east).</summary>
    private float[] Build(long westNode, long southNode, int side)
    {
        int size = side + 2 * Margin;
        // wall[] over the tile and its margin; index (row north, column east). Both tables are kept for the next block: their
        // first row and column stay zero, the rest is written before it is read
        var wall = _wall ??= new int[(size + 1) * (size + 1)];   // summed-area table, one row/column of zeros
        for (int r = 0; r < size; r++)
        {
            long gy = southNode - Margin + r, block = long.MinValue;
            ulong row = 0;
            int sum = 0;
            var up = wall.AsSpan(r * (size + 1) + 1, size);
            var to = wall.AsSpan((r + 1) * (size + 1) + 1, size);
            for (int c = 0; c < size; c++)
            {
                long gx = westNode - Margin + c;
                if (gx >> BlockBits != block) row = WallRow(block = gx >> BlockBits, gy);   // one look-up for the 64 cells it holds
                sum += (int)(row >> (int)(gx & (BlockCells - 1))) & 1;
                to[c] = up[c] + sum;
            }
        }
        // near over the tile and a City margin
        int inner = side + 2 * City;
        var near = _near ??= new int[(inner + 1) * (inner + 1)];
        for (int r = 0; r < inner; r++)
        {
            // a node's square in wall[]: rows r to r + 2 Near, as many columns (Margin - City = Near)
            var south = wall.AsSpan(r * (size + 1), size + 1);
            var north = wall.AsSpan((r + 2 * Near + 1) * (size + 1), size + 1);
            var up = near.AsSpan(r * (inner + 1) + 1, inner);
            var to = near.AsSpan((r + 1) * (inner + 1) + 1, inner);
            int sum = 0;
            for (int c = 0; c < to.Length; c++)
            {
                if (north[c + 2 * Near + 1] - south[c + 2 * Near + 1] - north[c] + south[c] > 0) sum++;
                to[c] = up[c] + sum;
            }
        }

        var density = new float[side * side];
        float all = (2 * Window + 1) * (2 * Window + 1), allCity = (2 * City + 1) * (2 * City + 1);
        float scale = (float)(UrbanAt / CityAt);
        for (int r = 0; r < side; r++)
        {
            // both squares are centred on the node: the window's edge rows, then the city's
            var south = near.AsSpan((r + City - Window) * (inner + 1), inner + 1);
            var north = near.AsSpan((r + City + Window + 1) * (inner + 1), inner + 1);
            var citySouth = near.AsSpan(r * (inner + 1), inner + 1);
            var cityNorth = near.AsSpan((r + 2 * City + 1) * (inner + 1), inner + 1);
            for (int c = 0; c < side; c++)
            {
                int w = c + City - Window, e = c + City + Window + 1, cw = c, ce = c + 2 * City + 1;
                float local = (north[e] - south[e] - north[w] + south[w]) / all;
                float city = (cityNorth[ce] - citySouth[ce] - cityNorth[cw] + citySouth[cw]) / allCity;
                density[r * side + c] = Math.Max(local, city * scale);
            }
        }
        return density;
    }

    private int[]? _wall, _near;

    /// <summary>The global lattice column of a tile's west edge and the row of its south edge (tiles are a whole number of cells).</summary>
    private long WestNode(TileId id) => (long)Math.Round(_units.West(id) / Cell);
    private long SouthNode(TileId id) => (long)Math.Round(_units.South(id) / Cell);

    /// <summary>
    /// Where walls stand in row gy (counting north) of the global 2 m cells from <c>block * 64</c> east, a bit a cell [gx, gx+1) x
    /// [gy, gy+1), memoised in blocks of 64 x 64 cells (#1699): neighbouring tiles' margins read the same cells, and on a frame's plane (FrameUnits) the
    /// tile holding a cell costs a cube projection, every leaf's 1 km square overlapping its neighbours'.
    /// </summary>
    private ulong WallRow(long block, long gy)
    {
        var key = (block, gy >> BlockBits);
        if (!_walls.TryGetValue(key, out var bits))
        {
            bits = new ulong[BlockCells];
            long x0 = key.Item1 << BlockBits, y0 = key.Item2 << BlockBits;
            for (int r = 0; r < BlockCells; r++)
            {
                ulong row = 0;
                for (int c = 0; c < BlockCells; c++)
                    if (ComputeWallAt(x0 + c, y0 + r)) row |= 1UL << c;
                bits[r] = row;
            }
            _walls[key] = bits;
        }
        return bits[(int)(gy & (BlockCells - 1))];
    }

    private const int BlockBits = 6, BlockCells = 1 << BlockBits;
    private readonly Dictionary<(long, long), ulong[]> _walls = new();

    private bool ComputeWallAt(long gx, long gy)
    {
        var id = _units.TileAt(gx * Cell, gy * Cell);
        int c = (int)(gx - WestNode(id));
        int rNorth = (int)(gy - SouthNode(id));
        int r = PerTile - 1 - rNorth;   // Coarse rows count south from the north edge
        return facades.CoarseAt(id, r, c);
    }
}
