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
public readonly record struct SignDoor(int Building, Vector3 Position, Vector3 Outward, float Width, float Height, bool Main, bool Vehicle)
{
    /// <summary>Where this door's number goes, along the wall to the right and up from its sill, m: an estate entrance's, over its bells (#3145). Null: beside the door.</summary>
    public Vector2? NumberAt { get; init; }
}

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
    public static bool Street(RoadClass c) => RoadFormat.CanCarryName(c);

    // ---- house numbers -------------------------------------------------------------------------------------------

    /// <summary>
    /// Each entrance's number beside the nearest walk-in door of its building (EGID), at most one number a door; an
    /// entrance with no door within <see cref="DoorMatch"/> is left out (the register's point is on the facade the door is on).
    /// A building with one entrance and doors that are all far from it still gets it by its main door.
    /// </summary>
    public static List<WallPlate> Numbers(IReadOnlyList<Building> buildings, AddressTile? addresses, IReadOnlyList<SignDoor> doors,
        Func<int, IReadOnlyList<FacadeGrid>>? grids = null)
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
            var gridsOf = grids?.Invoke(index) ?? [];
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
                plates.Add(NumberClear(list[di], entrances[ei].Number, gridsOf, doors));
            }
            if (usedE.Count == 0 && entrances.Count == 1 && list.FirstOrDefault(d => d.Main) is { Main: true } main)
                plates.Add(NumberClear(main, entrances[0].Number, gridsOf, doors));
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
        if (d.NumberAt is { } own) return new WallPlate(d.Position + right * own.X + Vector3.Up * own.Y + o * 0.03f, o, number);
        float up = MathF.Min(NumberUp, d.Height + 0.1f);
        return new WallPlate(d.Position + right * (d.Width / 2 + NumberBeside) + Vector3.Up * up + o * 0.03f, o, number);
    }

    /// <summary>
    /// The number by its door, clear of the windows (#2525): right of the door, else a little further right, else left of
    /// it, else a little higher; where none is clear it stays right of the door.
    /// </summary>
    public static WallPlate NumberClear(SignDoor d, string number, IReadOnlyList<FacadeGrid> grids, IReadOnlyList<SignDoor> doors)
    {
        var first = NumberBy(d, number);
        if (d.NumberAt != null) return first;   // on the entrance's own panel, where no window is
        if (grids.Count == 0) return first;
        var o = Flat(first.Outward);
        var dir = Flat(RightOf(first.Outward));   // the plate's right along the wall
        float hw = MathF.Max(0.17f, number.Length * 0.08f + 0.07f) / 2, hh = 0.1f;
        var door = Flat(d.Position);
        float side = d.Width / 2 + NumberBeside;
        foreach (float dy in (ReadOnlySpan<float>)[0f, 0.15f, 0.3f])
            foreach (float along in (ReadOnlySpan<float>)[side, side + 0.3f, -side, -side - 0.3f, side + 0.6f])
            {
                var at = door + dir * along;
                float y = first.Position.Y + dy;
                if (Clear(grids, doors, d.Building, o, at, dir, y, hw, hh))
                    return first with { Position = new Vector3(at.X, y, at.Y) + first.Outward * 0.03f };
            }
        return first;
    }

    /// <summary>The right hand of someone facing a wall whose outward normal is <paramref name="outward"/>.</summary>
    public static Vector3 RightOf(Vector3 outward) => new(outward.Z, 0, -outward.X);

    // ---- junctions and their arms ---------------------------------------------------------------------------------

    /// <summary>A junction's arm: where it leaves the junction, the way it runs, the street piece and which end is at the junction.</summary>
    public readonly record struct Arm(Vector3 Mouth, Vector2 Along, RoadSegment Segment, bool StartsHere, float HalfWidth, bool Elsewhere = false);

    /// <summary>
    /// A street of a neighbouring tile, in this tile's frame (<c>RoadsBeyond</c>, #2707), and whether a junction of its own tile
    /// already posts the signs at its start or its end: two junctions side by side across an edge reach the same mouth.
    /// </summary>
    public sealed record BeyondStreet(RoadSegment Segment, bool StartSigned = false, bool EndSigned = false);

    /// <summary>
    /// A ground-level junction of town streets: its middle, its radius and its arms. <paramref name="Outer"/> are the far ends
    /// of the short pieces within its reach (<see cref="FarEnd"/>): no arms, they look back across the junction, but the
    /// houses they face, as at the head of a T, tell that a second street meets there (<see cref="Names"/>).
    /// </summary>
    public sealed record Junction(Vector3 Centre, float Radius, List<Arm> Arms, List<Arm> Outer);

    /// <summary>How far past a junction's radius an arm's mouth may be.</summary>
    public const float MouthReach = 2.5f;

    /// <summary>The tile's ground-level junctions and the town streets that leave them, those that start past the tile's edge (<paramref name="beyond"/>, <c>RoadsBeyond</c>, #2707) too.</summary>
    public static List<Junction> Junctions(RoadTile roads, IReadOnlyList<BeyondStreet>? beyond = null) =>
        Junctions(roads, arms => arms.Count >= 3 || arms.Count >= 2 && arms.Any(a => a.Segment.Attributes.OneWay != 0), beyond);

    /// <summary>A junction mesh's middle and its radius in plan.</summary>
    public static (Vector3 Centre, float Radius) Disc(RoadJunction j)
    {
        var c = Vector3.Zero;
        for (int i = 0; i < j.VertexCount; i++) c += new Vector3(j.Vertices[i * 3], j.Vertices[i * 3 + 1], j.Vertices[i * 3 + 2]);
        c /= j.VertexCount;
        float r = 0;
        for (int i = 0; i < j.VertexCount; i++) r = MathF.Max(r, Flat(c).DistanceTo(new Vector2(j.Vertices[i * 3], j.Vertices[i * 3 + 2])));
        return (c, r);
    }

    /// <summary>The tile's ground-level junctions whose arms <paramref name="keep"/> takes.</summary>
    public static List<Junction> Junctions(RoadTile roads, Func<List<Arm>, bool> keep, IReadOnlyList<BeyondStreet>? beyond = null)
    {
        int own = roads.Segments.Count;
        IReadOnlyList<RoadSegment> segments = beyond is { Count: > 0 } ? [.. roads.Segments, .. beyond.Select(b => b.Segment)] : roads.Segments;
        var result = new List<Junction>();
        foreach (var j in roads.Junctions)
        {
            if (j.Layer != 0 || j.VertexCount == 0) continue;
            var (c, r) = Disc(j);
            var arms = new List<Arm>();
            var outer = new List<Arm>();
            for (int si = 0; si < segments.Count; si++)
            {
                var s = segments[si];
                if (!Street(s.Class) || s.Attributes.Layer != 0 || s.Points.Length < 6) continue;
                int n = s.Points.Length / 3;
                int far = FarEnd(s, c, r + MouthReach);
                for (int end = 0; end < 2; end++)
                {
                    bool start = end == 0;
                    var p = Point(s, start ? 0 : n - 1);
                    if (Flat(p).DistanceTo(Flat(c)) > r + MouthReach) continue;
                    // a street cut at the edge just past the junction: its rest is no arm of its own
                    if (si >= own && Continues(roads, p)) continue;
                    var ahead = Along(s, start, 6f);
                    var dir = Flat(ahead) - Flat(p);
                    if (dir.LengthSquared() < 0.01f) continue;
                    bool elsewhere = si >= own && (start ? beyond![si - own].StartSigned : beyond![si - own].EndSigned);
                    (end == far ? outer : arms).Add(new Arm(p, dir.Normalized(), s, start, s.Width / 2, elsewhere));
                }
            }
            if (arms.Count >= 1 && keep(arms))
                result.Add(new Junction(c, r, arms, outer));
        }
        return result;
    }

    /// <summary>
    /// The end (0 or 1) of a street that is no arm of a junction though it lies within its reach: the outer end of a short
    /// piece that never leaves that reach, as a tile's edge cuts them. It read as a second arm running the other way, and
    /// gave a one-way street's start a "no entry" too (Hermance, #2707). -1 for none.
    /// </summary>
    private static int FarEnd(RoadSegment s, Vector3 centre, float reach)
    {
        int n = s.Points.Length / 3;
        for (int i = 0; i < n; i++)
            if (Flat(Point(s, i)).DistanceTo(Flat(centre)) > reach) return -1;
        return Flat(Point(s, 0)).DistanceSquaredTo(Flat(centre)) <= Flat(Point(s, n - 1)).DistanceSquaredTo(Flat(centre)) ? 1 : 0;
    }

    /// <summary>Whether one of the tile's own streets ends at a point: a street from past the edge that starts there is its rest.</summary>
    private static bool Continues(RoadTile roads, Vector3 p)
    {
        foreach (var s in roads.Segments)
        {
            if (!Street(s.Class) || s.Attributes.Layer != 0 || s.Points.Length < 6) continue;
            if (Flat(Point(s, 0)).DistanceSquaredTo(Flat(p)) < 0.04f || Flat(Point(s, s.Points.Length / 3 - 1)).DistanceSquaredTo(Flat(p)) < 0.04f) return true;
        }
        return false;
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
    /// faces one of that street's arms, by the building's corner (the end of that wall the street turns round, not a step
    /// in the facade); the same name is not put up twice within 25 m. A street with no such wall within
    /// <see cref="CornerReach"/> gets none there. With <paramref name="grids"/> (the window grids the building shader
    /// draws, #2525) and <paramref name="doors"/> the plate keeps clear of every opening: it moves along the wall from the
    /// corner, or up or down, to the first clear spot, and is left out when the corner has none.
    /// </summary>
    public static List<WallPlate> Names(RoadTile roads, IReadOnlyList<Building> buildings, AddressTile? addresses,
        IReadOnlyList<SignDoor>? doors = null, Func<int, IReadOnlyList<FacadeGrid>>? grids = null, IReadOnlyList<BeyondStreet>? beyond = null)
    {
        var plates = new List<WallPlate>();
        // the official names where the tile has them (#2771), a street without one unnamed; else the guess from the addresses.
        // By the tile the junction is in, never mixed within one
        bool official = (roads.Flags & RoadTileFlags.StreetNames) != 0;
        if (!official && (addresses == null || addresses.Entrances.Length == 0)) return plates;
        string? NameAt(Junction j, Arm a) => official ? a.Segment.Attributes.Name : NameOf(j, a, addresses!);
        var walls = new WallCache(buildings, grids);
        foreach (var j in Junctions(roads, _ => true, beyond))
        {
            int ends = j.Arms.Count + j.Outer.Count;
            if (ends < 2 || ends < 3 && !j.Arms.Any(a => a.Segment.Attributes.OneWay != 0)) continue;
            var named = new List<(Arm Arm, string Name)>();
            foreach (var arm in j.Arms)
                if (NameAt(j, arm) is { } n) named.Add((arm, n));
            if (named.Count == 0) continue;
            // the houses across count toward two streets meeting; they get no plate, as they are as often on the street behind
            if (named.Select(x => x.Name).Concat(j.Outer.Select(a => NameAt(j, a)).OfType<string>()).Distinct().Count() < 2) continue;
            float y = j.Centre.Y + NameUp;
            foreach (var g in named.GroupBy(x => x.Name))
            {
                var text = Display(g.Key);
                bool traced = Trace != null && TraceName != null && text.Contains(TraceName, StringComparison.OrdinalIgnoreCase);
                // the arms' corners, best first; the first with a clear spot carries it
                var corners = new List<CornerWall>();
                foreach (var (arm, _) in g)
                    if (Corner(j, arm, walls, y, traced) is { } c) corners.Add(c);
                if (traced) Trace!($"junction {j.Centre.X:F1},{j.Centre.Y:F1},{j.Centre.Z:F1} '{text}': {g.Count()} arms, {corners.Count} corners");
                foreach (var c in corners.OrderBy(c => c.Score))
                {
                    if (plates.Any(p => p.Text == text && Flat(p.Position).DistanceTo(c.Near) < 25f)) { if (traced) Trace!("  same name within 25 m"); break; }
                    // a second street's plate on a shared corner goes under the first, as a corner stacks them
                    var plate = Place(c, y, text, walls, doors, plates);
                    if (traced) Trace!($"  corner {c.Near.X:F1},{c.Near.Y:F1} building {c.Building} wall {c.Length:F1} m, floor {walls.Buildings[c.Building].FloorY:F2}, " +
                        $"{walls.Grids(c.Building).Count} grids -> {(plate is { } pp ? $"plate at {pp.Position.X:F1},{pp.Position.Y:F2},{pp.Position.Z:F1}" : "no clear spot")}");
                    if (traced && plate == null)
                        foreach (var gr in walls.Grids(c.Building))
                            Trace!($"    grid t {gr.Tangent.X:F2},{gr.Tangent.Y:F2} plane {gr.Offset:F2} (wall {-c.Normal.Dot(c.Near):F2}... n {c.Normal.X:F2},{c.Normal.Y:F2}) start {gr.Start:F2} scale {gr.Scale:F3} " +
                                $"len {gr.Length:F2} base {gr.BaseY:F2} storey {gr.Storey:F2} x{gr.Count}");
                    if (plate is not { } placed) continue;
                    plates.Add(placed);
                    break;
                }
            }
        }
        return plates;
    }

    /// <summary>
    /// The first clear spot for a name plate on a corner's wall: from its corner inset at <paramref name="y"/>, along
    /// the wall (up to <see cref="NameSlide"/>) and up or down (down first, as plates stack), clear of the windows, the
    /// doors and the plates already up. Null when there is none.
    /// </summary>
    public static WallPlate? Place(CornerWall c, float y, string text, WallCache walls, IReadOnlyList<SignDoor>? doors,
        List<WallPlate> plates)
    {
        float hw = NameWidth(text) / 2, hh = NameHeightOf(text) / 2;
        var bd = walls.Buildings[c.Building];
        var grids = walls.Grids(c.Building);
        // the wall as long as the builder's run of it when that is longer (a TIN cut can end a run of ours early)
        float length = c.Length;
        foreach (var g in grids)
        {
            var go = new Vector2(g.Tangent.Y, -g.Tangent.X);
            if (go.Dot(c.Normal) < 0.99f || MathF.Abs(go.Dot(c.Near) - g.Offset) > 0.3f) continue;
            float m0 = g.Tangent.Dot(c.Near) - g.Start;
            if (m0 < -0.3f || m0 > g.Length + 0.3f) continue;
            length = MathF.Max(length, c.Dir.Dot(g.Tangent) > 0 ? g.Length - m0 : m0);
        }
        float inset = MathF.Max(NameInFromCorner, hw + 0.15f), most = MathF.Min(length - hw - 0.15f, inset + NameSlide);
        if (most < inset) { TraceSpot(text, inset, y, $"the wall is too short ({length:F1} m for a {2 * hw:F2} m plate)"); return null; }
        WallPlate? best = null;
        float bestCost = float.MaxValue;
        for (float d = inset; d <= most + 0.01f; d += 0.25f)
            for (int k = -6; k <= 6; k++)
            {
                float dy = k * 0.15f, cost = (d - inset) + (k < 0 ? -dy * 1.2f : dy * 1.6f);
                if (cost >= bestCost) continue;
                float py = y + dy;
                if (py - hh < bd.MinY + 2.1f || py + hh > bd.MaxY - 0.4f) continue;
                var at = c.Near + c.Dir * d;
                var plate = new WallPlate(new Vector3(at.X, py, at.Y) + new Vector3(c.Normal.X, 0, c.Normal.Y) * 0.04f,
                    new Vector3(c.Normal.X, 0, c.Normal.Y), text);
                if (plates.Any(p => Clash(p, plate, hw))) { TraceSpot(text, d, py, "another plate"); continue; }
                if (!Clear(grids, doors, c.Building, c.Normal, at, c.Dir, py, hw, hh))
                {
                    if (Trace != null && TraceName != null && text.Contains(TraceName, StringComparison.OrdinalIgnoreCase))
                        TraceSpot(text, d, py, Clear(grids, null, c.Building, c.Normal, at, c.Dir, py, hw, hh) ? "a door" : "a window");
                    continue;
                }
                best = plate;
                bestCost = cost;
            }
        return best;
    }

    private static void TraceSpot(string text, float d, float y, string why)
    {
        if (Trace != null && TraceName != null && text.Contains(TraceName, StringComparison.OrdinalIgnoreCase))
            Trace($"    {d:F2} m in, y {y:F2}: on {why}");
    }

    /// <summary>How far along its wall past the corner inset a name plate may move to clear an opening: one window column, so the gap between two is always in reach.</summary>
    public const float NameSlide = WindowPitch;

    /// <summary>A name plate's height, its band and margins (<see cref="StreetSignBuilder"/> draws it).</summary>
    public const float NameHeight = 0.26f;

    /// <summary>
    /// A name plate's width, near enough for the plan: <see cref="StreetSignBuilder"/> sets the text at 0.15 m
    /// (about 0.083 m a letter) with 0.08 m margins, and shrinks a long name to 1.5 m.
    /// </summary>
    public static float NameWidth(string text) => MathF.Min(1.5f, NameLines(text).Max(l => l.Length) * 0.083f + 0.16f);

    /// <summary>A second line's step on a name plate.</summary>
    public const float NameLineStep = 0.17f;

    /// <summary>A name plate's height with its lines (<see cref="NameLines"/>).</summary>
    public static float NameHeightOf(string text) => NameHeight + NameLineStep * (NameLines(text).Length - 1);

    /// <summary>A name longer than this many letters goes on two lines: on one, a 1.5 m plate's letters would shrink under 10 cm.</summary>
    public const int LongName = 24;

    /// <summary>
    /// The lines of a name plate (#2771): a street with two official names has one under the other, as Biel/Bienne's plates do
    /// (swissTLM3D writes <c>Salzhausstrasse / Rue de la Gabelle</c>); a long name breaks at the space or hyphen that
    /// leaves the shorter lines; any other name is one line.
    /// </summary>
    public static string[] NameLines(string text)
    {
        int both = text.IndexOf(" / ", StringComparison.Ordinal);
        if (both > 0 && both + 3 < text.Length) return [text[..both], text[(both + 3)..]];
        if (text.Length <= LongName) return [text];
        int at = -1, longest = int.MaxValue;
        for (int i = 1; i < text.Length - 1; i++)
        {
            if (text[i] is not (' ' or '-')) continue;
            int first = text[i] == '-' ? i + 1 : i, l = Math.Max(first, text.Length - i - 1);
            if (l < longest) (at, longest) = (i, l);
        }
        return at < 0 ? [text] : [text[..(text[at] == '-' ? at + 1 : at)], text[(at + 1)..]];
    }

    /// <summary>The gap a plate keeps from a window's or a door's opening: its frame and the surround drawn round it.</summary>
    public const float OpeningMargin = 0.22f;

    /// <summary>
    /// Whether a plate <paramref name="hw"/> by <paramref name="hh"/> (half sizes) at <paramref name="at"/>,
    /// <paramref name="y"/> on a wall facing <paramref name="normal"/> keeps clear of the window openings the building's
    /// grids draw there and of its doors.
    /// </summary>
    public static bool Clear(IReadOnlyList<FacadeGrid> grids, IReadOnlyList<SignDoor>? doors, int building, Vector2 normal,
        Vector2 at, Vector2 dir, float y, float hw, float hh)
    {
        float ex = hw + OpeningMargin, ey = hh + OpeningMargin;
        // the plate grown by the margin, sampled finer than any opening is narrow
        int nx = Math.Max(2, (int)MathF.Ceiling(2 * ex / 0.2f));
        for (int ix = 0; ix <= nx; ix++)
            for (int iy = 0; iy <= 2; iy++)
            {
                var p = at + dir * (-ex + 2 * ex * ix / nx);
                if (InWindow(grids, normal, p, y - ey + ey * iy)) return false;
            }
        if (doors != null)
            foreach (var d in doors)
            {
                if (d.Building != building) continue;
                var o = Flat(d.Outward);
                if (o.LengthSquared() < 1e-6f || o.Normalized().Dot(normal) < 0.9f) continue;
                var dp = Flat(d.Position);
                if (MathF.Abs((at - dp).Dot(normal)) > 0.6f) continue;
                float along = MathF.Abs((at - dp).Dot(dir));
                if (along > d.Width / 2 + ex) continue;
                if (y - ey < d.Position.Y + d.Height + 0.2f) return false;
            }
        return true;
    }

    /// <summary>
    /// A wall run's window grid as the building shader draws it (#2525): the run's horizontal tangent (u grows that way)
    /// and the plane it lies in (outward · point), where u starts along the tangent and how much it is stretched so whole
    /// columns fit the run, its length, the ground floor's height and the storeys. <see cref="BuildingMeshBuilder.WindowGrids"/>.
    /// </summary>
    public readonly record struct FacadeGrid(Vector2 Tangent, float Offset, float Start, float Scale, float Length,
        float BaseY, float Storey, int Count);

    /// <summary>The window column pitch, <c>BuildingMeshBuilder.WindowSpacing</c> (the shader's <c>window_spacing</c>).</summary>
    public const float WindowPitch = 3.2f;

    /// <summary>
    /// Whether a point of a wall facing <paramref name="normal"/> is in a window opening: the shader's cell, a column
    /// from 0.30 to 0.70 of the pitch and a storey from 0.32 to 0.76 of its height (a chalet's are smaller: inside these).
    /// </summary>
    public static bool InWindow(IReadOnlyList<FacadeGrid> grids, Vector2 normal, Vector2 p, float y)
    {
        foreach (var g in grids)
        {
            var o = new Vector2(g.Tangent.Y, -g.Tangent.X);
            if (o.Dot(normal) < 0.99f || MathF.Abs(o.Dot(p) - g.Offset) > 0.3f) continue;
            float m = g.Tangent.Dot(p) - g.Start;
            if (m < -0.05f || m > g.Length + 0.05f) continue;
            float v = (y - g.BaseY) / g.Storey;
            if (v < 0f || v >= g.Count) continue;
            float cu = Frac(m * g.Scale / WindowPitch), cv = Frac(v);
            if (cu > 0.30f && cu < 0.70f && cv > 0.32f && cv < 0.76f) return true;
        }
        return false;
    }

    private static float Frac(float x) => x - MathF.Floor(x);

    /// <summary>Diagnostics (the --signcheck probe's --signname): each step of the plates of the streets whose name holds <see cref="TraceName"/>.</summary>
    public static Action<string>? Trace;

    /// <summary>The street names <see cref="Trace"/> follows.</summary>
    public static string? TraceName;

    /// <summary>How far under the first a second street's plate hangs on a shared corner.</summary>
    public const float StackStep = 0.38f;

    /// <summary>Whether a plate <paramref name="hw"/> half wide at <paramref name="b"/> would overlap one already up on the same wall.</summary>
    private static bool Clash(WallPlate a, WallPlate b, float hw) =>
        a.Outward.Dot(b.Outward) > 0.9f && Flat(a.Position).DistanceTo(Flat(b.Position)) < hw + NameWidth(a.Text) / 2 + 0.1f
        && MathF.Abs(a.Position.Y - b.Position.Y) < (NameHeightOf(a.Text) + NameHeightOf(b.Text)) / 2 + StackStep - NameHeight - 0.02f;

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

    /// <summary>
    /// A corner's wall for a name plate: the corner in plan, the way along the wall from it, the wall's outward normal,
    /// its length from the corner, its building, and how good it is (lower is nearer the junction).
    /// </summary>
    public readonly record struct CornerWall(Vector2 Near, Vector2 Dir, Vector2 Normal, float Length, int Building, float Score);

    /// <summary>
    /// The corner wall for an arm's plate at height <paramref name="y"/>: a wall facing the arm's street whose end nearer
    /// the junction is the building's corner, open ground round it (<see cref="OpenCorner"/>), not a step in the facade.
    /// </summary>
    public static CornerWall? Corner(Junction j, Arm arm, WallCache walls, float y, bool traced = false)
    {
        var o = Flat(j.Centre);
        float reach = CornerReach + j.Radius;
        CornerWall? best = null;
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
                if (best is { } bb && score >= bb.Score) continue;
                var dir = (far - near).Normalized();
                if (!OpenCorner(walls, near, dir, w.Normal)) { if (traced) Trace!($"  not a corner: {near.X:F1},{near.Y:F1} building {b}"); continue; }
                best = new CornerWall(near, dir, w.Normal, len, b, score);
            }
        }
        return best;
    }

    /// <summary>
    /// Whether a wall's end is a corner of the block: 3 m on past it, a metre behind the facade line, no building stands.
    /// A facade step (the wall set forward or back a little, #2525's Pâquis plate) and a party wall (the next house on)
    /// are not corners: past their end the block goes on. A corner cut off or rounded (Geneva's old blocks) still is:
    /// the cut leaves that point outside.
    /// </summary>
    public static bool OpenCorner(WallCache walls, Vector2 near, Vector2 dir, Vector2 normal)
    {
        var p = near - dir * 3f - normal * 1f;
        foreach (int b in walls.Near(p, 0.5f))
            if (walls.Buildings[b].Covers(p.X, p.Y)) return false;
        return true;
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

        private readonly Func<int, IReadOnlyList<FacadeGrid>>? _grids;
        private readonly Dictionary<int, IReadOnlyList<FacadeGrid>> _gridOf = new();

        public WallCache(IReadOnlyList<Building> buildings, Func<int, IReadOnlyList<FacadeGrid>>? grids = null)
        {
            Buildings = buildings;
            _bounds = buildings.Select(Bounds).ToArray();
            _grids = grids;
        }

        /// <summary>A building's window grids (none without a source), asked once.</summary>
        public IReadOnlyList<FacadeGrid> Grids(int b)
        {
            if (_grids == null) return [];
            if (!_gridOf.TryGetValue(b, out var g)) _gridOf[b] = g = _grids(b);
            return g;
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
                float front = off;   // the plate goes on the outermost piece's plane, never behind a facade
                used[i] = true;
                // the plane's other pieces that touch the run, until none does
                for (bool grew = true; grew;)
                {
                    grew = false;
                    for (int k = 0; k < pieces.Count; k++)
                    {
                        // about the builder's own tolerance for one wall (WallRuns: 0.9986); a step deeper than 0.12 m is another run
                        if (used[k] || pieces[k].N.Dot(n) < 0.998f || MathF.Abs(pieces[k].Offset - off) > 0.12f) continue;
                        if (pieces[k].U0 > hi + 0.05f || pieces[k].U1 < lo - 0.05f) continue;
                        lo = MathF.Min(lo, pieces[k].U0); hi = MathF.Max(hi, pieces[k].U1);
                        front = MathF.Max(front, pieces[k].Offset);
                        used[k] = true; grew = true;
                    }
                }
                var t = new Vector2(-n.Y, n.X);
                runs.Add(new WallRun(n * front + t * lo, n * front + t * hi, n, b));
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
    public static List<PostSign> OneWays(RoadTile roads, IReadOnlyList<BeyondStreet>? beyond = null)
    {
        var signs = new List<PostSign>();
        foreach (var j in Junctions(roads, beyond))
            foreach (var arm in j.Arms)
            {
                var a = arm.Segment.Attributes;
                if (arm.Elsewhere) continue;   // the next tile's junction at that mouth posts it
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
    public static List<PostSign> Zones(RoadTile roads, IReadOnlyList<BeyondStreet>? beyond = null)
    {
        var signs = new List<PostSign>();
        if (!roads.Segments.Any(s => s.Attributes.Zone != RoadZone.None) && beyond?.Any(b => b.Segment.Attributes.Zone != RoadZone.None) != true) return signs;
        var joints = Joints(roads, beyond);
        foreach (var arms in joints)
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
                if (!other || arm.Elsewhere || !Exits(arm)) continue;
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
        foreach (var arms in joints)
            foreach (var arm in arms)
            {
                if (arm.Elsewhere || !Signed(arm.Segment) || !Enters(arm)) continue;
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
    /// outside a junction (a node of two lines, where a zone often starts), as arms. The streets <paramref name="beyond"/> the
    /// tile's edge count at its junctions only: a node past the edge is the neighbour's.
    /// </summary>
    public static List<List<Arm>> Joints(RoadTile roads, IReadOnlyList<BeyondStreet>? beyond = null)
    {
        var result = Junctions(roads, _ => true, beyond).Select(j => j.Arms).ToList();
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
