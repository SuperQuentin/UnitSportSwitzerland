using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Town blocks the cadastre files as a shed, a garage, a works or a barn (#2385, street life S14). swissBUILDINGS3D often
/// draws a whole old-town or city block as one solid, and the GWR record matched to it can be a minor one inside it: an
/// annex (GKLAS 1274), a garage (1242), a works (1251). The kind then blanked every wall of the block: an annex or a works
/// has no storeys (<see cref="BuildingMeshBuilder.Storeys"/>), a garage wears its painted stripe. That gave 18-35 m walls with
/// no window or door on the streets of Geneva's old town and Pâquis, Nyon, Carouge, Lutry and Lausanne's old town.
/// <para>
/// In a town (S1's <see cref="SettlementClass.CityResidential"/>, <see cref="SettlementClass.CityCentre"/> and
/// <see cref="SettlementClass.OldTown"/>) such a solid at least <see cref="MinWallM"/> high is read as
/// <see cref="BuildingKind.Other"/>, a building of unknown use: storeys, windows, doors, and flats inside when it is big.
/// The tile's entry is replaced by a copy as it is loaded, at the top of every peer's chain (<c>CachingChunkSource</c>), before
/// the floor lift and before anything keeps the building, so every system reads one kind. The settlement map is the one of the
/// tile as stored (it is computed first and kept with the tile), so the rule cannot feed back into it.
/// </para>
/// A low one stays what it is: a real garage row, shed or workshop in a courtyard. Outside towns nothing changes: a barn in
/// a village, a works in an industrial zone. <c>--no-townblocks</c> turns it off (the "before" of #2385's shots).
/// </summary>
public static class TownBlocks
{
    /// <summary>
    /// The least wall a re-read solid has, m (its <see cref="Building.MaxY"/> over <see cref="Building.MinY"/>, the base
    /// 0.8 m under the ground included): two storeys and a roof. Lutry's and Nyon's garage rows stand at 6 m and keep theirs.
    /// </summary>
    public const float MinWallM = 7f;

    /// <summary><c>--no-townblocks</c>; read on first use (the unit tests have no Godot arguments, and set it).</summary>
#if GODOT
    public static bool Off { get => _off ??= CmdArgs.Has("--no-townblocks"); set => _off = value; }
#else
    public static bool Off { get => _off ?? false; set => _off = value; }
#endif
    private static bool? _off;

    /// <summary>Re-reads the tile's town blocks as <see cref="BuildingKind.Other"/> and its village barns filed as garages as <see cref="BuildingKind.Agricultural"/> (#2531); returns how many.</summary>
    public static int Apply(BuildingTile tile)
    {
        if (Off) return 0;
        SettlementMap? map = null;
        int count = 0;
        for (int i = 0; i < tile.Buildings.Count; i++)
        {
            var b = tile.Buildings[i];
            // a kind the cadastre gave a GWR record (#2672): a generated house (an earth leaf's, which no tile flag marks) and a
            // tank or greenhouse that only swissBUILDINGS3D files have none, and keep their kind
            if (!Minor(b.Kind) || b.Egid == 0 || b.MaxY - b.MinY < Math.Min(MinWallM, RemiseWallM)) continue;
            map ??= SettlementMap.For(tile, tile.Id);
            var (x, z, _) = SettlementMap.Footprint(b);
            var place = map.At(x, z);
            var kind = Reads(b.Kind, b.MaxY - b.MinY, place) ? BuildingKind.Other
                : ReadsBarn(b.Kind, b.MaxY - b.MinY, place, b.YearBuilt) ? BuildingKind.Agricultural
                : b.Kind;
            if (kind == b.Kind) continue;
            tile.Buildings[i] = new Building
            {
                Kind = kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors,
                MinY = b.MinY, MaxY = b.MaxY, Triangles = b.Triangles, FloorLift = b.FloorLift,
            };
            count++;
        }
        return count;
    }

    /// <summary>
    /// The least wall a village's "garage" has to be read as a barn (#2531, S27), m, base included: a garage, even a double
    /// one under a pitched roof, stands under 5.5 m with its base (0.8 m under the ground); Gy's barns filed as 1242 stand at
    /// 6.5 to 10 m. One built before <see cref="RemiseBefore"/> is an old remise from <see cref="RemiseWallM"/> (Coinsins' of
    /// 1850 at 6.0 m): nobody built a car garage then.
    /// </summary>
    public const float BarnWallM = 5.5f, RemiseWallM = 4f;

    /// <summary>A "garage" built before this year is a remise, a cart shed or a small barn (#2531).</summary>
    public const int RemiseBefore = 1920;

    /// <summary>
    /// Whether a solid filed as a garage, standing outside a town, is read as a barn (#2531, S27). In villages the GWR record
    /// matched to a whole barn or farm wing is often a garage inside it (GKLAS 1242, 36-51 m², in a 10 m solid of 700 m² at
    /// Gy), or an old remise filed as one (Coinsins', 1730 and 1850): it wore the garage's red band, roller door and shop.
    /// Read as <see cref="BuildingKind.Agricultural"/>, it gets a barn's look (<see cref="RegionalLooks.LowlandBarn"/>), its
    /// pair of barn doors, and no garage shop. A town's is <see cref="Reads"/>' block; a low one stays a garage.
    /// </summary>
    public static bool ReadsBarn(BuildingKind kind, float wallM, SettlementClass place, int year = 0) =>
        !RegionalLooks.LowlandOff && kind == BuildingKind.Garage && !Town(place) && place != SettlementClass.Suburb
        && (wallM >= BarnWallM || year is > 0 and < RemiseBefore && wallM >= RemiseWallM);

    /// <summary>Whether a solid of this recorded kind and wall height, standing in this place, is read as a town block.</summary>
    public static bool Reads(BuildingKind kind, float wallM, SettlementClass place) => Minor(kind) && wallM >= MinWallM && Town(place);

    /// <summary>The kinds that blank a wall: no storeys, or a garage's stripe.</summary>
    public static bool Minor(BuildingKind kind) =>
        kind is BuildingKind.Annex or BuildingKind.Garage or BuildingKind.Industrial or BuildingKind.Agricultural;

    /// <summary>The places whose street walls always have windows and doors.</summary>
    public static bool Town(SettlementClass place) =>
        place is SettlementClass.CityResidential or SettlementClass.CityCentre or SettlementClass.OldTown;
    /// <summary>The years a town block's dress changes at (<see cref="FacadeDress"/>, #2459).</summary>
    public const int HistoricBefore = 1920, InterwarBefore = 1960;

    /// <summary>
    /// A building's facade dress (<see cref="FacadeDress"/>, #2459): a town block (<see cref="Town"/>) of flats, shops,
    /// offices, a public building, a house or a block of unknown use (<see cref="Reads"/>) by its year; anything else none.
    /// A block of no known year is historic in an old town and interwar elsewhere in town.
    /// </summary>
    public static FacadeDress DressOf(int year, BuildingKind kind, SettlementClass place)
    {
        if (!Town(place)) return FacadeDress.None;
        if (kind is not (BuildingKind.Apartment or BuildingKind.Commercial or BuildingKind.Civic or BuildingKind.House or BuildingKind.Other))
            return FacadeDress.None;
        if (year == 0) return place == SettlementClass.OldTown ? FacadeDress.Historic : FacadeDress.Interwar;
        return year < HistoricBefore ? FacadeDress.Historic : year < InterwarBefore ? FacadeDress.Interwar : FacadeDress.Modern;
    }

    /// <summary>
    /// A wall triangle's CUSTOM0.w for the shader: 0 without a dress, else minus (the dress x 1000 plus the run's length
    /// in facade u, at most 999), so the shader finds the run's far corner for its quoins. A wall's w was always 0 and a
    /// roof's frame kind is positive, so every test of a roof's kind still reads a dressed wall as a wall.
    /// </summary>
    public static float DressFrame(FacadeDress dress, float lengthU) =>
        dress == FacadeDress.None ? 0f : -((int)dress * 1000f + System.Math.Clamp(lengthU, 0f, 999f));
}

/// <summary>
/// How a town block's facade is dressed (#2459), by its era. <see cref="Historic"/>: a 19th-century block (built before
/// <see cref="TownBlocks.HistoricBefore"/>, or an old town's of no known year), with moulded window surrounds, keystone
/// lintels, a broad string course over the ground floor, quoins at its corners and a deep moulded cornice.
/// <see cref="Interwar"/> (before <see cref="TownBlocks.InterwarBefore"/>): flat surrounds, a plain string course, a
/// plainer cornice. <see cref="Modern"/>: a thin slab edge at the roof, nothing on the walls. <see cref="None"/>: not a
/// town block (a village, a chalet, a works, a church), whose walls keep their own look.
/// </summary>
public enum FacadeDress { None = 0, Modern = 1, Interwar = 2, Historic = 3 }
