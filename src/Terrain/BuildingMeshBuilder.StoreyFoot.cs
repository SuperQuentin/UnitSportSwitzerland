using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// The storeys' foot on a slope (#2777, <see cref="StoreyFoot"/>): the facade's window grid starts there, not at a base the
/// low side's ground set, and under it the wall is its footing.
/// </summary>
public static partial class BuildingMeshBuilder
{
    /// <summary>
    /// UV2.y of a wall run over a dressed footing (#2777: under a raised storey foot, or outside a town over ground falling 3 m
    /// under the floor, <see cref="DressFoot"/>): <see cref="RaisedFootFlag"/> its footing in the wall's own material from the
    /// foot down, <see cref="RaisedSemiFlag"/> with a garden floor of windows under the foot first. Between the semi-basement's
    /// flag with its blunt ends (0.05 to 0.065) and the blind ground storey's (0.25); every other test in the shader reads
    /// them as plain.
    /// </summary>
    public const float RaisedFootFlag = 0.075f, RaisedSemiFlag = 0.09f;

    /// <summary><c>--no-storeyfoot</c>: every facade's storeys from its floor, as before #2777 (the audit's and shots' "before").</summary>
    public static bool StoreyFootOff { get; internal set; } = Core.CmdArgs.Has("--no-storeyfoot");

    /// <summary>
    /// The height a solid's storeys stand at over <paramref name="ground"/>, or its floor: its roof faces' lowest points and
    /// the ground under each, through <see cref="StoreyFoot.Of"/>. The two lists are scratch, reused across solids.
    /// </summary>
    private static float FacadeFoot(BuildingTile tile, Building b, ChunkGrid ground, float spireFrom, List<float> eaves, List<float> grounds)
    {
        eaves.Clear();
        grounds.Clear();
        for (int t = 0; t < b.TriangleCount; t++)
        {
            var (a, c, d) = b.Tri(t);
            if (!IsRoof(a, c, d, spireFrom)) continue;
            var centre = (a + c + d) / 3f;
            if (centre.Y < b.MinY + 1f) continue;   // the floor
            eaves.Add(Mathf.Min(a.Y, Mathf.Min(c.Y, d.Y)));
            grounds.Add(GroundAt(tile, ground, centre.X, centre.Z));
        }
        return StoreyFoot.Of(b.Floors, b.FloorY, b.MaxY,
            System.Runtime.InteropServices.CollectionsMarshal.AsSpan(eaves), System.Runtime.InteropServices.CollectionsMarshal.AsSpan(grounds));
    }

    /// <summary>
    /// Whether a plain solid's footing is dressed (<see cref="StoreyFoot.Dressed"/>: its foot raised, or outside a town the
    /// ground 3 m under its floor somewhere) and, if so, its garden-floor runs (<see cref="StoreyFoot.Garden"/>).
    /// </summary>
    private static (bool Dressed, HashSet<(float, float, float)>? Garden) DressFoot(BuildingTile tile, Building b, float spireFrom,
        List<WallRun> runs, ChunkGrid ground, float foot, bool raised)
    {
        if (StoreyFootOff) return (false, null);
        // a town's unraised wall keeps #2423's plinth: no need to walk its feet
        bool town = TownBlocks.Town(RegionalLooks.PlaceOf(tile, b));
        if (town && !raised) return (false, null);
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var drops = RunDrops(tile, b, spireFrom, runs, ground, foot);
        float deepest = 0f;
        if (drops != null) foreach (var d in drops.Values) deepest = Mathf.Max(deepest, d.Max);
        FootTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        if (!StoreyFoot.Dressed(raised, town, deepest)) return (false, null);
        HashSet<(float, float, float)>? garden = null;
        if (drops != null) foreach (var (key, d) in drops) if (StoreyFoot.Garden(d.Min, d.Max)) (garden ??= new()).Add(key);
        return (true, garden);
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
    /// Stopwatch ticks spent finding storey feet and walking wall feet (#2777), for <c>--storeyfootbench</c>: the change's own
    /// share of a build, which a busy machine's noise does not hide. One thread's builds at a time in the bench.
    /// </summary>
    internal static long FootTicks;

    /// <summary>For <c>--storeyfootbench</c>: ticks of the footings' pass, and of each building's pass in Build (null: not timed).</summary>
    internal static long FootingTicks;
    internal static long[]? BenchTicks;

    /// <summary>The drawn ground at a tile-local point.</summary>
    private static float GroundAt(BuildingTile tile, ChunkGrid ground, float x, float z)
    {
        var (e, n) = tile.Id.Global(x, z);
        return (float)ground.SampleMeshHeight(e, n);
    }

    /// <summary>
    /// The storeys over a raised foot: <see cref="Storeys"/>'s rule on the wall from <paramref name="foot"/> to the top, the
    /// register's floors where they fit it.
    /// </summary>
    private static (float Height, int Count) StoreysOver(Building b, float foot)
    {
        float usable = (b.MaxY - foot) * 0.78f;
        int count = b.Floors > 0 ? b.Floors : Mathf.Max(1, Mathf.RoundToInt(usable / 2.9f));
        float height = usable / count;
        if (height < 2.2f || height > 4.5f)
        {
            count = Mathf.Max(1, Mathf.RoundToInt(usable / 2.9f));
            height = usable / count;
        }
        return (height, count);
    }

    /// <summary>
    /// The storeys' foot of one solid of the facade's (<see cref="Build"/>, its faced footings): the foot, its storeys and
    /// whether it is raised over the floor. Only a plain solid with a window grid of its own storeys moves: not a castle,
    /// a church's part, a garage, a big box, a hall venue or an Ontario front.
    /// </summary>
    private static (float Foot, float Storey, int Count, bool Raised) FacadeStoreys(BuildingTile tile, Building b, ChunkGrid? ground,
        float storey, int count, bool plain, List<float> eaves, List<float> grounds)
    {
        if (StoreyFootOff || ground == null || !plain || storey <= 0f || count <= 0 || b.Kind == BuildingKind.Garage
            || StoreyFoot.OnTheFloor(b.Floors, b.FloorY, b.MaxY)) return (b.FloorY, storey, count, false);
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        float foot = FacadeFoot(tile, b, ground, float.MaxValue, eaves, grounds);
        FootTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        if (foot <= b.FloorY) return (b.FloorY, storey, count, false);
        var (h, n) = StoreysOver(b, foot);
        return (foot, h, n, true);
    }
}
