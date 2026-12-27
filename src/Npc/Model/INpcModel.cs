using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnitSport.Npc.Model;

// Plain C#, no Godot: linked into the unit tests (docs/notes/npc/model-connection.md).

/// <summary>One message of a conversation: <c>user</c> or <c>assistant</c> (the system text is the request's own).</summary>
public readonly record struct NpcMessage(string Role, string Text)
{
    public static NpcMessage User(string text) => new("user", text);
    public static NpcMessage Assistant(string text) => new("assistant", text);
}

/// <summary>
/// What is asked of the model (#2344). <see cref="System"/> comes first in the prompt and should be the same text for every request
/// of one NPC: the model server keeps what it read of it (<c>cache_prompt</c>). With a <see cref="Schema"/> (a JSON schema as text)
/// the reply is held to that shape, and one that is no JSON is <see cref="NpcReplyState.BadReply"/>. The defaults are those measured
/// in #2343 (<c>docs/notes/npc/model-eval.md</c>).
/// </summary>
public sealed record NpcRequest(string System, IReadOnlyList<NpcMessage> Messages)
{
    public string? Schema { get; init; }
    public int MaxTokens { get; init; } = 320;
    public double Temperature { get; init; } = 0.1;
    public double PresencePenalty { get; init; } = 1.5;
    /// <summary>Sampling of a model that wants its own (<c>TalkPrompt</c>); null = the server's default.</summary>
    public double? TopP { get; init; }
    public int? TopK { get; init; }
    public double? MinP { get; init; }
    /// <summary>For the whole reply, from the call to its last word.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(12);
}

public enum NpcReplyState
{
    Ok,
    /// <summary>No model is set, or it cannot be reached.</summary>
    Unavailable,
    TimedOut,
    Cancelled,
    /// <summary>It answered, with an error, half a reply or one that is not the JSON asked for.</summary>
    BadReply,
}

/// <summary>A reply. Anything but <see cref="NpcReplyState.Ok"/> means the written lines speak (<c>ErrandLines</c>); <see cref="Error"/> is for the log.</summary>
public readonly record struct NpcReply(NpcReplyState State, string Text, string Error = "")
{
    public bool Ok => State == NpcReplyState.Ok;
}

/// <summary>
/// The one way to a language model (#2344). <see cref="Ask"/> never throws for a model that is missing, slow or wrong: it says so in the
/// reply. <c>onText</c> gets each piece of text as it arrives, on a worker thread, before anything is known to be valid.
/// </summary>
public interface INpcModel : IDisposable
{
    /// <summary>False when it is known that no reply will come: do not build the prompt.</summary>
    bool Available { get; }

    Task<NpcReply> Ask(NpcRequest request, Action<string>? onText = null, CancellationToken cancel = default);
}

/// <summary>No model: the written lines speak.</summary>
public sealed class NoNpcModel(string why) : INpcModel
{
    public string Why => why;
    public bool Available => false;
    public Task<NpcReply> Ask(NpcRequest request, Action<string>? onText = null, CancellationToken cancel = default) =>
        Task.FromResult(new NpcReply(NpcReplyState.Unavailable, "", why));
    public void Dispose() { }
}
