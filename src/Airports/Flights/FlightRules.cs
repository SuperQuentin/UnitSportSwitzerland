using System;
using System.Collections.Generic;

namespace UnitSport.Airports.Flights;

// Plain C# (linked into the unit tests and tools/FlightService).

/// <summary>Whether passengers of a flight pass a border control at this airport.</summary>
public enum BorderSide : byte { Open, Controlled }

/// <summary>Facts about countries and airlines that the open data does not give. Never a fact about one airport.</summary>
public static class FlightRules
{
    /// <summary>The Schengen area, ISO codes (29 countries since Romania and Bulgaria's land borders, 2025).</summary>
    private static readonly HashSet<string> Schengen = new(
        "AT BE BG HR CZ DK EE FI FR DE GR HU IS IT LV LI LT LU MT NL NO PL PT RO SK SI ES SE CH".Split(' '), StringComparer.Ordinal);

    public static BorderSide Border(string home, string other) =>
        home == other || Schengen.Contains(home) && Schengen.Contains(other) ? BorderSide.Open : BorderSide.Controlled;

    /// <summary>A flight sold under another airline's name and number: the ticket, the board and the paint say the seller.</summary>
    private static readonly Dictionary<string, string> SoldBy = new(StringComparer.Ordinal)
    {
        ["JZA"] = "ACA", ["ROU"] = "ACA", ["WEN"] = "WJA", ["EZS"] = "EZY", ["EJU"] = "EZY",
        ["CLH"] = "DLH", ["CFE"] = "BAW", ["SHT"] = "BAW", ["EDW"] = "EDW", ["HOP"] = "AFR", ["KLC"] = "KLM", ["OAW"] = "SWR", ["LHX"] = "DLH",
    };

    public static string Seller(string airline) => SoldBy.TryGetValue(airline, out var s) ? s : airline;

    /// <summary>Freight and ad hoc charter operators: on the apron, never on a board.</summary>
    private static readonly HashSet<string> Freight = new(
        "FDX UPS BCS DHK DAE GTI CLX CKS ABX BOX GEC SWN MPH TAY ABR SRR NPT AZG CJT MAL FXT KII FEX BYA PHX SRN BKA WGN KFS SWT".Split(' '), StringComparer.Ordinal);

    public static bool IsCargo(string airline) => Freight.Contains(airline);

    /// <summary>
    /// The number on the board from an air traffic callsign. <c>SWR1013</c> is flight 1013. Many European callsigns are
    /// letters and digits chosen to sound apart (<c>SWR12K</c>) and hide the number: that number is made up, the same for
    /// the callsign every time, and marked inferred.
    /// </summary>
    public static (string Number, bool Inferred) Number(string callsign)
    {
        string tail = callsign.Length > 3 ? callsign[3..] : callsign;
        bool digits = tail.Length is > 0 and <= 4;
        foreach (char c in tail) digits &= c is >= '0' and <= '9';
        if (digits && tail.TrimStart('0') is { Length: > 0 } n) return (n, false);
        return ((200 + Hash(callsign) % 2700).ToString(System.Globalization.CultureInfo.InvariantCulture), true);
    }

    /// <summary>FNV-1a: the same on every peer and platform, unlike <c>string.GetHashCode</c>.</summary>
    public static int Hash(string s)
    {
        uint h = 2166136261;
        foreach (char c in s) h = (h ^ c) * 16777619;
        h ^= h >> 15;   // the low bits of plain FNV are weak
        return (int)(h & 0x7fffffff);
    }
}
