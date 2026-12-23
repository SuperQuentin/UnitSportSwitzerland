namespace UnitSport.Tools.RoadGen.Rewrite;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Junctions;
using UnitSport.Tools.RoadGen.Meshing;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// Junction priority in the network stage (#121): <see cref="PriorityPlanner"/> decides each
/// junction of the block and its halo; this writes the result into the block's tiles: the ATTR
/// yield bits, the Wartelinie and the main road's carried-through centre line as paint, the
/// signs as point props after checking each one has somewhere to stand.
/// </summary>
public static partial class TileRewriter
{
    private sealed class PriorityResult
    {
        public readonly List<(Junction Junction, PriorityPlanner.Plan Plan)> Plans = new();
        public readonly Dictionary<int, RoadAttrFlags> Yield = new();
        /// <summary>The guide lines written through junctions; a turn pocket (#123) replaces the one on its side.</summary>
        public readonly HashSet<RoadPaint> Guides = new();
        /// <summary>Each guide by (junction node, side 0 = first main arm's left / 1 = its right): a bike crossing (#120) replaces it.</summary>
        public readonly Dictionary<(int Node, int Side), (TileId Tile, RoadPaint Paint)> GuideAt = new();
        /// <summary>The main road's dashed centre line through each junction: a left pocket there (#123) leaves it out (#700).</summary>
        public readonly Dictionary<int, (TileId Tile, RoadPaint Paint)> CentreAt = new();
        /// <summary>The exits a left-turn guide leads into, by (junction node, arm) (#711): a through guide to the same exit is left out.</summary>
        public readonly HashSet<(int Node, int Arm)> LeftGuideInto = new();
        /// <summary>A yielding link's Wartelinie rows, and its signs (tile, index in the tile's props): a path crossing (#120) moves them back.</summary>
        public readonly Dictionary<int, List<(TileId Tile, RoadPaint Paint)>> TeethOf = new();
        public readonly Dictionary<int, List<(TileId Tile, int Index)>> SignsOf = new();

        public RoadAttrFlags FlagsOf(int linkId) => Yield.GetValueOrDefault(linkId);

        /// <summary>Junction nodes whose traffic lights come from OSM (#347), not the inference rule (#348).</summary>
        public readonly HashSet<int> SignalsFromData = new();
    }

    /// <summary>Dash and gap of a guide line (Führungslinie, SSV 6.16) through a junction.</summary>
    private const float GuideDash = 1.0f;

    /// <summary>A sign must not stand where the ground is this far above or below the road: an embankment or a cut, no verge.</summary>
    private const double SignMaxGroundStep = 1.5;

    private static PriorityPlanner.LinkInfo? InfoOf(RoadLink link) =>
        link.Tag is Source s && s.Segment.Class != RoadClass.Railway
            ? new PriorityPlanner.LinkInfo(s.Segment.Class, s.Segment.Surface, s.Segment.Flags,
                CrossSectionPlanner.Attributes(s.Line), s.Line.Width)
            : null;

    /// <summary>
    /// Which dead ends may be carried onto a nearby flank: ordinary roads, paths and tracks; never
    /// a divided carriageway or a motorway class (their partner lies inside their half width).
    /// </summary>
    private static bool MayJoinNearEnd(RoadLink a, RoadLink b)
    {
        static bool Ok(RoadLink l) => l.Tag is Source s && s.Segment.Class is not (RoadClass.Railway
            or RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp) && (s.Segment.Flags & RoadFlags.Divided) == 0;
        return Ok(a) && Ok(b);
    }

    private static void EmitPriority(PriorityResult priority, RoadGenResult result, HashSet<TileId> block,
        HashSet<TileId> wanted, IGround? grids, Footprints buildings,
        Dictionary<TileId, List<RoadPaint>> paint, Dictionary<TileId, List<RoadPointProp>> props,
        PriorityPlanner.Stats stats, CarPaths? carPaths = null)
    {
        var net = result.Network;
        PriorityPlanner.Clearance? clearance = null;

        foreach (var (junction, plan) in priority.Plans)
        {
            var home = Plane.TileAt(junction.Centre.X, junction.Centre.Y);
            bool counted = block.Contains(home) && wanted.Contains(home);
            if (counted)
            {
                stats.Kinds[(int)plan.Kind]++;
                if (plan.Kind == PriorityPlanner.Kind.Main && plan.Arms.Any(a => a.Role == PriorityPlanner.Role.Yield)) stats.MainWithSideRoad++;
                foreach (var arm in plan.Arms)
                    if (arm.Role == PriorityPlanner.Role.Yield)
                    {
                        if (arm.Approach) stats.YieldingArms++; else stats.YieldNoApproach++;
                        if (arm.Approach && net.Links[arm.LinkId].Tag is Source { Segment.Surface: not RoadSurface.Paved })
                            stats.NoTeethUnpaved++;
                    }
            }

            foreach (var row in plan.Teeth)
            {
                if (net.Links[row.LinkId].Tag is not Source source || !source.Line.Write) continue;
                float lift = (source.Segment.Flags & RoadFlags.Bridge) != 0 ? PaintBridgeLift : 0f;
                var vertices = Local(source.Tile, [row.From, row.To], source.SampleHeight, lift);
                Get(paint, source.Tile).Add(new RoadPaint
                {
                    Shape = PaintShape.Polyline, Type = PaintType.SharkTooth, Rgba = PaintEmitter.White,
                    Width = RoadSigns.ToothHeight, Dash = RoadSigns.ToothBase, Gap = RoadSigns.ToothGap,
                    Vertices = vertices,
                });
                stats.TeethRows++;
                stats.Teeth += RoadPaintGeometry.Runs(paint[source.Tile][^1]).Count;
                Get(priority.TeethOf, row.LinkId).Add((source.Tile, paint[source.Tile][^1]));
            }

            // Ontario draws no line through the junction for the main road's through movement (#2516, the user's rule: guides
            // only between two lanes of one turn; OTM Book 11 s. 3.4: dividing lines discontinued through intersections, p. 35,
            // lane lines break there, p. 39, edge lines not continued through them, p. 41)
            if (plan.CentreLine is { } line && counted && MarkingRules.For(home).PaintsGuide("centre", SignalMoves.Through))
            {
                var anchors = Anchors(junction, net);
                if (anchors.Count > 0)
                {
                    float dash = 3f, gap = plan.CentreUrban ? 3f : 6f;   // PaintEmitter.Leitlinie
                    var centre = new RoadPaint
                    {
                        Shape = PaintShape.Polyline, Type = PaintType.WhiteDashed, Rgba = PaintEmitter.White,
                        Width = PaintEmitter.LineWidth, Dash = dash, Gap = gap,
                        Vertices = Local(home, line, p => HeightAt(anchors, p), 0f),
                    };
                    Get(paint, home).Add(centre);
                    priority.CentreAt[junction.NodeId] = (home, centre);
                    stats.CentreLines++;

                    // the edges through the junction: dashed across a joining road's mouth
                    for (int side = 0; side < plan.Guides.Count; side++)
                    {
                        var (guide, dashed) = plan.Guides[side];
                        if (!dashed && plan.CentreUrban) continue;   // no edge lines in towns
                        var g = new RoadPaint
                        {
                            Shape = PaintShape.Polyline, Type = dashed ? PaintType.WhiteDashed : PaintType.WhiteSolid,
                            Rgba = PaintEmitter.White, Width = PaintEmitter.LineWidth,
                            Dash = dashed ? GuideDash : 0, Gap = dashed ? GuideDash : 0,
                            Vertices = Local(home, guide, p => HeightAt(anchors, p), 0f),
                        };
                        Get(paint, home).Add(g);
                        priority.Guides.Add(g);
                        priority.GuideAt[(junction.NodeId, side)] = (home, g);
                        stats.Guides++;
                    }
                }
            }

            foreach (var sign in plan.Signs)
            {
                if (net.Links[sign.LinkId].Tag is not Source source || !source.Line.Write) continue;
                clearance ??= new PriorityPlanner.Clearance(result.Ribbons, result.Junctions);
                float road = source.SampleHeight(sign.RoadPoint);
                string? why = null;
                if ((source.Segment.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0) why = "structure";
                else if (!clearance.IsClear(sign.At, RoadSigns.Side(sign.Type, sign.Variant) * 0.5)) why = "carriageway";
                // a written core's car path, which the old caps and the ribbons do not cover (#1929)
                else if (carPaths?.Blocks(sign.At, RoadSigns.PoleDiameter * 0.5) == true) why = "car path";
                else if (buildings.Contains(sign.At)) why = "building";
                else if (grids is not null && SampleGround(grids, sign.At.X, sign.At.Y) is var ground
                         && !double.IsNaN(ground) && Math.Abs(ground - road) > SignMaxGroundStep) why = "no verge";
                var list = Get(props, source.Tile);
                var local = Local(source.Tile, [sign.At], _ => road, 0f);
                if (why is null && list.Any(p => p.Type == sign.Type
                        && Math.Abs(p.X - local[0]) < 1.5f && Math.Abs(p.Z - local[2]) < 1.5f)) why = "duplicate";
                if (why is not null) { stats.Reject(sign.Type, why); continue; }

                var side = CrossSectionPlanner.Attributes(source.Line);
                float kerb = sign.OnSidewalk ? Math.Max(side.Left.KerbCm, side.Right.KerbCm) / 100f : 0f;
                float lower = sign.OnSidewalk ? RoadSigns.LowerEdgeSidewalk : RoadSigns.LowerEdge;
                // heading about +Y, 0 = facing -Z (north): the plate's front looks along Facing
                var facing = Plane.DirectionToTile(source.Tile, sign.At, sign.Facing);
                float heading = (float)Math.Atan2(-facing.X, facing.Y);
                list.Add(new RoadPointProp(sign.Type, sign.Variant, PropFlags.Solid, local[0], road + kerb, local[2],
                    heading, lower + RoadSigns.PlateHeight(sign.Type, sign.Variant)));
                Get(priority.SignsOf, sign.LinkId).Add((source.Tile, list.Count - 1));
                stats.Place(sign.Type);
            }
        }
    }

    /// <summary>Mirror of PaintEmitter's bridge lift: a deck is drawn this far above its line.</summary>
    private const float PaintBridgeLift = 0.15f;

    private static List<T> Get<TKey, T>(Dictionary<TKey, List<T>> d, TKey id) where TKey : notnull
    {
        if (!d.TryGetValue(id, out var l)) d[id] = l = new List<T>();
        return l;
    }

    private static float[] Local(TileId id, IReadOnlyList<Vec2> plan, Func<Vec2, float> height, float lift)
    {
        var v = new float[plan.Count * 3];
        for (int i = 0; i < plan.Count; i++)
        {
            v[i * 3] = (float)(plan[i].X - Plane.West(id));
            v[i * 3 + 1] = height(plan[i]) + lift;
            v[i * 3 + 2] = (float)(Plane.North(id) - plan[i].Y);
        }
        return v;
    }

    /// <summary>The junction's arm mouths and their heights, as <see cref="ToJunction"/> weights them.</summary>
    private static List<(Vec2 At, float Height)> Anchors(Junction junction, RoadNetwork net)
    {
        var anchors = new List<(Vec2 At, float Height)>();
        foreach (var arm in junction.Arms)
            if (net.Links[arm.LinkId].Tag is Source source)
            {
                var mid = (arm.Left + arm.Right) * 0.5;
                anchors.Add((mid, source.SampleHeight(mid)));
            }
        return anchors;
    }

    /// <summary>
    /// Building footprints of a block, from the <c>.bldg</c> tiles beside the roads: a sign never
    /// stands inside a building. A point is inside when a triangle of the building covers it in
    /// plan (the roof always does). Loaded lazily per tile, each tile's roof triangles in <see cref="Cell"/> m cells (#854: a
    /// junction's corner asks thousands of points; scanning every building of nine tiles made planning the cores slow).
    /// </summary>
    internal sealed class Footprints(Func<TileId, BuildingTile?> source, IUnits units)
    {
        // the buildings' own tiles, whatever frame the block's records are in (#1660)
        private const double Cell = 10;
        // per cell its roof triangles in plan, each as its box then its corners (10 numbers): a big building's box held a point
        // that was then tried against every triangle of its roof
        private readonly Dictionary<TileId, Dictionary<(int X, int Z), List<double>>> _tiles = new();
        // the same points are asked again and again (a core's corners are laid over and over while its turns are narrowed, each
        // radius tried along the same bisector): a Geneva block took hours (#1279). Exact points, so the answers are the same
        private readonly Dictionary<(double X, double Y), bool> _asked = new(BitsComparer.Instance);

        /// <summary>A point's two doubles compared and hashed by their bits (#2077: the default tuple comparer was most of a lookup).</summary>
        private sealed class BitsComparer : IEqualityComparer<(double X, double Y)>
        {
            public static readonly BitsComparer Instance = new();
            public bool Equals((double X, double Y) a, (double X, double Y) b) => a.X.Equals(b.X) && a.Y.Equals(b.Y);
            public int GetHashCode((double X, double Y) p)
            {
                ulong h = (ulong)BitConverter.DoubleToInt64Bits(p.X) * 0x9E3779B97F4A7C15UL ^ (ulong)BitConverter.DoubleToInt64Bits(p.Y);
                h *= 0xBF58476D1CE4E5B9UL;
                return (int)(h ^ (h >> 31));
            }
        }

        public bool Contains(Vec2 p)
        {
            // (#2140) a point no building tile round it holds a cell at is in none: what Scan finds there too, without the memo (a
            // design without buildings, Geneva's OSM square, asked millions of points, the memo's lookups half its cores' time)
            if (!AnyCell(p)) return false;
            if (_asked.TryGetValue((p.X, p.Y), out var known)) return known;
            if (_asked.Count > 4_000_000) _asked.Clear();
            return _asked[(p.X, p.Y)] = Scan(p);
        }

        /// <summary>Whether a tile round <paramref name="p"/> has a cell holding it: false only where <see cref="Scan"/> is.</summary>
        private bool AnyCell(Vec2 p)
        {
            // the points asked come in runs round one junction: the last tile's neighbours with buildings, kept (a tile's cells are
            // final once loaded)
            var at = units.TileAt(p.X, p.Y);
            if (at != _lastAt)
            {
                _lastAt = at;
                _lastNear = Near(at).Select(id => (id, Load(id))).Where(x => x.Item2.Count > 0).ToArray();
            }
            foreach (var (id, cells) in _lastNear)
            {
                double x = p.X - units.West(id), z = units.North(id) - p.Y;
                if (cells.ContainsKey(((int)Math.Floor(x / Cell), (int)Math.Floor(z / Cell)))) return true;
            }
            return false;
        }

        /// <summary>A tile and the eight round it, in <see cref="IUnits.Around"/>'s order, kept (#2140: an iterator per point asked).</summary>
        private TileId[] Near(TileId at) => _near.TryGetValue(at, out var near) ? near : _near[at] = units.Around(at, 1).ToArray();
        private readonly Dictionary<TileId, TileId[]> _near = new();
        private TileId _lastAt = new(int.MinValue, int.MinValue);
        private (TileId Id, Dictionary<(int X, int Z), List<double>> Cells)[] _lastNear = [];

        private bool Scan(Vec2 p)
        {
            var at = units.TileAt(p.X, p.Y);
            foreach (var id in Near(at))
            {
                double x = p.X - units.West(id), z = units.North(id) - p.Y;
                if (!Load(id).TryGetValue(((int)Math.Floor(x / Cell), (int)Math.Floor(z / Cell)), out var here)) continue;
                for (int t = 0; t + 9 < here.Count; t += 10)
                {
                    if (x < here[t] || x > here[t + 2] || z < here[t + 1] || z > here[t + 3]) continue;
                    if (InTriangle(x, z, here[t + 4], here[t + 5], here[t + 6], here[t + 7], here[t + 8], here[t + 9])) return true;
                }
            }
            return false;
        }

        private Dictionary<(int X, int Z), List<double>> Load(TileId id)
        {
            if (_tiles.TryGetValue(id, out var cells)) return cells;
            _tiles[id] = cells = new();
            // a building tile that is missing or will not decode only loses this check
            if (source(id) is not { } tile) return cells;
            foreach (var b in tile.Buildings)
                for (int t = 0; t + 8 < b.Triangles.Length; t += 9)
                {
                    double ax = b.Triangles[t], az = b.Triangles[t + 2], bx = b.Triangles[t + 3], bz = b.Triangles[t + 5], cx = b.Triangles[t + 6], cz = b.Triangles[t + 8];
                    // a wall is a line in plan and covers no point
                    if (Math.Abs((bx - ax) * (cz - az) - (bz - az) * (cx - ax)) < 1e-9) continue;
                    double minX = Math.Min(ax, Math.Min(bx, cx)), maxX = Math.Max(ax, Math.Max(bx, cx));
                    double minZ = Math.Min(az, Math.Min(bz, cz)), maxZ = Math.Max(az, Math.Max(bz, cz));
                    for (int gx = (int)Math.Floor(minX / Cell); gx <= (int)Math.Floor(maxX / Cell); gx++)
                        for (int gz = (int)Math.Floor(minZ / Cell); gz <= (int)Math.Floor(maxZ / Cell); gz++)
                            (cells.TryGetValue((gx, gz), out var list) ? list : cells[(gx, gz)] = []).AddRange([minX, minZ, maxX, maxZ, ax, az, bx, bz, cx, cz]);
                }
            return cells;
        }

        private static bool InTriangle(double px, double pz, double ax, double az, double bx, double bz, double cx, double cz)
        {
            double d1 = (px - bx) * (az - bz) - (ax - bx) * (pz - bz);
            double d2 = (px - cx) * (bz - cz) - (bx - cx) * (pz - cz);
            double d3 = (px - ax) * (cz - az) - (cx - ax) * (pz - az);
            bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
            return !(neg && pos);
        }
    }
}
