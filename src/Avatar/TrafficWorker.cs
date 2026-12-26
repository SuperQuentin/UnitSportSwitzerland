using System;
using System.Threading;
using System.Threading.Tasks;
using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// The traffic's mesh building (#2746), one job at a time beside the game: a filling road asks for a dozen looks at once. As the tree
/// goes nothing more is made: a mesh made after the engine starts tearing down is an access violation
/// (<c>docs/notes/terrain/tile-worker-create-godot-object.md</c>), so a job holds <see cref="Hold"/> around all it does with the engine.
/// </summary>
public static class TrafficWorker
{
    private static Task _queue = Task.CompletedTask;
    private static bool _watched;
    private static volatile bool _stopping;

    private static readonly object Engines = new();
    /// <summary>Seconds the game's end waits for the mesh being made (one takes milliseconds).</summary>
    private const double StopWithin = 3;

    /// <summary>Nothing is being built or waits.</summary>
    public static bool Idle => _queue.IsCompleted;

    /// <summary>Main thread.</summary>
    public static void Run(string what, Action job)
    {
        if (!_watched && Engine.GetMainLoop() is SceneTree tree)
        {
            _watched = true;
            tree.Root.CallDeferred(Node.MethodName.AddChild, new TrafficWorkerEnd { Name = "TrafficWorkerEnd" });
        }
        _queue = _queue.ContinueWith(_ =>
        {
            if (_stopping) return;
            try { job(); }
            catch (OperationCanceledException) { }
            catch (Exception x) { GD.PushError($"[traffic] {what} not built: {x}"); }
        }, TaskScheduler.Default);
    }

    /// <summary>
    /// Around whatever a job does with engine objects, in short stretches: the tree waits for the one that runs, and none starts after
    /// (it throws, and the job is dropped). Plain arithmetic stays outside, the game's end does not wait for it.
    /// </summary>
    public static Scope Hold()
    {
        // a job holding it may be reading a mesh back, which the main thread answers: that one never just waits (the viewer hung)
        if (OS.GetThreadCallerId() == OS.GetMainThreadId())
            while (!Monitor.TryEnter(Engines, 1)) RenderingServer.ForceSync();
        else Monitor.Enter(Engines);
        if (!_stopping) return default;
        Monitor.Exit(Engines);
        throw new OperationCanceledException();
    }

    public readonly struct Scope : IDisposable
    {
        public void Dispose() => Monitor.Exit(Engines);
    }

    /// <summary>
    /// Main thread, as the tree goes. A job reading a mesh back waits for this very thread to answer it, so what is asked of the
    /// renderer is answered here while the job that runs ends: a plain wait hung the game's end. Past <see cref="StopWithin"/> the game
    /// leaves without it.
    /// </summary>
    internal static void Stop()
    {
        _stopping = true;
        long since = System.Diagnostics.Stopwatch.GetTimestamp();
        while (!Monitor.TryEnter(Engines, 1))
        {
            if (System.Diagnostics.Stopwatch.GetElapsedTime(since).TotalSeconds > StopWithin)
            {
                GD.PushWarning($"[traffic] a mesh was still being made after {StopWithin} s: left without it");
                return;
            }
            RenderingServer.ForceSync();
        }
        Monitor.Exit(Engines);
    }
}

/// <summary>Stops the <see cref="TrafficWorker"/> as the tree goes.</summary>
public sealed partial class TrafficWorkerEnd : Node
{
    public override void _ExitTree() => TrafficWorker.Stop();
}
