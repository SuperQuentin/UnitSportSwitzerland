using System;
using System.Collections.Generic;
using UnitSport.Airports.Flights;

namespace UnitSport.Airports.Fleet;

// Plain C# (linked into the unit tests).

/// <summary>
/// How an airline paints its aircraft (#2637): its real name in plain lettering and its colours (0xRRGGBB), never a logo or its own
/// letter shapes.
/// </summary>
/// <param name="Title">What is written along the fuselage; empty: nothing.</param>
public sealed record AirlineScheme(string Code, string Title)
{
    public uint Body { get; init; } = White;
    public uint Belly { get; init; } = Grey;
    /// <summary>The fin from its foot to its top, in up to three bands.</summary>
    public uint[] Fin { get; init; } = [0x9AA3AE];
    /// <summary>The fin's very top where it has another colour, in the realistic styles (#3351); null: as the band under it.</summary>
    public uint? FinCap { get; init; }
    public uint Letters { get; init; } = 0x2A3550;
    public uint Engine { get; init; } = White;
    /// <summary>The wing tips' fins.</summary>
    public uint Tip { get; init; } = White;
    /// <summary>A line along the fuselage under the windows; null: none.</summary>
    public uint? Line { get; init; }
    /// <summary>The fuselage under the fin in the fin's own colour.</summary>
    public bool Rear { get; init; }

    public const uint White = 0xF0F2F5, Grey = 0x9499A3;
}

/// <summary>Every airline the recorded weeks see often, by its ICAO code; any other gets the plain scheme.</summary>
public static class AirlineSchemes
{
    /// <summary>White with a grey fin and no name.</summary>
    public static readonly AirlineScheme Plain = new("", "");

    private static readonly Dictionary<string, AirlineScheme> Table = Make();

    /// <summary>Whether it has colours of its own here.</summary>
    public static bool Known(string airline) => Table.ContainsKey(airline);

    public static AirlineScheme For(string airline) => Table.TryGetValue(airline, out var s) ? s : Plain;

    public static IEnumerable<AirlineScheme> All => Table.Values;

    /// <summary>
    /// Whose colours a flight has: the airline that flies it when that one paints its own aircraft (the callsign says who it is),
    /// else the one that sells it. The code is what a peer sends to say how an aircraft looks.
    /// </summary>
    public static string CodeOf(Flight flight) =>
        flight.Callsign.Length > 3 && Known(flight.Callsign[..3]) ? flight.Callsign[..3] : Known(flight.Airline.Icao) ? flight.Airline.Icao : "";

    private static Dictionary<string, AirlineScheme> Make()
    {
        const uint white = AirlineScheme.White;
        var t = new Dictionary<string, AirlineScheme>(StringComparer.Ordinal);
        void Add(string codes, string title, uint letters, uint[] fin, Func<AirlineScheme, AirlineScheme>? more = null)
        {
            foreach (string c in codes.Split(' '))
            {
                var s = new AirlineScheme(c, title) { Letters = letters, Fin = fin, Tip = fin[^1] };
                t.Add(c, more?.Invoke(s) ?? s);
            }
        }
        // Switzerland
        Add("SWR", "SWISS", 0xD8232A, [0xD8232A], s => s with { Tip = white, FinCap = white });
        Add("EDW", "Edelweiss", 0xC4122F, [0xC4122F], s => s with { Rear = true });
        Add("OAW", "Helvetic Airways", 0xE4002B, [0xE4002B]);
        Add("EZY EZS EJU", "easyJet", 0xF36F21, [0xF36F21], s => s with { Engine = 0xF36F21, Rear = true });
        Add("CSW", "Chair Airlines", 0xE5007D, [0xE5007D]);
        Add("GPX", "GP Aviation", 0x1F3C70, [0x1F3C70]);
        // Canada
        Add("ACA ROU", "AIR CANADA", 0x15181C, [0x15181C], s => s with { Belly = 0x15181C, Engine = 0x15181C, Tip = 0xD22630 });
        Add("JZA", "AIR CANADA EXPRESS", 0x15181C, [0x15181C], s => s with { Belly = 0x15181C, Tip = 0xD22630 });
        Add("WJA", "WestJet", 0x003F6B, [0x003F6B, 0x007A87, 0x00A3AD]);
        Add("WEN", "WestJet Encore", 0x003F6B, [0x003F6B, 0x007A87, 0x00A3AD]);
        Add("POE", "porter", 0x14284B, [0x14284B], s => s with { Belly = 0xD5D9DF });
        Add("TSC", "Air Transat", 0x0A2A66, [0x0A2A66, 0x1C75BC, 0x5BC2E7], s => s with { Engine = 0x0A2A66 });
        Add("FLE", "flair", 0x25282A, [0x72BF44], s => s with { Rear = true });
        // the Lufthansa group
        Add("DLH CLH LHX", "Lufthansa", 0x0B1F45, [0x0B1F45], s => s with { Belly = 0xD9DCE1 });
        Add("DLA", "Air Dolomiti", 0x0B1F45, [0x0B1F45], s => s with { Belly = 0xD9DCE1 });
        Add("AUA", "Austrian", 0xD81E2A, [0xD81E2A, white, 0xD81E2A], s => s with { Belly = 0xD5D9DF, Engine = 0xD81E2A });
        Add("EWG", "Eurowings", 0x84134F, [0x84134F, 0x4FA6D8], s => s with { Rear = true });
        Add("BEL", "brussels airlines", 0x1A2B5F, [0x1A2B5F], s => s with { Tip = 0xD5202E });
        // western Europe
        Add("BAW SHT CFE EFW", "BRITISH AIRWAYS", 0x14295A, [0x14295A, white, 0xC8202F], s => s with { Belly = 0x14295A, Engine = 0x14295A, Tip = white });
        Add("KLM KLC", "KLM", 0x0B3F7F, [white], s => s with { Body = 0x3FA9DE, Belly = 0xE4E7EB, Line = 0x0B3F7F });
        Add("AFR HOP", "AIRFRANCE", 0x14205A, [white, 0xD7263D, 0x14205A], s => s with { Tip = 0x14205A });
        Add("IBE", "IBERIA", 0xC21F30, [0xF2B500, 0xD2202F], s => s with { Rear = true });
        Add("ANE", "Air Nostrum", 0xC21F30, [0xD2202F]);
        Add("VLG", "vueling", 0x5E6266, [0xFFCC00], s => s with { Rear = true });
        Add("AEA", "AirEuropa", 0x0A2F73, [0x0A2F73, 0x3E9BD6], s => s with { Rear = true });
        Add("TAP", "TAP AIR PORTUGAL", 0x0A7E4B, [0x0A7E4B, 0xD6202E], s => s with { Rear = true });
        Add("ITY", "ITA AIRWAYS", white, [0x1756A5], s => s with { Body = 0x1C62B7, Belly = 0x1C62B7, Engine = 0x1C62B7, Tip = white });
        Add("EIN", "Aer Lingus", 0x006272, [0x006272], s => s with { Belly = 0xD5D9DF });
        Add("EXS", "Jet2.com", 0xD71920, [0xD71920], s => s with { Body = 0xC9CDD3, Belly = 0xC9CDD3, Engine = 0xC9CDD3 });
        Add("RYR", "RYANAIR", 0x15316E, [0x15316E], s => s with { Belly = 0x15316E, Line = 0xF1C933 });
        Add("LGL", "LUXAIR", 0x0A5D8F, [0x0A5D8F]);
        Add("TOM TFL", "TUI", 0xD40E14, [0x70CBF4], s => s with { Belly = 0x70CBF4 });
        Add("TRA", "transavia", 0x00A651, [0x00A651]);
        Add("CFG", "Condor", 0x1F2A44, [0xF2C200, white, 0xF2C200], s => s with { Line = 0xF2C200 });
        Add("BCY", "CityJet", 0x1B2B66, [0x1B2B66]);
        // the north and the east
        Add("SAS", "SAS", 0x0B1F5C, [0x0B1F5C], s => s with { Body = 0xE6E4DE, Belly = 0xC4C6C9, Engine = 0xC4C6C9, Rear = true });
        Add("FIN", "FINNAIR", 0x0B1560, [white], s => s with { Tip = 0x0B1560, Belly = 0xDDE0E5 });
        Add("NOZ NSZ", "norwegian", 0x1E2A44, [0x1E2A44], s => s with { Body = white, Belly = 0xD5202E });
        Add("ICE", "ICELANDAIR", 0x0B2A5B, [0x0B2A5B], s => s with { Engine = 0x0B2A5B });
        Add("LOT", "LOT POLISH AIRLINES", 0x11397E, [0x11397E], s => s with { Line = 0x11397E });
        Add("BTI", "airBaltic", 0x232B2B, [0xBED600], s => s with { Belly = 0xBED600 });
        Add("SRN", "SprintAir", 0x1D3C7C, [0x1D3C7C]);
        Add("CTN", "CROATIA AIRLINES", 0x0B3B82, [0x0B3B82, 0xD5202E]);
        Add("ASL", "AIR SERBIA", 0x1B2C56, [0x1B2C56, 0xC8202F]);
        Add("AEE", "AEGEAN", 0x16294F, [0x16294F, 0x2F6FB3], s => s with { Belly = 0xD5D9DF });
        Add("LZB", "Bulgaria Air", 0x0B7A3E, [white, 0x0B7A3E, 0xC8202F]);
        Add("MNE", "Air Montenegro", 0xC8202F, [0xC8202F]);
        Add("WZZ", "WIZZ", 0xC6007E, [0x2B2E83, 0xC6007E], s => s with { Belly = 0xC6007E });
        Add("KMM", "KM MALTA AIRLINES", 0x16325C, [0xC8202F]);
        // Turkey, the Middle East, Africa
        Add("THY", "TURKISH AIRLINES", 0x1E2C55, [0xC8102E], s => s with { Belly = 0xC9CDD3 });
        Add("TKJ", "AJET", 0x1762B8, [0x1762B8], s => s with { Rear = true });
        Add("PGT", "PEGASUS", 0xD61F26, [0xF9B000], s => s with { Rear = true });
        Add("SXS", "SunExpress", 0x0E3C7B, [0x0E3C7B, 0xF7A600]);
        Add("UAE", "Emirates", 0xB3903F, [0xC8202F, white, 0x0B7A3E], s => s with { Engine = white });
        Add("ETD", "ETIHAD", 0x7D6A3E, [0xB79F62, 0xD9C693], s => s with { Body = 0xE9E3D3, Belly = 0xCFC7B2 });
        Add("QTR", "QATAR", 0x5C0632, [0x5C0632], s => s with { Body = 0xDADCE0, Belly = 0xB9BDC4, Engine = 0xDADCE0 });
        Add("SVA", "SAUDIA", 0x0B5D3B, [0x0B5D3B], s => s with { Body = 0xEDE6D4, Belly = 0xD9D0B8 });
        Add("OMA", "OMAN AIR", 0x0F6E7C, [0x0F6E7C, 0xB79F62]);
        Add("KAC", "KUWAIT AIRWAYS", 0x0C4DA2, [0x0C4DA2]);
        Add("RJA", "ROYAL JORDANIAN", 0xB79F62, [0x2B2D33], s => s with { Body = 0x2B2D33, Belly = 0x8D9096, Engine = 0x2B2D33 });
        Add("MEA", "MEA", 0x0B7A3E, [0x0B7A3E], s => s with { Line = 0xC8202F });
        Add("ELY", "EL AL", 0x14397F, [white, 0x2A6BC2, 0x14397F]);
        Add("MSR", "EGYPTAIR", 0x14275A, [0x14275A]);
        Add("MSC", "Air Cairo", 0x14467C, [0x14467C, 0xF2A900]);
        Add("ETH", "Ethiopian", 0x0B7A3E, [0x0B7A3E, 0xF6C700, 0xD5202E]);
        Add("RAM", "royal air maroc", 0xB01E2E, [0xB01E2E, 0x0B7A3E]);
        Add("TAR", "TUNISAIR", 0xC8202F, [0xC8202F]);
        Add("LBT", "nouvelair", 0x17479E, [0x17479E, 0x4BA3DB]);
        Add("DAH", "AIR ALGERIE", 0xC8202F, [0xC8202F, white]);
        Add("MAU", "AIR MAURITIUS", 0xC8202F, [0xC8202F]);
        // America
        Add("AAL", "American", 0x4A5560, [0x24508F, white, 0xB61F23], s => s with { Body = 0xD0D4DA, Belly = 0xB9BDC4, Engine = 0xD0D4DA });
        Add("DAL", "DELTA", 0x14284F, [0x14284F, 0xA6192E], s => s with { Belly = 0x14284F, Engine = 0x14284F });
        Add("UAL", "UNITED", 0x123A85, [0x0B2A66, 0x1B62B5], s => s with { Belly = 0xB9BDC4, Engine = 0x123A85 });
        // Asia
        Add("SIA", "SINGAPORE AIRLINES", 0x14264F, [0x14264F], s => s with { Line = 0xC9A24B });
        Add("CPA", "CATHAY PACIFIC", 0x146B66, [0x146B66], s => s with { Belly = 0xC4C8CC });
        Add("THA", "THAI", 0x4B2A7B, [0x4B2A7B, 0xD9328A], s => s with { Line = 0xC9A24B });
        Add("CES", "CHINA EASTERN", 0x14397F, [0x14397F, 0xD5202E]);
        Add("CCA", "AIR CHINA", 0xC8202F, [0xC8202F], s => s with { Line = 0x14397F, Belly = 0xC4C8CC });
        Add("AIC", "AIR INDIA", 0x8E1537, [0x8E1537, 0xD98E32], s => s with { Belly = 0x8E1537 });
        Add("KAL", "KOREAN AIR", 0x0E3A66, [0x7FB4DB], s => s with { Body = 0x7FB4DB, Belly = 0xC4C8CC });
        Add("JAL", "JAPAN AIRLINES", 0x15181C, [0xC8102E]);
        // freight
        Add("DHK BCS DAE", "DHL", 0xD40511, [0xFFCC00], s => s with { Body = 0xFFCC00, Belly = 0xD8AE00, Engine = 0xFFCC00 });
        Add("FDX", "FedEx", 0x4D148C, [0x4D148C], s => s with { Rear = true });
        Add("UPS", "UPS", 0x5B3A1E, [0x5B3A1E], s => s with { Rear = true });
        Add("ABR TAY", "ASL Airlines", 0x14467C, [0x14467C]);
        return t;
    }
}

/// <summary>How a flight's aircraft looks: what whoever draws it needs, from what the schedule says.</summary>
public readonly record struct AircraftDress(AircraftType Type, AirlineScheme Scheme)
{
    public static AircraftDress Of(Flight flight) => new(AircraftTypes.For(flight.Aircraft), AirlineSchemes.For(AirlineSchemes.CodeOf(flight)));

    /// <summary>From what goes over the wire: the type's designator and <see cref="AirlineSchemes.CodeOf"/>.</summary>
    public static AircraftDress Of(string type, string airline) => new(AircraftTypes.For(AircraftKind.Of(type)), AirlineSchemes.For(airline));
}
