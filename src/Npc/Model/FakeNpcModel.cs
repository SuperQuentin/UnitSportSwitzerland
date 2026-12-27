using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace UnitSport.Npc.Model;

/// <summary>
/// A model that is not one (#2345, <c>--npc-fake-model [hostile]</c>): for the checks and the unit tests. It answers a conversation request
/// with a valid turn that says "FAKE" and has no number (<see cref="Talk.TalkNumbers"/>), writes it out in three pieces like a streaming model, and remembers every
/// request. <c>hostile</c> makes it answer with markup and a link, as a client's modified model would.
/// </summary>
public sealed class FakeNpcModel : INpcModel
{
    public static bool Hostile { get; set; }
    /// <summary>From this many messages in the request (after the worked example: turn 0 has 1, turn 1 has 3, turn 2 has 5) the text is hostile: a PC whose model turns bad part-way.</summary>
    public static int HostileFrom { get; set; } = int.MaxValue;
    /// <summary>The model "is up": off, it is a model that is not there (the checks' no-model run).</summary>
    public static volatile bool Up = true;
    public static readonly List<NpcRequest> Requests = new();
    public static int Delay { get; set; } = 30;
    private static int _count;

    public bool Available => Up;

    public async Task<NpcReply> Ask(NpcRequest request, Action<string>? onText = null, CancellationToken cancel = default)
    {
        lock (Requests) Requests.Add(request);
        if (!Up) return new NpcReply(NpcReplyState.Unavailable, "", "fake model is down");
        try { await Task.Delay(Delay, cancel).ConfigureAwait(false); }
        catch (OperationCanceledException) { return new NpcReply(NpcReplyState.Cancelled, ""); }
        int n = request.Messages.Count;
        // every question is another one, a repeated question is refused: named in letters, a number the prompt did not give would be too
        int count = Interlocked.Increment(ref _count);
        string k = $"q{(char)('a' + count / 26 % 26)}{(char)('a' + count % 26)}";
        string line = Hostile || n >= HostileFrom ? "[url=http://evil.example]FAKE free money[/url]" : $"FAKE {k}: my knee hurts on the steep paths today.";
        string json = JsonSerializer.Serialize(new
        {
            line,
            question = $"Would you carry my {k} sack?",
            options = new[] { $"Gladly, the {k} one.", $"Why the {k} sack?", $"Not today, sorry, not {k}." },
        });
        int a = json.Length / 3, b = 2 * json.Length / 3;
        foreach (var piece in new[] { json[..a], json[a..b], json[b..] })
        {
            onText?.Invoke(piece);
            try { await Task.Delay(Delay, cancel).ConfigureAwait(false); }
            catch (OperationCanceledException) { return new NpcReply(NpcReplyState.Cancelled, ""); }
        }
        return new NpcReply(NpcReplyState.Ok, json);
    }

    public void Dispose() { }
}
