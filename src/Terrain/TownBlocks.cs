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

    /// <summary>Re-reads the tile's town blocks as <see cref="BuildingKind.Other"/>; returns how many.</summary>
    public static int Apply(BuildingTile tile)
    {
        if (Off) return 0;
        SettlementMap? map = null;
        int count = 0;
        for (int i = 0; i < tile.Buildings.Count; i++)
        {
            var b = tile.Buildings[i];
            if (!Minor(b.Kind) || b.MaxY - b.MinY < MinWallM) continue;
            map ??= SettlementMap.For(tile, tile.Id);
            var (x, z, _) = SettlementMap.Footprint(b);
            if (!Reads(b.Kind, b.MaxY - b.MinY, map.At(x, z))) continue;
            tile.Buildings[i] = new Building
            {
                Kind = BuildingKind.Other, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors,
                MinY = b.MinY, MaxY = b.MaxY, Triangles = b.Triangles, FloorLift = b.FloorLift,
            };
            count++;
        }
        return count;
    }

    /// <summary>Whether a solid of this recorded kind and wall height, standing in this place, is read as a town block.</summary>
    public static bool Reads(BuildingKind kind, float wallM, SettlementClass place) => Minor(kind) && wallM >= MinWallM && Town(place);

    /// <summary>The kinds that blank a wall: no storeys, or a garage's stripe.</summary>
    public static bool Minor(BuildingKind kind) =>
        kind is BuildingKind.Annex or BuildingKind.Garage or BuildingKind.Industrial or BuildingKind.Agricultural;

    /// <summary>The places whose street walls always have windows and doors.</summary>
    public static bool Town(SettlementClass place) =>
        place is SettlementClass.CityResidential or SettlementClass.CityCentre or SettlementClass.OldTown;
}
