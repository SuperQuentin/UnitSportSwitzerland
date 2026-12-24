using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using UnitSport.Adventure.Errands;

namespace UnitSport.Npc.Talk;

/// <summary>One hand-written exchange of the small talk (<c>assets/npc/talk.json</c>): what is said, the question, three answers, and what is said back to each.</summary>
public sealed record TalkBeat(string Id, string[] If, string[] Not, double W, string Topic, string Line, string Question, string[] Options, string[] Replies);

/// <summary>A closing turn: the NPC takes its leave.</summary>
public sealed record TalkCloser(string[] If, string Line, string Question, string[] Options);

/// <summary>
/// The small talk written by hand (#2345), the turns a conversation falls back to and the ones most players see: no model at all. A beat is
/// picked by what holds for the NPC (its topics, job, mood, traits, giver kind, the weather, the time and day: <see cref="Matches"/>),
/// weighted, never one used before by this NPC (its <see cref="TalkMemory"/>) and never the same subject as the turn before. A turn
/// after the first is the NPC's answer to what the player picked, then the next beat. Deterministic for the same NPC, turn and memory.
/// </summary>
public sealed class TalkWritten
{
    public IReadOnlyList<TalkBeat> Beats { get; }
    public IReadOnlyList<TalkCloser> Closers { get; }

    private TalkWritten(List<TalkBeat> beats, List<TalkCloser> closers) { Beats = beats; Closers = closers; }

    public static TalkWritten Empty { get; } = new([], []);

    public static TalkWritten Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var beats = new List<TalkBeat>();
        foreach (var b in doc.RootElement.GetProperty("beats").EnumerateArray())
            beats.Add(new TalkBeat(b.GetProperty("id").GetString()!, Strings(b, "if"), Strings(b, "not"), b.GetProperty("w").GetDouble(), b.GetProperty("topic").GetString()!,
                b.GetProperty("line").GetString()!, b.GetProperty("question").GetString()!, Strings(b, "options"), Strings(b, "replies")));
        var closers = new List<TalkCloser>();
        foreach (var c in doc.RootElement.GetProperty("closers").EnumerateArray())
            closers.Add(new TalkCloser(Strings(c, "if"), c.GetProperty("line").GetString()!, c.GetProperty("question").GetString()!, Strings(c, "options")));
        return new TalkWritten(beats, closers);
    }

    private static string[] Strings(JsonElement e, string name) =>
        e.TryGetProperty(name, out var a) ? a.EnumerateArray().Select(x => x.GetString()!).ToArray() : [];

    /// <summary>Every pattern holds (<c>kind:value</c> is that tag exactly, <c>kind~word</c> a tag of that kind holding the word, <c>a|b</c> either).</summary>
    public static bool Matches(IReadOnlyList<string> patterns, IReadOnlyList<string> tags)
    {
        foreach (string p in patterns)
        {
            bool any = false;
            foreach (string alt in p.Split('|'))
                if (One(alt, tags)) { any = true; break; }
            if (!any) return false;
        }
        return true;
    }

    private static bool One(string pattern, IReadOnlyList<string> tags)
    {
        int tilde = pattern.IndexOf('~');
        if (tilde > 0)
        {
            string prefix = pattern[..tilde] + ":", word = pattern[(tilde + 1)..];
            foreach (string t in tags)
                if (t.StartsWith(prefix, StringComparison.Ordinal) && t.Contains(word, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        foreach (string t in tags) if (string.Equals(t, pattern, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static readonly string[][] Generic =
    [
        ["Thank you for that.", "That is kind of you.", "Good of you to say so."],
        ["Good question. I would have to think about that one.", "I could not tell you properly right now.", "You have got me there, I have no good answer ready."],
        ["All right.", "Fair enough.", "Not a talker, then. That is all right."],
    ];

    // said before a written line that leaves what a model was talking about
    private static readonly string[] Bridges =
    [
        "That reminds me of something else.", "Let me tell you something else instead.", "While I have you, here is another thing.", "Anyway, something else.",
    ];

    /// <summary>The first turn, without the hello (the engine puts the NPC's greeting in front).</summary>
    public TalkTurn First(TalkContext c, TalkMemory m, ulong salt) => Build(c, m, "", salt, null);

    /// <summary>The turn after <paramref name="prev"/> when the player picked <paramref name="choice"/>.</summary>
    public TalkTurn Next(TalkContext c, TalkMemory m, TalkTurn prev, int choice, ulong salt, string? reaction = null)
    {
        reaction ??= Reaction(prev, choice, salt);
        // after a model's turn: stay on its subject when a written line can, else say that it changes
        return Build(c, m, reaction, salt, prev.Topic, prev.Beat.Length == 0 ? prev.Subject : null);
    }

    /// <summary>What is said back to the answer picked: the beat's own reply, else one that does not pretend to answer.</summary>
    public string Reaction(TalkTurn prev, int choice, ulong salt)
    {
        if (prev.Beat.Length > 0 && Beats.FirstOrDefault(b => b.Id == prev.Beat) is { } beat && choice < beat.Replies.Length) return beat.Replies[choice];
        var pool = Generic[Math.Clamp(choice, 0, 2)];
        return pool[(int)(salt % (ulong)pool.Length)];
    }

    /// <summary>The beat speaks of the same kind of thing as <see cref="TalkTurn.Subject"/>.</summary>
    public static bool About(TalkBeat b, TalkContext c, string subject)
    {
        bool Has(string token) => b.Line.Contains(token, StringComparison.Ordinal);
        bool If(params string[] kinds) => b.If.Any(p => kinds.Any(k => p.StartsWith(k, StringComparison.Ordinal)));
        if (subject.StartsWith("topic:", StringComparison.Ordinal))
            return (Has("{topic}") && c.Sheet.Topics.Count > 0 && subject == "topic:" + c.Sheet.Topics[0]) || (If("topic") && b.If.Any(p => p.StartsWith("topic", StringComparison.Ordinal) && Matches([p], [subject])));
        return subject switch
        {
            "job" => Has("{activity}") || If("job", "giver"),
            "goal" => Has("{goal}") || If("goal"),
            "home" => !If("topic") && (Has("{place}") || If("status")),
            "place" => !If("topic") && If("weather", "time", "season"),
            _ => false,
        };
    }

    private TalkTurn Build(TalkContext c, TalkMemory m, string reaction, ulong salt, string? lastTopic, string? subject = null)
    {
        var tags = c.Tags;
        var eligible = new List<(TalkBeat Beat, double W)>();
        for (int pass = 0; pass < 2 && eligible.Count == 0; pass++)
        {
            foreach (var b in Beats)
            {
                if (!Matches(b.If, tags) || b.Not.Any(n => Matches([n], tags))) continue;
                if (pass == 0 && (m.Used(b.Id) || b.Topic == lastTopic)) continue;
                if (Fill(b.Line, c) is null) continue;
                // what speaks to this NPC in particular weighs more than what fits everybody
                eligible.Add((b, b.W * (1 + b.If.Length * 0.5)));
            }
        }
        if (subject != null)
        {
            var same = eligible.Where(e => About(e.Beat, c, subject)).ToList();
            if (same.Count > 0) eligible = same;
            else reaction += " " + Bridges[(int)(ErrandHash.Mix(salt ^ 0xB41D6E) % (ulong)Bridges.Length)];
        }
        if (eligible.Count == 0) return Fallback(c, reaction);
        double total = eligible.Sum(e => e.W), roll = ErrandHash.Unit(ErrandHash.Mix(salt ^ 0x9E3779B97F4A7C15UL)) * total;
        var pick = eligible[^1].Beat;
        foreach (var (beat, w) in eligible)
        {
            roll -= w;
            if (roll < 0) { pick = beat; break; }
        }
        string line = Fill(pick.Line, c)!;
        string question = Fill(pick.Question, c) ?? pick.Question;
        string[] options = pick.Options.Select(o => Fill(o, c) ?? o).ToArray();
        return new TalkTurn(reaction.Length > 0 ? reaction + " " + line : line, question, options) { Beat = pick.Id, Topic = pick.Topic, By = TalkBy.Written };
    }

    /// <summary>A last resort for a build whose table is empty or used up: a line that is always true.</summary>
    private static TalkTurn Fallback(TalkContext c, string reaction)
    {
        string line = (reaction.Length > 0 ? reaction + " " : "") + "It is a quiet day, and I do not mind talking for a bit.";
        return new TalkTurn(line, "What are you up to today?", ["Just walking around.", "Looking for something to do.", "Nothing much, really."]) { Beat = "fallback", Topic = "fallback" };
    }

    /// <summary>The NPC takes its leave. <paramref name="tail"/>: a model writes the line, so not a closer whose question answers its own line (the trait ones).</summary>
    public TalkTurn Close(TalkContext c, TalkMemory m, TalkTurn? prev, int choice, ulong salt, string? reaction = null, bool tail = false)
    {
        reaction ??= prev == null ? "" : Reaction(prev, choice, salt);
        var tags = c.Tags;
        var fit = Closers.Where(x => x.If.Length > 0 && Matches(x.If, tags) && !(tail && x.If.Any(p => p.Contains("trait~", StringComparison.Ordinal)))).ToList();
        if (fit.Count == 0) fit = Closers.Where(x => x.If.Length == 0).ToList();
        if (fit.Count == 0) return new TalkTurn(reaction + " It was good to talk. Take care.", "Shall we leave it there?", ["Yes, take care.", "I enjoyed it.", "Good, I have to go."]) { Ends = true };
        var pick = fit[(int)(ErrandHash.Mix(salt ^ 0x51ED270B) % (ulong)fit.Count)];
        return new TalkTurn(reaction.Length > 0 ? reaction + " " + pick.Line : pick.Line, pick.Question, pick.Options) { Ends = true, Beat = "close", Topic = "close" };
    }

    /// <summary>The text with its <c>{place}</c>, <c>{opinion}</c>, <c>{goal}</c>, <c>{activity}</c> and <c>{topic}</c> from the sheet; null when one of them is empty.</summary>
    public static string? Fill(string text, TalkContext c)
    {
        if (text.IndexOf('{') < 0) return text;
        var s = c.Sheet;
        string? V(string key) => key switch
        {
            "place" => s.Home.Length > 0 ? s.Home : s.Place,
            "opinion" => s.Opinion,
            "goal" => s.Goal,
            "activity" => s.Activity,
            "topic" => s.Topics.Count > 0 ? s.Topics[0] : "",
            _ => "",
        };
        foreach (string key in new[] { "place", "opinion", "goal", "activity", "topic" })
        {
            string token = "{" + key + "}";
            if (!text.Contains(token, StringComparison.Ordinal)) continue;
            string v = V(key) ?? "";
            if (v.Length == 0) return null;
            text = text.Replace(token, v, StringComparison.Ordinal);
        }
        return text;
    }
}
