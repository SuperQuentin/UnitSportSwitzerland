using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Godot;
using UnitSport.Bots;
using UnitSport.Core;

namespace UnitSport.PaintArena;

/// <summary>
/// <c>--paintsim N</c> on a dedicated server with <c>--fixed-fps 60</c> (tools/paintsim.sh, #2590): N whole matches of eight bots and nobody else, on
/// the server's own physics and rules, as fast as the machine runs them, then the numbers: wins by side and by skill, ground painted, hits, splats,
/// dives, time stuck, and what a physics tick cost. <c>--paintsimskill a,b</c> gives the two teams different skills (swapped every other match),
/// <c>--paintsimpar k</c> runs k matches side by side.
/// </summary>
public partial class PaintBotSim : Node
{
    public static bool Requested => CmdArgs.Has("--paintsim");

    private sealed class Run
    {
        public int Index, Slot;
        public PaintMatch Match = null!;
        public PaintSquad Squad = null!;
        public BotDifficulty A, B;
    }

    private readonly List<Run> _runs = new();
    private Node3D _players = null!;
    private int _total = CmdArgs.Int("--paintsim") ?? 1, _parallel = CmdArgs.Int("--paintsimpar") ?? 4, _started, _done;
    private BotDifficulty _first = BotDifficulty.Normal, _second = BotDifficulty.Normal;
    private double _wait = 12.0;   // the first 10 s after the boot settles measure the server with nobody (the baseline)
    private double _idleMs, _worstAt;
    private long _idle, _squadTicks, _matchTicks;
    private int _from;
    private string _worstWhat = "";
    private int _gc0, _gcSeen0, _gcSeen1, _gcSeen2, _stalls;
    private readonly Process _self = Process.GetCurrentProcess();
    private TimeSpan _cpuAt, _pauseAt;
    /// <summary>A frame this long is told with what the process did in it: a CPU time near the wall time is our own work, far below it the PC's.</summary>
    private const double StallMs = 250;

    // the totals
    private int _winsA, _winsB, _draws, _winsFirst, _winsSecond, _bots;
    private double _coverage, _coverageMin = 1, _stuck, _stuckWorst, _still, _tickMs, _tickWorst;
    private long _ticks, _shots, _refused, _hits, _downs, _dives, _climbs;
    private long _tickAt;
    private readonly long _wallAt = Stopwatch.GetTimestamp();

    public static PaintBotSim Create(Node3D players)
    {
        var sim = new PaintBotSim { Name = "PaintBotSim", _players = players, ProcessPhysicsPriority = 100 };
        var skills = (CmdArgs.Value("--paintsimskill") ?? "normal,normal").Split(',');
        sim._first = BotProfile.ParseDifficulty(skills[0]) ?? BotDifficulty.Normal;
        sim._second = BotProfile.ParseDifficulty(skills[^1]) ?? BotDifficulty.Normal;
        // a run taken up where another stopped: the same match numbers, so the same seeds and sides
        sim._started = CmdArgs.Int("--paintsimfrom") ?? 0;
        sim._total += sim._started;
        sim._from = sim._started;
        PaintNav.Of(ArenaLayout.ById("dorfplatz")!);   // a simulation waits for the waypoints: its bots move from the first tick, run after run the same
        return sim;
    }

    private void Start(int slot)
    {
        if (BotDirector.Instance is not { } director) return;
        int index = _started++;
        if (_ticks == 0) _gc0 = GC.CollectionCount(2);
        bool swapped = (index & 1) == 1;
        var state = new PaintMatchState(index + 1, 0, BotDirector.Clock) { Bots = true, BotsOnly = true };
        // the eight seats, the team that goes first in the update order changing with the sides
        for (int i = 0; i < PaintMatchState.MaxPlayers; i++)
            state.Members.Add(new PaintMember { Slot = i, Team = (i < 4) != swapped ? PaintTeam.A : PaintTeam.B, Bot = true, Name = "Bot", Peer = -(10_000_000L + index * 100L + i) });
        var run = new Run { Index = index, Slot = slot, Match = new PaintMatch(state, ArenaLayout.ById("dorfplatz")!), A = swapped ? _second : _first, B = swapped ? _first : _second };
        var anchor = GlobalPos.FromLv95(SpawnPoint.DefaultLv95E, SpawnPoint.DefaultLv95N, PaintSite.AltitudeM).Moved(PaintSite.EastOf(slot), 0);
        run.Squad = PaintSquad.Create(run.Match, director, _players, anchor, () => BotDirector.Clock, 1000 + index * 17);
        run.Squad.SkillOf = team => team == PaintTeam.A ? run.A : run.B;
        AddChild(run.Squad);
        state.Start(0, BotDirector.Clock);
        _runs.Add(run);
    }

    public override void _PhysicsProcess(double delta)
    {
        long now = Stopwatch.GetTimestamp();
        // a whole frame of the server with the bots in it (fixed fps, no wait between frames)
        double ms = _tickAt == 0 ? 0 : (now - _tickAt) * 1000.0 / Stopwatch.Frequency;
        var cpu = _self.TotalProcessorTime;
        var pause = GC.GetTotalPauseDuration();
        int gc0 = GC.CollectionCount(0), gc1 = GC.CollectionCount(1), gc2 = GC.CollectionCount(2);
        if (ms >= StallMs && _runs.Count > 0 && _stalls++ < 60)
            GD.Print($"[paintsim] stall: {F(ms, "F0")} ms wall, {F((cpu - _cpuAt).TotalMilliseconds, "F0")} ms cpu (all threads), {F((pause - _pauseAt).TotalMilliseconds, "F0")} ms GC pause, "
                + $"gen0/1/2 {gc0 - _gcSeen0}/{gc1 - _gcSeen1}/{gc2 - _gcSeen2}, {_runs[0].Match.State.Phase} at {F(_runs[0].Match.State.PlayingAt - BotDirector.Clock, "F0")} s");
        (_cpuAt, _pauseAt, _gcSeen0, _gcSeen1, _gcSeen2) = (cpu, pause, gc0, gc1, gc2);
        if (_tickAt != 0 && _runs.Count > 0)
        {
            _tickMs += ms;
            _ticks++;
            if (ms > _tickWorst && _ticks > 600)
            {
                _tickWorst = ms;
                _worstWhat = $"{_runs[0].Match.State.Phase} at {_runs[0].Match.State.PlayingAt - BotDirector.Clock:F0} s, {GC.CollectionCount(2) - _gc0} gen2 collections so far";
            }
        }
        else if (_started == _from && _wait is < 10 and > 0 && _tickAt != 0) { _idleMs += ms; _idle++; }
        _tickAt = now;
        if ((_wait -= delta) > 0) return;
        while (_runs.Count < _parallel && _started < _total)
        {
            int slot = 0;
            while (_runs.Any(r => r.Slot == slot)) slot++;
            Start(slot);
        }
        double clock = BotDirector.Clock;
        for (int i = _runs.Count - 1; i >= 0; i--)
        {
            var r = _runs[i];
            long t0 = Stopwatch.GetTimestamp();
            r.Squad.Sync();
            r.Match.Tick((float)delta, clock);
            long t1 = Stopwatch.GetTimestamp();
            r.Squad.Step();
            _matchTicks += t1 - t0;
            _squadTicks += Stopwatch.GetTimestamp() - t1;
            r.Squad.Told(r.Match.Events);
            r.Match.Events.Clear();
            if (r.Match.State.Phase is not (PaintPhase.Reveal or PaintPhase.Results)) continue;
            Report(r);
            r.Squad.Close();
            _runs.RemoveAt(i);
            if (++_done == _total - _from) Finish();
        }
    }

    private static string F(double v, string f = "F1") => v.ToString(f, CultureInfo.InvariantCulture);

    private void Report(Run r)
    {
        var g = r.Match.State;
        double covered = (g.CellsA + g.CellsB) / (double)r.Match.Grid.ScoringCells;
        _coverage += covered;
        _coverageMin = Math.Min(_coverageMin, covered);
        if (g.Winner == PaintTeam.None) _draws++;
        else
        {
            if (g.Winner == PaintTeam.A) _winsA++; else _winsB++;
            var skill = g.Winner == PaintTeam.A ? r.A : r.B;
            if (_first != _second) { if (skill == _first) _winsFirst++; else _winsSecond++; }
        }
        var stats = r.Match.Final().Players;
        var per = new List<string>();
        foreach (var s in stats)
        {
            if (r.Squad[s.Slot] is not { } m) continue;
            _bots++;
            _hits += s.Hits; _downs += s.Downs; _dives += m.Dives; _climbs += m.Brain?.Climbs ?? 0;
            _shots += m.Source?.Shots ?? 0; _refused += m.Source?.Refused ?? 0;
            double stuck = m.Brain?.StuckSeconds ?? 0;
            _stuck += stuck;
            _still += m.Brain?.StillSeconds ?? 0;
            _stuckWorst = Math.Max(_stuckWorst, stuck);
            per.Add($"{s.Team}:{PaintResults.Metres(s.Painted)}m2/{m.Source?.Shots ?? 0}sh/{s.Hits}h/{s.Downs}sp/{m.Dives}dv/{m.Brain?.Climbs ?? 0}cl/{F(stuck, "F0")}st/{F(m.Brain?.StillSeconds ?? 0, "F0")}id");
        }
        GD.Print($"[paintsim] match {r.Index + 1} (A {r.A}, B {r.B}): A {F(100.0 * g.CellsA / r.Match.Grid.ScoringCells)} % B {F(100.0 * g.CellsB / r.Match.Grid.ScoringCells)} % winner {g.Winner} | {string.Join(" ", per)}");
    }

    private void Finish()
    {
        double n = Math.Max(1, _bots), wall = Stopwatch.GetElapsedTime(_wallAt).TotalSeconds;
        GD.Print($"[paintsim] {_done} matches in {F(wall, "F0")} s: side A won {_winsA}, side B won {_winsB}, draws {_draws} (A {F(100.0 * _winsA / _done)} %)");
        if (_first != _second) GD.Print($"[paintsim] {_first} won {_winsFirst}, {_second} won {_winsSecond} of {_done}");
        GD.Print($"[paintsim] ground covered at the end: {F(100.0 * _coverage / _done)} % on average, {F(100.0 * _coverageMin)} % at least");
        GD.Print($"[paintsim] per bot and match: {F(_shots / n)} shots, {F(_hits / n)} hits landed, {F(_downs / n)} times splatted, {F(_dives / n)} dives, {F(_climbs / n)} climbs, "
            + $"{F(_stuck / n)} s stuck (worst {F(_stuckWorst, "F0")} s), {F(_still / n, "F0")} s standing still; {_refused} shots refused in all");
        GD.Print($"[paintsim] a server frame with {_parallel * 8} bots: {F(_tickMs / Math.Max(1, _ticks), "F2")} ms on average, {F(_tickWorst, "F1")} ms at worst ({_worstWhat}), {_ticks} frames; "
            + $"with nobody {F(_idleMs / Math.Max(1, _idle), "F2")} ms");
        double per_ = 1000.0 / Stopwatch.Frequency / Math.Max(1, _ticks);
        GD.Print($"[paintsim] of a frame: match rules and shots {F(_matchTicks * per_, "F2")} ms, squad feed {F(_squadTicks * per_, "F2")} ms, bots' keys {F(PaintSquad.ControlTicks * per_, "F2")} ms, thinking {F(PaintSquad.ThinkTicks * per_, "F2")} ms");
        GD.Print($"[paintsim] {_stalls} frames of {F(StallMs, "F0")} ms or more; GC paused {F(GC.GetTotalPauseDuration().TotalSeconds)} s in all, gen0/1/2 {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}");
        GD.Print($"[paintsim] bots left: {BotDirector.Instance?.Count ?? -1}; RESULT: ok");
        GetTree().CreateTimer(0.5).Timeout += () => GetTree().Quit(0);
    }
}
