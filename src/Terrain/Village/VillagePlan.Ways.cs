using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Village;

/// <summary>
/// Every door reaches its street (#2570, Street life S31). S23's drives and garden paths go straight out from a garage's or a
/// house's main door, so a side door, a door facing a yard, a door by a footpath and every door of a block of flats opened onto
/// grass, and a house's front was lawn to the wall. This pass gives each village door that has no way yet a path to the nearest
/// street or footpath (gravel, steps where it climbs), a forecourt before a house's main door, and turns a plot edge that stops in
/// the grass back to its own house. Rules and numbers: <c>docs/notes/terrain/village-dressing.md</c>.
/// </summary>
public static partial class VillagePlan
{
    /// <summary>A door's path starts this far out (past its stoop) and reaches at most this far to a street or a footpath, metres.</summary>
    public const float WayStart = 0.9f, WayMax = 10f;

    /// <summary>A path keeps this clear of every building it passes (metres).</summary>
    public const float WayClear = 0.4f;

    /// <summary>A house's forecourt before its main door: along the facade, out from it (metres), and its most cross-fall.</summary>
    public const float ForecourtWidth = 4f, ForecourtDepth = 2.2f, ForecourtFall = 0.3f;

    /// <summary>A plot edge stopping in the grass turns in to its house when the house's front stands within this of its line (metres).</summary>
    public const float ReturnMax = 14f;

    /// <summary>...and then runs along the house's front line to its wall when that wall stands within this of the end (metres).</summary>
    public const float ReturnAlong = 20f;

    /// <summary>A <see cref="StepsVariant"/> bit: steps up a door's path, collided as their ramp (a footpath's steps are not).</summary>
    public const int StepsRamp = 1 << 24;

    /// <summary>A <see cref="DriveVariant"/> bit: a forecourt, drawn a little over the paths that start under its outer edge.</summary>
    public const int DriveOver = 1 << 25;

    /// <summary>A <see cref="DriveVariant"/> bit: a landing leaving a forecourt, drawn between the two (under it, over its turn).</summary>
    public const int DriveMid = 1 << 26;

    /// <summary>A path starts this far inside its forecourt, under it, so the two read as one surface with no seam or corner.</summary>
    public const float ForecourtOverlap = 0.4f;

    /// <summary>
    /// A way whose street lies more than this off straight out from its door (degrees) first leaves the door square, as a landing
    /// <see cref="Landing"/> long (metres), then turns: it never sets off sideways along the facade from beside the stoop.
    /// </summary>
    public const float LandingTurnDeg = 35f, Landing = 1.5f;

    /// <summary>From a forecourt even a slight turn (more than this, degrees) is made at a landing's end, never at its edge.</summary>
    public const float CourtTurnDeg = 10f;

    private sealed partial class Ctx
    {
        /// <summary>The doors that got a way (index into <see cref="VillageInput.Doors"/>), and points along every way laid.</summary>
        private readonly HashSet<int> _served = new();
        private readonly List<Vector2> _waySamples = new();

        /// <summary>
        /// The footprint distance test with a chosen clearance: whether a building other than <paramref name="except"/> stands within
        /// <paramref name="clear"/> of the point.
        /// </summary>
        private bool Near(Vector2 p, float clear, int except = -1)
        {
            _near.Clear();
            boxes.NearAll(p, clear, _near);
            foreach (int i in _near)
            {
                if (i == except) continue;
                var tris = Footprint(i).Tris;
                if (tris.Length < 3) return true;
                for (int k = 0; k + 2 < tris.Length; k += 3)
                    if (TriangleDistance(p, tris[k], tris[k + 1], tris[k + 2]) < clear) return true;
            }
            return false;
        }

        /// <summary>Whether a point lies on any building's footprint.</summary>
        private bool OnFootprint(Vector2 p, int except = -1) => Near(p, 0.01f, except);

        /// <summary>
        /// A gravel or paved forecourt before a house's main door, as wide as <see cref="ForecourtWidth"/> along the facade and
        /// <see cref="ForecourtDepth"/> out, where the ground under it falls at most <see cref="ForecourtFall"/> across it and it stays
        /// off other buildings and the street. True when laid: the door's path then starts at its outer edge.
        /// </summary>
        private bool Forecourt(EdgeDoor d, Vector2 o, bool asphalt, RoadReach ways)
        {
            if (ForecourtItem(d, o, asphalt, ways) is not { } f) return false;
            items.Add(f);
            return true;
        }

        /// <summary><see cref="Forecourt"/>'s piece, or null where none fits.</summary>
        private DressItem? ForecourtItem(EdgeDoor d, Vector2 o, bool asphalt, RoadReach ways)
        {
            var along = new Vector2(-o.Y, o.X);
            float hw = ForecourtWidth * 0.5f;
            Span<Vector2> corners = [d.At + along * hw + o * 0.05f, d.At - along * hw + o * 0.05f,
                d.At + along * hw + o * ForecourtDepth, d.At - along * hw + o * ForecourtDepth];
            foreach (var c in corners)
            {
                if (!input.Area.Contains(c, 0.5f)) return null;
                if (float.IsNaN(G(c))) return null;
            }
            // its outer half off every building (its own wall included: an L's wing in front of the door) and off the street
            for (int k = 0; k < 5; k++)
            {
                var p = d.At + o * (ForecourtDepth * 0.5f + 0.1f) + along * (hw * (k - 2) / 2f);
                var q = d.At + o * ForecourtDepth + along * (hw * (k - 2) / 2f);
                if (OnFootprint(p) || OnFootprint(q) || ways.Edge(q, carriageway: true) < 0.1f
                    || ways.Edge(p, carriageway: true) < 0.1f) return null;   // a door in a narrow lane: its outer edge can be past it (#3357)
            }
            // the cross-fall, wall to street, at either end: a forecourt is level across, like a drive (no wedge on a bank)
            float fallA = MathF.Abs(G(corners[0]) - G(corners[2])), fallB = MathF.Abs(G(corners[1]) - G(corners[3]));
            if (MathF.Max(fallA, fallB) > ForecourtFall) return null;
            float y0 = (G(corners[1]) + G(corners[3])) * 0.5f, y1 = (G(corners[0]) + G(corners[2])) * 0.5f;
            // its +X runs along the facade (from -along to +along), its width out from the wall
            var c0 = d.At + o * (ForecourtDepth * 0.5f + 0.05f);
            return new DressItem(DressKind.Drive, c0, (y0 + y1) * 0.5f, YawOf(new Vector2(-along.Y, along.X)), ForecourtWidth,
                DriveVariant(ForecourtDepth, y1 - y0, asphalt) | DriveOver, d.Building);
        }

        /// <summary>
        /// A path for each village door that has no way yet: from just past its stoop straight to the nearest street's or footpath's
        /// edge within <see cref="WayMax"/>, clear of every building, crossing no frontage already laid; gravel pieces, steps where a
        /// piece climbs <see cref="StepsGrade"/> or more. Where it crosses the plot edges' line a gate gap is added, so the edges leave
        /// it open. A main door of a house gets its forecourt first.
        /// </summary>
        private void Ways(List<(Vector2 At, float Half, EdgeDoor Door, bool Taken)> gaps, Func<Vector2, Settlement> placeOf, RoadReach ways)
        {
            for (int di = 0; di < input.Doors.Count; di++)
            {
                var d = input.Doors[di];
                if (_served.Contains(di) || d.Vehicle || d.Width <= 0 || d.Out.LengthSquared() < 1e-4f) continue;
                if (d.Building < 0 || d.Building >= input.Tile.Buildings.Count) continue;
                var kind = input.Tile.Buildings[d.Building].Kind;
                if (!Edged(d.Building) && kind != BuildingKind.Agricultural) continue;
                var o = d.Out.Normalized();
                // a town is paved to its walls but on its banks (#2532: steeper than BankSlope is grass): a town door gets a way only there
                bool town = placeOf(d.At) == Settlement.Town;
                if (town && Grade(d.At + o * 2f) <= VillageGround.BankSlope) continue;
                bool asphalt = U(d.Building, SaltDrive) < 0.3f;
                float start = WayStart;
                // a main door's forecourt, even where no way reaches a street from it (a yard's door: an apron, not lawn to the sill)
                bool court = !town && d.Main && Edged(d.Building) && Forecourt(d, o, asphalt, ways);
                if (court) start = ForecourtDepth - ForecourtOverlap;
                void Served() => _served.Add(di);
                var from = d.At + o * start;
                // at the street already (a door on the pavement): nothing to lay
                if (ways.Edge(from, carriageway: true) < 0.3f) { Served(); continue; }
                // straight out from the door where that reaches a street or a footpath (square to the facade and its forecourt);
                // else to the nearest edge, leaving the door square first (a landing) when that edge lies off to the side
                if (Straight(from, o, ways) is { } reach && WayClear_(from, o, reach, gaps))
                {
                    Leg(d, from, o, reach, asphalt, 0, gaps);
                    Served();
                    continue;
                }
                if (ways.Nearest(from) is not { } to) continue;
                float len = from.DistanceTo(to);
                if (len < 0.5f) { Served(); continue; }
                if (len > WayMax) continue;
                var dir = (to - from) / len;
                // a path does not turn back into its own house
                if (dir.Dot(o) < -0.2f) continue;
                // where it leaves: straight out from the door, or from a forecourt's end when the edge lies that way (square to the
                // forecourt's side, under it, so the two meet without a corner)
                Vector2 exit = from, axis = o;
                if (court)
                {
                    var along = new Vector2(-o.Y, o.X);
                    foreach (var side in (ReadOnlySpan<Vector2>)[along, -along])
                        if (dir.Dot(side) > dir.Dot(axis))
                            (axis, exit) = (side, d.At + o * (ForecourtDepth * 0.5f + 0.05f) + side * (ForecourtWidth * 0.5f - ForecourtOverlap));
                    if (exit != from)
                    {
                        if (ways.Nearest(exit) is not { } te) continue;
                        len = exit.DistanceTo(te);
                        if (len < 0.5f) { Served(); continue; }
                        if (len > WayMax) continue;
                        dir = (te - exit) / len;
                    }
                }
                if (dir.Dot(axis) < MathF.Cos(Mathf.DegToRad(court ? CourtTurnDeg : LandingTurnDeg)) && Landed(d, exit, axis, asphalt, court ? DriveMid : DriveOver, ways, gaps))
                {
                    Served();
                    continue;
                }
                // no room for a landing (a wall or a fence beside the door): the way goes straight to the edge
                if (!WayClear_(exit, dir, len, gaps)) continue;
                Leg(d, exit, dir, len, asphalt, 0, gaps);
                Served();
            }
        }

        /// <summary>
        /// A way leaving its door square as a landing (drawn over the turn's first piece, so the corner is one surface), then on to
        /// the nearest edge from the landing's end. False, with nothing laid, where either leg is blocked.
        /// </summary>
        private bool Landed(EdgeDoor d, Vector2 from, Vector2 o, bool asphalt, int layer, RoadReach ways,
            List<(Vector2 At, float Half, EdgeDoor Door, bool Taken)> gaps)
        {
            var land = from + o * Landing;
            if (!WayClear_(from, o, Landing + PathWidth * 0.5f, gaps) || ways.Nearest(land) is not { } to) return false;
            float len = land.DistanceTo(to);
            if (len > WayMax) return false;
            var dir = len > 1e-3f ? (to - land) / len : o;
            if (dir.Dot(o) < -0.2f || !WayClear_(land, dir, len, gaps)) return false;
            Leg(d, from, o, Landing + PathWidth * 0.5f, asphalt, layer, gaps);
            if (len >= 0.5f) Leg(d, land, dir, len, asphalt, 0, gaps);
            return true;
        }

        /// <summary>One straight leg of a way, and a gate gap where it crosses the plot edges' line.</summary>
        private void Leg(EdgeDoor d, Vector2 from, Vector2 dir, float len, bool asphalt, int layer,
            List<(Vector2 At, float Half, EdgeDoor Door, bool Taken)> gaps, float width = PathWidth, int look = 0)
        {
            Lay(d, from, dir, len, asphalt, layer | look, width);
            if (Cross(from, dir, len) is { } t)
                gaps.Add((from + dir * t, MathF.Max(Gate, width + 0.2f) * 0.5f, d, Covered(from + dir * t)));
        }

        /// <summary>How far straight along <paramref name="dir"/> a street's or a footpath's edge is, within <see cref="WayMax"/>, or null.</summary>
        private static float? Straight(Vector2 from, Vector2 dir, RoadReach ways)
        {
            for (float t = 0.25f; t <= WayMax; t += 0.25f)
                if (ways.Edge(from + dir * t) <= 0f) return t;
            return null;
        }

        /// <summary>The highest ground across a way's width at a point (its middle and both sides).</summary>
        private float Across(Vector2 p, Vector2 dir, float width)
        {
            var side = new Vector2(-dir.Y, dir.X) * (width * 0.5f);
            float a = G(p), b = G(p + side), c = G(p - side);
            return MathF.Max(a, MathF.Max(float.IsNaN(b) ? a : b, float.IsNaN(c) ? a : c));
        }

        /// <summary>The ground's steepest grade at a point, from the ground a metre to either side each way.</summary>
        private float Grade(Vector2 p)
        {
            float gx = (G(p + new Vector2(1, 0)) - G(p - new Vector2(1, 0))) * 0.5f;
            float gz = (G(p + new Vector2(0, 1)) - G(p - new Vector2(0, 1))) * 0.5f;
            float g = MathF.Sqrt(gx * gx + gz * gz);
            return float.IsNaN(g) ? 0 : g;
        }

        /// <summary>Whether a straight way from <paramref name="from"/> is clear: of buildings, of frontage laid outside a gap.</summary>
        private bool WayClear_(Vector2 from, Vector2 dir, float len, List<(Vector2 At, float Half, EdgeDoor Door, bool Taken)> gaps)
        {
            int n = Math.Max(1, (int)MathF.Ceiling(len / 0.5f));
            for (int k = 0; k <= n; k++)
            {
                var p = from + dir * (len * k / n);
                if (Near(p, WayClear) || float.IsNaN(G(p))) return false;
                if (Covered(p))
                {
                    bool inGap = false;
                    foreach (var g in gaps)
                        if (g.At.DistanceSquaredTo(p) < (g.Half + 0.3f) * (g.Half + 0.3f)) { inGap = true; break; }
                    if (!inGap) return false;
                }
            }
            return true;
        }

        /// <summary>Where a way crosses the plot edges' line (<see cref="FenceToRoad"/> from a street's edge), or null.</summary>
        private float? Cross(Vector2 from, Vector2 dir, float len)
        {
            if (roads.Edge(from) - FenceToRoad <= 0.05f) return null;
            for (float t = 0; t <= len; t += 0.25f)
                if (roads.Edge(from + dir * t) - FenceToRoad <= 0.05f) return t;
            return null;
        }

        /// <summary>The way itself: pieces of at most 2 m, each on its own ground; gravel or asphalt, stone steps where steep.</summary>
        private void Lay(EdgeDoor d, Vector2 from, Vector2 dir, float len, bool asphalt, int layer = 0, float width = PathWidth)
        {
            int n = Math.Max(1, (int)MathF.Ceiling(len / 2f));
            float piece = len / n;
            for (int k = 0; k < n; k++)
            {
                var p0 = from + dir * (piece * k);
                var p1 = p0 + dir * piece;
                float y0 = G(p0), y1 = G(p1);
                if (float.IsNaN(y0) || float.IsNaN(y1)) continue;
                var c = (p0 + p1) * 0.5f;
                _waySamples.Add(p0);
                _waySamples.Add(c);
                if (MathF.Abs(y1 - y0) >= StepsGrade * piece)
                {
                    // uphill along +X, as a footpath's steps (Alleys); from the highest ground across the flight at either end, so
                    // its treads and its ramp stay over a bank falling across it
                    var up = y1 >= y0 ? dir : -dir;
                    float a0 = Across(p0, dir, width), a1 = Across(p1, dir, width);
                    items.Add(new DressItem(DressKind.Steps, c, MathF.Min(a0, a1), YawOf(new Vector2(-up.Y, up.X)), piece,
                        StepsVariant(MathF.Abs(a1 - a0), width) | StepsRamp, d.Building));
                }
                else
                    items.Add(new DressItem(DressKind.Drive, c, (y0 + y1) * 0.5f, YawOf(new Vector2(-dir.Y, dir.X)), piece,
                        DriveVariant(width, y1 - y0, asphalt) | layer, d.Building));
            }
            _waySamples.Add(from + dir * len);
        }

        /// <summary>
        /// A plot edge that stops in the grass (no building, gate, way or other run at its end) closes its front yard back to its own
        /// house, the same frontage: square to the street as far in as the house's front (at most <see cref="ReturnMax"/>), then along
        /// to the house's nearest wall (at most <see cref="ReturnAlong"/>), each leg only where its way is clear (of other
        /// buildings, streets, the doors' ways and gates).
        /// </summary>
        private void Returns(List<(Vector2 P, int Owner, Vector2 Away)> ends, List<(Vector2 At, float Half, EdgeDoor Door, bool Taken)> gaps)
        {
            for (int e = 0; e < ends.Count; e++)
            {
                var (p, owner, away) = ends[e];
                if (owner < 0 || !InGrass(p, away, gaps)) continue;
                if (FrontKind(input.Region, U(owner, SaltFront)) is not { } kind) continue;
                if (NearestWall(owner, p) is not { } wall) continue;
                // in: square to the street, toward the house
                var inward = new Vector2(-away.Y, away.X);
                if (inward.Dot(wall - p) < 0) inward = -inward;
                float depth = (wall - p).Dot(inward) - 0.3f;
                float back = -(wall - p).Dot(away);
                if (depth > ReturnMax || back > ReturnAlong) continue;
                var variant = FrontVariant(owner, kind);
                if (back < 0.6f)
                {
                    // the house stands square behind the end: one leg straight to its wall
                    if (depth >= EdgeMinRun && Clear(p, inward, depth, owner, gaps)) Run(kind, p, inward, 0, depth, away, variant);
                    continue;
                }
                // a corner at the house's front line, then along it to the wall's end
                if (depth < 0.3f) depth = 0;
                var corner = p + inward * depth;
                float along = back - 0.3f;
                if (!Clear(p, inward, depth, owner, gaps) || !Clear(corner, -away, along, owner, gaps)) continue;
                if (depth >= EdgeMinRun) Run(kind, p, inward, 0, depth, away, variant);
                if (along >= EdgeMinRun) Run(kind, corner, -away, 0, along, inward, variant);
            }
        }

        /// <summary>
        /// Whether a plot edge's end stops in the grass: just past it (0.5 to 2 m on, <paramref name="away"/>) there is no building,
        /// no street (a junction, a bend's inside), no frontage going on (the next piece of a bending street, S10's, a neighbour's),
        /// no gate, and the tile goes on (a run cut at the tile's border goes on in the next).
        /// </summary>
        private bool InGrass(Vector2 p, Vector2 away, List<(Vector2 At, float Half, EdgeDoor Door, bool Taken)> gaps)
        {
            if (!input.Area.Contains(p, 3f)) return false;
            for (float t = 0.5f; t <= 2.01f; t += 0.5f)
            {
                var q = p + away * t;
                if (Near(q, BuildingClear) || roads.Edge(q) < FenceToRoad - 0.3f) return false;
                foreach (var g in gaps)
                    if (g.At.DistanceSquaredTo(q) < (g.Half + 0.6f) * (g.Half + 0.6f)) return false;
            }
            // frontage ahead: a cover point in front of the end (its own run's points all lie behind it)
            int cx = (int)MathF.Floor(p.X / CoverCell), cz = (int)MathF.Floor(p.Y / CoverCell);
            for (int z = cz - 1; z <= cz + 1; z++)
                for (int x = cx - 1; x <= cx + 1; x++)
                    if (_cover!.TryGetValue(CoverKey(x, z), out var list))
                        foreach (var q in list)
                        {
                            var d = q - p;
                            if (d.Dot(away) > 0.3f && d.LengthSquared() < 2.5f * 2.5f) return false;
                        }
            return true;
        }

        /// <summary>The nearest point of a building's walls in plan to <paramref name="p"/>, or null without a footprint.</summary>
        private Vector2? NearestWall(int owner, Vector2 p)
        {
            var tris = Footprint(owner).Tris;
            if (tris.Length < 3) return null;
            Vector2 best = p;
            float bd = float.MaxValue;
            for (int k = 0; k + 2 < tris.Length; k += 3)
                foreach (var (a, b) in (ReadOnlySpan<(Vector2, Vector2)>)[(tris[k], tris[k + 1]), (tris[k + 1], tris[k + 2]), (tris[k + 2], tris[k])])
                {
                    var ab = b - a;
                    float l2 = ab.LengthSquared();
                    float t = l2 < 1e-9f ? 0 : Math.Clamp((p - a).Dot(ab) / l2, 0, 1);
                    var q = a + ab * t;
                    float dq = q.DistanceSquaredTo(p);
                    if (dq < bd) { bd = dq; best = q; }
                }
            return best;
        }

        /// <summary>Whether a return leg's line is clear: of buildings but its own, streets, the doors' ways, gates and tile edges.</summary>
        private bool Clear(Vector2 from, Vector2 dir, float len, int owner, List<(Vector2 At, float Half, EdgeDoor Door, bool Taken)> gaps)
        {
            int n = Math.Max(1, (int)MathF.Ceiling(len / 0.5f));
            for (int k = 1; k <= n; k++)
            {
                var q = from + dir * (len * k / n);
                if (!input.Area.Contains(q, 0.3f)) return false;
                if (Near(q, 0.6f, owner) || roads.Edge(q) < 0.3f || float.IsNaN(G(q))) return false;
                foreach (var w in _waySamples)
                    if (w.DistanceSquaredTo(q) < 1.0f) return false;
                foreach (var g in gaps)
                    if (g.At.DistanceSquaredTo(q) < (g.Half + 0.3f) * (g.Half + 0.3f)) return false;
            }
            return true;
        }
    }
}
