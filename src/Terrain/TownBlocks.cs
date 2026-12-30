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
/// A low one stays what it is: a real garage row, shed or workshop in a courtyard. Outside towns a solid is read only when it
/// holds other buildings' entrances (#2672, a block of houses under a minor record): a barn in a village, a works in an
/// industrial zone stay blank. The rule itself is <see cref="TownBlockRule"/>, which the leaf build runs too.
/// <c>--no-townblocks</c> turns it off (the "before" of #2385's shots).
/// </summary>
public static class TownBlocks
{
    /// <summary>The least wall a re-read solid has, m: <see cref="TownBlockRule.MinWallM"/>.</summary>
    public const float MinWallM = TownBlockRule.MinWallM;

    /// <summary><c>--no-townblocks</c>; read on first use (the unit tests have no Godot arguments, and set it).</summary>
#if GODOT
    public static bool Off { get => _off ??= CmdArgs.Has("--no-townblocks"); set => _off = value; }
#else
    public static bool Off { get => _off ?? false; set => _off = value; }
#endif
    private static bool? _off;

    /// <summary>
    /// Reads the tile's town blocks, and its blocks of houses under a minor record (#2672) when its register entrances are
    /// given, as <see cref="BuildingKind.Other"/>, and its village barns filed as garages as <see cref="BuildingKind.Agricultural"/>
    /// (#2531); returns how many (<see cref="TownBlockRule.Apply"/>).
    /// </summary>
    public static int Apply(BuildingTile tile, AddressTile? addresses = null)
    {
        TownWorks.Note(tile, addresses?.Entrances);   // which works stay plain (#3036)
        int n = Off ? 0 : TownBlockRule.Apply(tile, addresses?.Entrances, barns: !RegionalLooks.LowlandOff);
        // the estate blocks (#2675), after the kinds are read: keyed by each building, on a tile or a leaf's stand-in alike
        // and on the leaves every building's own entrances, for its main door (#3267): a leaf carries its addresses, so each peer has the
        // same at once; a flat tile's are a file of their own that may fail to load on one side, and its doors stay as they were
        if (!EstatesOff) EstateRule.Mark(tile.Buildings, addresses?.Entrances, mains: Leaves.LeafStandIn.IsStandIn(tile.Id));
        return n;
    }

    /// <summary><c>--no-estates</c>: no building is read as an estate block (#2675), the before half of a pair.</summary>
#if GODOT
    public static bool EstatesOff { get => _estatesOff ??= CmdArgs.Has("--no-estates"); set => _estatesOff = value; }
#else
    public static bool EstatesOff { get => _estatesOff ?? false; set => _estatesOff = value; }
#endif
    private static bool? _estatesOff;

    /// <summary>Whether <see cref="Apply"/> could read anything in the tile again, so its entrances are worth loading.</summary>
    public static bool WantsEntrances(BuildingTile tile) =>
        !Off && TownBlockRule.Candidates(tile) || !EstatesOff && EstateRule.Wants(tile.Buildings);

    /// <summary>Whether a solid filed as a garage, standing outside a town, is read as a barn (<see cref="TownBlockRule.ReadsBarn"/>).</summary>
    public static bool ReadsBarn(BuildingKind kind, float wallM, SettlementClass place, int year = 0) =>
        !RegionalLooks.LowlandOff && TownBlockRule.ReadsBarn(kind, wallM, place, year);

    /// <summary>Whether a solid of this recorded kind and wall height, standing in this place, is read as a town block.</summary>
    public static bool Reads(BuildingKind kind, float wallM, SettlementClass place) => TownBlockRule.Reads(kind, wallM, place);

    /// <summary>The kinds that blank a wall: no storeys, or a garage's stripe.</summary>
    public static bool Minor(BuildingKind kind) => TownBlockRule.Minor(kind);

    /// <summary>The places whose street walls always have windows and doors.</summary>
    public static bool Town(SettlementClass place) => TownBlockRule.Town(place);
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
    /// roof's frame kind is positive, so every test of a roof's kind still reads a dressed wall as a wall. A wall with
    /// blinds (#3253, <see cref="WindowBlinds"/>) adds <see cref="BlindsStep"/> times its <see cref="WindowBlinds.From"/> to
    /// the dress (9-13 and 17-21; a village look's 100 and up is apart), a plain wall's dress 0.
    /// </summary>
    public static float DressFrame(FacadeDress dress, float lengthU, WindowBlinds.From blinds = WindowBlinds.From.None) =>
        dress == FacadeDress.None && blinds == WindowBlinds.From.None ? 0f
            : -(((int)dress + BlindsStep * (int)blinds) * 1000f + System.Math.Clamp(lengthU, 0f, 999f));

    /// <summary>What a wall's blinds add to its dress code in <see cref="DressFrame"/> (the shader: <c>floor(dress / 8)</c>).</summary>
    public const int BlindsStep = 8;

    /// <summary>The dress and the blinds back from a wall's <see cref="DressFrame"/> (the shader's vertex stage, in C#).</summary>
    public static (FacadeDress Dress, WindowBlinds.From Blinds, float LengthU) ReadFrame(float w)
    {
        float rw = System.MathF.Max(-w, 0f);
        int code = (int)System.MathF.Floor(rw / 1000f + 1e-4f);
        float len = rw - code * 1000f;
        if (code >= 100) return (FacadeDress.None, WindowBlinds.From.None, len);
        return ((FacadeDress)(code % BlindsStep), (WindowBlinds.From)(code / BlindsStep), len);
    }
}

/// <summary>
/// How a town block's facade is dressed (#2459), by its era. <see cref="Historic"/>: a 19th-century block (built before
/// <see cref="TownBlocks.HistoricBefore"/>, or an old town's of no known year), with moulded window surrounds, keystone
/// lintels, a broad string course over the ground floor, quoins at its corners and a deep moulded cornice.
/// <see cref="Interwar"/> (before <see cref="TownBlocks.InterwarBefore"/>): flat surrounds, a plain string course, a
/// plainer cornice. <see cref="Modern"/>: a thin slab edge at the roof, nothing on the walls. <see cref="None"/>: not a
/// town block (a village, a chalet, a works, a church), whose walls keep their own look. <see cref="EstateBand"/> and
/// <see cref="EstateLoggia"/>: a housing estate's block (#2675, <see cref="EstateRule"/>), its concrete parapet along every
/// storey over the ground floor, and on a loggia block the recess behind it and a fin every two window columns.
/// </summary>
public enum FacadeDress { None = 0, Modern = 1, Interwar = 2, Historic = 3, EstateBand = 4, EstateLoggia = 5 }
