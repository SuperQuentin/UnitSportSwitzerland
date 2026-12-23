using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq;
using UnitSport.Adventure.Errands;
using UnitSport.Npc.News;

namespace UnitSport.Npc.Talk;

/// <summary>
/// News as small talk (#2345, the owner's feedback on the first prototype): only some NPCs bring it up, by seed and by how near it is to the
/// place, with a short hand-written lead-in that names the subject and the place and nothing the fact does not support (no figures, no
/// tense); the checked full line of the news pack comes only when the player asks for it. The model is never asked to state news. Two NPCs
/// near each other never use the same item (<see cref="TalkClaims"/>), and an expired fact is never used.
/// </summary>
public static class TalkNews
{
    /// <summary>Out of a hundred NPCs, this many follow the news at all.</summary>
    public const int Share = 30;
    public const double NearM = 250;

    /// <summary>This NPC is one who brings up the news, by its seed and no more.</summary>
    public static bool Brings(ulong seed) => ErrandHash.Mix(seed ^ 0x6E657773UL) % 100 < Share;

    /// <summary>The item this NPC would mention: the best fit for its place among those not expired and not taken; null for none.</summary>
    public static NewsEntry? Pick(TalkContext c, IReadOnlyList<NewsEntry> items, DateTime utcNow, Func<string, bool> taken)
    {
        if (!Brings(c.Sheet.Seed)) return null;
        NewsEntry? best = null;
        int bestScore = 0;
        foreach (var e in items)
        {
            if (e.Fact.Expires <= utcNow || taken(e.Fact.Id) || e.Line.Length == 0) continue;
            int score = Relevance(c, e.Fact);
            if (score > bestScore || (score == bestScore && best != null && ErrandHash.Of(e.Fact.Id) % 2 == 0)) { best = e; bestScore = score; }
        }
        return bestScore >= 1 ? best : null;
    }

    /// <summary>3 the fact names this NPC's place, 2 its canton, 1 the whole country, 0 elsewhere.</summary>
    public static int Relevance(TalkContext c, NewsFact f)
    {
        string where = f.Where + " " + f.Place?.Name;
        foreach (string place in new[] { c.Sheet.Home, c.Sheet.Place })
            if (place.Length > 3 && where.Contains(place, StringComparison.OrdinalIgnoreCase)) return 3;
        if (f.Cantons.Length == 0) return 1;
        return c.Canton.Length > 0 && f.Cantons.Contains(c.Canton) ? 2 : 0;
    }

    private static readonly Dictionary<NewsKind, string[]> Leads = new()
    {
        [NewsKind.Weather] = ["By the way, people are talking about the weather{where}.", "Oh, and the weather{where} has everybody talking."],
        [NewsKind.Avalanche] = ["By the way, there is talk of avalanches{where}.", "Oh, and somebody mentioned the avalanche situation{where}."],
        [NewsKind.Quake] = ["By the way, people mention an earthquake{where}.", "Oh, and there is talk of an earthquake{where}."],
        [NewsKind.Rail] = ["By the way, I heard something about the trains{where}.", "Oh, and somebody mentioned the trains{where}."],
        [NewsKind.Road] = ["By the way, there is talk about the roads{where}.", "Oh, and somebody mentioned the roads{where}."],
        [NewsKind.Fire] = ["By the way, there is talk of a fire{where}.", "Oh, and somebody mentioned a fire{where}."],
        [NewsKind.Accident] = ["By the way, people are talking about an accident{where}.", "Oh, and somebody mentioned an accident{where}."],
        [NewsKind.Police] = ["By the way, people are talking about something the police said{where}.", "Oh, and somebody mentioned a police report{where}."],
        [NewsKind.Event] = ["By the way, people are talking about something that is on{where}.", "Oh, and somebody mentioned an event{where}."],
        [NewsKind.Politics] = ["By the way, people are talking politics{where}, as ever.", "Oh, and somebody mentioned politics{where}."],
        [NewsKind.Other] = ["By the way, there is some news going round{where}.", "Oh, and somebody mentioned some news{where}."],
    };

    /// <summary>
    /// The news remark: subject and place by hand, the question, and the answer that asks for more at <see cref="TalkTurn.MoreAt"/>. A place
    /// with a figure in it is left out of what a model reads back (<see cref="TalkTurn.Told"/>).
    /// </summary>
    public static TalkTurn Lead(TalkContext c, NewsEntry e, ulong salt)
    {
        var pool = Leads.GetValueOrDefault(e.Fact.Kind) ?? Leads[NewsKind.Other];
        string where = e.Fact.Where.Length > 0 ? " " + e.Fact.Where : "";
        string text = pool[(int)(ErrandHash.Mix(salt) % (ulong)pool.Length)];
        string line = text.Replace("{where}", where, StringComparison.Ordinal);
        return new TalkTurn(line, "Did you hear about it?", ["Yes, a little.", "No. What is it about?", "I would rather not hear it."])
        {
            By = TalkBy.News, MoreAt = 1, More = e.Line, NewsId = e.Fact.Id, Beat = "news-lead", Topic = "news",
            Told = where.Any(char.IsDigit) ? text.Replace("{where}", "", StringComparison.Ordinal) : "",
        };
    }

    /// <summary>What the NPC says when asked: the checked line, then a question that needs no knowledge it does not have.</summary>
    public static TalkTurn Full(NewsEntry e) => new(e.Line, "What do you make of it?", ["It is good to know.", "Is it serious?", "I will not worry about it."])
    {
        By = TalkBy.News, NewsId = e.Fact.Id, Beat = "news-full", Topic = "news",
    };

    /// <summary>The NPC's answer to what was picked after the full line (a model is never asked what it makes of a fact).</summary>
    public static readonly string[] AfterFull =
    [
        "Better to know than not, I always say.",
        "I only know what I told you. The people who really know are the ones to ask.",
        "A healthy attitude. The weather and the news both come and go.",
    ];

    /// <summary>The answer after the lead-in when the player does not ask for more.</summary>
    public static readonly string[] AfterLead = ["Then you know more than I do.", "", "Fair enough. Not everything is for talking."];
}

/// <summary>Which NPC mentions which item, so two NPCs near each other never say the same one.</summary>
public sealed class TalkClaims
{
    private readonly Dictionary<string, HashSet<string>> _by = [];

    public void Claim(string factId, string npcId)
    {
        if (!_by.TryGetValue(factId, out var set)) _by[factId] = set = [];
        set.Add(npcId);
    }

    /// <summary>The item is taken for <paramref name="npcId"/>: another NPC within <see cref="TalkNews.NearM"/> of it has claimed it. <paramref name="apart"/> is the distance of two NPCs in metres (null when unknown, which counts as near).</summary>
    public bool Taken(string factId, string npcId, Func<string, string, double?> apart)
    {
        if (!_by.TryGetValue(factId, out var set)) return false;
        foreach (string other in set)
            if (other != npcId && (apart(npcId, other) ?? 0) < TalkNews.NearM) return true;
        return false;
    }

    public void Release(string npcId)
    {
        foreach (var set in _by.Values) set.Remove(npcId);
    }
}
