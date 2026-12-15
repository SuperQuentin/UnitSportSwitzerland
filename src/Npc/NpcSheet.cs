using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnitSport.Adventure.Errands;
using UnitSport.Adventure.Places;

namespace UnitSport.Npc;

// Plain C#, no Godot: linked into the unit tests (docs/notes/npc/sheets.md).

/// <summary>
/// Who an NPC is and how its day goes (#2344), drawn from a seed and the place without any model. The first block is the person: it
/// depends on the seed, the place and the tables only, so it is the same every day. <see cref="Mood"/>, <see cref="Goal"/> and
/// <see cref="Topics"/> change with the day, <see cref="Activity"/> with the part of the day. NPCs speak English; the region shows in
/// the <see cref="Greeting"/> and the names.
/// </summary>
public sealed record NpcSheet
{
    public ulong Seed { get; init; }
    public string FirstName { get; init; } = "";
    public string Surname { get; init; } = "";
    public bool Female { get; init; }
    public int Age { get; init; }
    /// <summary>The NPC's own language ("Swiss German"): flavour, never what it talks in.</summary>
    public string Language { get; init; } = "";
    public string Greeting { get; init; } = "";
    /// <summary>local, commuter or tourist.</summary>
    public string Status { get; init; } = "";
    public string Job { get; init; } = "";
    /// <summary>Where it lives: the village here for a local, a tourist's town, "" for a commuter.</summary>
    public string Home { get; init; } = "";
    public string Place { get; init; } = "";
    public IReadOnlyList<string> Traits { get; init; } = [];
    public string Opinion { get; init; } = "";

    public string Mood { get; init; } = "";
    public string Goal { get; init; } = "";
    public IReadOnlyList<string> Topics { get; init; } = [];
    public string Activity { get; init; } = "";

    /// <summary>Its part in its group ("mother"), "" alone.</summary>
    public string Role { get; init; } = "";

    public string Name => $"{FirstName} {Surname}";

    /// <summary>The sheet as a prompt says it: the person first, the day after, so a model server reuses what did not change.</summary>
    public string ForPrompt()
    {
        var s = new StringBuilder();
        s.Append(CultureInfo.InvariantCulture, $"You are {Name}, {Age}, {(Female ? "a woman" : "a man")}. Your job: {Job}.");
        s.Append(Status switch
        {
            "tourist" => $" You are a tourist from {Home}{(Place.Length > 0 ? ", visiting " + Place : "")}.",
            "commuter" => $" You live elsewhere and come {(Place.Length > 0 ? "to " + Place : "here")} for work.",
            _ => Home.Length > 0 ? $" You live in {Home}." : " You live nearby.",
        });
        // never its own language: told "your own language is French", Raon-1 nano answers in French (docs/notes/npc/sheets.md)
        s.Append($" You speak only English, every word of it; the one exception is your hello, \"{Greeting}\".");
        if (Traits.Count > 0) s.Append($" You are {string.Join(", ", Traits)}.");
        if (Opinion.Length > 0) s.Append($" You think that {Opinion}.");
        s.Append('\n');
        if (Mood.Length > 0) s.Append($"Today you are {Mood}.");
        if (Activity.Length > 0) s.Append($" Right now you are {Activity}.");
        if (Goal.Length > 0) s.Append($" You want to {Goal}.");
        if (Topics.Count > 0) s.Append($" You like to talk about {string.Join(" and ", Topics)}.");
        return s.ToString();
    }

    /// <summary>One person at a place.</summary>
    public static NpcSheet Draw(ulong seed, NpcPlace place, NpcMoment moment, NpcTables tables) => Draw(seed, place, moment, tables, new NpcGiven());

    /// <summary>
    /// An errand giver's sheet, from its id: the surname, title, language and trade it already has in the dialogue
    /// (<see cref="GiverNames"/>), the rest drawn. Everything it depends on is the same on every peer.
    /// </summary>
    public static NpcSheet ForGiver(Giver giver, PoiCatalogue pois, NpcMoment moment, NpcTables tables, INpcAreas? areas = null)
    {
        ulong seed = ErrandHash.Of(giver.Id);
        string language = GiverNames.Language(giver.Canton, seed);
        var place = NpcPlace.At(giver.Pos, giver.Canton, language, pois, areas);
        return Draw(seed, place, moment, tables, new NpcGiven
        {
            Status = "local", Surname = GiverNames.Surname(giver.Id, giver.Canton), Names = language,
            Female = (seed & 1) != 0,   // the bit the dialogue's "Herr" and "Frau" read
            Job = GiverNames.Role(giver.Kind, "de"), Age = (24, 68), Tags = ["giver:any", "giver:" + GiverCatalogue.Tag(giver.Kind)],
        });
    }

    /// <summary>The draw behind every sheet; <paramref name="given"/> is what is decided already (a giver's trade, a group's home).</summary>
    internal static NpcSheet Draw(ulong seed, NpcPlace place, NpcMoment moment, NpcTables tables, NpcGiven given)
    {
        var names = place.Names;
        var tags = new HashSet<string>(place.Tags, StringComparer.Ordinal);
        tags.UnionWith(given.Tags);
        double Roll(string field) => NpcTables.Roll(seed, field);
        string Text(NpcRow? row) => row == null ? "" : NpcTables.Fill(row.Text, names) ?? "";

        // ---- the person
        string status = given.Status ?? DrawStatus(seed, place, tables, tags);
        tags.Add("status:" + status);
        int age = given.Age.Min + (int)(Roll("age") * (given.Age.Max - given.Age.Min + 1));
        bool female = given.Female ?? Roll("gender") < 0.5;
        var drawn = given.Home != null && given.Names != null ? default : DrawHome(seed, place, tables, tags, status);
        string home = given.Home ?? drawn.Home;
        var region = tables.Names.GetValueOrDefault(place.Language) ?? Nobody;
        var people = tables.Names.GetValueOrDefault(given.Names ?? drawn.Names) ?? region;
        // a local whose family came from abroad still speaks and greets as the region does
        var spoken = status == "tourist" ? people : region;
        string job = given.Job ?? DrawJob(seed, place, tables, tags, age);
        tags.Add("job:" + job);
        var traits = new List<NpcRow>();
        int wanted = 2 + (int)(Roll("traits") * 2);
        for (int i = 0; i < wanted; i++)
            if (NpcTables.Pick(tables.Traits, Roll("trait" + i), tags, age, names,
                    r => traits.TrueForAll(had => had.Text != r.Text && (r.Kind.Length == 0 || had.Kind != r.Kind))) is { } t) traits.Add(t);
        foreach (var t in traits) tags.Add("trait:" + t.Text);
        string opinion = Text(NpcTables.Pick(tables.Opinions, Roll("opinion"), tags, age, names));

        // ---- the day: another seed each day, and for the activity each part of it
        ulong day = DaySeed(seed, moment);
        tags.UnionWith(moment.Tags());
        string mood = Text(NpcTables.Pick(tables.Moods, NpcTables.Roll(day, "mood"), tags, age, names));
        string goal = Text(NpcTables.Pick(tables.Goals, NpcTables.Roll(day, "goal"), tags, age, names));
        string activity = given.Activity ?? DrawActivity(day, place, moment, tables, tags, age);
        var topics = new List<string>();
        if (given.Topic.Length > 0) topics.Add(given.Topic);
        int count = 1 + (int)(NpcTables.Roll(day, "topics") * 2);
        while (topics.Count < count
            && NpcTables.Pick(tables.Topics, NpcTables.Roll(day, "topic" + topics.Count), tags, age, names, r => !topics.Contains(Text(r))) is { } topic)
            topics.Add(Text(topic));

        return new NpcSheet
        {
            Seed = seed, Female = female, Age = age, Language = spoken.Language, Greeting = spoken.Greeting, Status = status, Job = job, Home = home,
            Place = place.Name, FirstName = FirstNameOf(seed, people, female, given.Taken),
            Surname = given.Surname ?? people.Surnames[(int)(Roll("surname") * people.Surnames.Length)],
            Traits = traits.ConvertAll(t => t.Text), Opinion = opinion, Mood = mood, Goal = goal, Activity = activity, Topics = topics, Role = given.Role,
        };
    }

    /// <summary>Who there is when the tables have no names at all (a build without its file).</summary>
    private static readonly NpcNames Nobody = new() { Greeting = "Hello", Female = ["Andrea"], Male = ["Andrea"], Surnames = ["Muster"] };

    internal static ulong DaySeed(ulong seed, NpcMoment moment) => ErrandHash.Mix(seed ^ ErrandHash.Of(moment.Date.DayNumber));

    /// <summary>A middle age for the draws that hold for a whole group, or come before the age.</summary>
    internal const int AnyAge = 40;

    internal static string DrawStatus(ulong seed, NpcPlace place, NpcTables tables, IReadOnlySet<string> tags) =>
        NpcTables.Pick(tables.Status, NpcTables.Roll(seed, "status"), tags, AnyAge, place.Names)?.Text ?? "local";

    /// <summary>Where somebody lives and which names the family has: a tourist's town and tongue, else the village here and, for some, names from abroad.</summary>
    internal static (string Home, string Names) DrawHome(ulong seed, NpcPlace place, NpcTables tables, IReadOnlySet<string> tags, string status)
    {
        if (status == "tourist" && NpcTables.Pick(tables.Visitors, NpcTables.Roll(seed, "home"), tags, AnyAge, place.Names) is { } v) return (v.Text, v.Names);
        var roots = NpcTables.Pick(tables.Roots, NpcTables.Roll(seed, "roots"), tags, AnyAge, place.Names);
        return (status == "local" ? place.Name : "", roots is { Names.Length: > 0 } ? roots.Names : place.Language);
    }

    internal static string DrawJob(ulong seed, NpcPlace place, NpcTables tables, IReadOnlySet<string> tags, int age) =>
        NpcTables.Pick(tables.Jobs, NpcTables.Roll(seed, "job"), tags, age, place.Names) is { } row ? NpcTables.Fill(row.Text, place.Names)! : "between jobs";

    /// <summary>What somebody does at this part of the day; <paramref name="tags"/> hold the moment's.</summary>
    internal static string DrawActivity(ulong day, NpcPlace place, NpcMoment moment, NpcTables tables, IReadOnlySet<string> tags, int age) =>
        NpcTables.Pick(tables.Activities, NpcTables.Roll(day, "activity:" + moment.DayPart), tags, age, place.Names) is { } row ? NpcTables.Fill(row.Text, place.Names)! : "";

    /// <summary>A first name nobody in the group has yet (the next free one of the list, while there is one).</summary>
    private static string FirstNameOf(ulong seed, NpcNames names, bool female, IReadOnlyCollection<string> taken)
    {
        var list = female ? names.Female : names.Male;
        int at = (int)(NpcTables.Roll(seed, "first") * list.Length);
        for (int i = 0; i < list.Length; i++)
            if (!taken.Contains(list[(at + i) % list.Length])) return list[(at + i) % list.Length];
        return list[at];
    }
}

/// <summary>What is decided before a sheet is drawn; null leaves it to the draw.</summary>
internal sealed record NpcGiven
{
    public string? Status { get; init; }
    public string? Surname { get; init; }
    public string? Home { get; init; }
    /// <summary>The key of the names (and of a tourist's language).</summary>
    public string? Names { get; init; }
    public string? Job { get; init; }
    public bool? Female { get; init; }
    public (int Min, int Max) Age { get; init; } = (18, 85);
    public string Topic { get; init; } = "";
    public string? Activity { get; init; }
    public string Role { get; init; } = "";
    public string[] Tags { get; init; } = [];
    public IReadOnlyCollection<string> Taken { get; init; } = [];
}
