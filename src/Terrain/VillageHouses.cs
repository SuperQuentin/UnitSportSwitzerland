using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// The lowland and valley villages' regions (#2529, Street life S25): where a village below the chalet line takes its houses
/// from. <see cref="Romand"/>: the Vaud and Geneva farmhouse (house and barn under one roof) of the Plateau, Geneva, Fribourg,
/// Neuchâtel and the Jura. <see cref="Bernese"/>: the Bernese and Emmental farmhouse (the huge roof, timber upper storeys, the
/// barn behind the house) of Bern, Solothurn, Lucerne and Aargau. <see cref="ValaisValley"/>: the Rhône's floor and its
/// villages below <see cref="RegionalLooks.ChaletFrom"/>, old stone houses. <see cref="Plateau"/>: the rest of German-speaking
/// Switzerland, an old village house only (for now). Ticino's lowland is <see cref="None"/>.
/// </summary>
public enum LowlandRegion : byte { None, Romand, Bernese, ValaisValley, Plateau }

/// <summary>
/// The lowland and valley house catalogue (#2529, S25 of #2250): which <see cref="RegionalLook"/> a building in a village
/// below the mountains wears, by its region, its settlement class, its GWR class, its period, its storeys and its footprint.
/// The mountains' looks (chalets, Ticino stone, S3 and S11) are <see cref="RegionalLooks.MountainVillage"/>; this is the
/// one place that asks for everything below. Its rows:
/// <list type="bullet">
/// <item><see cref="RegionalLook.VaudFarm"/> and <see cref="RegionalLook.BerneseFarm"/>: a big, long, old house of up to three
/// storeys (<see cref="IsFarmhouse"/>), dwelling and barn under one roof, split along the roof (<see cref="Split"/>);</item>
/// <item><see cref="RegionalLook.ValaisStone"/>: an old house on the Rhône's floor;</item>
/// <item><see cref="RegionalLook.OldVillage"/>: any other dwelling from before <see cref="OldBefore"/> (or of no year).</item>
/// </list>
/// Later rows slot in here: S27's lowland barns (#2531) as a row for <see cref="RegionalLooks.Farm"/> buildings by region, S29's
/// Engadin houses (#2533) as a region and a look. Their looks ride to the shader in the wall dress channel
/// (<see cref="RegionalLooks.Dressed"/>), which has room for any number of them. docs/notes/terrain/village-houses.md.
/// </summary>
public static class VillageHouses
{
    /// <summary><c>--no-lowland</c>: S25 off, every lowland village in the town facade, for before/after shots.</summary>
    public static bool Off { get; set; } = System.Environment.GetCommandLineArgs().Contains("--no-lowland");

    /// <summary>Built before this year (or of no year): an old house (thick walls, small windows), the issue's pre-1919.</summary>
    public const int OldBefore = 1919;

    /// <summary>A farmhouse or a Valais stone house was built before this year (or has no year); newer houses keep the town facade.</summary>
    public const int FarmBefore = 1950;

    /// <summary>
    /// A building of no known year is old enough for an old look only if it stands at least this high, metres (#2775). The
    /// register's years of 14,600 such houses on the flat tiles (docs/notes/terrain/village-houses.md): of those under 13 m
    /// with their storeys counted, two in three were built after 1945; of those 13 m and up with up to three storeys, over
    /// half are older. The old houses are the tall ones: a steep roof over three storeys.
    /// </summary>
    public const float NoYearOldFrom = 13f;

    /// <summary><c>--no-age-gate</c> (#2775): every no-year building may be old again, as before, for before/after shots.</summary>
    public static bool AgeGateOff { get; set; } = System.Environment.GetCommandLineArgs().Contains("--no-age-gate");

    /// <summary>
    /// Whether a building may be old (#2775): a known year (each look gates it), no storey count (sheds, annexes and the
    /// register's gaps, mostly old or unknown), or up to three storeys and at least <see cref="NoYearOldFrom"/> high.
    /// Only where the tile or leaf carries the register's years (<paramref name="registerYears"/>,
    /// <see cref="BuildingTile.RegisterYears"/>): there a no-year house is one the register gives no year at all. A file
    /// from before #2775 holds only the exact years, 3 in 10 of its houses have none, and gating them dropped old houses
    /// (Gy's barns and manor), so there every house may be old, as before.
    /// </summary>
    public static bool MayBeOld(Building b, bool registerYears = true) =>
        AgeGateOff || !registerYears || b.YearBuilt != 0 || b.Floors == 0 || b.Floors <= 3 && b.MaxY - b.MinY >= NoYearOldFrom;

    /// <summary>A farmhouse covers at least this much in plan (house and barn under one roof: 200-600 m²), square metres.</summary>
    public const float FarmArea = 150f;

    /// <summary>A farmhouse is at least this long along its roof (the dwelling's 7 m and a barn), metres.</summary>
    public const float FarmLength = 16f;

    /// <summary>A farmhouse's ridge may stand this high over its ground (an Emmental roof reaches 18-20 m over two storeys), metres.</summary>
    public const float FarmTallest = 22f;

    /// <summary>An old village or Valais stone house is no longer than this (a longer one is a row or a block), metres.</summary>
    public const float OldLongest = 30f;

    /// <summary>
    /// A lowland place's region, or <see cref="LowlandRegion.None"/> for a town's centre or old town (they keep the town facade).
    /// A suburb or a quarter of flats keeps its region too: a village's old core often reads as one (Grens, Riddes), and
    /// <see cref="Of"/> gives a quarter of flats its farmhouses only.
    /// </summary>
    public static LowlandRegion Region(string canton, float altitude, SettlementClass place)
    {
        if (Off || canton.Length == 0) return LowlandRegion.None;
        // a Valais valley village's core is dense and its stone houses stand three and four storeys: the settlement map
        // reads Saillon's and Riddes' as a town's (#2572); Of keeps a town's newer houses out
        if (canton.Equals("VS", StringComparison.OrdinalIgnoreCase) && altitude < RegionalLooks.ChaletFrom && place != SettlementClass.OldTown)
            return LowlandRegion.ValaisValley;
        if (place is SettlementClass.CityCentre or SettlementClass.OldTown)
            return LowlandRegion.None;
        return canton.ToUpperInvariant() switch
        {
            "VS" => altitude < RegionalLooks.ChaletFrom ? LowlandRegion.ValaisValley : LowlandRegion.None,
            "GE" or "VD" or "FR" or "NE" or "JU" => LowlandRegion.Romand,
            "BE" or "SO" or "LU" or "AG" => LowlandRegion.Bernese,
            "TI" => LowlandRegion.None,
            _ => LowlandRegion.Plateau,
        };
    }

    /// <summary>
    /// A building's look in its lowland region: a farmhouse, a Valais stone house, an old village house, or none (newer,
    /// bigger, flat-roofed, or not a dwelling: barns are S27's). <paramref name="length"/> and <paramref name="width"/> are its
    /// footprint along and across its longest wall (<see cref="Extent"/>). <paramref name="farmOnly"/> (a town's quarter of flats):
    /// a farmhouse or nothing, since an old house there is a town's. <paramref name="sides"/>: how many neighbours share a side
    /// with it (<see cref="SharedSides"/>).
    /// </summary>
    public static RegionalLook Of(LowlandRegion region, Building b, bool pitched, float length, float width, bool farmOnly = false,
        int sides = 0, bool town = false, uint seed = 0, bool registerYears = true)
    {
        if (region == LowlandRegion.None || !pitched) return RegionalLook.None;
        if (region == LowlandRegion.ValaisValley) return Valais(b, length, town, seed, registerYears);
        if (b.Kind is not (BuildingKind.House or BuildingKind.Apartment or BuildingKind.Other)) return RegionalLook.None;
        if (b.YearBuilt != 0 && b.YearBuilt >= FarmBefore || !MayBeOld(b, registerYears)) return RegionalLook.None;
        // a farmhouse's roof makes it tall: its storeys count, not its ridge
        if (region is LowlandRegion.Romand or LowlandRegion.Bernese && IsFarmhouse(b, length, width, region == LowlandRegion.Bernese, sides)
            && b.MaxY - b.MinY < FarmTallest)
            return region == LowlandRegion.Romand ? RegionalLook.VaudFarm : RegionalLook.BerneseFarm;
        if (farmOnly || RegionalLooks.Big(b) || b.Floors > 3 || b.MaxY - b.MinY >= 16f || length > OldLongest) return RegionalLook.None;
        return b.YearBuilt == 0 || b.YearBuilt < OldBefore ? RegionalLook.OldVillage : RegionalLook.None;
    }

    /// <summary>A Valais valley house may stand this high over its ground (four storeys of stone under a gable), metres.</summary>
    public const float ValaisTallest = 18f;

    /// <summary>
    /// A Valais valley row may run this long: the cores' houses are built wall to wall, and swissBUILDINGS3D joins a row
    /// in one solid (Riddes' Rue du Village, 60 m), which wears the stone whole. Metres.
    /// </summary>
    public const float ValaisLongest = 64f;

    /// <summary>
    /// A Valais valley house's look (#2572, S33): <see cref="RegionalLook.ValaisStone"/>, rubble under a worn lime wash with
    /// stone quoins, for an old house of up to four storeys, a row of them too; a small old house in three
    /// (<see cref="TimberShare"/>, by its seed) is <see cref="RegionalLook.ValaisTimber"/>, larch storeys on a stone one.
    /// In a core the settlement map reads as a town's (<paramref name="town"/>), only a house from before
    /// <see cref="OldBefore"/> or of no year: Sion's and Martigny's newer flats keep the town facade.
    /// </summary>
    public static RegionalLook Valais(Building b, float length, bool town, uint seed, bool registerYears = true)
    {
        if (b.Kind is not (BuildingKind.House or BuildingKind.Apartment or BuildingKind.Other or BuildingKind.Commercial))
            return RegionalLook.None;
        if (b.YearBuilt != 0 && b.YearBuilt >= (town ? OldBefore : FarmBefore)) return RegionalLook.None;
        // a whole core joined in one solid (Saillon's walls, 160 x 90 m, 60 roof planes, filed by one of its shops): its
        // height is the hill's, not a house's, and every wall run of it wears the stone
        if (b.YearBuilt == 0 && b.Floors <= 4 && RoofPlanes(b) >= JoinedCorePlanes) return RegionalLook.ValaisStone;
        if (b.Kind == BuildingKind.Commercial || !MayBeOld(b, registerYears)) return RegionalLook.None;
        float h = b.MaxY - b.MinY;
        if (b.Floors > 4 || h >= ValaisTallest || length > ValaisLongest) return RegionalLook.None;
        bool small = b.Kind != BuildingKind.Apartment && b.Floors <= 3 && h < 13f && length <= 20f;
        return small && seed % TimberShare == 1 ? RegionalLook.ValaisTimber : RegionalLook.ValaisStone;
    }

    /// <summary>
    /// A solid with this many roof planes and no year is a core of old houses joined in one (each its own roof): Saillon's
    /// has 60, Riddes' Rue du Village row 22; a block of flats has a handful.
    /// </summary>
    public const int JoinedCorePlanes = 20;

    /// <summary>One small old Valais valley house in this many is <see cref="RegionalLook.ValaisTimber"/>.</summary>
    public const uint TimberShare = 3;

    /// <summary>
    /// A Valais valley farm building that wears a raccard's or a grange's look (#2572): a barn, granary or annex from
    /// before 1980 (or of no year), 2.5-14 m high, as <see cref="RegionalLooks.Of(RegionalLook, Building, bool, uint)"/> takes
    /// them up the side valleys.
    /// </summary>
    public static bool ValaisFarm(Building b) =>
        RegionalLooks.Farm(b) && (b.YearBuilt == 0 || b.YearBuilt < 1980) && b.MaxY - b.MinY is >= 2.5f and < 14f;

    /// <summary>
    /// An Emmental farmhouse can be as deep as it is long (house, stable and threshing floor side by side under one hip:
    /// Trub's Hochstalden, 34 x 34 m): a Bernese one this big in plan needs no long shape, square metres. A square old house
    /// of a Romand village this big is a farmhouse too rarely to take.
    /// </summary>
    public const float DeepFarmArea = 500f;

    /// <summary>
    /// A farmhouse stands under one roof: at most this many roof planes (<see cref="RoofPlanes"/>). Gy's, Grens' and
    /// Coinsins' farmhouses have 2-10; a solid of terraced village houses joined in a row has one roof a house, 14-27 in
    /// Hermance's lane (#2569).
    /// </summary>
    public const int FarmPlanes = 10;

    /// <summary>A farmhouse is at least this wide (a long narrow solid is a wall, a shed's lean-to), metres.</summary>
    public const float FarmWidth = 8f;

    /// <summary>
    /// A farmhouse shares a side with at most this many neighbours (an annex, a shed, the next farm in a village street):
    /// Hermance's terraced houses share three or four (#2569).
    /// </summary>
    public const int FarmSides = 2;

    /// <summary>
    /// A farmhouse's size and shape: big in plan, long (or, <paramref name="deep"/>, a Bernese one, very big in plan), of up
    /// to three storeys (or none counted), 8 m wide or more, under one pitched roof and not in a terrace (<paramref name="sides"/>, its neighbours
    /// sharing a side). GWR's storeys cannot tell a terrace: Hermance's 4-storey houses are recorded with 2 or 3.
    /// </summary>
    public static bool IsFarmhouse(Building b, float length, float width, bool deep = false, int sides = 0) =>
        b.Floors <= 3 && length >= FarmLength && length * width >= FarmArea
        && (length >= 1.25f * width || deep && length * width >= DeepFarmArea)
        && width >= FarmWidth && sides <= FarmSides && RoofPlanes(b) is >= 1 and <= FarmPlanes;

    /// <summary>
    /// How many roof planes a building has: its sloping faces gathered by direction (within 10°) and height (0.6 m), those of
    /// 10 m² or more. A gable roof has 2, a hip 4, a farmhouse with a lean-to or two dormers a few more.
    /// </summary>
    public static int RoofPlanes(Building b)
    {
        var t = b.Triangles;
        Span<(float X, float Y, float Z, float D, float A)> planes = stackalloc (float, float, float, float, float)[64];
        int n = 0, big = 0;
        for (int i = 0; i + 8 < t.Length; i += 9)
        {
            float ux = t[i + 3] - t[i], uy = t[i + 4] - t[i + 1], uz = t[i + 5] - t[i + 2];
            float vx = t[i + 6] - t[i], vy = t[i + 7] - t[i + 1], vz = t[i + 8] - t[i + 2];
            float nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
            float l = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
            if (l < 1e-6f || MathF.Abs(ny) < 0.2f * l || MathF.Abs(ny) > 0.98f * l) continue;   // sloping faces only
            if (ny < 0f) { nx = -nx; ny = -ny; nz = -nz; }
            nx /= l; ny /= l; nz /= l;
            float d = nx * t[i] + ny * t[i + 1] + nz * t[i + 2];
            int k = 0;
            while (k < n && !(planes[k].X * nx + planes[k].Y * ny + planes[k].Z * nz > 0.985f && MathF.Abs(planes[k].D - d) < 0.6f)) k++;
            if (k == n)
            {
                if (n == planes.Length) return planes.Length;   // a roof of this many planes is no farmhouse's anyway
                planes[n++] = (nx, ny, nz, d, 0f);
            }
            float before = planes[k].A;
            planes[k].A += l / 2f;
            if (before < 10f && planes[k].A >= 10f) big++;
        }
        return big;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BuildingTile, int[]> SidesCache = new();

    /// <summary>
    /// How many of a tile's other buildings share a side with building <paramref name="index"/>: their footprints' boxes, grown
    /// by 0.3 m, overlap along 3 m or more (a corner's touch does not count). Computed once per tile.
    /// </summary>
    public static int SharedSides(BuildingTile tile, int index) =>
        (uint)index < (uint)tile.Buildings.Count ? SidesCache.GetValue(tile, Sides)[index] : 0;

    private static int[] Sides(BuildingTile tile)
    {
        int count = tile.Buildings.Count;
        var box = new (float X0, float X1, float Z0, float Z1)[count];
        for (int i = 0; i < count; i++)
        {
            var t = tile.Buildings[i].Triangles;
            float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
            for (int j = 0; j + 2 < t.Length; j += 3)
            {
                x0 = MathF.Min(x0, t[j]); x1 = MathF.Max(x1, t[j]); z0 = MathF.Min(z0, t[j + 2]); z1 = MathF.Max(z1, t[j + 2]);
            }
            box[i] = (x0, x1, z0, z1);
        }
        // sweep along x: only boxes whose x spans meet are compared
        var order = new int[count];
        for (int i = 0; i < count; i++) order[i] = i;
        Array.Sort(order, (a, c) => box[a].X0.CompareTo(box[c].X0));
        var sides = new int[count];
        for (int a = 0; a < count; a++)
        {
            var p = box[order[a]];
            for (int c = a + 1; c < count; c++)
            {
                var q = box[order[c]];
                if (q.X0 > p.X1 + 0.6f) break;
                float ox = MathF.Min(p.X1, q.X1) - MathF.Max(p.X0, q.X0) + 0.6f, oz = MathF.Min(p.Z1, q.Z1) - MathF.Max(p.Z0, q.Z0) + 0.6f;
                if (ox > 0f && oz > 0f && MathF.Max(ox, oz) >= 3f) { sides[order[a]]++; sides[order[c]]++; }
            }
        }
        return sides;
    }

    /// <summary>Whether a look is S25's farmhouse: a dwelling at one end of the roof, the barn at the other.</summary>
    public static bool Farmhouse(RegionalLook look) => look is RegionalLook.VaudFarm or RegionalLook.BerneseFarm or RegionalLook.EngadinFarm;

    /// <summary>
    /// A footprint's axis (its longest level wall edge, as the mesh builder's) and its extent along it and across, metres.
    /// </summary>
    public static (Vector3 Axis, float Length, float Width) Extent(Building b)
    {
        var axis = Vector3.Right;
        float best = 0f;
        var t = b.Triangles;
        for (int i = 0; i + 8 < t.Length; i += 9)
        {
            // walls only: a roof's or a floor's diagonal is level too
            float ux = t[i + 3] - t[i], uy = t[i + 4] - t[i + 1], uz = t[i + 5] - t[i + 2];
            float vx = t[i + 6] - t[i], vy = t[i + 7] - t[i + 1], vz = t[i + 8] - t[i + 2];
            float nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
            if (MathF.Abs(ny) > 0.3f * MathF.Sqrt(nx * nx + ny * ny + nz * nz)) continue;
            for (int k = 0; k < 3; k++)
            {
                int p = i + k * 3, q = i + (k + 1) % 3 * 3;
                float ex = t[q] - t[p], ey = t[q + 1] - t[p + 1], ez = t[q + 2] - t[p + 2];
                float l = MathF.Sqrt(ex * ex + ez * ez);
                if (l > best && MathF.Abs(ey) < 0.2f * l) { best = l; axis = new Vector3(ex / l, 0f, ez / l); }
            }
        }
        var across = new Vector3(-axis.Z, 0f, axis.X);
        var (along, alongL, acrossL) = (axis, Span(t, axis), Span(t, across));
        if (t.Length < 9) return (axis, 0f, 0f);
        // a long wall drawn in pieces can leave a gable's edge the longest: the axis is the footprint's longer side
        var (ax, len, wid) = alongL >= acrossL ? (along, alongL, acrossL) : (across, acrossL, alongL);
        // a nearly square one (a deep Emmental farmhouse) goes by its roof's ridge, its top level edge, where it has one
        if (len < 1.25f * wid && Ridge(b) is { } ridge)
            (ax, len, wid) = (ridge, Span(t, ridge), Span(t, new Vector3(-ridge.Z, 0f, ridge.X)));
        return (ax, len, wid);
    }

    /// <summary>The direction of a roof's longest level edge within 0.3 m of its top on a sloping face, or null (a flat or pointed roof).</summary>
    private static Vector3? Ridge(Building b)
    {
        var t = b.Triangles;
        Vector3? ridge = null;
        float best = 2f;
        for (int i = 0; i + 8 < t.Length; i += 9)
        {
            // roof faces only: a wall's top edge is level too
            float ux = t[i + 3] - t[i], uy = t[i + 4] - t[i + 1], uz = t[i + 5] - t[i + 2];
            float vx = t[i + 6] - t[i], vy = t[i + 7] - t[i + 1], vz = t[i + 8] - t[i + 2];
            float nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
            if (MathF.Abs(ny) < 0.2f * MathF.Sqrt(nx * nx + ny * ny + nz * nz)) continue;
            for (int k = 0; k < 3; k++)
            {
                int p = i + k * 3, q = i + (k + 1) % 3 * 3, r = i + (k + 2) % 3 * 3;
                // a sloping face's top edge: a flat roof's diagonal is no ridge
                if (t[p + 1] < b.MaxY - 0.3f || t[q + 1] < b.MaxY - 0.3f || t[r + 1] > b.MaxY - 1f) continue;
                float ex = t[q] - t[p], ez = t[q + 2] - t[p + 2], l = MathF.Sqrt(ex * ex + ez * ez);
                if (l > best) { best = l; ridge = new Vector3(ex / l, 0f, ez / l); }
            }
        }
        return ridge;
    }

    private static float Span(float[] t, Vector3 axis)
    {
        float a0 = float.MaxValue, a1 = float.MinValue;
        for (int i = 0; i + 2 < t.Length; i += 3)
        {
            float a = t[i] * axis.X + t[i + 2] * axis.Z;
            a0 = MathF.Min(a0, a); a1 = MathF.Max(a1, a);
        }
        return a1 - a0;
    }

    /// <summary>
    /// Where a farmhouse's dwelling ends and its barn begins: <paramref name="at"/>, a coordinate along
    /// <paramref name="axis"/>, and the barn's side of it (+1: larger coordinates). The dwelling takes the end its front door
    /// is nearer, or with no door the end that looks south (the sunny gable a farmhouse's rooms face; +z is south), 40 % of the
    /// length, 7 to 14 m.
    /// </summary>
    public readonly record struct FarmSplit(Vector3 Axis, float At, float BarnSide);

    /// <summary>
    /// A farmhouse's split from its axis, its extent along it (<paramref name="from"/> to <paramref name="to"/>) and where along
    /// it its front door is (<paramref name="door"/>, null for none).
    /// </summary>
    public static FarmSplit Split(Vector3 axis, float from, float to, float? door = null)
    {
        float dwelling = Math.Clamp(0.4f * (to - from), 7f, 14f);
        // the door's end, else the end axis points to if it points south (z > 0)
        bool atTo = door is { } d ? d - from > to - d : axis.Z >= 0f;
        return atTo ? new FarmSplit(axis, to - dwelling, -1f) : new FarmSplit(axis, from + dwelling, +1f);
    }

    /// <summary>The dress code a look's wall carries (<see cref="RegionalLooks.DressBase"/> + its value).</summary>
    public static int Dress(RegionalLook look) => RegionalLooks.DressBase + (int)look;

    /// <summary>
    /// A lowland look's wall frame, CUSTOM0.w: minus (its dress x 1000 + the barn's place on this wall run). The barn's place
    /// is in facade u: under 499, the barn is where u is past it; 500 + s, where u is short of s; 499 nowhere (the dwelling's
    /// gable); 999 the whole run (the barn's gable). The shader's <c>lowland_barn</c> reads it. A look with no barn carries
    /// the run's <paramref name="length"/> in facade u instead (up to 998), where an old house's corner stones go.
    /// </summary>
    public static float Frame(RegionalLook look, FarmSplit? split, Vector3 tangent, float start, float scale, Vector3 centroid, float length = 0f)
    {
        float place = Farmhouse(look) ? 0f : Math.Clamp(length * (scale > 0f ? scale : 1f), 0f, 998f);
        if (split is { } s && Farmhouse(look))
        {
            float along = tangent.X * s.Axis.X + tangent.Z * s.Axis.Z;
            float c = centroid.X * s.Axis.X + centroid.Z * s.Axis.Z;
            if (MathF.Abs(along) >= 0.7f)
            {
                // a long wall: where its line crosses the split, from a point on it (the triangle's middle)
                float cross = centroid.X * tangent.X + centroid.Z * tangent.Z + (s.At - c) / along;
                float u = Math.Clamp((cross - start) * (scale > 0f ? scale : 1f), 0.01f, 498f);
                // the barn's door needs room on this wall: a split on a whole metre has one, on a half metre none
                // (the shader's lowland_door_h), so the door never runs past the wall's corner (Gy, #2569)
                bool barnPast = along * s.BarnSide > 0f;
                float run = length * (scale > 0f ? scale : 1f);
                float room = barnPast ? (run > 0f ? run - u : float.MaxValue) : u;
                u = room >= DoorRoom(look) ? MathF.Max(MathF.Round(u), 1f) : MathF.Floor(u) + 0.5f;
                place = barnPast ? u : 500f + u;
            }
            else
                place = (c - s.At) * s.BarnSide > 0f ? 999f : 499f;
        }
        return -(Dress(look) * 1000f + place);
    }

    /// <summary>
    /// The barn wall a farmhouse's door needs past the split, metres: the door's middle (2.9 m in, an Engadin gate's 2.0 m),
    /// half its width (1.8, 1.5) and its surround (0.25, 0.35), as <c>lowland_door_h</c> draws it.
    /// </summary>
    public static float DoorRoom(RegionalLook look) => look == RegionalLook.EngadinFarm ? 2.0f + 1.5f + 0.35f : 2.9f + 1.8f + 0.25f;

    /// <summary>Whether the shader draws a door on a wall whose barn place is <paramref name="place"/> (a split on a whole metre).</summary>
    public static bool Door(float place) =>
        place > 0f && place < 998.5f && !(place > 498.5f && place < 499.5f) && MathF.Abs(place - MathF.Floor(place) - 0.5f) >= 0.25f;

    /// <summary>Whether the shader draws a barn at facade <paramref name="u"/> of a wall whose barn place is <paramref name="place"/>.</summary>
    public static bool Barn(float place, float u) =>
        place > 998.5f || (place < 498.5f ? place > 0f && u > place : place > 499.5f && u < place - 500f);
}
