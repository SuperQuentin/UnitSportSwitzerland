using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnitSport.Npc.News;

// Plain C# (linked into the unit tests and tools/NewsService).

/// <summary>A fact with a line ready to be said about it, for a player whose PC runs no model.</summary>
public sealed record NewsEntry(NewsFact Fact, string Line, NewsWriter.By By);

/// <summary>One region's lines, <c>news/&lt;region&gt;.json</c>: a canton code, or <c>CH</c> for what concerns the whole country.</summary>
public sealed record NewsPack(int Version, string Region, DateTime Made, NewsEntry[] Entries)
{
    /// <summary>The format: a reader takes only its own. A field added with a default keeps it.</summary>
    public const int Format = 1;
    public const string Country = "CH";
    /// <summary>A bigger file is not ours (the real ones are tens of KB).</summary>
    public const int MaxBytes = 4 << 20;

    public string ToJson() => JsonSerializer.Serialize(this, NewsJson.Default.NewsPack);

    /// <summary>Null when the text is no pack of this format and region. Entries that could not be said are dropped.</summary>
    public static NewsPack? Parse(ReadOnlySpan<byte> json, string region)
    {
        NewsPack? p;
        try { p = JsonSerializer.Deserialize(json, NewsJson.Default.NewsPack); }
        catch (JsonException) { return null; }
        if (p is not { Version: Format } || p.Region != region || p.Entries is null) return null;
        return p with { Entries = p.Entries.Where(e => e is { Fact: not null, Line: not null } && NewsWriter.Speakable(e.Line)).ToArray() };
    }

    /// <summary>A region code as it may be used in a file name: two capital letters, whatever the index says.</summary>
    public static bool IsRegion(string? code) => code is { Length: 2 } && code.All(c => c is >= 'A' and <= 'Z');
}

/// <summary><c>news/index.json</c>: which packs there are, each with its SHA-256, so a client fetches only what changed.</summary>
public sealed record NewsIndex(int Version, DateTime Made, Dictionary<string, string> Packs)
{
    public const string FileName = "index.json";

    public string ToJson() => JsonSerializer.Serialize(this, NewsJson.Default.NewsIndex);

    /// <summary>Null when the text is no index of this format; entries with an odd region code are dropped.</summary>
    public static NewsIndex? Parse(ReadOnlySpan<byte> json)
    {
        NewsIndex? i;
        try { i = JsonSerializer.Deserialize(json, NewsJson.Default.NewsIndex); }
        catch (JsonException) { return null; }
        if (i is not { Version: NewsPack.Format, Packs: not null }) return null;
        return i with { Packs = i.Packs.Where(p => NewsPack.IsRegion(p.Key) && p.Value is not null).ToDictionary(p => p.Key, p => p.Value) };
    }

    public static string Hash(ReadOnlySpan<byte> file) => Convert.ToHexString(SHA256.HashData(file));
}

/// <summary>Generated, so the phones' trimmed builds read it without reflection.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(NewsPack))]
[JsonSerializable(typeof(NewsIndex))]
[JsonSerializable(typeof(NewsFact[]))]
[JsonSerializable(typeof(Dictionary<string, NewsEntry>))]
public sealed partial class NewsJson : JsonSerializerContext;
