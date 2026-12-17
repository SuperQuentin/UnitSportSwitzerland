using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>A plate on a wall: its middle, the wall's outward normal (horizontal) and what it says.</summary>
public readonly record struct WallPlate(Vector3 Position, Vector3 Outward, string Text);

/// <summary>The signs a road design calls for at a junction's arm (#2462).</summary>
public enum StreetSignKind : byte
{
    /// <summary>SSV 4.08 "Einbahnstrasse": a blue square with a white arrow, where a one-way street starts.</summary>
    OneWay = 0,
    /// <summary>SSV 2.02 "Einfahrt verboten": a red disc with a white bar, where a one-way street ends.</summary>
    NoEntry = 1,
    /// <summary>SSV 2.59.1 "Zone mit Höchstgeschwindigkeit" (#2523): "ZONE" over the red-ringed 30 on a white panel.</summary>
    Zone30 = 2,
    /// <summary>SSV 2.59.2 "Ende der Zone": the same panel in grey, struck through.</summary>
    Zone30End = 3,
    /// <summary>SSV 2.59.5 "Begegnungszone" / "zone de rencontre": the 20, the walkers and the house on a white panel.</summary>
    Encounter = 4,
    /// <summary>SSV 2.59.6 "Ende der Begegnungszone".</summary>
    EncounterEnd = 5,
    /// <summary>SSV 2.59.3 "Fussgängerzone" / "zone piétonne": the blue walker disc on a white panel.</summary>
    Pedestrian = 6,
    /// <summary>SSV 2.59.4 "Ende der Fussgängerzone".</summary>
    PedestrianEnd = 7,
    /// <summary>SSV 2.30.1 "Höchstgeschwindigkeit 50 generell": the 50 over "generell" where a road enters the built-up area.</summary>
    Urban50 = 8,
    /// <summary>SSV 2.53.1 "Ende der Höchstgeschwindigkeit 50 generell", where it leaves it.</summary>
    Urban50End = 9,
}

/// <summary>A sign on its post: the post's foot and the way the plate faces (horizontal, toward the drivers it is for).</summary>
public readonly record struct PostSign(StreetSignKind Kind, Vector3 Foot, Vector3 Facing);

/// <summary>A building's door as the signs see it: the building, the door's sill middle on the wall, outward, size.</summary>
public readonly record struct SignDoor(int Building, Vector3 Position, Vector3 Outward, float Width, float Height, bool Main, bool Vehicle);

/// <summary>
/// Where a tile's street signs go (#2462, S24 of the street life epic #2250, <c>docs/notes/terrain/street-signs.md</c>),
/// decided from the data alone, never at random: house numbers by the doors the register's entrances are at, the
/// streets' names on the corner buildings at each junction's arms (each arm named by the addresses along it), and the
/// one-way and no-entry signs where a one-way street meets a junction. Pure: no engine calls, so the unit tests run it.
/// </summary>
public static class StreetSignPlan
{
    /// <summary>A number plate's middle above its door's sill, and its gap beside the door frame.</summary>
    public const float NumberUp = 2.05f, NumberBeside = 0.32f;

    /// <summary>A name plate's middle above the junction's carriageway, and how far it stands in from the building's corner.</summary>
    public const float NameUp = 2.75f, NameInFromCorner = 0.65f;

    /// <summary>How far along an arm its addresses are read, and how far to its side.</summary>
    public const float ArmReach = 60f, ArmSide = 28f;

    /// <summary>How far from a junction a corner building may stand to carry its arm's name.</summary>
    public const float CornerReach = 24f;

    /// <summary>An entrance is matched to a door at most this far from it.</summary>
    public const float DoorMatch = 9f;

    /// <summary>The street classes whose arms are named and signed: town streets, not motorways, tracks or paths.</summary>
    public static bool Street(RoadClass c) => c is RoadClass.Major or RoadClass.Road or RoadClass.Minor or RoadClass.Lane or RoadClass.Square;

    // ---- house numbers -------------------------------------------------------------------------------------------

    /// <summary>
    /// Each entrance's number beside the nearest walk-in door of its building (EGID), at most one number a door; an
    /// entrance with no door within <see cref="DoorMatch"/> is left out (the register's point is on the facade the door is on).
    /// A building with one entrance and doors that are all far from it still gets it by its main door.
    /// </summary>
    public static List<WallPlate> Numbers(IReadOnlyList<Building> buildings, AddressTile? addresses, IReadOnlyList<SignDoor> doors)
    {
        var plates = new List<WallPlate>();
        if (addresses == null || addresses.Entrances.Length == 0) return plates;
        var byEgid = new Dictionary<uint, List<Entrance>>();
        foreach (var e in addresses.Entrances)
        {
            if (!byEgid.TryGetValue(e.Egid, out var l)) byEgid[e.Egid] = l = new();
            l.Add(e);
        }
        var byBuilding = new Dictionary<int, List<SignDoor>>();
        foreach (var d in doors)
        {
            if (d.Vehicle) continue;
            if (!byBuilding.TryGetValue(d.Building, out var l)) byBuilding[d.Building] = l = new();
            l.Add(d);
        }
        foreach (var (index, list) in byBuilding)
        {
            if (index < 0 || index >= buildings.Count) continue;
            uint egid = buildings[index].Egid;
            if (egid == 0 || !byEgid.TryGetValue(egid, out var entrances)) continue;
            // nearest pairs first, each door and each entrance once
            var pairs = new List<(float D, int Entrance, int Door)>();
            for (int i = 0; i < entrances.Count; i++)
                for (int j = 0; j < list.Count; j++)
                    pairs.Add((Flat(list[j].Position).DistanceTo(new Vector2(entrances[i].X, entrances[i].Z)), i, j));
            pairs.Sort((a, b) => a.D != b.D ? a.D.CompareTo(b.D) : a.Entrance != b.Entrance ? a.Entrance.CompareTo(b.Entrance) : a.Door.CompareTo(b.Door));
            var usedE = new HashSet<int>();
            var usedD = new HashSet<int>();
            foreach (var (dist, ei, di) in pairs)
            {
                if (dist > DoorMatch || usedE.Contains(ei) || usedD.Contains(di)) continue;
                usedE.Add(ei); usedD.Add(di);
                plates.Add(NumberBy(list[di], entrances[ei].Number));
            }
            if (usedE.Count == 0 && entrances.Count == 1 && list.FirstOrDefault(d => d.Main) is { Main: true } main)
                plates.Add(NumberBy(main, entrances[0].Number));
        }
        // a stable order whatever the dictionaries did
        plates.Sort((a, b) => a.Position.X != b.Position.X ? a.Position.X.CompareTo(b.Position.X) : a.Position.Z.CompareTo(b.Position.Z));
        return plates;
    }

    /// <summary>A number plate right of the door as seen from the street, at the head of its frame.</summary>
    public static WallPlate NumberBy(SignDoor d, string number)
    {
        var o = new Vector3(d.Outward.X, 0, d.Outward.Z).Normalized();
        var right = RightOf(o);
        float up = MathF.Min(NumberUp, d.Height + 0.1f);
        return new WallPlate(d.Position + right * (d.Width / 2 + NumberBeside) + Vector3.Up * up + o * 0.03f, o, number);
    }

    /// <summary>The right hand of someone facing a wall whose outward normal is <paramref name="outward"/>.</summary>
    public static Vector3 RightOf(Vector3 outward) => new(outward.Z, 0, -outward.X);

    // ---- junctions and their arms ---------------------------------------------------------------------------------

    /// <summary>A junction's arm: where it leaves the junction, the way it runs, the street piece and which end is at the junction.</summary>
    public readonly record struct Arm(Vector3 Mouth, Vector2 Along, RoadSegment Segment, bool StartsHere, float HalfWidth);

    /// <summary>A ground-level junction of town streets: its middle, its radius and its arms.</summary>
    public sealed record Junction(Vector3 Centre, float Radius, List<Arm> Arms);

    /// <summary>The tile's ground-level junctions and the town streets that leave them.</summary>
    public static List<Junction> Junctions(RoadTile roads) =>
        Junctions(roads, arms => arms.Count >= 3 || arms.Count >= 2 && arms.Any(a => a.Segment.Attributes.OneWay != 0));

    /// <summary>The tile's ground-level junctions whose arms <paramref name="keep"/> takes.</summary>
    public static List<Junction> Junctions(RoadTile roads, Func<List<Arm>, bool> keep)
    {
        var result = new List<Junction>();
        foreach (var j in roads.Junctions)
        {
            if (j.Layer != 0 || j.VertexCount == 0) continue;
            var c = Vector3.Zero;
            for (int i = 0; i < j.VertexCount; i++) c += new Vector3(j.Vertices[i * 3], j.Vertices[i * 3 + 1], j.Vertices[i * 3 + 2]);
            c /= j.VertexCount;
            float r = 0;
            for (int i = 0; i < j.VertexCount; i++) r = MathF.Max(r, Flat(c).DistanceTo(new Vector2(j.Vertices[i * 3], j.Vertices[i * 3 + 2])));
            var arms = new List<Arm>();
            foreach (var s in roads.Segments)
            {
                if (!Street(s.Class) || s.Attributes.Layer != 0 || s.Points.Length < 6) continue;
                int n = s.Points.Length / 3;
                for (int end = 0; end < 2; end++)
                {
                    bool start = end == 0;
                    var p = Point(s, start ? 0 : n - 1);
                    if (Flat(p).DistanceTo(Flat(c)) > r + 2.5f) continue;
                    var ahead = Along(s, start, 6f);
                    var dir = Flat(ahead) - Flat(p);
                    if (dir.LengthSquared() < 0.01f) continue;
                    arms.Add(new Arm(p, dir.Normalized(), s, start, s.Width / 2));
                }
            }
            if (arms.Count >= 1 && keep(arms))
                result.Add(new Junction(c, r, arms));
        }
        return result;
    }

    /// <summary>
    /// The street an arm is: the register's street most of the entrances along it are on, the nearer ones counting more;
    /// null when none is. An entrance counts for the arm it lies most along, within <see cref="ArmReach"/> and
    /// <see cref="ArmSide"/> of the arm's line.
    /// </summary>
    public static string? NameOf(Junction j, Arm arm, AddressTile addresses)
    {
        var scores = new Dictionary<ushort, float>();
        var o = Flat(j.Centre);
        foreach (var e in addresses.Entrances)
        {
            var v = new Vector2(e.X, e.Z) - o;
            float t = v.Dot(arm.Along);
            if (t < j.Radius * 0.5f || t > ArmReach) continue;
            float side = MathF.Abs(v.Cross(arm.Along));
            if (side > ArmSide || side > MathF.Max(12f, t * 0.9f)) continue;
            // the arm it lies most along wins it
            float best = arm.Along.Dot(v.Normalized());
            if (j.Arms.Any(a => !ReferenceEquals(a.Segment, arm.Segment) && a.Along.Dot(v.Normalized()) > best + 0.02f)) continue;
            scores[e.Street] = scores.GetValueOrDefault(e.Street) + 1f / (1f + (t + side) / 15f);
        }
        if (scores.Count == 0) return null;
        var top = scores.OrderByDescending(p => p.Value).ThenBy(p => p.Key).First();
        return top.Value >= 0.15f ? addresses.Streets[top.Key] : null;
    }

    // ---- name plates on the corner buildings -----------------------------------------------------------------------

    /// <summary>A wall's run at one height: its ends in plan, its outward normal, its building.</summary>
    public readonly record struct WallRun(Vector2 A, Vector2 B, Vector2 Normal, int Building);

    /// <summary>
    /// One name plate per street at each junction where two streets or more meet, on the wall nearest the junction that
    /// faces one of that street's arms, at the corner end of that wall; the same name is not put up twice within 25 m.
    /// A street with no such wall within <see cref="CornerReach"/> gets none there.
    /// </summary>
    public static List<WallPlate> Names(RoadTile roads, IReadOnlyList<Building> buildings, AddressTile? addresses)
    {
        var plates = new List<WallPlate>();
        if (addresses == null || addresses.Entrances.Length == 0) return plates;
        var walls = new WallCache(buildings);
        foreach (var j in Junctions(roads))
        {
            var named = new List<(Arm Arm, string Name)>();
            foreach (var arm in j.Arms)
                if (NameOf(j, arm, addresses) is { } n) named.Add((arm, n));
            if (named.Select(x => x.Name).Distinct().Count() < 2) continue;
            float y = j.Centre.Y + NameUp;
            foreach (var g in named.GroupBy(x => x.Name))
            {
                (WallPlate Plate, float Score)? best = null;
                foreach (var (arm, _) in g)
                    if (Corner(j, arm, walls, y) is { } c && (best == null || c.Score < best.Value.Score)) best = c;
                if (best is not { } b) continue;
                var text = Display(g.Key);
                if (plates.Any(p => p.Text == text && Flat(p.Position).DistanceTo(Flat(b.Plate.Position)) < 25f)) continue;
                // two streets' plates on one corner: the second under the first, as a corner stacks them; a third is left out
                var plate = b.Plate with { Text = text };
                for (int stack = 0; stack < 2 && plates.Any(p => Clash(p, plate)); stack++) plate = plate with { Position = plate.Position + Vector3.Down * StackStep };
                if (plates.Any(p => Clash(p, plate))) continue;
                plates.Add(plate);
            }
        }
        return plates;
    }

    /// <summary>How far under the first a second street's plate hangs on a shared corner.</summary>
    public const float StackStep = 0.38f;

    /// <summary>Whether two plates would overlap: on the same wall (same facing) within a plate's reach of each other.</summary>
    private static bool Clash(WallPlate a, WallPlate b) =>
        a.Outward.Dot(b.Outward) > 0.9f && Flat(a.Position).DistanceTo(Flat(b.Position)) < 1.6f && MathF.Abs(a.Position.Y - b.Position.Y) < StackStep - 0.02f;

    /// <summary>
    /// A register's street name as its plate writes it: a word in capitals of four letters or more (the register's
    /// "Place De-GRENUS") set in capital and small letters; everything else as written.
    /// </summary>
    public static string Display(string name)
    {
        var chars = name.ToCharArray();
        int i = 0;
        while (i < chars.Length)
        {
            if (!char.IsLetter(chars[i])) { i++; continue; }
            int j = i;
            while (j < chars.Length && char.IsLetter(chars[j])) j++;
            bool caps = j - i >= 4;
            for (int k = i; k < j && caps; k++) caps = char.IsUpper(chars[k]);
            if (caps) for (int k = i + 1; k < j; k++) chars[k] = char.ToLowerInvariant(chars[k]);
            i = j;
        }
        return new string(chars);
    }

    /// <summary>The corner wall for an arm's plate at height <paramref name="y"/> and how good it is (lower is nearer), its text still empty.</summary>
    public static (WallPlate Plate, float Score)? Corner(Junction j, Arm arm, WallCache walls, float y)
    {
        var o = Flat(j.Centre);
        float reach = CornerReach + j.Radius;
        (WallPlate, float)? best = null;
        float bestScore = float.MaxValue;
        foreach (int b in walls.Near(o, reach))
        {
            var bd = walls.Buildings[b];
            if (y < bd.MinY + 1.2f || y > bd.MaxY - 0.4f) continue;
            foreach (var w in walls.Runs(b, y))
            {
                float len = w.A.DistanceTo(w.B);
                if (len < NameInFromCorner * 2 + 0.6f) continue;
                // the wall faces the arm's street: its normal points across the arm, toward its line
                var mid = (w.A + w.B) / 2 - o;
                float side = arm.Along.Cross(mid);
                var toward = side > 0 ? new Vector2(arm.Along.Y, -arm.Along.X) : new Vector2(-arm.Along.Y, arm.Along.X);
                if (w.Normal.Dot(toward) < 0.75f) continue;
                // its end nearer the junction, along the arm
                bool aNear = (w.A - o).Dot(arm.Along) < (w.B - o).Dot(arm.Along);
                var near = aNear ? w.A : w.B;
                var far = aNear ? w.B : w.A;
                float t = (near - o).Dot(arm.Along), lateral = MathF.Abs(arm.Along.Cross(near - o));
                if (t < j.Radius * 0.3f - 3f || t > reach || lateral < arm.HalfWidth || lateral > arm.HalfWidth + 16f) continue;
                float score = t + 0.6f * lateral;
                if (score >= bestScore) continue;
                bestScore = score;
                var p = near + (far - near).Normalized() * NameInFromCorner + w.Normal * 0.04f;
                best = (new WallPlate(new Vector3(p.X, y, p.Y), new Vector3(w.Normal.X, 0, w.Normal.Y), ""), score);
            }
        }
        return best;
    }

    /// <summary>
    /// A tile's buildings' walls for the plates: each wall triangle turned to face out once (the TIN's winding is not
    /// consistent: outward is where the footprint is not, else away from the building's middle), and cut at a height into
    /// runs, the pieces of one plane merged, so a facade the TIN splits on its diagonals is one wall end to end.
    /// </summary>
    public sealed class WallCache
    {
        public IReadOnlyList<Building> Buildings { get; }
        private readonly (Vector2 Min, Vector2 Max)[] _bounds;
        private readonly Dictionary<int, List<(Vector3 A, Vector3 B, Vector3 C, Vector2 N)>> _walls = new();
        private readonly Dictionary<(int, int), List<WallRun>> _runs = new();

        public WallCache(IReadOnlyList<Building> buildings)
        {
            Buildings = buildings;
            _bounds = buildings.Select(Bounds).ToArray();
        }

        /// <summary>The buildings whose box comes within <paramref name="reach"/> of a point.</summary>
        public IEnumerable<int> Near(Vector2 o, float reach)
        {
            for (int b = 0; b < _bounds.Length; b++)
            {
                var (min, max) = _bounds[b];
                if (max.X < o.X - reach || min.X > o.X + reach || max.Y < o.Y - reach || min.Y > o.Y + reach) continue;
                yield return b;
            }
        }

        /// <summary>A building's walls cut at <paramref name="y"/> (to the half metre), merged into runs.</summary>
        public List<WallRun> Runs(int b, float y)
        {
            var key = (b, (int)MathF.Round(y * 2));
            if (_runs.TryGetValue(key, out var runs)) return runs;
            float cutY = key.Item2 / 2f;
            var pieces = new List<(Vector2 N, float Offset, float U0, float U1)>();
            foreach (var (a, bb, c, n) in Walls(b))
            {
                if (!CutAt(a, bb, c, cutY, out var p0, out var p1)) continue;
                var tangent = new Vector2(-n.Y, n.X);
                float u0 = tangent.Dot(p0), u1 = tangent.Dot(p1);
                pieces.Add((n, n.Dot((p0 + p1) / 2), MathF.Min(u0, u1), MathF.Max(u0, u1)));
            }
            runs = new List<WallRun>();
            var used = new bool[pieces.Count];
            for (int i = 0; i < pieces.Count; i++)
            {
                if (used[i]) continue;
                var (n, off, lo, hi) = pieces[i];
                used[i] = true;
                // the plane's other pieces that touch the run, until none does
                for (bool grew = true; grew;)
                {
                    grew = false;
                    for (int k = 0; k < pieces.Count; k++)
                    {
                        if (used[k] || pieces[k].N.Dot(n) < 0.999f || MathF.Abs(pieces[k].Offset - off) > 0.12f) continue;
                        if (pieces[k].U0 > hi + 0.05f || pieces[k].U1 < lo - 0.05f) continue;
                        lo = MathF.Min(lo, pieces[k].U0); hi = MathF.Max(hi, pieces[k].U1);
                        used[k] = true; grew = true;
                    }
                }
                var t = new Vector2(-n.Y, n.X);
                runs.Add(new WallRun(n * off + t * lo, n * off + t * hi, n, b));
            }
            return _runs[key] = runs;
        }

        private List<(Vector3 A, Vector3 B, Vector3 C, Vector2 N)> Walls(int index)
        {
            if (_walls.TryGetValue(index, out var list)) return list;
            list = new();
            var bd = Buildings[index];
            var t = bd.Triangles;
            var (lo, hi) = _bounds[index];
            var centre = (lo + hi) / 2;
            for (int i = 0; i + 8 < t.Length; i += 9)
            {
                var a = new Vector3(t[i], t[i + 1], t[i + 2]);
                var b = new Vector3(t[i + 3], t[i + 4], t[i + 5]);
                var c = new Vector3(t[i + 6], t[i + 7], t[i + 8]);
                var n = (b - a).Cross(c - a);
                if (n.LengthSquared() < 1e-6f) continue;
                n = n.Normalized();
                if (MathF.Abs(n.Y) > 0.3f) continue;
                var normal = new Vector2(n.X, n.Z).Normalized();
                var mid = new Vector2((a.X + b.X + c.X) / 3, (a.Z + b.Z + c.Z) / 3);
                bool ahead = bd.Covers(mid.X + normal.X * 0.6f, mid.Y + normal.Y * 0.6f), behind = bd.Covers(mid.X - normal.X * 0.6f, mid.Y - normal.Y * 0.6f);
                if (ahead && !behind || ahead == behind && normal.Dot(mid - centre) < 0) normal = -normal;
                list.Add((a, b, c, normal));
            }
            return _walls[index] = list;
        }
    }

    private static bool CutAt(Vector3 a, Vector3 b, Vector3 c, float y, out Vector2 p0, out Vector2 p1)
    {
        Span<Vector2> hits = stackalloc Vector2[3];
        int k = 0;
        void Edge(Vector3 u, Vector3 v, Span<Vector2> h)
        {
            if ((u.Y - y) * (v.Y - y) > 0 || MathF.Abs(u.Y - v.Y) < 1e-6f || k >= 3) return;
            float s = (y - u.Y) / (v.Y - u.Y);
            h[k++] = new Vector2(u.X + (v.X - u.X) * s, u.Z + (v.Z - u.Z) * s);
        }
        Edge(a, b, hits); Edge(b, c, hits); Edge(c, a, hits);
        p0 = p1 = default;
        if (k < 2) return false;
        p0 = hits[0];
        p1 = k > 2 && hits[2].DistanceSquaredTo(p0) > hits[1].DistanceSquaredTo(p0) ? hits[2] : hits[1];
        return p0.DistanceSquaredTo(p1) > 0.01f;
    }

    // ---- one-way and no-entry --------------------------------------------------------------------------------------

    /// <summary>
    /// The one-way signs at each junction (SSV art. 23 and 45): where a one-way town street leaves the junction the way it runs,
    /// "Einbahnstrasse" at its start; where it runs into the junction, "Einfahrt verboten" at its mouth. Each on the right of
    /// the drivers turning in, facing them. Roundabouts, bus-only pieces and main roads (often split carriageways) are left out.
    /// </summary>
    public static List<PostSign> OneWays(RoadTile roads)
    {
        var signs = new List<PostSign>();
        foreach (var j in Junctions(roads))
            foreach (var arm in j.Arms)
            {
                var a = arm.Segment.Attributes;
                if (a.OneWay == 0 || arm.Segment.Class is RoadClass.Major or RoadClass.Square) continue;
                if ((a.Flags & (RoadAttrFlags.Roundabout | RoadAttrFlags.BusOnly)) != 0) continue;
                bool leaves = Leaves(arm);
                // a one-way street that goes on through the junction (an arm across from it leaving the same way) does not end
                // here: no "no entry" at its mouth, the drivers turning in see the one-way signs of the arm that leaves
                if (!leaves && j.Arms.Any(o => !ReferenceEquals(o.Segment, arm.Segment) && o.Segment.Attributes.OneWay != 0 && Leaves(o)
                    && o.Along.Dot(arm.Along) < -0.7f)) continue;
                var kind = leaves ? StreetSignKind.OneWay : StreetSignKind.NoEntry;
                // a driver turning in runs along the arm: their right is the arm's direction turned clockwise in plan
                var along = new Vector3(arm.Along.X, 0, arm.Along.Y);
                var right = new Vector3(-arm.Along.Y, 0, arm.Along.X);
                var foot = arm.Mouth + along * 2.5f + right * (arm.HalfWidth + 0.7f);
                // one sign of a kind for drivers going one way within 20 m: a run of small junctions along one street gets one
                if (signs.Any(s => s.Kind == kind && (Flat(s.Foot).DistanceTo(Flat(foot)) < 4f
                    || s.Facing.Dot(-along) > 0.86f && Flat(s.Foot).DistanceTo(Flat(foot)) < 20f))) continue;
                signs.Add(new PostSign(kind, foot, -along));
            }
        return signs;
    }

    // ---- zones (#2523) ----------------------------------------------------------------------------------------------

    /// <summary>How far into the street a zone sign stands from the junction's mouth (SSV art. 103: at the zone's start).</summary>
    public const float ZoneIn = 4f;

    /// <summary>A road's limit at or above this (km/h) outside any zone is out of town: entering the built-up area posts its 50.</summary>
    public const int RuralKmh = 60;

    /// <summary>
    /// The zone signs where a street's zone changes (#2523; SSV art. 22a-22c and 4a; <c>docs/notes/terrain/street-signs.md</c>):
    /// at each junction, and at each joint of two pieces whose zones differ, for the drivers passing from one arm into another
    /// (an arm with no zone and no limit over 30 tells them nothing new, and counts for neither side):
    /// the zone they enter's sign (Zone 30, Begegnungszone, Fussgängerzone; the 50 generell only coming from a road known to be
    /// out of town) on their right as they go in, <see cref="ZoneIn"/> along, facing them; for those coming out of a zone
    /// into one with no sign of its own, its end at the arm's mouth on their right. Two-way arms get both. The end of the
    /// built-up area's 50 ("Ende 50 generell") stands only where every way on is a road known to be out of town. Tiles from before #2523 carry no zones: no signs.
    /// </summary>
    public static List<PostSign> Zones(RoadTile roads)
    {
        var signs = new List<PostSign>();
        if (!roads.Segments.Any(s => s.Attributes.Zone != RoadZone.None)) return signs;
        foreach (var arms in Joints(roads))
            foreach (var arm in arms)
            {
                if (!Signed(arm.Segment)) continue;
                var zone = arm.Segment.Attributes.Zone;
                bool rural = false, other = false;
                foreach (var o in arms)
                {
                    if (ReferenceEquals(o.Segment, arm.Segment) || !Signed(o.Segment) || !Enters(o)) continue;
                    var from = o.Segment.Attributes.Zone;
                    if (from == zone || Unknown(o, SpeedInto(o))) continue;
                    other = true;
                    if (from == RoadZone.None && SpeedInto(o) >= RuralKmh) rural = true;
                }
                if (!other || !Exits(arm)) continue;
                // the drivers leaving the joint into this arm see the zone they enter's sign
                StreetSignKind? kind = zone switch
                {
                    RoadZone.Zone30 => StreetSignKind.Zone30,
                    RoadZone.Encounter => StreetSignKind.Encounter,
                    RoadZone.Pedestrian => StreetSignKind.Pedestrian,
                    RoadZone.Urban50 when rural => StreetSignKind.Urban50,
                    _ => null,
                };
                if (kind is { } k) Place(signs, k, arm, outward: true);
            }
        // the drivers coming out of a zone along an arm see its end at the arm's mouth, when no way on keeps them in it and none
        // enters another zone with a sign of its own (which then stands for both)
        foreach (var arms in Joints(roads))
            foreach (var arm in arms)
            {
                if (!Signed(arm.Segment) || !Enters(arm)) continue;
                var zone = arm.Segment.Attributes.Zone;
                if (zone == RoadZone.None) continue;
                // every way out of the joint goes into another zone whose own entry sign is not one of ours; out of the built-up
                // area's 50, every way out is a road known to be out of town
                bool anyOut = false, allUnsigned = true, allRural = true;
                foreach (var o in arms)
                {
                    if (ReferenceEquals(o.Segment, arm.Segment) || !Signed(o.Segment) || !Exits(o)) continue;
                    var to = o.Segment.Attributes.Zone;
                    if (to == zone) { allUnsigned = false; break; }
                    if (Unknown(o, SpeedOut(o))) continue;
                    anyOut = true;
                    if (to is RoadZone.Zone30 or RoadZone.Encounter or RoadZone.Pedestrian) allUnsigned = false;
                    if (to != RoadZone.None || SpeedOut(o) < RuralKmh) allRural = false;
                }
                var end = zone == RoadZone.Urban50 ? (allRural ? StreetSignKind.Urban50End : (StreetSignKind?)null) : EndOf(zone);
                if (anyOut && allUnsigned && end is { } e) Place(signs, e, arm, outward: false);
            }
        return signs;
    }

    /// <summary>The end sign of a signed zone, null for none (no zone; the built-up area's 50 ends only onto a road out of town).</summary>
    public static StreetSignKind? EndOf(RoadZone z) => z switch
    {
        RoadZone.Zone30 => StreetSignKind.Zone30End,
        RoadZone.Encounter => StreetSignKind.EncounterEnd,
        RoadZone.Pedestrian => StreetSignKind.PedestrianEnd,
        _ => null,
    };

    /// <summary>
    /// An arm outside any zone that tells a driver nothing new: OSM gives it no limit (a lane or a yard road, inside a zone as
    /// often as outside it), or a limit of 30 or less (a posted 30, a lane at 20). It neither calls for a sign nor stands in
    /// for the world outside: counting them, a Nyon tile got 25 Zone 30 entries against 2 ends.
    /// </summary>
    private static bool Unknown(Arm arm, int kmh) => arm.Segment.Attributes.Zone == RoadZone.None && kmh <= 30;

    /// <summary>The pieces whose zones are signed: town streets at ground level, not roundabouts or bus-only pieces.</summary>
    private static bool Signed(RoadSegment s) => Street(s.Class) && s.Attributes.Layer == 0
        && (s.Attributes.Flags & (RoadAttrFlags.Roundabout | RoadAttrFlags.BusOnly)) == 0;

    /// <summary>Whether traffic on an arm may run into its joint.</summary>
    private static bool Enters(Arm arm) => arm.Segment.Attributes.OneWay == 0 || !Leaves(arm);

    /// <summary>Whether traffic on an arm may leave its joint along it.</summary>
    private static bool Exits(Arm arm) => arm.Segment.Attributes.OneWay == 0 || Leaves(arm);

    /// <summary>The limit (km/h) for the traffic on an arm running into its joint, 0 unknown.</summary>
    private static int SpeedInto(Arm arm)
    {
        var a = arm.Segment.Attributes;
        // running into the joint at the piece's start is against its drawing
        return arm.StartsHere ? a.SpeedBackward : a.SpeedForward;
    }

    /// <summary>The limit (km/h) for the traffic leaving its joint along an arm, 0 unknown.</summary>
    private static int SpeedOut(Arm arm)
    {
        var a = arm.Segment.Attributes;
        return arm.StartsHere ? a.SpeedForward : a.SpeedBackward;
    }

    /// <summary>
    /// A zone sign on an arm: <paramref name="outward"/> for the drivers leaving the joint along it (on their right,
    /// <see cref="ZoneIn"/> in, facing them), else for those coming in along it (on their right, at the mouth, facing them).
    /// One sign of a kind for one direction within 20 m, as the one-way signs.
    /// </summary>
    private static void Place(List<PostSign> signs, StreetSignKind kind, Arm arm, bool outward)
    {
        var along = new Vector3(arm.Along.X, 0, arm.Along.Y);
        var dir = outward ? along : -along;
        var right = new Vector3(-dir.Z, 0, dir.X);
        var foot = arm.Mouth + along * (outward ? ZoneIn : ZoneIn + 2f) + right * (arm.HalfWidth + 0.7f);
        if (signs.Any(s => s.Kind == kind && (Flat(s.Foot).DistanceTo(Flat(foot)) < 4f
            || s.Facing.Dot(-dir) > 0.86f && Flat(s.Foot).DistanceTo(Flat(foot)) < 20f))) return;
        signs.Add(new PostSign(kind, foot, -dir));
    }

    /// <summary>
    /// The tile's joints of town streets: every ground-level junction's arms (any count), and each point where pieces meet
    /// outside a junction (a node of two lines, where a zone often starts), as arms.
    /// </summary>
    public static List<List<Arm>> Joints(RoadTile roads)
    {
        var result = Junctions(roads, _ => true).Select(j => j.Arms).ToList();
        var taken = new HashSet<(RoadSegment, bool)>(result.SelectMany(a => a).Select(a => (a.Segment, a.StartsHere)), ReferenceTupleComparer.Instance);
        var ends = new List<Arm>();
        foreach (var s in roads.Segments)
        {
            if (!Street(s.Class) || s.Attributes.Layer != 0 || s.Points.Length < 6) continue;
            int n = s.Points.Length / 3;
            for (int end = 0; end < 2; end++)
            {
                bool start = end == 0;
                if (taken.Contains((s, start))) continue;
                var p = Point(s, start ? 0 : n - 1);
                var dir = Flat(Along(s, start, 6f)) - Flat(p);
                if (dir.LengthSquared() < 0.01f) continue;
                ends.Add(new Arm(p, dir.Normalized(), s, start, s.Width / 2));
            }
        }
        var used = new bool[ends.Count];
        for (int i = 0; i < ends.Count; i++)
        {
            if (used[i]) continue;
            var group = new List<Arm> { ends[i] };
            for (int k = i + 1; k < ends.Count; k++)
                if (!used[k] && !ReferenceEquals(ends[k].Segment, ends[i].Segment) && Flat(ends[k].Mouth).DistanceTo(Flat(ends[i].Mouth)) < 0.5f)
                {
                    group.Add(ends[k]);
                    used[k] = true;
                }
            if (group.Count >= 2) result.Add(group);
        }
        return result;
    }

    /// <summary>Compares (segment, end) pairs by the segment's identity.</summary>
    private sealed class ReferenceTupleComparer : IEqualityComparer<(RoadSegment, bool)>
    {
        public static readonly ReferenceTupleComparer Instance = new();
        public bool Equals((RoadSegment, bool) a, (RoadSegment, bool) b) => ReferenceEquals(a.Item1, b.Item1) && a.Item2 == b.Item2;
        public int GetHashCode((RoadSegment, bool) k) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(k.Item1) * 2 + (k.Item2 ? 1 : 0);
    }

    /// <summary>Whether an arm's one-way traffic leaves the junction (false: it runs into it).</summary>
    public static bool Leaves(Arm arm) => arm.StartsHere ? arm.Segment.Attributes.OneWay > 0 : arm.Segment.Attributes.OneWay < 0;

    // ---- helpers ---------------------------------------------------------------------------------------------------

    public static Vector2 Flat(Vector3 v) => new(v.X, v.Z);

    private static Vector3 Point(RoadSegment s, int i) => new(s.Points[i * 3], s.Points[i * 3 + 1], s.Points[i * 3 + 2]);

    /// <summary>The point <paramref name="dist"/> metres into a piece from one of its ends, along its line.</summary>
    private static Vector3 Along(RoadSegment s, bool fromStart, float dist)
    {
        int n = s.Points.Length / 3;
        var prev = Point(s, fromStart ? 0 : n - 1);
        for (int k = 1; k < n; k++)
        {
            var p = Point(s, fromStart ? k : n - 1 - k);
            float l = prev.DistanceTo(p);
            if (l >= dist) return prev + (p - prev) * (dist / l);
            dist -= l;
            prev = p;
        }
        return prev;
    }

    private static (Vector2 Min, Vector2 Max) Bounds(Building b)
    {
        var t = b.Triangles;
        if (t.Length < 3) return (Vector2.Inf, -Vector2.Inf);
        var min = new Vector2(float.MaxValue, float.MaxValue);
        var max = new Vector2(float.MinValue, float.MinValue);
        for (int i = 0; i + 2 < t.Length; i += 3)
        {
            min = new Vector2(MathF.Min(min.X, t[i]), MathF.Min(min.Y, t[i + 2]));
            max = new Vector2(MathF.Max(max.X, t[i]), MathF.Max(max.Y, t[i + 2]));
        }
        return (min, max);
    }
}
