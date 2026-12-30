using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Village;

/// <summary>A door the plot edges leave a gap for (#2461): where it is, which way it opens, how wide, whether a car drives through it.</summary>
/// <param name="Shop">A shop front's or a venue's door (#3557): its building gets no garden fence.</param>
public readonly record struct EdgeDoor(int Building, Vector2 At, Vector2 Out, float Y, float Width, bool Vehicle, bool Main, bool Linked, bool Shop = false);

/// <summary>
/// Plot edges along village roads (#2461, Street life S23). S10's frontage starts at a house's main door, so a house whose door is
/// off the street, too far back, or a block of flats (not a candidate) left the road running straight into lawn. This pass walks
/// the streets instead: along each side of every village street, 1.6 m past its edge (a mown verge), every stretch that fronts a
/// house's or a block's plot gets that plot's own frontage (the same kind and colour S10 gives the house, so the two meet), with a
/// gap at every door whose way out crosses it: a gate for a front door, a yard entrance and a gravel or asphalt drive for a garage
/// or barn door, a letterbox beside a house's gate. Where S10 (or a mountain lane's wall) already stands, it lays nothing.
/// Rules and numbers: <c>docs/notes/terrain/village-dressing.md</c>.
/// </summary>
public static partial class VillagePlan
{
    /// <summary>A stretch of street is a plot's frontage when the plot's building stands within this of it (its box), metres.</summary>
    public const float EdgeOwnerReach = 30f;

    /// <summary>The walk along a street's side samples every this many metres.</summary>
    public const float EdgeStep = 0.5f;

    /// <summary>A run shorter than this is not laid (a stub between a gate and a corner).</summary>
    public const float EdgeMinRun = 1.0f;

    /// <summary>A drive's width (a garage's or a barn's door), a garden path's, metres.</summary>
    public const float DriveWidth = 3.0f, PathWidth = 1.2f;

    /// <summary>The share of house gates with a letterbox beside them.</summary>
    public const float LetterboxShare = 0.7f;

    /// <summary>
    /// A <see cref="DressKind.Drive"/>'s variant: its width (cm, low 12 bits), its rise along its +X (cm, signed, offset by 2048, the
    /// next 12 bits), and bit 24 for asphalt (else gravel).
    /// </summary>
    public static int DriveVariant(float width, float rise, bool asphalt) =>
        Math.Clamp((int)MathF.Round(width * 100f), 0, 4095) | Math.Clamp((int)MathF.Round(rise * 100f) + 2048, 0, 4095) << 12 | (asphalt ? 1 << 24 : 0);

    private const int SaltDrive = 12, SaltLetterbox = 13;

    /// <summary>The streets a plot edge lines: the village's own (a main road through it too); not tracks, paths or motorways.</summary>
    private static bool EdgedClass(RoadClass c) => c is RoadClass.Major or RoadClass.Road or RoadClass.Minor or RoadClass.Lane;

    /// <summary>The buildings whose plot gets an edge: houses and blocks of flats (a villa suburb's hedges, a village's flats).</summary>
    private static bool EdgedKind(BuildingKind k) => k is BuildingKind.House or BuildingKind.Apartment;

    private sealed partial class Ctx
    {
        /// <summary>
        /// Whether building <paramref name="i"/>'s plot gets an edge: a house or a block of flats, or a building the register did
        /// not match (<see cref="BuildingKind.Other"/>) of a house's size, which in a village is nearly always one.
        /// </summary>
        private bool Edged(int i)
        {
            if (i < 0 || i >= input.Tile.Buildings.Count) return false;
            var k = input.Tile.Buildings[i].Kind;
            return EdgedKind(k) || (k == BuildingKind.Other && boxes.Area(i) is >= OtherHouseMin and <= OtherHouseMax);
        }

        /// <summary>The plan area an unmatched building has to be a house's, square metres (not a shed, not a hall).</summary>
        private const float OtherHouseMin = 60f, OtherHouseMax = 400f;

        /// <summary>
        /// The frontage pieces already laid (S10's, a mountain lane's walls), sampled every half metre on a 4 m lattice: a street's
        /// side within <see cref="CoverReach"/> of one is taken.
        /// </summary>
        private Dictionary<long, List<Vector2>>? _cover;
        private const float CoverCell = 4f, CoverReach = 1.3f;

        private static long CoverKey(int x, int z) => (long)x << 32 | (uint)z;

        private void Cover(Vector2 p)
        {
            var key = CoverKey((int)MathF.Floor(p.X / CoverCell), (int)MathF.Floor(p.Y / CoverCell));
            if (!_cover!.TryGetValue(key, out var list)) _cover[key] = list = new List<Vector2>();
            list.Add(p);
        }

        private void CoverLine(Vector2 mid, Vector2 along, float len)
        {
            int n = Math.Max(1, (int)MathF.Ceiling(len / EdgeStep));
            for (int k = 0; k <= n; k++) Cover(mid + along * (-len * 0.5f + len * k / n));
        }

        private bool Covered(Vector2 p)
        {
            int cx = (int)MathF.Floor(p.X / CoverCell), cz = (int)MathF.Floor(p.Y / CoverCell);
            for (int z = cz - 1; z <= cz + 1; z++)
                for (int x = cx - 1; x <= cx + 1; x++)
                    if (_cover!.TryGetValue(CoverKey(x, z), out var list))
                        foreach (var q in list)
                            if (q.DistanceSquaredTo(p) < CoverReach * CoverReach) return true;
            return false;
        }

        /// <summary>A piece's +X in plan (its run's direction): <see cref="YawOf"/> turns +Z to its front.</summary>
        private static Vector2 AlongOf(float yaw) => new(MathF.Cos(yaw), -MathF.Sin(yaw));

        /// <summary>
        /// Where a door's way out meets the line <paramref name="clear"/> from the streets' edge (sphere-traced, as S10's frontage
        /// finds it), or null with no street within <see cref="FrontReach"/>.
        /// </summary>
        private float? Trace(Vector2 from, Vector2 outward, float clear)
        {
            float t = 0;
            while (t < FrontReach)
            {
                float left = roads.Edge(from + outward * t) - clear;
                if (left <= 0.05f) return t;
                t += Math.Max(0.1f, left);
            }
            return null;
        }

        public void Edges(SettlementMap map)
        {
            if (roads.Empty || input.Roads == null) return;
            _cover = new Dictionary<long, List<Vector2>>();
            foreach (var it in items)
                if (it.Kind is DressKind.Hedge or DressKind.PicketFence or DressKind.RailFence or DressKind.StoneWall or DressKind.WallFence
                    or DressKind.RetainingWall)
                    CoverLine(it.At, AlongOf(it.Yaw), it.Length);
                else if (it.Kind == DressKind.GatePosts)
                    CoverLine(it.At, AlongOf(it.Yaw), it.Length + 0.6f);

            var place = new Dictionary<long, Settlement>();
            Settlement PlaceOf(Vector2 p)
            {
                var key = CoverKey((int)MathF.Floor(p.X / 25f), (int)MathF.Floor(p.Y / 25f));
                if (!place.TryGetValue(key, out var s)) place[key] = s = VillageSense.Of(map, p);
                return s;
            }
            // the streets and footpaths a door's way may end on (#2570)
            var ways = StreetsAndPaths;

            // the gaps: every door whose way out crosses a street's side, with its drive or path to the street
            var gaps = new List<(Vector2 At, float Half, EdgeDoor Door, bool Taken)>();
            EstateWays(gaps, ways);
            for (int di = 0; di < input.Doors.Count; di++)
            {
                var d = input.Doors[di];
                if (_served.Contains(di) || d.Width <= 0 || d.Out.LengthSquared() < 1e-4f) continue;
                var o = d.Out.Normalized();
                if (Trace(d.At, o, FenceToRoad) is not { } t || t < 0.5f) continue;
                var at = d.At + o * t;
                float half = (d.Vehicle ? YardGate : Gate) * 0.5f;
                gaps.Add((at, half, d, Covered(at)));
                // a drive from a garage's or a barn's door to the street's edge, unless the garage already has its own link (#558);
                // a front door of a house or a block of flats gets a garden path
                bool drive = d.Vehicle && !d.Linked;
                bool path = !d.Vehicle && d.Main && Edged(d.Building);
                if (!drive && !path) continue;
                if (Trace(d.At, o, 0f) is not { } reach || reach < 1f) continue;
                bool asphalt = drive ? U(d.Building, SaltDrive) < 0.45f : input.DoorWays && U(d.Building, SaltDrive) < 0.3f;
                // a house's main door gets its forecourt (#2570), the path going on from under its outer edge
                float start = input.DoorWays && path && PlaceOf(d.At) != Settlement.Town && Forecourt(d, o, asphalt, ways) ? ForecourtDepth - ForecourtOverlap : 0.6f;
                Strip(d, o, reach, drive ? DriveWidth : PathWidth, asphalt, start);
                _served.Add(di);
            }
            // every other village door a way to its nearest street or footpath (#2570)
            if (input.DoorWays) Ways(gaps, PlaceOf, ways);
            // the gaps on the cover's lattice (a gap's half-width plus its margin stays under a cell)
            var gapCells = new Dictionary<long, List<int>>();
            for (int i = 0; i < gaps.Count; i++)
            {
                var key = CoverKey((int)MathF.Floor(gaps[i].At.X / CoverCell), (int)MathF.Floor(gaps[i].At.Y / CoverCell));
                if (!gapCells.TryGetValue(key, out var l)) gapCells[key] = l = new List<int>();
                l.Add(i);
            }
            bool InGap(Vector2 p)
            {
                int cx = (int)MathF.Floor(p.X / CoverCell), cz = (int)MathF.Floor(p.Y / CoverCell);
                for (int z = cz - 1; z <= cz + 1; z++)
                    for (int x = cx - 1; x <= cx + 1; x++)
                        if (gapCells.TryGetValue(CoverKey(x, z), out var l))
                            foreach (int i in l)
                                if (gaps[i].At.DistanceSquaredTo(p) < (gaps[i].Half + 0.2f) * (gaps[i].Half + 0.2f)) return true;
                return false;
            }

            var runEnds = new List<Vector2>();
            var endsOf = new List<(Vector2 P, int Owner, Vector2 Away)>();
            foreach (var s in input.Roads.Segments)
            {
                if (!EdgedClass(s.Class) || (s.Flags & (RoadFlags.Tunnel | RoadFlags.Bridge)) != 0) continue;
                float off = s.Width * 0.5f + Math.Max(s.Attributes.Left.Reach, s.Attributes.Right.Reach) + FenceToRoad;
                // where each side's last run ended, for the next piece to go on from
                Vector2? endedLeft = null, endedRight = null;
                for (int k = 0; k + 1 < s.PointCount; k++)
                {
                    var a = new Vector2(s.Points[k * 3], s.Points[k * 3 + 2]);
                    var b = new Vector2(s.Points[k * 3 + 3], s.Points[k * 3 + 5]);
                    float len = a.DistanceTo(b);
                    if (len < EdgeStep) continue;
                    var dir = (b - a) / len;
                    var n = new Vector2(-dir.Y, dir.X);
                    // a piece with no house or block near it (fields, woods) is skipped whole
                    if (!boxes.AnyWithin((a + b) * 0.5f, len * 0.5f + off + EdgeOwnerReach, Edged)) { endedLeft = endedRight = null; continue; }
                    foreach (float side in (ReadOnlySpan<float>)[-1f, 1f])
                    {
                        var outward = n * side;
                        var goesOn = side < 0 ? endedLeft : endedRight;
                        Vector2? ends = null;
                        int owner = -1, looked = -1, lookedAt = -100;
                        float from = 0, to = 0;
                        int steps = (int)(len / EdgeStep);
                        for (int q = 0; q <= steps + 1; q++)
                        {
                            int who = -1;
                            float t = q * EdgeStep;
                            if (q <= steps)
                            {
                                var p = a + dir * t + outward * off;
                                if (Open(p, PlaceOf, InGap, goesOn))
                                {
                                    // the plot's owner, looked up every OwnerEvery samples and after every break
                                    if (q - lookedAt >= OwnerEvery || looked < 0) { looked = EdgeOwner(p, outward); lookedAt = q; }
                                    who = looked;
                                }
                                else lookedAt = -100;
                            }
                            if (who == owner && who >= 0) { to = t; continue; }
                            // a run may be short where it goes on from the previous piece's (a bend's pieces are short)
                            if (owner >= 0 && (to - from >= EdgeMinRun || (goesOn != null && from == 0 && to > 0)))
                            {
                                EdgeRun(owner, a + outward * off, dir, from, to, outward, runEnds, endsOf);
                                if (q > steps) ends = a + outward * off + dir * to;
                            }
                            owner = who; from = to = t;
                        }
                        if (side < 0) endedLeft = ends; else endedRight = ends;
                    }
                }
            }

            // gate posts where a run reaches a gap, and a letterbox by a house's gate
            foreach (var (at, half, d, taken) in gaps)
            {
                int owner = d.Building;
                if (owner < 0 || owner >= input.Tile.Buildings.Count || taken) continue;
                bool beside = false;
                foreach (var e in runEnds)
                    if (e.DistanceSquaredTo(at) < (half + 0.9f) * (half + 0.9f)) { beside = true; break; }
                if (!beside || float.IsNaN(G(at))) continue;
                var o = d.Out.Normalized();
                // the posts stand square to the street, not to the door
                if (roads.Direction(at) is { } sd) { var no = new Vector2(sd.Y, -sd.X); o = no.Dot(o) >= 0 ? no : -no; }
                var kind = FrontOf(owner) ?? DressKind.Hedge;
                items.Add(new DressItem(DressKind.GatePosts, at, G(at), YawOf(o), half * 2f, (int)kind | (FrontVariant(owner, kind) & 0xFF) << 8));
                if (!d.Vehicle && Edged(owner) && U(owner, SaltLetterbox) < LetterboxShare)
                {
                    // on the street side of the fence, beside the right-hand post as one walks in
                    var along = new Vector2(-o.Y, o.X);
                    var l = at + along * (half + 0.55f) + o * 0.45f;
                    if (!float.IsNaN(G(l)) && roads.Edge(l) > 0.3f)
                        items.Add(new DressItem(DressKind.Letterbox, l, G(l), YawOf(o), 0, (int)(H(owner, SaltLetterbox) >> 8 & 3), owner));
                }
            }
            // a plot edge stopping in the grass turns back to its house (#2570)
            if (input.DoorWays) Returns(endsOf, gaps);
        }

        private readonly List<int> _near = new();

        /// <summary>A building's footprint in plan, built once: its distinct corners and its triangles that are not flat in plan.</summary>
        private readonly Dictionary<int, (Vector2[] Corners, Vector2[] Tris)> _footprints = new();

        private (Vector2[] Corners, Vector2[] Tris) Footprint(int i)
        {
            if (_footprints.TryGetValue(i, out var f)) return f;
            var t = input.Tile.Buildings[i].Triangles;
            var corners = new HashSet<(int, int)>();
            var cs = new List<Vector2>();
            var tris = new List<Vector2>();
            var seen = new HashSet<(int, int, int, int, int, int)>();
            static (int, int) Key(Vector2 v) => ((int)MathF.Round(v.X * 10f), (int)MathF.Round(v.Y * 10f));
            for (int k = 0; k + 8 < t.Length; k += 9)
            {
                var a = new Vector2(t[k], t[k + 2]);
                var b = new Vector2(t[k + 3], t[k + 5]);
                var c = new Vector2(t[k + 6], t[k + 8]);
                foreach (var v in (ReadOnlySpan<Vector2>)[a, b, c])
                    if (corners.Add(Key(v))) cs.Add(v);
                // a wall is flat in plan: the roof's edges stand where it does
                if (MathF.Abs(Cross(b - a, c - a)) < 0.01f) continue;
                var (ka, kb, kc) = (Key(a), Key(b), Key(c));
                if (seen.Add((ka.Item1, ka.Item2, kb.Item1, kb.Item2, kc.Item1, kc.Item2))) tris.AddRange([a, b, c]);
            }
            return _footprints[i] = (cs.ToArray(), tris.ToArray());
        }

        /// <summary>
        /// Whether a building stands within <see cref="BuildingClear"/> of the point: by its box first, then by its own footprint
        /// (its triangles in plan), since an L-shaped block's box fills its open corner, the lawn in front of it.
        /// </summary>
        private bool Blocked(Vector2 p)
        {
            _near.Clear();
            boxes.NearAll(p, BuildingClear, _near);
            foreach (int i in _near)
            {
                var tris = Footprint(i).Tris;
                if (tris.Length < 3) return true;
                for (int k = 0; k + 2 < tris.Length; k += 3)
                    if (TriangleDistance(p, tris[k], tris[k + 1], tris[k + 2]) < BuildingClear) return true;
            }
            return false;
        }

        /// <summary>The plan distance from a point to a triangle (0 inside it; a wall's flat triangle is its edges).</summary>
        private static float TriangleDistance(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = Cross(b - a, p - a), d2 = Cross(c - b, p - b), d3 = Cross(a - c, p - c);
            if ((d1 >= 0 && d2 >= 0 && d3 >= 0) || (d1 <= 0 && d2 <= 0 && d3 <= 0))
                if (MathF.Abs(Cross(b - a, c - a)) > 1e-6f) return 0;
            return MathF.Min(SegmentDistance(p, a, b), MathF.Min(SegmentDistance(p, b, c), SegmentDistance(p, c, a)));
        }

        private static float Cross(Vector2 u, Vector2 v) => u.X * v.Y - u.Y * v.X;

        private static float SegmentDistance(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            float l = ab.LengthSquared();
            float t = l < 1e-9f ? 0 : Math.Clamp((p - a).Dot(ab) / l, 0, 1);
            return (a + ab * t).DistanceTo(p);
        }

        /// <summary>Samples between two owner lookups along a street's side (the owner is carried between them).</summary>
        private const int OwnerEvery = 4;

        /// <summary>
        /// Whether a point on a street's side may take a plot edge at all, by the cheap tests: inside the tile, no town, clear of
        /// buildings, other streets' edges (a junction, the inside of a bend, a parallel lane), gaps and what is already laid.
        /// </summary>
        private bool Open(Vector2 p, Func<Vector2, Settlement> placeOf, Func<Vector2, bool> inGap, Vector2? goesOn = null)
        {
            if (!input.Area.Contains(p, 0.3f)) return false;
            // cheapest and most telling first: another street's edge, a building, a gap, what is laid; the settlement last
            if (roads.Edge(p) < FenceToRoad - 0.3f) return false;
            if (Blocked(p)) return false;
            if (inGap(p)) return false;
            // the run this street side's previous piece ended here goes on (a bend is many short pieces): its own cover does not stop it
            if (!(goesOn is { } g && g.DistanceSquaredTo(p) < (CoverReach + 0.3f) * (CoverReach + 0.3f)) && Covered(p)) return false;
            return placeOf(p) != Settlement.Town;
        }

        /// <summary>
        /// The plot a point on a street's side fronts: a house or a block of flats within <see cref="EdgeOwnerReach"/> on that side,
        /// <paramref name="outward"/> from the street (the nearest main building's), set back from it, with a frontage; or -1.
        /// </summary>
        private int EdgeOwner(Vector2 p, Vector2 outward)
        {
            // the nearest main building on this side (a barn or a church there is its own plot, not a house's)
            int owner = boxes.OwnerOnSide(p, outward, 40f);
            if (!Edged(owner) || boxes.Distance(owner, p) > EdgeOwnerReach) return -1;
            if (FrontOf(owner) is null) return -1;
            // the plot lies on this side of the street, with no street between it and the edge (a house across the road is not it)
            var to = boxes.Centres[owner] - p;
            if (to.Dot(outward) <= 0) return -1;
            // a house at the street (its front within FrontMin of the fence line) has no garden in front, as S10 has it
            if (FrontAt(owner, p, outward) < FrontMin) return -1;
            for (int k = 1; k <= 3; k++)
                if (roads.Edge(p + to * (k * 0.25f)) < 0) return -1;
            return owner;
        }

        /// <summary>
        /// How far behind the point, <paramref name="outward"/>, building <paramref name="i"/>'s own walls stand opposite it (its
        /// footprint's corners within <see cref="FrontBand"/> to either side): an L-shaped house's wing does not count in front of
        /// its recessed part. Its box's front where no corner stands opposite.
        /// </summary>
        private float FrontAt(int i, Vector2 p, Vector2 outward)
        {
            var along = new Vector2(-outward.Y, outward.X);
            float best = float.MaxValue;
            foreach (var c in Footprint(i).Corners)
            {
                var d = c - p;
                if (MathF.Abs(d.Dot(along)) <= FrontBand) best = MathF.Min(best, d.Dot(outward));
            }
            return best < float.MaxValue ? best : (boxes.Centres[i] - p).Dot(outward) - boxes.Extent(i, outward);
        }

        /// <summary>The band to either side of a point a building's front is read in, metres.</summary>
        private const float FrontBand = 6f;

        private int FrontVariant(int owner, DressKind k)
        {
            int variant = (int)(H(owner, SaltVariant) & 0xFF);
            if (k == DressKind.StoneWall) variant = (variant & ~1) | (input.Region is DressRegion.Valais or DressRegion.Mountain ? 1 : 0);
            return variant;
        }

        private void EdgeRun(int owner, Vector2 origin, Vector2 dir, float from, float to, Vector2 outward, List<Vector2> ends,
            List<(Vector2 P, int Owner, Vector2 Away)> endsOf)
        {
            if (FrontOf(owner) is not { } k) return;
            // the pieces face the street (their +Z away from the plot)
            Run(k, origin, dir, from, to, -outward, FrontVariant(owner, k));
            ends.Add(origin + dir * from);
            ends.Add(origin + dir * to);
            endsOf.Add((origin + dir * from, owner, -dir));
            endsOf.Add((origin + dir * to, owner, dir));
            CoverLine(origin + dir * ((from + to) * 0.5f), dir, to - from);
        }

        /// <summary>A drive or a path from a door straight out to the street's edge, in pieces of at most 2 m each on its own ground.</summary>
        private void Strip(EdgeDoor d, Vector2 o, float reach, float width, bool asphalt, float start = 0.6f)
        {
            // from just outside the stoop (or the forecourt's edge) to the street's edge, the drive's +X running out
            float len = reach - start;
            if (len < 0.8f) return;
            int n = Math.Max(1, (int)MathF.Ceiling(len / 2f));
            float piece = len / n;
            var along = new Vector2(-o.Y, o.X);
            for (int k = 0; k < n; k++)
            {
                var p0 = d.At + o * (start + piece * k);
                var p1 = p0 + o * piece;
                float y0 = G(p0), y1 = G(p1);
                if (float.IsNaN(y0) || float.IsNaN(y1)) continue;
                // YawOf(along) turns the piece so its +X runs out along the drive
                var c = (p0 + p1) * 0.5f;
                if (boxes.Near(c, 0.2f) >= 0) continue;
                items.Add(new DressItem(DressKind.Drive, c, (y0 + y1) * 0.5f, YawOf(along), piece, DriveVariant(width, y1 - y0, asphalt), d.Building));
                _waySamples.Add(p0);
                _waySamples.Add(c);
            }
        }
    }
}
