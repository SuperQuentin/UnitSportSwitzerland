using System.Text;
using System.Text.Json;

namespace UnitSport.Terrain.Format.Airports;

/// <summary>Every <see cref="AirportSite"/> a server has, in one JSON file (an array of sites): what it sends a client on join (#2580).</summary>
public static class AirportSitePack
{
    /// <summary>The client's cached copy. Not one of <see cref="AirportSite.FilesIn"/>.</summary>
    public const string FileName = "airport_sites.json";

    /// <summary>The same sites give the same bytes, whatever their order.</summary>
    public static byte[] ToBytes(IEnumerable<AirportSite> sites) =>
        Encoding.UTF8.GetBytes("[" + string.Join(",\n", sites.OrderBy(s => s.Code, StringComparer.Ordinal).Select(s => s.ToJson())) + "]");

    /// <summary>The sites this build reads; <paramref name="skipped"/> hears of each it does not (a later version). Throws on what is no pack.</summary>
    public static List<AirportSite> FromBytes(byte[] bytes, Action<string>? skipped = null)
    {
        using var doc = JsonDocument.Parse(bytes);
        var list = new List<AirportSite>();
        foreach (var e in doc.RootElement.EnumerateArray())
            try { list.Add(AirportSite.FromJson(e.GetRawText())); }
            catch (Exception x) when (x is InvalidDataException or JsonException) { skipped?.Invoke(x.Message); }
        return list;
    }
}
