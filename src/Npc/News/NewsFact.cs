using System;
using System.Text.Json.Serialization;

namespace UnitSport.Npc.News;

// Plain C# (linked into the unit tests and tools/NewsService).

/// <summary>What a fact is about: picks the written line, and later the world event (#2348).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<NewsKind>))]
public enum NewsKind { Other, Weather, Avalanche, Quake, Rail, Road, Fire, Accident, Police, Event, Politics }

/// <summary>Where a fact is, found in the game's own place data: WGS84 degrees, the town or summit and its canton code.</summary>
public sealed record NewsPlace(string Name, string Canton, double Lat, double Lon);

/// <summary>
/// One checked piece of news (#2347): what a source reported, as short English facts and never its text. A line about
/// it must say every <see cref="Numbers"/> and <see cref="Names"/> entry (<see cref="FactChecker"/>) and name <see cref="Source"/>.
/// </summary>
public sealed record NewsFact
{
    /// <summary>The same report gives the same id on every fetch: <c>source:hash</c>.</summary>
    public required string Id { get; init; }
    public NewsKind Kind { get; init; }
    /// <summary>One English clause that reads after "that": "there was an earthquake of magnitude 3.1".</summary>
    public required string What { get; init; }
    /// <summary>English, with its preposition: "near Sierre", "between Lausanne and Vevey"; empty for the whole country.</summary>
    public string Where { get; init; } = "";
    /// <summary>English, absolute (a pack is read hours later): "on 16 December at 14:05"; empty when the source gives none.</summary>
    public string When { get; init; } = "";
    /// <summary>The numbers, dates ("16.12") and times ("14:05") a line has to say.</summary>
    public string[] Numbers { get; init; } = [];
    /// <summary>The names a line has to say; each entry lists the spellings that count ("Genève", "Geneva").</summary>
    public string[][] Names { get; init; } = [];
    /// <summary>The source as an NPC says it: "the Swiss Seismological Service".</summary>
    public required string Source { get; init; }
    /// <summary>The report's page, kept for a person to check the fact against.</summary>
    public string Url { get; init; } = "";
    public DateTime Published { get; init; }
    /// <summary>UTC; an NPC does not bring the fact up after it.</summary>
    public DateTime Expires { get; init; }
    /// <summary>Canton codes it concerns; empty = the whole country.</summary>
    public string[] Cantons { get; init; } = [];
    public NewsPlace? Place { get; init; }
}
