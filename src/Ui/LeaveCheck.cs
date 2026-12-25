using Godot;
using UnitSport.Core;

namespace UnitSport.Ui;

/// <summary>
/// <c>godot --headless --path . -- --leavecheck [connect &lt;host:port&gt;]</c>: enters a world and
/// leaves it to the title, twice (and twice more online when a server is named), and after each
/// leave checks that the world is really gone — no World node, every world singleton released,
/// the node count back near what the title screen alone had (<c>docs/notes/ui/teardown.md</c>).
/// <c>host &lt;port&gt; only</c>: the hosted world alone, without the offline ones first.
/// <c>host &lt;port&gt; close</c>: hosts, joins and closes the window instead; <c>tools/hostsavecheck.sh</c> judges what is left.
/// </summary>
public partial class LeaveCheck : Node
{
    private readonly GameShell _shell;
    private readonly List<WorldLaunch> _sessions = new();
    private int _index;
    private double _wait;
    private bool _entering = true, _left;
    private double _baselineNodes = -1;
    private bool _failed;

    public LeaveCheck(GameShell shell)
    {
        _shell = shell;
        Name = "LeaveCheck";
        if (!Closes && !CmdArgs.Has("only"))
        {
            _sessions.Add(new WorldLaunch { Mode = GameMode.Explore });
            _sessions.Add(new WorldLaunch { Mode = GameMode.Explore });
        }
        if (CmdArgs.Value("connect") is { } endpoint)
            for (int i = 0; i < 2; i++)
                _sessions.Add(new WorldLaunch { Mode = GameMode.Multiplayer, Endpoint = endpoint, PlayerName = $"Leaver{i}" });
        // "host <port>": host from the menu, join it, leave, and check the server process went too
        if (CmdArgs.Int("host") is int port)
            _sessions.Add(new WorldLaunch { Mode = GameMode.Multiplayer, Hosted = true, Endpoint = $"127.0.0.1:{port}", ServerName = "LeaveCheck host" });
    }

    private static readonly bool Closes = CmdArgs.Has("close");

    /// <summary>
    /// What the window's X does: the notification to every node, then the tree quits. The file says when, for the script that
    /// compares the server's last save with it: nothing here outlives the game to look.
    /// </summary>
    private void CloseWindow()
    {
        System.IO.File.WriteAllText(ProjectSettings.GlobalizePath("user://leavecheck_closed"), "");
        GD.Print($"[leavecheck] closing the window while hosting, server pid {_hostedPid}");
        _index = _sessions.Count;
        GetTree().Root.PropagateNotification((int)NotificationWMCloseRequest);
        GetTree().Quit(0);
    }

    private int _hostedPid = -1;
    private DateTime _hostedLeave;

    /// <summary>The longest a leave may hold the main thread between two frames (wall clock): a freeze the player sees.</summary>
    private const double MaxStallMs = 1000;
    private ulong _leaveStartUs, _lastFrameUs;
    private double _maxGapMs;
    private readonly List<string> _stalls = new();

    public static bool Requested() => CmdArgs.Has("--leavecheck");

    public override void _Process(double delta)
    {
        if (_failed || _index >= _sessions.Count) return;
        // wall clock, not delta: the quick tier runs on --fixed-fps, and a stall is real time
        ulong now = Time.GetTicksUsec();
        if (!_entering && _lastFrameUs > 0) _maxGapMs = Math.Max(_maxGapMs, (now - _lastFrameUs) / 1000.0);
        _lastFrameUs = now;
        _wait += delta;
        if (_baselineNodes < 0)
        {
            if (_wait < 2) return;
            _baselineNodes = Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
            GD.Print($"[leavecheck] title alone: {_baselineNodes} nodes");
            _wait = 0;
        }

        if (_entering)
        {
            if (_wait < 0.5) return;
            if (!_left)
            {
                var s = _sessions[_index];
                if (s.Hosted) _shell.Host(s.ServerName!, Net.NetworkManager.ParseEndpoint(s.Endpoint).Port, true);
                else _shell.Launch(s);
                _left = true;
                _wait = 0;
                return;
            }
            if (_shell.InWorld && _wait > (_sessions[_index].Hosted ? 40 : 6))
            {
                _hostedPid = _shell.HostedPid;
                if (_sessions[_index].Hosted)
                {
                    GD.Print($"[leavecheck] hosting, server pid {_hostedPid}");
                    // the player who hosts runs the server (#411)
                    if (!Permissions.IsAdmin) { Fail("the host is not an admin of its own server"); return; }
                    GD.Print("[leavecheck] ok   the host is an admin");
                    if (Closes) { CloseWindow(); return; }
                }
                GD.Print($"[leavecheck] in world {_index} ({_sessions[_index].Mode}), {Performance.GetMonitor(Performance.Monitor.ObjectNodeCount)} nodes");
                _leaveStartUs = _lastFrameUs = Time.GetTicksUsec();
                _maxGapMs = 0;
                _hostedLeave = DateTime.UtcNow;
                _shell.LeaveWorld(null);
                _entering = false;
                _wait = 0;
            }
            else if (_wait > 200) Fail($"world {_index} never became ready");
            return;
        }

        // leaving: wait for the title, then a little for the frees to land
        if (_shell.Top is not TitleScreen && _shell.Top is not MultiplayerScreen && _shell.Top is not SoloScreen) { if (_wait > 30) Fail("never got back to the title"); return; }
        if (_leaveStartUs > 0)
        {
            double total = (Time.GetTicksUsec() - _leaveStartUs) / 1000.0;
            _leaveStartUs = 0;
            GD.Print($"[leavecheck] leave {_index}: title after {total:0} ms, longest frame {_maxGapMs:0} ms");
            if (_maxGapMs > MaxStallMs)
            {
                // told at the end: a slow leave must not hide what it left behind
                _stalls.Add($"leave {_index} froze the main thread for {_maxGapMs:0} ms (over {MaxStallMs:0})");
                GD.Print($"[leavecheck] SLOW {_stalls[^1]}");
            }
        }
        if (_wait < 2) return;
        Check();
        _index++;
        _entering = true;
        _left = false;
        _wait = 0;
        if (_index == _sessions.Count && !_failed)
        {
            if (_stalls.Count > 0) { Fail(string.Join(", ", _stalls)); return; }
            GD.Print("[leavecheck] RESULT: ok");
            GetTree().Quit(0);
        }
    }

    private void Check()
    {
        var leftovers = new List<string>();
        if (GetTree().Root.GetNodeOrNull("Main/World") != null) leftovers.Add("Main/World");
        if (Net.HostedServer.Alive(_hostedPid)) leftovers.Add($"the hosted server (pid {_hostedPid}) still running");
        else if (_hostedPid > 0 && LastSave() is var saved && saved <= _hostedLeave)
            leftovers.Add($"the hosted server ended without its last save (#2679): its newest progress file is from {saved:HH:mm:ss.fff}, the leave was at {_hostedLeave:HH:mm:ss.fff}");
        else if (_hostedPid > 0) GD.Print($"[leavecheck] ok   the hosted server saved as it stopped, {(LastSave() - _hostedLeave).TotalMilliseconds:0} ms after the leave");
        _hostedPid = -1;
        void Gone(string name, object? instance) { if (instance != null) leftovers.Add(name + ".Instance"); }
        Gone("CdLibrary", Audio.Cd.CdLibrary.Instance);
        Gone("WebRadio", Audio.Live.WebRadio.Instance);
        Gone("BirdLife", Birds.BirdLife.Instance);
        Gone("CombatManager", Combat.CombatManager.Instance);
        Gone("InteriorManager", Interiors.InteriorManager.Instance);
        Gone("Bank", Items.Bank.Instance);
        Gone("ItemEvents", Items.ItemEvents.Instance);
        Gone("PhotoTransfer", Items.PhotoTransfer.Instance);
        Gone("PlacedObjects", Items.PlacedObjects.Instance);
        Gone("RadioManager", Items.RadioManager.Instance);
        Gone("RadioUi", Items.RadioUi.Instance);
        Gone("LootService", Loot.LootService.Instance);
        Gone("OccasionDecor", Occasions.OccasionDecor.Instance);
        Gone("OccasionHunt", Occasions.OccasionHunt.Instance);
        Gone("OccasionManager", Occasions.OccasionManager.Instance);
        Gone("PassengerService", Vehicles.PassengerService.Instance);
        Gone("VehicleManager", Vehicles.VehicleManager.Instance);
        Gone("DayNight", World.DayNight.Instance);
        Gone("TreeColliders", World.TreeColliders.Instance);
        Gone("Traffic", World.Traffic.Current);

        double nodes = Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
        double orphans = Performance.GetMonitor(Performance.Monitor.ObjectOrphanNodeCount);
        GD.Print($"[leavecheck] after leave {_index}: {nodes} nodes ({orphans} orphan), title alone had {_baselineNodes}");
        // the title the check lands on can be a different page than the first one: allow its own controls
        if (nodes > _baselineNodes * 1.5 + 200) leftovers.Add($"{nodes - _baselineNodes} more nodes than the title alone");
        if (leftovers.Count > 0) Fail("left behind: " + string.Join(", ", leftovers));
        else GD.Print($"[leavecheck] ok   leave {_index}: nothing left behind");
    }

    /// <summary>
    /// When the server last wrote a player's progress (UTC). It does so every 5 s at most while something changes, and once
    /// more when it stops: a server killed on the leave never makes that last one.
    /// </summary>
    private static DateTime LastSave()
    {
        string dir = ProjectSettings.GlobalizePath(WorldChoice.SavePath("user://adventure/players"));
        return System.IO.Directory.Exists(dir)
            ? System.IO.Directory.GetFiles(dir, "*.json").Select(System.IO.File.GetLastWriteTimeUtc).DefaultIfEmpty().Max()
            : default;
    }

    private void Fail(string why)
    {
        _failed = true;
        GD.Print($"[leavecheck] FAIL {why}");
        GD.Print("[leavecheck] RESULT: FAILED");
        GetTree().Quit(1);
    }
}
