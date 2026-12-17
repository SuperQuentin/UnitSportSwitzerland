using System.Text;

namespace UnitSport.Terrain.Format;

/// <summary>
/// One building entrance's address (#2462): the house number and the street it is on, from the federal register of buildings
/// (GWR, table <c>entrance</c>: <c>DEINR</c>, <c>STRNAME</c>, <c>DKODE</c>/<c>DKODN</c>). Keyed by the building's
/// <see cref="Building.Egid"/>, which the building tiles carry in both builds; the position is the entrance's point in the
/// tile's own frame (x east, z south, metres), the frame its buildings and roads are in.
/// </summary>
/// <param name="Street">Index into <see cref="AddressTile.Streets"/>.</param>
/// <param name="Number">As the register writes it: "12", "12a", "3bis".</param>
public readonly record struct Entrance(uint Egid, ushort Street, string Number, float X, float Z);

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
/// (EGID, street index, number, x, z), sorted by EGID then number so reruns give the same bytes.
/// </summary>
public static class AddressFormat
{
    /// <summary>"USAD" little-endian.</summary>
    public const uint Magic = 0x44415355;
    public const ushort Version = 1;

    public static string FileName(TileId id) => $"addr_{id.E}_{id.N}.adr";

    public static void Write(Stream s, AddressTile tile)
    {
        using var w = new BinaryWriter(s, Encoding.UTF8, leaveOpen: true);
        w.Write(Magic);
        w.Write(Version);
        w.Write(tile.Id.E);
        w.Write(tile.Id.N);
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
        }
    }

    public static AddressTile Read(Stream s)
    {
        using var r = new BinaryReader(s, Encoding.UTF8, leaveOpen: true);
        if (r.ReadUInt32() != Magic) throw new InvalidDataException("not an address file");
        var version = r.ReadUInt16();
        if (version > Version) throw new InvalidDataException($"address file version {version} is newer than {Version}");
        var id = new TileId(r.ReadInt32(), r.ReadInt32());
        var streets = new string[r.ReadInt32()];
        for (int i = 0; i < streets.Length; i++) streets[i] = r.ReadString();
        var entrances = new Entrance[r.ReadInt32()];
        for (int i = 0; i < entrances.Length; i++)
            entrances[i] = new Entrance(r.ReadUInt32(), r.ReadUInt16(), r.ReadString(), r.ReadSingle(), r.ReadSingle());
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
