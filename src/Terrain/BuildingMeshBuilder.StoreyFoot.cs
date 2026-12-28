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
    /// corner are blended over it and stand higher, the walked surface (<see cref="FloorLift.Walk"/>, #3238). Lausanne's
    /// streets stand up to 2 m over the terrain grid a metre out from a wall, and a semi-basement window ended under the
    /// pavement. Off a road, or without a stride-1 grid and the tile's roads, it is the terrain alone, as before. Its cache
    /// holds the corners asked for, a solid's at a time.
    /// </summary>
    internal sealed class GroundLine
    {
        public readonly ChunkGrid Ground;
        public readonly FloorLift.Walk? Walk;
        public readonly Dictionary<(int, int), float> Cache = new();

        public GroundLine(ChunkGrid ground, RoadTile? roads)
        {
            Ground = ground;
            Walk = roads != null && ground.Stride == 1 && !WalkedLineOff && !FloorLift.Off
                ? new FloorLift.Walk(ground, TerrainMeshBuilder.SharedRoadBlend(roads)) : null;
        }

        /// <summary>The ground at a tile-local point: the terrain, or the walked surface where it stands higher.</summary>
        public float At(BuildingTile tile, float x, float z)
        {
            float g = GroundAt(tile, Ground, x, z);
            if (Walk != null && Walk.OnRoad(x, z) && Walk.Sample(x, z) is var w && w > g) g = w;
            return g;
        }
    }

    /// <summary>
    /// Metres the ground lies under <paramref name="b"/>'s floor a metre out from wall point <paramref name="p"/>, along the
    /// outward axis of its run (<paramref name="tangent"/> turned a quarter, as <see cref="RunDrops"/>): what a dressed base
    /// carries down there (#2777), the walked surface where it is higher (#3238). The wall and its footing pieces ask it at the
    /// same corners, so they agree.
    /// </summary>
    private static float DropOut(BuildingTile tile, GroundLine line, Building b, Vector3 p, Vector3 tangent)
    {
        float x = p.X + tangent.Z, z = p.Z - tangent.X;
        var key = (Mathf.RoundToInt(x * 100f), Mathf.RoundToInt(z * 100f));
        if (!line.Cache.TryGetValue(key, out float g)) line.Cache[key] = g = line.At(tile, x, z);
        return b.FloorY - g;
    }

    /// <summary>The drawn ground at a tile-local point.</summary>
    private static float GroundAt(BuildingTile tile, ChunkGrid ground, float x, float z)
    {
        var (e, n) = tile.Id.Global(x, z);
        return (float)ground.SampleMeshHeight(e, n);
    }

}
