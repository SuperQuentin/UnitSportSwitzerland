using System.Diagnostics;
using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Terrain;
using UnitSport.Terrain.Format.Airports;
using UnitSport.World;

namespace UnitSport.Airports.Airfield;

/// <summary>
/// <c>--airfieldcheck [cost] --world fixture --chunks fixture:airport --frame earth</c> (#2607), offline: the airport's paint, lights
/// and furniture stand, whole, in time; the paint lies on the ground drawn under it; the lights and signs are the plan's; a floodlight's
/// mast is solid; a stop bar goes out and comes on again; the windsock stands in the world's wind; far away it all goes.
/// <c>gate:B43</c>: only the paint by the terminals' walls, and windowed a picture of the ground before that gate's door.
/// <c>cost</c> (windowed, real places too): the frame at five views with the airfield shown and hidden in turn. RESULT line at the end.
/// </summary>
public partial class AirfieldCheck(Func<Player.FootPlayer?> player, Func<IWorldGround?> ground) : Node
{
    public static bool Requested => CmdArgs.Has("--airfieldcheck");
    private int _failures;

    public AirfieldCheck() : this(() => null, () => null) { }

    private void Expect(bool ok, FormattableString what)
    {
        GD.Print($"[airfieldcheck] {(ok ? "ok  " : "FAIL")} {FormattableString.Invariant(what)}");
        if (!ok) _failures++;
    }

    private async Task<bool> Until(Func<bool> condition, double seconds)
    {
        // on both clocks: on a loaded machine the game's own runs far behind, and the look waits by it
        double end = RealClock.Now + seconds, game = GameClock.Now + Math.Min(seconds, 60);
        while (!condition())
        {
            if (RealClock.Now > end && GameClock.Now > game) return false;
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }
        return true;
    }

    public override async void _Ready()
    {
        AirfieldStanding? Near() => AirfieldLook.Instance?.GetChildren().OfType<AirfieldStanding>().FirstOrDefault(s => !s.IsQueuedForDeletion());
        var clock = Stopwatch.StartNew();
        // whole, on ground that was all there (the first may be built while the leaves still come)
        // (and its terminals, whose ground it lies on)
        bool Built() => Near() is { } it && AirportTerminals.Instance?.Whole(it.Made.Site.Code) == true;
        bool stands = await Until(() => Built() && AirfieldLook.Instance is { Settled: true } && Near() is { Visible: true, Made.Missing: < 0.01 }, 240);
        Expect(stands, $"the airfield stands whole after {clock.Elapsed.TotalSeconds:F0} s, {(Near()?.Made.Missing ?? 1) * 100:F1} % of its ground missing");
        if (Near() is { } field)
        {
            if (CmdArgs.Value("--airfieldcheck") == "cost") await Cost(field);
            else if (CmdArgs.Value("--airfieldcheck") is { } what && what.StartsWith("gate:", StringComparison.Ordinal)) { Walls(field.Made); await Gate(what[5..]); }
            else await Look(field);
        }
        GD.Print(_failures == 0 ? "[airfieldcheck] RESULT: ok" : $"[airfieldcheck] RESULT: FAILED ({_failures})");
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }

    private async Task Look(AirfieldStanding field)
    {
        var made = field.Made;
        var plan = made.Plan;
        // a run that starts in the vehicle or free camera mode: on foot
        for (int i = 0; i < 20 && player() == null; i++)
        {
            Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = true });
            Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = false });
            await Until(() => player() != null, 1);
        }
        Expect(await Until(() => player() is { } p && p.IsOnFloor(), 60), $"a player on the ground");
        if (player() is not { } me || ground() is not { } g) return;

        // ---- the paint on the ground drawn under it, near the player where the ground is at its finest ----
        int on = 0, off = 0;
        float worst = 0;
        foreach (var cell in made.Paint)
            for (int i = 0; i < cell.Data.Vertices.Length; i += 2)
            {
                var v = field.GlobalTransform * cell.Data.Vertices[i];
                if (v.DistanceTo(me.GlobalPosition) > 220 || !g.TryGetHeight(v, out float h)) continue;
                float over = v.Y - h;
                worst = Math.Max(worst, Math.Abs(over - 0.02f));
                if (over is > 0.002f and < 0.06f) on++; else off++;
            }
        Expect(on > 200 && off == 0, $"the paint lies on the ground: {on} points 2 to 60 mm over it, {off} not (at most {worst * 1000:F0} mm from its 20)");

        Walls(made);

        // ---- lights, signs ----
        int points = (made.Lights?.Vertices.Length ?? 0) / 4;
        Expect(points >= plan.Lights.Count + plan.Papis.Sum(p => p.Units.Length) && plan.Papis.Count > 0, $"{points} lights drawn of {plan.Lights.Count} planned and {plan.Papis.Count} PAPIs");
        Expect(made.Signs.Count == plan.Signs.Count && made.Signs.Count > 0, $"{made.Signs.Count} signs");

        // ---- solid ----
        var (mast, height) = made.Masts.OrderBy(m => (field.GlobalTransform * m.At.Origin).DistanceTo(me.GlobalPosition)).First();
        var foot = field.GlobalTransform * mast.Origin;
        bool Hit()
        {
            using var ray = PhysicsRayQueryParameters3D.Create(foot + new Vector3(-6, 5, 0), foot + new Vector3(6, 5, 0));
            using var hit = me.GetWorld3D().DirectSpaceState.IntersectRay(ray);
            return hit.Count > 0 && hit["collider"].As<Node>()?.GetParent() == field;
        }
        Expect(await Until(Hit, 5), $"a floodlight's mast ({height:F0} m) is solid");

        // ---- a stop bar switched by its node ----
        // the fixture's runway is not one for low visibility, so it has none by rule: the switch alone there
        field.SetStopBar(3, false);
        bool wentOut = !field.StopBarLit(3) && field.StopBarLit(2);
        field.SetStopBar(3, true);
        Expect(wentOut && field.StopBarLit(3), $"a stop bar out and lit again ({plan.StopBars.Count} here)");
        if (plan.StopBars.Count > 0)
        {
            AirfieldLook.Instance!.SetStopBar(made.Site.Code, plan.StopBars[0].Node, false);
            Expect(!field.StopBarLit(0), $"the stop bar at node {plan.StopBars[0].Node} out, by its node");
            AirfieldLook.Instance.SetStopBar(made.Site.Code, plan.StopBars[0].Node, true);
        }

        // ---- the wind ----
        var wind = AirLiftField.WindNow;
        bool blows = await Until(() => Mathf.IsEqualApprox(field.Wind.Speed, wind.Speed) && Mathf.IsEqualApprox(field.Wind.From, wind.FromBearingDeg), 5);
        Expect(made.Windsocks.Count > 0 && blows, $"{made.Windsocks.Count} windsocks in a wind from {wind.FromBearingDeg:F0} at {wind.Speed:F1} m/s");
        // days of a minute at 8x: the wind's day is the sky's all along, and the windsocks turn with each (#2643)
        double was = SimClock.Scale;
        SimClock.Schedule(8, ClockSync.ServerNow);
        await Until(() => SimClock.Scale == 8 && !SimClock.HasPending, 10);
        WorldClock.Set(0, ClockSync.SimNow, 0, 1);
        int right = 0, wrong = 0;
        var turned = new HashSet<long>();
        while (WorldClock.EnvNow < 3.5 * TimeCommand.DaySeconds)
        {
            double day = WorldClock.EnvNow / TimeCommand.DaySeconds;
            // (they look at the wind now and then: not in the first moments of a day)
            if (day % 1 is > 0.4 and < 0.98)
            {
                var air = AirLift.WindOf((long)day);
                if (AirLiftField.WindNow == air && Mathf.IsEqualApprox(field.Wind.From, air.FromBearingDeg) && Mathf.IsEqualApprox(field.Wind.Speed, air.Speed)) right++;
                else if (wrong++ == 0) GD.Print(FormattableString.Invariant($"[airfieldcheck] day {day:F2} of the sky: wind {air}, the air's {AirLiftField.WindNow}, the windsocks' {field.Wind}"));
                turned.Add((long)day);
            }
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        Expect(right > 100 && wrong == 0 && turned.Count == 4, $"at 8x through four days: the air's wind and the windsocks' the sky's own day {right} times, not {wrong} times, {turned.Select(AirLift.WindOf).Distinct().Count()} winds");
        WorldClock.Reset();
        SimClock.Schedule(was, ClockSync.ServerNow);
        Expect(made.Towers.Count > 0 && made.FireStations.Count > 0, $"{made.Towers.Count} tower, {made.FireStations.Count} fire station");
    }

    /// <summary>The paint on the ground the terminals laid, which come after it (#3062).</summary>
    private void Walls(AirfieldMeshes made)
    {
        var known = AirportTerminals.Known.Where(t => t.Site.Code == made.Site.Code).ToList();
        var (now, own) = (AirfieldLook.Instance!.SurveyOf(made.Site), made.Site.Frame());
        var (on, off, worst) = (0, 0, 0f);
        foreach (var cell in made.Paint)
            foreach (var v in cell.Data.Vertices)
            {
                bool Beside(TerminalPlace t) => t.Frame.ToLocal(own.ToEcef(v.X, 0, v.Z)) is var q && new Vector2((float)q.X, (float)q.Z) is var at && t.Outline.EdgeDistance(at) < TerminalGround.Blend;
                if (!known.Exists(Beside)) continue;
                float over = v.Y - now.At(new SitePoint(v.X, -v.Z)).Y;
                worst = Math.Max(worst, Math.Abs(over - 0.02f));
                if (over is > 0.002f and < 0.06f) on++; else off++;
            }
        Expect(known.Count > 0 && on > 0 && off == 0, $"the paint lies on the ground of its {known.Count} terminal(s): {on} points within {TerminalGround.Blend:F0} m of the walls, {off} off it (at most {worst * 1000:F0} mm)");
    }

    /// <summary>A picture of the ground before a gate's door, from outside.</summary>
    private async Task Gate(string gate)
    {
        if (DisplayServer.GetName() == "headless") return;
        foreach (var building in AirportTerminals.Instance!.Standing.Values)
        {
            var plan = building.Shape.Plan;
            if (plan.Gates.Find(g => g.Ref == gate) is not { Door: >= 0 } its) continue;
            var door = plan.Doors[its.Door];
            var side = new Vector2(-door.Out.Y, door.Out.X);
            Vector3 At(Vector2 p, float up) => building.GlobalTransform * new Vector3(p.X, up, p.Y);
            var cam = new Camera3D { Fov = 65, Near = 0.1f, Far = 8000 };
            AddChild(cam);
            for (double ready = RealClock.Now + 12; RealClock.Now < ready;)
            {
                cam.LookAtFromPosition(At(door.At + door.Out * 20 + side * 14, 3), At(door.At + door.Out * 5, 0), building.GlobalTransform.Basis.Y.Normalized());
                if (!cam.Current) cam.MakeCurrent();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            string file = $"{OS.GetUserDataDir()}/gate-{gate}.png";
            GetViewport().GetTexture().GetImage().SavePng(file);
            GD.Print($"[airfieldcheck] picture {file}");
            return;
        }
        Expect(false, $"gate {gate} is there");
    }

    private async Task Cost(AirfieldStanding field)
    {
        if (DisplayServer.GetName() == "headless") return;
        var cam = new Camera3D { Fov = 65, Near = 0.1f, Far = 30000 };
        AddChild(cam);
        var plan = field.Made.Plan;
        var papi = plan.Papis[0];
        var threshold = plan.Approaches.First(a => a.Runway == papi.Runway && a.Designator == papi.Designator).Threshold;
        var ahead = SitePoint.Dir(papi.Heading);
        // in the airfield's own axes: the world re-anchors under a camera that goes far, and moves the airfield with it
        Vector3 At(SitePoint p, double up) => new((float)p.X, (float)up + field.Made.Signs[0].At.Origin.Y, (float)-p.Y);
        var mast = plan.Masts[0];
        var apron = SitePoint.Dir(mast.Heading);
        var views = new (string Name, Vector3 Eye, Vector3 To)[]
        {
            ("approach, 3 km", At(threshold - ahead * 3000, 165), At(threshold + ahead * 300, 0)),
            ("over the threshold", At(threshold - ahead * 80, 15), At(threshold + ahead * 500, 0)),
            ("on the runway", At(threshold + ahead * 100, 3), At(threshold + ahead * 600, 2)),
            ("on the apron", At(mast.At - apron * 30, 4), At(mast.At + apron * 60, 2)),
            ("from 900 m up", At(threshold + ahead * 900 - new SitePoint(0, 700), 900), At(threshold + ahead * 900, 0)),
        };
        var view = GetViewport().GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(view, true);
        foreach (var (name, eye, to) in views)
        {
            void Hold()
            {
                var pose = field.GlobalTransform;
                cam.LookAtFromPosition(pose * eye, pose * to, pose.Basis.Y.Normalized());
                if (!cam.Current) cam.MakeCurrent();
            }
            double ready = RealClock.Now + 12;
            // the game's own camera takes the view back when its player does: this one holds it
            while (RealClock.Now < ready)
            {
                Hold();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            string file = $"{OS.GetUserDataDir()}/cost-{name.Replace(' ', '-').Replace(",", "")}.png";
            GetViewport().GetTexture().GetImage().SavePng(file);
            var sum = new double[2, 4];
            var n = new int[2];
            int taken = 0;
            for (int turn = 0; turn < 8; turn++)
            {
                int hidden = turn % 2;
                field.Visible = hidden == 0;
                for (int i = 0; i < 70; i++)
                {
                    if (!cam.Current) taken++;
                    Hold();
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    if (i < 10) continue;
                    sum[hidden, 0] += RenderingServer.ViewportGetMeasuredRenderTimeGpu(view);
                    sum[hidden, 1] += RenderingServer.ViewportGetMeasuredRenderTimeCpu(view);
                    sum[hidden, 2] += Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
                    sum[hidden, 3] += Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame);
                    n[hidden]++;
                }
            }
            field.Visible = true;
            double A(int h, int k) => sum[h, k] / n[h];
            GD.Print(FormattableString.Invariant($"[airfieldcheck] cost {name}, night {DayNight.Instance?.Night ?? 0:F1}: GPU {A(1, 0):F2} -> {A(0, 0):F2} ms, render CPU {A(1, 1):F2} -> {A(0, 1):F2} ms, draw calls {A(1, 2):F0} -> {A(0, 2):F0}, triangles {A(1, 3) / 1000:F0}k -> {A(0, 3) / 1000:F0}k, view lost {taken} times"));
        }
    }
}
