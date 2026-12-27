using System.Runtime.CompilerServices;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Works and warehouses in a town block (#3036, street life). The register files many a Geneva block as a works or a
/// warehouse (GKLAS 1251/1252), and #2385 reads a town's tall minor solid as <see cref="BuildingKind.Other"/>. Either one
/// kept the grey kind colour amid rendered flats, because <see cref="FacadeColours"/> renders homes, shops and public
/// buildings only. Such a building gets the rendered facade of its era as a <see cref="BuildingKind.Commercial"/> one does
/// (<see cref="BuildingMeshBuilder.TownWall"/>) when it stands in a town class (<see cref="TownBlocks.Town"/>), has at least
/// <see cref="MinStoreys"/> storeys or <see cref="MinWallM"/> of wall, and stands in a row (another building within
/// <see cref="RowGapM"/>) or among homes (one within <see cref="HomeNearM"/>).
/// <para>
/// A real works stays plain:
/// <list type="bullet">
/// <item>a chimney, taller than <see cref="ChimneyRatio"/> times its narrow side;</item>
/// <item>a big plan with few storeys (<see cref="BigPlanM2"/> and up, <see cref="MinStoreys"/> − 1 storeys or fewer);</item>
/// <item>a big plan by an airfield's paving (runway, taxiway or apron within <see cref="AirfieldReachM"/>, <see cref="NoteCover"/>):
/// a terminal or a hangar, whatever storeys its wall would hold;</item>
/// <item>anything in an industrial zone (more works than homes within <see cref="ZoneM"/>);</item>
/// <item>a solid whose register entrances are known and all of works, sheds or garages (<see cref="Note"/>); where the
/// register gives a home, a shop, an office or a public building on it, the zone and row tests are not asked.</item>
/// </list>
/// Halls and offices keep <see cref="LargeBuildings"/>' look, and balconies stay off: the register says works.
/// Every input is the tile's own buildings, so every peer and both frames get one answer. <c>--no-townworks</c> turns it off.
/// </para>
/// </summary>
public static class TownWorks
{
    public const int MinStoreys = 4;
    public const float MinWallM = 12f, RowGapM = 1.5f, HomeNearM = 25f, ZoneM = 80f, BigPlanM2 = 1500f, ChimneyRatio = 3f;

    /// <summary><c>--no-townworks</c>; read on first use (the unit tests have no Godot arguments, and set it).</summary>
#if GODOT
    public static bool Off { get => _off ??= Core.CmdArgs.Has("--no-townworks"); set => _off = value; }
#else
    public static bool Off { get => _off ?? false; set => _off = value; }
#endif
    private static bool? _off;

    private static readonly ConditionalWeakTable<BuildingTile, HashSet<Building>> Dressed = new();
    private static readonly ConditionalWeakTable<BuildingTile, Entrance[]> Entrances = new();
    private static readonly ConditionalWeakTable<BuildingTile, bool[]> Airfields = new();

    /// <summary>A big plan this near an airfield's paving is the airport's own (a terminal, a hangar), m.</summary>
    public const float AirfieldReachM = 100f;
    private const int AirCellM = 10, AirCells = (ChunkFormat.GridSize + AirCellM - 1) / AirCellM;

    /// <summary>
    /// Whether the tile has a works the airfield test could keep plain (a big plan with a wall of <see cref="MinWallM"/> or
    /// more): only then does its loader read the cover for <see cref="NoteCover"/>.
    /// </summary>
    public static bool WantsCover(BuildingTile tile)
    {
        if (Off) return false;
        foreach (var b in tile.Buildings)
            if (b.Kind is BuildingKind.Industrial or BuildingKind.Other && b.MaxY - b.MinY >= MinWallM && PlanArea(b) >= BigPlanM2) return true;
        return false;
    }

    /// <summary>
    /// The tile's land cover (<see cref="ChunkFormat.GridSize"/> squared, row 0 north, on the buildings' own grid; a leaf's on its
    /// stand-in's): where it has runway or grass-strip paving (swissTLM3D's Rollfeld: runways, taxiways, aprons), a big plan
    /// beside it is an airport's terminal or hangar and keeps its hall (#3036, #3071).
    /// </summary>
    public static void NoteCover(BuildingTile tile, byte[]? cover)
    {
        Dressed.Remove(tile);
        bool[]? cells = null;
        if (cover is { Length: ChunkFormat.GridSize * ChunkFormat.GridSize })
            for (int r = 0; r < ChunkFormat.GridSize; r++)
                for (int c = 0; c < ChunkFormat.GridSize; c++)
                    if (cover[r * ChunkFormat.GridSize + c] is (byte)CoverClass.Runway or (byte)CoverClass.GrassStrip)
                        (cells ??= new bool[AirCells * AirCells])[r / AirCellM * AirCells + c / AirCellM] = true;
        if (cells != null) Airfields.AddOrUpdate(tile, cells);
        else Airfields.Remove(tile);
    }

    private static bool ByAirfield(BuildingTile tile, Box box)
    {
        if (!Airfields.TryGetValue(tile, out var cells)) return false;
        int c0 = Math.Max(0, (int)((box.X0 - AirfieldReachM) / AirCellM)), c1 = Math.Min(AirCells - 1, (int)((box.X1 + AirfieldReachM) / AirCellM));
        int r0 = Math.Max(0, (int)((box.Z0 - AirfieldReachM) / AirCellM)), r1 = Math.Min(AirCells - 1, (int)((box.Z1 + AirfieldReachM) / AirCellM));
        for (int r = r0; r <= r1; r++)
            for (int c = c0; c <= c1; c++)
                if (cells[r * AirCells + c]) return true;
        return false;
    }

    /// <summary>
    /// The tile's register entrances, as <see cref="TownBlocks.Apply"/> is handed them on load (the tile's file or the leaf's
    /// section): a works whose entrances are known, and none of them a home's, shop's or public building's, is a real works.
    /// </summary>
    public static void Note(BuildingTile tile, Entrance[]? entrances)
    {
        Dressed.Remove(tile);
        if (entrances is { Length: > 0 }) Entrances.AddOrUpdate(tile, entrances);
        else Entrances.Remove(tile);
    }

    /// <summary>Whether a works or a town block of unknown use is rendered as a town building (see the class).</summary>
    public static bool Renders(BuildingTile tile, Building b) =>
        !Off && b.Kind is BuildingKind.Industrial or BuildingKind.Other && Dressed.GetValue(tile, Plan).Contains(b);

    /// <summary>The tile's works and town blocks the rule renders.</summary>
    public static HashSet<Building> Plan(BuildingTile tile)
    {
        var set = new HashSet<Building>(ReferenceEqualityComparer.Instance);
        Box[]? boxes = null;
        Entrances.TryGetValue(tile, out var doors);
        for (int i = 0; i < tile.Buildings.Count; i++)
            if (WhyPlain(tile, i, ref boxes, doors) == null) set.Add(tile.Buildings[i]);
        return set;
    }

    /// <summary>Why the tile's building <paramref name="i"/> keeps its kind colour, or null when the rule renders it (for <c>--wallwhy</c>).</summary>
    public static string? WhyPlain(BuildingTile tile, int i)
    {
        Box[]? boxes = null;
        Entrances.TryGetValue(tile, out var doors);
        return WhyPlain(tile, i, ref boxes, doors);
    }

    private static string? WhyPlain(BuildingTile tile, int i, ref Box[]? boxes, Entrance[]? doors)
    {
        var list = tile.Buildings;
        var b = list[i];
        if (b.Kind is not (BuildingKind.Industrial or BuildingKind.Other)) return "not a works";
        float wall = b.MaxY - b.MinY;
        int storeys = StoreysOf(b);
        if (storeys < MinStoreys && wall < MinWallM) return $"low ({storeys} storeys, {wall:F0} m)";
        if (!TownBlocks.Town(RegionalLooks.PlaceOf(tile, b))) return "not in a town";
        boxes ??= list.Select(BoxOf).ToArray();
        var box = boxes[i];
        if (wall > ChimneyRatio * MathF.Min(box.X1 - box.X0, box.Z1 - box.Z0)) return "a chimney";
        // the wall's storeys, not the record's: a whole city block drawn as one solid under a minor record of 2 floors
        // (Eaux-Vives' 295097771, 10,000 m2 at 31 m) is no hall. A flat-roofed hall's look is LargeBuildings' (it wins)
        float plan = PlanArea(b);
        if (storeys < MinStoreys && plan >= BigPlanM2) return "a big plan with few storeys";
        // Geneva's terminal is 42,000 m2 under 37 m of wall: the wall's storeys make it no hall, the apron beside it does
        if (plan >= BigPlanM2 && ByAirfield(tile, box)) return "a big plan by an airfield";
        // the register, where it gives the classes of the entrances on the solid: any home, shop, office or public building
        // among them is a town block; works, sheds and garages alone are a works yard (Jonction's Rue du Colonel-Coutau 10)
        if (doors != null && OnSolid(b, box, doors) is { } register)
            return register ? null : "its register entrances are all works";
        int homes = 0, works = 0;
        bool row = false, homeNear = false;
        for (int j = 0; j < list.Count; j++)
        {
            if (j == i || list[j].Kind == BuildingKind.UnderConstruction) continue;
            float gap = box.Gap(boxes[j]);
            bool home = Home(list[j].Kind);
            if (gap <= RowGapM && list[j].MaxY - list[j].MinY >= 3f) row = true;
            if (home && gap <= HomeNearM) homeNear = true;
            if (box.CentreDistance(boxes[j]) <= ZoneM)
            {
                if (home) homes++;
                // a tall town block of unknown use is no works: the sheds, halls and low works are
                else if (list[j].Kind is BuildingKind.Industrial or BuildingKind.Other && StoreysOf(list[j]) < MinStoreys) works++;
            }
        }
        if (works > homes) return $"an industrial zone ({works} works, {homes} homes within {ZoneM:F0} m)";
        if (!(row || homeNear)) return "alone, no row and no home near";
        return null;
    }

    /// <summary>The storeys a works reads as: the record's, unless the wall disagrees with it (the rule of <see cref="BuildingMeshBuilder.Storeys"/>).</summary>
    public static int StoreysOf(Building b)
    {
        float usable = (b.MaxY - b.MinY) * 0.78f;
        int byWall = Math.Max(1, (int)MathF.Round(usable / 2.9f));
        if (b.Floors <= 0) return byWall;
        float h = usable / b.Floors;
        return h is < 2.2f or > 4.5f ? byWall : b.Floors;
    }

    /// <summary>Its roof seen from above, square metres (the plan of <c>BuildingMeshBuilder.RoofAreas</c>).</summary>
    public static float PlanArea(Building b)
    {
        var t = b.Triangles;
        float plan = 0f;
        for (int k = 0; k + 8 < t.Length; k += 9)
        {
            float area = 0.5f * MathF.Abs((t[k + 3] - t[k]) * (t[k + 8] - t[k + 2]) - (t[k + 5] - t[k + 2]) * (t[k + 6] - t[k]));
            if (area >= 0.005f && (t[k + 1] + t[k + 4] + t[k + 7]) / 3f >= b.MinY + 1f) plan += area;
        }
        return plan;
    }

    /// <summary>
    /// What the register says of the entrances on the solid (within <see cref="DoorReachM"/> of its roof's outline): true
    /// when one is a street building (<see cref="EntranceClass.StreetBuilding"/>) or a public one (126x), false when all of
    /// them are works, sheds or garages, null when none is there or no class is known (version 1 files).
    /// </summary>
    private static bool? OnSolid(Building b, Box box, Entrance[] doors)
    {
        bool known = false;
        foreach (var e in doors)
        {
            if (e.Class == EntranceClass.Unknown || e.X < box.X0 - DoorReachM || e.X > box.X1 + DoorReachM
                || e.Z < box.Z0 - DoorReachM || e.Z > box.Z1 + DoorReachM || !Near(b, e.X, e.Z)) continue;
            if (EntranceClass.StreetBuilding(e.Class) || e.Class is >= 1261 and < 1270) return true;
            known = true;
        }
        return known ? false : null;
    }

    /// <summary>An entrance this near a solid's roof outline is on it, m: the door sits in the wall under the eave.</summary>
    public const float DoorReachM = 1.5f;

    /// <summary>Whether a point is under the solid's roof or within <see cref="DoorReachM"/> of one of its triangles.</summary>
    internal static bool Near(Building b, float x, float z)
    {
        var t = b.Triangles;
        float reach2 = DoorReachM * DoorReachM;
        for (int k = 0; k + 8 < t.Length; k += 9)
        {
            float ax = t[k], az = t[k + 2], bx = t[k + 3], bz = t[k + 5], cx = t[k + 6], cz = t[k + 8];
            float d1 = (x - bx) * (az - bz) - (ax - bx) * (z - bz), d2 = (x - cx) * (bz - cz) - (bx - cx) * (z - cz), d3 = (x - ax) * (cz - az) - (cx - ax) * (z - az);
            if (!((d1 < 0 || d2 < 0 || d3 < 0) && (d1 > 0 || d2 > 0 || d3 > 0))) return true;
            if (Seg2(x, z, ax, az, bx, bz) <= reach2 || Seg2(x, z, bx, bz, cx, cz) <= reach2 || Seg2(x, z, cx, cz, ax, az) <= reach2) return true;
        }
        return false;
    }

    private static float Seg2(float px, float pz, float ax, float az, float bx, float bz)
    {
        float dx = bx - ax, dz = bz - az, l = dx * dx + dz * dz;
        float u = l > 1e-6f ? Math.Clamp(((px - ax) * dx + (pz - az) * dz) / l, 0f, 1f) : 0f;
        float ex = ax + u * dx - px, ez = az + u * dz - pz;
        return ex * ex + ez * ez;
    }

    private static bool Home(BuildingKind kind) =>
        kind is BuildingKind.House or BuildingKind.Apartment or BuildingKind.Commercial or BuildingKind.Civic;

    private readonly record struct Box(float X0, float Z0, float X1, float Z1)
    {
        public float Gap(Box o) => MathF.Max(MathF.Max(o.X0 - X1, X0 - o.X1), MathF.Max(MathF.Max(o.Z0 - Z1, Z0 - o.Z1), 0f));
        public float CentreDistance(Box o)
        {
            float dx = (X0 + X1 - o.X0 - o.X1) / 2, dz = (Z0 + Z1 - o.Z0 - o.Z1) / 2;
            return MathF.Sqrt(dx * dx + dz * dz);
        }
    }

    private static Box BoxOf(Building b)
    {
        var t = b.Triangles;
        float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
        for (int k = 0; k + 2 < t.Length; k += 3)
        {
            x0 = MathF.Min(x0, t[k]); x1 = MathF.Max(x1, t[k]);
            z0 = MathF.Min(z0, t[k + 2]); z1 = MathF.Max(z1, t[k + 2]);
        }
        return new Box(x0, z0, x1, z1);
    }
}
