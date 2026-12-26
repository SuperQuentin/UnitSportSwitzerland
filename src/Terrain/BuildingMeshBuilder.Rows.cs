using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

public static partial class BuildingMeshBuilder
{
    /// <summary>
    /// A row of houses drawn as one solid (#2711, S40; <c>docs/notes/terrain/house-rows.md</c>): its street walls cut into one
    /// stretch per house (<see cref="HouseRowRule.Stretches"/>), each house its own wall colour, its own shutters (the
    /// shader's per-house seed in <see cref="RowHouseFlag"/>) and its own whole window columns; a downpipe at each cut on High.
    /// The solid, its roof, its doors and its collision stay as they are.
    /// </summary>
    private sealed class RowPlan
    {
        public required HouseRowRule.House[] Houses;
        /// <summary>Each house's wall colour (linear, the solid's alpha), its column pitch factor and its shutter seed.</summary>
        public required (Color Wall, float Pitch, float Shutter)[] Looks;
        /// <summary>The stretches of each split wall run, by its frame (tangent x, tangent z, start); a run left whole is absent.</summary>
        public readonly Dictionary<(float, float, float), List<HouseRowRule.Stretch>> Runs = new();
    }

    /// <summary>
    /// UV2.y of a row house's plain wall: -0.05 to -0.45 by its shutter seed (0..1). The shader reads it as a plain wall
    /// (the range lies between a footing's -1 and a plain wall's 0) and takes its shutters' yes or no and paint from it.
    /// </summary>
    public static float RowHouseFlag(float seed) => -0.05f - 0.4f * Math.Clamp(seed, 0f, 0.999f);

    /// <summary>The column pitch factors a row's houses draw from, around the plain <see cref="WindowSpacing"/>.</summary>
    private static readonly float[] RowPitches = [0.88f, 0.95f, 1f, 1.08f, 1.18f];

    /// <summary>A building kind for a register class (GKLAS) of a row house, for its colour; the solid's own when unknown.</summary>
    internal static BuildingKind RowKind(ushort cls, BuildingKind solid) => cls switch
    {
        1110 => BuildingKind.House,
        >= 1121 and <= 1130 => BuildingKind.Apartment,
        >= 1211 and < 1300 => BuildingKind.Commercial,
        _ => solid is BuildingKind.House or BuildingKind.Apartment or BuildingKind.Commercial or BuildingKind.Civic ? solid : BuildingKind.Apartment,
    };

    /// <summary>A row house's own seed: its solid's place seed (<see cref="BuildingPlace"/>, the same flat and on earth) and its EGID.</summary>
    internal static uint RowSeed(uint placeSeed, uint egid)
    {
        uint h = placeSeed ^ (egid * 0x9E3779B1u);
        h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
        return h;
    }

    private static float Unit(uint h, int salt)
    {
        uint x = h ^ (uint)salt * 0x85EBCA6Bu;
        x ^= x >> 13; x *= 0xC2B2AE35u; x ^= x >> 16;
        return (x & 0xFFFFFF) / (float)0x1000000;
    }

    /// <summary>
    /// The plan of row solid <paramref name="bi"/>: each house's look, and the stretches of each wall run its houses' doors
    /// are on (<see cref="HouseRowRule.Along"/>). Null when no run carries a door: the solid keeps its one look.
    /// </summary>
    private static RowPlan? PlanRow(BuildingTile tile, int bi, Building b, HouseRowRule.House[] houses, List<WallRun> runs,
        float spireFrom, BuildingKind kind, string townCanton, Color solidWall)
    {
        uint place = BuildingPlace.Of(tile, bi).Seed;
        var settlement = RegionalLooks.PlaceOf(tile, b);
        var looks = new (Color, float, float)[houses.Length];
        for (int h = 0; h < houses.Length; h++)
        {
            var house = houses[h];
            uint seed = RowSeed(place, house.Egid);
            var hk = RowKind(house.Class, kind);
            ushort year = EntranceYear.Known(house.Year) ? (ushort)Math.Clamp(EntranceYear.Middle(house.Year), 1, 2100) : b.YearBuilt;
            var c = townCanton.Length > 0 ? FacadeColours.Of(townCanton, settlement, hk, year, seed) : null;
            var wall = c ?? Jitter(WallColor(hk, year), seed);
            var lin = wall.SrgbToLinear();
            lin.A = solidWall.A;
            looks[h] = (lin, RowPitches[(int)(Unit(seed, 3) * RowPitches.Length) % RowPitches.Length], Unit(seed, 4));
        }
        var plan = new RowPlan { Houses = houses, Looks = looks };
        foreach (var (key, (_, stretches)) in RowRuns(b, houses, runs, spireFrom)) plan.Runs[key] = stretches;
        return plan.Runs.Count > 0 ? plan : null;
    }

    /// <summary>
    /// The split wall runs of a row solid, by frame (tangent x, tangent z, start): its plane's offset along the outward axis
    /// (the tangent turned a quarter) and its stretches. A run with windows and at least one of the houses' doors within
    /// <see cref="HouseRowRule.DoorReachM"/> of it; the others stay the solid's. One function for the mesh and the doors.
    /// </summary>
    private static Dictionary<(float, float, float), (float Plane, List<HouseRowRule.Stretch> Stretches)> RowRuns(Building b,
        HouseRowRule.House[] houses, List<WallRun> runs, float spireFrom)
    {
        var split = new Dictionary<(float, float, float), (float, List<HouseRowRule.Stretch>)>();
        var doors = new List<(float U, int House)>();
        var read = new HashSet<(float, float, float)>();
        for (int t = 0; t < b.TriangleCount && t < runs.Count; t++)
        {
            var run = runs[t];
            if (run.Scale == 0f) continue;
            var key = (run.Tangent.X, run.Tangent.Z, run.Start);
            if (!read.Add(key)) continue;
            var (a, c, d) = b.Tri(t);
            if (IsRoof(a, c, d, spireFrom)) continue;
            // the run's line on its plane: the outward axis is its tangent turned a quarter (as WallRuns turns it)
            float ox = run.Tangent.Z, oz = -run.Tangent.X, off = a.X * ox + a.Z * oz;
            float ax = run.Tangent.X * run.Start + ox * off, az = run.Tangent.Z * run.Start + oz * off;
            float bx = ax + run.Tangent.X * run.Length, bz = az + run.Tangent.Z * run.Length;
            doors.Clear();
            for (int h = 0; h < houses.Length; h++)
                foreach (var (x, z) in houses[h].Doors)
                    if (HouseRowRule.Along(ax, az, bx, bz, x, z) is { } u) doors.Add((u, h));
            // neighbours of one design share their stretch (a block of stairwells built at once)
            if (doors.Count > 0) split[key] = (off, HouseRowRule.JoinDesigns(HouseRowRule.Stretches(run.Length, doors, WindowSpacing / run.Scale), houses));
        }
        return split;
    }

    /// <summary>
    /// Where two houses of a row solid meet on its street walls (#2711), as the mesh cuts them: the wall's horizontal
    /// tangent and its plane's offset along the outward axis (tangent.Y, -tangent.X), the joint's place along the tangent
    /// (metres, the same frame as the tile), and the EGIDs either side. For anything placed on the facade that must not
    /// cross a joint (a shop front, #2718). <paramref name="houses"/> is the solid's <see cref="HouseRows.For"/> entry.
    /// </summary>
    public readonly record struct HouseJoint(Vector2 Tangent, float Plane, float At, uint Before, uint After);

    /// <inheritdoc cref="HouseJoint"/>
    public static List<HouseJoint> HouseJoints(Building b, HouseRowRule.House[] houses)
    {
        var joints = new List<HouseJoint>();
        var runs = new List<WallRun>(b.TriangleCount);
        WallRuns(b, float.MaxValue, runs);
        foreach (var ((tx, tz, start), (plane, stretches)) in RowRuns(b, houses, runs, float.MaxValue))
            for (int s = 1; s < stretches.Count; s++)
                joints.Add(new HouseJoint(new Vector2(tx, tz), plane, start + stretches[s].U0,
                    stretches[s - 1].House >= 0 ? houses[stretches[s - 1].House].Egid : 0,
                    stretches[s].House >= 0 ? houses[stretches[s].House].Egid : 0));
        return joints;
    }

    // a kind colour a little lighter or darker and warmer or cooler by the house, so two of one kind part at their seam
    private static Color Jitter(Color c, uint seed)
    {
        float l = 0.9f + 0.16f * Unit(seed, 1), w = (Unit(seed, 2) - 0.5f) * 0.08f;
        return new Color(Mathf.Clamp(c.R * l * (1f + w), 0f, 1f), Mathf.Clamp(c.G * l, 0f, 1f), Mathf.Clamp(c.B * l * (1f - w), 0f, 1f), c.A);
    }

    /// <summary>Scratch polygons for <see cref="AppendRowPieces"/>; a build runs on one thread.</summary>
    [ThreadStatic] private static Vector3[]? _clipA, _clipB;

    /// <summary>
    /// Wall triangle (a, c, d) of a split run, cut at its stretches' ends: each piece in its house's colour, its u from
    /// its own stretch's start over whole columns of the house's pitch, its plain flag the house's shutter seed. The
    /// arrays grow as needed (the caller trims them). Returns false when the run is not split here.
    /// </summary>
    private static bool AppendRowPieces(RowPlan plan, WallRun run, Vector3 a, Vector3 c, Vector3 d, float baseY, float storey,
        Vector2 uv2, Color solidWall, Func<float, float> dressOf, int reserve,
        ref Vector3[] vertices, ref Color[] colors, ref Vector2[] uvs, ref Vector2[] uv2s, ref float[] frames, ref int v)
    {
        if (!plan.Runs.TryGetValue((run.Tangent.X, run.Tangent.Z, run.Start), out var stretches)) return false;
        float tx = run.Tangent.X, tz = run.Tangent.Z;
        float U(Vector3 p) => p.X * tx + p.Z * tz - run.Start;
        float lo = Mathf.Min(U(a), Mathf.Min(U(c), U(d))), hi = Mathf.Max(U(a), Mathf.Max(U(c), U(d)));
        _clipA ??= new Vector3[8];
        _clipB ??= new Vector3[8];
        foreach (var s in stretches)
        {
            // the run's own ends are not cut: a triangle reaching a hair past them keeps that sliver
            bool cutBelow = s.U0 > 1e-4f && s.U0 > lo, cutAbove = s.U1 < run.Length - 1e-4f && s.U1 < hi;
            if (cutBelow && s.U0 >= hi - 1e-4f || cutAbove && s.U1 <= lo + 1e-4f) continue;
            Vector3[] poly = _clipA, spare = _clipB;
            poly[0] = a; poly[1] = c; poly[2] = d;
            int n = 3;
            if (cutBelow) { n = ClipU(poly, n, spare, tx, tz, run.Start + s.U0, keepAbove: true); (poly, spare) = (spare, poly); }
            if (n >= 3 && cutAbove) { n = ClipU(poly, n, spare, tx, tz, run.Start + s.U1, keepAbove: false); (poly, spare) = (spare, poly); }
            if (n < 3) continue;
            float len = s.U1 - s.U0;
            Color color;
            float scale, flag = uv2.Y;
            if (s.House >= 0)
            {
                var look = plan.Looks[s.House];
                color = look.Wall;
                int columns = Math.Max(1, Mathf.RoundToInt(len / (WindowSpacing * look.Pitch)));
                scale = columns * WindowSpacing / len;
                if (uv2.Y == 0f) flag = RowHouseFlag(look.Shutter);
            }
            else
            {
                color = solidWall;
                int columns = Math.Max(1, Mathf.RoundToInt(len / WindowSpacing));
                scale = columns * WindowSpacing / len;
            }
            float dressed = dressOf(len * scale);
            int need = v + (n - 2) * 3 + reserve;
            if (need > vertices.Length)
            {
                int size = Math.Max(need, vertices.Length + vertices.Length / 4 + 64);
                Array.Resize(ref vertices, size); Array.Resize(ref colors, size); Array.Resize(ref uvs, size);
                Array.Resize(ref uv2s, size); Array.Resize(ref frames, size * 4);
            }
            for (int k = 1; k + 1 < n; k++)
            {
                for (int j = 0; j < 3; j++)
                {
                    var p = j == 0 ? poly[0] : j == 1 ? poly[k] : poly[k + 1];
                    int f = v * 4;
                    frames[f] = tx; frames[f + 1] = tz; frames[f + 2] = storey; frames[f + 3] = dressed;
                    vertices[v] = p; colors[v] = color;
                    uvs[v] = new Vector2((U(p) - s.U0) * scale, (p.Y - baseY) / storey);
                    uv2s[v++] = new Vector2(uv2.X, flag);
                }
            }
        }
        return true;
    }

    // Sutherland-Hodgman against the vertical plane u = at (u along (tx, tz)): keeps u >= at or u <= at
    private static int ClipU(Vector3[] src, int n, Vector3[] dst, float tx, float tz, float at, bool keepAbove)
    {
        int m = 0;
        for (int i = 0; i < n; i++)
        {
            var p = src[i];
            var q = src[(i + 1) % n];
            float up = p.X * tx + p.Z * tz - at, uq = q.X * tx + q.Z * tz - at;
            if (!keepAbove) { up = -up; uq = -uq; }
            bool pin = up >= 0f, qin = uq >= 0f;
            if (pin && m < dst.Length) dst[m++] = p;
            if (pin != qin && m < dst.Length) dst[m++] = p + (q - p) * (up / (up - uq));
        }
        return m;
    }

    /// <summary>The wall runs with a row's split ones blanked (scale 0), for the balcony planner.</summary>
    private static List<WallRun> RowFree(List<WallRun> runs, RowPlan plan)
    {
        var free = new List<WallRun>(runs.Count);
        foreach (var r in runs) free.Add(plan.Runs.ContainsKey((r.Tangent.X, r.Tangent.Z, r.Start)) ? r with { Scale = 0f } : r);
        return free;
    }

    /// <summary>
    /// High: a zinc downpipe at each cut of a split run, from the foot to the run's top or the eave, 7 cm out from the wall
    /// (8 triangles a cut). Where two houses meet, it is the joint the eye reads first.
    /// </summary>
    private static void AppendRowJoints(RowPlan plan, Building b, List<WallRun> runs, float spireFrom, float eave, FacadeSink sink)
    {
        var zinc = new Color(0.47f, 0.49f, 0.50f).SrgbToLinear();
        var seen = new HashSet<(float, float, float)>();
        for (int t = 0; t < b.TriangleCount && t < runs.Count; t++)
        {
            var run = runs[t];
            var key = (run.Tangent.X, run.Tangent.Z, run.Start);
            if (!plan.Runs.TryGetValue(key, out var stretches) || !seen.Add(key)) continue;
            var (a, _, _) = b.Tri(t);
            float ox = run.Tangent.Z, oz = -run.Tangent.X, off = a.X * ox + a.Z * oz + 0.07f;
            float top = Mathf.Min(run.Top, eave) - 0.15f;
            if (top < b.MinY + 2f) continue;
            for (int s = 1; s < stretches.Count; s++)
            {
                float u = run.Start + stretches[s].U0;
                var at = new Vector3(run.Tangent.X * u + ox * off, 0f, run.Tangent.Z * u + oz * off);
                Prism(sink, at, 4, 0.05f * 1.41421356f, b.MinY - 0.1f, top, zinc, top: false, bottom: false);
            }
        }
    }
}
