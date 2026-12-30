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
/// picture of each and what the terminal costs there, then a landing roll past it. With <c>--terminalspots NAME:LEVEL:X:Z:X:Z,…</c> only
/// pictures, each from one point of the plan to another.</item>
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
        var place = AirportTerminals.Known.FirstOrDefault(p => p.Key == CmdArgs.Value("--terminalof", notFlag: true)) ?? AirportTerminals.Known[0];
        // to the street by the kerb: the terminal is planned as somebody comes near
        var kerb = place.Input.Kerb ?? new Vector2(0, place.Outline.Min.Y - 12);
        var origin = Me!.Origin!;
        Me.DebugLaunch(origin.ToWorld(GlobalPos.FromEcef(place.Frame.ToEcef(kerb.X, 3, kerb.Y))), Vector3.Zero);
        TerminalBuilding? building = null;
        bool stands = await Until(() => AirportTerminals.Instance?.Standing.TryGetValue(place.Key, out building) == true, 120);
        Expect(stands, $"{place.Key} stands");
        if (!stands) { await Finish(0); return; }
        await Until(() => Me is { } me && me.IsOnFloor(), 20);
        // flights by the rules for this airport with no schedule: each client's own, the same, for its people (#2609)
        if (_role is "A" or "B" && Flights.AirportFlights.Book(place.Site.Code) == null)
            Flights.AirportFlights.SetSite(new Flights.AirportInfo(place.Site.Code, place.Site.Iata, place.Site.Name, place.Site.Name, "CH", place.Site.Origin.Lat, place.Site.Origin.Lon),
                "Europe/Zurich", Info.AirportInfoCheck.FacilitiesOf(building!.Shape.Plan));
        // the right way round: every door to a contact stand is where the airport's network has it
        float worst = 0;
        foreach (var g in building!.Shape.Plan.Gates.Where(g => g.Contact))
        {
            var want = place.Input.Stands.First(s => s.Ref == g.Stand).Door;
            var at = building.ToGlobal(AirportTerminals.At3(building.Shape.Plan, 0, building.Shape.Plan.Doors[g.Door].At));
            worst = Math.Max(worst, at.DistanceTo(origin.ToWorld(GlobalPos.FromEcef(place.Frame.ToEcef(want.X, 0, want.Y)))) - g.Displaced);
        }
        Expect(worst < 1, string.Create(CultureInfo.InvariantCulture, $"every gate is at its stand (the furthest {worst:F1} m off)"));
        var trip = await Task.Run(() => AirportTerminals.TripToGate(building!.Shape.Plan, building.Shape.Plan.Frame.In(kerb), 1));
        Expect(trip != null, "the plan has a way from the kerb to a gate and back");
        if (trip != null)
        {
            await Ground(building!, trip.In[^1]);
            if (_role == "LOOK") await Look(building!);
            else if (_role == "B") await Watch(place, building!, trip); else await Walk(building!, trip);
        }
        if (_role is "A" or "B")
            Expect(await Until(() => People.AirportPeople.Instance?.Standing.GetValueOrDefault(place.Key)?.Crowd is { People.Length: > 0 }, 60), "the terminal has its passengers and staff");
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
            var best = building.Shape.Walls.Where(w => w.Wall.Other < 0 && plan.Zones[w.Wall.Zone].Kind == kind && w.Wall.Out.Dot(apron) > 0.8f)
                .OrderByDescending(w => w.Wall.Length).FirstOrDefault();
            if (best == null) { GD.Print($"{Log} no {kind} looks at the apron"); return; }
            views.Add((name, P(best.Wall.Level, best.Middle - best.Wall.Out * 2.5f, 1.7f), P(best.Wall.Level, best.Middle + best.Wall.Out * 80, -3)));
        }
        foreach (int i in new[] { plan.Gates.Count / 2, 0 })
        {
            var d = plan.Doors[plan.Gates[i].Door];
            views.Add(($"gate{plan.Gates[i].Ref}", P(d.Level, d.At - d.Out * 7 + d.Out.Orthogonal() * 5, 1.7f), P(d.Level, d.At + d.Out * 45, 0.5f)));
        }
        Out("observation", ZoneKind.Observation);
        var desk = plan.Doors.First(d => d.Kind == DoorKind.Entrance);
        views.Add(("checkin", P(desk.Level, desk.At - desk.Out * 3, 1.7f), P(desk.Level, desk.At - desk.Out * 30 + desk.Out.Orthogonal() * 15, 1.5f)));
        var g = plan.Doors[plan.Gates[plan.Gates.Count / 2].Door];
        views.Add(("apron_near", P(0, g.At + g.Out * 45 + g.Out.Orthogonal() * 30, 1.7f), P(0, g.At, 4)));
        views.Add(("apron_far", P(0, g.At + g.Out * 130 + g.Out.Orthogonal() * 60, 12), P(0, g.At, 4)));
        views.Add(("kerb", P(0, plan.Doors.First(d => d.Kind == DoorKind.Entrance) is var e ? e.At + e.Out * 40 + e.Out.Orthogonal() * 20 : default, 4), P(0, plan.Doors.First(d => d.Kind == DoorKind.Entrance).At, 4)));

        // from anywhere in the plan (tools/TerminalPlans says where things are): NAME:LEVEL:X:Z:X:Z,... from one point to another, pictures only
        bool spots = CmdArgs.Value("--terminalspots", notFlag: true) is not null;
        if (spots)
        {
            views.Clear();
            foreach (string[] s in CmdArgs.Value("--terminalspots", notFlag: true)!.Split(',').Select(v => v.Split(':')))
            {
                float F(int i) => float.Parse(s[i], CultureInfo.InvariantCulture);
                views.Add((s[0], P((int)F(1), new Vector2(F(2), F(3)), 1.9f), P((int)F(1), new Vector2(F(4), F(5)), 1.4f)));
            }
        }
        if (CmdArgs.Value("--terminalviews", notFlag: true) is { } only) views.RemoveAll(v => !only.Split(',').Contains(v.Name));

        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
        var rid = GetViewport().GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(rid, true);
        var camera = new Camera3D { Fov = 70, Near = 0.1f, Far = 60000 };
        AddChild(camera);
        camera.MakeCurrent();
        foreach (var c in GetTree().Root.FindChildren("*", "CanvasLayer", true, false)) ((CanvasLayer)c).Visible = false;
        building.Eyes = l => l.Add(camera.GlobalPosition);
        await Seconds(20);   // the aircraft at the stands
        foreach (var (name, from, to) in views)
        {
            camera.LookAtFromPosition(building.ToGlobal(from), building.ToGlobal(to));
            await Until(() => building.Ready(from, 160), 60);
            await Seconds(2);
            GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, $"{name}.png"));
            if (spots) { GD.Print($"{Log} {name}"); continue; }
            GD.Print($"{Log} {name,-12} {await Compare(rid, building)}");
            // and without the sun's shadows
            var suns = GetTree().Root.FindChildren("*", nameof(DirectionalLight3D), true, false).Cast<DirectionalLight3D>().Where(l => l.ShadowEnabled).ToList();
            foreach (var l in suns) l.ShadowEnabled = false;
            if (suns.Count > 0) GD.Print($"{Log} {"",-5}no shadows {await Compare(rid, building)}");
            foreach (var l in suns) l.ShadowEnabled = true;
        }
        if (spots || CmdArgs.Value("--terminalviews", notFlag: true) != null) return;
        // a landing roll past the glass, twice: with it and without
        var side = g.Out.Orthogonal();
        for (int pass = 0; pass < 3; pass++)
        {
            // (the first pass only brings the ground in)
            building.Visible = pass < 2;
            building.WorstPiece = 0;
            var ms = new List<double>();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (float s = -900; s < 900;)
            {
                clock.Restart();
                var at = building.ToGlobal(P(0, g.At + g.Out * 110 + side * s, 3));
                camera.LookAtFromPosition(at, at + building.GlobalBasis * new Vector3(side.X, 0, side.Y));
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                double t = clock.Elapsed.TotalMilliseconds;
                ms.Add(t);
                s += (float)Math.Min(t / 1000, 0.1) * 70;
            }
            ms.Sort();
            if (pass > 0) GD.Print(string.Create(CultureInfo.InvariantCulture, $"{Log} a landing roll {(pass == 1 ? "past it" : "without it")}: median {ms[ms.Count / 2]:F2} ms, 99 % {ms[ms.Count * 99 / 100]:F2}, worst {ms[^1]:F1}; the longest piece of a section {building.WorstPiece:F1} ms"));
        }
        building.Visible = true;
    }

    /// <summary>A frame with the terminal and without it, in short turns: whatever else the machine does falls on both.</summary>
    private async Task<string> Compare(Rid view, TerminalBuilding building)
    {
        const int turns = 20, frames = 24;
        var ms = new[] { new List<double>(), new List<double>() };
        var gpu = new[] { new List<double>(), new List<double>() };
        var (draws, triangles) = (new double[2], new double[2]);
        // each turn against the one after it: a card changing its clock between two views falls out
        var (frameOf, gpuOf) = (new double[turns * 2], new double[turns * 2]);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int turn = 0; turn < turns * 2; turn++)
        {
            int k = turn % 2;
            building.Visible = k == 0;
            for (int i = 0; i < 6; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            for (int i = 0; i < frames; i++)
            {
                clock.Restart();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                ms[k].Add(clock.Elapsed.TotalMilliseconds);
                gpu[k].Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(view));
                draws[k] += Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame) / (turns * frames);
                triangles[k] += Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame) / (turns * frames);
            }
            frameOf[turn] = ms[k].TakeLast(frames).Order().ElementAt(frames / 2);
            gpuOf[turn] = gpu[k].TakeLast(frames).Order().ElementAt(frames / 2);
        }
        building.Visible = true;
        foreach (var l in ms.Concat(gpu)) l.Sort();
        double At(int k, int percent) => ms[k][ms[k].Count * percent / 100];
        double Added(double[] of) => Enumerable.Range(0, turns).Select(i => of[2 * i] - of[2 * i + 1]).Order().ElementAt(turns / 2);
        return string.Create(CultureInfo.InvariantCulture, $"median {At(0, 50):F2} ms ({At(1, 50):F2} without it), 99 % {At(0, 99):F1} ({At(1, 99):F1}), GPU {gpu[0][gpu[0].Count / 2]:F2} ({gpu[1][gpu[1].Count / 2]:F2}), turn by turn {Added(frameOf):+0.00;-0.00} ms and GPU {Added(gpuOf):+0.00;-0.00}, {draws[0]:F0} draws ({draws[1]:F0}), {triangles[0] / 1000:F0}k triangles ({triangles[1] / 1000:F0}k)");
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
            var at = building.ToLocal(Me.GlobalPosition);
            string why = "";
            if (!route.Done)
            {
                why = string.Create(CultureInfo.InvariantCulture, $", stopped at {at.Snapped(0.01f)}, point {route.Leg} of {route.Points.Count}: {string.Join(" ", route.Points.Skip(Math.Max(0, route.Leg - 2)).Take(4).Select(p => p.Snapped(0.01f)))}");
                for (int i = 0; i < Me.GetSlideCollisionCount(); i++)
                    if (Me.GetSlideCollision(i) is { } hit)
                        why += string.Create(CultureInfo.InvariantCulture, $"; against {(hit.GetCollider() as Node)?.Name} at {building.ToLocal(hit.GetPosition()).Snapped(0.01f)} facing {(building.GlobalBasis.Inverse() * hit.GetNormal()).Snapped(0.01f)}");
            }
            Me.WalkControls = null;
            Expect(route.Done, string.Create(CultureInfo.InvariantCulture, $"walked from {name}: {route.Length:F0} m in {GameClock.Now - from:F0} s{why}"));
            if (route.Done && name.StartsWith("the kerb", StringComparison.Ordinal)) { Say("at the gate"); await Seconds(4); await Sit(building); }
        }
        Say("back");
    }

    /// <summary>A sits down on a seat by the gate with E, B sees it (#3255), A walks off.</summary>
    private async Task Sit(TerminalBuilding building)
    {
        (TerminalBuilding Building, TerminalSeat Seat)? free = null;
        await Until(() => (free = AirportTerminals.FreeSeat(Me!, 40)) != null, 20);
        Expect(free != null, "a free seat by the gate");
        if (free is not var (_, seat)) { Say("sits nowhere"); return; }
        var plan = building.Shape.Plan;
        Me!.DebugLaunch(building.ToGlobal(AirportTerminals.At3(plan, seat.Level, seat.Stand)) + Vector3.Up * 0.2f, Vector3.Zero);
        await Until(() => Me.IsOnFloor() && Me.SitInReach() != null, 10);
        Expect(Me.SeatInteraction()?.Text == "Sit down", "the prompt at a seat says Sit down");
        Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.InteractMount, Pressed = true });
        Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.InteractMount, Pressed = false });
        Expect(await Until(() => Me.Sitting, 3), "E sits down on it");
        float off = AirportTerminals.Hip(building, seat).DistanceTo(Me.GlobalPosition + Vector3.Up * TerminalSeats.Height);
        Expect(off < 0.7f, string.Create(CultureInfo.InvariantCulture, $"on a seat of that bench ({off:F2} m from the one asked for)"));
        var ahead = building.GlobalBasis * new Vector3(MathF.Sin(seat.Yaw), 0, MathF.Cos(seat.Yaw));
        Expect((-Me.GlobalBasis.Z).Dot(ahead) > 0.98f, "facing as the seat does");
        await Picture(building, seat, ahead);
        Say("sits");
        if (!Solo) Expect(await Until(() => _heard.Any(l => l.Contains("TN B saw", StringComparison.Ordinal)), 60), "B looked at A on the seat");
        var way = ahead;
        Me.WalkControls = () => (Vector3.Zero, false);
        await Seconds(0.5);
        Expect(Me.Sitting, "still there while it does not walk");
        Me.WalkControls = () => (way, false);
        Expect(await Until(() => !Me.Sitting, 3), "walking off stands up");
        Me.WalkControls = null;
    }

    /// <summary>Who sits there among the crowd, from in front (windowed, <c>--terminalshots DIR</c>).</summary>
    private async Task Picture(TerminalBuilding building, TerminalSeat seat, Vector3 ahead)
    {
        if (CmdArgs.Value("--terminalshots", notFlag: true) is not { } dir || DisplayServer.GetName() == "headless") return;
        Directory.CreateDirectory(dir);
        var hip = AirportTerminals.Hip(building, seat);
        var was = GetViewport().GetCamera3D();
        var camera = new Camera3D { Fov = 60 };
        GetTree().Root.AddChild(camera);
        camera.LookAtFromPosition(hip + ahead * 2.6f + Vector3.Up * 1.1f + ahead.Cross(Vector3.Up) * 1.2f, hip + Vector3.Up * 0.2f);
        camera.MakeCurrent();
        await Seconds(6);
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, "seated.png"));
        was?.MakeCurrent();
        camera.QueueFree();
    }

    private async Task SawSit(TerminalBuilding building)
    {
        FootPlayer? other = null;
        bool Is(FootPlayer p) => p != Me && !p.IsMultiplayerAuthority() && FootPlayer.NetId(p.Name) is long id && id > 0 && p.PoseKind == FootPlayer.PoseSit;
        Expect(await Until(() => (other = GetTree().GetNodesInGroup(FootPlayer.Group).OfType<FootPlayer>().FirstOrDefault(Is)) != null, 15), "B sees A seated");
        if (other == null) { Say("saw nothing"); return; }
        var plan = building.Shape.Plan;
        await Until(() => AirportTerminals.SeatsOf(plan) != null, 20);
        // the pose is there before the copy has moved over from where A stood: it is looked at once it rests on a seat, and that must be soon
        Vector3 at = default;
        int level = 0;
        TerminalSeat? seat = null;
        float off = float.NaN;
        bool Rests()
        {
            at = building.ToLocal(other.GlobalPosition);
            level = AirportTerminals.LevelAt(plan, at.Y);
            seat = AirportTerminals.SeatsOf(plan)?.Nearest(level, new Vector2(at.X, at.Z), 2, _ => true);
            off = seat is { } s ? s.Hip.DistanceTo(new Vector2(at.X, at.Z)) : float.NaN;
            return off < 0.08f && Math.Abs(at.Y - plan.Levels[level].Y) < 0.05f;
        }
        Rests();
        float first = off;
        double from = GameClock.Now;
        bool rests = await Until(Rests, 2);
        Expect(rests, string.Create(CultureInfo.InvariantCulture, $"A's copy is on a seat, its feet on the floor ({off:F2} m off, y {at.Y - plan.Levels[level].Y:F2}; {first:F2} m at first, there after {GameClock.Now - from:F2} s)"));
        if (seat is not { } its) { Say("saw no seat"); return; }
        // B before it: another seat or none, never A's
        Me!.DebugLaunch(building.ToGlobal(AirportTerminals.At3(plan, its.Level, its.Stand)) + Vector3.Up * 0.2f, Vector3.Zero);
        await Until(() => Me.IsOnFloor(), 10);
        await Seconds(1);
        var offer = Me.SitInReach();
        Expect(offer == null || offer.Value.Hip.DistanceTo(AirportTerminals.Hip(building, its)) > 0.4f, "A's seat is not offered to B");
        Expect(People.AirportPeople.Instance?.Standing.GetValueOrDefault(plan.Key)?.Seated(at) != true, "nobody of the crowd sits on A");
        Say("saw");
    }

    private async Task Watch(TerminalPlace place, TerminalBuilding building, AirportTerminals.GateTrip trip)
    {
        // a few metres inside the entrance, beside the way A walks, where a body has room
        var (on, ahead) = (trip.In[Math.Min(3, trip.In.Count - 1)], trip.In[Math.Min(4, trip.In.Count - 1)]);
        var across = (ahead - on).Cross(Vector3.Up).Normalized();
        await Until(() => building.Ready(on, 12), 60);
        var room = new PhysicsShapeQueryParameters3D { Shape = new CylinderShape3D { Radius = 0.6f, Height = 1.6f } };
        var spot = new[] { 2f, -2f, 3f, -3f, 4f, -4f, 5f, -5f }.Select(by => on + across * by).Where(p => building.Shape.Plan.Outline.Contains(new Vector2(p.X, p.Z))).FirstOrDefault(p =>
        {
            room.Transform = new Transform3D(Basis.Identity, building.ToGlobal(p + Vector3.Up * 1.1f));
            return !trip.In.Concat(trip.Out).Any(w => w.DistanceTo(p) < 1.5f) && Me!.Space.IntersectShape(room, 1).Count == 0;
        }, on);
        Me!.DebugLaunch(building.ToGlobal(spot) + Vector3.Up * 0.3f, Vector3.Zero);
        await Until(() => Me is { } me && me.IsOnFloor(), 20);
        Expect(AirportTerminals.Instance!.At(Me.GlobalPosition) != null, "B stands inside");
        Say("watching");
        int inside = 0, badly = 0, bot = 0, botBadly = 0;
        bool atGate = false;
        var gate = trip.In[^1];
        bool Look()
        {
            foreach (var n in GetTree().GetNodesInGroup(FootPlayer.Group))
            {
                if (n is not FootPlayer p || p == Me || p.IsMultiplayerAuthority()) continue;
                var at = building.ToLocal(p.GlobalPosition);
                if (!building.Shape.Plan.Outline.Contains(new Vector2(at.X, at.Z))) continue;
                bool isBot = FootPlayer.NetId(p.Name) is long id && id < 0;
                // on some floor (or an escalator between two), drawn
                bool well = p.IsVisibleInTree() && !p.Indoors && at.Y > -0.4f && at.Y < building.Shape.Plan.Height;
                if (isBot) { bot++; if (!well) botBadly++; }
                else { inside++; if (!well) badly++; if (at.DistanceTo(gate) < 4) atGate = true; }
            }
            return _heard.Any(l => l.Contains("TN A back", StringComparison.Ordinal));
        }
        await Until(() => Look() || _heard.Any(l => l.Contains("TN A sits", StringComparison.Ordinal)), 600);
        if (_heard.Any(l => l.Contains("TN A sits", StringComparison.Ordinal) && !l.Contains("nowhere", StringComparison.Ordinal))) await SawSit(building);
        await Until(Look, 600);
        Expect(inside > 100 && badly == 0, $"B saw A inside the terminal ({inside} frames, {badly} of them hidden or off a floor)");
        Expect(atGate, "B saw A at the gate");
        if (CmdArgs.Has("--terminalbot"))
        {
            await Until(() => bot > 100 || AnyBotInside(place, building) && ++bot > 100, 240);
            Expect(bot > 100 && botBadly == 0, $"B saw the server's bot inside the terminal ({bot} frames, {botBadly} badly)");
        }
    }

    private bool AnyBotInside(TerminalPlace place, TerminalBuilding building) => GetTree().GetNodesInGroup(FootPlayer.Group).OfType<FootPlayer>()
        .Any(p => FootPlayer.NetId(p.Name) is long id && id < 0 && building.ToLocal(p.GlobalPosition) is var at && building.Shape.Plan.Outline.Contains(new Vector2(at.X, at.Z)));
}
