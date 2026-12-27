using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// A slope building's dressed base (#2777): outside a town, where the ground falls <see cref="StoreyFoot.DressFrom"/> or more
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

    /// <summary><c>--no-carry</c>: a dressed base without the storeys carried down through it (#3077's look, the shots' middle side).</summary>
    public static bool CarryOff { get; internal set; } = Core.CmdArgs.Has("--no-carry");

    /// <summary>
    /// Whether a plain solid's base is dressed (<see cref="StoreyFoot.Dressed"/>): outside a town, the ground
    /// <see cref="StoreyFoot.DressFrom"/> under its floor along some wall run. A town keeps #2423's plinth: no walk of its feet.
    /// </summary>
    private static bool DressFoot(BuildingTile tile, Building b, float spireFrom, List<WallRun> runs, ChunkGrid ground)
    {
        if (StoreyFootOff || TownBlocks.Town(RegionalLooks.PlaceOf(tile, b))) return false;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var drops = RunDrops(tile, b, spireFrom, runs, ground, b.FloorY);
        float deepest = 0f;
        if (drops != null) foreach (var d in drops.Values) deepest = Mathf.Max(deepest, d.Max);
        FootTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        return StoreyFoot.Dressed(town: false, deepest);
    }

    /// <summary>
    /// The wall colour's alpha a dressed footing's separate pieces carry: a stone look's code where the solid wears a regional
    /// look (the shader then draws stone, as under the solid's own wall), plain otherwise.
    /// </summary>
    private static float FootingLookAlpha(BuildingTile tile, Building b, int bi)
    {
        if (StreetDressOff) return 1f;
        string canton = BuildingPlace.Canton(tile, bi);
        if (canton.Length == 0) return 1f;
        var look = RegionalLooks.Pick(canton, BuildingPlace.Of(tile, bi).Altitude, RegionalLooks.PlaceOf(tile, b), b, StyleRoofPitched(b),
            BuildingPlace.Seed(tile, bi), out _, BuildingPlace.Engadin(tile, bi), tile, bi);
        return look == RegionalLook.None ? 1f : StoneFootAlpha;
    }

    /// <summary>A regional look's code the shader reads as stone (RegionalLooks.Alpha of look 3, a Ticino stone house).</summary>
    private const float StoneFootAlpha = (255 - 3) / 255f;

    /// <summary>
    /// Stopwatch ticks spent walking wall feet (#2777), for <c>--storeyfootbench</c>: the change's own
    /// share of a build, which a busy machine's noise does not hide. One thread's builds at a time in the bench.
    /// </summary>
    internal static long FootTicks;

    /// <summary>For <c>--storeyfootbench</c>: ticks of the footings' pass, and of each building's pass in Build (null: not timed).</summary>
    internal static long FootingTicks;
    internal static long[]? BenchTicks;

    /// <summary>
    /// Metres the ground lies under <paramref name="b"/>'s floor a metre out from wall point <paramref name="p"/>, along the
    /// outward axis of its run (<paramref name="tangent"/> turned a quarter, as <see cref="RunDrops"/>): what a dressed base
    /// carries down there (#2777). The wall and its footing pieces ask it at the same corners, so they agree.
    /// </summary>
    private static float DropOut(BuildingTile tile, ChunkGrid ground, Building b, Vector3 p, Vector3 tangent, Dictionary<(int, int), float> cache)
    {
        float x = p.X + tangent.Z, z = p.Z - tangent.X;
        var key = (Mathf.RoundToInt(x * 100f), Mathf.RoundToInt(z * 100f));
        if (!cache.TryGetValue(key, out float g)) cache[key] = g = GroundAt(tile, ground, x, z);
        return b.FloorY - g;
    }

    /// <summary>The drawn ground at a tile-local point.</summary>
    private static float GroundAt(BuildingTile tile, ChunkGrid ground, float x, float z)
    {
        var (e, n) = tile.Id.Global(x, z);
        return (float)ground.SampleMeshHeight(e, n);
    }

}
