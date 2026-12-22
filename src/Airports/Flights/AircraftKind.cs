using System;
using System.Collections.Generic;
using static UnitSport.Airports.Flights.StandSize;

namespace UnitSport.Airports.Flights;

// Plain C# (linked into the unit tests and tools/FlightService).

/// <summary>ICAO Annex 14's code letter, by wingspan: what a stand can hold.</summary>
public enum StandSize : byte { A, B, C, D, E, F }

/// <summary>What the schedule needs to know of an aircraft type (ICAO designator, <c>A320</c>).</summary>
/// <param name="Runway">The runway it asks for with a normal load, metres.</param>
/// <param name="Range">How far the rule-made schedule sends it, km.</param>
public sealed record AircraftKind(string Code, string Name, int Seats, StandSize Size, int Runway, int Range)
{
    /// <summary>A type the table does not have: taken for a narrow-body.</summary>
    public static AircraftKind Of(string code) => Table.TryGetValue(code, out var k) ? k : new AircraftKind(code, code, 120, StandSize.C, 1900, 3000);

    /// <summary>An airliner or a freighter, not a light aircraft, a helicopter or a business jet.</summary>
    public static bool Known(string code) => Table.ContainsKey(code);

    /// <summary>Minutes on the stand between the last passenger's arrival and the next off blocks, at least.</summary>
    public int Turnaround => Size switch { <= StandSize.B => 20, StandSize.C => Seats < 100 ? 25 : 35, StandSize.D => 50, _ => 70 };

    private static readonly Dictionary<string, AircraftKind> Table = Make();

    private static Dictionary<string, AircraftKind> Make()
    {
        var t = new Dictionary<string, AircraftKind>(StringComparer.Ordinal);
        void Add(string codes, string name, int seats, StandSize size, int runway, int range)
        {
            foreach (string c in codes.Split(' ')) t[c] = new AircraftKind(c, name, seats, size, runway, range);
        }
        Add("B190", "Beechcraft 1900", 19, B, 1200, 900);
        Add("SW4", "Metroliner", 19, B, 1200, 900);
        Add("JS41", "Jetstream 41", 29, B, 1300, 900);
        Add("C208", "Cessna Caravan", 9, B, 700, 600);
        Add("SF34", "Saab 340", 34, B, 1300, 1000);
        Add("SB20", "Saab 2000", 50, C, 1400, 1500);
        Add("E120", "Embraer 120", 30, B, 1400, 1000);
        Add("D328", "Dornier 328", 32, B, 1200, 1000);
        Add("AT43 AT45 AT46", "ATR 42", 48, C, 1100, 800);
        Add("AT72 AT75 AT76", "ATR 72", 70, C, 1300, 900);
        Add("DH8A DH8B", "Dash 8-100", 37, C, 1000, 800);
        Add("DH8C", "Dash 8-300", 50, C, 1200, 900);
        Add("DH8D", "Dash 8-400", 78, C, 1400, 1300);
        Add("CRJ1 CRJ2", "CRJ200", 50, B, 1800, 1700);
        Add("CRJ7", "CRJ700", 70, B, 1700, 2000);
        Add("CRJ9", "CRJ900", 76, C, 1900, 2000);
        Add("CRJX", "CRJ1000", 100, C, 2000, 2000);
        Add("E135 E145 E45X", "Embraer 145", 50, B, 1900, 2000);
        Add("E170 E75L E75S", "Embraer 175", 76, C, 1700, 2500);
        Add("E190", "Embraer 190", 100, C, 1800, 2800);
        Add("E195", "Embraer 195", 116, C, 1900, 2800);
        Add("E290", "Embraer 190-E2", 106, C, 1700, 3500);
        Add("E295", "Embraer 195-E2", 134, C, 1800, 3500);
        Add("RJ85 RJ1H B462 B463", "Avro RJ", 95, C, 1500, 2000);
        Add("F70 F100", "Fokker 100", 100, C, 1700, 2000);
        Add("BCS1", "Airbus A220-100", 125, C, 1500, 4000);
        Add("BCS3", "Airbus A220-300", 145, C, 1900, 4000);
        Add("A318", "Airbus A318", 120, C, 1800, 3500);
        Add("A319", "Airbus A319", 144, C, 1900, 3500);
        Add("A19N", "Airbus A319neo", 144, C, 1900, 4000);
        Add("A320", "Airbus A320", 174, C, 2000, 3500);
        Add("A20N", "Airbus A320neo", 180, C, 2000, 4000);
        Add("A321", "Airbus A321", 212, C, 2300, 3500);
        Add("A21N", "Airbus A321neo", 220, C, 2300, 5000);
        Add("B733 B734 B735", "Boeing 737", 140, C, 2000, 3000);
        Add("B736 B737", "Boeing 737-700", 140, C, 1900, 3500);
        Add("B738", "Boeing 737-800", 186, C, 2300, 3800);
        Add("B739", "Boeing 737-900", 190, C, 2400, 3800);
        Add("B37M", "Boeing 737 MAX 7", 150, C, 2000, 4000);
        Add("B38M", "Boeing 737 MAX 8", 186, C, 2300, 4500);
        Add("B39M", "Boeing 737 MAX 9", 200, C, 2400, 4500);
        Add("MD82 MD83 MD88 MD90", "MD-80", 150, C, 2300, 3000);
        Add("B752 B753", "Boeing 757", 200, D, 2200, 5500);
        Add("A306 A30B A310", "Airbus A300", 250, D, 2400, 5500);
        Add("B762 B763 B764", "Boeing 767", 240, D, 2500, 8000);
        Add("A332", "Airbus A330-200", 260, E, 2600, 11000);
        Add("A333", "Airbus A330-300", 290, E, 2600, 10000);
        Add("A338 A339", "Airbus A330neo", 290, E, 2600, 11000);
        Add("A342 A343", "Airbus A340-300", 260, E, 2900, 12000);
        Add("A345 A346", "Airbus A340-600", 320, E, 3000, 13000);
        Add("A359", "Airbus A350-900", 315, E, 2700, 13000);
        Add("A35K", "Airbus A350-1000", 360, E, 2800, 13000);
        Add("B772 B77L", "Boeing 777-200", 310, E, 2800, 13000);
        Add("B773 B77W", "Boeing 777-300", 340, E, 3000, 12000);
        Add("B788", "Boeing 787-8", 240, E, 2600, 12000);
        Add("B789", "Boeing 787-9", 290, E, 2700, 12500);
        Add("B78X", "Boeing 787-10", 320, E, 2800, 11000);
        Add("B744", "Boeing 747-400", 380, E, 3100, 12000);
        Add("B748", "Boeing 747-8", 400, F, 3100, 13000);
        Add("A388", "Airbus A380", 500, F, 3000, 13000);
        return t;
    }
}
