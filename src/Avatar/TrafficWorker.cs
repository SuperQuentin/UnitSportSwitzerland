using System;
using System.Threading.Tasks;
using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// The traffic's mesh building (#2746), one job at a time beside the game: a filling road asks for a dozen looks at once. As the tree
/// goes, what waits is dropped and what runs is waited for: a mesh made after the engine starts tearing down is an access violation
/// (<c>docs/notes/terrain/tile-worker-create-godot-object.md</c>).
/// </summary>
public static class TrafficWorker
{
    private static Task _queue = Task.CompletedTask;
    private static bool _watched;
    private static volatile bool _stopping;

    /// <summary>The tree is going: a long job asks before each engine object it makes.</summary>
    public static bool Stopping => _stopping;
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

    /// <summary>For a job, before each engine object it makes.</summary>
    public static void Check()
    {
        if (_stopping) throw new OperationCanceledException();
    }

    internal static void Stop()
    {
        _stopping = true;
        _queue.Wait(5000);
    }
}

/// <summary>Stops the <see cref="TrafficWorker"/> as the tree goes.</summary>
public sealed partial class TrafficWorkerEnd : Node
{
    public override void _ExitTree() => TrafficWorker.Stop();
}
