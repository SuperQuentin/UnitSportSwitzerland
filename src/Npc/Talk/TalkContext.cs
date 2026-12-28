using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace UnitSport.Npc.Talk;

/// <summary>Where and when a conversation takes place, as the prompt and the written lines need it. Everything is text: no game type.</summary>
public sealed record TalkContext
{
    /// <summary>The NPC's id (a giver's id).</summary>
    public required string NpcId { get; init; }
    public required NpcSheet Sheet { get; init; }
    /// <summary>The canton code, "" when unknown.</summary>
    public string Canton { get; init; } = "";
    /// <summary>The kind of giver ("hut", "station", "post"...): the tag after <c>giver:</c>.</summary>
    public string Kind { get; init; } = "";
    public NpcMoment Moment { get; init; }
    /// <summary>"clear", "cloudy", "overcast", "snow", "rain" or null when the game has none.</summary>
    public string? Weather { get; init; }
    /// <summary>Northern lights stand in the sky there tonight (#2945).</summary>
    public bool Aurora { get; init; }
    /// <summary>The tags the written lines match on: the sheet, the day, the weather, the kind of giver.</summary>
    public IReadOnlyList<string> Tags => _tags ??= BuildTags();
    private IReadOnlyList<string>? _tags;

    private IReadOnlyList<string> BuildTags()
    {
        var t = new List<string> { "status:" + Sheet.Status, "job:" + Sheet.Job, "mood:" + Sheet.Mood };
        foreach (string x in Sheet.Topics) t.Add("topic:" + x);
        foreach (string x in Sheet.Traits) t.Add("trait:" + x);
        if (Sheet.Opinion.Length > 0) t.Add("opinion:" + Sheet.Opinion);
        if (Sheet.Goal.Length > 0) t.Add("goal:" + Sheet.Goal);
        if (Sheet.Activity.Length > 0) t.Add("activity:" + Sheet.Activity);
        t.AddRange(Moment.Tags());
        if (Canton.Length > 0) t.Add("canton:" + Canton);
        if (Kind.Length > 0) t.Add("giver:" + Kind);
        if (Weather != null) t.Add("weather:" + Weather);
        if (Aurora) t.Add("sky:aurora");
        return t;
    }

    /// <summary>One line the prompt gives for the place and the day: the model has no clock and no window.</summary>
    public string PlaceLine()
    {
        string place = Sheet.Place.Length > 0 ? Sheet.Place : "a Swiss village";
        string weather = Weather switch
        {
            "clear" => " The sky is clear.", "cloudy" => " It is cloudy.", "overcast" => " It is grey and overcast.",
            "snow" => " It is snowing.", "rain" => " It is raining.", _ => "",
        };
        if (Aurora) weather += " Northern lights are glowing in the sky.";
        return string.Create(CultureInfo.InvariantCulture, $"Place: {place}, Switzerland. It is {Moment.DayPart} on {Moment.Date:d MMMM} ({Moment.Season}).{weather}");
    }
}
