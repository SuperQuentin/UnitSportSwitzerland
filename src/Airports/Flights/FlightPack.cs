using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnitSport.Airports.Flights;

// Plain C# (linked into the unit tests and tools/FlightService).

public enum FlightDirection : byte { Arrival, Departure }

/// <summary>Where a schedule comes from.</summary>
public enum FlightSource : byte
{
    /// <summary>Observed these days (<c>tools/FlightService</c>).</summary>
    Live,
    /// <summary>The recorded week that ships with the game.</summary>
    Recorded,
    /// <summary>Made by <see cref="RuleSchedule"/>: nothing is known of this airport's flights.</summary>
    Rules,
}

/// <summary>An airport as a board names it.</summary>
public sealed record AirportInfo(string Icao, string Iata, string Name, string City, string Country, double Lat, double Lon);

/// <summary>An airline: its ICAO code, its two-character code and its name.</summary>
public sealed record AirlineInfo(string Icao, string Iata, string Name);

/// <summary>One day of a schedule row: how late it was, in minutes against its scheduled time.</summary>
/// <param name="Delay">Null: expected, nothing known yet.</param>
/// <param name="Type">Another aircraft type than the row's, that day.</param>
public readonly record struct DayFlown(int? Delay, string? Type, bool Cancelled);

/// <summary>
/// A flight of the schedule: the same callsign, the same way, at the same local time, on some of the pack's days.
/// <see cref="Scheduled"/> is off or on blocks, minutes after local midnight.
/// </summary>
public sealed record FlightRow(FlightDirection Direction, string Callsign, string Other, string Type, int Scheduled, DayFlown?[] Days);

/// <summary>
/// The same aircraft: row <see cref="Arrival"/> on the days of <see cref="Days"/> (a bit each) leaves again as row
/// <see cref="Departure"/>, <see cref="Offset"/> days later.
/// </summary>
public readonly record struct TurnLink(int Arrival, int Departure, int Offset, uint Days);

/// <summary>
/// An airport's schedule and what became of it over some days, <c>flights/&lt;ICAO&gt;.json</c>. Rows are packed in text
/// (<c>A|SWR1013|EDDL|BCS3|435|3,,12:A320,x,?</c>), which is a tenth of the same thing in JSON objects.
/// </summary>
public sealed record FlightPack(
    int Version, AirportInfo Airport, string Zone, FlightSource Source, DateOnly FirstDay, int Days, DateTime? AsOf,
    int TaxiIn, int TaxiOut, string Licence, AirlineInfo[] Airlines, AirportInfo[] Airports, string[] Flights, string[] Turns)
{
    /// <summary>The format: a reader takes only its own.</summary>
    public const int Format = 1;
    /// <summary>A bigger file is not ours.</summary>
    public const int MaxBytes = 4 << 20;
    public const int MaxDays = 31;
    public const string Odbl = "Contains information from adsb.lol, made available under the Open Database License (ODbL) 1.0. This database is available under the ODbL 1.0 too.";

    private FlightRow[]? _rows;
    private TurnLink[]? _links;

    [JsonIgnore] public IReadOnlyList<FlightRow> Rows => _rows ??= Flights.Select(f => ParseRow(f, Days)).ToArray();
    [JsonIgnore] public IReadOnlyList<TurnLink> Links => _links ??= Turns.Select(ParseTurn).ToArray();

    public string ToJson() => JsonSerializer.Serialize(this, FlightJson.Default.FlightPack);

    /// <summary>Null when it is no pack of this format for this airport, or any row of it cannot be read.</summary>
    public static FlightPack? Parse(ReadOnlySpan<byte> json, string? icao = null)
    {
        try
        {
            var p = JsonSerializer.Deserialize(json, FlightJson.Default.FlightPack);
            if (p is not { Version: Format, Airport: not null, Zone: not null, Airlines: not null, Airports: not null, Flights: not null, Turns: not null }
                || !IsIcao(p.Airport.Icao) || icao != null && p.Airport.Icao != icao || p.Days is < 1 or > MaxDays || FlightZones.Find(p.Zone) is null
                || p.TaxiIn is < 0 or > 60 || p.TaxiOut is < 0 or > 60) return null;
            int n = p.Rows.Count;
            return p.Links.All(l => l.Arrival >= 0 && l.Arrival < n && l.Departure >= 0 && l.Departure < n && l.Offset is >= 0 and <= MaxDays
                && p.Rows[l.Arrival].Direction == FlightDirection.Arrival && p.Rows[l.Departure].Direction == FlightDirection.Departure) ? p : null;
        }
        catch (Exception e) when (e is JsonException or FormatException or OverflowException or NotSupportedException) { return null; }
    }

    /// <summary>An airport's code as it may be used in a file name: four capitals or digits, whatever an index says.</summary>
    public static bool IsIcao(string? code) => code is { Length: 4 } && code.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9');

    public static string Format1(FlightRow r) => string.Create(CultureInfo.InvariantCulture,
        $"{(r.Direction == FlightDirection.Arrival ? 'A' : 'D')}|{r.Callsign}|{r.Other}|{r.Type}|{r.Scheduled}|{string.Join(',', r.Days.Select(FormatDay))}");

    private static string FormatDay(DayFlown? d) => d is not { } f ? ""
        : (f.Cancelled ? "x" : f.Delay?.ToString(CultureInfo.InvariantCulture) ?? "?") + (f.Type is { } t ? ":" + t : "");

    public static string Format1(TurnLink l) => string.Create(CultureInfo.InvariantCulture, $"{l.Arrival}:{l.Departure}:{l.Offset}:{l.Days:x}");

    private static FlightRow ParseRow(string s, int days)
    {
        var c = s.Split('|');
        if (c.Length != 6 || c[0] is not ("A" or "D") || c[1].Length is < 3 or > 8 || c[2].Length > 4) throw new FormatException("flight row");
        int at = int.Parse(c[4], NumberStyles.None, CultureInfo.InvariantCulture);
        if (at >= 1440) throw new FormatException("scheduled time");
        var tokens = c[5].Split(',');
        if (tokens.Length != days) throw new FormatException("days");
        var flown = new DayFlown?[days];
        for (int i = 0; i < days; i++)
        {
            if (tokens[i].Length == 0) continue;
            int colon = tokens[i].IndexOf(':');
            string what = colon < 0 ? tokens[i] : tokens[i][..colon];
            int? delay = what is "?" or "x" ? null : int.Parse(what, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            if (delay is < -240 or > 1440) throw new FormatException("delay");
            flown[i] = new DayFlown(delay, colon < 0 ? null : tokens[i][(colon + 1)..], what == "x");
        }
        return new FlightRow(c[0] == "A" ? FlightDirection.Arrival : FlightDirection.Departure, c[1], c[2], c[3], at, flown);
    }

    private static TurnLink ParseTurn(string s)
    {
        var c = s.Split(':');
        if (c.Length != 4) throw new FormatException("turn");
        return new TurnLink(int.Parse(c[0], NumberStyles.None, CultureInfo.InvariantCulture), int.Parse(c[1], NumberStyles.None, CultureInfo.InvariantCulture),
            int.Parse(c[2], NumberStyles.None, CultureInfo.InvariantCulture), uint.Parse(c[3], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture));
    }

    public static byte[] Zip(ReadOnlySpan<byte> json)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.SmallestSize, leaveOpen: true)) gz.Write(json);
        return ms.ToArray();
    }

    /// <summary>Null when it is no gzip, or holds more than <see cref="MaxBytes"/>.</summary>
    public static byte[]? Unzip(byte[] zipped)
    {
        try
        {
            using var gz = new GZipStream(new MemoryStream(zipped), CompressionMode.Decompress);
            using var ms = new MemoryStream();
            var buf = new byte[16 << 10];
            for (int n; (n = gz.Read(buf, 0, buf.Length)) > 0;)
            {
                if (ms.Length + n > MaxBytes) return null;
                ms.Write(buf, 0, n);
            }
            return ms.ToArray();
        }
        catch (InvalidDataException) { return null; }
    }
}

/// <summary><c>flights/index.json</c>: which packs there are, each with its SHA-256, so a reader fetches only what changed.</summary>
public sealed record FlightIndex(int Version, DateTime Made, Dictionary<string, string> Packs)
{
    public const string FileName = "index.json";

    public string ToJson() => JsonSerializer.Serialize(this, FlightJson.Default.FlightIndex);

    /// <summary>Null when the text is no index of this format; entries that are no airport code are dropped.</summary>
    public static FlightIndex? Parse(ReadOnlySpan<byte> json)
    {
        FlightIndex? i;
        try { i = JsonSerializer.Deserialize(json, FlightJson.Default.FlightIndex); }
        catch (JsonException) { return null; }
        if (i is not { Version: FlightPack.Format, Packs: not null }) return null;
        return i with { Packs = i.Packs.Where(p => FlightPack.IsIcao(p.Key) && p.Value is not null).ToDictionary(p => p.Key, p => p.Value) };
    }

    public static string Hash(ReadOnlySpan<byte> file) => Convert.ToHexString(SHA256.HashData(file));
}

/// <summary>Generated, so the phones' trimmed builds read it without reflection.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(FlightPack))]
[JsonSerializable(typeof(FlightIndex))]
public sealed partial class FlightJson : JsonSerializerContext;
