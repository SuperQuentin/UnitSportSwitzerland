using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// <c>godot --path . -- --trafficcheck[,out.png] [--at E,N] [--time h]</c>: hovers a camera over
/// the nearest motorway (else the busiest road), lets the traffic run for 40 s, prints cars,
/// trains and speeds every 5 s, and fails if nothing ever moved. With <c>--at</c> the camera stays over that point and the
/// traffic lives around it (<c>--dense</c>: more of it near there); at the end it prints, per approach (#353), what the lights and
/// lanes did, and fails on a red run. <c>--seconds N</c> runs longer. Windowed with a picture and
/// <c>--at</c>, it also captures a queue at a red and the same lane moving off on green
/// (<see cref="Capture"/>); <c>--feed</c> spawns cars into the junction's approaches so one forms.
/// With <c>--crossing</c> (#124) it watches the rail at <c>--at</c> instead (a level crossing):
/// spawns a train there and fails unless its units roll over it with their wheels on the road
/// surface (the groove paint), within 5 cm. With <c>--tracks</c> (#2063) it watches the trains round <c>--at</c> against the
/// tracks drawn there (<see cref="Tracks"/>).
/// </summary>
public partial class TrafficProbe : Node
{
    private readonly Traffic _traffic;
    private readonly Camera3D _camera;
    private readonly string? _shot;
    private double _t;
    private bool _placed;
    private int _maxCars, _maxTrains;
    private float _maxSpeed;
    private int _wrongWay;
    /// <summary>Most cars giving way at a side road's Wartelinie at once (#121); reported, not judged.</summary>
    private int _givingWay;
    /// <summary>Most cars waiting at a red light at once, and signalised approaches seen (#353).</summary>
    private int _atRed, _signalApproaches;
    private readonly bool _crossing = CmdArgs.Has("--crossing"), _stay = CmdArgs.Has("--at"), _dense = CmdArgs.Has("--at") && CmdArgs.Has("--dense"),
        _feed = CmdArgs.Has("--at") && CmdArgs.Has("--feed");
    /// <summary>How long the traffic runs (40 s; <c>--seconds N</c> for more cars through the junctions, #353).</summary>
    private readonly double _seconds = CmdArgs.Double("--seconds") ?? 40;
    private Vector3 _at;
    private bool _spawned;
    private int _over;
    private float _worst;

    /// <summary>For <c>--crossing</c>: where the .road tile under the crossing is.</summary>
    public WorldOrigin? Origin { get; init; }

    /// <summary>Wheel bottom below a train unit's origin (lift 0.2 over a raised rail head at 0.18).</summary>
    private const float WheelDrop = 0.02f;

    /// <summary>Groove paint vertices around the crossing, world space, as RoadPaintBuilder lifts them.</summary>
    private List<Vector3>? _grooves;

    public TrafficProbe(Traffic traffic, Camera3D camera, string? shot)
    {
        _traffic = traffic;
        _camera = camera;
        _shot = shot;
        // --feed (#353, the queue capture): as many cars as --traffic asks, past the settings' cap
        // of 150 (this run only, never saved)
        if (_feed) GameSettings.Current.TrafficCars = Math.Max(GameSettings.Current.TrafficCars, CmdArgs.Int("--traffic") ?? 300);
        // --lights (#1046, for a clip): the lit paths drawn all along (debug menu, Green paths), the wait points with them
        if (CmdArgs.Has("--lights")) _traffic.ShowLights = true;
        // --drawpaths (#2436): every car's way drawn all along (debug menu, Vehicle paths), its cost reported at the end
        if (CmdArgs.Has("--drawpaths")) _traffic.ShowPaths = true;
        // --mover walker|rider|tram (#1060): that mode chased and counted, at a density of its own if the settings ask for none
        // (this run only); --mode-graphs draws the modes' graphs all along
        var s = GameSettings.Current;
        switch (_kind)
        {
            case MoverKind.Walker when s.TrafficWalkers == 0: s.TrafficWalkers = 80; break;
            case MoverKind.Rider when s.TrafficRiders == 0: s.TrafficRiders = 40; break;
            case MoverKind.Tram when s.Trams == 0: s.Trams = 4; break;
        }
        if (CmdArgs.Has("--mode-graphs")) _traffic.ShowModeGraphs = true;
    }

    /// <summary>
    /// <c>--trafficcheck</c>, or one of its rule checks (#2228, on the Ontario junction course, <c>tools/ontario-course.sh</c>):
    /// <c>--allwaycheck</c> (stop signs and turn-taking junctions: cars stopped at their signs, arrived, took turns, never two crossing
    /// inside, none held past <see cref="TurnHoldFails"/>) and <c>--rtorcheck</c> (turns on red where the rules allow them, none where
    /// they do not, no red run); <c>--bancheck</c> (#2265: a timed turn ban in force by local time turned cars another way).
    /// </summary>
    public static (bool Requested, string? Shot) ParseArgs()
    {
        foreach (var flag in (ReadOnlySpan<string>)["--allwaycheck", "--rtorcheck", "--bancheck", "--arrowcheck"])
            if (CmdArgs.FlagWithShot(flag) is { Requested: true } rule) return rule;
        return CmdArgs.FlagWithShot("--trafficcheck");
    }

    /// <summary>s: a car held at a turn-taking junction longer than this fails <c>--allwaycheck</c> (a ring of waits, a lost turn).</summary>
    public const float TurnHoldFails = 90f;

    public override void _Process(double delta)
    {
        _t += delta;
        if (_crossing) { Crossing(); return; }
        if (_tracks) { Tracks(); return; }
        // with --at (#353) the camera stays over that point, so the traffic lives around it
        if (!_placed && _stay && _traffic.Roads is { Edges.Count: > 0 } near)
        {
            // looking down on the junction from 45 m up (--cam-height H, #971: more of the arms' queues in view), a third of that south
            var at = _camera.GlobalPosition;
            var ground = near.Edges.SelectMany(e => e.Points).MinBy(p => new Vector2(p.X - at.X, p.Z - at.Z).LengthSquared());
            var spot = new Vector3(at.X, ground.Y, at.Z);
            float height = CmdArgs.Float("--cam-height") ?? 45f;
            var eye = spot + new Vector3(0f, height, height / 3f);
            _camera.GlobalTransform = new Transform3D(Player.Flyer.Orient(spot - eye, Vector3.Up, Vector3.Forward), eye);
            _spot = spot;
            _placed = true;
        }
        if (!_placed && _traffic.Roads is { } roads)
        {
            var best = roads.Edges.OrderBy(e => (int)e.Class).ThenByDescending(e => e.Length).FirstOrDefault();
            if (best != null)
            {
                var (p, t) = best.Sample(best.Length * 0.5f);
                var side = new Vector3(-t.Z, 0, t.X);
                _camera.GlobalPosition = p + Vector3.Up * 22f - side * 30f - t * 25f;
                _camera.GlobalTransform = new Transform3D(
                    Player.Flyer.Orient(p + t * 40f - _camera.GlobalPosition, Vector3.Up, Vector3.Forward),
                    _camera.GlobalPosition);
                GD.Print($"[trafficcheck] watching a {best.Class} edge, {best.Length:F0} m");
            }
            _placed = true;
        }

        // from 20 s, chase a car (then from 32 s a train) so the picture has one in it; with --mover (#1060) one of that kind all along
        bool far = _kind is { } chased ? chased is MoverKind.Train or MoverKind.Tram : _t > 32;
        if (!_stay && _t > 20 && (_kind is { } kind ? _traffic.WatchKind(kind) : _traffic.Watch(_t > 32)) is var (pos, dir))
        {
            float back = far ? 35f : 11f, up = far ? 28f : 4f;
            var eye = pos - dir * back + Vector3.Up * up + new Vector3(-dir.Z, 0, dir.X) * (far ? 30f : 0f);
            _camera.GlobalTransform = new Transform3D(
                Player.Flyer.Orient(pos + dir * 6f - eye, Vector3.Up, Vector3.Forward), eye);
            if (_shot != null && Math.Abs(_t - 31) < delta)
                GetViewport().GetTexture().GetImage().SavePng(_shot.Replace(".png", "_car.png"));
        }

        // --merge (#1172): the merge scenario alone, its own end
        if (_merge) { MergeTick(); return; }
        if (_stay && _shot != null && _placed && _t > CaptureFrom && !_trainLines) Capture();
        if (_t >= TickFrom && _t - delta < TickFrom) _traffic.ResetTickCost();
        // the test world (#971): its cars from a generator and destination on each arm of the junction, not --dense or --feed
        bool endpoints = _stay && _traffic.GeneratorsOnly;
        // (a world with its own endpoints runs them, #1134: the probe puts none unless --feed-turns asks for its demo split)
        if (endpoints && _placed && !_endpointsPlaced && !WorldEndpoints) PlaceEndpoints();
        if (WorldEndpoints && _placed) WorldTick(delta);
        // --dense: more of the traffic where the junction under test is (#353)
        if (_dense && !endpoints && (int)(_t * 4) != (int)((_t - delta) * 4)) _traffic.SpawnNear(_camera.GlobalPosition, NearSpawn);
        // --feed: a car into one of the junction's signalised approaches every 0.4 s (--feed-rate N a second), so queues form at its reds
        if (_feed && !endpoints && _placed && (int)(_t * _feedRate) != (int)((_t - delta) * _feedRate)) Feed();
        // the cars about the junction, once the feed has filled it (#854)
        if ((_feed || endpoints) && _placed && _t > 20 && (int)_t != (int)(_t - delta)) { _nearSum += _traffic.CarsWithin(_spot, 80f); _nearSamples++; }
        _maxCars = Math.Max(_maxCars, _traffic.CarCount);
        _maxTrains = Math.Max(_maxTrains, _traffic.TrainCount);
        _maxSpeed = Math.Max(_maxSpeed, _traffic.AverageCarSpeed);
        _wrongWay = Math.Max(_wrongWay, _traffic.WrongWayCars);
        _givingWay = Math.Max(_givingWay, _traffic.GivingWayCars);
        _atRed = Math.Max(_atRed, _traffic.AtRedCars);
        _signalApproaches = Math.Max(_signalApproaches, _traffic.SignalApproaches);
        ModesTick(delta);
        if ((int)(_t / 5) != (int)((_t - delta) / 5))
            GD.Print($"[trafficcheck] t={_t:F0}s cars {_traffic.CarCount} (avg {_traffic.AverageCarSpeed * 3.6f:F0} km/h), "
                + $"trains {_traffic.TrainCount} (avg {_traffic.AverageTrainSpeed * 3.6f:F0} km/h), "
                + $"one-way edges {_traffic.OneWayEdges}, cars against one-way {_traffic.WrongWayCars}, giving way {_traffic.GivingWayCars}, "
                + $"signalised approaches {_traffic.SignalApproaches}, at red {_traffic.AtRedCars}, stops at red {_traffic.RedStops}, lines crossed {_traffic.LinesCrossed}, red runs {_traffic.RedRuns} (crossed on red clearing an amber {_traffic.ClearedOnRed}), turns on red {_traffic.RedTurns}, turn junctions {_traffic.TurnSiteCounts} (arrivals {_traffic.TurnArrivals}, stops {_traffic.TurnStops}, held {_traffic.TurnHolds}, longest hold {_traffic.LongestTurnHold:F0} s, clashes {_traffic.TurnClashes}), junction paths taken {_traffic.PathEntries} (step onto {_traffic.PathStepIn:F2} m, {_traffic.PathStepsOver1m} over 1 m, off {_traffic.PathStepOut:F2} m), transition lanes followed {_traffic.TransitionFollows} (pieces {_traffic.TransitionPieces}), cars on one spot {_traffic.DoubledNow} (most {_traffic.DoubledMost})");

        if (_t < _seconds) return;
        if (_shot != null && GetViewport().GetTexture().GetImage().SavePng(_shot) == Error.Ok)
            GD.Print($"[trafficcheck] wrote {_shot}");
        if (_stay && _shot != null && _captured < CaptureAt.Length)
            GD.Print($"[trafficcheck] capture: {(_capture is null ? "no queue of " + CaptureQueue + " at a red near --at" : $"{_captured} of {CaptureAt.Length} shots")} before the end, run longer (--seconds)");
        if (_endpointsPlaced || WorldEndpoints) PrintEndpoints();
        else if (_feed) GD.Print($"[trafficcheck] fed {_fedCars} cars into {_fed.Count} approaches near --at (fails {string.Join("/", _traffic.FeedFails)}), on average {(_nearSamples > 0 ? _nearSum / (float)_nearSamples : 0f):F0} cars within 80 m from 20 s"
            + (_feedTurns is null ? "" : $", moves taken L/T/R {_traffic.FedMoves[0]}/{_traffic.FedMoves[1]}/{_traffic.FedMoves[2]} ({_traffic.FedMovesMissed} not the one drawn)"));
        var (mean, p50, p99, ticks, cars) = _traffic.TickCost();
        GD.Print($"[trafficcheck] tick cost from {TickFrom:F0} s (perf-traffic-tick): mean {mean:F0} us, p50 {p50:F0} us, p99 {p99:F0} us over {ticks} ticks, {cars:F0} cars on average");
        if (_traffic.ShowPaths && _traffic.DrawCost() is var (drawMean, drawMax, draws, drawVertices, shared))
            GD.Print($"[trafficcheck] vehicle paths drawing (#2436): mean {drawMean:F0} us, worst {drawMax:F0} us a rebuild over {draws} rebuilds, most vertices {drawVertices}, ways' stretches shared {shared:P0}");
        // #2062 phase 1: what each mode costs a tick, and the whole tick with spawns and culls
        var whole = _traffic.ModeCost(MoverKind.Car);
        var (wUs, wN) = _traffic.ModeCost(MoverKind.Walker);
        var (rUs, rN) = _traffic.ModeCost(MoverKind.Rider);
        var (tUs, tN) = _traffic.ModeCost(MoverKind.Tram);
        var steps = _traffic.ModeCost(MoverKind.Train);
        GD.Print($"[trafficcheck] mode cost a tick in CPU time (#2062): car and train steps {steps.Us:F0} us, whole {whole.Us:F0} us ({whole.Count:F0} cars), walkers {wUs:F0} us ({wN:F0}), riders {rUs:F0} us ({rN:F0}), trams {tUs:F0} us ({tN:F1})");
        Approaches();
        // the modes (#1060): what --mover asked for moved, and each mode's own report (it may fail the run)
        string? modeFailure = ModesReport();
        if (WorldEndpoints) modeFailure ??= WorldReport();
        // (#1134) two cars standing body on body for good
        GD.Print($"[trafficcheck] cars standing body on body: longest {_traffic.OverlapLongest:F1} s (fails over {Traffic.OverlapFails:F0} s); "
            + $"lane changes {_traffic.LaneChanges} ({_traffic.LaneChanges / (float)Math.Max(1, _traffic.Generated):F2} a generated car), across more than one lane at once {_traffic.MultiLaneJumps}; bodies put down over 1 m further than they drove (#2299) {_traffic.BodyJumps} ({_traffic.BodyJumpsAtPaths} stepping between a path and a road); steps between a path and a road not its own (#3020) {_traffic.WrongJoins}, the largest {_traffic.WrongJoinStep:F2} m; stuck cars turned round {_traffic.TurnRounds}, waited for room to {_traffic.TurnRoundsHeld}; riders passed (#2381) {_traffic.CrosserPasses}; onto a merge's lanes (#2451) {_traffic.MergeEntries}, lane changes for a branch or a closing lane {_traffic.BranchSteps}; passed one coming on a narrow road, moved over at a crawl (#1180) {_traffic.NarrowPasses}");
        if (_traffic.MultiLaneJumps > 0) modeFailure ??= $"{_traffic.MultiLaneJumps} lane changes across more than one lane at once";
        if (_traffic.OverlapLongest > Traffic.OverlapFails) modeFailure ??= $"two cars stood body on body for {_traffic.OverlapLongest:F0} s";
        // (#1195) a generated car started where it could not stop behind the car ahead in its lane
        GD.Print($"[trafficcheck] generated cars started too fast behind one in their lane: {_traffic.HotStarts}");
        if (_traffic.HotStarts > 0) modeFailure ??= $"{_traffic.HotStarts} generated cars started too fast behind one in their lane";
        // (#2228) two cars inside a turn-taking junction on crossing paths
        if (_traffic.TurnClashes > 0) modeFailure ??= $"{_traffic.TurnClashes} ticks with two cars crossing inside a turn-taking junction";
        if (_traffic.PxoCounts is var (pxos, unmatched) && pxos + unmatched > 0)
            GD.Print($"[trafficcheck] pedestrian crossovers (#2228): {pxos} on a zebra, {unmatched} on none; cars stood {_traffic.PxoCarSeconds:F0} s at their yield lines");
        GD.Print($"[trafficcheck] timed turn bans (#2265) at local {_traffic.LocalNow():ddd HH:mm}: {_traffic.TimedBanTurns} choices turned another way, {_traffic.TimedBanReplans} plans dropped");
        if (CmdArgs.Has("--bancheck") && _traffic.TimedBanTurns == 0) modeFailure ??= "no car turned another way at a timed turn ban in force";
        GD.Print($"[trafficcheck] turn arrows (#2265): {_traffic.ArrowTurns} turns on a shared head's arrow, {_traffic.OwnHeadTurns} on a BRT left's own head, "
            + $"{_traffic.DarkArrowTurns} on a dark arrow (permissive, giving way); {_traffic.TransitBusCrossings} buses on their transit group");
        // --arrowcheck: turns on a shared arrow's green and on a dark arrow; --arrowcheck-brt: on a BRT left's own head (buses on their
        // transit group only reported: London's timetabled buses pass a given BRT junction a few times an hour)
        if (CmdArgs.Has("--arrowcheck"))
        {
            if (_traffic.ArrowTurns == 0) modeFailure ??= "no car turned on a turn arrow's green";
            else if (_traffic.DarkArrowTurns == 0) modeFailure ??= "no car turned on a dark arrow";
        }
        if (CmdArgs.Has("--arrowcheck-brt"))
        {
            if (_traffic.OwnHeadTurns == 0) modeFailure ??= "no car turned on a BRT left's own arrow head";
        }
        if (CmdArgs.Has("--allwaycheck"))
        {
            var (twoWay, allWay, first) = _traffic.TurnSiteCounts;
            if (allWay + first == 0) modeFailure ??= "no all-way stop or first-to-arrive junction near --at";
            else if (_traffic.TurnArrivals == 0) modeFailure ??= "no car arrived at a turn-taking junction";
            else if (twoWay + allWay > 0 && _traffic.TurnStops == 0) modeFailure ??= "no car stopped at a stop sign";
            else if (_traffic.LongestTurnHold > TurnHoldFails) modeFailure ??= $"a car held {_traffic.LongestTurnHold:F0} s for its turn";
        }
        if (CmdArgs.Has("--rtorcheck"))
        {
            // the rules where the camera is (--rules overrides the tiles' profile)
            bool allowed = UnitSport.World.Rules.PlaceRules.Override is { } o ? RulesProfile.Of(o).RightTurnOnRed : _traffic.Rules.RightTurnOnRed;
            if (allowed && _traffic.RedTurns == 0) modeFailure ??= "no car turned on red where the rules allow it";
            if (!allowed && _traffic.RedTurns > 0) modeFailure ??= $"{_traffic.RedTurns} turns on red where the rules forbid them";
        }
        bool ok = _maxCars > 0 && _maxSpeed > 2f && _wrongWay == 0 && _traffic.RedRuns == 0 && modeFailure is null;
        GD.Print(ok ? $"[trafficcheck] RESULT: ok (peak {_maxCars} cars, {_maxTrains} trains, none against a one-way, up to {_givingWay} giving way, "
                        + $"{_signalApproaches} signalised approaches, up to {_atRed} at red, {_traffic.RedStops} stops at red, {_traffic.LinesCrossed} stop lines crossed on green, no red run{ModesSummary()})"
                    : modeFailure is not null ? $"[trafficcheck] RESULT: FAILED — {modeFailure}"
                    : _wrongWay > 0 ? $"[trafficcheck] RESULT: FAILED — up to {_wrongWay} cars against a one-way"
                    : _traffic.RedRuns > 0 ? $"[trafficcheck] RESULT: FAILED — {_traffic.RedRuns} cars crossed a stop line on red"
                    : "[trafficcheck] RESULT: FAILED — no moving traffic");
        // #2062 phase 1: the managed heap the graphs and movers hold, after everything above has read them
        if (CmdArgs.Has("--trafficmem"))
        {
            long held = GC.GetTotalMemory(true);
            _traffic.Forget();
            long freed = GC.GetTotalMemory(true);
            GD.Print($"[trafficcheck] managed heap held by the graphs and movers (#2062): {(held - freed) / 1048576.0:F1} MB ({held / 1048576.0:F0} -> {freed / 1048576.0:F0} MB)");
        }
        GetTree().Quit(ok ? 0 : 1);
        SetProcess(false);
    }

    /// <summary>
    /// Per approach (#353), nearest the camera first (<c>--at</c>), those any car came through:
    /// cars stopped at red, cars entering on red (must be 0; clearing a yellow is allowed),
    /// crossings on green, left turns from a pocket, permissive lefts that waited, waits for room
    /// past the junction; on an approach with several lanes, the cars per lane and how far right
    /// of their usual line they crossed. The 15 nearest, then any other a pocket or a wait was
    /// used at. Then the totals.
    /// </summary>
    private void Approaches()
    {
        if (_traffic.Roads is not { } roads) return;
        var at = _camera.GlobalPosition;
        var used = roads.Approaches
            .Where(a => a.RedStops + a.RedRuns + a.AmberClears + a.GreenCrossings + a.PermissiveWaits + a.RoomWaits > 0)
            .OrderBy(a => new Vector2(a.Stop.X - at.X, a.Stop.Z - at.Z).Length()).ToList();
        foreach (var a in used.Where((a, i) => i < 15 || a.PocketLefts + a.PermissiveWaits + a.RoomWaits + a.RedRuns > 0))
        {
            string where = Origin is { } o && o.ToLv95(a.Stop) is var (e, n) ? $"LV95 {e:F0},{n:F0}" : $"{a.Stop}";
            string lanes = string.Join(" | ", a.Lanes.Where(l => l.Kind == ApproachLaneKind.Car).Select(l => Letters(l.Moves)));
            float heading = Mathf.RadToDeg(Mathf.Atan2(-a.Out.Z, a.Out.X));
            string perLane = !a.MultiLane ? ""
                : ", at the line " + string.Join(", ", a.Lanes.Select((l, i) => (l, i)).Where(x => x.l.Kind == ApproachLaneKind.Car)
                    .Select(x => $"{Letters(x.l.Moves)} {a.Crossings[x.i]}{(a.Crossings[x.i] > 0 ? $" at {a.OffsetSum[x.i] / a.Crossings[x.i]:+0.0;-0.0} m" : "")}"))
                  + $" (lane {string.Join("/", a.Lanes.Where(l => l.Kind == ApproachLaneKind.Car).Select(l => $"{l.Offset:+0.0;-0.0}"))} m from the original lane, from {string.Join("/", a.Lanes.Where(l => l.Kind == ApproachLaneKind.Car).Select(l => $"{l.TaperFrom:F0}"))} m before the line), worst lag {a.LaneError:F2} m";
            GD.Print($"[trafficcheck] approach {where} arm {heading:F0} deg, {(a.Site is null ? "no lights" : "lights")}, lanes {lanes}"
                + $"{(a.Banned != 0 ? $", no {Letters(a.Banned)}" : "")}, {new Vector2(a.Stop.X - at.X, a.Stop.Z - at.Z).Length():F0} m away: "
                + $"stopped at red {a.RedStops}, entered on red {a.RedRuns} (cleared yellow {a.AmberClears}), {(a.Site is null ? "crossed" : "on green")} {a.GreenCrossings}, "
                + $"left from the pocket {a.PocketLefts}, permissive lefts that waited {a.PermissiveWaits}, waited for room past {a.RoomWaits}{perLane}");
        }
        int lit = roads.Approaches.Count(a => a.Site is not null), pockets = roads.Approaches.Count(a => a.Site is null);
        GD.Print($"[trafficcheck] approaches: {lit} with lights, {pockets} with a pocket and no lights, {used.Count} driven through; "
            + $"stopped at red {_traffic.RedStops}, entered on red {_traffic.RedRuns} (cleared yellow {_traffic.AmberClears}), on green or without lights {_traffic.LinesCrossed}, "
            + $"left from a pocket {_traffic.PocketLefts}, permissive lefts that waited {_traffic.PermissiveWaits}, waited for room past {_traffic.RoomWaits}");
        // #1046: how queues discharge (the time between two queued cars crossing their line, by place), and the turns that waited
        // for a gap inside the junction
        var places = Enumerable.Range(2, _traffic.HeadwaySum.Length - 2)
            .Select(p => $"{(p == _traffic.HeadwaySum.Length - 1 ? $"{p}th+" : $"{p}{(p == 2 ? "nd" : p == 3 ? "rd" : "th")}")} "
                + (_traffic.HeadwayCount[p] > 0 ? $"{_traffic.HeadwaySum[p] / _traffic.HeadwayCount[p]:F1} s ({_traffic.HeadwayCount[p]})" : "-"));
        GD.Print($"[trafficcheck] queue discharge headways: {string.Join(", ", places)}; stood in a junction for a gap {_traffic.InsideWaits} "
            + $"(longest {_traffic.LongestInsideWait:F1} s), left it on amber or red {_traffic.ClearedInside}, paths with points to give way at "
            + $"{roads.Edges.Count(e => e.Path is { Yields.Length: > 0 })} of {roads.Paths}");
        // #3020: path ends tied to their own roads, of those with any road within the cells, and those offered another road there
        int offered = roads.Edges.Count(e => e.Path is not null && (e.StartRoads is { } s && Offers(roads, e.KeyStart, s, true) || e.EndRoads is { } r && Offers(roads, e.KeyEnd, r, false)));
        GD.Print($"[trafficcheck] path ends tied to their own roads {roads.PathEndsTied}, left open {roads.PathEndsOpen}; paths with another road within reach of an end {offered}");
    }

    /// <summary>Whether the lane graph offers a road at a path's end other than its own (#3020).</summary>
    private static bool Offers(LaneGraph g, long key, LaneEdge[] own, bool arriving)
    {
        foreach (var (e, _) in arriving ? g.Entering(key) : g.Leaving(key))
            if (e.Path is null && Array.IndexOf(own, e) < 0) return true;
        return false;
    }

    private static string Letters(SignalMoves m) =>
        ((m & SignalMoves.Left) != 0 ? "L" : "") + ((m & SignalMoves.Through) != 0 ? "T" : "") + ((m & SignalMoves.Right) != 0 ? "R" : "");

    private void Crossing()
    {
        if (!_placed)
        {
            _at = _camera.GlobalPosition;
            _placed = true;
        }
        if (!_spawned && _t > 6 && Origin != null)
        {
            var (e, n) = Origin.ToLv95(_at);
            var id = TileId.FromLv95(e, n);
            using (var f = System.IO.File.OpenRead(System.IO.Path.Combine(TerrainPaths.FindChunkDir(), RoadFormat.FileName(id))))
                _grooves = RoadCodec.Decode(f).Paint.Where(p => p.Type == PaintType.RailGroove)
                    .SelectMany(p => Enumerable.Range(0, p.Vertices.Length / 3)
                        .Select(i => Origin.TileToWorld(id, new Vector3(p.Vertices[i * 3], p.Vertices[i * 3 + 1] + 0.02f, p.Vertices[i * 3 + 2]))))
                    .ToList();
            if (GrooveBelow(_at) is not { } g0) { GD.Print("[trafficcheck] no groove paint at --at"); _t = 40; return; }
            _at.Y = g0;
            var eye = _at + new Vector3(18f, 7f, 14f);
            _camera.GlobalTransform = new Transform3D(Player.Flyer.Orient(_at - eye, Vector3.Up, Vector3.Forward), eye);
            _spawned = _traffic.SpawnTrainAt(_at);
            if (_spawned) GD.Print($"[trafficcheck] train spawned over the crossing at {_at}");
        }
        foreach (var u in _traffic.TrainUnits)
        {
            if (new Vector2(u.X - _at.X, u.Z - _at.Z).Length() > 1.0f || GrooveBelow(u) is not { } g) continue;
            float gap = u.Y - WheelDrop - g;
            _over++;
            if (Math.Abs(gap) > Math.Abs(_worst)) _worst = gap;
            if (_over % 10 == 1) GD.Print($"[trafficcheck] unit over the crossing: wheel - groove = {gap:F3} m");
        }
        if (_shot != null && _over >= 15 && !_shotTaken)
            _shotTaken = GetViewport().GetTexture().GetImage().SavePng(_shot) == Error.Ok;
        if (_t < 40) return;
        bool ok = _over > 0 && Math.Abs(_worst) < 0.05f;
        GD.Print(ok ? $"[trafficcheck] RESULT: ok (train over the crossing {_over} frames, worst wheel - groove {_worst:F3} m)"
                    : $"[trafficcheck] RESULT: FAILED (frames over the crossing {_over}, worst {_worst:F3} m)");
        GetTree().Quit(ok ? 0 : 1);
        SetProcess(false);
    }

    private bool _shotTaken;

    // ---- the capture (#353): a queue at a red, then the same lane moving off on green ----
    /// <summary>Server-clock seconds from the green the shots are taken at: one at the end of the red, then three as it moves off.</summary>
    private static readonly double[] CaptureAt = [-2.5, 2.0, 4.0, 6.0];
    /// <summary>Standing cars wanted in the queue, and how far back from the line they count, m.</summary>
    private const int CaptureQueue = 3;
    private const float CaptureReach = 60f;
    /// <summary>Approaches whose line is this close to <c>--at</c>, m.</summary>
    private const float CaptureNear = 120f;
    /// <summary>Not before the traffic has had time to queue.</summary>
    private const double CaptureFrom = 15;
    private Vector3 _spot;
    private LaneApproach? _capture;
    private int _captureGroup = -1, _captured, _crossedBefore;
    private double _greenAt;

    /// <summary>
    /// Windowed <c>--trafficcheck,&lt;png&gt; --at E,N</c> (#353): waits for a signalised approach
    /// within <see cref="CaptureNear"/> m of the point with a car group (its main head or a
    /// pocket's arrow) that is red with at least <see cref="CaptureQueue"/> cars standing in it
    /// (<see cref="Traffic.Queue"/>, the most of any) and turns green in 3-6 s
    /// (<c>SignalPlan.State</c> on <c>SignalLamps.Clock</c>, as the cars read it), frames that
    /// approach from above and saves <c>&lt;png&gt;_1_red.png</c> 2.5 s before the green (still red, before the red and yellow), then
    /// <c>_2_green2s</c>, <c>_3_green4s</c>, <c>_4_green6s</c>, each with the lane's state in the log.
    /// </summary>
    private void Capture()
    {
        // the gap shot (#1046) while no queue is framed, or after its shots; the queue waits while it is framed
        if (!_gapShot && (_capture is null || _captured >= CaptureAt.Length))
        {
            GapShot();
            if (_gapFramed >= 0 && !_gapShot) return;
        }
        if (_captured >= CaptureAt.Length || _traffic.Roads is not { } roads) return;
        double now = SignalLamps.Clock();
        if (_capture is null)
        {
            int best = CaptureQueue - 1;
            foreach (var a in roads.Approaches)
            {
                if (a.Site is not { } site || new Vector2(a.Stop.X - _spot.X, a.Stop.Z - _spot.Z).Length() > CaptureNear) continue;
                // each car group of the arm (the main head, a pocket's arrow): the lane its cars read
                for (int g = 0; g < site.Plan.Groups.Count; g++)
                {
                    var group = site.Plan.Groups[g];
                    if (group.Arm != a.Arm || group.Kind is not (SignalGroupKind.Car or SignalGroupKind.LeftArrow or SignalGroupKind.RightArrow)) continue;
                    if (site.Plan.State(g, now) != SignalAspect.Red || UntilGreen(site.Plan, g, now) is not { } until || until is < 3.0 or > 6.0) continue;
                    int queued = _traffic.Queue(a, g, CaptureReach).Standing;
                    if (queued <= best) continue;
                    best = queued;
                    _capture = a;
                    _captureGroup = g;
                    _greenAt = now + until;
                }
            }
            if (_capture is null) return;
            // straight down over the queue (it stands back from the line along the arm), the arm
            // across the picture: no building hides the lane
            var spot = _capture.Stop + _capture.Out * 22f;
            var eye = spot + Vector3.Up * 50f;
            _camera.GlobalTransform = new Transform3D(Player.Flyer.Orient(Vector3.Down, new Vector3(-_capture.Out.Z, 0f, _capture.Out.X), Vector3.Forward), eye);
            _crossedBefore = _capture.GreenCrossings + _capture.AmberClears;
            GD.Print($"[trafficcheck] capture: approach {Where(_capture.Stop)}, group {_captureGroup}, {best} cars standing, green in {_greenAt - now:F1} s");
        }
        if (now < _greenAt + CaptureAt[_captured]) return;
        string[] names = ["red", "green2s", "green4s", "green6s"];
        string file = _shot!.Replace(".png", $"_{_captured + 1}_{names[_captured]}.png");
        var (standing, all) = _traffic.Queue(_capture, _captureGroup, CaptureReach);
        var aspect = _capture.Site!.Plan.State(_captureGroup, now);
        bool saved = GetViewport().GetTexture().GetImage().SavePng(file) == Error.Ok;
        GD.Print($"[trafficcheck] capture {(saved ? "wrote" : "could not write")} {file}: {aspect} at {now - _greenAt:+0.0;-0.0} s from green, "
            + $"{standing} of {all} cars within {CaptureReach:F0} m standing, {_capture.GreenCrossings + _capture.AmberClears - _crossedBefore} crossed the line since");
        _captured++;
    }

    /// <summary>The gap shot (#1046): when it was framed (traffic-check time), done.</summary>
    private double _gapFramed = -1;
    private bool _gapShot;

    /// <summary>
    /// Before or after the queue's shots (#1046): a car standing, its light not red yet, in a junction near <c>--at</c> for a gap, from above with the lights' paths
    /// drawn (the dashed path gives way, the white bar is where a waiting car's front stops), saved as <c>&lt;png&gt;_5_gap.png</c>.
    /// </summary>
    private void GapShot()
    {
        if (_gapShot) return;
        if (_gapFramed < 0)
        {
            if (_traffic.StandingForGap(_spot, CaptureNear) is not { } car) return;
            _traffic.ShowLights = true;
            _camera.GlobalTransform = new Transform3D(Player.Flyer.Orient(Vector3.Down, Vector3.Forward, Vector3.Forward), car + Vector3.Up * 35f);
            _gapFramed = _t;
            GD.Print($"[trafficcheck] gap shot: a car standing for a gap at {Where(car)}");
            return;
        }
        if (_t < _gapFramed + 0.5) return;
        string file = _shot!.Replace(".png", "_5_gap.png");
        GD.Print($"[trafficcheck] gap shot {(GetViewport().GetTexture().GetImage().SavePng(file) == Error.Ok ? "wrote" : "could not write")} {file}");
        _traffic.ShowLights = CmdArgs.Has("--lights");
        _gapShot = true;
    }

    private LaneGraph? _fedGraph;
    private List<LaneApproach> _fed = new();
    private int _fedCars, _feedTurn;

    /// <summary>
    /// <c>--feed-turns L,T,R</c> (#854, for a demo): how the fed cars share left, straight on and right (weights, e.g. <c>1,2,3</c>);
    /// none, as the traffic picks. Each fed car draws its move and takes a path with it at the junction it is fed into.
    /// </summary>
    private readonly float[]? _feedTurns = CmdArgs.Value("--feed-turns") is { } w
        && w.Split(',').Select(x => float.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f) ? f : -1f).ToArray() is { Length: 3 } t
        && t.All(f => f >= 0f) && t.Sum() > 0f ? t : null;
    private readonly Random _feedRng = new(854);
    /// <summary><c>--feed-rate N</c> (#854): cars fed a second (2.5).</summary>
    private readonly double _feedRate = CmdArgs.Double("--feed-rate") ?? 2.5;
    private int _nearSum, _nearSamples;

    /// <summary>
    /// <c>--feed</c> (#353, for the capture, not the game's traffic): one more car on the road into
    /// one of the signalised approaches within 60 m of <c>--at</c>, in turn, 120-300 m before its
    /// line and routed through it (<see cref="Traffic.SpawnInto"/>), turning as <c>--feed-turns</c> shares the moves.
    /// </summary>
    private void Feed()
    {
        if (_traffic.Roads is not { } roads) return;
        if (roads != _fedGraph)
        {
            _fedGraph = roads;
            _fed = roads.Approaches.Where(a => a.Site is not null && new Vector2(a.Stop.X - _spot.X, a.Stop.Z - _spot.Z).Length() < 60f).ToList();
            GD.Print($"[trafficcheck] feeding {_fed.Count} signalised approaches near --at");
        }
        // (from 120 m before the line: out of the camera's view, #854)
        if (_fed.Count > 0 && _traffic.SpawnInto(_fed[_feedTurn++ % _fed.Count], 120f, 300f, FeedMove())) _fedCars++;
    }

    private bool _endpointsPlaced;
    /// <summary>The endpoints put on the arms, by id: their heading in (LV95 radians).</summary>
    private readonly Dictionary<int, float> _armHeadings = new();

    /// <summary>
    /// The test world (#971, the user): a generator and destination on each arm of the junction near <c>--at</c>, at the arm's far
    /// end, <see cref="TrafficGenerators.DefaultPerMinute"/> cars a minute each (<c>--traffic-rate</c> scales them). With
    /// <c>--feed-turns L,T,R</c> each sends its cars to the other arms' destinations by the turn that takes (the user: the demo's
    /// split is a share of destinations), else at random.
    /// </summary>
    private void PlaceEndpoints()
    {
        if (_traffic.Generators is not { } list || _traffic.ArmEnds(_spot) is not { Count: > 0 } ends) return;
        _endpointsPlaced = true;
        int first = list.NextId;
        foreach (var (e, n, h) in ends)
            list.RequestSet(new TrafficEndpoint(0, e, n, h, Generates: true, Destination: true, TrafficGenerators.DefaultPerMinute));
        for (int i = 0; i < ends.Count; i++) _armHeadings[first + i] = ends[i].Heading;
        if (_feedTurns is { } w)
            for (int i = 0; i < ends.Count; i++)
            {
                var shares = Enumerable.Range(0, ends.Count).Where(j => j != i)
                    .Select(j => new TrafficShare(first + j, w[TurnIndex(ends[i].Heading, ends[j].Heading)])).Where(x => x.Weight > 0f).ToArray();
                var (e, n, h) = ends[i];
                list.RequestSet(new TrafficEndpoint(first + i, e, n, h, true, true, TrafficGenerators.DefaultPerMinute, shares));
            }
        GD.Print($"[trafficcheck] endpoints on {ends.Count} arms near --at, {TrafficGenerators.DefaultPerMinute * _traffic.GeneratorRate:0.#} cars a minute each"
            + (_feedTurns is { } t ? $", shares by turn L/T/R {t[0]:0.#}/{t[1]:0.#}/{t[2]:0.#}" : ""));
    }

    /// <summary>The turn (0 left, 1 straight on, 2 right) from an arm whose traffic heads <paramref name="inHeading"/> into the junction to one whose heads <paramref name="otherIn"/>.</summary>
    private static int TurnIndex(float inHeading, float otherIn)
    {
        float delta = Mathf.Wrap(otherIn + Mathf.Pi - inHeading, -Mathf.Pi, Mathf.Pi);
        return Mathf.Abs(delta) < Mathf.Pi / 4f ? 1 : delta > 0f ? 0 : 2;
    }

    private void PrintEndpoints()
    {
        var turns = new int[3];
        foreach (var ((from, to), count) in _traffic.ArrivedBy)
            if (_armHeadings.TryGetValue(from, out float a) && _armHeadings.TryGetValue(to, out float b) && from != to)
                turns[TurnIndex(a, b)] += count;
        GD.Print($"[trafficcheck] endpoints: {_traffic.Generated} cars made, {_traffic.Arrived} arrived (L/T/R {turns[0]}/{turns[1]}/{turns[2]}), "
            + $"{_traffic.Queued} waiting in the queues, {_traffic.Unrouted} with no way found; on average "
            + $"{(_nearSamples > 0 ? _nearSum / (float)_nearSamples : 0f):F0} cars within 80 m from 20 s");
    }

    /// <summary>The move the next fed car wants (<see cref="_feedTurns"/>), none without <c>--feed-turns</c>.</summary>
    private SignalMoves FeedMove()
    {
        if (_feedTurns is not { } w) return SignalMoves.None;
        float at = (float)_feedRng.NextDouble() * w.Sum();
        return (at -= w[0]) < 0f ? SignalMoves.Left : at - w[1] < 0f ? SignalMoves.Through : SignalMoves.Right;
    }

    /// <summary>Seconds from <paramref name="now"/> until the group shows green, if it does within a few changes.</summary>
    private static double? UntilGreen(SignalPlan plan, int group, double now)
    {
        double t = now;
        for (int i = 0; i < 6; i++)
        {
            if (plan.State(group, t) == SignalAspect.Green) return t - now;
            double step = plan.UntilChange(group, t);
            if (double.IsInfinity(step)) return null;
            t += step + 1e-3;
        }
        return null;
    }

    private string Where(Vector3 p) => Origin is { } o && o.ToLv95(p) is var (e, n) ? $"LV95 {e:F0},{n:F0}" : $"{p}";

    /// <summary>The traffic tick is timed from here on (#353): the cars have spawned.</summary>
    // (--tickfrom S: later, for a map whose graphs take longer to build: #2062 timed Geneva on leaves from 110 s, its graphs built in 40-80 s)
    private static readonly double TickFrom = CmdArgs.Double("--tickfrom") ?? 10;

    /// <summary>With <c>--at</c> and <c>--dense</c>, extra cars appear within this many metres of it (#353).</summary>
    private const float NearSpawn = 300f;

    /// <summary>Height of the groove paint nearest a point (within 2 m), as drawn.</summary>
    private float? GrooveBelow(Vector3 u)
    {
        var near = _grooves?.Where(g => new Vector2(g.X - u.X, g.Z - u.Z).Length() < 2f).ToList();
        return near is { Count: > 0 } ? near.MinBy(g => new Vector2(g.X - u.X, g.Z - u.Z).Length()).Y : null;
    }
}
