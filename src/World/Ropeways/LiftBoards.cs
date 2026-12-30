using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using UnitSport.Audio;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Terrain;

namespace UnitSport.World.Ropeways;

/// <summary>
/// The pass gates and boards of the stations near the camera (#3383), where <see cref="LiftStationPlan"/> puts them. A gate
/// beeps and swings open for whoever comes, player or bot, and shuts behind them; it holds nobody back, so it has no
/// collision. A board says whether the lift is open and how long until the next carrier. Each peer works both out for
/// itself. Stations are looked at once a second, bodies ten times, and words are written only when they change.
/// </summary>
public partial class LiftBoards : Node3D
{
    private const float Range = 160f, GateRange = 45f;
    /// <summary>A gate opens for a body within this of its middle, m: across, and along the way through.</summary>
    private const float Across = 0.5f, Along = 1.3f;
    private const float SwingSeconds = 0.35f;

    private sealed class Station
    {
        public required LiftStationPlan Plan;
        public required Node3D Node;
        public LiftGates? Gates;
        public bool[] Wanted = [];
        public readonly List<LiftBoard> Boards = new();
        /// <summary>The row of gates and the boards, each with its spot in the station's frame, facing the node's -Z.</summary>
        public readonly List<(Node3D Node, LiftSpot Spot)> Parts = new();
        /// <summary>The part that hangs over a closed station's door, at the plan's own height; -1: none.</summary>
        public int Hung = -1;
        /// <summary>How high each part stands, and the terrain under them all when that was worked out.</summary>
        public float[] Heights = [];
        public float Ground = float.NaN;
        public string State = "", Wait = "";
        public bool Open = true;
        public bool Near;
    }

    private readonly RopewayService _service;
    private readonly IWorldGround _ground;
    private readonly Dictionary<LiftStationPlan, Station> _stations = new();
    private readonly List<LiftStationPlan> _gone = new();
    private readonly HashSet<LiftStationPlan> _want = new();
    private readonly AudioStreamPlayer3D _beep = new() { UnitSize = 4f, MaxDistance = 35f, VolumeDb = -14f, Bus = SfxBus.Name };
    private double _sincePoll = 1, _sinceBodies;

    public LiftBoards(RopewayService service, IWorldGround ground)
    {
        Name = "LiftBoards";
        (_service, _ground) = (service, ground);
    }

    public LiftBoards() : this(null!, null!) { }

    public override void _Ready()
    {
        _beep.Stream = LiftSounds.GateBeep;
        AddChild(_beep);
    }

    public override void _Process(double delta)
    {
        if (_ground.Origin is not { } origin || GetViewport()?.GetCamera3D() is not { } camera) return;
        _sincePoll += delta;
        if (_sincePoll >= 1)
        {
            _sincePoll = 0;
            Poll(origin, camera.GlobalPosition);
        }
        _sinceBodies += delta;
        if (_sinceBodies >= 0.1)
        {
            _sinceBodies = 0;
            Bodies();
        }
        float step = (float)delta / SwingSeconds;
        foreach (var (_, s) in _stations)
            if (s.Gates is { } gates && s.Near)
                for (int i = 0; i < gates.Count; i++)
                    gates.Set(i, Mathf.MoveToward(gates.Opening(i), s.Wanted[i] ? 1 : 0, step));
    }

    private void Poll(WorldOrigin origin, Vector3 camera)
    {
        var (e, n) = origin.ToLv95(camera);
        _want.Clear();
        foreach (var line in _service.Near(e, n))
            foreach (bool top in (ReadOnlySpan<bool>)[false, true])
            {
                double far = RopewayService.ToStation(line, top, e, n);
                if (far > Range) continue;
                var plan = LiftStationPlan.Of(line, top);
                _want.Add(plan);
                if (!_stations.TryGetValue(plan, out var station)) _stations[plan] = station = Make(plan);
                // placed again each time: the origin may have moved, and the ground may have come only now
                var frame = plan.Frame(origin, _ground);
                Stand(station, frame);
                for (int i = 0; i < station.Parts.Count; i++)
                    station.Parts[i].Node.GlobalTransform = frame.World(station.Parts[i].Spot with { Y = station.Heights[i] });
                station.Near = far < GateRange;
                Words(station);
            }
        _gone.Clear();
        foreach (var (plan, _) in _stations)
            if (!_want.Contains(plan)) _gone.Add(plan);
        foreach (var plan in _gone)
        {
            _stations[plan].Node.QueueFree();
            _stations.Remove(plan);
        }
    }

    /// <summary>
    /// Works out how high the station's gates and boards stand: on the platform, a way to it or the ground
    /// (<see cref="LiftStationPlan.Height"/>). The ways ask for hundreds of heights, so only once the terrain under them changed.
    /// </summary>
    private void Stand(Station s, in Transform3D frame)
    {
        var ground = frame.Terrain(_ground);
        float sum = 0;
        foreach (var (_, spot) in s.Parts) sum += ground(spot.Right, spot.Up);
        if (s.Heights.Length == s.Parts.Count && Mathf.Abs(sum - s.Ground) < 0.01f) return;
        s.Ground = sum;
        s.Heights = new float[s.Parts.Count];
        var walks = s.Plan.Walks(ground);
        for (int i = 0; i < s.Heights.Length; i++) s.Heights[i] = i == s.Hung ? s.Parts[i].Spot.Y : s.Plan.Height(walks, s.Parts[i].Spot, ground);
    }

    private Station Make(LiftStationPlan plan)
    {
        var node = new Node3D { Name = $"Station_{plan.Line.Id}_{(plan.Top ? "top" : "bottom")}" };
        AddChild(node);
        var s = new Station { Plan = plan, Node = node };
        if (plan.PassGates.Count > 0)
        {
            var first = plan.PassGates[0];
            var last = plan.PassGates[^1];
            float pitch = plan.PassGates.Count > 1 ? first.Local().DistanceTo(last.Local()) / (plan.PassGates.Count - 1) : 1;
            s.Gates = new LiftGates(plan.PassGates.Count, pitch);
            s.Wanted = new bool[plan.PassGates.Count];
            node.AddChild(s.Gates);
            s.Parts.Add((s.Gates, first.Moved((last.Right - first.Right) / 2, (last.Up - first.Up) / 2)));
        }
        string name = plan.Line.Name, kind = RopewayService.KindName(plan.Line.Kind);
        kind = char.ToUpperInvariant(kind[0]) + kind[1..];
        foreach (var spot in plan.Boards) Board(spot, LiftBoardMeshes.BoardMiddle);
        if (plan.DoorBoard is { } hung)
        {
            s.Hung = s.Parts.Count;
            Board(hung, 0);
        }
        return s;

        void Board(LiftSpot spot, float middle)
        {
            float width = plan.Queue is { } queue ? queue.Width + 0.4f : LiftBoardMeshes.BoardWidth;
            // a board faces +Z in its own frame, a spot -Z
            var board = new LiftBoard(width, middle, name, kind, "", "", true);
            node.AddChild(board);
            s.Parts.Add((board, spot with { FaceRight = -spot.FaceRight, FaceUp = -spot.FaceUp }));
            s.Boards.Add(board);
        }
    }

    private static void Words(Station s)
    {
        var line = s.Plan.Line;
        bool open = RopewayService.IsOpen(line);
        string state = open ? "Open" : RopewayService.Closed(line), wait = open ? Wait(s.Plan) : "";
        if (state == s.State && wait == s.Wait && open == s.Open) return;
        if (open != s.Open) s.Gates?.SetLift(open);
        (s.State, s.Wait, s.Open) = (state, wait, open);
        state = char.ToUpperInvariant(state[0]) + state[1..];
        foreach (var board in s.Boards) board.Show(state, wait, open);
    }

    /// <summary>What comes next to where one gets on: the wait for a cable car, how often on a loop.</summary>
    private static string Wait(LiftStationPlan plan)
    {
        var line = plan.Line;
        float rate = RopewayService.RateOf(line);
        if (rate < 0.05f) return "Stopped for a moment";
        var inv = CultureInfo.InvariantCulture;
        if (plan.Loading.Count == 0) return "";
        if (!line.Shuttle) return string.Create(inv, $"One every {line.Profile.Interval / rate:0} s, {Math.Max(1, line.Profile.RideTime / rate / 60):0} min to the {(plan.Top ? "bottom" : "top")}");
        // a cabin stands here with its doors open, or the next comes
        double time = RopewayService.TimeOf(line), half = line.Profile.Period / 2, phase = time % half, leaves = half - phase;
        if (phase >= line.Profile.RideTime) return string.Create(inv, $"Leaves in {Math.Ceiling(leaves / rate / 5) * 5:0} s");
        double comes = (line.Profile.RideTime - phase) / rate;
        return comes > 60 ? string.Create(inv, $"Next cabin in {Math.Ceiling(comes / 60):0} min") : string.Create(inv, $"Next cabin in {Math.Ceiling(comes / 10) * 10:0} s");
    }

    /// <summary>Which gates have somebody at them; one that starts to open beeps.</summary>
    private void Bodies()
    {
        bool any = false;
        foreach (var (_, s) in _stations) any |= s.Near && s.Gates != null;
        if (!any) return;
        var bodies = GetTree().GetNodesInGroup(FootPlayer.Group);
        foreach (var (_, s) in _stations)
        {
            if (!s.Near || s.Gates is not { } gates) continue;
            var into = gates.GlobalTransform.AffineInverse();
            for (int i = 0; i < gates.Count; i++)
            {
                bool wanted = false;
                foreach (var node in bodies)
                {
                    if (node is not FootPlayer p) continue;
                    var at = into * p.GlobalPosition - gates.Middle(i);
                    wanted |= Mathf.Abs(at.X) < Across && Mathf.Abs(at.Z) < Along && Mathf.Abs(at.Y) < 2;
                }
                if (wanted && !s.Wanted[i] && gates.Opening(i) < 0.1f)
                {
                    _beep.GlobalPosition = gates.ToGlobal(gates.Middle(i) + Vector3.Up);
                    _beep.Play();
                }
                s.Wanted[i] = wanted;
            }
        }
    }
}
