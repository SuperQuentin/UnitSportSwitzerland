namespace UnitSport.Tools.RoadGen.Rewrite;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Junctions;

public static partial class TileRewriter
{
    /// <summary>
    /// The block's final car carriageways on a 20 m grid, as the game builds them: each plain piece out to its kerbs (its half width,
    /// its kerb's shift, as SegmentSections builds it), each transition's piece by its strips (#2944: a kerb-side
    /// pocket or a merged median wider than the street is carriageway too), and the ground-level junction cores.
    /// <see cref="IsClear"/> asks whether a spot is off every one (the street look's spots, #2440); <see cref="Find"/> where a foot
    /// stands on one, and where the nearest ground off it lies (#3009's last step, <see cref="LaneFurniture"/>).
    /// </summary>
    public sealed class CarriagewayIndex
    {
        private const double Cell = 20;

        /// <summary>A transition's piece is cut into runs this long (m), each with its edges at both ends.</summary>
        private const double TransitionStep = 4;

        /// <summary>How far round a junction surface's edge a spot still counts as on it (m): the props' radii and a margin.</summary>
        private const double SurfaceReach = 1.5;

        /// <summary>The kerb assumed round a junction core where no street beside it says (m).</summary>
        private const double CoreKerb = 0.12;

        /// <summary>
        /// A run of a carriageway: its ends, the stations there (a transition's, else plan metres), how far it reaches left and right
        /// of its drawing at each end, the road's height at each end and each side's kerb height; a transition's piece its transition.
        /// </summary>
        private readonly record struct Run(double AX, double AZ, double BX, double BZ, double SA, double SB, double LA, double RA, double LB, double RB,
            double YA, double YB, double KerbL, double KerbR, RoadTransition? T);

        private readonly Dictionary<(int, int), List<Run>> _cells = new();

        private readonly Dictionary<(int, int), List<(double AX, double AZ, double BX, double BZ, double CX, double CZ, double Y)>> _surfaces = new();
        private readonly Dictionary<(int, int), List<(double AX, double AZ, double BX, double BZ, double CX, double CZ)>> _ground = new();

        /// <summary>Whether an area prop is raised ground a prop may stand on (#3009): not a flush mini disc, a pavement strip or a gore.</summary>
        public static bool IsGround(RoadAreaProp a) => a.Type switch
        {
            AreaPropType.Island => a.Variant != 1,
            AreaPropType.SplitterIsland or AreaPropType.Sidewalk or AreaPropType.Grass => true,
            _ => false,
        };

        /// <summary>Whether (x, z) stands on raised ground (<see cref="IsGround"/>).</summary>
        public bool OnGround(double x, double z)
        {
            if (!_ground.TryGetValue(CellOf(x, z), out var tris)) return false;
            foreach (var (ax, az, bx, bz, cx, cz) in tris)
                if (TriangleDistance(x, z, ax, az, bx, bz, cx, cz) <= 0) return true;
            return false;
        }

        // the cores' outlines (an edge of one triangle only), for the way out of a core
        private readonly Dictionary<(int, int), List<(double AX, double AZ, double BX, double BZ)>> _outlines = new();

        public CarriagewayIndex(List<RoadSegment> segments, List<RoadJunction>? junctions = null, IReadOnlyList<RoadTransition>? transitions = null,
            IEnumerable<RoadAreaProp>? ground = null)
        {
            // raised ground over or beside the carriageway (#3009): refuge and splitter islands, tram platforms, sidewalk corners, grass;
            // a foot on one stands on ground, whatever strip or core lies under it
            foreach (var a in ground ?? [])
            {
                if (!IsGround(a)) continue;
                var v = a.Vertices;
                for (int t = 0; t + 2 < a.Indices.Length; t += 3)
                {
                    int i = a.Indices[t] * 3, k = a.Indices[t + 1] * 3, m = a.Indices[t + 2] * 3;
                    var tri = (v[i], v[i + 2], v[k], v[k + 2], v[m], v[m + 2]);
                    Add(_ground, Math.Min(tri.Item1, Math.Min(tri.Item3, tri.Item5)), Math.Max(tri.Item1, Math.Max(tri.Item3, tri.Item5)),
                        Math.Min(tri.Item2, Math.Min(tri.Item4, tri.Item6)), Math.Max(tri.Item2, Math.Max(tri.Item4, tri.Item6)), tri);
                }
            }
            var transitionOf = new Dictionary<RoadSegment, RoadTransition>(ReferenceEqualityComparer.Instance);
            foreach (var t in transitions ?? []) if (t.Strips.Count > 0) transitionOf.TryAdd(t.Segment, t);
            // the junction surfaces' triangles (ground level, car roads): a spot on or near one is in the junction
            foreach (var j in junctions ?? [])
            {
                if (j.Layer != 0 || !PriorityPlanner.IsCarRoad(j.Class)) continue;
                var v = j.Vertices;
                var edges = new Dictionary<(int, int), int>();
                for (int t = 0; t + 2 < j.Indices.Length; t += 3)
                {
                    int a = j.Indices[t] * 3, b = j.Indices[t + 1] * 3, c = j.Indices[t + 2] * 3;
                    var tri = (v[a], v[a + 2], v[b], v[b + 2], v[c], v[c + 2], (double)(v[a + 1] + v[b + 1] + v[c + 1]) / 3);
                    Add(_surfaces, Math.Min(tri.Item1, Math.Min(tri.Item3, tri.Item5)) - SurfaceReach, Math.Max(tri.Item1, Math.Max(tri.Item3, tri.Item5)) + SurfaceReach,
                        Math.Min(tri.Item2, Math.Min(tri.Item4, tri.Item6)) - SurfaceReach, Math.Max(tri.Item2, Math.Max(tri.Item4, tri.Item6)) + SurfaceReach, tri);
                    foreach (var (p, q) in (ReadOnlySpan<(int, int)>)[(a, b), (b, c), (c, a)])
                    {
                        var key = p < q ? (p, q) : (q, p);
                        edges[key] = edges.GetValueOrDefault(key) + 1;
                    }
                }
                foreach (var ((p, q), count) in edges)
                {
                    if (count != 1) continue;
                    double ax = v[p], az = v[p + 2], bx = v[q], bz = v[q + 2];
                    Add(_outlines, Math.Min(ax, bx) - Cell, Math.Max(ax, bx) + Cell, Math.Min(az, bz) - Cell, Math.Max(az, bz) + Cell, (ax, az, bx, bz));
                }
            }
            foreach (var s in segments)
            {
                if (!PriorityPlanner.IsCarRoad(s.Class) || s.PointCount < 2) continue;
                var at = s.Attributes;
                double half = s.Width * 0.5;
                double kerbL = at.Left.KerbCm / 100.0, kerbR = at.Right.KerbCm / 100.0;
                var p = s.Points;
                var tr = transitionOf.GetValueOrDefault(s);
                double length = 0;
                for (int i = 0; i + 1 < s.PointCount; i++) length += Math.Sqrt(Sq(p[i * 3 + 3] - p[i * 3]) + Sq(p[i * 3 + 5] - p[i * 3 + 2]));
                // (a transition's stations are plan metres along the segment from its first point); a plain piece reaches its
                // kerb, shifted along the piece, as SegmentSections builds it (its edge lanes are inside its width)
                (double L, double R) Reach(double station)
                {
                    if (tr is not null)
                    {
                        var (left, right) = tr.CarriagewayAt(Math.Clamp(station, 0, tr.Stations[^1]));
                        return (-left, right);
                    }
                    double f = length > 1e-9 ? Math.Clamp(station / length, 0, 1) : 0;
                    return (half + at.Left.ShiftAt(f), half + at.Right.ShiftAt(f));   // (bike and bus lanes lie inside the width: RoadCrossSection)
                }
                bool shifted = at.Left.ShiftStartCm != at.Left.ShiftEndCm || at.Right.ShiftStartCm != at.Right.ShiftEndCm;
                double along = 0;
                for (int i = 0; i + 1 < s.PointCount; i++)
                {
                    double ax = p[i * 3], ay = p[i * 3 + 1], az = p[i * 3 + 2], bx = p[i * 3 + 3], by = p[i * 3 + 4], bz = p[i * 3 + 5];
                    double seg = Math.Sqrt(Sq(bx - ax) + Sq(bz - az));
                    int runs = tr is null && !shifted ? 1 : Math.Max(1, (int)Math.Ceiling(seg / TransitionStep));
                    for (int r = 0; r < runs; r++)
                    {
                        double f0 = (double)r / runs, f1 = (double)(r + 1) / runs;
                        double x0r = ax + (bx - ax) * f0, z0r = az + (bz - az) * f0, x1r = ax + (bx - ax) * f1, z1r = az + (bz - az) * f1;
                        double s0 = along + seg * f0, s1 = along + seg * f1;
                        var (la, ra) = Reach(s0);
                        var (lb, rb) = Reach(s1);
                        double reach = Math.Max(Math.Max(la, ra), Math.Max(lb, rb));
                        Add(_cells, Math.Min(x0r, x1r) - reach, Math.Max(x0r, x1r) + reach, Math.Min(z0r, z1r) - reach, Math.Max(z0r, z1r) + reach,
                            new Run(x0r, z0r, x1r, z1r, s0, s1, la, ra, lb, rb, ay + (by - ay) * f0, ay + (by - ay) * f1, kerbL, kerbR, tr));
                    }
                    along += seg;
                }
            }
        }

        private static void Add<T>(Dictionary<(int, int), List<T>> cells, double x0, double x1, double z0, double z1, T item)
        {
            int cx0 = (int)Math.Floor(x0 / Cell), cx1 = (int)Math.Floor(x1 / Cell), cz0 = (int)Math.Floor(z0 / Cell), cz1 = (int)Math.Floor(z1 / Cell);
            for (int cx = cx0; cx <= cx1; cx++)
                for (int cz = cz0; cz <= cz1; cz++)
                    (cells.TryGetValue((cx, cz), out var l) ? l : cells[(cx, cz)] = []).Add(item);
        }

        private static (int, int) CellOf(double x, double z) => ((int)Math.Floor(x / Cell), (int)Math.Floor(z / Cell));

        /// <summary>A spot's place on a run: how far along it (0-1, clamped), its distance from the drawing and on which side.</summary>
        private static (double T, double D, bool Right) On(in Run r, double x, double z)
        {
            double dx = r.BX - r.AX, dz = r.BZ - r.AZ, l2 = dx * dx + dz * dz;
            double t = l2 < 1e-12 ? 0 : Math.Clamp(((x - r.AX) * dx + (z - r.AZ) * dz) / l2, 0, 1);
            double d = Math.Sqrt(Sq(x - r.AX - dx * t) + Sq(z - r.AZ - dz * t));
            // the drawing's right in the frame (x east, z south): (-dz, dx)
            return (t, d, (x - r.AX) * -dz + (z - r.AZ) * dx > 0);
        }

        /// <summary>Whether a spot of <paramref name="radius"/> is clear of every carriageway and junction core, with a 0.2 m margin.</summary>
        public bool IsClear(double x, double z, double radius)
        {
            var cell = CellOf(x, z);
            if (OnGround(x, z)) return true;   // on an island or a corner: ground, however near the road (#3009)
            if (_surfaces.TryGetValue(cell, out var tris))
                foreach (var (ax, az, bx, bz, cx, cz, _) in tris)
                    if (TriangleDistance(x, z, ax, az, bx, bz, cx, cz) < Math.Min(radius + 0.2, SurfaceReach)) return false;
            if (!_cells.TryGetValue(cell, out var list)) return true;
            foreach (var r in list)
            {
                var (t, d, right) = On(r, x, z);
                double reach = right ? r.RA + (r.RB - r.RA) * t : r.LA + (r.LB - r.LA) * t;
                if (d < reach + radius + 0.2) return false;
            }
            return true;
        }

        /// <summary>
        /// Where a foot stands on a carriageway (#3009): <see cref="Depth"/> how far in (0 off every one, or on a raised island, which
        /// is no road), the ground's height there, and the ground off it nearest first: each a line across from a point at the kerb
        /// (or an island's edge) outward (<see cref="Way"/>), how far the ground runs (an island's width, else open), its kerb, how far it is.
        /// </summary>
        public readonly record struct Way(double X, double Z, double DirX, double DirZ, double Room, double Kerb, double Dist);

        public readonly record struct Hit(double Depth, double RoadY, double AlongX, double AlongZ, List<Way> Ways);

        /// <summary>The deepest carriageway under (<paramref name="x"/>, <paramref name="z"/>), with its ways off; Depth 0 where none is.</summary>
        public Hit Find(double x, double z)
        {
            var cell = CellOf(x, z);
            Hit best = new(0, 0, 0, 0, []);
            if (OnGround(x, z)) return best;
            if (_cells.TryGetValue(cell, out var list))
                foreach (var r in list)
                {
                    var (t, d, right) = On(r, x, z);
                    double reachL = r.LA + (r.LB - r.LA) * t, reachR = r.RA + (r.RB - r.RA) * t;
                    double o = right ? d : -d;
                    if (o <= -reachL || o >= reachR) continue;
                    double ux = r.BX - r.AX, uz = r.BZ - r.AZ, ul = Math.Sqrt(ux * ux + uz * uz);
                    if (ul < 1e-9) continue;
                    ux /= ul;
                    uz /= ul;
                    double rx = -uz, rz = ux;
                    double fx = r.AX + (r.BX - r.AX) * t, fz = r.AZ + (r.BZ - r.AZ) * t, y = r.YA + (r.YB - r.YA) * t;
                    Way Out(double offset, double sign, double room, double kerb) => new(fx + rx * offset, fz + rz * offset, rx * sign, rz * sign, room, kerb, Math.Abs(offset - o));
                    var ways = new List<(double Dist, Way W)>
                    {
                        (reachR - o, Out(reachR, 1, double.PositiveInfinity, r.KerbR)),
                        (o + reachL, Out(-reachL, -1, double.PositiveInfinity, r.KerbL)),
                    };
                    double depth = Math.Min(reachR - o, o + reachL);
                    if (r.T is { } tr)
                    {
                        double s = r.SA + (r.SB - r.SA) * t;
                        var (first, last) = tr.Carriageway;
                        bool onIsland = false;
                        for (int k = Math.Max(0, first); k <= last && k >= 0; k++)
                        {
                            if (tr.Strips[k].Kind != StripKind.Island) continue;
                            var (a, b) = tr.SpanAt(k, s);
                            if (b - a < 0.05) continue;
                            if (o > a && o < b) { onIsland = true; break; }
                            // an island beside the foot is ground off the road too, entered over its near edge
                            if (b <= o) { ways.Add((o - b, Out(b, -1, b - a, r.KerbL))); depth = Math.Min(depth, o - b); }
                            else { ways.Add((a - o, Out(a, 1, b - a, r.KerbR))); depth = Math.Min(depth, a - o); }
                        }
                        if (onIsland) continue;
                    }
                    if (depth <= best.Depth) continue;
                    best = new Hit(depth, y, ux, uz, ways.OrderBy(w => w.Dist).Select(w => w.W).ToList());
                }
            // a junction core: out over its nearest outline edge
            if (_surfaces.TryGetValue(cell, out var tris))
                foreach (var (ax, az, bx, bz, cx, cz, ty) in tris)
                {
                    if (TriangleDistance(x, z, ax, az, bx, bz, cx, cz) > 0) continue;
                    if (!_outlines.TryGetValue(cell, out var outline)) break;
                    double near = double.MaxValue, nx = 0, nz = 0, ex = 0, ez = 0;
                    foreach (var (px, pz, qx, qz) in outline)
                    {
                        double dx = qx - px, dz = qz - pz, l2 = dx * dx + dz * dz;
                        double u = l2 < 1e-12 ? 0 : Math.Clamp(((x - px) * dx + (z - pz) * dz) / l2, 0, 1);
                        double kx = px + dx * u, kz = pz + dz * u, dd = Math.Sqrt(Sq(x - kx) + Sq(z - kz));
                        if (dd < near) (near, nx, nz, ex, ez) = (dd, kx, kz, dx, dz);
                    }
                    if (near == double.MaxValue || near <= best.Depth) break;
                    double ox = nx - x, oz = nz - z, ol = Math.Sqrt(ox * ox + oz * oz);
                    if (ol < 1e-6)
                    {
                        // on the outline itself: across the edge, away from the triangle's middle
                        double el = Math.Sqrt(ex * ex + ez * ez);
                        (ox, oz) = (-ez / el, ex / el);
                        double mx = (ax + bx + cx) / 3 - x, mz = (az + bz + cz) / 3 - z;
                        if (ox * mx + oz * mz > 0) (ox, oz) = (-ox, -oz);
                    }
                    else (ox, oz) = (ox / ol, oz / ol);
                    best = new Hit(Math.Max(near, 0.01), ty, -oz, ox, [new Way(nx, nz, ox, oz, double.PositiveInfinity, KerbNear(x, z), near)]);
                    break;
                }
            return best;
        }

        /// <summary>Whether a spot is within <paramref name="reach"/> of a ground-level junction core (its corners, #3009).</summary>
        public bool NearCore(double x, double z, double reach)
        {
            if (!_surfaces.TryGetValue(CellOf(x, z), out var tris)) return false;
            foreach (var (ax, az, bx, bz, cx, cz, _) in tris)
                if (TriangleDistance(x, z, ax, az, bx, bz, cx, cz) < Math.Min(reach, SurfaceReach)) return true;
            return false;
        }

        /// <summary>The kerb of the streets round a spot (a core's), <see cref="CoreKerb"/> where none says.</summary>
        private double KerbNear(double x, double z)
        {
            if (!_cells.TryGetValue(CellOf(x, z), out var list) || list.Count == 0) return CoreKerb;
            return list.Max(r => Math.Max(r.KerbL, r.KerbR));
        }

        /// <summary>A point's distance to a triangle (0 inside it).</summary>
        internal static double TriangleDistance(double x, double z, double ax, double az, double bx, double bz, double cx, double cz)
        {
            double d1 = (x - bx) * (az - bz) - (ax - bx) * (z - bz);
            double d2 = (x - cx) * (bz - cz) - (bx - cx) * (z - cz);
            double d3 = (x - ax) * (cz - az) - (cx - ax) * (z - az);
            bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
            if (!(neg && pos)) return 0;
            return Math.Min(Edge(x, z, ax, az, bx, bz), Math.Min(Edge(x, z, bx, bz, cx, cz), Edge(x, z, cx, cz, ax, az)));
        }

        private static double Edge(double x, double z, double ax, double az, double bx, double bz)
        {
            double dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
            double t = l2 < 1e-12 ? 0 : Math.Clamp(((x - ax) * dx + (z - az) * dz) / l2, 0, 1);
            return Math.Sqrt(Sq(x - ax - dx * t) + Sq(z - az - dz * t));
        }
    }

    /// <summary>A crosswalk's waiting room at each end, past its bars' reach (m): no prop moved there (#3009).</summary>
    private const double CrosswalkWait = 1.5;

    /// <summary>Repeating furniture moved by the last step keeps this far off a junction core: its kerb corners (m).</summary>
    private const double CornerClear = 1.5;

    /// <summary>
    /// What the last step (#3009) may not move a prop onto, besides the carriageways: a building, a crosswalk and its waiting room
    /// (the zebras and ladders painted so far, before the profile whitens them), and for what repeats along the street a junction
    /// core's corners. Driveways are car roads, so <see cref="CarriagewayIndex"/> keeps them clear already.
    /// </summary>
    private static Func<double, double, double, LaneFurniture.Role, bool> FurnitureBlocked(CarriagewayIndex road, Footprints buildings,
        Dictionary<TileId, List<RoadPaint>> paint)
    {
        double west = Plane.West(BlockFrame.Lines), north = Plane.North(BlockFrame.Lines);
        var walks = new Dictionary<(int, int), List<(double X, double Z, double R)>>();
        foreach (var (tile, marks) in paint)
        {
            if (tile == BlockFrame.Band) continue;
            foreach (var m in marks)
            {
                if (m.Type is not (PaintType.YellowSolid or PaintType.WhiteSolid) || m.Shape != PaintShape.Triangles || m.Vertices.Length < 36 || m.Vertices.Length % 12 != 0) continue;
                double mx = 0, mz = 0;
                int n = m.Vertices.Length / 3;
                for (int i = 0; i < m.Vertices.Length; i += 3) { mx += m.Vertices[i]; mz += m.Vertices[i + 2]; }
                mx /= n;
                mz /= n;
                double r = 0;
                for (int i = 0; i < m.Vertices.Length; i += 3) r = Math.Max(r, Math.Sqrt(Sq(m.Vertices[i] - mx) + Sq(m.Vertices[i + 2] - mz)));
                r += CrosswalkWait;
                for (int cx = (int)Math.Floor((mx - r) / 20); cx <= (int)Math.Floor((mx + r) / 20); cx++)
                    for (int cz = (int)Math.Floor((mz - r) / 20); cz <= (int)Math.Floor((mz + r) / 20); cz++)
                        (walks.TryGetValue((cx, cz), out var l) ? l : walks[(cx, cz)] = []).Add((mx, mz, r));
            }
        }
        return (x, z, radius, role) =>
        {
            foreach (var (dx, dz) in (ReadOnlySpan<(double, double)>)[(0, 0), (radius, 0), (-radius, 0), (0, radius), (0, -radius)])
                if (buildings.Contains(new Vec2(west + x + dx, north - z - dz))) return true;
            if (walks.TryGetValue(((int)Math.Floor(x / 20), (int)Math.Floor(z / 20)), out var near))
                foreach (var (wx, wz, r) in near)
                    if (Sq(x - wx) + Sq(z - wz) < Sq(r + radius)) return true;
            return role == LaneFurniture.Role.Repeats && road.NearCore(x, z, CornerClear + radius);
        };
    }
}
