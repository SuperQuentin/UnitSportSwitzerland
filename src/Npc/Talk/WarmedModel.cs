using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnitSport.Npc.Model;

namespace UnitSport.Npc.Talk;

// Plain C#, no Godot: linked into the unit tests (docs/notes/npc/conversations.md).

/// <summary>
/// A model the conversations only use once it has answered (#2345): a local model takes seconds to load, and on a first start half a minute
/// or more for the GPU's shader cache. Until then it is not <see cref="Available"/>, so the written lines speak at once instead of after the
/// patience. <paramref name="warm"/> false: nothing to wait for. <see cref="Dispose"/> ends the warm-up, not the model (its host's).
/// </summary>
public sealed class WarmedModel : INpcModel
{
    private readonly INpcModel _inner;
    private readonly CancellationTokenSource _stop = new();
    private readonly TimeSpan _again;
    private volatile bool _warm;

    public WarmedModel(INpcModel inner, bool warm, TimeSpan? again = null)
    {
        _inner = inner;
        _again = again ?? TimeSpan.FromSeconds(20);
        _warm = !warm;
        Ready = warm && inner.Available ? Task.Run(WarmUp) : Task.CompletedTask;
    }

    /// <summary>Ends when the model has answered, or never will.</summary>
    public Task Ready { get; }

    public bool Available => _warm && _inner.Available;

    public Task<NpcReply> Ask(NpcRequest request, Action<string>? onText = null, CancellationToken cancel = default) => _inner.Ask(request, onText, cancel);

    /// <summary>
    /// Two requests one after the other, then as many at once as a turn prepares ahead and one more, each longer than the last: the shapes a
    /// GPU compiles its shaders for. A reply cut at its few tokens is as good as any: the model answered. A server that is not there is asked
    /// again later.
    /// </summary>
    private async Task WarmUp()
    {
        var stop = _stop.Token;
        try
        {
            while (_inner.Available)
            {
                var state = (await Hello(4, stop).ConfigureAwait(false)).State;
                if (state is NpcReplyState.Ok or NpcReplyState.BadReply)
                {
                    await Hello(40, stop).ConfigureAwait(false);
                    await Task.WhenAll(Enumerable.Range(1, 4).Select(n => Hello(n * 150, stop))).ConfigureAwait(false);
                    _warm = !stop.IsCancellationRequested;
                    return;
                }
                await Task.Delay(_again, stop).ConfigureAwait(false);
            }
        }
        catch (Exception) { /* silent: the written lines speak */ }
    }

    private Task<NpcReply> Hello(int words, CancellationToken stop) => _inner.Ask(
        new NpcRequest("You answer in one short sentence.", [NpcMessage.User(string.Join(' ', Enumerable.Repeat("hello", words)))])
        { MaxTokens = 8, Timeout = TimeSpan.FromSeconds(90) }, null, stop);

    public void Dispose() => _stop.Cancel();
}
