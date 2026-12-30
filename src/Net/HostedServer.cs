using System.Threading.Tasks;
using Godot;
using UnitSport.Core;

namespace UnitSport.Net;

/// <summary>
/// "Host a game" on the Multiplayer screen: starts this same executable as a headless dedicated
/// server in the background, waits until it answers status queries, and stops it again when the
/// player leaves (<c>docs/notes/net/hosting.md</c>).
///
/// <para>
/// The server gets <c>--parent-pid</c> and quits by itself when this client is gone, so a crash
/// or a kill from the task manager does not leave an orphan holding the port. It shares this
/// client's <c>user://</c> folder: placed objects, interiors, loot and bank accounts of a hosted
/// world are kept with the offline ones.
/// </para>
/// </summary>
public sealed class HostedServer
{
    public int Pid { get; private set; } = -1;
    public int Port { get; }
    public string Name { get; }
    public string LogPath { get; }
    public bool Running => Alive(Pid);

    /// <summary>
    /// A secret only this client and its server know (<c>--host-token</c>): sent back after
    /// joining, it makes the host an admin of their own server without a password.
    /// </summary>
    public string HostToken { get; } = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));

    /// <summary>
    /// The file whose appearance asks the server to stop (<c>--stop-file</c>, #2679): a signal both processes have on every
    /// platform (Windows has no SIGTERM for a windowless child), there from the server's first frame, whatever its ports do.
    /// </summary>
    private readonly string _stopFile = ProjectSettings.GlobalizePath($"user://logs/hosted-{Guid.NewGuid():N}.stop");

    /// <summary>How long an asked server may take to save and end before it is killed.</summary>
    private const double StopSeconds = 10;

    /// <summary>
    /// Completes when the server stopped last has ended. Until then it still writes in the shared <c>user://</c> and holds its
    /// port: nothing loads a world or hosts again before (<c>GameShell.Teardown</c>), and the game does not exit before
    /// (<c>GameShell._ExitTree</c>).
    /// </summary>
    public static Task Ending { get; private set; } = Task.CompletedTask;

    public HostedServer(string name, int port)
    {
        Name = name;
        Port = port;
        LogPath = ProjectSettings.GlobalizePath("user://logs/hosted-server.log");
    }

    /// <summary>Launches the process. Returns an error message, or null when it started.</summary>
    /// <param name="spawn">Where players start (<c>--spawn</c>, #799), LV95 metres; null: the server's default.</param>
    /// <param name="teleport">Players who are not admins may teleport; false adds <c>--no-teleport</c>.</param>
    /// <param name="world">A test world (#999) to serve instead of the open world: <c>--test-world</c>.</param>
    public string? Start(bool lanVisible, (double E, double N)? spawn = null, bool teleport = true, WorldChoice? world = null)
    {
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(LogPath)!);
        var args = new List<string> { "--headless", "--log-file", LogPath };
        // an exported game is the executable plus its pack; the editor and `godot --path .` need the project named
        if (!OS.HasFeature("template")) { args.Add("--path"); args.Add(ProjectSettings.GlobalizePath("res://")); }
        args.Add("--");
        args.AddRange(new[] { "--server", "--port", Port.ToString(), "--server-name", Name, "--parent-pid", OS.GetProcessId().ToString(), "--host-token", HostToken, "--stop-file", _stopFile });
        // the status port answers the client that waits for the server to be up; hidden from the
        // LAN, it answers only on loopback
        if (!lanVisible) { args.Add("--query-bind"); args.Add("127.0.0.1"); }
        // where players start and whether they may jump around (Net/Arrival, #799)
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (spawn is { } at) { args.Add("--spawn"); args.Add(string.Create(inv, $"{at.E:F0},{at.N:F0}")); }
        if (!teleport) args.Add("--no-teleport");
        // the adventure's travel network (#1226): a host who chose it (Settings > Gameplay > Travel) serves it too
        else if (Core.GameSettings.Current.AdventureTravelNetwork) { args.Add("--adventure-travel"); args.Add("network"); }
        // the flights' clock (#2581): the host's choice, a server reads no settings file
        if (Core.GameSettings.Current.FlightClock == Airports.Flights.FlightClockMode.Game) args.AddRange(new[] { "--flightclock", "game" });
        // the lifts' hours and wind (#3383), the same way
        if (Core.GameSettings.Current.LiftHours) args.Add("--lift-hours");
        if (Core.GameSettings.Current.LiftWeather) args.Add("--lift-weather");
        // the world's clock (#2962): the host's start time and day length
        args.AddRange(HostedClock.Args(Core.GameSettings.Current.StartHour, Core.GameSettings.Current.DayLengthMinutes));
        // the same terrain this client reads; a copy without any gets the generated world
        string chunks = TerrainPaths.FindChunkDir();
        args.AddRange(new[] { "--chunks", chunks });
        if (world != null) { args.Add("--test-world"); args.Add(world.Id); }
        else if (!System.IO.File.Exists(System.IO.Path.Combine(chunks, "manifest.json"))) args.Add("--generated-world");

        Pid = OS.CreateProcess(OS.GetExecutablePath(), args.ToArray(), openConsole: false);
        GD.Print($"[host] started server pid {Pid}: {string.Join(' ', args).Replace(HostToken, "***")}");
        return Pid > 0 ? null : "Could not start the server process.";
    }

    /// <summary>The last useful line of the server's log, to say why it stopped.</summary>
    public string Why()
    {
        try
        {
            if (!System.IO.File.Exists(LogPath)) return "The server stopped before writing a log.";
            var lines = System.IO.File.ReadAllLines(LogPath);
            var bad = lines.AsEnumerable().Reverse().FirstOrDefault(l => l.Contains("ERROR") || l.Contains("failed") || l.Contains("[server]"));
            if (bad != null && bad.Contains("failed to listen")) return $"Port {Port} is already in use. Pick another one.";
            return bad?.Replace("ERROR:", "").Trim() ?? "The server stopped. See logs/hosted-server.log.";
        }
        catch (Exception e) { return e.Message; }
    }

    /// <summary>
    /// Asks the server to stop and returns at once; <see cref="Ending"/> completes when it has saved and ended, or was killed
    /// for not ending in <see cref="StopSeconds"/>. Killing it straight away lost whatever it saves as it stops (#2679):
    /// the players' progress, the vehicles and items left in the world, the queued writes.
    /// </summary>
    public void Stop()
    {
        if (Pid <= 0) return;
        int pid = Pid;
        Pid = -1;
        // OS.IsProcessRunning, not Alive: this process started it, and on Unix that call also reaps it
        if (!OS.IsProcessRunning(pid)) return;
        try { System.IO.File.WriteAllText(_stopFile, ""); }
        catch (Exception e)
        {
            GD.PushError($"[host] could not ask server pid {pid} to stop ({e.Message}): killed, its last save may be lost ({OS.Kill(pid)})");
            return;
        }
        Ending = Task.WhenAll(Ending, Task.Run(() => End(pid)));
    }

    private async Task End(int pid)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (OS.IsProcessRunning(pid) && clock.Elapsed.TotalSeconds < StopSeconds) await Task.Delay(50).ConfigureAwait(false);
        if (OS.IsProcessRunning(pid))
            GD.PushError($"[host] server pid {pid} did not end in {StopSeconds} s: killed, its last save may be lost ({OS.Kill(pid)})");
        else GD.Print($"[host] server pid {pid} saved and ended in {clock.ElapsedMilliseconds} ms");
        try { System.IO.File.Delete(_stopFile); }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Ends a server nobody has joined yet (a start that was cancelled or failed), at once: it has nothing to save, and is often too busy loading to hear.</summary>
    public void Abandon()
    {
        if (Pid <= 0) return;
        if (OS.IsProcessRunning(Pid)) GD.Print($"[host] ended server pid {Pid} before anyone joined ({OS.Kill(Pid)})");
        Pid = -1;
    }

    private static readonly string? AskedBy = CmdArgs.Value("--stop-file");

    /// <summary>Server side: the client that hosts this server has asked it to stop.</summary>
    public static bool StopAsked => AskedBy != null && System.IO.File.Exists(AskedBy);

    /// <summary>
    /// Server side: "--parent-pid N" names the client that hosts this server. When it is gone the
    /// server is too, so a crashed client never leaves one behind holding the port.
    /// </summary>
    /// <summary>
    /// Whether a process is alive. Not <c>OS.IsProcessRunning</c>: on Windows that only knows the
    /// processes this one started itself, so a server asking about its parent always got false.
    /// </summary>
    public static bool Alive(int pid)
    {
        if (pid <= 0) return false;
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (Exception) { return false; }   // no such process (any more)
    }

    public static int? ParseParentPid()
    {
        var args = CmdArgs.All;
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "--parent-pid" && int.TryParse(args[i + 1], out int pid)) return pid;
        return null;
    }
}
