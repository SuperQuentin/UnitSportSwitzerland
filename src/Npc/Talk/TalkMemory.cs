using System;
using System.Collections.Generic;
using System.Linq;

namespace UnitSport.Npc.Talk;

/// <summary>One thing said and one answer picked: what the NPC remembers of a conversation.</summary>
public sealed record TalkExchange(string Line, string Question, string Chose, Attitude Attitude, string Who);

/// <summary>
/// What an NPC remembers (#2345): what it said and what was chosen, the beats and questions already used, and the mood the answers
/// left. It belongs to the NPC, not to a player, so a second visitor meets an NPC that remembers the first. Bounded: at most
/// <see cref="MaxExchanges"/> exchanges of at most <see cref="MaxText"/> characters each, and <see cref="MaxMarks"/> used beats.
/// </summary>
public sealed class TalkMemory
{
    public const int MaxExchanges = 12, MaxText = 160, MaxMarks = 48;

    private readonly List<TalkExchange> _exchanges = [];
    private readonly List<string> _beats = [];
    private int _warm, _curt;

    public IReadOnlyList<TalkExchange> Exchanges => _exchanges;
    public IReadOnlyList<string> Beats => _beats;
    /// <summary>The last time anything was added or asked (seconds, the engine's clock).</summary>
    public double Touched { get; set; }

    /// <summary>The questions asked so far, for a model not to ask one twice.</summary>
    public IEnumerable<string> Asked => _exchanges.Select(e => e.Question);
    public IEnumerable<string> Said => _exchanges.Select(e => e.Line);

    public void Add(TalkExchange e)
    {
        _exchanges.Add(e with { Line = Cut(e.Line), Question = Cut(e.Question), Chose = Cut(e.Chose), Who = Name(e.Who) });
        if (_exchanges.Count > MaxExchanges) _exchanges.RemoveAt(0);
        if (e.Attitude == Attitude.Warm) _warm++;
        else if (e.Attitude == Attitude.Curt) _curt++;
    }

    /// <summary>A visitor's name as it is remembered.</summary>
    public static string Name(string who) => Cut(who, 24);

    public void Use(string beat)
    {
        if (beat.Length == 0 || _beats.Contains(beat)) return;
        _beats.Add(beat);
        if (_beats.Count > MaxMarks) _beats.RemoveAt(0);
    }

    public bool Used(string beat) => _beats.Contains(beat);

    /// <summary>How it feels about the people it talked to, "" when nothing leans either way.</summary>
    public string Mood => (_warm - _curt) switch
    {
        >= 3 => "fond of the people who talk to you",
        >= 1 => "warming to the people who talk to you",
        <= -3 => "tired of rude visitors",
        <= -1 => "a little put off by the last visitor",
        _ => "",
    };

    /// <summary>The attitude counts, for the written lines' tone.</summary>
    public (int Warm, int Curt) Counts => (_warm, _curt);

    /// <summary>A rough size in characters, for the bound a test holds it to.</summary>
    public int Size => _exchanges.Sum(e => e.Line.Length + e.Question.Length + e.Chose.Length + e.Who.Length) + _beats.Sum(b => b.Length);

    // at a word's end where there is one: the NPC is told this text again, and would say half a word back
    private static string Cut(string s, int max = MaxText) => s.Length <= max ? s : s[..(s.LastIndexOf(' ', max) is > 0 and var i ? i : max)];
}

/// <summary>
/// Every NPC's memory, kept while a player is within <see cref="NearM"/> and for <see cref="ForgetAfter"/> seconds after the last one
/// left (#2345: "dropped once no player has been within 400 m for a few minutes"). At most <see cref="MaxNpcs"/> NPCs; the one longest
/// untouched goes first.
/// </summary>
public sealed class TalkMemoryBook
{
    public const double NearM = 400, ForgetAfter = 300;
    public const int MaxNpcs = 256;

    private readonly Dictionary<string, TalkMemory> _memories = [];

    public int Count => _memories.Count;

    public TalkMemory Of(string npcId, double now)
    {
        if (!_memories.TryGetValue(npcId, out var m))
        {
            if (_memories.Count >= MaxNpcs) _memories.Remove(_memories.MinBy(p => p.Value.Touched).Key);
            _memories[npcId] = m = new TalkMemory();
        }
        m.Touched = now;
        return m;
    }

    public bool Has(string npcId) => _memories.ContainsKey(npcId);

    /// <summary>Forgets the NPCs nobody was near for <see cref="ForgetAfter"/> s. <paramref name="near"/> says whether a player is within <see cref="NearM"/> of one now; an NPC nobody is near is not touched. Returns the ids dropped.</summary>
    public List<string> Sweep(double now, Func<string, bool> near)
    {
        var dropped = new List<string>();
        foreach (var (id, m) in _memories)
        {
            if (near(id)) m.Touched = now;
            else if (now - m.Touched > ForgetAfter) dropped.Add(id);
        }
        foreach (string id in dropped) _memories.Remove(id);
        return dropped;
    }
}
