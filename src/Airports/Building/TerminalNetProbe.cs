using System.Globalization;
using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// <c>--terminalnet A|B|SOLO</c> with <c>--chunks fixture:airport</c> (#2579; online driven by <c>tools/terminalnetcheck.sh</c>):
/// the test world's terminal as players meet it.
/// <list type="bullet">
/// <item>every role: the terminal stands, the data's own solid is gone, its ground is level under its floor;</item>
/// <item>A (and SOLO) walks from the kerb to a gate and from the gate back to the kerb, on its own feet;</item>
/// <item>B stands in the first hall and watches: A's body and the server's bot, each inside the walls, on a floor.</item>
/// <item>LOOK (windowed, offline, <c>--terminalshots DIR</c>): out through the glass from the halls and in from the apron, a
/// picture of each and what the terminal costs there, then a landing roll past it.</item>
/// </list>
/// </summary>
public partial class TerminalNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--terminalnet");

    public TerminalNetProbe(ItemController items) : base(items, "terminalnet", "TN") { }
    public TerminalNetProbe() : this(null!) { }

    /// <summary>Offline there is no server to join.</summary>
    private bool Solo => _role is "SOLO" or "LOOK";

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (Solo ? !await OnFoot() : !await Joined(150)) { if (Solo) Expect(false, "a player on the ground"); await Finish(0); return; }
        bool known = await Until(() => AirportTerminals.Known.Count > 0, 60);
        Expect(known, "the airport's network has a terminal");
        if (!known) { await Finish(0); return; }
        var place = AirportTerminals.Known[0];
        // to the street by the kerb: the terminal is planned as somebody comes near
        var kerb = place.Input.Kerb ?? new Vector2(0, place.Outline.Min.Y - 12);
        var origin = Me!.Origin!;
        Me.DebugLaunch(origin.ToWorld(GlobalPos.FromEcef(place.Frame.ToEcef(kerb.X, 3, kerb.Y))), Vector3.Zero);
        TerminalBuilding? building = null;
        bool stands = await Until(() => AirportTerminals.Instance?.Standing.TryGetValue(place.Key, out building) == true, 120);
        Expect(stands, $"{place.Key} stands");
        if (!stands) { await Finish(0); return; }
        await Until(() => Me is { } me && me.IsOnFloor(), 20);
        var trip = await Task.Run(() => AirportTerminals.TripToGate(building!.Shape.Plan, kerb, 1));
        Expect(trip != null, "the plan has a way from the kerb to a gate and back");
        if (trip != null)
        {
            await Ground(building!, trip.In[^1]);
            if (_role == "LOOK") await Look(building!);
            else if (_role == "B") await Watch(place, building!, trip); else await Walk(building!, trip);
        }
        await Finish(3);
    }

    /// <summary>A course starts in the free camera: on foot, by the key.</summary>
    private async Task<bool> OnFoot()
    {
        for (int i = 0; i < 30; i++)
        {
            if (await Until(() => Me is { } me && me.IsOnFloor(), 4)) return true;
            if (Me != null) continue;
            Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = true });
            Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = false });
        }
        return false;
    }

    /// <summary>The old solid is gone and the ground is just under the floor, in the leaves as they stand now.</summary>
    private async Task Ground(TerminalBuilding building, Vector3 middle)
    {
        float high = float.NaN;
        // (the leaf is made again after the terminal came)
        bool level = await Until(() => Me?.Terrain is { } t && t.TryGetHeight(building.ToGlobal(new Vector3(middle.X, 0, middle.Z)), out float h)
            && Math.Abs(high = building.ToLocal(building.ToGlobal(new Vector3(middle.X, 0, middle.Z)) with { Y = h }).Y) < 0.2f, 30);
        Expect(level, string.Create(CultureInfo.InvariantCulture, $"the ground is level under the floor ({high:F2} m from it)"));
        // a ray down from over the roof meets the terminal's roof or its floor, never the block that stood there
        bool gone = await Until(() =>
        {
            var from = building.ToGlobal(new Vector3(middle.X, 60, middle.Z));
            var q = PhysicsRayQueryParameters3D.Create(from, building.ToGlobal(new Vector3(middle.X, -1, middle.Z)));
            var hit = Me!.Space.IntersectRay(q);
            return hit.Count > 0 && hit["collider"].AsGodotObject() is Node n && (building.IsAncestorOf(n));
        }, 20);
        Expect(gone, "the data's own building is gone from the terminal's place");
    }

    /// <summary>Out of the glass and in through it, with what stands on the apron, and what the terminal adds to a frame.</summary>
    private async Task Look(TerminalBuilding building)
    {
        string dir = CmdArgs.Value("--terminalshots", notFlag: true) ?? "test_output/terminals";
        Directory.CreateDirectory(dir);
        var plan = building.Shape.Plan;
        var views = new List<(string Name, Vector3 From, Vector3 To)>();
        Vector3 P(int level, Vector2 at, float up) => new(at.X, plan.Levels[level].Y + up, at.Y);
        // the glass nearest to the runway's side of a zone, from a few metres in
        void Out(string name, ZoneKind kind)
        {
            var apron = plan.Doors[plan.Gates[plan.Gates.Count / 2].Door].Out;
            var best = building.Shape.Walls.Where(w => w.Wall.Other == TerminalWall.Outside && plan.Zones[w.Wall.Zone].Kind == kind && w.Wall.Out.Dot(apron) > 0.8f)
                .OrderByDescending(w => w.Wall.Length).FirstOrDefault();
            if (best == null) { GD.Print($"{Log} no {kind} looks at the apron"); return; }
            views.Add((name, P(best.Wall.Level, best.Middle - best.Wall.Out * 5, 1.7f), P(best.Wall.Level, best.Middle + best.Wall.Out * 60, 0.5f)));
        }
        foreach (int i in new[] { plan.Gates.Count / 2, 0 })
        {
            var d = plan.Doors[plan.Gates[i].Door];
            views.Add(($"gate{plan.Gates[i].Ref}", P(d.Level, d.At - d.Out * 7 + d.Out.Orthogonal() * 5, 1.7f), P(d.Level, d.At + d.Out * 45, 0.5f)));
        }
        Out("observation", ZoneKind.Observation);
        Out("lounge", ZoneKind.Lounge);
        var g = plan.Doors[plan.Gates[plan.Gates.Count / 2].Door];
        views.Add(("apron_near", P(0, g.At + g.Out * 45 + g.Out.Orthogonal() * 30, 1.7f), P(0, g.At, 4)));
        views.Add(("apron_far", P(0, g.At + g.Out * 130 + g.Out.Orthogonal() * 60, 12), P(0, g.At, 4)));
        views.Add(("kerb", P(0, plan.Doors.First(d => d.Kind == DoorKind.Entrance) is var e ? e.At + e.Out * 40 + e.Out.Orthogonal() * 20 : default, 4), P(0, plan.Doors.First(d => d.Kind == DoorKind.Entrance).At, 4)));

        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
        var rid = GetViewport().GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(rid, true);
        var camera = new Camera3D { Fov = 70, Near = 0.1f, Far = 60000 };
        AddChild(camera);
        camera.MakeCurrent();
        building.Eyes = l => l.Add(camera.GlobalPosition);
        await Seconds(20);   // the aircraft at the stands
        foreach (var (name, from, to) in views)
        {
            camera.LookAtFromPosition(building.ToGlobal(from), building.ToGlobal(to));
            await Until(() => building.Ready(from, 160), 60);
            await Seconds(2);
            GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, $"{name}.png"));
            var with = await Sample(rid, 200);
            building.Visible = false;
            var without = await Sample(rid, 120);
            building.Visible = true;
            GD.Print(string.Create(CultureInfo.InvariantCulture, $"{Log} {name,-12} median {with.Median:F2} ms ({without.Median:F2} without it), 99 % {with.High:F2} ({without.High:F2}), GPU {with.Gpu:F2} ({without.Gpu:F2}), {with.Draws:F0} draws ({without.Draws:F0}), {with.Triangles / 1000:F0}k triangles ({without.Triangles / 1000:F0}k)"));
        }
        // a landing roll past the glass: 70 m/s, 90 m out, 3 m up
        building.WorstPiece = 0;
        var ms = new List<double>();
        var side = g.Out.Orthogonal();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (float s = -900; s < 900;)
        {
            clock.Restart();
            var at = building.ToGlobal(P(0, g.At + g.Out * 90 + side * s, 3));
            camera.LookAtFromPosition(at, at + building.GlobalBasis * new Vector3(side.X, 0, side.Y));
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            double t = clock.Elapsed.TotalMilliseconds;
            ms.Add(t);
            s += (float)Math.Min(t / 1000, 0.1) * 70;
        }
        ms.Sort();
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"{Log} a landing roll past it: median {ms[ms.Count / 2]:F2} ms, 99 % {ms[ms.Count * 99 / 100]:F2}, worst {ms[^1]:F1}; the longest piece of a section {building.WorstPiece:F1} ms"));
    }

    private async Task<(double Median, double High, double Gpu, double Draws, double Triangles)> Sample(Rid view, int n)
    {
        for (int i = 0; i < 20; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var ms = new List<double>();
        double gpu = 0, draws = 0, triangles = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < n; i++)
        {
            clock.Restart();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            ms.Add(clock.Elapsed.TotalMilliseconds);
            gpu += RenderingServer.ViewportGetMeasuredRenderTimeGpu(view) / n;
            draws += Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame) / n;
            triangles += Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame) / n;
        }
        ms.Sort();
        return (ms[n / 2], ms[n * 99 / 100], gpu, draws, triangles);
    }

    private async Task Walk(TerminalBuilding building, AirportTerminals.GateTrip trip)
    {
        if (!Solo) await Heard("B", "watching", 120);
        Say("walking");
        foreach (var (name, points) in new[] { ($"the kerb to gate {trip.Gate}", trip.In), ($"gate {trip.Gate} to the kerb", trip.Out) })
        {
            Me!.DebugLaunch(building.ToGlobal(points[0]) + Vector3.Up * 0.3f, Vector3.Zero);
            await Until(() => building.Ready(building.ToLocal(Me!.GlobalPosition), 12) && Me.IsOnFloor(), 20);
            var route = new TerminalRoute(points);
            double from = GameClock.Now;
            Me.WalkControls = () => (building.Ready(building.ToLocal(Me.GlobalPosition), 12) ? route.Wish(building, Me.GlobalPosition, GameClock.Now) : Vector3.Zero, true);
            await Until(() => route.Done || route.Stuck, 400);
            Me.WalkControls = null;
            var at = building.ToLocal(Me.GlobalPosition);
            Expect(route.Done, string.Create(CultureInfo.InvariantCulture,
                $"walked from {name}: {route.Length:F0} m in {GameClock.Now - from:F0} s{(route.Done ? "" : $", stopped at {at.X:F1}, {at.Y:F1}, {at.Z:F1}, point {route.Leg} of {route.Points.Count}")}"));
            if (route.Done && name.StartsWith("the kerb", StringComparison.Ordinal)) { Say("at the gate"); await Seconds(4); }
        }
        Say("back");
    }

    private async Task Watch(TerminalPlace place, TerminalBuilding building, AirportTerminals.GateTrip trip)
    {
        // a few metres inside the entrance
        Me!.DebugLaunch(building.ToGlobal(trip.In[Math.Min(2, trip.In.Count - 1)]) + Vector3.Up * 0.3f, Vector3.Zero);
        await Until(() => Me is { } me && me.IsOnFloor(), 20);
        Expect(AirportTerminals.Instance!.At(Me.GlobalPosition) != null, "B stands inside");
        Say("watching");
        int inside = 0, badly = 0, bot = 0, botBadly = 0;
        bool atGate = false;
        var gate = trip.In[^1];
        await Until(() =>
        {
            foreach (var n in GetTree().GetNodesInGroup(FootPlayer.Group))
            {
                if (n is not FootPlayer p || p == Me || p.IsMultiplayerAuthority()) continue;
                var at = building.ToLocal(p.GlobalPosition);
                if (!place.Outline.Contains(new Vector2(at.X, at.Z))) continue;
                bool isBot = FootPlayer.NetId(p.Name) is long id && id < 0;
                // on some floor (or an escalator between two), drawn
                bool well = p.IsVisibleInTree() && !p.Indoors && at.Y > -0.4f && at.Y < building.Shape.Plan.Height;
                if (isBot) { bot++; if (!well) botBadly++; }
                else { inside++; if (!well) badly++; if (at.DistanceTo(gate) < 4) atGate = true; }
            }
            return _heard.Any(l => l.Contains("TN A back", StringComparison.Ordinal));
        }, 600);
        Expect(inside > 100 && badly == 0, $"B saw A inside the terminal ({inside} frames, {badly} of them hidden or off a floor)");
        Expect(atGate, "B saw A at the gate");
        if (CmdArgs.Has("--terminalbot"))
        {
            await Until(() => bot > 100 || AnyBotInside(place, building) && ++bot > 100, 240);
            Expect(bot > 100 && botBadly == 0, $"B saw the server's bot inside the terminal ({bot} frames, {botBadly} badly)");
        }
    }

    private bool AnyBotInside(TerminalPlace place, TerminalBuilding building) => GetTree().GetNodesInGroup(FootPlayer.Group).OfType<FootPlayer>()
        .Any(p => FootPlayer.NetId(p.Name) is long id && id < 0 && building.ToLocal(p.GlobalPosition) is var at && place.Outline.Contains(new Vector2(at.X, at.Z)));
}
