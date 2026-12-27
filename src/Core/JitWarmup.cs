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

    /// <summary>
    /// Compiles a feature's own code ahead of its first use, on the calling thread: call it on a worker (#2645). What wakes up at
    /// once (an airport's traffic) runs dozens of methods for the first time in one frame, and compiling them was most of that
    /// frame. With their nested types (lambdas, async methods); generic ones and Godot's bridge members are left out. Compiles
    /// only: no static constructor runs here. Returns how many. <c>--nojitwarmup</c>: none, to measure what it saves.
    /// </summary>
    public static int Compile(params Type[] types)
    {
        int count = 0;
        if (CmdArgs.Has("--nojitwarmup")) return count;
        foreach (var type in types)
        {
            if (type.ContainsGenericParameters) continue;
            var methods = new List<MethodBase>(type.GetMethods(Any));
            methods.AddRange(type.GetConstructors(Any));
            foreach (var m in methods)
            {
                if (m.IsAbstract || m.ContainsGenericParameters || m is ConstructorInfo { IsStatic: true } || Array.IndexOf(BridgeMembers, m.Name) >= 0) continue;
                try
                {
                    // each does nothing on the other's runtime
                    if (OperatingSystem.IsAndroid()) m.MethodHandle.GetFunctionPointer();
                    else System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(m.MethodHandle);
                    count++;
                }
                catch (Exception) { }   // compiled when it is called, as ever
            }
            count += Compile(type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic));
        }
        return count;
    }

    private static void Run()
    {
        var clock = Stopwatch.StartNew();
        int count = 0;
        var slow = new List<string>();
        try
        {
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
