using Godot;
using UnitSport.Airports.Flights;

namespace UnitSport.Airports.Traffic;

/// <summary>An airline's colour on the tail (#2606): the plain colour it is known by, no logo and no lettering; one made from its code for any other.</summary>
public static class AirTrafficLivery
{
    private static readonly Dictionary<string, uint> Known = new(StringComparer.Ordinal)
    {
        ["SWR"] = 0xD8232A, ["EDW"] = 0xC4122F, ["OAW"] = 0xE4002B, ["EZY"] = 0xF36F21, ["EZS"] = 0xF36F21, ["EJU"] = 0xF36F21, ["DLH"] = 0x0B2047, ["BAW"] = 0x1D3A7A,
        ["AFR"] = 0x1B2B66, ["KLM"] = 0x2BA2DB, ["ITY"] = 0x1C62B7, ["IBE"] = 0xC8102E, ["VLG"] = 0xF7C600, ["TAP"] = 0x0A7E4B, ["SAS"] = 0x16317D, ["FIN"] = 0x10206B,
        ["AUA"] = 0xD81E2A, ["BEL"] = 0x23366F, ["EWG"] = 0x8E1B5B, ["THY"] = 0xC8102E, ["PGT"] = 0xF9B000, ["RYR"] = 0x15316E, ["WZZ"] = 0xC6007E, ["AEE"] = 0x22336B,
        ["UAE"] = 0xC22E2C, ["QTR"] = 0x5C0632, ["ETD"] = 0xB39A5B, ["ACA"] = 0xD22630, ["JZA"] = 0xD22630, ["ROU"] = 0x9B1B30, ["WJA"] = 0x00857C, ["WEN"] = 0x00857C,
        ["POE"] = 0x1D3557, ["FLE"] = 0x54B948, ["TSC"] = 0x2C9FD9, ["SWG"] = 0xF58220, ["UAL"] = 0x1B4CA0, ["DAL"] = 0xA6192E, ["AAL"] = 0x24508F, ["JBU"] = 0x1F3F8F,
        ["FDX"] = 0x4D148C, ["UPS"] = 0x5B3A1E, ["DHK"] = 0xFFCC00, ["BCS"] = 0xFFCC00, ["SIA"] = 0x14264F, ["CPA"] = 0x146B66, ["JAL"] = 0xB91C2B, ["ELY"] = 0x2355A0,
    };

    public static uint Rgb(string airline)
    {
        if (Known.TryGetValue(airline, out uint c)) return c;
        // any other: a hue of its own, neither pale nor glaring
        uint h = (uint)FlightRules.Hash("tail " + airline);
        return Color.FromHsv(h % 360 / 360f, 0.55f + h / 360 % 30 / 100f, 0.45f + h / 11000 % 35 / 100f).ToRgba32() >> 8;
    }

    public static string Hex(string airline) => Rgb(airline).ToString("x6", System.Globalization.CultureInfo.InvariantCulture);
    public static Color Of(string airline) => new((Rgb(airline) << 8) | 0xFF);
}
