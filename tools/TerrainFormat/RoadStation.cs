namespace UnitSport.Terrain.Format;

/// <summary>
/// A railway station (#2063 phase 5, section <c>RSTN</c>, <c>docs/plans/rail-network.md</c>), in the tile holding its point;
/// tile-local like every road record (x east, y up, z south). From swissTLM3D's <c>tlm_oev_haltestelle</c> ("Haltestelle Bahn" on
/// heavy rail): its <see cref="Name"/> and <see cref="Number"/> (<c>dienststellen_nummer</c>, the ATLAS/DiDok number; 0 for a
/// generated station). <see cref="Y"/> is the nearest track line's height. <see cref="StationId"/> is the same in every tile and
/// rebuild: FNV-1a 64 of the number, or of the name and the LV95 position rounded to 10 m when the number is 0. Its platforms are
/// <see cref="RoadPlatform"/>s carrying this id, often in another tile.
/// </summary>
public sealed class RoadStation
{
    public required string Name { get; init; }
    public int Number { get; init; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public ulong StationId { get; init; }

    public const byte SectionVersion = 1;

    /// <summary><c>version u8</c>, <c>count varint</c>, per record: name (a string), number i32, x y z f32, stationId u64.</summary>
    public static void Write(BinaryWriter w, IReadOnlyList<RoadStation> stations)
    {
        w.Write(SectionVersion);
        w.Write7BitEncodedInt(stations.Count);
        foreach (var s in stations)
        {
            w.Write(s.Name);
            w.Write(s.Number);
            w.Write(s.X);
            w.Write(s.Y);
            w.Write(s.Z);
            w.Write(s.StationId);
        }
    }

    /// <summary>Null for a section of another version (the caller skips it).</summary>
    public static List<RoadStation>? Read(BinaryReader r)
    {
        if (r.ReadByte() != SectionVersion) return null;
        var result = new List<RoadStation>();
        for (int n = r.Read7BitEncodedInt(); n > 0; n--)
        {
            string name = r.ReadString();
            int number = r.ReadInt32();
            float x = r.ReadSingle(), y = r.ReadSingle(), z = r.ReadSingle();
            result.Add(new RoadStation { Name = name, Number = number, X = x, Y = y, Z = z, StationId = r.ReadUInt64() });
        }
        return result;
    }

    /// <summary>
    /// The stable id: FNV-1a 64 of the ATLAS number, or with none (0) of the name and the LV95 position rounded to 10 m; never 0.
    /// </summary>
    public static ulong IdOf(int number, string name, double e, double n)
    {
        ulong h = 14695981039346656037UL;
        void Byte(byte b) { h ^= b; h *= 1099511628211UL; }
        if (number != 0)
            for (int b = 0; b < 4; b++) Byte((byte)(number >> (8 * b)));
        else
        {
            foreach (byte b in System.Text.Encoding.UTF8.GetBytes(name)) Byte(b);
            long re = (long)Math.Round(e / 10), rn = (long)Math.Round(n / 10);
            for (int b = 0; b < 8; b++) Byte((byte)(re >> (8 * b)));
            for (int b = 0; b < 8; b++) Byte((byte)(rn >> (8 * b)));
        }
        return h == 0 ? 1 : h;
    }
}
