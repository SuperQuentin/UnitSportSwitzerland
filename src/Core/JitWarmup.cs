using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Threading;
using Godot;

namespace UnitSport.Core;

/// <summary>
/// Compiles the game's few huge methods ahead, on a background thread, where the runtime is Mono (the Android build,
/// #2137). Mono compiles a method the first time it runs, whole and optimised, and its optimiser is far worse than
/// linear in a method's locals: the source-generated bridge members of <see cref="Player.FootPlayer"/>
/// (<c>InvokeGodotClassMethod</c> 531 locals, <c>GetGodotClassPropertyValue</c> 670, ...) took the phone's main thread
/// 20 s when the server spawned the local player, long enough for ENet to drop it. Desktop .NET compiles a quick first
/// tier and never paid it. Worse, <c>GetGodotClassPropertyValue</c> took 155 s: the local player's synchronizers read
/// its properties through it a few seconds after the spawn. Started at boot, this compiles them during the title screen
/// and the world build; the client joins a server only once they are done (<see cref="HoldsJoin"/>), so no such freeze
/// falls while connected. A method the main thread asks for while it is being compiled here is waited for, not compiled
/// twice.
/// <para>
/// First it attaches every engine worker thread to the runtime (<see cref="AttachPoolThreads"/>): a worker thread that
/// first calls into C# while a garbage collection stops the world waits in <c>mono_thread_info_attach</c> to be resumed,
/// and on the phone never was; the main thread, waiting for that worker's task, hung for good (seen three times, each
/// right after the local player went on foot, beside an Adreno shader that failed to link).
/// </para>
/// <para>
/// <see cref="System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(RuntimeMethodHandle)"/> does nothing on Mono
/// (measured: 0 ms); <see cref="RuntimeMethodHandle.GetFunctionPointer"/> compiles without running.
/// </para>
/// </summary>
public static class JitWarmup
{
    /// <summary>The bridge members Godot's source generators write into every script class.</summary>
    private static readonly string[] BridgeMembers =
    [
        // in the order the local player's spawn needs them: InvokeGodotClassMethod (its notifications, _Ready) 21 s on the
        // phone, then the property access of its synchronizers (SetGodotClassPropertyValue 2.6 s, GetGodotClassPropertyValue 155 s)
        "InvokeGodotClassMethod", "HasGodotClassMethod", "SetGodotClassPropertyValue", "GetGodotClassPropertyValue",
        "GetGodotMethodList", "GetGodotPropertyList", "HasGodotClassSignal", "RaiseGodotClassSignalCallbacks",
    ];

    /// <summary>A bridge member this big (IL bytes) or bigger is compiled ahead; smaller ones cost Mono little.</summary>
    private const int MinIlBytes = 4096;

    /// <summary>Whether this runtime compiles on first call with no quick tier: Mono (Android). <c>--jitwarmup</c> forces it on.</summary>
    public static bool Wanted => OperatingSystem.IsAndroid() || CmdArgs.Has("--jitwarmup");

    private static Thread? _thread;
    private static volatile bool _playerReady;

    /// <summary>The local player's bridge members are compiled (or nothing compiles ahead in this run).</summary>
    public static bool PlayerReady => _playerReady || _thread == null;

    /// <summary>A join should wait: on Mono, until the local player's bridge members are compiled.</summary>
    public static bool HoldsJoin => !PlayerReady;

    /// <summary>Starts the warm-up once, on its own background thread, where <see cref="Wanted"/>.</summary>
    public static void Start()
    {
        if (_thread != null || !Wanted) return;
        _thread = new Thread(Run) { IsBackground = true, Name = "JitWarmup", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    private static void Run()
    {
        var clock = Stopwatch.StartNew();
        int count = 0;
        var slow = new List<string>();
        try
        {
            AttachPoolThreads();
            var player = new HashSet<MethodInfo>(PlayerMembers());
            foreach (var method in Targets())
            {
                if (!_playerReady && !player.Contains(method)) PlayerDone(clock);
                var one = Stopwatch.StartNew();
                try { method.MethodHandle.GetFunctionPointer(); }
                catch (Exception e) { GD.PushWarning($"[jit] could not compile {Name(method)} ahead: {e.Message}"); continue; }
                count++;
                if (one.Elapsed.TotalMilliseconds >= 500)
                    slow.Add(string.Create(CultureInfo.InvariantCulture, $"{Name(method)} {one.Elapsed.TotalSeconds:F1} s"));
            }
        }
        catch (Exception e)
        {
            GD.PushWarning($"[jit] compiling ahead stopped: {e.Message}");
        }
        finally
        {
            // a join never waits on a warm-up that failed
            if (!_playerReady) PlayerDone(clock);
        }
        GD.Print(string.Create(CultureInfo.InvariantCulture,
            $"[jit] {count} large methods compiled ahead in {clock.Elapsed.TotalSeconds:F1} s on a background thread")
            + (slow.Count > 0 ? ": " + string.Join(", ", slow) : ""));
    }

    /// <summary>
    /// Runs a little C# on each of the engine's worker threads at once (each waits, up to 2 s, until all have started, so
    /// no thread takes two), so each is attached to the runtime now, at boot, rather than whenever an engine task first
    /// calls into C# from it, maybe in the middle of a garbage collection.
    /// </summary>
    private static void AttachPoolThreads()
    {
        var clock = Stopwatch.StartNew();
        int threads = ProjectSettings.GetSetting("threading/worker_pool/max_threads", -1).AsInt32();
        if (threads <= 0) threads = OS.GetProcessorCount();
        int attached = 0;
        var all = new CountdownEvent(threads);
        var task = Callable.From((long _) =>
        {
            Interlocked.Increment(ref attached);
            all.Signal();
            all.Wait(2000);
        });
        long group = WorkerThreadPool.AddGroupTask(task, threads, threads, highPriority: true, "attach the worker threads to Mono");
        WorkerThreadPool.WaitForGroupTaskCompletion(group);
        GD.Print(string.Create(CultureInfo.InvariantCulture,
            $"[jit] {attached} engine worker threads attached to the runtime in {clock.Elapsed.TotalMilliseconds:F0} ms"));
    }

    private static void PlayerDone(Stopwatch clock)
    {
        _playerReady = true;
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"[jit] the local player's members compiled ahead after {clock.Elapsed.TotalSeconds:F1} s"));
    }

    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static IEnumerable<MethodInfo> PlayerMembers()
    {
        foreach (string name in BridgeMembers)
            if (typeof(Player.FootPlayer).GetMethod(name, Any) is { } m) yield return m;
    }

    /// <summary>
    /// The local player's bridge members first (a join waits for them), then every other script class's large bridge
    /// members, largest first.
    /// </summary>
    private static IEnumerable<MethodInfo> Targets()
    {
        var player = typeof(Player.FootPlayer);
        foreach (var m in PlayerMembers()) yield return m;

        var rest = new List<(int Size, MethodInfo Method)>();
        foreach (var type in SafeTypes(player.Assembly))
        {
            if (type == player || type.IsGenericTypeDefinition || !typeof(GodotObject).IsAssignableFrom(type)) continue;
            foreach (string name in BridgeMembers)
                if (type.GetMethod(name, Any) is { } m && IlSize(m) is var size and >= MinIlBytes) rest.Add((size, m));
        }
        rest.Sort((a, b) => b.Size.CompareTo(a.Size));
        foreach (var (_, m) in rest) yield return m;
    }

    private static Type[] SafeTypes(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e) { return Array.FindAll(e.Types, t => t != null)!; }
    }

    private static int IlSize(MethodInfo method)
    {
        try { return method.GetMethodBody()?.GetILAsByteArray()?.Length ?? 0; }
        catch (Exception) { return 0; }
    }

    private static string Name(MethodInfo m) => $"{m.DeclaringType?.Name}.{m.Name}";
}
