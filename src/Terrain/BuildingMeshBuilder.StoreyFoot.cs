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
    internal readonly record struct GroundSpan(float U0, float U1, float D0, float D1, float[]? Ku = null, float[]? Kl = null, float[]? Kr = null)
    {
        public float At(Vector3 p, Vector3 tangent)
        {
            float u = p.X * tangent.X + p.Z * tangent.Z;
            if (Ku != null)
            {
                // a line in pieces (#3382): each piece its own straight line, the triangle cut at the knots between them
                int i = 0;
                while (i + 2 < Ku.Length && u > Ku[i + 1]) i++;
                return AtPiece(i, u);
            }
            return U1 - U0 < 1e-3f ? D0 : D0 + (D1 - D0) * Mathf.Clamp((u - U0) / (U1 - U0), 0f, 1f);
        }

        /// <summary>Piece <paramref name="i"/>'s line at run position <paramref name="u"/>: a knot carries each of its two pieces' own ends.</summary>
        public float AtPiece(int i, float u) =>
            Kl![i] + (Kr![i] - Kl[i]) * Mathf.Clamp((u - Ku![i]) / MathF.Max(Ku[i + 1] - Ku[i], 1e-4f), 0f, 1f);

        /// <summary>Whether the line has knots inside the triangle: the triangle is cut at them.</summary>
        public bool Pieced => Ku is { Length: > 2 };
    }

    /// <summary>
    /// How far one straight line may stand over a window's own ground before the triangle is cut into column pieces, m
    /// (#3382): more than this and a window is shortened, or left out, for ground at the triangle's other end.
    /// </summary>
    internal const float PieceCut = 0.2f;

    /// <summary>The window grid's lowest windows' lower edge over their storey's floor, a share of the storey (the shader's wlo.y).</summary>
    internal const float GridWindowLow = 0.32f;

    /// <summary><c>--no-piece-line</c>: one straight line per wall triangle, as before #3382.</summary>
    public static bool PieceOff = Core.CmdArgs.Has("--no-piece-line");

    /// <summary>
    /// <c>--piecetrace x,z;x,z</c> (#3382, a debug aid): tile-local points; a wall triangle whose foot passes within 2 m of
    /// one prints its line's decision (the ground either side, whether it reaches a window, its pieces).
    /// </summary>
    private static readonly Vector2[] PieceTrace = TracePoints(Core.CmdArgs.Value(Core.CmdArgs.All, "--piecetrace"));

    private static Vector2[] TracePoints(string? list)
    {
        if (string.IsNullOrEmpty(list)) return System.Array.Empty<Vector2>();
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var pts = new System.Collections.Generic.List<Vector2>();
        foreach (var q in list.Split(';', System.StringSplitOptions.RemoveEmptyEntries))
        {
            var xz = q.Split(',');
            pts.Add(new Vector2(float.Parse(xz[0], inv), float.Parse(xz[1], inv)));
        }
        return pts.ToArray();
    }

    private static bool Traced(Vector3 p0, Vector3 p1)
    {
        if (PieceTrace.Length == 0) return false;
        Vector2 a = new(p0.X, p0.Z), c = new(p1.X, p1.Z);
        foreach (var q in PieceTrace)
        {
            var ac = c - a;
            float f = ac.LengthSquared() < 1e-6f ? 0f : Mathf.Clamp((q - a).Dot(ac) / ac.LengthSquared(), 0f, 1f);
            if ((a + ac * f).DistanceTo(q) < 2f) return true;
        }
        return false;
    }

    /// <summary>How many wall triangles were cut into column pieces (<c>--coveredcheck</c> reports it).</summary>
    public static int PiecedTriangles;

    /// <summary>How many wall triangles with no knot inside took the line level over their window instead (#3382).</summary>
    public static int RefittedTriangles;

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
        bool trace = Traced(p0, p1);
        if (trace)
        {
            // the ground a metre out on the other side too: the builder takes the run's right as outward
            float o0 = b.FloorY - line.At(tile, p0.X - tangent.Z, p0.Z + tangent.X).Walked, o1 = b.FloorY - line.At(tile, p1.X - tangent.Z, p1.Z + tangent.X).Walked;
            GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"[piecetrace] p0 {p0.X:F1},{p0.Z:F1} p1 {p1.X:F1},{p1.Z:F1} run start {run.Start:F2} len {run.Length:F2} scale {run.Scale:F3} out {tangent.Z:F2},{-tangent.X:F2} u {u0:F2}..{u1:F2} storey {storey:F2} terrain {e0:F2}/{e1:F2} walked {d0:F2}/{d1:F2} other side {o0:F2}/{o1:F2} reaches {Reaches(tile, line, b, p0, p1, e0, e1, run, storey)}"));
        }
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
        var (r0, r1) = worst <= SpanSlack ? (d0, d1) : StoreyFoot.RaiseLine(d0, d1, s[..m], t[..m]);
        if (trace)
            GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"[piecetrace]   raised {r0:F2}/{r1:F2} cuts {CutsClear(tile, line, b, p0, p1, r0, r1, run, storey)}"));
        // one straight line that stands well over a window's own ground (the ground rises at one end, a pavement at the
        // floor by a door, and falls along the rest): the line in column pieces instead (#3382)
        if (!PieceOff && CutsClear(tile, line, b, p0, p1, r0, r1, run, storey) && PiecesOf(tile, line, b, p0, p1, run, lo, hi) is { } pieced)
        {
            if (pieced.Pieced) Interlocked.Increment(ref PiecedTriangles);
            else Interlocked.Increment(ref RefittedTriangles);
            return pieced;
        }
        return new GroundSpan(u0, u1, r0, r1);
    }

    /// <summary>
    /// Whether a straight line (<paramref name="r0"/> to <paramref name="r1"/> under the floor between the triangle's ends)
    /// stands over the walked ground at a window column's side by more than <see cref="PieceCut"/> (#3382): a window there
    /// would be shortened or left out for ground elsewhere on the triangle. Or by less, where that leaves out a window its
    /// own ground keeps: a semi-basement's (<see cref="StoreyFoot.SemiWindowFoot"/>) or the grid's lowest
    /// (<see cref="StoreyFoot.OpeningStays"/>, its lower edge <see cref="GridWindowLow"/> of a storey over the floor).
    /// </summary>
    private static bool CutsClear(BuildingTile tile, GroundLine line, Building b, Vector3 p0, Vector3 p1, float r0, float r1, WallRun run,
        float storey)
    {
        float scale = run.Scale > 0f ? run.Scale : 1f;
        float f0 = (p0.X * run.Tangent.X + p0.Z * run.Tangent.Z - run.Start) * scale;
        float f1 = (p1.X * run.Tangent.X + p1.Z * run.Tangent.Z - run.Start) * scale;
        if (f1 - f0 < 1e-3f) return false;
        // every window the triangle holds part of, its middle on it or not: the shader carries the triangle's line on to
        // both its sides (a narrow triangle at a window's seam decides the half of it it holds)
        const float Half = 0.18f * WindowSpacing;
        for (float u = (MathF.Floor((f0 - Half) / WindowSpacing) + 0.5f) * WindowSpacing; u - Half <= f1; u += WindowSpacing)
        {
            if (u + Half < f0) continue;
            float lmin = float.MaxValue, gmin = float.MaxValue;
            foreach (float side in stackalloc float[] { u - Half, u + Half })
            {
                float share = (side - f0) / (f1 - f0);
                float g = DropOut(tile, line, b, p0.Lerp(p1, share), run.Tangent), l = r0 + (r1 - r0) * share;
                if (float.IsNaN(g)) continue;
                if (g - l > PieceCut) return true;
                lmin = MathF.Min(lmin, l); gmin = MathF.Min(gmin, g);
            }
            if (gmin == float.MaxValue || storey <= 0f) continue;
            if (float.IsNaN(StoreyFoot.SemiWindowFoot(storey, lmin)) && !float.IsNaN(StoreyFoot.SemiWindowFoot(storey, gmin))) return true;
            float low = -GridWindowLow * storey;
            if (!StoreyFoot.OpeningStays(low, lmin, lmin, window: true) && StoreyFoot.OpeningStays(low, gmin, gmin, window: true)) return true;
        }
        return false;
    }

    /// <summary>
    /// The ground line of a wall triangle in pieces (#3382): knots at the window columns' edges (the run's grid, every
    /// <see cref="WindowSpacing"/> in facade u) inside it, so a window lies within one piece, each piece its own straight
    /// line. A piece holding (part of) a column's window is level at the highest walked ground across that window: the
    /// shader takes a window's lower edge from the lower of its corners, so that is as deep as it can be drawn without the
    /// ground over any of it, and the ground elsewhere in the column (a door's pavement at the floor) does not shorten it.
    /// The storeys the column carries go by the same depth; its windows stay clear of the ground. A piece between two
    /// windows takes the drop at its ends, raised over the ground between them (the first and last also over
    /// <see cref="SpanReach"/> past the triangle's ends). The line may step at a knot: between two windows, where the shader
    /// starts a column. A triangle with no knot inside is one piece: one line, level over its window the same way.
    /// </summary>
    private static GroundSpan? PiecesOf(BuildingTile tile, GroundLine line, Building b, Vector3 p0, Vector3 p1, WallRun run, float lo, float hi)
    {
        var tangent = run.Tangent;
        float u0 = p0.X * tangent.X + p0.Z * tangent.Z, u1 = p1.X * tangent.X + p1.Z * tangent.Z, len = u1 - u0;
        float scale = run.Scale > 0f ? run.Scale : 1f;
        var knots = new List<float> { u0 };
        for (float f = (MathF.Floor((u0 - run.Start) * scale / WindowSpacing) + 1f) * WindowSpacing; run.Start + f / scale < u1 - 0.3f; f += WindowSpacing)
            if (run.Start + f / scale > u0 + 0.3f) knots.Add(run.Start + f / scale);
        knots.Add(u1);
        Vector3 At(float u) => p0.Lerp(p1, (u - u0) / len);
        int pieces = knots.Count - 1;
        var left = new float[pieces];
        var right = new float[pieces];
        // a window's half width in run metres (as the shader draws it), and the run's ends
        float half = 0.18f * WindowSpacing / scale, r0 = run.Start, r1 = run.Start + run.Length;
        Span<float> s = stackalloc float[64], t = stackalloc float[64], us = stackalloc float[64];
        for (int i = 0; i < pieces; i++)
        {
            float a = knots[i], c = knots[i + 1], plen = c - a;
            // the window of the column the piece lies in
            float mid = (MathF.Floor(((a + c) * 0.5f - run.Start) * scale / WindowSpacing) + 0.5f) * WindowSpacing / scale + run.Start;
            float wl = mid - half, wr = mid + half;
            float dl = DropOut(tile, line, b, At(wl), tangent), dr = DropOut(tile, line, b, At(wr), tangent);
            bool window = wr > a && wl < c && wl >= r0 - 1e-3f && wr <= r1 + 1e-3f && !float.IsNaN(dl) && !float.IsNaN(dr);
            float da, dc;
            int m = 0, q = 0;
            if (window)
            {
                // level across the piece at the highest ground over the window: the shader takes a window's lower edge from
                // the lower of its corners, so a tilted line clearing a step in its middle only cost the other side (#3382:
                // 0.55 m at Lausanne); a column's carried storeys go by the same depth
                float level = MathF.Min(dl, dr);
                int n = Math.Max(2, (int)MathF.Ceiling((wr - wl) / (SpanStep * 0.5f)));
                for (int k = 1; k < n; k++)
                {
                    float di = DropOut(tile, line, b, At(wl + (wr - wl) * k / n), tangent);
                    if (!float.IsNaN(di)) level = MathF.Min(level, di);
                }
                left[i] = right[i] = level;
                if (Traced(p0, p1))
                    GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                        $"[piecetrace]   piece {a:F2}..{c:F2} window {wl:F2}..{wr:F2} (facade {(mid - run.Start) * scale:F2}) sides {dl:F2}/{dr:F2} level {level:F2}"));
                continue;
            }
            else
            {
                da = DropOut(tile, line, b, At(a), tangent); dc = DropOut(tile, line, b, At(c), tangent);
                if (float.IsNaN(da) || float.IsNaN(dc)) return null;
                // inside the piece every SpanStep; past the triangle's ends for the first and the last piece
                int n = (int)MathF.Ceiling(plen / SpanStep);
                for (int k = 1; k < n && q < 64; k++) us[q++] = a + plen * k / n;
                if (i == 0) for (float u = a - SpanStep; u >= lo - 1e-3f && q < 64; u -= SpanStep) us[q++] = u;
                if (i == pieces - 1) for (float u = c + SpanStep; u <= hi + 1e-3f && q < 64; u += SpanStep) us[q++] = u;
            }
            for (int k = 0; k < q; k++)
            {
                float di = DropOut(tile, line, b, At(us[k]), tangent);
                if (float.IsNaN(di)) continue;
                s[m] = (us[k] - a) / plen; t[m++] = di;
            }
            (left[i], right[i]) = StoreyFoot.RaiseLine(da, dc, s[..m], t[..m]);
            if (Traced(p0, p1))
                GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"[piecetrace]   piece {a:F2}..{c:F2} no window (column facade {(mid - run.Start) * scale:F2}) ends {da:F2}/{dc:F2} line {left[i]:F2}/{right[i]:F2}"));
        }
        // no knot inside: the triangle's one line, level over the window it holds
        return pieces == 1 ? new GroundSpan(u0, u1, left[0], right[0])
            : new GroundSpan(u0, u1, left[0], right[^1], knots.ToArray(), left, right);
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

    /// <summary>
    /// Wall triangle (a, c, d) whose ground line is in pieces (#3382), cut at the line's knots (vertical planes across the
    /// run): each piece's corners carry the line there, so the shader draws it exactly, straight within a piece. Its facade
    /// coordinates come from the run as the whole triangle's do; colour, flag and frame are the triangle's. The arrays grow
    /// as needed (the caller trims them).
    /// </summary>
    private static void AppendSpanPieces(GroundSpan span, WallRun run, Vector3 a, Vector3 c, Vector3 d, float baseY, float storey,
        Vector2 uv2, Color color, float third, float dressed, int reserve,
        ref Vector3[] vertices, ref Color[] colors, ref Vector2[] uvs, ref Vector2[] uv2s, ref float[] frames, ref int v)
    {
        float tx = run.Tangent.X, tz = run.Tangent.Z;
        int count = (int)uv2.X;
        var knots = span.Ku!;
        _clipA ??= new Vector3[8];
        _clipB ??= new Vector3[8];
        for (int i = 0; i + 1 < knots.Length; i++)
        {
            Vector3[] poly = _clipA, spare = _clipB;
            poly[0] = a; poly[1] = c; poly[2] = d;
            int n = 3;
            // the triangle's own ends are not cut: the first piece keeps all under its upper knot, the last all over its lower
            if (i > 0) { n = ClipU(poly, n, spare, tx, tz, knots[i], keepAbove: true); (poly, spare) = (spare, poly); }
            if (n >= 3 && i + 2 < knots.Length) { n = ClipU(poly, n, spare, tx, tz, knots[i + 1], keepAbove: false); (poly, spare) = (spare, poly); }
            if (n < 3) continue;
            int need = v + (n - 2) * 3 + reserve;
            if (need > vertices.Length)
            {
                int size = Math.Max(need, vertices.Length + vertices.Length / 4 + 64);
                Array.Resize(ref vertices, size); Array.Resize(ref colors, size); Array.Resize(ref uvs, size);
                Array.Resize(ref uv2s, size); Array.Resize(ref frames, size * 4);
            }
            for (int k = 1; k + 1 < n; k++)
                for (int j = 0; j < 3; j++)
                {
                    var p = j == 0 ? poly[0] : j == 1 ? poly[k] : poly[k + 1];
                    int f = v * 4;
                    frames[f] = tx; frames[f + 1] = tz; frames[f + 2] = third; frames[f + 3] = dressed;
                    vertices[v] = p; colors[v] = color;
                    uvs[v] = FacadeUv(p, run, baseY, storey);
                    uv2s[v++] = new Vector2(StoreyFoot.Carry(count, span.AtPiece(i, p.X * tx + p.Z * tz)), uv2.Y);
                }
        }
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
