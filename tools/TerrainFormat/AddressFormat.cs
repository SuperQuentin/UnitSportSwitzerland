using System.Text;

namespace UnitSport.Terrain.Format;

/// <summary>
/// One building entrance's address (#2462): the house number and the street it is on, from the federal register of buildings
/// (GWR, table <c>entrance</c>: <c>DEINR</c>, <c>STRNAME</c>, <c>DKODE</c>/<c>DKODN</c>). Keyed by the building's
/// <see cref="Building.Egid"/>, which the building tiles carry in both builds; the position is the entrance's point in the
/// tile's own frame (x east, z south, metres), the frame its buildings and roads are in.
/// </summary>
/// <param name="Street">Index into <see cref="AddressTile.Streets"/>.</param>
/// <param name="Number">As the register writes it: "12", "12a", "3bis", a secondary building's "33.1".</param>
/// <param name="Year">The building's year of construction (#2724), coded by <see cref="EntranceYear"/>: unknown, a year, or a
/// GWR period kept as its middle with the period flag.</param>
/// <param name="Class">The building's GWR class (GKLAS, <see cref="EntranceClass"/>); <see cref="EntranceClass.Unknown"/> when
/// the register has none or the file predates version 2.</param>
public readonly record struct Entrance(uint Egid, ushort Street, string Number, float X, float Z,
    ushort Year = EntranceYear.Unknown, ushort Class = EntranceClass.Unknown);

/// <summary>
/// An entrance's building year (#2724): <see cref="Unknown"/>, a year (GWR <c>GBAUJ</c>), or a period (<c>GBAUP</c>, 1919-1945
/// and so on) kept as its middle year with <see cref="PeriodFlag"/>, so a rule comparing years can tell a period from a
/// precise year (<see cref="Range"/>).
/// </summary>
public static class EntranceYear
{
    public const ushort Unknown = 0;
    public const ushort PeriodFlag = 0x8000;

    // GBAUP codes 8011-8023: their first and last years (the first open below, the last open above, both bounded here)
    private static readonly (int From, int To)[] Periods =
    [
        (1500, 1918), (1919, 1945), (1946, 1960), (1961, 1970), (1971, 1980), (1981, 1985), (1986, 1990), (1991, 1995),
        (1996, 2000), (2001, 2005), (2006, 2010), (2011, 2015), (2016, 2030),
    ];

    /// <summary>The register's year, else its period (GBAUP 8011-8023), else <see cref="Unknown"/>.</summary>
    public static ushort Of(int? gbauj, int? gbaup)
    {
        if (gbauj is >= 1000 and < PeriodFlag) return (ushort)gbauj.Value;
        if (gbaup is >= 8011 and <= 8023)
        {
            var (from, to) = Periods[gbaup.Value - 8011];
            return (ushort)(PeriodFlag | (from + to) / 2);
        }
        return Unknown;
    }

    /// <summary>
    /// A building's year for its solid (#2775): the register's year (GBAUJ), else the last year of its period (GBAUP 8011-8023:
    /// 1919-1945 gives 1945), so a rule asking "built before X" reads a period whole; null when the register has neither. Most
    /// of the register's houses carry only a period: the building tiles read GBAUJ alone before, and 9 in 10 of the
    /// old-looking village houses read as of no year, 7 in 10 of them built after 1945.
    /// </summary>
    public static int? LastYear(int? gbauj, int? gbaup)
    {
        var y = Of(gbauj, gbaup);
        return Known(y) ? Range(y).To : null;
    }

    public static bool Known(ushort year) => year != Unknown;
    public static bool IsPeriod(ushort year) => (year & PeriodFlag) != 0;

    /// <summary>
    /// The year, or the period's middle; 0 when unknown (never compared as a year: check <see cref="Known"/>). The first period
    /// ("before 1919") has its middle in 1709: compare years with <see cref="Range"/>, never by their middles.
    /// </summary>
    public static int Middle(ushort year) => year & ~PeriodFlag;

    /// <summary>The years it may be: one year, or the period's first and last.</summary>
    public static (int From, int To) Range(ushort year)
    {
        if (!Known(year)) return (0, 0);
        int y = Middle(year);
        if (!IsPeriod(year)) return (y, y);
        foreach (var p in Periods)
            if ((p.From + p.To) / 2 == y) return p;
        return (y, y);
    }
}

/// <summary>An entrance's building class (#2724), the GWR's GKLAS code (1110 a house, 1122 flats, 1251 a works, ...).</summary>
public static class EntranceClass
{
    public const ushort Unknown = 0;

    /// <summary>
    /// A building people live, shop or work in along a street: dwellings (11xx), hotels (121x), offices (1220), shops and
    /// restaurants (1230, 1231). Not a works, warehouse, garage, farm building, school, station or church.
    /// </summary>
    public static bool StreetBuilding(ushort gklas) => gklas is >= 1110 and < 1200 or 1211 or 1212 or 1220 or 1230 or 1231;
}

/// <summary>A tile's entrances and the names of the streets they are on, each name once.</summary>
public sealed class AddressTile
{
    public TileId Id { get; init; }
    public required string[] Streets { get; init; }
    public required Entrance[] Entrances { get; init; }

    public string StreetOf(in Entrance e) => e.Street < Streets.Length ? Streets[e.Street] : "";
}

/// <summary>
/// A tile's addresses (#2462): <c>addr_E_N.adr</c>, written by the preprocessor's <c>--addresses</c> stage
/// (<c>AddressStage</c>). Absent where the tile has no addressed entrance. Read by the street signs
/// (<c>src/Terrain/StreetSigns</c>): house numbers by the doors, the streets' names on the corner buildings.
/// Layout: magic, version, the tile's E and N names, the street names (UTF-8, length-prefixed), then the entrances
/// (EGID, street index, number, x, z, and from version 2 the building's year and class), sorted by EGID then number so reruns
/// give the same bytes. Version 1 files read with both unknown.
/// </summary>
public static class AddressFormat
{
    /// <summary>"USAD" little-endian.</summary>
    public const uint Magic = 0x44415355;
    public const ushort Version = 2;

    public static string FileName(TileId id) => $"addr_{id.E}_{id.N}.adr";

    public static void Write(Stream s, AddressTile tile)
    {
        using var w = new BinaryWriter(s, Encoding.UTF8, leaveOpen: true);
        w.Write(Magic);
        w.Write(Version);
        w.Write(tile.Id.E);
        w.Write(tile.Id.N);
        WriteBody(w, tile);
    }

    /// <summary>The streets and entrances, in the current version's layout: the file's body, and the leaves' address section's (#2708).</summary>
    internal static void WriteBody(BinaryWriter w, AddressTile tile)
    {
        w.Write(tile.Streets.Length);
        foreach (var name in tile.Streets) w.Write(name);
        w.Write(tile.Entrances.Length);
        foreach (var e in tile.Entrances)
        {
            w.Write(e.Egid);
            w.Write(e.Street);
            w.Write(e.Number);
            w.Write(e.X);
            w.Write(e.Z);
            w.Write(e.Year);
            w.Write(e.Class);
        }
    }

    public static AddressTile Read(Stream s)
    {
        using var r = new BinaryReader(s, Encoding.UTF8, leaveOpen: true);
        if (r.ReadUInt32() != Magic) throw new InvalidDataException("not an address file");
        var version = r.ReadUInt16();
        if (version > Version) throw new InvalidDataException($"address file version {version} is newer than {Version}");
        return ReadBody(r, new TileId(r.ReadInt32(), r.ReadInt32()), version);
    }

    /// <summary>The streets and entrances written by <see cref="WriteBody"/>; <paramref name="version"/> 1 has no year or class.</summary>
    internal static AddressTile ReadBody(BinaryReader r, TileId id, ushort version = Version)
    {
        var streets = new string[r.ReadInt32()];
        for (int i = 0; i < streets.Length; i++) streets[i] = r.ReadString();
        var entrances = new Entrance[r.ReadInt32()];
        for (int i = 0; i < entrances.Length; i++)
        {
            var e = new Entrance(r.ReadUInt32(), r.ReadUInt16(), r.ReadString(), r.ReadSingle(), r.ReadSingle());
            entrances[i] = version >= 2 ? e with { Year = r.ReadUInt16(), Class = r.ReadUInt16() } : e;
        }
        return new AddressTile { Id = id, Streets = streets, Entrances = entrances };
    }

    public static AddressTile Read(string path)
    {
        using var f = File.OpenRead(path);
        return Read(f);
    }

    public static void Write(string path, AddressTile tile)
    {
        using var f = File.Create(path);
        Write(f, tile);
    }
}
