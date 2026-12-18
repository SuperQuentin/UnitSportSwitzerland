using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using UnitSport.Adventure.Errands;

namespace UnitSport.Npc;

// Plain C#, no Godot: linked into the unit tests (docs/notes/npc/sheets.md).

/// <summary>
/// A row of a character table: a text, its weight, and when it may be drawn. Every <see cref="If"/> must hold and no
/// <see cref="Not"/>; a condition is a tag or several joined by <c>|</c> (any of them). A text with <c>{peak}</c> is only drawn where a
/// peak has a name.
/// </summary>
public sealed record NpcRow
{
    public string Text { get; init; } = "";
    [JsonPropertyName("w")] public int Weight { get; init; } = 1;
    public string[] If { get; init; } = [];
    public string[] Not { get; init; } = [];
    /// <summary>The youngest and oldest it fits, both included.</summary>
    public int[] Age { get; init; } = [0, 200];
    /// <summary>Traits: rows of one kind exclude each other (shy, chatty).</summary>
    public string Kind { get; init; } = "";
    /// <summary>Visitors and roots: the names drawn from (a key of <see cref="NpcTables.Names"/>).</summary>
    public string Names { get; init; } = "";
}

/// <summary>First names, surnames, the language's name in English and its greeting word.</summary>
public sealed record NpcNames
{
    public string Language { get; init; } = "";
    public string Greeting { get; init; } = "";
    public string[] Female { get; init; } = [];
    public string[] Male { get; init; } = [];
    public string[] Surnames { get; init; } = [];
}

/// <summary>A place in a group ("mother"): who may fill it.</summary>
public sealed record NpcRole
{
    public string Text { get; init; } = "";
    public bool? Female { get; init; }
    public int[] Age { get; init; } = [18, 85];
}

/// <summary>A kind of group: its sizes, what it shares beyond home, language, status and topic, its roles in order (the last one repeats), its names and topics.</summary>
public sealed record NpcGroupRow
{
    public string Text { get; init; } = "";
    [JsonPropertyName("w")] public int Weight { get; init; } = 1;
    public string[] If { get; init; } = [];
    public string[] Not { get; init; } = [];
    public int[] Size { get; init; } = [2, NpcGroup.MaxSize];
    public bool SameSurname { get; init; }
    public bool SameJob { get; init; }
    public NpcRole[] Roles { get; init; } = [];
    public NpcRow[] Labels { get; init; } = [];
    /// <summary>What the group talks about; empty = anybody's topics.</summary>
    public NpcRow[] Topics { get; init; } = [];
}

/// <summary>
/// The weighted tables of <c>assets/npc/people.json</c> (#2344), and the draws from them. A draw depends on the seed, the tags and the
/// file alone, so the same build draws the same person everywhere; changing the file changes the people.
/// </summary>
public sealed record NpcTables
{
    public Dictionary<string, NpcNames> Names { get; init; } = new();
    public NpcRow[] Status { get; init; } = [];
    public NpcRow[] Roots { get; init; } = [];
    public NpcRow[] Visitors { get; init; } = [];
    public NpcRow[] Jobs { get; init; } = [];
    public NpcRow[] Traits { get; init; } = [];
    public NpcRow[] Opinions { get; init; } = [];
    public NpcRow[] Moods { get; init; } = [];
    public NpcRow[] Activities { get; init; } = [];
    public NpcRow[] Goals { get; init; } = [];
    public NpcRow[] Topics { get; init; } = [];
    public NpcGroupRow[] Groups { get; init; } = [];

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>Reads <c>people.json</c>. Throws <see cref="JsonException"/> on a file that is not one.</summary>
    public static NpcTables Parse(string json) => JsonSerializer.Deserialize<NpcTables>(json, Options) ?? throw new JsonException("empty");

    // ---- drawing ------------------------------------------------------------------------------------

    /// <summary>0 &lt;= x &lt; 1 for one field of one person: each field has its own, so a row added to one table moves nobody's other fields.</summary>
    public static double Roll(ulong seed, string field) => ErrandHash.Unit(ErrandHash.Mix(seed ^ ErrandHash.Of(field)));

    /// <summary>All of <paramref name="all"/> hold and none of <paramref name="none"/>.</summary>
    public static bool Fits(string[] all, string[] none, IReadOnlySet<string> tags)
    {
        foreach (string c in all) if (!Holds(c, tags)) return false;
        foreach (string c in none) if (Holds(c, tags)) return false;
        return true;
    }

    private static bool Holds(string condition, IReadOnlySet<string> tags)
    {
        foreach (string tag in condition.Split('|')) if (tags.Contains(tag)) return true;
        return false;
    }

    /// <summary>A row by weight among those that fit, or null when none does.</summary>
    public static NpcRow? Pick(NpcRow[] rows, double roll, IReadOnlySet<string> tags, int age, IReadOnlyDictionary<string, string> names, Func<NpcRow, bool>? also = null) =>
        ByWeight(rows.Where(r => age >= r.Age[0] && age <= r.Age[1] && Fits(r.If, r.Not, tags) && Fill(r.Text, names) != null && (also == null || also(r))), r => r.Weight, roll);

    /// <summary>An item by weight, in list order; null for an empty list.</summary>
    public static T? ByWeight<T>(IEnumerable<T> items, Func<T, int> weight, double roll) where T : class
    {
        var list = items.ToList();
        double at = roll * list.Sum(weight);
        foreach (var item in list)
        {
            at -= weight(item);
            if (at < 0) return item;
        }
        return list.LastOrDefault();
    }

    /// <summary>A text with its <c>{words}</c> replaced by the place's names; null when the place has no such name.</summary>
    public static string? Fill(string text, IReadOnlyDictionary<string, string> names)
    {
        var parts = text.Split('{');
        for (int i = 1; i < parts.Length; i++)
        {
            int close = parts[i].IndexOf('}');
            if (close < 0 || !names.TryGetValue(parts[i][..close], out var name)) return null;
            parts[i] = name + parts[i][(close + 1)..];
        }
        return string.Concat(parts);
    }

    // ---- the file's own check -----------------------------------------------------------------------

    private static readonly string[] MomentTags = ["season", "time", "day", "festival"];
    private static readonly string[] OtherTags = ["canton", "lang", "near", "alt", "settled", "cover", "area", "status", "group", "job", "trait", "giver"];
    private static readonly string[] Words =
        ["place", "hut", "station", "ship", "bus", "cablecar", "church", "castle", "lake", "peak", "pass", "dam", "waterfall", "tower", "bridge"];

    /// <summary>
    /// What is wrong with the tables (tier 0 holds the shipped file to none): unknown tags and words, bad weights and ages, and a
    /// moment's tag where it would change who somebody is.
    /// </summary>
    public List<string> Problems()
    {
        var bad = new List<string>();
        var words = Words.ToDictionary(w => w);
        void Conditions(string where, IEnumerable<string> conditions, bool moment)
        {
            foreach (string tag in conditions.SelectMany(c => c.Split('|')))
            {
                string prefix = tag.Split(':')[0];
                bool momentTag = MomentTags.Contains(prefix);
                if (!tag.Contains(':') || !momentTag && !OtherTags.Contains(prefix)) bad.Add($"{where}: unknown tag '{tag}'");
                else if (momentTag && !moment) bad.Add($"{where}: '{tag}' would change who somebody is with the clock");
            }
        }
        void Rows(string table, NpcRow[] rows, bool moment, bool mayBeEmpty = false)
        {
            if (rows.Length == 0 && !mayBeEmpty) bad.Add($"{table}: empty");
            foreach (var r in rows)
            {
                string where = $"{table} '{r.Text}'";
                if (r.Text.Length == 0 || r.Weight <= 0) bad.Add($"{where}: no text or weight");
                if (r.Age.Length != 2 || r.Age[0] > r.Age[1]) bad.Add($"{where}: age");
                if (r.Names.Length > 0 && !Names.ContainsKey(r.Names)) bad.Add($"{where}: no names '{r.Names}'");
                if (Fill(r.Text, words) == null) bad.Add($"{where}: unknown word in braces");
                Conditions(where, r.If.Concat(r.Not), moment);
            }
            // a text may come again under other conditions, to weigh more there
            foreach (var twice in rows.GroupBy(r => (r.Text, string.Join(' ', r.If))).Where(g => g.Count() > 1)) bad.Add($"{table} '{twice.Key.Text}': twice");
        }
        foreach (string lang in new[] { "de", "fr", "it", "rm" }) if (!Names.ContainsKey(lang)) bad.Add($"names: no '{lang}'");
        foreach (var (key, n) in Names)
            if (n.Female.Length == 0 || n.Male.Length == 0 || n.Surnames.Length == 0 || n.Greeting.Length == 0 || n.Language.Length == 0) bad.Add($"names '{key}': incomplete");
        Rows("status", Status, false);
        Rows("roots", Roots, false);
        Rows("visitors", Visitors, false);
        foreach (var v in Visitors) if (v.Names.Length == 0) bad.Add($"visitors '{v.Text}': no names");
        Rows("jobs", Jobs, false);
        Rows("traits", Traits, false);
        Rows("opinions", Opinions, false);
        Rows("moods", Moods, true);
        Rows("activities", Activities, true);
        Rows("goals", Goals, true);
        Rows("topics", Topics, true);
        if (Groups.Length == 0) bad.Add("groups: empty");
        foreach (var g in Groups)
        {
            string where = $"groups '{g.Text}'";
            if (g.Text.Length == 0 || g.Weight <= 0 || g.Size.Length != 2 || g.Size[0] < 2 || g.Size[0] > g.Size[1]) bad.Add($"{where}: text, weight or size");
            if (g.Roles.Length == 0) bad.Add($"{where}: no roles");
            foreach (var r in g.Roles) if (r.Text.Length == 0 || r.Age.Length != 2 || r.Age[0] > r.Age[1]) bad.Add($"{where}: role '{r.Text}'");
            Conditions(where, g.If.Concat(g.Not), false);
            Rows(where + " labels", g.Labels, false);
            Rows(where + " topics", g.Topics, true, mayBeEmpty: true);
        }
        return bad;
    }
}
