using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using UnitSport.Npc.Model;

namespace UnitSport.Npc.Talk;

/// <summary>
/// The requests for one turn (#2345), as measured with Gemma 4 E4B (<c>docs/notes/npc/model-eval.md</c>). The code picks one thing of the
/// NPC's sheet to talk about and holds it for three turns; the model writes only the line and the question, then the three answers come from a
/// second, small request (<see cref="TwoStepNpcModel"/>, on the machine with the model). The system text (the NPC) and the worked example do
/// not change during a conversation, so the model server keeps what it read of them (<c>cache_prompt</c>). Everything that varies, what
/// the NPC remembers included, is in the messages. The prompt never names the NPC's own language and never asks for news: the news is
/// written by hand and checked (<c>TalkNews</c>); the model reads the short remark that was said, never the checked line.
/// </summary>
public static class TalkPrompt
{
    /// <summary>The messages of the worked example, before the NPC's own.</summary>
    public const int ExampleMessages = 4;

    // the worked example: an invented character, the same in every request
    private const string ExampleLine1 = "Every spring I repaint the waiting room, and by December somebody has drawn a moustache on the timetable. I admire the commitment.";
    private const string ExampleQuestion1 = "Would you pick a bold colour or play it safe?";
    private static readonly string[] ExampleOptions1 = ["Bold, every time.", "What colour is it now?", "Whatever dries fastest."];
    private const string ExampleLine2 = "Pea-soup green, I am afraid, but it grows on you. The village choir rehearses in there on Thursdays, badly and with great joy.";
    private const string ExampleQuestion2 = "Do you sing, or do you prefer to listen?";

    /// <summary>The schema of the first request: the same limits the validator enforces.</summary>
    public static readonly string Schema = JsonSerializer.Serialize(new
    {
        type = "object",
        properties = new
        {
            line = new { type = "string", maxLength = TalkLimits.LineChars },
            question = new { type = "string", maxLength = TalkLimits.QuestionChars },
        },
        required = new[] { "line", "question" },
        additionalProperties = false,
    });

    /// <summary>The schema of a turn whose question and answers are written by hand: the line alone, in one request.</summary>
    public static readonly string LineSchema = JsonSerializer.Serialize(new
    {
        type = "object",
        properties = new { line = new { type = "string", maxLength = TalkLimits.LineChars } },
        required = new[] { "line" },
        additionalProperties = false,
    });

    // said in the message, not the system text: the model server keeps what it read of that
    private const string LineOnly = " Reply with {\"line\": ...} only.";

    private static readonly string OptionsSchema = JsonSerializer.Serialize(new
    {
        type = "object",
        properties = new { options = new { type = "array", minItems = 3, maxItems = 3, items = new { type = "string", maxLength = TalkLimits.OptionChars } } },
        required = new[] { "options" },
        additionalProperties = false,
    });

    // the three tones asked for; a small model sometimes writes them back as the answers (IsEcho)
    private static readonly string[] Tones = ["warm and friendly", "curious and asking for more", "curt, dry or hurried"];

    // the tones, and how they were worded before (a player's PC may still run that), as letters only
    private static readonly HashSet<string> Echoes = [.. Tones.Concat(["curious, asks for more", "curt, dry or in a hurry", "asks for more"]).Select(Letters)];

    /// <summary>An answer that is the instruction's own words and nothing else; one that only uses some of them is an answer.</summary>
    public static bool IsEcho(string option) => Echoes.Contains(Letters(option));

    private static string Letters(string s) =>
        string.Join(' ', new string([.. s.ToLowerInvariant().Select(c => char.IsLetter(c) ? c : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static readonly string OptionsSystem =
        "You write short answers for somebody in a game conversation. A villager in Switzerland says something and asks a question. " +
        "Write three things the other person could answer to the question, each in their own first-person voice, under 10 words, in this order. " +
        $"The first reply is {Tones[0]}, the second is {Tones[1]}, the third is {Tones[2]}. Write the words they say, never a name for the tone.\n" +
        "Reply with one JSON object: {\"options\": [..., ..., ...]}.";

    public static string System(TalkContext c)
    {
        var s = c.Sheet;
        var t = new StringBuilder();
        t.Append(CultureInfo.InvariantCulture, $"You are {s.Name}, {WithArticle(s.Job)}, {s.Age} years old.");
        if (s.Traits.Count > 0) t.Append(" You are ").AppendJoin(", ", s.Traits).Append('.');
        t.Append(" You speak English. A visitor walks up to you, in a game set in Switzerland.\n\n");
        t.Append("Each of your turns is about one thing that you are told. Speak about it in your own voice, like a real person.\n");
        t.Append("Reply with one JSON object: {\"line\": ..., \"question\": ...}.\n");
        t.Append("- line: one or two short sentences, under 25 words. Put something of your own in it: a small story, a detail or an opinion that fits who you are. Use fresh words, and end it as a statement.\n");
        t.Append("- question: one short question to the visitor about the same thing.\n");
        t.Append("Use plain everyday words, the way people really talk, with no flowery comparisons. Name no place, river, lake or person you were not told.");
        return t.ToString();
    }

    /// <summary>
    /// The request for the next turn: <paramref name="answered"/> are the turns of this conversation so far, each with the answer picked (the
    /// last one's answer is what the next turn reacts to); empty = the first turn, which is about what the NPC remembers of earlier talks,
    /// when there are any: <paramref name="visitor"/> (the name of who walked up, "" when unknown) tells an old acquaintance from a new one.
    /// <paramref name="aside"/>: a hand-written remark follows this turn's line (<see cref="TalkNews"/>), so the model only answers.
    /// </summary>
    public static NpcRequest Build(TalkContext c, TalkMemory memory, IReadOnlyList<TalkStep> answered, string visitor = "", bool aside = false)
    {
        var messages = new List<NpcMessage>
        {
            NpcMessage.User("Example, with somebody else. You are Fritz Gasser, a ski lift operator in Val Sura. " + Opening("You want to repaint the waiting room of the lift station this week.")),
            NpcMessage.Assistant(Json(ExampleLine1, ExampleQuestion1)),
            NpcMessage.User(Follow("What colour is it now?", "You like to talk about the village choir.", same: false, asked: true)),
            NpcMessage.Assistant(Json(ExampleLine2, ExampleQuestion2)),
            NpcMessage.User($"Now it is your turn, you are {c.Sheet.Name}. " + (answered.Count == 0 && memory.Exchanges.Count > 0 ? Return(memory.Exchanges[^1], visitor) : Opening(TopicOf(c, 0).Fact))),
        };
        for (int i = 0; i < answered.Count; i++)
        {
            var step = answered[i];
            if (step.Turn.Beat == "news-full") continue;   // the model never reads the checked line: the news remark before it says it all
            messages.Add(NpcMessage.Assistant(Json(step.Turn.Told.Length > 0 ? step.Turn.Told : step.Turn.Line, step.Turn.Question)));
            // the turn this message asks for: after the checked line, when the player asked for it
            bool told = i + 1 < answered.Count && answered[i + 1].Turn.Beat == "news-full";
            int turn = i + (told ? 2 : 1);
            string mood = turn == answered.Count ? memory.Mood : "";
            string feel = mood.Length > 0 ? $" You feel {mood}." : "";
            bool asked = step.Attitude == Attitude.Curious;
            string heard = Heard(step.Chose, asked), answer = asked ? "Answer the question" : "Answer that";
            string fact = TopicOf(c, turn / 3).Fact;
            bool remark = turn == answered.Count ? aside : answered[turn].Turn.Beat == "news-lead";
            messages.Add(NpcMessage.User(
                turn >= TalkLimits.MaxTurns - 1 ? $"{heard}{feel} {answer}, then say goodbye in a few plain English words, with no time of day.{LineOnly}"
                : remark ? $"{heard}{feel} {answer} in one short sentence.{LineOnly}"
                // after the news the hand-written reaction has answered: the answer is not quoted, or the model answers it again
                : told || step.Turn.Beat == "news-lead" ? $"The two of you spoke for a moment about that, and it is over: say nothing about it and do not answer it.{feel} Go on with something new, not said before, about: {fact}"
                : Follow(step.Chose, fact, turn / 3 == (turn - 1) / 3, asked, mood)));
        }
        // the goodbye and the news remark take their question and answers from hand-written turns
        bool lineOnly = answered.Count > 0 && (aside || answered.Count >= TalkLimits.MaxTurns - 1);
        return Sampled(new NpcRequest(System(c), messages) { Schema = lineOnly ? LineSchema : Schema, MaxTokens = lineOnly ? 150 : 220, Timeout = TimeSpan.FromSeconds(14) });
    }

    /// <summary>The second request of a turn: three answers to what the first one wrote.</summary>
    public static NpcRequest OptionsRequest(string line, string question, TimeSpan timeout) => Sampled(new NpcRequest(OptionsSystem,
    [
        NpcMessage.User(Says(ExampleLine1, ExampleQuestion1)),
        NpcMessage.Assistant(JsonSerializer.Serialize(new { options = ExampleOptions1 })),
        NpcMessage.User(Says(line, question)),
    ])
    { Schema = OptionsSchema, MaxTokens = 150, Timeout = timeout });

    /// <summary>
    /// What the model was told, for <see cref="TalkNumbers"/>: the NPC, what it was to talk about, what it remembers and what visitors
    /// answered. Not the worked example.
    /// </summary>
    public static string Facts(NpcRequest request, TalkMemory memory, IReadOnlyList<TalkStep> answered) => string.Join('\n',
        request.Messages.Skip(ExampleMessages).Where(m => m.Role == "user").Select(m => m.Text)
            .Concat(memory.Exchanges.SelectMany(e => new[] { e.Line, e.Question, e.Chose }))
            .Concat(answered.Select(s => s.Chose))
            .Prepend(request.System));

    /// <summary>Gemma 4's sampling, from its model card.</summary>
    private static NpcRequest Sampled(NpcRequest r) => r with { Temperature = 1.0, TopP = 0.95, TopK = 64, MinP = 0, PresencePenalty = 0 };

    /// <summary>The kind of thing turn <paramref name="turn"/> is about (<see cref="TalkTurn.Subject"/>): a subject is held for three turns.</summary>
    public static string SubjectOf(TalkContext c, int turn) => TopicOf(c, turn / 3).Subject;

    /// <summary>One thing of the sheet, from a start that depends on the NPC.</summary>
    private static (string Fact, string Subject) TopicOf(TalkContext c, int index)
    {
        var s = c.Sheet;
        var all = new List<(string, string)> { ($"You work as {WithArticle(s.Job)}{(s.Activity.Length > 0 ? "; right now you are " + s.Activity : "")}.", "job") };
        if (s.Topics.Count > 0) all.Add(($"You like to talk about {s.Topics[0]}.", "topic:" + s.Topics[0]));
        if (s.Goal.Length > 0) all.Add(($"You want to {s.Goal}.", "goal"));
        string home = s.Status switch
        {
            "tourist" => $"You are a tourist from {s.Home}{(s.Place.Length > 0 ? ", visiting " + s.Place : "")}.",
            "commuter" => $"You live elsewhere and come {(s.Place.Length > 0 ? "to " + s.Place : "here")} for work.",
            _ => s.Home.Length > 0 ? $"You live in {s.Home}." : "You live nearby.",
        };
        all.Add((home + (s.Opinion.Length > 0 ? $" You think that {s.Opinion}." : ""), "home"));
        all.Add(("You are in " + c.PlaceLine().Replace("Place: ", ""), "place"));
        if (s.Topics.Count > 1) all.Add(($"You like to talk about {s.Topics[1]}.", "topic:" + s.Topics[1]));
        return all[(int)((s.Seed % (ulong)all.Count + (ulong)index) % (ulong)all.Count)];
    }

    private static string WithArticle(string job) => job.Length > 0 && "aeiou".Contains(char.ToLowerInvariant(job[0])) ? "an " + job : "a " + job;

    private static string Opening(string fact) => "A visitor walks up to you. You have in mind: " + fact;

    /// <summary>The opening when the NPC remembers somebody: that is what is on its mind, so no thing of the sheet.</summary>
    private static string Return(TalkExchange last, string visitor)
    {
        if (last.Who.Length > 0 && string.Equals(last.Who, TalkMemory.Name(visitor), StringComparison.Ordinal))
            return $"{last.Who}, whom you talked with before, is back. Last time you said \"{last.Line}\" and {last.Who} answered \"{last.Chose}\". "
                + $"Open your line with a statement, not a question, that tells {last.Who} you remember what they said, naming the thing. Then add something new about it.";
        string who = last.Who.Length > 0 ? last.Who : "another visitor";
        return $"{(visitor.Length > 0 ? "A new visitor" : "A visitor")} walks up to you. Earlier you talked with {who}: you said \"{last.Line}\" and {who} answered \"{last.Chose}\". "
            + $"Open your line with a statement, not a question, that names {who} and what the two of you talked about. Then add something new about it.";
    }

    private static string Heard(string answer, bool asked) => asked ? $"The visitor asks: \"{answer}\"" : $"The visitor says: \"{answer}\"";

    private static string Follow(string answer, string fact, bool same, bool asked, string mood = "")
    {
        string feel = mood.Length > 0 ? $" You feel {mood}." : "";
        return same
            ? $"{Heard(answer, asked)} {(asked ? "Answer the question" : "Answer that")}, then add something new that you have not said yet.{feel} Still on your mind: {fact}"
            : $"{Heard(answer, asked)} First answer {(asked ? "the question" : "that")} in a few words.{feel} Then move on to: {fact}";
    }

    private static string Says(string line, string question) => $"The villager says: \"{line}\" and asks: \"{question}\"";

    private static string Json(string line, string question) => JsonSerializer.Serialize(new { line, question });
}

/// <summary>A turn of this conversation and the answer picked to it.</summary>
public sealed record TalkStep(TalkTurn Turn, string Chose, Attitude Attitude);
