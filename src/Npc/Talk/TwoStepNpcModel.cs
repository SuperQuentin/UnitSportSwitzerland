using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using UnitSport.Npc.Model;

namespace UnitSport.Npc.Talk;

// Plain C#, no Godot: linked into the unit tests (docs/notes/npc/conversations.md).

/// <summary>
/// A turn in two requests (#2345): a conversation request (<see cref="TalkPrompt.Schema"/>) asks the model for the line and the question,
/// then for the three answers, and gives back one reply with all three, the shape <see cref="TalkValidator"/> reads. It wraps the model
/// on the machine that has it, so a player's PC is asked once over the network. The line streams through while the first request writes it,
/// and both stay inside the request's timeout. Any other request (news, warm-up, the model check) passes through.
/// </summary>
public sealed class TwoStepNpcModel(INpcModel inner) : INpcModel
{
    public bool Available => inner.Available;

    public void Dispose() => inner.Dispose();

    public async Task<NpcReply> Ask(NpcRequest request, Action<string>? onText = null, CancellationToken cancel = default)
    {
        if (request.Schema != TalkPrompt.Schema) return await inner.Ask(request, onText, cancel).ConfigureAwait(false);
        var clock = Stopwatch.StartNew();
        var first = await inner.Ask(request, onText, cancel).ConfigureAwait(false);
        if (!first.Ok) return first;
        string line, question;
        try
        {
            using var doc = JsonDocument.Parse(first.Text);
            line = doc.RootElement.GetProperty("line").GetString() ?? "";
            question = doc.RootElement.GetProperty("question").GetString() ?? "";
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return new(NpcReplyState.BadReply, first.Text, "not a line and a question: " + e.Message);
        }
        var left = request.Timeout - clock.Elapsed;
        if (left <= TimeSpan.Zero) return new(NpcReplyState.TimedOut, first.Text, "no time left for the answers");
        var second = await inner.Ask(TalkPrompt.OptionsRequest(line, question, left), null, cancel).ConfigureAwait(false);
        if (!second.Ok) return second;
        try
        {
            using var doc = JsonDocument.Parse(second.Text);
            var options = doc.RootElement.GetProperty("options").EnumerateArray().Select(o => o.GetString() ?? "").ToArray();
            return new(NpcReplyState.Ok, JsonSerializer.Serialize(new { line, question, options }));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return new(NpcReplyState.BadReply, second.Text, "not three answers: " + e.Message);
        }
    }
}
