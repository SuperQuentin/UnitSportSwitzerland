using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Core;
using UnitSport.World;

namespace UnitSport.Player;

/// <summary>
/// <c>--trainservicenet B</c> (#76 T3, <c>tools/trainservicenetcheck.sh</c>): the watcher beside A, which drives a timetabled
/// trip (<see cref="TrainServiceCheck"/>). From the server's record of the taken trip until it is freed, B samples twice a
/// second: its own traffic never runs an AI copy of that trip, and A's train (A's body in a train ride) standing still within
/// 3 m of a stop board of that line counts that stop as seen. RESULT ok when the record came and went, no AI copy ran while it
/// was taken, and A's train was seen standing at <c>stops</c> (3) boards.
/// </summary>
public partial class TrainServiceNetCheck : Node
{
    public static string? Role => CmdArgs.Value("--trainservicenet");
    private static int StopsWanted => (CmdArgs.Value("--trainservicenet") ?? "").Split(',') is { Length: > 1 } a && int.TryParse(a[1], out int n) ? n : 3;

    private readonly System.Func<IEnumerable<FootPlayer>> _players;
    private (int Line, long Trip)? _taken;
    private bool _freed, _aiSeen, _hooked, _done;
    private readonly HashSet<int> _stopsSeen = new();
    /// <summary>Each remote driver's place at the last sample: standing is not moving between two samples.</summary>
    private readonly Dictionary<ulong, Vector3> _was = new();
    private double _next, _end;
    /// <summary>
    /// How long B still looks once the trip is free (s): it ends as the doors open at its last stop, a moment after the train
    /// came to a stand there, and standing takes two samples.
    /// </summary>
    private const double LookAfter = 8;
    private int _samples;

    public TrainServiceNetCheck(System.Func<IEnumerable<FootPlayer>> players) => _players = players;

    public override void _Ready() => _end = GameClock.Now + 4200;

    public override void _PhysicsProcess(double delta)
    {
        if (_done) return;
        if (!_hooked && TrainService.Instance is { } svc)
        {
            _hooked = true;
            svc.Changed += (line, trip, taken) =>
            {
                if (taken && _taken is null) { _taken = (line, trip); GD.Print($"[trainservicenet] B: the server says line {line} trip {trip} is taken"); }
                else if (!taken && _taken == (line, trip))
                {
                    _freed = true;
                    _end = GameClock.Now + LookAfter;
                    GD.Print("[trainservicenet] B: the trip is free again");
                }
            };
        }
        if (GameClock.Now < _next) return;
        _next = GameClock.Now + 0.5;
        if (_taken is { } t && World.Traffic.Current is { } traffic)
        {
            if (!_freed) _samples++;
            if (!_freed && traffic.AiRuns(t.Line, t.Trip) && !_aiSeen) { _aiSeen = true; GD.Print("[trainservicenet] B: an AI copy of the taken trip runs here"); }
            // A's train standing at a board of the line
            FootPlayer? me = null, driver = null;
            foreach (var p in _players())
            {
                if (p.IsMultiplayerAuthority()) { me = p; continue; }
                if (p.RideKindId != (int)RideKind.Train) continue;
                driver = p;
                ulong id = p.GetInstanceId();
                bool moved = !_was.TryGetValue(id, out var was) || was.DistanceTo(p.GlobalPosition) > 0.05f;
                _was[id] = p.GlobalPosition;
                if (moved) continue;
                foreach (var b in traffic.TrainServiceBoards())
                    if (b.Line == t.Line && MathX.Flat(b.At - p.GlobalPosition).Length() < 40f && _stopsSeen.Add(b.Stop))
                        GD.Print($"[trainservicenet] B: A's train stands at {TrainLines(t.Line)} stop {b.Stop}, its cab {MathX.Flat(b.At - p.GlobalPosition).Length():F1} m from the board");
            }
            // B goes along, hovering 40 m beside and 30 m above A's cab: the stops are kilometres apart, and B's traffic
            // (whose AI copies it watches) is built round B
            if (me != null && driver != null && me.GlobalPosition.DistanceTo(driver.GlobalPosition) > 60f)
                me.DebugLaunch(driver.GlobalPosition + new Vector3(40f, 30f, 0f), Vector3.Zero);
        }
        if ((_freed && _stopsSeen.Count >= StopsWanted) || GameClock.Now > _end) Finish();
    }

    private static string TrainLines(int line) => line < World.Traffic.TrainLines.Count ? World.Traffic.TrainLines[line].Number : $"line {line}";

    private void Finish()
    {
        _done = true;
        bool ok = _taken is not null && _freed && !_aiSeen && _stopsSeen.Count >= StopsWanted;
        GD.Print($"[trainservicenet] B: taken {(_taken is null ? "never seen" : "seen")}, freed {_freed}, AI copy {(_aiSeen ? "ran" : "never ran")} in {_samples} samples, A seen standing at {_stopsSeen.Count} stops ({string.Join(",", _stopsSeen.OrderBy(s => s))})");
        GD.Print($"[trainservicenet] RESULT: {(ok ? "ok" : "FAILED")}");
        GetTree().Quit(ok ? 0 : 1);
    }
}
