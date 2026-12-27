using Godot;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;
using UnitSport.Tools.RoadGen.Rewrite;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// The roads on a terminal's street side at the height of its ground (#2970). A survey lays a road at grade on the ground it found,
/// so on the slope <see cref="KerbGround"/> takes away the road still stands 4 m up, and would lift the ground to itself again. Such
/// a road comes down with the ground, with its caps, paint and props. One that meets a bridge deck up there, itself or by the roads
/// it joins, is really that high (Geneva's forecourt before the departures) and keeps its height and the ground under it; where it
/// passes over the kerb, or hangs between two decks, there is no ground under it: it is a deck itself, whatever the survey calls it.
/// A road in a dip that is filled comes up with it, unless it goes deeper than one or meets a tunnel or a deck down there.
/// Any thread; every peer that has the leaves gets the same.
/// </summary>
public static class KerbRoads
{
    /// <summary>A road this much over the street's ground stands on the false slope, metres; two that end this near, at one height, are joined.</summary>
    private const float Over = 0.05f, Join = 3, Same = 1;
    /// <summary>What lies this near a road's edge is that road's (a kerb, a lamp), metres.</summary>
    private const float Beside = 3;

    private sealed record Way(Vector3[] Points, float Half, bool Deck, bool Tube, RoadSegment? Own)
    {
        public Vector3 First => Points[0];
        public Vector3 Last => Points[^1];
    }

    /// <summary>A leaf's roads with those of this street brought down, a copy; the same tile where there are none.</summary>
    /// <param name="raw">A leaf's roads as the region has them.</param>
    public static RoadTile Lowered(CubeKey leaf, RoadTile roads, TerminalPlace p, KerbGround street, Func<CubeKey, RoadTile?> raw)
    {
        var ways = Ways(leaf, roads, p, street, raw);
        var (low, hung, _) = Sorted(ways, street);
        var sunk = Sunk(ways, street);
        var decks = hung.Where(w => w.Own != null).Select(w => roads.Segments.IndexOf(w.Own!)).ToList();
        if (low.Count == 0 && decks.Count == 0 && sunk.Count == 0) return roads;
        var copy = LeafRoads.Decode(LeafRoads.Encode(roads));
        copy.Profile = roads.Profile;
        foreach (int i in decks)
        {
            var s = copy.Segments[i];
            copy.Segments[i] = new RoadSegment { Class = s.Class, Surface = s.Surface, Flags = s.Flags | RoadFlags.Bridge, Width = s.Width, Points = s.Points, Attributes = s.Attributes, Rail = s.Rail };
        }
        if (low.Count > 0 || sunk.Count > 0) LeafRecords.Map(copy, new Settle(leaf.Anchor, p.Frame, street, low, sunk));
        WholeCaps(roads, copy);
        return copy;
    }

    /// <summary>The ways of a leaf and its neighbours that come where the street has a say, in the terminal's frame.</summary>
    private static List<Way> Ways(CubeKey leaf, RoadTile? roads, TerminalPlace p, KerbGround street, Func<CubeKey, RoadTile?> raw)
    {
        var ways = new List<Way>();
        if (roads != null) Gather(leaf, roads, own: true);
        foreach (var k in leaf.Neighbours()) if (raw(k) is { } theirs) Gather(k, theirs, own: false);
        return ways;

        void Gather(CubeKey key, RoadTile tile, bool own)
        {
            foreach (var s in tile.Segments)
            {
                if (s.Class > RoadClass.Square || s.PointCount < 2) continue;
                var at = new Vector3[s.PointCount];
                bool near = false;
                for (int i = 0; i < at.Length; i++)
                {
                    var (x, y, z) = p.Frame.ToLocal(key.Anchor.ToEcef(s.Points[i * 3], s.Points[i * 3 + 1], s.Points[i * 3 + 2]));
                    at[i] = new Vector3((float)x, (float)y, (float)z);
                    near |= street.Governs(new Vector2(at[i].X, at[i].Z));
                }
                if (near) ways.Add(new Way(at, s.Width / 2, (s.Flags & RoadFlags.Bridge) != 0, (s.Flags & RoadFlags.Tunnel) != 0, own ? s : null));
            }
        }
    }

    /// <summary>How far past its edge the ground stays at the height of a street that keeps its own, metres (a point of the ground's lattice, ~1.2 m), and how steeply it falls from there.</summary>
    private const float Shoulder = 1.5f, Bank = 2f / 3;

    /// <summary>
    /// The ground beside the streets that keep their height over the kerb's ground (#3084): it stays up as far as their edge and a little
    /// more, and falls from there. Lowered right up to the street's middle, only the road's own embankment held it, and one edge stood
    /// 1.3 m over its bank. Null where every street comes down. A deck holds none: there is no ground under it.
    /// </summary>
    /// <param name="raw">A leaf's roads as the region has them, this one's too.</param>
    public static Func<Vector2, float>? Banks(CubeKey leaf, TerminalPlace p, KerbGround street, Func<CubeKey, RoadTile?> raw)
    {
        var kept = Sorted(Ways(leaf, raw(leaf), p, street, raw), street).Kept;
        if (kept.Count == 0) return null;
        return at =>
        {
            float most = float.NegativeInfinity;
            foreach (var w in kept)
            {
                var (flat, y) = Near(w, new Vector3(at.X, 0, at.Y));
                most = Math.Max(most, y - Bank * Math.Max(0, flat - w.Half - Shoulder));
            }
            return most;
        };
    }

    /// <summary>Every metre of both edges of a leaf's own streets that keep their height, in the leaf's frame (for checks).</summary>
    public static IEnumerable<Vector3> KeptEdges(CubeKey leaf, TerminalPlace p, KerbGround street, Func<CubeKey, RoadTile?> raw)
    {
        foreach (var w in Sorted(Ways(leaf, raw(leaf), p, street, raw), street).Kept)
        {
            if (w.Own is not { } s) continue;
            for (int i = 0; i + 1 < s.PointCount; i++)
            {
                var (a, b) = (new Vector3(s.Points[i * 3], s.Points[i * 3 + 1], s.Points[i * 3 + 2]), new Vector3(s.Points[i * 3 + 3], s.Points[i * 3 + 4], s.Points[i * 3 + 5]));
                var side = new Vector3(a.Z - b.Z, 0, b.X - a.X).Normalized() * w.Half;
                int n = Math.Max(1, (int)a.DistanceTo(b));
                for (int k = 0; k < n; k++)
                {
                    var at = a.Lerp(b, (k + 0.5f) / n);
                    yield return at + side;
                    yield return at - side;
                }
            }
        }
    }

    /// <summary>
    /// A junction comes down as one with a way laid lower across it (#3056): only its rim near the way did, and its middle stood over the
    /// lane as a tent (Geneva's kerb, 5 m). What is unmoved in it takes the change of the nearest point that moved, with the paint on it;
    /// but for the mouths of roads that keep their height.
    /// </summary>
    /// <param name="before">The tile as it was.</param>
    /// <param name="after">Its copy, with the ways moved; changed in place.</param>
    public static void WholeCaps(RoadTile before, RoadTile after)
    {
        const float moved = 0.05f;
        for (int j = 0; j < after.Junctions.Count; j++)
        {
            var (was, now) = (before.Junctions[j].Vertices, after.Junctions[j].Vertices);
            var down = new List<int>();
            for (int k = 0; k + 2 < now.Length; k += 3) if (was[k + 1] - now[k + 1] > moved) down.Add(k);
            if (down.Count == 0 || down.Count * 3 == now.Length) continue;
            float Drop(float x, float z)
            {
                int near = down.MinBy(k => (was[k] - x) * (was[k] - x) + (was[k + 2] - z) * (was[k + 2] - z));
                return was[near + 1] - now[near + 1];
            }
            // the ends of roads at this junction that stay up
            var stay = new List<(float X, float Y, float Z, float Reach)>();
            foreach (var s in after.Segments)
            {
                if (s.Class > RoadClass.Lane || s.PointCount < 2) continue;
                foreach (int e in new[] { 0, (s.PointCount - 1) * 3 }) stay.Add((s.Points[e], s.Points[e + 1], s.Points[e + 2], s.Width / 2 + 1));
            }
            bool Stays(float x, float y, float z) => stay.Any(e => MathF.Abs(e.Y - y) < 0.3f && (e.X - x) * (e.X - x) + (e.Z - z) * (e.Z - z) < e.Reach * e.Reach);
            var ring = new List<Vector2>();
            for (int k = 0; k + 2 < was.Length; k += 3) ring.Add(new(was[k], was[k + 2]));
            var (min, max, height) = (ring.Aggregate((a, b) => a.Min(b)), ring.Aggregate((a, b) => a.Max(b)), was[1]);
            for (int k = 0; k + 2 < now.Length; k += 3)
                if (was[k + 1] - now[k + 1] <= moved && !Stays(was[k], was[k + 1], was[k + 2])) now[k + 1] = was[k + 1] - Drop(was[k], was[k + 2]);
            for (int i = 0; i < after.Paint.Count; i++)
            {
                var (old, v) = (before.Paint[i].Vertices, after.Paint[i].Vertices);
                for (int k = 0; k + 2 < v.Length; k += 3)
                    if (old[k] >= min.X && old[k] <= max.X && old[k + 2] >= min.Y && old[k + 2] <= max.Y && Math.Abs(old[k + 1] - height) < Same
                        && old[k + 1] - v[k + 1] <= moved && !Stays(old[k], old[k + 1], old[k + 2])) v[k + 1] = old[k + 1] - Drop(old[k], old[k + 2]);
            }
        }
    }

    /// <summary>Of the ways at grade that stand over the street's ground, those that meet no deck there, those that are decks, and those that keep their height on the ground.</summary>
    private static (List<Way> Low, List<Way> Hung, List<Way> Kept) Sorted(List<Way> ways, KerbGround street)
    {
        bool High(Vector3 q) => q.Y > street.Most(new Vector2(q.X, q.Z)) + Over;
        var up = ways.Where(w => !w.Deck && !w.Tube && w.Points.Any(High)).ToList();
        if (up.Count == 0) return (up, up, up);
        var decks = ways.Where(w => w.Deck && !w.Tube).ToList();
        var stays = Staying(up, w => decks.Any(d => Meets(w, d, High)), High);
        var hung = up.Where(w => stays.Contains(w) && (w.Points.Any(q => street.Over(q, w.Half)) || (decks.Any(d => On(w.First, d, High)) && decks.Any(d => On(w.Last, d, High))))).ToList();
        return (up.Where(w => !stays.Contains(w)).ToList(), hung, up.Where(w => stays.Contains(w) && !hung.Contains(w)).ToList());
    }

    /// <summary>The ways at grade in a dip the street fills.</summary>
    private static List<Way> Sunk(List<Way> ways, KerbGround street)
    {
        bool Low(Vector3 q) => q.Y < street.Least(new Vector2(q.X, q.Z)) - Over;
        var down = ways.Where(w => !w.Deck && !w.Tube && w.Points.Any(Low)).ToList();
        if (down.Count == 0) return down;
        var others = ways.Where(w => w.Deck || w.Tube).ToList();
        var stays = Staying(down, w => w.Points.Any(q => q.Y < street.Least(new Vector2(q.X, q.Z)) - KerbGround.Fill) || others.Any(d => Meets(w, d, Low)), Low);
        return down.Where(w => !stays.Contains(w)).ToList();
    }

    /// <summary>Of these ways those that are really so high or low: the ones known to be, and all that join them off the street's ground.</summary>
    private static HashSet<Way> Staying(List<Way> ways, Func<Way, bool> known, Func<Vector3, bool> off)
    {
        var open = new Queue<Way>(ways.Where(known));
        var stays = new HashSet<Way>(open, ReferenceEqualityComparer.Instance);
        while (open.TryDequeue(out var w))
            foreach (var o in ways)
                if (!stays.Contains(o) && Meets(w, o, off)) { stays.Add(o); open.Enqueue(o); }
        return stays;
    }

    /// <summary>Whether an end of the one is on the other, off the street's ground: on it every road meets a bridge somewhere.</summary>
    private static bool Meets(Way a, Way b, Func<Vector3, bool> off) => On(a.First, b, off) || On(a.Last, b, off) || On(b.First, a, off) || On(b.Last, a, off);

    private static bool On(Vector3 q, Way w, Func<Vector3, bool> off) => off(q) && Near(w, q) is var (flat, y) && flat < Join && Math.Abs(y - q.Y) < Same;

    /// <summary>How far a point is from a way in plan, and the way's height there.</summary>
    private static (float Flat, float Y) Near(Way w, Vector3 q)
    {
        var (best, y) = (float.MaxValue, 0f);
        var at = new Vector2(q.X, q.Z);
        for (int i = 0; i + 1 < w.Points.Length; i++)
        {
            var (a, b) = (new Vector2(w.Points[i].X, w.Points[i].Z), new Vector2(w.Points[i + 1].X, w.Points[i + 1].Z));
            float u = Math.Clamp((at - a).Dot(b - a) / Math.Max(1e-6f, (b - a).LengthSquared()), 0, 1);
            float d = a.Lerp(b, u).DistanceSquaredTo(at);
            if (d < best) (best, y) = (d, Mathf.Lerp(w.Points[i].Y, w.Points[i + 1].Y, u));
        }
        return (MathF.Sqrt(best), y);
    }

    /// <summary>What stands on or beside a way that is moved goes with it; a deck over it stays.</summary>
    private sealed class Settle(EnuFrame leaf, EnuFrame place, KerbGround street, List<Way> low, List<Way> sunk) : LeafRecords.IMap
    {
        public (float X, float Y, float Z) Point(float x, float y, float z)
        {
            var (px, py, pz) = place.ToLocal(leaf.ToEcef(x, y, z));
            var q = new Vector3((float)px, (float)py, (float)pz);
            float to = street.Settled(new Vector2(q.X, q.Z), q.Y);
            if (to == q.Y) return (x, y, z);
            foreach (var w in to < q.Y ? low : sunk)
                if (Near(w, q) is var (flat, h) && flat < w.Half + Beside && System.Math.Abs(h - q.Y) < Same) return (x, y - q.Y + to, z);
            return (x, y, z);
        }

        public float Godot(float heading, float x, float y, float z) => heading;
        public float Math(float angle, float x, float y, float z) => angle;
    }
}
