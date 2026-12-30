using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnitSport.Terrain.Format;

/// <summary>
/// A house's interior drawn by a player on the web (#1186), approved by a moderator, then used by the
/// game instead of the generated interior of the building with that GWR <see cref="Egid"/>.
///
/// <para>
/// Per storey: rooms as polygons of any shape (their edges are the walls), doors, windows and arches as
/// segments on those walls, straight stairs as a rectangle and the way they climb. Its frame is the building's
/// <see cref="BuildingOutline"/>: x along the long axis, z across, metres, origin at <see cref="E"/>/<see cref="N"/>
/// (LV95), turned by <see cref="YawDeg"/>. The game builds rooms from rectangles: it cuts each polygon into strips
/// (<c>src/Interiors/InteriorGenerator.House.cs</c>), so a right-angled shape comes out exact and an angled wall
/// as steps.
/// </para>
/// </summary>
public sealed class HouseLayout
{
    /// <summary>2: rooms are polygons (1 had rectangles; nothing was ever approved in it).</summary>
    public const int CurrentVersion = 2;

    /// <summary>Room types a house may use, by the game's <c>RoomType</c> names.</summary>
    public static readonly string[] RoomTypes =
    [
        "Hall", "Living", "Kitchen", "Dining", "Bedroom", "Bathroom", "WC", "Office", "Storage", "Garage",
        "Laundry", "GuestRoom", "HomeCinema", "Carnotzet", "MusicRoom", "Shelter", "Cellar", "Playroom",
        "Study", "Pantry", "Workshop", "Corridor",
    ];

    /// <summary>
    /// Room types only a custom interior (<c>assets/custom_interiors</c>, #2486) may use, never the public web page:
    /// the game's own rooms for a shop, a school, a works or a pub, each furnished by itself in a plain house plan, with
    /// no venue record, rig or special generator behind it. <see cref="Validate"/> takes them with <c>custom: true</c>.
    /// </summary>
    public static readonly string[] CustomRoomTypes =
    [
        "Shop", "Classroom", "Lobby", "Showroom", "BreakRoom", "LockerRoom", "WarehouseHall", "ProductionHall",
        "Barn", "Dispatch", "ControlRoom", "PartsStore",
        "Gaststube", "Pizzeria", "CafeRoom", "FastFoodRoom", "KebabRoom", "BarRoom", "PubRoom", "ClubRoom", "GastroKitchen",
    ];

    public static readonly string[] OpeningKinds = ["door", "window", "arch"];
    public static readonly string[] StairDirections = ["+x", "-x", "+z", "-z"];

    public const int MinLevel = -3, MaxLevel = 20, MaxRooms = 60, MaxOpenings = 200, MaxCorners = 64;
    public const double MaxCoord = 150, MinRoomArea = 1.0, MinWall = 0.1, FootprintSlack = 0.3, OnWall = 0.03;

    public int Version { get; set; } = CurrentVersion;
    public uint Egid { get; set; }
    public double E { get; set; }
    public double N { get; set; }
    public double YawDeg { get; set; }
    public double StoreyHeight { get; set; } = 2.7;
    public List<HouseFloor> Floors { get; set; } = new();

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.Strict,
    };

    /// <summary><see cref="Json"/> over the generated metadata (#2088): what this file's own reads and writes use.</summary>
    internal static readonly JsonSerializerOptions GeneratedJson = TerrainJson.Generated(Json);

    /// <summary>LV95 of a point of the drawing's frame.</summary>
    public (double E, double N) ToLv95(double x, double z) => BuildingOutline.ToLv95(E, N, YawDeg, x, z);

    /// <summary>A point of LV95 in the drawing's frame.</summary>
    public (double X, double Z) ToLocal((double E, double N) at) => BuildingOutline.ToLocal(E, N, YawDeg, at.E, at.N);

    public string ToJson() => JsonSerializer.Serialize(this, TerrainJson.Info<HouseLayout>(GeneratedJson));

    public static HouseLayout? FromJson(string json) => JsonSerializer.Deserialize(json, TerrainJson.Info<HouseLayout>(GeneratedJson));

    /// <summary>
    /// The same layout as a file that diffs well in git (<c>assets/custom_interiors</c>): indented, one corner or opening
    /// per line, a final newline. <see cref="FromJson"/> reads it back to the layout <see cref="ToJson"/> gives.
    /// </summary>
    public string ToIndentedJson()
    {
        using var doc = JsonDocument.Parse(ToJson());
        var sb = new System.Text.StringBuilder();
        WriteIndented(sb, doc.RootElement, 0);
        return sb.Append('\n').ToString();
    }

    private static void WriteIndented(System.Text.StringBuilder sb, JsonElement e, int depth)
    {
        string pad = new(' ', 2 * (depth + 1)), end = new(' ', 2 * depth);
        if (e.ValueKind == JsonValueKind.Object)
        {
            var props = e.EnumerateObject().ToList();
            if (props.Count == 0) { sb.Append("{}"); return; }
            // an opening or a stair (only numbers and words) stays on one line
            bool flat = props.All(p => p.Value.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array));
            sb.Append(flat ? "{ " : "{\n");
            for (int i = 0; i < props.Count; i++)
            {
                sb.Append(flat ? "" : pad).Append('"').Append(props[i].Name).Append("\": ");
                WriteIndented(sb, props[i].Value, depth + 1);
                sb.Append(i < props.Count - 1 ? (flat ? ", " : ",\n") : (flat ? " }" : "\n" + end + "}"));
            }
        }
        else if (e.ValueKind == JsonValueKind.Array)
        {
            var items = e.EnumerateArray().ToList();
            if (items.Count == 0) { sb.Append("[]"); return; }
            if (items.All(x => x.ValueKind == JsonValueKind.Number)) { sb.Append('[').Append(string.Join(", ", items.Select(x => x.GetRawText()))).Append(']'); return; }
            sb.Append("[\n");
            for (int i = 0; i < items.Count; i++)
            {
                sb.Append(pad);
                WriteIndented(sb, items[i], depth + 1);
                sb.Append(i < items.Count - 1 ? ",\n" : "\n" + end + "]");
            }
        }
        else sb.Append(e.GetRawText());
    }

    /// <summary>
    /// Every problem with this layout, empty when it is fine. <paramref name="footprint"/> is the
    /// building's outline in this layout's frame (<see cref="BuildingOutline.LocalRings"/>); null skips
    /// the inside-the-footprint test. <paramref name="custom"/> also accepts <see cref="CustomRoomTypes"/>: false (the
    /// default) is the public rules of the web page and the layout service.
    /// </summary>
    public List<string> Validate(IReadOnlyList<(double X, double Z)[]>? footprint, bool custom = false)
    {
        var err = new List<string>();
        if (Version != CurrentVersion) err.Add($"unknown version {Version}");
        if (Egid == 0) err.Add("no building (EGID)");
        if (!(StoreyHeight >= 2.2 && StoreyHeight <= 4.5)) err.Add("storey height must be 2.2-4.5 m");
        if (Floors.Count == 0) err.Add("no floor");
        if (Floors.Count > MaxLevel - MinLevel + 1) err.Add("too many floors");
        if (Floors.Select(f => f.Level).Distinct().Count() != Floors.Count) err.Add("two floors share a level");
        if (!Floors.Any(f => f.Level == 0)) err.Add("no ground floor (level 0)");

        foreach (var f in Floors)
        {
            string at = $"floor {f.Level}";
            if (f.Level < MinLevel || f.Level > MaxLevel) err.Add($"{at}: level out of range");
            if (f.Rooms.Count == 0) err.Add($"{at}: no room");
            if (f.Rooms.Count > MaxRooms) err.Add($"{at}: more than {MaxRooms} rooms");
            if (f.Openings.Count > MaxOpenings) err.Add($"{at}: more than {MaxOpenings} openings");

            var good = new bool[f.Rooms.Count];
            for (int i = 0; i < f.Rooms.Count; i++)
            {
                var r = f.Rooms[i];
                string rn = $"{at}, room {i + 1} ({r.Type})";
                if (!RoomTypes.Contains(r.Type) && !(custom && CustomRoomTypes.Contains(r.Type))) err.Add($"{rn}: unknown type");
                if (r.Shape() is not { } p) { err.Add($"{rn}: needs 3 to {MaxCorners} corners with sane coordinates"); continue; }
                if (Poly.ShortestEdge(p) < MinWall) { err.Add($"{rn}: a wall shorter than {MinWall * 100:F0} cm (two corners on top of each other)"); continue; }
                if (Poly.SelfCrossing(p)) { err.Add($"{rn}: its walls cross each other"); continue; }
                if (Math.Abs(Poly.Area(p)) < MinRoomArea) { err.Add($"{rn}: smaller than {MinRoomArea} m²"); continue; }
                good[i] = true;
                for (int j = 0; j < i; j++)
                    if (good[j] && Poly.Overlap(p, f.Rooms[j].Shape()!) > 0.1)
                        err.Add($"{rn}: overlaps room {j + 1}");
                if (footprint != null)
                    for (int k = 0; k < p.Length; k++)
                    {
                        var a = p[k];
                        var b = p[(k + 1) % p.Length];
                        if (!InsideOutline(footprint, a.X, a.Z) || !InsideOutline(footprint, (a.X + b.X) / 2, (a.Z + b.Z) / 2))
                        { err.Add($"{rn}: outside the building"); break; }
                    }
            }

            for (int i = 0; i < f.Openings.Count; i++)
            {
                var o = f.Openings[i];
                string on = $"{at}, {o.Kind} {i + 1}";
                if (!OpeningKinds.Contains(o.Kind)) { err.Add($"{on}: unknown kind"); continue; }
                if (!Finite(o.X0, o.Z0, o.X1, o.Z1)) { err.Add($"{on}: bad coordinates"); continue; }
                double len = Math.Sqrt((o.X1 - o.X0) * (o.X1 - o.X0) + (o.Z1 - o.Z0) * (o.Z1 - o.Z0));
                double max = o.Kind == "door" ? 3 : 5;
                if (len < 0.5 || len > max) err.Add($"{on}: width must be 0.5-{max} m");
                if (!f.Rooms.Any(r => OnEdge(r, o))) err.Add($"{on}: not on a room's wall");
            }

            var above = Floors.FirstOrDefault(g => g.Level == f.Level + 1);
            for (int i = 0; i < f.Stairs.Count; i++)
            {
                var s = f.Stairs[i];
                string sn = $"{at}, stair {i + 1}";
                if (!StairDirections.Contains(s.Up)) err.Add($"{sn}: unknown direction");
                if (!Finite(s.X0, s.Z0, s.X1, s.Z1) || s.X0 >= s.X1 || s.Z0 >= s.Z1) { err.Add($"{sn}: bad coordinates"); continue; }
                bool runX = s.Up is "+x" or "-x";
                double lane = runX ? s.Z1 - s.Z0 : s.X1 - s.X0, run = runX ? s.X1 - s.X0 : s.Z1 - s.Z0;
                if (lane < 0.7 || lane > 2.5) err.Add($"{sn}: width must be 0.7-2.5 m");
                if (run < 1.5 || run > 8) err.Add($"{sn}: length must be 1.5-8 m");
                if (above == null) err.Add($"{sn}: no floor above to climb to");
                if (!f.Rooms.Any(r => r.Shape() is { } p && new[] { (s.X0, s.Z0), (s.X1, s.Z0), (s.X1, s.Z1), (s.X0, s.Z1) }
                        .All(c => Poly.Contains(p, c.Item1, c.Item2, 0.02))))
                    err.Add($"{sn}: not inside one room");
            }
        }
        if (err.Count == 0) Reach(err);
        return err;
    }

    /// <summary>
    /// Every room can be walked to from the street, as the game's interior validator demands: through a
    /// door on an outer wall of the ground floor, then doors, arches and stairs.
    /// </summary>
    private void Reach(List<string> err)
    {
        var reached = new HashSet<(int Level, int Room)>();
        var queue = new Queue<(int, int)>();
        void Add(int level, int room) { if (room >= 0 && reached.Add((level, room))) queue.Enqueue((level, room)); }

        var links = new Dictionary<(int, int), List<(int, int)>>();
        void Link((int, int) a, (int, int) b)
        {
            (links.TryGetValue(a, out var la) ? la : links[a] = new()).Add(b);
            (links.TryGetValue(b, out var lb) ? lb : links[b] = new()).Add(a);
        }
        bool front = false;
        foreach (var f in Floors)
        {
            foreach (var o in f.Openings.Where(o => o.Kind is "door" or "arch"))
            {
                var on = Enumerable.Range(0, f.Rooms.Count).Where(i => OnEdge(f.Rooms[i], o)).ToList();
                if (on.Count >= 2) Link((f.Level, on[0]), (f.Level, on[1]));
                else if (on.Count == 1 && o.Kind == "door" && f.Level == 0) { front = true; Add(0, on[0]); }
            }
            var above = Floors.FirstOrDefault(g => g.Level == f.Level + 1);
            for (int i = 0; i < f.Stairs.Count; i++)
            {
                var s = f.Stairs[i];
                var (tx, tz) = s.TopEnd();
                int from = RoomAt(f, (s.X0 + s.X1) / 2, (s.Z0 + s.Z1) / 2), to = above == null ? -1 : RoomAt(above, tx, tz);
                if (to < 0) err.Add($"floor {f.Level}, stair {i + 1}: arrives outside any room of floor {f.Level + 1}");
                else if (from >= 0) Link((f.Level, from), (f.Level + 1, to));
            }
        }
        if (!front) { err.Add("no front door: put a door on an outer wall of the ground floor"); return; }
        while (queue.Count > 0)
        {
            var at = queue.Dequeue();
            if (links.TryGetValue(at, out var next)) foreach (var n in next) Add(n.Item1, n.Item2);
        }
        foreach (var f in Floors)
            for (int i = 0; i < f.Rooms.Count; i++)
                if (!reached.Contains((f.Level, i)))
                    err.Add($"floor {f.Level}, room {i + 1} ({f.Rooms[i].Type}): no way in, add a door or an arch");
    }

    /// <summary>The room of the floor holding the point, -1 for none.</summary>
    public static int RoomAt(HouseFloor f, double x, double z)
    {
        for (int i = 0; i < f.Rooms.Count; i++)
            if (f.Rooms[i].Shape() is { } p && Poly.Contains(p, x, z, 0.01)) return i;
        return -1;
    }

    /// <summary>A short, stable fingerprint of the layout: a stored interior planned from another one is stale.</summary>
    public string Hash() =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(ToJson())))[..12];

    private static bool Finite(params double[] v) => v.All(x => double.IsFinite(x) && Math.Abs(x) <= MaxCoord);

    /// <summary>Whether the opening lies wholly on one wall (edge) of the room, whatever its direction.</summary>
    /// <summary>A LV95 point in this layout's frame: x along, z across, metres.</summary>
    public (double X, double Z) ToLocal(double e, double n) => BuildingOutline.ToLocal(E, N, YawDeg, e, n);

    public static bool OnEdge(HouseRoom r, HouseOpening o) => r.Shape() is { } p && Poly.WallOf(p, o.X0, o.Z0, o.X1, o.Z1) >= 0;

    /// <summary>Inside one of the rings (even-odd), or within <see cref="FootprintSlack"/> of an edge.</summary>
    public static bool InsideOutline(IReadOnlyList<(double X, double Z)[]> rings, double x, double z)
    {
        bool inside = false;
        foreach (var r in rings)
            for (int i = 0, j = r.Length - 1; i < r.Length; j = i++)
            {
                var a = r[i];
                var b = r[j];
                if ((a.Z > z) != (b.Z > z) && x < (b.X - a.X) * (z - a.Z) / (b.Z - a.Z) + a.X) inside = !inside;
                if (Poly.SegDist(x, z, a, b) <= FootprintSlack) return true;
            }
        return inside;
    }
}

/// <summary>Plane polygons for house layouts: (x, z) corners in order, either way round, closed implicitly.</summary>
public static class Poly
{
    public static double Area(IReadOnlyList<(double X, double Z)> p)
    {
        double a = 0;
        for (int i = 0, j = p.Count - 1; i < p.Count; j = i++) a += p[j].X * p[i].Z - p[i].X * p[j].Z;
        return a / 2;
    }

    public static double SegDist(double x, double z, (double X, double Z) a, (double X, double Z) b)
    {
        double dx = b.X - a.X, dz = b.Z - a.Z, l2 = dx * dx + dz * dz;
        double t = l2 == 0 ? 0 : Math.Clamp(((x - a.X) * dx + (z - a.Z) * dz) / l2, 0, 1);
        double px = a.X + t * dx - x, pz = a.Z + t * dz - z;
        return Math.Sqrt(px * px + pz * pz);
    }

    /// <summary>Inside (even-odd), or within <paramref name="eps"/> of a wall.</summary>
    public static bool Contains(IReadOnlyList<(double X, double Z)> p, double x, double z, double eps = 0)
    {
        bool inside = false;
        for (int i = 0, j = p.Count - 1; i < p.Count; j = i++)
        {
            var a = p[i];
            var b = p[j];
            if (eps > 0 && SegDist(x, z, a, b) <= eps) return true;
            if ((a.Z > z) != (b.Z > z) && x < (b.X - a.X) * (z - a.Z) / (b.Z - a.Z) + a.X) inside = !inside;
        }
        return inside;
    }

    public static double ShortestEdge(IReadOnlyList<(double X, double Z)> p)
    {
        double m = double.MaxValue;
        for (int i = 0, j = p.Count - 1; i < p.Count; j = i++)
            m = Math.Min(m, Math.Sqrt((p[i].X - p[j].X) * (p[i].X - p[j].X) + (p[i].Z - p[j].Z) * (p[i].Z - p[j].Z)));
        return m;
    }

    /// <summary>Two walls that are not neighbours touch or cross.</summary>
    public static bool SelfCrossing(IReadOnlyList<(double X, double Z)> p)
    {
        int n = p.Count;
        for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++)
            {
                if (j == i + 1 || (i == 0 && j == n - 1)) continue;
                if (Cross(p[i], p[(i + 1) % n], p[j], p[(j + 1) % n])) return true;
            }
        return false;
    }

    private static bool Cross((double X, double Z) a, (double X, double Z) b, (double X, double Z) c, (double X, double Z) d)
    {
        static double O((double X, double Z) p, (double X, double Z) q, (double X, double Z) r) =>
            (q.X - p.X) * (r.Z - p.Z) - (q.Z - p.Z) * (r.X - p.X);
        double d1 = O(c, d, a), d2 = O(c, d, b), d3 = O(a, b, c), d4 = O(a, b, d);
        if (((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0))) return true;
        // touching: a corner lying on the other wall
        const double eps = 1e-3;
        return SegDist(a.X, a.Z, c, d) < eps || SegDist(b.X, b.Z, c, d) < eps || SegDist(c.X, c.Z, a, b) < eps || SegDist(d.X, d.Z, a, b) < eps;
    }

    /// <summary>
    /// The area two polygons share, sampled on a 10 cm grid (rooms that only share a wall share nothing): exact
    /// enough to tell an overlap from a drawing that is a few centimetres off.
    /// </summary>
    public static double Overlap(IReadOnlyList<(double X, double Z)> a, IReadOnlyList<(double X, double Z)> b)
    {
        double x0 = Math.Max(a.Min(p => p.X), b.Min(p => p.X)), x1 = Math.Min(a.Max(p => p.X), b.Max(p => p.X));
        double z0 = Math.Max(a.Min(p => p.Z), b.Min(p => p.Z)), z1 = Math.Min(a.Max(p => p.Z), b.Max(p => p.Z));
        if (x1 - x0 < 0.05 || z1 - z0 < 0.05) return 0;
        const double step = 0.1, off = 0.0137; // off the 5 cm grid walls are drawn on, so no sample sits on a wall
        int n = 0;
        for (double x = Math.Floor(x0 / step) * step + off; x < x1; x += step)
            for (double z = Math.Floor(z0 / step) * step + off; z < z1; z += step)
                if (Contains(a, x, z) && Contains(b, x, z)) n++;
        return n * step * step;
    }

    /// <summary>The index of the wall (edge i to i+1) the segment lies on, within <see cref="HouseLayout.OnWall"/>; -1 for none.</summary>
    public static int WallOf(IReadOnlyList<(double X, double Z)> p, double x0, double z0, double x1, double z1)
    {
        const double eps = HouseLayout.OnWall;
        for (int i = 0; i < p.Count; i++)
        {
            var a = p[i];
            var b = p[(i + 1) % p.Count];
            double dx = b.X - a.X, dz = b.Z - a.Z, len = Math.Sqrt(dx * dx + dz * dz);
            if (len < 1e-6) continue;
            double ux = dx / len, uz = dz / len;
            bool On(double x, double z)
            {
                double t = (x - a.X) * ux + (z - a.Z) * uz, d = Math.Abs(-(x - a.X) * uz + (z - a.Z) * ux);
                return d <= eps && t >= -eps && t <= len + eps;
            }
            if (On(x0, z0) && On(x1, z1)) return i;
        }
        return -1;
    }
}

public sealed class HouseFloor
{
    /// <summary>0 the ground floor, 1 the one above, -1 the first cellar.</summary>
    public int Level { get; set; }
    public List<HouseRoom> Rooms { get; set; } = new();
    public List<HouseOpening> Openings { get; set; } = new();
    public List<HouseStair> Stairs { get; set; } = new();
}

/// <summary>A room: its corners in order (x, z), either way round; its edges are its walls.</summary>
public sealed class HouseRoom
{
    public List<double[]> Points { get; set; } = new();
    public string Type { get; set; } = "Living";

    /// <summary>A rectangle room, for code and tests.</summary>
    public static HouseRoom Rect(double x0, double z0, double x1, double z1, string type) =>
        new() { Type = type, Points = [[x0, z0], [x1, z0], [x1, z1], [x0, z1]] };

    /// <summary>The corners as points, or null when they are not 3 to <see cref="HouseLayout.MaxCorners"/> finite pairs in range.</summary>
    public (double X, double Z)[]? Shape()
    {
        if (Points.Count < 3 || Points.Count > HouseLayout.MaxCorners) return null;
        var p = new (double X, double Z)[Points.Count];
        for (int i = 0; i < p.Length; i++)
        {
            var q = Points[i];
            if (q is not { Length: 2 } || !double.IsFinite(q[0]) || !double.IsFinite(q[1])
                || Math.Abs(q[0]) > HouseLayout.MaxCoord || Math.Abs(q[1]) > HouseLayout.MaxCoord) return null;
            p[i] = (q[0], q[1]);
        }
        return p;
    }
}

/// <summary>A door, window or open arch: a segment on a room's wall, in any direction.</summary>
public sealed class HouseOpening
{
    public string Kind { get; set; } = "door";
    public double X0 { get; set; }
    public double Z0 { get; set; }
    public double X1 { get; set; }
    public double Z1 { get; set; }
}

/// <summary>A straight stair to the next floor up: its rectangle and the way it climbs.</summary>
public sealed class HouseStair
{
    public double X0 { get; set; }
    public double Z0 { get; set; }
    public double X1 { get; set; }
    public double Z1 { get; set; }
    public string Up { get; set; } = "+z";

    /// <summary>Where it arrives on the floor above: the middle of its top end, a little inside.</summary>
    public (double X, double Z) TopEnd()
    {
        double cx = (X0 + X1) / 2, cz = (Z0 + Z1) / 2;
        return Up switch
        {
            "+x" => (X1 - 0.1, cz),
            "-x" => (X0 + 0.1, cz),
            "-z" => (cx, Z0 + 0.1),
            _ => (cx, Z1 - 0.1),
        };
    }
}

/// <summary>
/// The layouts the game uses, in this order: a custom interior (<c>assets/custom_interiors/&lt;egid&gt;.json</c>, #2486,
/// one <see cref="HouseLayout"/> per building, the extra room types allowed), then an approved one (#1186,
/// <c>house-layouts.json</c>, written by the layout service on every approval or withdrawal, read by whoever plans
/// interiors: the server, an offline game too), then none: the generated interior. Both are re-read when they change,
/// checked at most every few seconds, so an edit or an approval reaches the buildings planned from then on.
/// </summary>
public static class HouseLayouts
{
    private sealed record Custom(HouseLayout? Layout, string Hash, string? Text, long At);

    /// <summary>
    /// The version of the furnishing rules a custom interior is dressed by (<c>InteriorGenerator.Harmony</c>, #2486): part of
    /// its hash, so a change to the rules (bump this) makes the stored plans of every custom interior stale. Generated and
    /// approved layouts do not carry it.
    /// </summary>
    public const int FurnishingRules = 1;

    /// <summary>The hash a custom layout is stored under: its own fingerprint and the furnishing rules' version.</summary>
    private static string CustomHash(HouseLayout l) => $"{l.Hash()}.f{FurnishingRules}";

    /// <summary>The version of the furnishing rules a stored plan's <c>House</c> hash carries, 0 for a generated or approved layout.</summary>
    public static int RulesOf(string? planHash) =>
        planHash != null && planHash.LastIndexOf(".f", StringComparison.Ordinal) is var i and > 0 && int.TryParse(planHash.AsSpan(i + 2), out int v) ? v : 0;

    /// <summary>The hash a plan made from <paramref name="h"/> stores as its <c>House</c>: the custom one when this layout is a custom interior.</summary>
    public static string PlanHash(HouseLayout h)
    {
        lock (Gate) return _custom.TryGetValue(h.Egid, out var c) && c.Layout != null && (ReferenceEquals(c.Layout, h) || c.Layout.Hash() == h.Hash()) ? c.Hash : h.Hash();
    }

    private static readonly object Gate = new();
    private static Dictionary<uint, (HouseLayout Layout, string Hash)> _byEgid = new();
    private static string? _path;
    private static DateTime _stamp;
    // null: not looked at yet (long.MinValue overflowed in the age test below, and the file was never read)
    private static long? _checked;
    // custom interiors are opened by name on lookup, misses included, so a packed build needs no folder listing
    private static string? _customDir;
    private static Dictionary<uint, Custom> _custom = new();
    private static bool _customFixed;
    // a layout the planner could not use (a church, a failed fit): its hash, so a plan made without it still matches
    private static readonly Dictionary<uint, string> _unused = new();

    /// <summary>How long a look at a file holds before the next one, in ms (tests: 0).</summary>
    public static long RecheckMs { get; set; } = 5000;

    /// <summary>Problems worth a line in the log (a bad file); the game points it at its own logger.</summary>
    public static Action<string>? Warn { get; set; }

    /// <summary>The file to read; null for none.</summary>
    public static string? Path
    {
        get => _path;
        set { lock (Gate) { _path = value; _stamp = default; _checked = null; _byEgid = new(); _unused.Clear(); } }
    }

    /// <summary>The folder of custom interiors (<c>&lt;egid&gt;.json</c> each); null for none. The game sets <c>res://assets/custom_interiors</c>.</summary>
    public static string? CustomDir
    {
        get => _customDir;
        set { lock (Gate) { _customDir = value; _custom = new(); _customFixed = false; _unused.Clear(); } }
    }

    /// <summary>Opens a custom interior's file: its text, null when there is none. The game's reads a <c>res://</c> path, which a pack holds.</summary>
    public static Func<string, string?> Read { get; set; } = p => File.Exists(p) ? File.ReadAllText(p) : null;

    /// <summary>The layout to plan a building from, or null: the custom one first, else the approved one.</summary>
    public static HouseLayout? For(uint egid)
    {
        if (egid == 0) return null;
        lock (Gate) return Pick(egid)?.Layout;
    }

    /// <summary>The fingerprint of the layout <see cref="For"/> gives, "" when there is none (or the planner could not use it).</summary>
    public static string HashFor(uint egid)
    {
        if (egid == 0) return "";
        lock (Gate)
        {
            var hash = Pick(egid)?.Hash ?? "";
            return _unused.TryGetValue(egid, out var u) && u == hash ? "" : hash;
        }
    }

    /// <summary>
    /// Whether a stored plan's <paramref name="planHash"/> (its <c>House</c>) is current for this EGID: the layout's hash, or
    /// none when the planner recorded the layout as <see cref="Unused"/>. Several solids can carry one EGID, so a layout
    /// that fits one and not another must keep the first one's plan current (<see cref="HashFor"/> alone says "" after the other's miss).
    /// </summary>
    public static bool Current(uint egid, string? planHash)
    {
        planHash ??= "";
        if (egid == 0) return planHash == "";
        lock (Gate)
        {
            var hash = Pick(egid)?.Hash ?? "";
            return planHash == hash || planHash == "" && _unused.TryGetValue(egid, out var u) && u == hash;
        }
    }

    /// <summary>
    /// The planner did not use this building's layout (a church or a site office, a layout that does not fit): a plan
    /// made without it is the current one, not stale. True the first time, for the log; forgotten when the layout changes.
    /// </summary>
    public static bool Unused(uint egid)
    {
        if (egid == 0) return false;
        lock (Gate)
        {
            var hash = Pick(egid)?.Hash;
            if (hash == null || _unused.TryGetValue(egid, out var u) && u == hash) return false;
            _unused[egid] = hash;
            return true;
        }
    }

    private static readonly HashSet<string> _unhoused = new();

    /// <summary>The approved layouts <paramref name="lost"/> says have no building of their own, each version once, for the log.</summary>
    public static List<HouseLayout> Unhoused(Func<HouseLayout, bool> lost)
    {
        lock (Gate)
        {
            Refresh();
            if (_byEgid.Count == 0) return [];
            return _byEgid.Values.Where(v => lost(v.Layout) && _unhoused.Add($"{v.Layout.Egid} {v.Hash}")).Select(v => v.Layout).ToList();
        }
    }

    /// <summary>Uses these layouts instead of a file (checks and tests).</summary>
    public static void Set(IEnumerable<HouseLayout> layouts)
    {
        lock (Gate)
        {
            _path = null;
            _unused.Clear();
            _byEgid = layouts.ToDictionary(l => l.Egid, l => (l, l.Hash()));
        }
    }

    /// <summary>Uses these as the custom interiors instead of a folder (checks and tests).</summary>
    public static void SetCustom(IEnumerable<HouseLayout> layouts)
    {
        lock (Gate)
        {
            _customDir = null;
            _customFixed = true;
            _unused.Clear();
            _custom = layouts.ToDictionary(l => l.Egid, l => new Custom(l, CustomHash(l), null, 0));
        }
    }

    /// <summary>The layouts of an export file's text, by EGID; a layout that breaks the rules is left out.</summary>
    public static Dictionary<uint, HouseLayout> Parse(string json, Action<string>? warn = null)
    {
        var all = new Dictionary<uint, HouseLayout>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("layouts", out var list)) return all;
        foreach (var e in list.EnumerateArray())
        {
            var l = e.Deserialize(TerrainJson.Info<HouseLayout>(HouseLayout.GeneratedJson));
            if (l == null) continue;
            var problems = l.Validate(null);
            if (problems.Count > 0) { warn?.Invoke($"house layout {l.Egid}: {problems[0]}"); continue; }
            all[l.Egid] = l;
        }
        return all;
    }

    /// <summary>
    /// One custom interior's text, checked by the custom rules; null, with the reason to <paramref name="warn"/>, when it
    /// is not JSON, breaks a rule or is for another building than <paramref name="egid"/> (0: any, for a check).
    /// </summary>
    public static HouseLayout? ParseCustom(string text, uint egid, string what, Action<string>? warn = null)
    {
        try
        {
            var l = HouseLayout.FromJson(text);
            if (l == null) { warn?.Invoke($"custom interior {what}: empty"); return null; }
            if (egid != 0 && l.Egid != egid) { warn?.Invoke($"custom interior {what}: holds EGID {l.Egid}, ignored"); return null; }
            var problems = l.Validate(null, custom: true);
            if (problems.Count > 0) { warn?.Invoke($"custom interior {what}: {problems[0]}, ignored"); return null; }
            return l;
        }
        catch (JsonException ex)
        {
            warn?.Invoke($"custom interior {what}: {ex.Message}, ignored");
            return null;
        }
    }

    /// <summary>Whether the game's own files hold a drawing of this building: known to every peer alike, unlike an approved layout, which only the server has.</summary>
    public static bool HasCustom(uint egid)
    {
        if (egid == 0) return false;
        lock (Gate) return CustomOf(egid)?.Layout != null;
    }

    private static (HouseLayout Layout, string Hash)? Pick(uint egid)
    {
        if (CustomOf(egid) is { Layout: { } c } e) return (c, e.Hash);
        Refresh();
        return _byEgid.TryGetValue(egid, out var a) ? a : null;
    }

    private static Custom? CustomOf(uint egid)
    {
        if (_customFixed) return _custom.GetValueOrDefault(egid);
        if (_customDir == null) return null;
        long now = Environment.TickCount64;
        _custom.TryGetValue(egid, out var old);
        if (old != null && now - old.At < RecheckMs) return old;
        string? text = null;
        string path = $"{_customDir.TrimEnd('/', '\\')}/{egid}.json";
        try { text = Read(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Warn?.Invoke($"custom interior {path}: {ex.Message}"); }
        // the same text as the last look: the same answer, and no second warning for a bad file
        if (old != null && old.Text == text) return _custom[egid] = old with { At = now };
        var layout = text == null ? null : ParseCustom(text, egid, path, Warn);
        return _custom[egid] = new Custom(layout, layout == null ? "" : CustomHash(layout), text, now);
    }

    private static void Refresh()
    {
        if (_path == null || Environment.TickCount64 - _checked < RecheckMs) return;
        _checked = Environment.TickCount64;
        try
        {
            var stamp = File.Exists(_path) ? File.GetLastWriteTimeUtc(_path) : default;
            if (stamp == _stamp) return;
            _stamp = stamp;
            _byEgid = stamp == default ? new()
                : Parse(File.ReadAllText(_path), Warn).ToDictionary(kv => kv.Key, kv => (kv.Value, kv.Value.Hash()));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Warn?.Invoke($"house layouts {_path}: {ex.Message}");
        }
    }
}
