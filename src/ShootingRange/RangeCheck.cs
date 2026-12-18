using System.Diagnostics;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.ShootingRange;

/// <summary>
/// <c>--rangecheck --world fixture --chunks fixture:flat --at 2599950,1200500</c> (#2407, stage 2): the layout of all 2,883 real rows (lanes, facing,
/// firing points), scores at known offsets, every row's two ends built within a triangle and time budget with their numbers facing the shooters,
/// then placement on the fixture: a made-up range (raised platform and frames, one lane closed) across an edge between two tiles, found by walking north from the start
/// until the ground's tile changes (the target end 50 m south of it, the firing end 50 m north), is built once, each end by its own tile and each on a frame of its own (one end
/// a frame at most), on the world's ground rather than the table's, with collision. RESULT ok or FAILED.
/// With <c>--rangerays</c> it is <see cref="RangeRayCheck"/> instead: the sight lines of real ranges on the real tiles.
/// </summary>
public partial class RangeCheck : Node3D
{
    public static bool Requested() => CmdArgs.Has("--rangecheck");

    private const double TimeoutS = 90;

    private readonly IWorldGround _ground;
    private readonly WorldOrigin _origin;
    private readonly List<string> _faults = new();
    private readonly HashSet<GroundTile> _furnished = new();
    private ulong _startMs;
    private int _phase;
    private ShootingRangeRecord _made = null!;
    private RangePlacement? _placement;
    private double _edge, _e;   // the N of the tile edge the made-up range crosses, and the E of its middle

    /// <summary>The N (LV95) of the first change of tile walking north from the start, within 700 m (the fixture's two tiles lie one above the other); the start's own N when there is none (the check then fails).</summary>
    private double TileEdge(double e, double n)
    {
        var home = _ground.TileAt(_origin.ToWorld(e, n, 0));
        for (double d = 5; d <= 700; d += 5)
            if (_ground.TileAt(_origin.ToWorld(e, n + d, 0)) != home) return n + d - 2.5;
        return n;
    }

    public RangeCheck(IWorldGround ground, WorldOrigin origin)
    {
        _ground = ground;
        _origin = origin;
    }

    private void Log(string s) => GD.Print("[rangecheck] " + s);

    private void Expect(bool ok, string what)
    {
        Log($"{(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) _faults.Add(what);
    }

    public override void _Ready()
    {
        _startMs = Time.GetTicksMsec();
        Layouts();
        Scores();
        Builds();
        Walls();
        // the made-up range, before the tiles are furnished: the placement asks the source as each tile comes
        var (e0, n0) = SpawnPoint.ParseTarget();
        _edge = TileEdge(e0, n0);
        _e = e0;
        var a = ShootingPoint.FromLv95(e0 - 10, _edge - 50, 500);
        var b = ShootingPoint.FromLv95(e0 + 6, _edge - 50, 500);
        _made = new ShootingRangeRecord("{rangecheck-made}", a, b, 100, ShootingSide.Right,
            ShootingPoint.FromLv95(e0 - 10, _edge + 50, 503), ShootingPoint.FromLv95(e0 + 6, _edge + 50, 503), "{rangecheck-made}", ShootingConfidence.Mapped, "", "", FiringLift: 0.6, TargetLift: 0.5, Blocked: "2", Flag: 1);
        RangePlacement.Source = (p, r) => ShootingRanges.Near(p, r).Concat(
            ShootingRanges.Distance(p, _made.TargetA, _made.TargetB) <= r || ShootingRanges.Distance(p, _made.FiringA!.Value, _made.FiringB!.Value) <= r ? [_made] : []).ToList();
        _ground.TileFurnished += OnFurnished;
        Position = _origin.ToWorld(e0, n0, 0);
        _ground.AddAnchor(this, collision: true);
    }

    public override void _ExitTree()
    {
        _ground.TileFurnished -= OnFurnished;
        _ground.RemoveAnchor(this);
    }

    private void OnFurnished(GroundTile tile, ChunkNode node, Interiors.DoorSpot[] doors) => _furnished.Add(tile);

    // ---- layouts ----------------------------------------------------------------------------------------------------------------

    private void Layouts()
    {
        var rows = ShootingRanges.List;
        Expect(rows.Count is >= 2800 and <= 3000, $"{rows.Count} rows");
        var lanesBy = new SortedDictionary<int, List<int>>();
        int bothSides = 0, inferred = 0, unresolved = 0, bad = 0, noLane = 0, noPad = 0, outside = 0, trimmed = 0, closed = 0, shared = 0;
        var rules = new SortedDictionary<FiringRule, int>();
        var sw = Stopwatch.StartNew();
        foreach (var r in rows)
        {
            var l = RangeLayout.Of(r);
            if (l.Lanes.Count == 0) noLane++;
            bool finite = l.Lanes.All(x => double.IsFinite(x.Target.X) && double.IsFinite(x.Target.Y) && (x.Firing is not { } f || double.IsFinite(f.Y) && double.IsFinite(f.Z)));
            if (!finite) bad++;
            if (r.FiringA == null)
            {
                unresolved++;
                if (l.Lanes.Any(x => x.Firing != null)) bad++;
                if (l.BothSides) bothSides++;
                if (l.Inferred) inferred++;
            }
            else
            {
                rules[l.Rule] = rules.GetValueOrDefault(l.Rule) + 1;
                if (!l.HasFiring) noPad++;
                var withPad = l.Lanes.Where(x => x.Firing != null).ToList();
                // the shooters lie on the facing side of their face, outside the facade by the setback: 2.7 m at least, where the real front stands nearer up to 15 m (the lines' ends differ by a little)
                if (withPad.Any(x => x.Firing!.Value.Z < 1 || x.Firing!.Value.Z > r.DistanceM - RangeLayout.SetbackM + 2.5 || x.Firing!.Value.Z < r.DistanceM - 17.5)) bad++;
                // a firing point is in front of the facade (within half a pitch of it), or packed inside it
                double f0 = Math.Min(l.FiringLine!.Value.A.X, l.FiringLine.Value.B.X), f1 = Math.Max(l.FiringLine.Value.A.X, l.FiringLine.Value.B.X);
                if (withPad.Any(x => x.Firing!.Value.X < f0 - l.PitchM / 2 - 1e-6 || x.Firing!.Value.X > f1 + l.PitchM / 2 + 1e-6)) outside++;
                if (l.Rule == FiringRule.Packed && withPad.Any(x => x.Firing!.Value.X < f0 - 1e-6 || x.Firing!.Value.X > f1 + 1e-6)) outside++;
                // lifts within the cap, and the closed and the left out are lanes there are
                if (l.FiringLiftM > ShootingRangeFormat.MaxLiftM + 1e-9 || l.TargetLiftM > ShootingRangeFormat.MaxLiftM + 1e-9) bad++;
                if (l.Lanes.Any(x => !x.HasTarget && (x.Firing != null || x.Shootable)) || r.BlockedLanes.Concat(r.OmittedLanes).Any(n => n > l.Lanes.Count)) bad++;
                trimmed += l.Lanes.Count(x => x.Firing == null) > 0 && l.Rule != FiringRule.Fewer ? 1 : 0;
                closed += l.Lanes.Count(x => x.Firing != null && !x.Shootable);
                shared += l.Lanes.Count(x => x.Shared);
                if (l.Lanes.Any(x => x.Shared && x.Firing == null)) bad++;
            }
            if (!lanesBy.TryGetValue(r.DistanceM, out var list)) lanesBy[r.DistanceM] = list = new List<int>();
            list.Add(l.Lanes.Count);
        }
        Expect(noLane == 0 && bad == 0, $"every row lays out ({noLane} with no lane, {bad} inconsistent) in {sw.ElapsedMilliseconds} ms");
        Expect(outside == 0 && noPad <= rows.Count(r => r.FiringA != null) / 30, $"firing points stand in front of the facade ({outside} rows off it; {noPad} resolved rows lost every firing point to a longer range's lanes, at most 3 %); rule by row: {string.Join(", ", rules.Select(kv => $"{kv.Key} {kv.Value}"))}; {trimmed} rows lost a lane to another range, {shared} lanes stand on a longer range's pad, {closed} lanes closed by the table");
        Expect(unresolved == rows.Count(r => r.FiringA == null), $"{unresolved} unresolved rows: no firing points; {inferred} face as a sibling does, {bothSides} on both sides");
        foreach (var (dist, list) in lanesBy.Where(kv => kv.Value.Count >= 5))
        {
            list.Sort();
            Log($"lanes at {dist} m: {list.Count} rows, min {list[0]}, median {list[list.Count / 2]}, max {list[^1]}");
        }
    }

    private void Scores()
    {
        var f = TargetFace.Of(TargetType.Rifle300);
        Expect(f.Score(0) == 10 && f.Score(0.0501) == 9 && f.Score(0.4999) == 1 && f.Score(0.5001) == 0, "300 m rifle face scores at the ring edges");
        Expect(f.Score(0.054, TargetFace.Calibre300) == 10 && f.Score(0.0561, TargetFace.Calibre300) == 9, "a hole touching the ring line scores the higher ring");
        var p = TargetFace.Of(TargetType.Pistol);
        Expect(p.Score(0.025) == 10 && p.Score(0.0251) == 9 && p.Score(0.125) == 6 && p.Score(0.1251) == 5 && p.Score(0.25) == 1 && p.Score(0.2501) == 0, "pistol face scores at the ring edges");
        Expect(Math.Abs(TargetFace.Of(TargetType.Rifle50).RingRadii[9] * 2 - 0.1544) < 1e-9, "50 m rifle face: 1 ring 154.4 mm");
    }

    // ---- the models ---------------------------------------------------------------------------------------------------------------

    private void Builds()
    {
        var material = RangeScenery.NewMaterial();
        var sw = Stopwatch.StartNew();
        double worstMs = 0, totalMs = 0;
        int overT = 0, overF = 0; double perLaneT = 0, perLaneF = 0; int maxTargets = 0, maxFiring = 0, builds = 0, mirrored = 0, noNumber = 0, bothFaced = 0;
        string worstRow = "";
        foreach (var r in ShootingRanges.List)
        {
            var l = RangeLayout.Of(r);
            var t0 = Stopwatch.StartNew();
            var targets = RangeScenery.Targets(l, l.TableGround, material);
            var firing = RangeScenery.Firing(l, l.TableGround, material);
            double ms = t0.Elapsed.TotalMilliseconds;
            totalMs += ms;
            builds++;
            if (ms > worstMs) (worstMs, worstRow) = (ms, $"{r.Id} ({r.DistanceM} m, {l.Lanes.Count} lanes)");
            maxTargets = Math.Max(maxTargets, targets.Triangles);
            maxFiring = Math.Max(maxFiring, firing.Triangles);
            perLaneT = Math.Max(perLaneT, (double)targets.Triangles / l.Lanes.Count);
            perLaneF = Math.Max(perLaneF, (double)firing.Triangles / l.Lanes.Count);
            if (targets.Triangles > 1000 * l.Lanes.Count + 500) overT++;
            if (firing.Triangles > 100 * l.Lanes.Count + 500) overF++;
            // numbers: one label per lane with a target, reading from +Z (front toward the shooters), a second turned half round on a two-sided frame
            var labels = targets.Root.GetChildren().OfType<Label3D>().ToList();
            int expected = l.Lanes.Count(x => x.HasTarget) * (l.BothSides ? 2 : 1);
            if (labels.Count != expected) noNumber++;
            foreach (var lb in labels)
            {
                bool front = lb.Transform.Basis.Z.Z > 0.99f;
                if (!front && !(l.BothSides && lb.Transform.Basis.Z.Z < -0.99f)) mirrored++;
            }
            if (l.BothSides) bothFaced++;
            foreach (var lb in firing.Root.GetChildren().OfType<Label3D>())
                if (lb.Transform.Basis.Z.Z < 0.99f) mirrored++;
            targets.Root.Free();
            firing.Root.Free();
        }
        Expect(mirrored == 0 && noNumber == 0, $"lane numbers read from the shooters' side on all {builds} rows ({noNumber} rows with the wrong label count, {mirrored} labels turned the wrong way)");
        Expect(overT == 0 && overF == 0, $"triangle budget (targets 1000 a lane + 500, firing 100 a lane + 500: steps and a flag): {overT} + {overF} rows over; largest end {maxTargets} / {maxFiring}, worst per lane {perLaneT:F0} / {perLaneF:F0}");
        Log($"all {builds} rows built in {sw.ElapsedMilliseconds} ms, mean {totalMs / builds:F2} ms a row, worst {worstMs:F1} ms ({worstRow}); {bothFaced} two-sided");
    }

    /// <summary>A mapped wall across open lanes is cut there and kept beside them, its neighbours' numbers untouched; a road and a wall elsewhere stay as they are.</summary>
    private void Walls()
    {
        RoadSegment Line(RoadClass c, params float[] points) => new() { Class = c, Points = points };
        var roads = new RoadTile
        {
            Id = new TileId(2600, 1200),
            Segments = [Line(RoadClass.Wall, -20, 1, 0, 20, 1, 0), Line(RoadClass.Road, -20, 1, 2, 20, 1, 2), Line(RoadClass.Wall, -2, 1, 3, 2, 1, 3), Line(RoadClass.Wall, 10, 1, -20, 10, 1, 20)],
        };
        Vector2[] lanes = [new(-5, -50), new(5, -50), new(6, 50), new(-6, 50)];
        UnitSport.Terrain.Stadiums.StadiumClip.CutWalls(roads, [lanes]);
        var s = roads.Segments;
        Expect(s.Count == 5 && Math.Abs(s[0].Points[3] + 5.5f) < 0.01f && Math.Abs(s[4].Points[0] - 5.5f) < 0.01f && s[4].Points[3] == 20 && s[4].Class == RoadClass.Wall
            && s[1].PointCount == 2 && s[1].Points[0] == -20 && s[2].Points[0] == s[2].Points[3] && s[3].Points[2] == -20, "a wall across the lanes is cut at their sides, one inside them goes, the rest stays");
        var rows = ShootingRanges.List.Where(r => r.ClearWalls).ToList();
        Expect(rows.Count > 0 && RangeClearing.WallZones.Count == rows.Count, $"{rows.Count} rows have walls cleared from their lanes");
    }

    // ---- placement -----------------------------------------------------------------------------------------------------------------

    public override void _Process(double delta)
    {
        if (_phase == 2) return;
        double t = (Time.GetTicksMsec() - _startMs) / 1000.0;
        var l = RangeLayout.Of(_made);
        var origin = _ground.Origin!;
        var tTile = _ground.TileAt(origin.Frame.FromEcef(l.TargetMiddle));
        var fTile = _ground.TileAt(origin.Frame.FromEcef(l.ToEcef(new RangePoint(0, 0, (l.FiringLine!.Value.A.Z + l.FiringLine.Value.B.Z) / 2))));
        bool ready = _furnished.Contains(tTile) && _furnished.Contains(fTile) && RangePlacement.Placed.Count(p => p.Row == _made.Id) >= 2;
        if (!ready)
        {
            if (t > TimeoutS) Fail($"the two tiles were never furnished and built in {TimeoutS} s (furnished {string.Join(", ", _furnished)}; the ends lie on {tTile} and {fTile}, the edge near N {_edge:F0}; ends built {RangePlacement.Placed.Count(p => p.Row == _made.Id)}, {(_placement ??= GetTree().Root.FindChild("RangeScenerys", true, false) as RangePlacement)?.Pending} waiting)");
            return;
        }
        if (_phase == 0) { _phase = 1; return; }   // a frame for the queued frees
        _phase = 2;
        Log($"the ends lie on tiles {tTile} and {fTile}");
        Expect(tTile != fTile, $"the made-up range is split over two tiles (the edge near N {_edge:F0})");
        var mine = RangePlacement.Placed.Where(p => p.Row == _made.Id).ToList();
        Expect(RangePlacement.Placed.GroupBy(p => p.Frame).All(g => g.Count() == 1), $"one end a frame at most ({RangePlacement.Placed.Count} ends over {RangePlacement.Placed.Select(p => p.Frame).Distinct().Count()} frames)");
        Expect(mine.Count == 2 && mine.Count(p => p.TargetEnd) == 1 && mine.Count(p => !p.TargetEnd) == 1, $"each end built exactly once ({mine.Count} builds)");
        Expect(mine.Single(p => p.TargetEnd).Tile == tTile && mine.Single(p => !p.TargetEnd).Tile == fTile, "each end on its own tile");
        var targets = GetTree().Root.FindChildren($"{_made.Id}-targets", "Node3D", true, false);
        var firing = GetTree().Root.FindChildren($"{_made.Id}-firing", "Node3D", true, false);
        Expect(targets.Count == 1 && firing.Count == 1, $"one node per end in the tree ({targets.Count} target, {firing.Count} firing)");
        foreach (var p in mine)
            Log($"{(p.TargetEnd ? "targets" : "firing")}: {p.Ms:F2} ms, {p.Triangles} triangles, ground off the table by up to {p.MaxHeightDiffM:F1} m, {p.LanesOnTable} queries on the table");
        Expect(mine.All(p => p.Ms < 25), $"an end builds in under 25 ms on the main thread, first of the session included ({mine.Max(p => p.Ms):F2} ms)");
        if (targets.Count == 1)
        {
            var root = (Node3D)targets[0];
            var mesh = root.GetNode<MeshInstance3D>("Structure");
            var box = mesh.GlobalTransform * mesh.GetAabb();
            var lane = l.Lanes[0];
            var at = origin.Frame.FromEcef(l.ToEcef(new RangePoint(lane.Target.X, 0, 0)));
            Expect(_ground.TryGetHeight(at, out float g), "the world's ground under the first lane's target");
            // the posts reach 0.4 m under the ground the world gives, not under the table's (500 m on a fixture at a few metres)
            Expect(Math.Abs(box.Position.Y - (g - 0.3f)) < 0.15f, $"parts stand on the world's ground: lowest point {box.Position.Y:F2} against ground {g:F2} - 0.3");
            var body = root.GetNodeOrNull<StaticBody3D>("Solid");
            Expect(body != null && body.CollisionLayer == World.TreeColliders.Layer && body.GetChildCount() >= 2 * l.Lanes.Count, $"solid parts have collision on the trees' layer ({body?.GetChildCount()} shapes)");
            Expect(root.GetChildren().OfType<Label3D>().Count() == l.Lanes.Count, "a number per lane");
        }
        if (firing.Count == 1)
        {
            var root = (Node3D)firing[0];
            Expect(root.GetNodeOrNull<StaticBody3D>("Solid") != null, "firing end has solid posts and tables");
            Expect(root.GetNodeOrNull<MeshInstance3D>("Flag") != null, "a flag on the firing end");
        }
        // trees: the seam clears the made-up range's line of fire and the butt
        var zone = RangeClearing.Of(_made);
        bool Cleared(double e, double n)
        {
            var id = TileId.FromLv95(e, n);
            var (x, z) = id.Local(e, n);
            return zone.Touches(id) && UnitSport.Terrain.Stadiums.StadiumClip.Inside(zone.Local(id).Select(q => new Vector2((float)q.X, (float)q.Z)).ToArray(), new Vector2((float)x, (float)z));
        }
        Expect(Cleared(_e - 2, _edge) && Cleared(_e - 2, _edge - 54) && !Cleared(_e - 2, _edge - 80) && !Cleared(_e + 30, _edge), "the clearing covers the line of fire and the butt, not the ground round it");
        Finish();
    }

    private void Fail(string why)
    {
        _faults.Add(why);
        Finish();
    }

    private void Finish()
    {
        GD.Print(_faults.Count == 0 ? "[rangecheck] RESULT: ok" : $"[rangecheck] RESULT: FAILED ({_faults.Count}): {string.Join("; ", _faults.Take(5))}");
        GetTree().Quit(_faults.Count == 0 ? 0 : 1);
    }
}
