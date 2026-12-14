using System.Threading;
using Godot;

namespace UnitSport.Core;

/// <summary>
/// One thread at a time in the dummy renderer's mesh store, on a headless run (#2274).
/// <para>
/// Godot's dummy renderer (<c>--headless</c>) keeps meshes and multimeshes in an <c>RID_Owner</c> that is not
/// thread-safe (<c>servers/rendering/dummy/storage/mesh_storage.h</c>: <c>RID_Owner&lt;DummyMesh&gt;</c>, where the
/// real renderer's is <c>RID_Owner&lt;Mesh, true&gt;</c>). The tile workers make their <c>ArrayMesh</c>es on the thread
/// pool. Meanwhile the main thread makes meshes of its own: every <c>Label3D</c> and <c>BoxMesh</c> allocates one.
/// The two corrupt the store: "Initializing already initialized RID", then <c>0xC0000005</c> in <c>Label3D..ctor</c>
/// when a London leaf's hundreds of street names were committed while the next leaves were being built.
/// </para>
/// <para>
/// On a headless run the main thread holds the gate all the time, except for a short window each frame
/// (<see cref="Window"/>), and a worker takes it around each mesh it makes or frees (<see cref="Hold"/>). A
/// windowed run never takes it.
/// </para>
/// <para>
/// The gate is a FIFO ticket lock, so neither side starves. It is reentrant for the thread that holds it, so the
/// mesh helpers take it whether a worker or the main thread calls them.
/// </para>
/// </summary>
public static class RenderGate
{
    private static readonly object Sync = new();
    private static long _next, _serving;
    private static int _owner = -1, _depth;

    /// <summary>True once the main thread holds the gate: on a headless run only.</summary>
    public static bool Active { get; private set; }

    /// <summary>On the main thread, first thing: the gate is shut on a headless run. Returns whether it is active.</summary>
    public static bool Start()
    {
        if (Active || DisplayServer.GetName() != "headless") return Active;
        Enter();
        Active = true;
        return true;
    }

    /// <summary>The scope of one worker's mesh work: a no-op on a windowed run or for the thread that holds the gate.</summary>
    public static Scope Hold()
    {
        if (!Active) return default;
        Enter();
        return new Scope(true);
    }

    /// <summary>On the main thread, once a frame: the workers queued behind the gate go through, then the main thread takes it back.</summary>
    public static void Window()
    {
        if (!Active || _owner != System.Environment.CurrentManagedThreadId) return;
        int depth = _depth;
        Exit(all: true);
        Enter();
        _depth = depth;
    }

    /// <summary>The main thread waits for the workers (an exit's drain): the gate is open meanwhile.</summary>
    public static void WhileOpen(Action wait)
    {
        if (!Active || _owner != System.Environment.CurrentManagedThreadId) { wait(); return; }
        int depth = _depth;
        Exit(all: true);
        try { wait(); }
        finally { Enter(); _depth = depth; }
    }

    /// <summary>On the main thread, as the tree goes: the gate opens for good, so no worker waits on a frame that never comes.</summary>
    public static void Stop()
    {
        if (!Active || _owner != System.Environment.CurrentManagedThreadId) return;
        Active = false;
        Exit(all: true);
    }

    private static void Enter()
    {
        int me = System.Environment.CurrentManagedThreadId;
        lock (Sync)
        {
            if (_owner == me) { _depth++; return; }
            long ticket = _next++;
            while (_serving != ticket) Monitor.Wait(Sync);
            _owner = me;
            _depth = 1;
        }
    }

    private static void Exit(bool all = false)
    {
        lock (Sync)
        {
            if (_owner != System.Environment.CurrentManagedThreadId) return;
            if (!all && --_depth > 0) return;
            _owner = -1;
            _depth = 0;
            _serving++;
            Monitor.PulseAll(Sync);
        }
    }

    public readonly struct Scope(bool held) : IDisposable
    {
        public void Dispose()
        {
            if (held) Exit();
        }
    }
}

/// <summary>The main thread's window in the <see cref="RenderGate"/>, first in every frame.</summary>
public sealed partial class RenderGateWindow : Node
{
    public override void _Ready()
    {
        ProcessPriority = int.MinValue;
        ProcessMode = ProcessModeEnum.Always;
        ProcessPhysicsPriority = int.MinValue;
    }

    public override void _Process(double delta) => RenderGate.Window();

    public override void _PhysicsProcess(double delta) => RenderGate.Window();

    public override void _ExitTree() => RenderGate.Stop();
}
