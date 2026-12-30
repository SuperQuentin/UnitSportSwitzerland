namespace UnitSport.Terrain.Format;

/// <summary>
/// Building kind, from swissBUILDINGS3D <c>OBJEKTART</c> combined with the GWR building
/// category (<c>GKAT</c>) where a cadastre match exists.
/// </summary>
public enum BuildingKind : byte
{
    House = 0,        // GKLAS 1110/1121 — one or two dwellings
    Apartment = 1,    // 1122/1130/1275 — three or more dwellings, communal housing
    Commercial = 2,   // 1211-1231 — hotels, offices, retail, restaurants
    Industrial = 3,   // 1241/1251/1252 — works, silos, warehouses
    Agricultural = 4, // 1271/1276/1277/1278 — barns, animal sheds, greenhouses
    Sacral = 5,       // 1272 — churches, chapels
    Civic = 6,        // 1261-1265/1273 — schools, hospitals, sport, monuments
    Annex = 7,        // 1274 — other minor structures (and BD TOPO "Annexe")
    UnderConstruction = 8,
    Other = 9,
    Garage = 10,      // 1242 — garages (v2; v1 files carry them as Annex)
}

/// <summary>
/// One building: a triangle soup in tile-local metres (X east, Y altitude, Z south),
/// plus the cadastre facts we chose to keep. Vertices are not indexed — the source is
/// already a TIN with per-face vertices, so indexing would save little.
/// </summary>
public sealed class Building
{
    public BuildingKind Kind { get; init; }
    public uint Egid { get; init; }        // 0 when no cadastre match
    public ushort YearBuilt { get; init; } // 0 when unknown
    public byte Floors { get; init; }      // 0 when unknown

    /// <summary>
    /// The register's dwellings under the solid's roof (#3305): what <see cref="TownBlockRule"/> reads a home from. 0 means none
    /// only where the tile knows them (<see cref="BuildingTile.RegisterDwellings"/>). Every copy hands it on.
    /// </summary>
    public ushort Dwellings { get; init; }
    public float MinY { get; init; }
    public float MaxY { get; init; }
    public required float[] Triangles { get; init; } // 9 floats per triangle

    /// <summary>
    /// How far the ground floor stands over <see cref="MinY"/>, m (#2271): the preprocessor seats a solid 0.8 m under its
    /// footprint's median ground, so the floor is lifted to the street walked in front of it. Not in the tile's bytes:
    /// set once as the tile is loaded, at the top of every peer's chain (<c>FloorLift.Apply</c> in the game), 0 elsewhere.
    /// </summary>
    public float FloorLift { get; set; }

    /// <summary>
    /// Whether it is a housing-estate block and its form (#2675, <see cref="EstateRule"/>): set once as the tile or leaf is
    /// loaded, from its record and the register doors on it, on every peer alike; never stored in a file.
    /// </summary>
    public EstateRule.Form Estate { get; set; }

    /// <summary>
    /// An estate block's street entrances in the register (#3145), each its x and z in the solid's own frame, one a house number:
    /// where its stairwells' doors go. Set with <see cref="Estate"/>, empty on every other building; never stored in a file.
    /// </summary>
    public float[] EntrancePoints { get; set; } = [];

    /// <summary>What is left of it is a control tower's shaft (#2965): the lift's door is its way in, it has no front door. Not in the tile.</summary>
    public bool Shaft { get; init; }

    /// <summary>A street runs through it (#3056, <see cref="StreetPassages"/>): it is open there, and has no door and no rooms.</summary>
    public bool Passage => Lining > 0;

    /// <summary>How many of its triangles, the last ones, are such a passage's side walls and ceiling. Not in the tile: every copy hands it on.</summary>
    public int Lining { get; init; }

    /// <summary>The ground floor's level: <see cref="MinY"/> plus <see cref="FloorLift"/>.</summary>
    public float FloorY => MinY + FloorLift;

    public int TriangleCount => Triangles.Length / 9;

    /// <summary>Its own solid's triangles, the first ones, without a passage's <see cref="Lining"/>: what reads roofs and eaves stops here, or takes the passage's ceiling for one.</summary>
    public int ShellCount => TriangleCount - Lining;

    /// <summary>
    /// Whether the plan point (tile-local X east, Z south) lies on the solid's real footprint, not
    /// just its box: inside one of its roof or floor triangles seen from above (walls are lines in
    /// plan and are skipped). Two solids never share a footprint, so at most one covers a point.
    /// </summary>
    public bool Covers(float x, float z)
    {
        var t = Triangles;
        for (int i = 0; i + 8 < t.Length; i += 9)
        {
            float ax = t[i], az = t[i + 2], bx = t[i + 3], bz = t[i + 5], cx = t[i + 6], cz = t[i + 8];
            float area = (bx - ax) * (cz - az) - (bz - az) * (cx - ax);
            if (MathF.Abs(area) < 0.01f) continue; // a wall, edge-on from above
            float d0 = (bx - ax) * (z - az) - (bz - az) * (x - ax);
            float d1 = (cx - bx) * (z - bz) - (cz - bz) * (x - bx);
            float d2 = (ax - cx) * (z - cz) - (az - cz) * (x - cx);
            if (area > 0 ? d0 >= 0 && d1 >= 0 && d2 >= 0 : d0 <= 0 && d1 <= 0 && d2 <= 0) return true;
        }
        return false;
    }
}

public sealed class BuildingTile
{
    public TileId Id { get; init; }
    public required List<Building> Buildings { get; init; }

    /// <summary>
    /// The rules profile of the leaf the tile came from (#2216, <see cref="CubeLeaf.Profile"/>): not in the tile's bytes, set
    /// as a leaf's buildings are read. The builders take their house catalogue from it (<c>RulesProfile.Of(Profile).Houses</c>);
    /// Switzerland for an LV95 tile.
    /// </summary>
    public RulesProfileId Profile { get; set; }

    /// <summary>
    /// Whether the buildings carry the register's ages (#2775): built since then with the GWR, or given them by
    /// <c>--building-years</c>. Each Swiss building's <see cref="Building.YearBuilt"/> is then its exact year (GBAUJ) and
    /// <see cref="Periods"/> holds the raw periods beside it. In the body's flags word, which older readers skip.
    /// </summary>
    public bool RegisterYears { get; set; }

    /// <summary>
    /// The register's raw period (GBAUP code 8011-8023) by EGID (#2775), for the buildings that have one; never folded
    /// into <see cref="Building.YearBuilt"/>. A block after the records (<see cref="BuildingFormat.PeriodsFlag"/>) that
    /// older readers never reach; null in a file from before.
    /// </summary>
    public Dictionary<uint, ushort>? Periods { get; set; }

    /// <summary>
    /// Whether the solids carry the register's dwellings (<see cref="Building.Dwellings"/>, #3305): built with the GWR since then.
    /// A block after the periods (<see cref="BuildingFormat.DwellingsFlag"/>), by solid and not by EGID: a merged solid holds
    /// several register buildings. False in a file from before, where the residential doors decide alone.
    /// </summary>
    public bool RegisterDwellings { get; set; }

    /// <summary>
    /// The settlement classes the leaf build sampled from the flat world over this tile (#2697, <see cref="LeafSettlement"/>):
    /// not in the tile's bytes, set as a leaf's buildings are read and carried to its stand-in. <see cref="SettlementMap.Of"/>
    /// takes them over the tile's own buildings; null (an LV95 tile, a leaf built before them) computes the map as before.
    /// </summary>
    public SettlementClass[]? Settlement { get; set; }

    /// <summary>
    /// Each solid's houses where it is a row of them (#2711, <see cref="HouseRowRule.Rows"/>): not in the tile's bytes, read from
    /// the register's entrances where every peer loads the tile, so a shop front ends short of the house next door on all of
    /// them alike (#2715). Null without a row or without addresses.
    /// </summary>
    public HouseRowRule.House[]?[]? Houses { get; set; }

    /// <summary>
    /// This tile with other buildings (clipped, or shifted into another frame under <paramref name="id"/>) and everything else it
    /// knows (#3080): the one way to copy a tile, so a copy never forgets its settlement classes, its periods or its rules
    /// profile. Not <see cref="Houses"/>, which go by the buildings' indices: they are read again from the addresses.
    /// </summary>
    public BuildingTile With(List<Building> buildings, TileId? id = null) => new()
    {
        Id = id ?? Id, Buildings = buildings, Profile = Profile, RegisterYears = RegisterYears, Periods = Periods, RegisterDwellings = RegisterDwellings, Settlement = Settlement,
    };
}

public static class BuildingFormat
{
    /// <summary>"USBD" little-endian.</summary>
    public const uint Magic = 0x44425355;

    /// <summary>
    /// 2 = same layout as 1, but GKLAS 1242 is <see cref="BuildingKind.Garage"/> instead of
    /// Annex. Decoders accept both; a client cache must refetch anything older.
    /// </summary>
    public const ushort Version = 2;
    public const ushort MinVersion = 1;

    /// <summary>The body's flags word (once reserved, always 0): the buildings carry the register's years (#2775).</summary>
    public const uint RegisterYearsFlag = 1;

    /// <summary>The body's flags word: the periods block follows the records (#2775, <see cref="BuildingTile.Periods"/>).</summary>
    public const uint PeriodsFlag = 2;

    /// <summary>The body's flags word: the dwellings block follows the periods (#3305, <see cref="BuildingTile.RegisterDwellings"/>).</summary>
    public const uint DwellingsFlag = 4;
    public const int HeaderSize = 24;

    public static string FileName(TileId id) => $"buildings_{id.E}_{id.N}.bldg";

    /// <summary>
    /// Classifies a building from the swissBUILDINGS3D object type and the GWR building
    /// *class* (GKLAS). Note GKLAS, not GKAT: the category field only says whether a
    /// building is residential at all, so using it would label every village house as an
    /// apartment block. Dwelling count is the fallback when GKLAS is missing.
    /// </summary>
    public static BuildingKind Classify(string? objektart, int? gklas, int? dwellings)
    {
        switch (objektart)
        {
            case "Im Bau": return BuildingKind.UnderConstruction;
            case "Kapelle" or "Sakrales Gebaeude": return BuildingKind.Sacral;
            case "Lagertank": return BuildingKind.Industrial;
            case "Treibhaus": return BuildingKind.Agricultural;
        }

        return gklas switch
        {
            1110 or 1121 => BuildingKind.House,
            1122 or 1130 or 1275 => BuildingKind.Apartment,
            1211 or 1212 or 1220 or 1230 or 1231 => BuildingKind.Commercial,
            1241 or 1251 or 1252 => BuildingKind.Industrial,
            1261 or 1262 or 1263 or 1264 or 1265 or 1273 => BuildingKind.Civic,
            1271 or 1276 or 1277 or 1278 => BuildingKind.Agricultural,
            1272 => BuildingKind.Sacral,
            1242 => BuildingKind.Garage,
            1274 => BuildingKind.Annex,
            _ => dwellings switch
            {
                > 2 => BuildingKind.Apartment,
                > 0 => BuildingKind.House,
                _ => BuildingKind.Other,
            },
        };
    }
}
