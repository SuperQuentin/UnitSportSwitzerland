using System.Diagnostics;
using System.Globalization;
using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Info;
using UnitSport.Airports.Terminal;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Airports.People;

/// <summary>
/// <c>--airportpeople [outline.txt]</c> (#2609, <c>--world flat</c>): a terminal of one of the real outlines with its people, at the
/// fullest moments of a morning: a queue at the desks, at security, a lounge before boarding, a belt. Everybody shown has to stand on
/// open floor in a section that is drawn, the numbers must keep their caps, the same hours worked out again give the same crowd.
/// <c>--airportpeopleshots DIR</c>: pictures instead; <c>--airportpeopleperf</c>: what they add to a frame, in turns with and
/// without. Prints a RESULT line.
/// </summary>
public partial class TerminalPeopleCheck : Node3D
{
    public static bool Requested => CmdArgs.Has("--airportpeople") || CmdArgs.Has("--airportpeopleshots") || CmdArgs.Has("--airportpeopleperf");

    private sealed record Place(string Name, int Level, Vector2 At, float Radius, Func<CrowdPose, bool> Counts)
    {
        public int Most = -1, T;
        public Vector2 Middle;
        public Vector3 From, To;
    }

    private TerminalPlan _plan = null!;
    private TerminalBuilding _building = null!;
    private TerminalPeople _people = null!;
    private TerminalInfo? _info;
    private Camera3D _camera = null!;
    private DateTime _day;
    private int _failures;
    /// <summary>What the people took of the thread's own time a frame at the fullest of the places, ms: the middle frame, the 95 % and the worst.</summary>
    private (double Middle, double Most, double Worst) _hall;

    private static void Say(string s) => GD.Print("[airportpeople] " + s);
    private void Expect(bool ok, string what) { if (!ok) _failures++; Say($"{(ok ? "ok  " : "FAIL")} {what}"); }
    private async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    public override async void _Ready()
    {
        string what = CmdArgs.Value("--airportpeople", notFlag: true) ?? "tests/UnitSportSwitzerland.Tests/fixtures/airports/yxu.txt";
        var input = TerminalSamples.Read(ProjectSettings.GlobalizePath("res://" + what));
        if (TerminalPlanner.Plan(input, out string why) is not { } plan) { Expect(false, $"no plan: {why}"); Done(); return; }
        _plan = plan;
        AirportFlights.Create(this, server: false);
        string file = Path.GetFileNameWithoutExtension(what);
        string code = file.StartsWith("gva", StringComparison.Ordinal) ? "GVA" : file.StartsWith("zrh", StringComparison.Ordinal) ? "ZRH" : "YXU";
        var airport = AirportFlights.Airports.First(a => a.Iata == code);
        AirportFlights.SetSite(airport, code == "YXU" ? "America/Toronto" : "Europe/Zurich", AirportInfoCheck.FacilitiesOf(plan));
        var (shape, shell) = TerminalBuilding.Prepare(plan);
        _building = TerminalBuilding.Create(shape, shell);
        _building.Position = new Vector3(0, 0.03f, 0);
        AddChild(_building);
        AddChild(_camera = new Camera3D { Fov = 65, Far = 4000, Current = true });
        _camera.GlobalPosition = At3(0, (plan.Outline.Min + plan.Outline.Max) / 2, 2);
        _people = TerminalPeople.Create(_building, code, airport.Lon);
        // seven to nine in the morning, by the sun
        (_day, _) = CrowdPlan.When(AirportFlights.Now, airport.Lon);
        const int hour = 60 * CrowdFlight.Minute;
        _people.At = _day.AddMilliseconds(4 * hour + CrowdFlight.Minute);
        _building.AddChild(_people);
        for (int i = 0; i < 20000 && !_people.Ready; i++) await Frames(1);
        Expect(_people.Ready, $"the crowd is worked out: {_people.Crowd?.People.Length} people of two hours, still poses made");
        if (!_people.Ready) { Done(); return; }
        Expect(LuggageModel.Names.Length == CrowdPlan.Boards && LuggageModel.BoardOf(CrowdPlan.Boards - 1) == Enum.GetValues<LuggageKind>()[^1], "a name for each board of the crowd's");
        foreach (var carry in new[] { CrowdCarry.LoadedCart, CrowdCarry.Case }) Held(carry);
        string? shots = CmdArgs.Value("--airportpeopleshots", notFlag: true);
        if (shots != null)
        {
            // (its boards and signs too, #2608: the pictures are of the terminal as it is played)
            var language = code == "YXU" ? StreetLanguage.English : code == "GVA" ? StreetLanguage.French : StreetLanguage.German;
            _info = TerminalInfo.Create(plan, new InfoSetting(code, InfoWords.Languages(language), code == "YXU" ? AirportSignLook.YellowPanel : AirportSignLook.DarkPanel));
            _building.AddChild(_info);
        }
        var places = Places();
        if (CmdArgs.Value("--airportpeopleplaces", notFlag: true) is { } only) places.RemoveAll(p => !only.Split(',').Contains(p.Name));
        Scan(places, 4 * hour + 2 * CrowdFlight.Minute, 6 * hour - 2 * CrowdFlight.Minute);
        if (shots != null) await Shots(places, shots);
        else if (CmdArgs.Has("--airportpeopleperf")) await Measure(places);
        else await Check(places);
        if (CmdArgs.Value("--airportpeoplebuses", notFlag: true) is { } site) await Buses(site, _hall);
        Done();
    }

    private void Done()
    {
        Say($"RESULT: {(_failures == 0 ? "ok" : $"FAILED ({_failures})")}");
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }

    private Vector3 At3(int level, Vector2 p, float up) => _building.ToGlobal(new Vector3(p.X, _plan.Levels[level].Y + up, p.Y));

    // ---- the fullest moments ---------------------------------------------------------------------------------------------------------

    private List<Place> Places()
    {
        var p = _people.Places!;
        var l = new List<Place>();
        static bool Waits(CrowdPose c) => c.Act is CrowdAct.Queue or CrowdAct.Busy;
        foreach (var line in p.Lines.Where(l => l.Slots.Length > 0))
            if (line.Servers[0].Kind is ServerKind.Desk or ServerKind.Lane)
                l.Add(new Place(line.Servers[0].Kind == ServerKind.Desk ? "checkin" : "security", line.Level, line.Slots[Math.Min(3, line.Slots.Length - 1)].At, 8, Waits));
        // before security (#3224)
        foreach (var s in p.Kiosks) l.Add(new Place("machines", s.Level, s.At, 5, c => c.Act == CrowdAct.Busy));
        foreach (var t in p.Tickets) l.Add(new Place("tickets", t.Spots[0].Level, t.Spots[0].At, 2, c => c.Act is CrowdAct.Busy or CrowdAct.Stand));
        foreach (var seats in p.LandSeats.Values) foreach (var s in seats) l.Add(new Place("seats", s.Level, s.At, 6, c => c.Act == CrowdAct.Sit));
        // the rooms of the top floor, and the stands for trolleys before security (#3228)
        var rooms = p.LandVisits.Concat(p.MidVisits).Concat(p.Gates.SelectMany(g => g.Visits)).Concat(p.Cabins.SelectMany(c => c.Visits)).DistinctBy(v => v.Zone).ToList();
        int top = rooms.Count > 0 ? rooms.Max(v => v.Spots[0].Level) : 0;
        if (top > 0) foreach (var v in rooms.Where(v => v.Spots[0].Level == top)) l.Add(new Place("upstairs", top, v.Spots[0].At, 6, c => c.Act is CrowdAct.Busy or CrowdAct.Sit or CrowdAct.Stand));
        foreach (var s in p.Trolleys.Where(s => _plan.Zones[p.Walk.ZoneIn(s.Level, s.At)].Access == Access.Landside)) l.Add(new Place("trolleys", s.Level, s.At, 2, c => c.Act == CrowdAct.Busy));
        // who waits for those who land (#3251), and the first way out of customs
        if (p.Landed is { } landed && p.Meetings.Length > 0) l.Add(new Place("arrivals", landed.Level, p.Meetings[0].At.At, 7, c => c.Act == CrowdAct.Stand));
        // and who stands longest there with a trolley (#3255), at that moment
        var met = (Long: 0, T: 0, At: Vector2.Zero);
        if (p.Landed is { } out1)
            foreach (var k in _people.Crowd!.People.Where(q => q.Role == CrowdRole.Arrives).Select(q => q.Track.Keys))
                for (int i = 0; i + 1 < k.Length; i++)
                    if (k[i].Act == CrowdAct.Stand && k[i].Carry == CrowdCarry.LoadedCart && k[i + 1].T - k[i].T is var stood && stood > met.Long && new Vector2(k[i].X, k[i].Z) is var there
                        && p.Meetings.Any(m => m.At.Level == out1.Level && m.Trolleys.Any(t => t.At.DistanceTo(there) < 0.05f)) && Math.Abs(k[i].Y - _plan.Levels[out1.Level].Y) < 0.5f)
                        met = (stood, (k[i].T + k[i + 1].T) / 2, there);
        if (met.Long > 0) l.Add(new Place("met", p.Landed!.Level, met.At, 3, _ => false) { T = met.T, Middle = met.At, Most = 1 });
        foreach (var g in p.Gates.Where(g => g.Waits.Length > 0))
            l.Add(new Place("gate", g.Waits[0].Level, g.Waits[Math.Min(6, g.Waits.Length - 1)].At, 12, c => c.Act is CrowdAct.Sit or CrowdAct.Queue));
        // (a table of flights, seen over the heads in front of it)
        foreach (var b in _plan.Of(AnchorKind.Board))
            if (_info != null && InfoBoard.Of(b.Ref).Table != null && p.Walk.Free(b.Level, b.Frame.Out(new Vector2(0, 9.5f))))
                l.Add(new Place("board", b.Level, b.Frame.Out(new Vector2(0, 5)), 5, _ => true) { From = Above(b, 9.5f, 2.2f), To = Above(b, 0, b.Y - 0.5f) });
        // the room for prayer (#3296): nobody of the crowd is in it, seen from its door
        foreach (var z in _plan.Zones.Where(z => _info != null && z.Kind == ZoneKind.Prayer && z.Room is { W: >= 4.5f, D: >= 4 }).Take(1))
            l.Add(new Place("prayer", z.Level, z.Frame.Origin, 0.1f, _ => false) { Middle = z.Frame.Origin, T = 5 * 60 * CrowdFlight.Minute, From = At3(z.Level, z.Frame.Out(new Vector2(z.Room!.Value.X1 - 0.6f, z.Room.Value.Z1 - 0.5f)), 1.75f), To = At3(z.Level, z.Frame.Out(new Vector2(-1, -1)), 0.5f) });
        foreach (var b in p.Belts) l.Add(new Place("belt", b.Anchor.Level, b.Anchor.At, 12, c => c.Act is CrowdAct.Stand or CrowdAct.Busy));
        return l;
    }

    private Vector3 Above(TerminalAnchor b, float ahead, float up) => At3(b.Level, b.Frame.Out(new Vector2(0, ahead)), up);

    private void Scan(List<Place> all, int from, int to)
    {
        var people = _people.Crowd!.People.Where(p => p.Role != CrowdRole.Staff).ToList();
        for (int t = from; t < to; t += 2 * CrowdFlight.Minute)
        {
            var now = new List<CrowdPose>();
            foreach (var p in people) { int h = 0; if (p.Track.At(t, ref h, out var c)) now.Add(c); }
            var bags = new List<Vector3>();
            foreach (var b in _people.Crowd!.Props) { int h = 0; if (b.Kind == CrowdPropKind.Case && b.Track.At(t, ref h, out var c)) bags.Add(c.At); }
            foreach (var place in all)
            {
                float y = _plan.Levels[place.Level].Y;
                int n = 0;
                var sum = Vector2.Zero;
                foreach (var c in now)
                    if (place.Counts(c) && Math.Abs(c.At.Y - y) < 1 && new Vector2(c.At.X, c.At.Z) is var at && at.DistanceTo(place.At) < place.Radius) { n++; sum += at; }
                var middle = n > 0 ? sum / n : place.At;
                // (a belt with its bags on it)
                if (place.Name == "belt" && n > 0) n += 3 * bags.Count(b => Math.Abs(b.Y - y) < 1.5f && new Vector2(b.X, b.Z).DistanceTo(place.At) < place.Radius);
                if (n > place.Most) (place.Most, place.T, place.Middle) = (n, t, place.Name == "belt" ? place.At : middle);
            }
        }
        // the fullest of each kind
        foreach (var kind in all.GroupBy(p => p.Name).ToList())
        {
            var best = kind.MaxBy(p => p.Most)!;
            all.RemoveAll(p => p.Name == kind.Key && !ReferenceEquals(p, best));   // (two gates can share their seats: equal as records)
            Say($"     {best.Name}: {best.Most} people (a bag on a belt counts three) at {_day.AddMilliseconds(best.T):HH:mm} UTC");
        }
    }

    /// <summary>A place to look from: open floor a few metres off with nothing between, seen over the heads.</summary>
    private async Task View(Place p, float far, float eye)
    {
        _people.At = _day.AddMilliseconds(p.T);
        var walk = _people.Places!.Walk;
        _camera.GlobalPosition = At3(p.Level, p.Middle, eye);
        for (int i = 0; i < 4000 && !_building.Ready(_building.ToLocal(_camera.GlobalPosition), 60); i++) await Frames(1);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        var space = GetWorld3D().DirectSpaceState;
        var to = At3(p.Level, p.Middle, 0.9f);
        var seen = (p.From, p.To);
        float best = -1;
        var heads = new List<Vector2>();
        foreach (var who in _people.Crowd!.People) { int h = 0; if (who.Track.At(p.T + 3000, ref h, out var c) && Math.Abs(c.At.Y - to.Y) < 2) heads.Add(new Vector2(c.At.X, c.At.Z)); }
        for (float d = far; d > 3 && best < 0; d -= 1)
            for (int k = 0; k < 24; k++)
            {
                var at = p.Middle + Vector2.Right.Rotated(k * MathF.Tau / 24) * d;
                if (!walk.Free(p.Level, at) || heads.Exists(h => h.DistanceTo(at) < 1.4f)) continue;
                var from = At3(p.Level, at, eye);
                if (space.IntersectRay(PhysicsRayQueryParameters3D.Create(from, to with { Y = from.Y - 0.5f })).Count > 0) continue;
                // the light and the depth of a hall behind them
                float room = 80;
                for (int side = -2; side <= 2; side++)
                {
                    var way = ((to - from) with { Y = 0 }).Normalized().Rotated(Vector3.Up, side * 0.3f);
                    var behind = space.IntersectRay(PhysicsRayQueryParameters3D.Create(from, from + way * 60));
                    if (behind.Count > 0) room = Math.Min(room, from.DistanceTo(behind["position"].AsVector3()) * (side == 0 ? 1 : 2));
                }
                if (room > best) (best, p.From, p.To) = (room, from, to);
            }
        if (p.Name is "board" or "prayer") (p.From, p.To) = seen;
        else if (best < 0) (p.From, p.To) = (At3(p.Level, p.Middle, eye + 2), to);
        _camera.LookAtFromPosition(p.From, p.To);
        for (int i = 0; i < 4000 && !_building.Ready(_building.ToLocal(p.From), 90); i++) await Frames(1);
    }

    /// <summary>The floor the crowd's plan keeps for what somebody holds, against the models as they are held.</summary>
    private void Held(CrowdCarry carry)
    {
        bool cart = carry == CrowdCarry.LoadedCart;
        var f = new SkinnedFigure();
        f.Show(StreetPeople.Unbagged(StreetPeople.Adult(3)).Look with { Grip = cart ? GripId.Cart : GripId.Case });
        var box = HumanMeshBuilder.PoseLuggage(f, 0, 0, cart) * LuggageModel.Mesh(cart ? LuggageKind.Cart : LuggageKind.Case).GetAabb();
        f.Free();
        // (a figure looks along -Z, its right is +X)
        var its = new Rect2(box.Position.X, -box.End.Z, box.Size.X, box.Size.Z);
        Expect(CrowdStand.Held(carry) is { } kept && kept.Grow(0.03f).Encloses(its), string.Create(CultureInfo.InvariantCulture, $"{carry}: held within the floor kept for it: {its} in {CrowdStand.Held(carry)}"));
    }

    /// <summary>The clock of the crowd let run from a place's moment, for so many seconds of it.</summary>
    private async Task Run(Place p, double seconds, Action? each = null)
    {
        double from = GameClock.Now;
        while (GameClock.Now - from < seconds)
        {
            _people.At = _day.AddMilliseconds(p.T).AddSeconds(GameClock.Now - from);
            if (_info != null) _info.At = _people.At;
            await Frames(1);
            each?.Invoke();
        }
    }

    // ---- what is checked ---------------------------------------------------------------------------------------------------------------

    private async Task Check(List<Place> places)
    {
        foreach (var p in places)
        {
            await View(p, 9, 2.1f);
            await Run(p, 3);
            int most = 0, figures = 0, things = 0, bad = 0;
            var strays = new Dictionary<string, int>();
            var cost = new StepCost();
            await Run(p, 6, () =>
            {
                (most, figures, things) = (Math.Max(most, _people.People), Math.Max(figures, _people.Skinned), Math.Max(things, _people.Things));
                if (_people.Astray() is > 0 and var n) { bad += n; strays[_people.AstrayWho] = strays.GetValueOrDefault(_people.AstrayWho) + 1; }
                cost.Add(_people.StepMs, _people.OwnMs, _people.Parts, _people.Drawing);
            });
            var own = cost.Own;
            _hall = (Math.Max(_hall.Middle, own.Middle), Math.Max(_hall.Most, own.Most), Math.Max(_hall.Worst, own.Worst));
            Expect(most > 0 && most <= TerminalPeople.Cap && figures > 0 && figures <= 24 && bad == 0,
                string.Create(CultureInfo.InvariantCulture, $"{p.Name}: {most} shown, {figures} figures, {things} bags and trays, {bad} astray"));
            foreach (var (who, times) in strays.OrderByDescending(s => s.Value).Take(4)) Say($"     astray for {times} frames: {who}");
            Judge(p.Name, cost);
        }
        // the same hours again, from nothing
        ulong first = _people.Crowd!.Fingerprint();
        var again = TerminalPeople.Create(_building, _people.Code, _people.Longitude);
        again.At = _day.AddMilliseconds(places[0].T);
        _people.QueueFree();
        _building.AddChild(again);
        for (int i = 0; i < 20000 && !again.Ready; i++) await Frames(1);
        Expect(again.Ready && again.Crowd!.Fingerprint() == first, $"the same crowd worked out again: {first:x16}");
        _people = again;
    }

    // ---- pictures and cost ---------------------------------------------------------------------------------------------------------------

    private async Task Shots(List<Place> places, string dir)
    {
        Directory.CreateDirectory(dir);
        foreach (var p in places)
            foreach (var (name, far, eye) in new[] { ("", 9f, 2.3f), ("-near", 4.5f, 1.65f) })
            {
                // (a belt from higher up: its bags over the heads of who waits)
                await View(p, far, p.Name == "belt" ? eye + 1.5f : eye);
                await Run(p, 3);
                // (the boards in sight get their words one at a time)
                for (int i = 0; i < 1200 && _info!.Waits(_camera.GlobalPosition, TerminalInfo.FreshM); i++) await Run(p, 0.05);
                await Run(p, 1);
                GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, $"{_plan.Key}-{p.Name}{name}.png"));
                Say($"{p.Name}{name}: {_people.People} people, {_people.Skinned} figures, {_people.Things} bags");
            }
    }

    private async Task Measure(List<Place> places)
    {
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
        var view = GetViewport().GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(view, true);
        var clock = Stopwatch.StartNew();
        double worst = 0;
        foreach (var p in places)
        {
            await View(p, 9, 2.1f);
            await Run(p, 3);
            var (cpu, gpu) = (new List<double>(), new List<double>());
            double draws = 0, step = 0;
            int steps = 0, people = 0, figures = 0;
            double started = GameClock.Now;
            _people.WorstMs = 0;
            async Task<(double, double, double)> Turn(bool on)
            {
                _people.Visible = on;
                _people.ProcessMode = on ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
                await Frames(4);
                var (f, g) = (new List<double>(), new List<double>());
                for (int i = 0; i < 24; i++)
                {
                    _people.At = _day.AddMilliseconds(p.T).AddSeconds(GameClock.Now - started);
                    clock.Restart();
                    await Frames(1);
                    f.Add(clock.Elapsed.TotalMilliseconds);
                    g.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(view));
                    if (on) { step += _people.StepMs; steps++; people = Math.Max(people, _people.People); figures = Math.Max(figures, _people.Skinned); }
                }
                f.Sort(); g.Sort();
                return (f[12], g[12], Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame));
            }
            for (int k = 0; k < 16; k++)
            {
                var a = await Turn(true);
                var b = await Turn(false);
                cpu.Add(a.Item1 - b.Item1); gpu.Add(a.Item2 - b.Item2); draws = a.Item3 - b.Item3;
            }
            _people.Visible = true;
            _people.ProcessMode = ProcessModeEnum.Inherit;
            cpu.Sort(); gpu.Sort();
            worst = Math.Max(worst, cpu[8]);
            Say(string.Create(CultureInfo.InvariantCulture, $"{p.Name,-10} {people} people, {figures} figures: frame {cpu[8]:+0.00;-0.00} ms, GPU {gpu[8]:+0.00;-0.00} ms, {draws:+0;-0} draws; own step {step / Math.Max(1, steps):F2} ms, {_people.WorstMs:F2} at worst"));
        }
        Expect(worst < 3, string.Create(CultureInfo.InvariantCulture, $"the people add at most {worst:F2} ms a frame ({GameSettings.Current.EffectiveDetail})"));
    }
}
