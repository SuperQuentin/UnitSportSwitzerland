using System.Numerics;

namespace UnitSport.Terrain.Format;

/// <summary>
/// Buildings over a street (#3056). A region's solids are closed down to their base, also where the real building stands over a
/// public street: the street ended at a wall. Where the network runs a street on the ground in on one side of a building and out on
/// another, its whole width inside, the solid gets an open passage: the carriageway and a margin, <see cref="Clear"/> high, with side
/// walls and a ceiling. It is cut out of the building's triangles, so the picture and the collision are one description.
/// </summary>
public static class StreetPassages
{
    /// <summary>The room over the street, what the building needs above that, and the room beside the carriageway, metres.</summary>
    public const float Clear = 4.5f, Lintel = 0.4f, Margin = 0.5f;
    /// <summary>One side of a divided street is mapped 2.2 m wide: a lorry needs this much, metres.</summary>
    public const float Narrowest = 3.5f;
    /// <summary>The longest way through that is a passage, metres; more is a street mapped over a hall or a car park's floor.</summary>
    public const float Longest = 60f;
    /// <summary>A building's base is at its ground: a street further over or under it than this passes over a deck or in a cutting, metres.</summary>
    public const float Over = 3f, Under = 4f;

    private const float Step = 0.5f, Join = 0.6f, Past = 1.5f, Below = 0.5f, Off = 0.03f;
    /// <summary>A gap in what stands beside a passage that its walls close too: one would look into the empty shell through it, metres.</summary>
    private const float Gap = 6f;
    /// <summary>The part of the way through that has the whole carriageway inside; the cosine of the most a street turns at a junction.</summary>
    private const float Whole = 0.9f, Ahead = 0.5f;

    /// <summary>A street's piece: its middle (X, Y height, Z) and half its carriageway.</summary>
    public readonly record struct Street(IReadOnlyList<Vector3> Line, float Half);

    /// <summary>A junction where pieces end at its rim.</summary>
    public readonly record struct Meeting(Vector2 At, float Reach);

    /// <summary>A way through: its middle past both walls, half its width with the margin, and the height of its ceiling.</summary>
    public sealed record Passage(IReadOnlyList<Vector3> Line, float Half, float Top);

    /// <summary>
    /// Whether a building of this kind may be opened. The game gives nearly every solid rooms on its whole plan, which know of no passage:
    /// homes, shops, works, farms and public buildings stay closed. An annex or a use nobody recorded is opened, and has no
    /// rooms then. (A recorded building of the unnamed kind can be a block of homes: <see cref="TownBlockRule.ApplyOnLeaf"/>.)
    /// </summary>
    public static bool MayOpen(Building b) => (b.Kind == BuildingKind.Annex || b.Kind == BuildingKind.Other && b.Egid == 0) && !b.Shaft && b.MaxY - b.MinY > 4f;

    /// <summary>The public streets a car drives on the ground.</summary>
    public static bool Counts(RoadSegment s) => s.Class is >= RoadClass.Ramp and <= RoadClass.Lane && s.PointCount > 1
        && (s.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel | RoadFlags.Stairs | RoadFlags.Restricted)) == 0;

    /// <summary>The passages of a building, whatever its kind.</summary>
    public static List<Passage> Through(Building b, IEnumerable<Street> streets, IReadOnlyList<Meeting> meetings)
    {
        var found = new List<Passage>();
        var (min, max) = Box(b);
        bool In(Vector3 p) => p.X >= min.X && p.Z >= min.Y && p.X <= max.X && p.Z <= max.Y && b.Covers(p.X, p.Z);
        var near = streets.Where(s => s.Line.Count > 1 && s.Line.Max(p => p.X) > min.X && s.Line.Min(p => p.X) < max.X && s.Line.Max(p => p.Z) > min.Y && s.Line.Min(p => p.Z) < max.Y)
            .Where(s => Every(s.Line).Any(In)).ToList();
        if (near.Count == 0) return found;
        // (what a piece inside goes on to may lie outside it, past a junction)
        var ways = Joined(near, streets, meetings, In);
        foreach (var way in ways)
        {
            var at = Every(way.Line);
            for (int i = 1; i < at.Count; i++)
            {
                if (!In(at[i]) || In(at[i - 1])) continue;
                int end = i;
                while (end < at.Count && In(at[end])) end++;
                if (end == at.Count) break;
                if (Fits(b, at, i, end, way.Half, In) is { } p) found.Add(p);
                i = end;
            }
        }
        return found;
    }

    private static Passage? Fits(Building b, List<Vector3> at, int from, int end, float half, Func<Vector3, bool> In)
    {
        float length = 0;
        for (int i = from; i <= end; i++) length += Flat(at[i] - at[i - 1]).Length();
        if (length > Longest || Vector2.Distance(Flat(at[from]), Flat(at[end - 1])) < Math.Max(2f, half)) return null;
        // the whole width inside; at the walls a street comes in at a slant
        int inside = 0, all = 0;
        float low = float.MaxValue, high = float.MinValue, roof = float.MaxValue;
        for (int i = from; i < end; i++)
        {
            var side = Side(at, i) * half;
            all++;
            if (In(at[i] + side) && In(at[i] - side)) inside++;
            (low, high) = (Math.Min(low, at[i].Y), Math.Max(high, at[i].Y));
            var over = Heights(b, at[i].X, at[i].Z);
            if (over.Count > 0) roof = Math.Min(roof, over[^1]);
        }
        int slant = (int)MathF.Ceiling(2 * half / Step);
        if (inside < Whole * Math.Max(1, all - slant) || inside == 0) return null;
        if (high > b.MinY + Over || low < b.MinY - Under) return null;
        float top = high + Clear;
        if (roof < top + Lintel) return null;
        // it stands clear of the street already, on posts or as a deck: as it is, with its rooms
        bool blocked = false;
        // up to the building's own underside where nothing solid is at that height
        float own = float.MaxValue;
        for (int i = from; i < end; i++)
            foreach (int s in new[] { -1, 0, 1 })
            {
                var p = at[i] + Side(at, i) * (half * s);
                var h = Heights(b, p.X, p.Z);
                own = Math.Min(own, Ceiling(h, top));
                for (int k = 0; k + 1 < h.Count; k += 2) blocked |= h[k] < p.Y + Clear - 0.5f && h[k + 1] > p.Y + 0.2f;
            }
        if (!blocked) return null;
        if (own < float.MaxValue) top = Math.Max(top, own - Off);
        var line = Simple(at.GetRange(from - 1, end - from + 2));
        line[0] += Vector3.Normalize(new Vector3(line[0].X - line[1].X, 0, line[0].Z - line[1].Z)) * Past;
        line[^1] += Vector3.Normalize(new Vector3(line[^1].X - line[^2].X, 0, line[^1].Z - line[^2].Z)) * Past;
        return new Passage(line, Math.Max(half, Narrowest / 2) + Margin, top);
    }

    /// <summary>The height a passage may go up to at a point: the next solid's underside over <paramref name="top"/>, or that where one solid goes on up.</summary>
    private static float Ceiling(List<float> heights, float top)
    {
        for (int k = 0; k + 1 < heights.Count; k += 2)
        {
            if (top < heights[k]) return heights[k];
            if (top <= heights[k + 1] && k + 2 >= heights.Count) return top;
        }
        return float.MaxValue;
    }

    /// <summary>A building with its passages cut out, their walls and ceilings added.</summary>
    public static Building Open(Building b, IReadOnlyList<Passage> passages)
    {
        var left = new List<Vector3>();
        for (int i = 0; i + 8 < b.Triangles.Length; i += 9)
            left.AddRange([V(b.Triangles, i), V(b.Triangles, i + 3), V(b.Triangles, i + 6)]);
        var made = new List<Vector3>();
        foreach (var p in passages) made.AddRange(Lining(b, p, passages));
        foreach (var p in passages)
            for (int i = 1; i < p.Line.Count; i++) left = Outside(left, Planes(p, i));
        left.AddRange(made);
        var t = new float[left.Count * 3];
        for (int i = 0; i < left.Count; i++) (t[i * 3], t[i * 3 + 1], t[i * 3 + 2]) = (left[i].X, left[i].Y, left[i].Z);
        return new Building
        {
            Kind = b.Kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors, MinY = b.MinY, MaxY = b.MaxY, FloorLift = b.FloorLift,
            Estate = b.Estate, EntrancePoints = b.EntrancePoints, Shaft = b.Shaft, Dwellings = b.Dwellings, Lining = made.Count / 3, Triangles = t,
        };
    }

    /// <summary>
    /// The passage's own faces. A solid may be hollow (a floor, a ramp, a roof on walls): where it stands on the ground beside the street
    /// and has something over the ceiling, the walls go up to the ceiling whatever is between, so nobody looks into it. Where it stands
    /// clear of the ground, a deck over an open square, nothing is walled.
    /// </summary>
    private static List<Vector3> Lining(Building b, Passage p, IReadOnlyList<Passage> all)
    {
        var faces = new List<Vector3>();
        // a building's face is seen from the side it goes round clockwise from, and so are these: into the passage
        void Face(Vector3 a, Vector3 c, Vector3 d, Vector3 into) => faces.AddRange(Vector3.Dot(Vector3.Cross(c - a, d - a), into) < 0 ? [a, c, d] : [a, d, c]);
        void Quad(Vector3 a, Vector3 c, Vector3 d, Vector3 e, Vector3 into) { Face(a, c, d, into); Face(a, d, e, into); }
        bool Open(Vector2 q) => all.Any(o => o != p && Within(o, q));
        // the passage in lengths of a step: its two sides, the street's height
        var steps = new List<(int Length, Vector2 L0, Vector2 L1, Vector2 R0, Vector2 R1, float Street)>();
        for (int i = 1; i < p.Line.Count; i++)
        {
            var (a0, a1, c0, c1) = (Edge(p, i - 1, 1), Edge(p, i, 1), Edge(p, i - 1, -1), Edge(p, i, -1));
            int n = Math.Max(1, (int)MathF.Ceiling(Flat(p.Line[i] - p.Line[i - 1]).Length() / Step));
            for (int k = 0; k < n; k++)
            {
                float u = (float)k / n, v = (float)(k + 1) / n;
                steps.Add((i, Vector2.Lerp(a0, a1, u), Vector2.Lerp(a0, a1, v), Vector2.Lerp(c0, c1, u), Vector2.Lerp(c0, c1, v), float.Lerp(p.Line[i - 1].Y, p.Line[i].Y, (u + v) / 2)));
            }
        }
        bool Stands(Vector2 q, float street) => Heights(b, q.X, q.Y) is { Count: > 0 } h && h[0] < street + 2.5f;
        // (its ends as well: a length half out of the building still has a wall in the other half)
        bool Any(Vector2 u, Vector2 v, float street) => Stands((u + v) / 2, street) || Stands(u, street) || Stands(v, street);
        void Close(bool[] on)
        {
            for (int i = 0, last = -1; i < on.Length; i++)
            {
                if (!on[i]) continue;
                if (last >= 0 && (i - last) * Step <= Gap) for (int k = last + 1; k < i; k++) on[k] = true;
                last = i;
            }
        }
        var (left, right) = (new bool[steps.Count], new bool[steps.Count]);
        for (int i = 0; i < steps.Count; i++)
        {
            var s = steps[i];
            left[i] = Any(s.L0, s.L1, s.Street);
            right[i] = Any(s.R0, s.R1, s.Street);
        }
        Close(left);
        Close(right);
        for (int i = 0; i < steps.Count; i++)
        {
            var s = steps[i];
            foreach (var (from, to, over, stands) in new[] { (s.L0, s.L1, s.R0, left[i]), (s.R0, s.R1, s.L0, right[i]) })
            {
                if (!stands) continue;
                var into = new Vector3(over.X - from.X, 0, over.Y - from.Y);
                // in two halves, each up to where the building ends in it: a wall reaches the outer wall it comes to
                foreach (var (u, v) in new[] { (from, (from + to) / 2), ((from + to) / 2, to) })
                {
                    if (Solid(u, v) is not { } part) continue;
                    var (q0, q1) = part;
                    var mid = (q0 + q1) / 2;
                    if (Open(mid)) continue;
                    var h = Heights(b, mid.X, mid.Y);
                    if (h.Count == 0) continue;
                    float lo = Math.Min(h[0], s.Street - Below), hi = Math.Min(h[^1], p.Top);
                    if (hi - lo > 0.05f) Quad(new(q0.X, lo, q0.Y), new(q1.X, lo, q1.Y), new(q1.X, hi, q1.Y), new(q0.X, hi, q0.Y), into);
                }
            }
        }
        // the ceiling is what of the building lies over it, seen from below: it ends where the building does
        var above = Above(b, p.Top);
        for (int i = 0; i < steps.Count;)
        {
            if (!left[i] && !right[i]) { i++; continue; }
            int end = i;
            while (end + 1 < steps.Count && steps[end + 1].Length == steps[i].Length && (left[end + 1] || right[end + 1])) end++;
            var sides = Sides([steps[i].L0, steps[end].L1, steps[end].R1, steps[i].R0]);
            for (int k = 0; k < above.Count; k += 3)
            {
                List<Vector3> part = [above[k], above[k + 1], above[k + 2]];
                foreach (var (n, d) in sides) part = Half(part, n, d, false);
                if (part.Count < 3 || Area(part) < 1e-4f) continue;
                for (int m = 2; m < part.Count; m++) Face(part[0], part[m - 1], part[m], -Vector3.UnitY);
            }
            i = end + 1;
        }
        return faces;

        // the part of a short length that has the building over it, or none
        (Vector2, Vector2)? Solid(Vector2 u, Vector2 v)
        {
            bool Has(Vector2 q) => Heights(b, q.X, q.Y).Count > 0;
            var (a, c) = (Has(u), Has(v));
            if (a == c) return a ? (u, v) : null;
            var (inside, outside) = a ? (u, v) : (v, u);
            for (int k = 0; k < 8; k++) { var m = (inside + outside) / 2; if (Has(m)) inside = m; else outside = m; }
            return a ? (u, outside) : (outside, v);
        }
    }

    /// <summary>What of a building lies over a height, laid flat on it.</summary>
    private static List<Vector3> Above(Building b, float top)
    {
        var flat = new List<Vector3>();
        for (int i = 0; i + 8 < b.Triangles.Length; i += 9)
        {
            var part = Half([V(b.Triangles, i), V(b.Triangles, i + 3), V(b.Triangles, i + 6)], Vector3.UnitY, top + 0.01f, true);
            Fan(part.Select(q => q with { Y = top }).ToList(), flat);
        }
        return flat;
    }

    private static bool Within(Passage p, Vector2 q)
    {
        for (int i = 1; i < p.Line.Count; i++)
            if (Planes(p, i).Take(4).All(f => f.N.X * q.X + f.N.Z * q.Y - f.D < -0.01f)) return true;
        return false;
    }

    /// <summary>The planes round one length of a passage, outwards: its two sides, its two ends, its ceiling.</summary>
    private static (Vector3 N, float D)[] Planes(Passage p, int i)
    {
        return [.. Sides([Edge(p, i - 1, 1), Edge(p, i, 1), Edge(p, i, -1), Edge(p, i - 1, -1)]), (Vector3.UnitY, p.Top)];
    }

    /// <summary>The upright planes round four corners, outwards.</summary>
    private static (Vector3 N, float D)[] Sides(Vector2[] ring)
    {
        var middle = (ring[0] + ring[1] + ring[2] + ring[3]) / 4;
        var planes = new (Vector3, float)[4];
        for (int k = 0; k < 4; k++)
        {
            var d = ring[(k + 1) % 4] - ring[k];
            var n = Vector2.Normalize(new Vector2(d.Y, -d.X));
            if (Vector2.Dot(n, middle - ring[k]) > 0) n = -n;
            planes[k] = (new(n.X, 0, n.Y), Vector2.Dot(n, ring[k]));
        }
        return planes;
    }

    /// <summary>What of these triangles lies outside a convex body.</summary>
    private static List<Vector3> Outside(List<Vector3> triangles, (Vector3 N, float D)[] planes)
    {
        var kept = new List<Vector3>(triangles.Count);
        for (int i = 0; i < triangles.Count; i += 3)
        {
            List<Vector3> rest = [triangles[i], triangles[i + 1], triangles[i + 2]];
            var cut = new List<Vector3>();
            foreach (var (n, d) in planes)
            {
                Fan(Half(rest, n, d, true), cut);
                rest = Half(rest, n, d, false);
                if (rest.Count < 3) break;
            }
            // whole where nothing of it is in the body: a building keeps its own triangles
            if (rest.Count < 3 || Area(rest) < 1e-4f) kept.AddRange([triangles[i], triangles[i + 1], triangles[i + 2]]);
            else kept.AddRange(cut);
        }
        return kept;
    }

    private static List<Vector3> Half(List<Vector3> ring, Vector3 n, float d, bool outside)
    {
        var part = new List<Vector3>();
        for (int i = 0; i < ring.Count; i++)
        {
            var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
            float s = Vector3.Dot(n, a) - d, t = Vector3.Dot(n, b) - d;
            if (outside ? s >= 0 : s <= 0) part.Add(a);
            if (s < 0 && t > 0 || s > 0 && t < 0) part.Add(Vector3.Lerp(a, b, s / (s - t)));
        }
        return part;
    }

    private static float Area(List<Vector3> ring)
    {
        var sum = Vector3.Zero;
        for (int i = 2; i < ring.Count; i++) sum += Vector3.Cross(ring[i - 1] - ring[0], ring[i] - ring[0]);
        return sum.Length() / 2;
    }

    private static void Fan(List<Vector3> ring, List<Vector3> into)
    {
        if (ring.Count < 3 || Area(ring) < 1e-4f) return;
        for (int i = 2; i < ring.Count; i++) into.AddRange([ring[0], ring[i - 1], ring[i]]);
    }

    /// <summary>The heights of a building's faces over a point, from below: a closed solid is between the first and the second, the third and the fourth...</summary>
    private static List<float> Heights(Building b, float x, float z)
    {
        var h = new List<float>();
        var t = b.Triangles;
        for (int i = 0; i + 8 < t.Length; i += 9)
        {
            float ax = t[i] - x, az = t[i + 2] - z, bx = t[i + 3] - x, bz = t[i + 5] - z, cx = t[i + 6] - x, cz = t[i + 8] - z;
            float area = (bx - ax) * (cz - az) - (bz - az) * (cx - ax);
            if (MathF.Abs(area) < 0.01f) continue;
            float u = (bx * cz - bz * cx) / area, v = (cx * az - cz * ax) / area, w = 1 - u - v;
            if (u < 0 || v < 0 || w < 0) continue;
            h.Add(t[i + 1] * u + t[i + 4] * v + t[i + 7] * w);
        }
        h.Sort();
        // two triangles that share the edge over the point are one face
        for (int i = h.Count - 1; i > 0; i--) if (h[i] - h[i - 1] < 0.02f) h.RemoveAt(i);
        return h;
    }

    /// <summary>The pieces with an end inside joined: end to end, or across a junction to the piece straightest on.</summary>
    private static List<Street> Joined(List<Street> inside, IEnumerable<Street> all, IReadOnlyList<Meeting> meetings, Func<Vector3, bool> In)
    {
        var free = all.Where(s => s.Line.Count > 1).ToList();
        var ways = new List<Street>();
        foreach (var start in inside)
        {
            if (!free.Remove(start)) continue;
            var (line, half) = (start.Line.ToList(), start.Half);
            for (int turn = 0; turn < 2; turn++)
            {
                while (Next(line) is { } next)
                {
                    free.Remove(next.Piece);
                    line.AddRange(Vector2.Distance(Flat(line[^1]), Flat(next.Line[0])) < 0.05f ? next.Line.Skip(1) : next.Line);
                    half = Math.Max(half, next.Piece.Half);
                }
                line.Reverse();
            }
            ways.Add(new(line, half));
        }
        return ways;

        (Street Piece, List<Vector3> Line)? Next(List<Vector3> line)
        {
            // an end outside every wall needs nothing more, unless the junction it comes to is still inside
            var end = line[^1];
            var here = Flat(end);
            var on = Vector2.Normalize(here - Flat(line[^2]));
            var rims = meetings.Where(m => Vector2.Distance(m.At, here) < m.Reach + Join).ToList();
            if (!In(end) && !rims.Any(m => In(new(m.At.X, 0, m.At.Y)))) return null;
            (Street, List<Vector3>)? best = null;
            float most = Ahead;
            foreach (var s in free)
                foreach (bool back in new[] { false, true })
                {
                    var (p, q) = back ? (s.Line[^1], s.Line[^2]) : (s.Line[0], s.Line[1]);
                    float far = Vector2.Distance(Flat(p), here);
                    if (far >= Join && !rims.Any(m => Vector2.Distance(m.At, Flat(p)) < m.Reach + Join)) continue;
                    var ahead = Flat(q - p);
                    if (ahead.LengthSquared() < 1e-8f) continue;
                    float straight = Vector2.Dot(on, Vector2.Normalize(ahead));
                    if (far > Join) straight = Math.Min(straight, Vector2.Dot(on, Vector2.Normalize(Flat(p) - here)));
                    if (straight <= most) continue;
                    most = straight;
                    best = (s, back ? s.Line.Reverse().ToList() : s.Line.ToList());
                }
            return best;
        }
    }

    private static List<Vector3> Every(IReadOnlyList<Vector3> line)
    {
        var at = new List<Vector3> { line[0] };
        for (int i = 1; i < line.Count; i++)
        {
            float len = Flat(line[i] - line[i - 1]).Length();
            if (len < 1e-4f) continue;
            int n = Math.Max(1, (int)MathF.Ceiling(len / Step));
            for (int k = 1; k <= n; k++) at.Add(Vector3.Lerp(line[i - 1], line[i], (float)k / n));
        }
        return at;
    }

    // what a passage bends by no more than this is straight, metres
    private const float Straight = 0.15f;

    private static List<Vector3> Simple(List<Vector3> line)
    {
        var keep = new bool[line.Count];
        keep[0] = keep[^1] = true;
        void Split(int a, int c)
        {
            float worst = Straight;
            int at = -1;
            var (p, q) = (line[a], line[c]);
            for (int i = a + 1; i < c; i++)
            {
                float t = Math.Clamp(Vector2.Dot(Flat(line[i] - p), Flat(q - p)) / Math.Max(1e-6f, Flat(q - p).LengthSquared()), 0, 1);
                float off = Vector3.Distance(line[i], Vector3.Lerp(p, q, t));
                if (off > worst) (worst, at) = (off, i);
            }
            if (at < 0) return;
            keep[at] = true;
            Split(a, at);
            Split(at, c);
        }
        Split(0, line.Count - 1);
        return line.Where((_, i) => keep[i]).ToList();
    }

    /// <summary>The corner of a passage's side at one of its points, mitred.</summary>
    private static Vector2 Edge(Passage p, int i, int side)
    {
        var (l, at) = (p.Line, Flat(p.Line[i]));
        var before = Vector2.Normalize(Flat(l[Math.Max(i, 1)] - l[Math.Max(i, 1) - 1]));
        var after = Vector2.Normalize(Flat(l[Math.Min(i + 1, l.Count - 1)] - l[Math.Min(i + 1, l.Count - 1) - 1]));
        var (n, m) = (new Vector2(-before.Y, before.X), new Vector2(-after.Y, after.X));
        var mid = Vector2.Normalize(n + m);
        return at + mid * (side * p.Half / Math.Max(0.5f, Vector2.Dot(mid, n)));
    }

    private static Vector3 Side(List<Vector3> at, int i)
    {
        var d = Flat(at[Math.Min(i + 1, at.Count - 1)] - at[Math.Max(i - 1, 0)]);
        d = d.LengthSquared() < 1e-8f ? Vector2.UnitX : Vector2.Normalize(d);
        return new(-d.Y, 0, d.X);
    }

    public static (Vector2 Min, Vector2 Max) Box(Building b)
    {
        var (min, max) = (new Vector2(float.MaxValue), new Vector2(float.MinValue));
        for (int i = 0; i + 2 < b.Triangles.Length; i += 3)
        {
            var p = new Vector2(b.Triangles[i], b.Triangles[i + 2]);
            (min, max) = (Vector2.Min(min, p), Vector2.Max(max, p));
        }
        return (min, max);
    }

    private static Vector2 Flat(Vector3 v) => new(v.X, v.Z);
    private static Vector3 V(float[] t, int i) => new(t[i], t[i + 1], t[i + 2]);
}
