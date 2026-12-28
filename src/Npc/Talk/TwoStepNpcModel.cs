using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using UnitSport.Npc.Model;

namespace UnitSport.Npc.Talk;

// Plain C#, no Godot: linked into the unit tests (docs/notes/npc/conversations.md).

/// <summary>
/// A turn in two requests (#2345): a conversation request (<see cref="TalkPrompt.Schema"/>) asks the model for the line and the question,
/// then for the three answers, and gives back one reply with all three, the shape <see cref="TalkValidator"/> reads. It wraps the model
/// on the machine that has it, so a player's PC is asked once over the network. The line streams through while the first request writes it,
/// and both stay inside the request's timeout. A line alone (<see cref="TalkPrompt.LineSchema"/>) is one request, its line tidied the same
/// way. Any other request (news, warm-up, the model check) passes through.
/// </summary>
public sealed class TwoStepNpcModel(INpcModel inner) : INpcModel
{
    public bool Available => inner.Available;

    public void Dispose() => inner.Dispose();

    public async Task<NpcReply> Ask(NpcRequest request, Action<string>? onText = null, CancellationToken cancel = default)
    {
        bool lineOnly = request.Schema == TalkPrompt.LineSchema;
        if (request.Schema != TalkPrompt.Schema && !lineOnly) return await inner.Ask(request, onText, cancel).ConfigureAwait(false);
        var clock = Stopwatch.StartNew();
        var first = await inner.Ask(request, onText, cancel).ConfigureAwait(false);
        if (!first.Ok) return first;
        string line, question = "";
        try
        {
            using var doc = JsonDocument.Parse(first.Text);
            line = doc.RootElement.GetProperty("line").GetString() ?? "";
            if (!lineOnly) question = doc.RootElement.GetProperty("question").GetString() ?? "";
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return new(NpcReplyState.BadReply, first.Text, "not a line and a question: " + e.Message);
        }
        line = Statements(line.Replace("*", ""));
        if (lineOnly) return new(NpcReplyState.Ok, JsonSerializer.Serialize(new { line }));
        question = question.Replace("*", "");
        // no answers for a turn that will be refused: the stand-ins make it a whole reply, so the engine refuses it for the line and asks again
        if (line.Contains('?')) return new(NpcReplyState.Ok, JsonSerializer.Serialize(new { line, question, options = new[] { "Yes.", "Why?", "No." } }));
        // answers that are the instruction itself are asked for once more; if they come again, the engine gets them, refuses them and asks anew
        string[]? options = null;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var left = request.Timeout - clock.Elapsed;
            if (left <= TimeSpan.Zero) break;
            var second = await inner.Ask(TalkPrompt.OptionsRequest(line, question, left), null, cancel).ConfigureAwait(false);
            if (!second.Ok)
            {
                if (options == null) return second;
                break;
            }
            try
            {
                using var doc = JsonDocument.Parse(second.Text);
                options = doc.RootElement.GetProperty("options").EnumerateArray().Select(o => o.GetString() ?? "").ToArray();
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException)
            {
                return new(NpcReplyState.BadReply, second.Text, "not three answers: " + e.Message);
            }
            if (!options.Any(TalkPrompt.IsEcho)) break;
        }
        if (options == null) return new(NpcReplyState.TimedOut, first.Text, "no time left for the answers");
        return new(NpcReplyState.Ok, JsonSerializer.Serialize(new { line, question, options }));
    }

    // a sentence ends at its marks (and closing quotes) before a capital or the end, so a quoted question in mid-sentence stays whole
    internal static readonly Regex SentenceEnd = new(@"(?<=[.!?…][""'”’»]*)(?<!\b(?:Mr|Mrs|Ms|Dr|St|Mt)\.)\s+(?=[""'“‘«]*\p{Lu})", RegexOptions.CultureInvariant);
    private static readonly Regex Asks = new(@"\?[.!?…""'”’»]*$", RegexOptions.CultureInvariant);

    /// <summary>
    /// The line without its questions (the question has its own field), when a statement of four words or more is left; else as it came,
    /// for the validator to refuse.
    /// </summary>
    private static string Statements(string line)
    {
        if (!line.Contains('?')) return line;
        var kept = SentenceEnd.Split(line.Trim()).Where(s => !Asks.IsMatch(s)).ToList();
        return kept.Any(s => s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 4) ? string.Join(' ', kept) : line;
    }
}
