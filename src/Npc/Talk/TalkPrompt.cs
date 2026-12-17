using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using UnitSport.Npc.Model;

namespace UnitSport.Npc.Talk;

/// <summary>
/// The request for one turn (#2345). The system text is the NPC's sheet and the place first and the rules after, and it does not change
/// during a conversation: the model server keeps what it read of it (<c>cache_prompt</c>), so the three replies prepared at once and
/// every later turn only read the messages after it. The varying part (what the player picked) is the last message. The prompt never
/// names the NPC's own language and never asks for news (the news is written by hand and checked, <c>TalkNews</c>).
/// </summary>
public static class TalkPrompt
{
    public const string Rules =
        "You write what this person says to a visitor in an open-world game set in Switzerland. Stay in character and talk like a real person: " +
        "short, natural, never stage directions, never emojis. Everybody speaks English. Never mention news, events, dates or numbers that you were not given.\n" +
        "Reply with one JSON object: {\"line\": ..., \"question\": ..., \"options\": [..., ..., ...]}.\n" +
        "- line: what you say now, one or two short sentences, at most 25 words, with no question mark in it. Do not say hello. Talk about your own life: your work, what you are doing, your goal or your opinion. Never say how you feel by name (\"I am annoyed\"): let the words show it.\n" +
        "- question: one short question to the visitor, about their own taste, life or opinion on the subject of your line (your goal and plans are yours, never ask the visitor about them as if they were theirs); never a repeat of the line, and never say the same line twice. Ask about the subject itself, never about the visitor's day, mood or reason for being here.\n" +
        "- options: three things the visitor can answer to that question, each in the visitor's own voice (\"I ...\", \"Is it ...?\"), at most 10 words, never in your words. " +
        "Three different attitudes, in this order: 1 warm and open, 2 curious, asks you for more, 3 blunt, dry or in a hurry.";

    /// <summary>The schema the reply is held to: the same limits the validator enforces.</summary>
    public static readonly string Schema = JsonSerializer.Serialize(new
    {
        type = "object",
        properties = new
        {
            line = new { type = "string", maxLength = TalkLimits.LineChars },
            question = new { type = "string", maxLength = TalkLimits.QuestionChars },
            options = new { type = "array", minItems = 3, maxItems = 3, items = new { type = "string", maxLength = TalkLimits.OptionChars } },
        },
        required = new[] { "line", "question", "options" },
        additionalProperties = false,
    });

    public static string System(TalkContext c) => c.Sheet.ForPrompt() + "\n" + c.PlaceLine() + "\n\n" + Rules;

    /// <summary>
    /// The request for the next turn: <paramref name="answered"/> are the turns of this conversation so far, each with the answer picked (the
    /// last one's answer is what the next turn reacts to); empty = the first turn. <paramref name="retry"/>: asked again after a refused
    /// reply, a little looser.
    /// </summary>
    public static NpcRequest Build(TalkContext c, TalkMemory memory, IReadOnlyList<TalkStep> answered, bool retry = false)
    {
        var messages = new List<NpcMessage> { NpcMessage.User(Opening(memory, answered.Count == 0)) };
        for (int i = 0; i < answered.Count; i++)
        {
            var step = answered[i];
            messages.Add(NpcMessage.Assistant(JsonOf(step.Turn)));
            messages.Add(NpcMessage.User(Follow(step.Chose, step.Attitude, i == answered.Count - 1 ? memory.Mood : "")));
        }
        return new NpcRequest(System(c), messages)
        {
            Schema = Schema,
            MaxTokens = 220,
            Temperature = retry ? 0.5 : 0.1,
            Timeout = TimeSpan.FromSeconds(14),
        };
    }

    private static string Opening(TalkMemory memory, bool first)
    {
        var s = new StringBuilder("A visitor walks up to you. Do not say hello: it is added for you. ");
        var earlier = memory.Exchanges.TakeLast(2).ToList();
        if (first && earlier.Count > 0)
            s.Append("You have talked with visitors before; you remember: ")
                .Append(string.Join(" ", earlier.Select(e => $"you said \"{e.Line}\" and {(e.Who.Length > 0 ? e.Who : "they")} answered \"{e.Chose}\".")))
                .Append(' ');
        s.Append("Start with something about yourself, then ask your question about your work or something you like to talk about, not about why the visitor is here.");
        return s.ToString();
    }

    private static string Follow(string answer, Attitude attitude, string mood)
    {
        string how = attitude switch { Attitude.Warm => " (friendly)", Attitude.Curious => " (curious)", _ => " (curt)" };
        var s = new StringBuilder($"The visitor answered: \"{answer}\"{how}. React to that in one short sentence, in your own way, then ask a new question about the same subject or a new one of your own. Do not ask what you asked before.");
        if (mood.Length > 0) s.Append($" You feel {mood}.");
        return s.ToString();
    }

    /// <summary>A turn as the model wrote it, for the history.</summary>
    public static string JsonOf(TalkTurn t) => JsonSerializer.Serialize(new { line = t.Line, question = t.Question, options = t.Options });
}

/// <summary>A turn of this conversation and the answer picked to it.</summary>
public sealed record TalkStep(TalkTurn Turn, string Chose, Attitude Attitude);
