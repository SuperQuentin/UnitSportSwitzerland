using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// A slope building's dressed base (#2777): where the ground falls <see cref="StoreyFoot.DressFrom"/> or more
/// under its floor, the wall under the floor and its footing pieces are drawn in the wall's own material with a ledge and a
/// few cellar openings, not as a blank band.
/// </summary>
public static partial class BuildingMeshBuilder
{
    /// <summary>
    /// UV2.y of a wall run over a dressed base (<see cref="DressFoot"/>): under the floor the shader draws it in the wall's own
    /// material. Between the semi-basement's flag with its blunt ends (0.05 to 0.065) and the blind ground storey's (0.25);
    /// every other test in the shader reads it as plain.
    /// </summary>
    public const float DressedFootFlag = 0.075f;

    /// <summary><c>--no-storeyfoot</c>: no dressed base, as before #2777 (the audit's, bench's and shots' "before").</summary>
    public static bool StoreyFootOff { get; internal set; } = Core.CmdArgs.Has("--no-storeyfoot");

    /// <summary>A semi-basement wall's flag (#2423), with its blunt ends' steps: 0.05 to 0.065.</summary>
    private static bool Semi(float flag) => flag > 0.025f && flag < 0.07f;

    /// <summary><c>--no-carry</c>: a dressed base without the storeys carried down through it (#3077's look, the shots' middle side).</summary>
    public static bool CarryOff { get; internal set; } = Core.CmdArgs.Has("--no-carry");

    /// <summary>
    /// Whether a plain solid's base is dressed (<see cref="StoreyFoot.Dressed"/>): outside a town, the ground
    /// <see cref="StoreyFoot.DressFrom"/> under its floor along some wall run. A town keeps #2423's plinth, and a solid with
    /// semi-basement windows (<paramref name="semiBasements"/>) keeps them: no walk of its feet.
    /// </summary>
    private static bool DressFoot(BuildingTile tile, Building b, float spireFrom, List<WallRun> runs, ChunkGrid ground, bool semiBasements)
    {
        if (StoreyFootOff || semiBasements || TownBlocks.Town(RegionalLooks.PlaceOf(tile, b))) return false;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var drops = RunDrops(tile, b, spireFrom, runs, ground, b.FloorY);
        float deepest = 0f;
        if (drops != null) foreach (var d in drops.Values) deepest = Mathf.Max(deepest, d.Max);
        FootTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        return StoreyFoot.Dressed(town: false, deepest);
    }

    /// <summary>
    /// A dressed footing's separate pieces' colour, as the solid's own wall has it (so the storeys they carry down are the
    /// wall's, #2777): a town's render by region and era, a regional look's colour and its code in the alpha, else the kind's
    /// colour; and whether their base is stone (under a look).
    /// </summary>
    private static (Color Wall, bool Stone) FootingLook(BuildingTile tile, Building b, int bi, BuildingKind kind, BuildingType type)
    {
        string canton = BuildingPlace.Canton(tile, bi);
        var wall = (TownWall(tile, b, kind, type, canton) ?? WallColor(kind, b.YearBuilt, type)).SrgbToLinear();
        if (StreetDressOff || canton.Length == 0) return (wall, false);
        uint seed = BuildingPlace.Seed(tile, bi);
        var look = RegionalLooks.Pick(canton, BuildingPlace.Of(tile, bi).Altitude, RegionalLooks.PlaceOf(tile, b), b, StyleRoofPitched(b),
            seed, out _, BuildingPlace.Engadin(tile, bi), tile, bi);
        if (look == RegionalLook.None) return (wall, false);
        wall = ApplyAge(RegionalLooks.Wall(look, seed), b.YearBuilt).SrgbToLinear();
        wall.A = RegionalLooks.Alpha(look);
        return (wall, true);
    }

    /// <summary>
    /// A dressed base's flag on a footing piece whose base is stone though its colour carries no stone look (#2777): a dressed
    /// town block's, or a look the wall dress channel carries; the shader draws its base in stone, its carried storeys plain.
    /// </summary>
    public const float DressedStoneFlag = 0.078f;

    /// <summary>
    /// Stopwatch ticks spent walking wall feet (#2777), for <c>--storeyfootbench</c>: the change's own
    /// share of a build, which a busy machine's noise does not hide. One thread's builds at a time in the bench.
    /// </summary>
    internal static long FootTicks;

    /// <summary>For <c>--storeyfootbench</c>: ticks of the footings' pass, and of each building's pass in Build (null: not timed).</summary>
    internal static long FootingTicks;
    internal static long[]? BenchTicks;

    /// <summary><c>--no-walked-line</c>: the ground line on the bare terrain, as before #3238 (the shots' before side).</summary>
    public static bool WalkedLineOff { get; internal set; } = Core.CmdArgs.Has("--no-walked-line");

    /// <summary>
    /// The ground a wall's ground line is measured on (#2777): the drawn terrain, and where a road, its pavements or a sidewalk
    /// corner are blended into it, higher or lower, the walked surface (<see cref="FloorLift.Walk"/>, #3238). Lausanne's
    /// streets stand up to 2 m over the terrain grid a metre out from a wall, and a semi-basement window ended under the
    /// pavement. Off a road, or without a stride-1 grid and the tile's roads, it is the terrain alone, as before. Its cache
    /// holds the corners asked for, a solid's at a time.
    /// </summary>
    internal sealed class GroundLine
    {
        public readonly ChunkGrid Ground;
        public readonly FloorLift.Walk? Walk;
        public readonly Dictionary<(int, int), (float Terrain, float Walked)> Cache = new();

        public GroundLine(ChunkGrid ground, RoadTile? roads)
        {
            Ground = ground;
            Walk = roads != null && ground.Stride == 1 && !WalkedLineOff && !FloorLift.Off
                ? new FloorLift.Walk(ground, TerrainMeshBuilder.SharedRoadBlend(roads)) : null;
        }

        /// <summary>The ground at a tile-local point: the terrain, and on a road's blend the walked surface instead.</summary>
        public (float Terrain, float Walked) At(BuildingTile tile, float x, float z)
        {
            float g = GroundAt(tile, Ground, x, z), walked = g;
            // on the blended mesh's own triangles, as drawn: bilinear differs by tenths of a metre on a road's cut. Lower too:
            // where a street runs in a cut beside the wall the ground drawn is the street, and the bare terrain over it is not
            // drawn (it left out 40 of 76 windows the walked line took from clear walls on three Geneva tiles)
            if (Walk != null && Walk.OnRoad(x, z) && Walk.Surface(x, z) is var w && !float.IsNaN(w)) walked = w;
            return (g, walked);
        }
    }

    /// <summary>
    /// Metres the ground lies under <paramref name="b"/>'s floor a metre out from wall point <paramref name="p"/>, along the
    /// outward axis of its run (<paramref name="tangent"/> turned a quarter, as <see cref="RunDrops"/>): what a dressed base
    /// carries down there (#2777), the walked surface where it is higher (#3238). The wall and its footing pieces ask it at the
    /// same corners, so they agree.
    /// </summary>
    private static float DropOut(BuildingTile tile, GroundLine line, Building b, Vector3 p, Vector3 tangent, bool walked = true)
    {
        float x = p.X + tangent.Z, z = p.Z - tangent.X;
        var key = (Mathf.RoundToInt(x * 100f), Mathf.RoundToInt(z * 100f));
        if (!line.Cache.TryGetValue(key, out var g)) line.Cache[key] = g = line.At(tile, x, z);
        return b.FloorY - (walked ? g.Walked : g.Terrain);
    }

    /// <summary>
    /// Metres between the ground line's samples along a wall (#3238): about half a window's width. 1.2 m left 78 windows
    /// in the region with a bump between two samples over their sill.
    /// </summary>
    internal const float SpanStep = 0.6f;

    /// <summary>How far past a wall triangle's ends along its run its line is kept clear of the ground, m: a window's width.</summary>
    internal const float SpanReach = 1.2f;

    /// <summary>What the straight line between a wall's corners may lie under the ground before it is raised, m.</summary>
    internal const float SpanSlack = 0.05f;

    /// <summary>
    /// The ground line along one wall triangle, as its vertices carry it and the shader draws it: straight between the
    /// triangle's two ends along its run (<paramref name="tangent"/>), at u0 and u1 on it. A road's camber or a pavement
    /// between two corners stands over that straight line and covered the windows there (#3238: 3,958 semi-basement
    /// windows); where it does by over <see cref="SpanSlack"/> at any of the samples every <see cref="SpanStep"/>, the line is
    /// raised to the lowest that clears them all, keeping one end where it can. The wall and its footing pieces ask the same
    /// triangle, so they agree. Where the walked ground reaches no window's lower edge under the line as it was before
    /// (the terrain's, straight between the corners), that line is kept exactly: a facade nothing covered is unchanged.
    /// </summary>
    internal readonly record struct GroundSpan(float U0, float U1, float D0, float D1)
    {
        public float At(Vector3 p, Vector3 tangent)
        {
            float u = p.X * tangent.X + p.Z * tangent.Z;
            return U1 - U0 < 1e-3f ? D0 : D0 + (D1 - D0) * Mathf.Clamp((u - U0) / (U1 - U0), 0f, 1f);
        }
    }

    private static GroundSpan SpanOf(BuildingTile tile, GroundLine line, Building b, Vector3 a, Vector3 c, Vector3 d, WallRun run,
        float storey)
    {
        var tangent = run.Tangent;
        static float U(Vector3 p, Vector3 t) => p.X * t.X + p.Z * t.Z;
        float ua = U(a, tangent), uc = U(c, tangent), ud = U(d, tangent);
        var p0 = ua <= uc && ua <= ud ? a : uc <= ud ? c : d;
        var p1 = ua >= uc && ua >= ud ? a : uc >= ud ? c : d;
        float u0 = U(p0, tangent), u1 = U(p1, tangent);
        // the line as before #3238: the terrain's at the corners, straight
        float e0 = DropOut(tile, line, b, p0, tangent, walked: false), e1 = DropOut(tile, line, b, p1, tangent, walked: false);
        float d0 = DropOut(tile, line, b, p0, tangent), d1 = DropOut(tile, line, b, p1, tangent);
        float len = u1 - u0;
        if (float.IsNaN(d0) || float.IsNaN(d1) || SpanOff) return new GroundSpan(u0, u1, d0, d1);
        if (len < 0.01f || float.IsNaN(e0) || float.IsNaN(e1)) return new GroundSpan(u0, u1, e0, e1);
        // a facade nothing covered keeps the line as it was: only where the walked ground reaches a window drawn under it
        if (!Reaches(tile, line, b, p0, p1, e0, e1, run, storey)) return new GroundSpan(u0, u1, e0, e1);
        // the samples: inside the triangle every SpanStep, and on along its run up to SpanReach past each end, where a
        // window straddling the seam with the next triangle takes this one's line on to its far side (the shader extends
        // the fragment's own line to both the window's sides)
        float lo = run.Length > 0f ? MathF.Max(run.Start, u0 - SpanReach) : u0;
        float hi = run.Length > 0f ? MathF.Min(run.Start + run.Length, u1 + SpanReach) : u1;
        int n = (int)MathF.Ceiling(len / SpanStep);
        Span<float> at = stackalloc float[256], s = stackalloc float[256], t = stackalloc float[256];
        int k = 0;
        for (int i = 1; i < n && k < 256; i++) at[k++] = (float)i / n;
        for (float u = u0 - SpanStep; u >= lo - 1e-3f && k < 256; u -= SpanStep) at[k++] = (u - u0) / len;
        for (float u = u1 + SpanStep; u <= hi + 1e-3f && k < 256; u += SpanStep) at[k++] = (u - u0) / len;
        int m = 0;
        float worst = 0f;
        for (int i = 0; i < k; i++)
        {
            float f = at[i];
            float di = DropOut(tile, line, b, p0.Lerp(p1, f), tangent);
            if (float.IsNaN(di)) continue;
            s[m] = f; t[m++] = di;
            worst = MathF.Max(worst, d0 + (d1 - d0) * f - di);
        }
        if (worst <= SpanSlack) return new GroundSpan(u0, u1, d0, d1);
        var (r0, r1) = StoreyFoot.RaiseLine(d0, d1, s[..m], t[..m]);
        return new GroundSpan(u0, u1, r0, r1);
    }

    /// <summary>
    /// Whether the walked ground reaches a window drawn on a wall triangle under its line as before #3238 (#3238): the
    /// terrain's, <paramref name="e0"/> and <paramref name="e1"/> under the floor at its ends <paramref name="p0"/> and
    /// <paramref name="p1"/>. The windows are the grid's columns (<see cref="WindowSpacing"/> in facade u) that overlap the
    /// triangle, each its 0.18 of a column wide either side of its middle (as <c>--coveredcheck</c> counts them); the shader
    /// carries the triangle's line on to both their sides, and a window drawn there (<see cref="StoreyFoot.SemiWindowFoot"/>,
    /// no storey carried under it) is reached where the walked ground at either side stands over its lower edge.
    /// </summary>
    private static bool Reaches(BuildingTile tile, GroundLine line, Building b, Vector3 p0, Vector3 p1, float e0, float e1,
        WallRun run, float storey)
    {
        float scale = run.Scale > 0f ? run.Scale : 1f;
        float f0 = (p0.X * run.Tangent.X + p0.Z * run.Tangent.Z - run.Start) * scale;
        float f1 = (p1.X * run.Tangent.X + p1.Z * run.Tangent.Z - run.Start) * scale;
        if (f1 - f0 < 1e-3f) return false;
        // a window's own half width decides whether it is drawn, as the shader and the count take it; the ground is tested
        // there and 5 cm further out (#3238: reading the line 5 cm out left 0.75 m windows, just over a third, out of the
        // test that the shader drew, buried up to 1.6 m)
        const float Half = 0.18f * WindowSpacing, Wide = Half + 0.05f, ReachSlack = 0.02f;
        for (float u = (MathF.Floor((f0 - Wide) / WindowSpacing) + 0.5f) * WindowSpacing; u - Wide <= f1; u += WindowSpacing)
        {
            if (u + Wide < f0) continue;
            float Share(float at) => (at - f0) / (f1 - f0);
            float l0 = e0 + (e1 - e0) * Share(u - Half), l1 = e0 + (e1 - e0) * Share(u + Half);
            // 1 cm deeper: a window on the edge of being drawn counts as drawn (the shader interpolates in its own floats)
            float lmin = MathF.Min(l0, l1), foot = StoreyFoot.SemiWindowFoot(storey, lmin + 0.01f);
            if (float.IsNaN(foot) || StoreyFoot.Carried(lmin, storey, semi: true) > 0) continue;
            foreach (float side in stackalloc float[] { u - Half, u + Half, u - Wide, u + Wide })
                if (DropOut(tile, line, b, p0.Lerp(p1, Share(side)), run.Tangent) < foot + ReachSlack) return true;
        }
        return false;
    }

    /// <summary><c>--no-span-line</c>: the ground line straight between a wall's corners, as before #3238's raising.</summary>
    public static bool SpanOff = Core.CmdArgs.Has("--no-span-line");

    /// <summary>The drawn ground at a tile-local point.</summary>
    private static float GroundAt(BuildingTile tile, ChunkGrid ground, float x, float z)
    {
        var (e, n) = tile.Id.Global(x, z);
        return (float)ground.SampleMeshHeight(e, n);
    }

}
