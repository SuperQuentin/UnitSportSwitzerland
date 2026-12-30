using System.Diagnostics;
using System.Globalization;
using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Airports.Info;

/// <summary>
/// <c>--airportinfo [outline.txt]</c> (#2608, <c>--world flat</c>): a terminal of one of the real outlines with its boards,
/// signs and speakers. Every text a day brings has to fit its board, every trip has to be found from the signs alone, a board
/// must not be drawn again when nothing changed, an announcement must sound with its caption. <c>--airportinfoshots DIR</c>:
/// pictures instead; <c>--airportinfoperf</c>: what boards and signs add to a frame, in turns with and without. Prints a RESULT line.
/// </summary>
public partial class AirportInfoCheck : Node3D
{
    public static bool Requested => CmdArgs.Has("--airportinfo") || CmdArgs.Has("--airportinfoshots") || CmdArgs.Has("--airportinfoperf");

    private TerminalPlan _plan = null!;
    private TerminalBuilding _building = null!;
    private TerminalInfo _info = null!;
    private AirportVoice _voice = null!;
    private Camera3D _camera = null!;
    private int _failures;

    private void Say(string s) => GD.Print("[airportinfo] " + s);
    private void Expect(bool ok, string what) { if (!ok) _failures++; Say($"{(ok ? "ok  " : "FAIL")} {what}"); }

    public override async void _Ready()
    {
        string what = CmdArgs.Value("--airportinfo", notFlag: true) ?? "tests/UnitSportSwitzerland.Tests/fixtures/airports/yxu.txt";
        var input = TerminalSamples.Read(ProjectSettings.GlobalizePath("res://" + what));
        if (TerminalPlanner.Plan(input, out string why) is not { } plan) { Expect(false, $"no plan: {why}"); Done(); return; }
        _plan = plan;
        AirportFlights.Create(this, server: false);
        // the outlines are three airports' (the check's own business: the game asks the place)
        string file = Path.GetFileNameWithoutExtension(what);
        var (code, language, look) = file.StartsWith("gva", StringComparison.Ordinal) ? ("GVA", StreetLanguage.French, AirportSignLook.DarkPanel)
            : file.StartsWith("zrh", StringComparison.Ordinal) ? ("ZRH", StreetLanguage.German, AirportSignLook.DarkPanel) : ("YXU", StreetLanguage.English, AirportSignLook.YellowPanel);
        AirportFlights.SetSite(AirportFlights.Airports.First(a => a.Iata == code), language == StreetLanguage.English ? "America/Toronto" : "Europe/Zurich", FacilitiesOf(plan));
        var (shape, shell) = TerminalBuilding.Prepare(plan);
        _building = TerminalBuilding.Create(shape, shell);
        _building.Position = new Vector3(0, 0.03f, 0);
        AddChild(_building);
        _info = TerminalInfo.Create(plan, new InfoSetting(code, InfoWords.Languages(language), look));
        _building.AddChild(_info);
        AddChild(_voice = new AirportVoice());
        AddChild(_camera = new Camera3D { Fov = 70, Far = 4000, Current = true });
        _camera.GlobalPosition = new Vector3(0, 2, 0);
        // (a worker works them out, below normal priority: by the wall clock, headless frames run ahead of it on a full machine)
        var wait = Stopwatch.StartNew();
        int frames = 0;
        for (; wait.Elapsed.TotalSeconds < 120 && !_info.Ready; frames++) await Frames(1);
        Expect(_info.Ready && _info.Ways != null, string.Create(CultureInfo.InvariantCulture, $"signs worked out in {wait.Elapsed.TotalSeconds:F1} s, {frames} frames"));
        if (_info.Ways == null) { Done(); return; }
        if (CmdArgs.Value("--airportinfoshots", notFlag: true) is { } dir) { await Shots(dir); Done(); return; }
        if (CmdArgs.Has("--airportinfoperf")) { await Measure(); Done(); return; }
        await Check();
        Done();
    }

    /// <summary>What an airport of this one terminal has, for a check's flights.</summary>
    public static AirportFacilities FacilitiesOf(TerminalPlan plan)
    {
        var place = InfoPlace.Of(plan);
        return new AirportFacilities(
            [.. plan.Gates.Select(g => new StandSpot(g.Stand, g.Seats > 200 ? StandSize.E : StandSize.C, g.Contact, plan.Key, [g.Ref]))],
            [.. plan.Gates.Select(g => new GateSpot(g.Ref, plan.Key, null, !g.Contact))], Math.Max(8, place.Desks), Math.Max(1, place.Belts), 3000);
    }

    private async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    private Vector3 At(int level, Vector2 p, float up) => _building.ToGlobal(new Vector3(p.X, _plan.Levels[level].Y + up, p.Y));

    /// <summary>A gate's number is on both sides of its panel, no other name is, and no back is drawn twice over itself (#3375).</summary>
    private void Backs()
    {
        var look = InfoLayout.Look.Of(_info.Setting.Look);
        var numbers = NameSigns.Of(_info.Ways!).Where(n => n.Gate).Select(n => n.Ref!).ToList();
        (int Front, int Back, float Twice) Of(string name, bool mark)
        {
            var m = new InfoMesh();
            // (no ceiling over it: no rods)
            InfoLayout.Name(m, Vector2.Zero, Vector2.Down, 0, 0, 3, name, "", mark, look);
            var (front, back) = (m.Facing(Vector3.Back), m.Facing(Vector3.Forward));
            return (front.Glyphs, back.Glyphs, Math.Abs(back.Solid - front.Solid));
        }
        var bad = numbers.Where(n => Of(n, true) is var s && (s.Front == 0 || s.Front != s.Back || s.Twice > 0.001f)).ToList();
        Expect(numbers.Count > 0 && bad.Count == 0, $"{numbers.Count} gates' numbers are on both sides of their panels {string.Join(", ", bad.Take(5))}");
        var (words, behind, twice) = Of("Exit", false);
        Expect(words > 0 && behind == 0 && twice < 0.001f, $"a name's back has no words: {words} letters before, {behind} behind");
    }

    private async Task Check()
    {
        var ways = _info.Ways!;
        int trips = 0, lost = 0;
        foreach (var (level, at, from) in ways.Starts())
            foreach (var t in ways.Targets.Where(t => WayPlan.Wanted(from, t, ways.LandAt(level, at)))) { trips++; if (!WayReader.Find(ways, level, at, t.Id).Found) lost++; }
        Expect(lost == 0, $"{trips} trips from the signs alone, {lost} lost");

        // a day of boards, set in letters
        var book = AirportFlights.Book(_info.Setting.Code)!;
        var now = AirportFlights.Now;
        int sheets = 0, letters = 0;
        for (int k = 0; k < 24; k++)
        {
            var when = now.AddMinutes(k * 61);
            foreach (var a in _plan.Of(AnchorKind.Board))
            {
                var sheet = InfoBoard.Of(_plan, a).Sheet(book, _info.Place, when, AirportFlights.Mode, _info.Setting.Languages);
                var m = new InfoMesh();
                InfoLayout.Sheet(m, new InfoMesh.Face(Vector3.Zero, Vector3.Right, Vector3.Up), a.W, TerminalFootprint.BoardHeight(a.W), sheet);
                sheets++;
                letters += sheet.Rows.Sum(r => r.Sum(c => c.Text.Length));
            }
            await Frames(1);
        }
        foreach (var (s, k) in InfoLayout.TooLong.Take(10)) Say(string.Create(CultureInfo.InvariantCulture, $"     too long: '{s}' ({k:F2})"));
        foreach (string c in _info.Panels.Crossing.Take(10)) Say($"     cuts into another: {c}");
        Expect(_info.Panels.Crossing.Count == 0, $"no panel cuts into another or into a board, {_info.Panels.Raised.Count} hang above another");
        Expect(InfoLayout.TooLong.Count == 0, $"every text fits: {sheets} boards of a day, {letters} letters, {ways.Signs.Count} signs");

        Backs();

        // in front of the most boards: drawn, then left alone
        var hall = _plan.Of(AnchorKind.Board).MaxBy(b => _plan.Of(AnchorKind.Board).Count(o => o.Level == b.Level && o.At.DistanceTo(b.At) < 40))!;
        _camera.GlobalPosition = At(hall.Level, hall.At + hall.Frame.AxisZ * 4, 1.7f);
        double from0 = GameClock.Now;
        while (GameClock.Now < from0 + 6) await Frames(1);
        int first = _info.Drawn;
        _info.WorstMs = 0;
        double sum = 0;
        int frames = 0;
        while (GameClock.Now < from0 + 26) { await Frames(1); sum += _info.StepMs; frames++; }
        Expect(first > 0, $"{first} boards drawn round the busiest one");
        int near = _plan.Of(AnchorKind.Board).Count(b => b.Level == hall.Level && b.At.DistanceTo(hall.At) < TerminalInfo.FreshM);
        // (a table of several pages turns them)
        Expect(_info.Drawn - first <= near * 3, $"{_info.Drawn - first} drawn again in 20 s of {near} near");
        Say(string.Create(CultureInfo.InvariantCulture, $"     main thread: {sum / Math.Max(1, frames):F3} ms a frame, {_info.WorstMs:F2} at worst"));

        // (with --airportvoice: a voice's folder, or the tones of tools/AirportVoice)
        if (AirportSounds.Bank is { } bank)
        {
            var bad = bank.Unreadable();
            Expect(bad.Count == 0, $"the voice '{bank.Table.Voice}': {bank.Table.Count} clips, {bad.Count} cannot be read {string.Join(", ", bad.Take(5))}");
        }

        // stand where the next announcement will be heard (a building without its part of the airport does not hear it)
        TerminalAnchor? SpeakerOf(InfoArea area) => _plan.Of(AnchorKind.Speaker).FirstOrDefault(s => _plan.Zones[s.Zone] is { IsHall: true } z
            && (area == InfoArea.Landside ? z.Access == Access.Landside : area == InfoArea.Reclaim ? z.Access == Access.Arrived : z.Access is Access.Airside or Access.International));
        var next = new Announcer(_info.Setting.Languages, _info.Place, AirportSounds.Table).Round(book, AirportFlights.Now, AirportFlights.Mode)
            .FirstOrDefault(a => a.Start > AirportFlights.Now.AddSeconds(3) && SpeakerOf(a.Area) != null);
        if (next == null) Say("     (nothing is announced here in the next minutes)");
        else
        {
            var speaker = SpeakerOf(next.Area)!;
            _camera.GlobalPosition = At(speaker.Level, speaker.At, 1.7f);
            Say($"     waiting for {next.Call} in {(next.Start - AirportFlights.Now).TotalSeconds:F0} s: {next.Lines[0].Text}");
            string said = "";
            double until = GameClock.Now + (next.Start - AirportFlights.Now).TotalSeconds + next.Seconds + 5;
            var heard = new HashSet<string>();
            while (GameClock.Now < until && heard.Count < next.Lines.Length)
            {
                _voice.Listen(_info, _camera.GlobalPosition);
                // (one before it may still be speaking)
                if (next.Lines.Any(l => l.Text == _voice.Caption)) heard.Add(said = _voice.Caption);
                await Frames(1);
            }
            Expect(_voice.On?.Id == next.Id && next.Lines.All(l => heard.Contains(l.Text)), $"announced, with its captions: {said}");
            Expect(_voice.Spoken == (AirportSounds.Bank == null ? 0 : _voice.Played), $"{_voice.Spoken} of {_voice.Played} in the voice");
        }
    }

    private async Task Measure()
    {
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
        var view = GetViewport().GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(view, true);
        var clock = Stopwatch.StartNew();
        double worst = 0;
        foreach (var (name, from, to) in Views())
        {
            await Look(from, to);
            var (cpu, gpu) = (new List<double>(), new List<double>());
            double draws = 0;
            async Task<(double, double, double)> Turn(bool on)
            {
                _info.Visible = on;
                _info.ProcessMode = on ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
                await Frames(4);
                var (f, g) = (new List<double>(), new List<double>());
                for (int i = 0; i < 24; i++) { clock.Restart(); await Frames(1); f.Add(clock.Elapsed.TotalMilliseconds); g.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(view)); }
                f.Sort(); g.Sort();
                return (f[12], g[12], Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame));
            }
            for (int k = 0; k < 12; k++)
            {
                var a = await Turn(true);
                var b = await Turn(false);
                cpu.Add(a.Item1 - b.Item1); gpu.Add(a.Item2 - b.Item2); draws = a.Item3 - b.Item3;
            }
            _info.Visible = true;
            _info.ProcessMode = ProcessModeEnum.Inherit;
            cpu.Sort(); gpu.Sort();
            worst = Math.Max(worst, cpu[6]);
            Say(string.Create(CultureInfo.InvariantCulture, $"{name,-22} frame {cpu[6]:+0.00;-0.00} ms, GPU {gpu[6]:+0.00;-0.00} ms, {draws:+0;-0} draws"));
        }
        Expect(worst < 1.5, string.Create(CultureInfo.InvariantCulture, $"boards and signs add at most {worst:F2} ms a frame"));
    }

    private async Task Look(Vector3 from, Vector3 to)
    {
        _camera.LookAtFromPosition(from, to);
        for (int i = 0; i < 2000 && !_building.Ready(_building.ToLocal(from), 90); i++) await Frames(1);
        double t = GameClock.Now + 4;
        while (GameClock.Now < t) await Frames(1);
    }

    /// <summary>In front of a board of each kind, and along the way from the street to the last gate and from there to the street, sign after sign.</summary>
    private List<(string Name, Vector3 From, Vector3 To)> Views()
    {
        var l = new List<(string, Vector3, Vector3)>();
        var seen = new HashSet<string>();
        foreach (var a in _plan.Of(AnchorKind.Board))
        {
            string kind = a.Ref!.Split(' ')[0] + (a.Ref == "departures" && _plan.Zones[a.Zone].Access != Access.Landside ? "-airside" : "");
            if (!seen.Add(kind)) continue;
            float back = Math.Max(2.6f, a.W * 0.85f);
            if (!Free(a.Level, a.At, a.Frame.AxisZ, ref back)) { seen.Remove(kind); continue; }
            float h = TerminalFootprint.BoardHeight(a.W);
            l.Add((kind, At(a.Level, a.At + a.Frame.AxisZ * back, 1.75f), At(a.Level, a.At, a.Y + h * 0.4f)));
        }
        // (with nothing in between)
        bool Free(int level, Vector2 at, Vector2 faces, ref float off)
        {
            var walk = _info.Ways!.Walk;
            for (; off >= 2; off -= 0.5f)
                if (walk.Open(level, at + faces * off) && walk.Sees(level, at + faces * off, at)) return true;
            return false;
        }
        // a sign that hangs above another: from before it and from a corner, the two together
        foreach (var (p, i) in _info.Panels.Raised.Select((p, i) => (p, i + 1)))
            foreach (var (from, name) in new[] { (p.Faces, ""), ((p.Faces + new Vector2(-p.Faces.Y, p.Faces.X)).Normalized(), "-corner"), ((p.Faces - new Vector2(-p.Faces.Y, p.Faces.X)).Normalized(), "-other") })
            {
                float off = 5;
                if (Free(p.Level, p.At, from, ref off)) l.Add(($"raised{i}{name}", At(p.Level, p.At + from * off, 1.75f), At(p.Level, p.At, 2.7f)));
            }
        var ways = _info.Ways!;
        foreach (bool back in new[] { false, true })
        {
            var starts = ways.Starts().Where(s => (s.From == WayKind.Gate) == back).ToList();
            var start = back ? starts[^1] : starts[0];
            var goal = back ? ways.Targets.First(t => t.Kind == WayKind.Exit) : ways.Targets.Last(t => t.Kind == WayKind.Gate);
            int n = 0;
            foreach (int id in WayReader.Find(ways, start.Level, start.At, goal.Id).Signs)
            {
                var s = ways.Signs[id];
                float off = 5;
                Free(s.Level, s.At, s.Faces, ref off);
                l.Add(($"{(back ? "out" : "in")}{++n}", At(s.Level, s.At + s.Faces * off, 1.75f), At(s.Level, s.At, 2.4f)));
            }
        }
        return l;
    }

    private async Task Shots(string dir)
    {
        Directory.CreateDirectory(dir);
        foreach (var (name, from, to) in Views())
        {
            await Look(from, to);
            for (int i = 0; i < 2000 && _info.Waits(from, 25); i++) await Frames(1);
            GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, $"{_info.Setting.Code}-{name}.png"));
        }
    }

    private void Done()
    {
        Say($"RESULT: {(_failures == 0 ? "ok" : $"FAILED ({_failures})")}");
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }
}
