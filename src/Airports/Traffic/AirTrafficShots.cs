using Godot;
using UnitSport.Styles;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Traffic;

/// <summary>
/// <c>--airtrafficshots [dir]</c>, windowed and offline: pictures of an airport's aircraft at work, each as soon as one does it (an
/// approach, the last metres, the roll-out, taxiing, a stand with its stairs, a pushback, a take-off), the camera going with it, and
/// the apron from above. Fast between them, at normal speed for each. Into <c>test_output/airtraffic</c>. With <c>--airlinesatgates</c>
/// only three airlines side by side at their gates (<c>airlines.png</c>), at an airport large enough to have them.
/// With <c>--terminaltour</c> only the terminals, each with the life round it: its aircraft at the gates, its check-in hall.
/// </summary>
public partial class AirTrafficShots : Node
{
    public static bool Requested => CmdArgs.Has("--airtrafficshots");

    /// <param name="From">Where the camera stands from the aircraft: ahead, to its left, up from the ground, m.</param>
    private sealed record View(string Name, Func<AircraftSample, bool> When, (float Ahead, float Left, float Up) From, float Fov, float Settle = 1.2f, bool OverGround = true)
    {
        public bool Extra { get; init; }
    }

    private static float Along(in AircraftSample s) => s.Vx * Mathf.Sin(s.Heading) + s.Vy * Mathf.Cos(s.Heading);
    private static bool Up(in AircraftSample s) => (s.Look & TrafficLook.Airborne) != 0;

    private readonly List<View> _views =
    [
        new("approach", s => Up(s) && s.Vz < -1 && s.H is > 70 and < 130, (12, 95, 3), 45, OverGround: false),
        new("landing", s => Up(s) && s.Vz < -0.5 && s.H is > 7 and < 22, (14, 72, 5), 50, 0.7f),
        new("rollout", s => !Up(s) && (s.Look & TrafficLook.Reverse) != 0, (50, 40, 5), 50, 0.8f),
        new("taxi", s => !Up(s) && Along(s) is > 4 and < 12 && (s.Look & TrafficLook.Engines) != 0, (42, 26, 6), 55),
        new("stand", s => (s.Look & TrafficLook.FrontDoor) != 0, (34, 34, 9), 60, 3f),
        new("gate", s => (s.Look & TrafficLook.DoorsOpen) != 0 && (s.Look & TrafficLook.FrontDoor) == 0, (-24, 46, 15), 58, 3f),
        new("pushback", s => Along(s) < -0.8f, (34, 32, 7), 58, 2f),
        // its lamps (#2927), only when named with --airtrafficviews: from in front, the side and behind, from afar through a long lens
        new("lights_front", s => Up(s) && s.Vz < -1 && s.H is > 60 and < 220, (1300, 60, -20), 5, 2f, false) { Extra = true },
        new("lights_side", s => Up(s) && s.Vz < -1 && s.H is > 60 and < 220, (0, 1300, -20), 5, 2f, false) { Extra = true },
        new("lights_behind", s => Up(s) && s.Vz < -1 && s.H is > 60 and < 220, (-1300, 60, 20), 5, 2f, false) { Extra = true },
        new("lights_near", s => Up(s) && s.Vz < -1 && s.H is > 40 and < 220, (260, 20, -8), 45, 3f, false) { Extra = true },
        new("takeoff", s => Up(s) && s.Vz > 2 && s.H is > 3 and < 40, (18, 78, 5), 50, 0.7f),
    ];

    private readonly Func<FootPlayer?> _local;
    private readonly Camera3D _camera = new() { Fov = 55f, Near = 0.2f, Far = 20000f };
    private string _dir = "";
    private AirTraffic.Craft? _on;
    private AirTraffic.Field? _field;
    private GlobalPos? _from;
    private View? _view;
    private double _since, _wait, _pressed;
    private bool _writing, _apron, _undrawn;
    private int _written;
    private ulong _told;

    public AirTrafficShots(Func<FootPlayer?> local)
    {
        Name = "AirTrafficShots";
        _local = local;
        // after the aircraft are drawn where they are in this frame
        ProcessPriority = 2000;
    }

    public override void _Ready()
    {
        _dir = ProjectSettings.GlobalizePath(CmdArgs.Value("--airtrafficshots", notFlag: true) ?? "res://test_output/airtraffic");
        // only some of them: "--airtrafficviews stand,gate"
        if (CmdArgs.Value("--airtrafficviews")?.Split(',') is { } some) _views.RemoveAll(v => !some.Contains(v.Name));
        else _views.RemoveAll(v => v.Extra);
        System.IO.Directory.CreateDirectory(_dir);
        AddChild(_camera);
    }

    public override void _Process(double delta)
    {
        if (_writing || AirTraffic.Instance is not { } air) return;
        double real = delta / Math.Max(0.05, Engine.TimeScale);
        _wait += real;
        AirTrafficCheck.OnFoot(_local(), _wait, ref _pressed);
        if (_local() is not { Placed: true }) { if (_wait > 300) End(false); return; }
        if (_field == null)
        {
            _field = air.Fields.FirstOrDefault(f => f.Epoch > 0);
            if (_field == null) { if (_wait > 200) End(false); return; }
            // the ground is only drawn finely around the player: over to the runway for a landing, and back
            air.Said += (code, e) =>
            {
                if (code == _field.Code && e.Kind == TrafficEventKind.Inbound && _views.Any(v => v.Name is "landing" or "rollout")) Stand(air, e.Runway);
            };
        }
        air.Eye = () => _on != null ? air.OriginNow?.ToGlobal(_camera.GlobalPosition) : null;
        double now = AirTraffic.Clock;
        if (CmdArgs.Has("--airlinesatgates"))
        {
            if (AtGates(now) is { } three) Airlines(air, three, now);
            else if (_wait > 900) End(false);
            else Speed(8);
            return;
        }
        if (CmdArgs.Has("--terminaltour")) { Tour(air); return; }
        if (Time.GetTicksMsec() > _told + 30_000)
        {
            _told = Time.GetTicksMsec();
            GD.Print(FormattableString.Invariant($"[airtrafficshots] {AirTraffic.At(now):HH:mm:ss} x{SimClock.Scale:0.#}, {_view?.Name ?? "looking"}: {string.Join(", ", _field.Craft.Values.Where(c => c.Track.Any).Select(c => $"{c.Card.Callsign} {c.Track.At(now).Speed:0} m/s {c.Track.At(now).H:0} m"))}"));
        }
        if (_view == null)
        {
            if (_wait > 900 || _views.Count == 0) { if (!_apron) Apron(air); else End(_views.Count <= 2); return; }
            Speed(8);
            foreach (var c in _field.Craft.Values)
            {
                if (!c.Track.Any) continue;
                var s = c.Track.At(now);
                if (_views.FirstOrDefault(v => v.When(s)) is not { } view) continue;
                (_view, _on, _since) = (view, c, 0);
                Speed(1);
                break;
            }
            return;
        }
        _since += real;
        if (_on is not { } craft || !_field.Craft.ContainsValue(craft)) { (_view, _on) = (null, null); return; }
        Follow(air, craft, now);
        // a moment for the whole model and the ground there; given up when it no longer does it
        if (_since < _view.Settle) return;
        // its model is made on a worker, late on a busy PC: no picture of an empty stand (#2645)
        if (craft.Body == null && craft.Drawn is not { Seen: true })
        {
            if (_since < 60) return;
            GD.PushError($"[airtrafficshots] {_view.Name}: {craft.Card.Callsign} {craft.Dress.Type.Code} is still not drawn after {_since:0} s");
            _views.Remove(_view);
            (_view, _on, _undrawn) = (null, null, true);
            return;
        }
        if (_since > _view.Settle + 1) GD.Print(FormattableString.Invariant($"[airtrafficshots] {_view.Name}: {craft.Card.Callsign} drawn after {_since:0.0} s"));
        if (!_view.When(craft.Track.At(now)) && _since < 6) { if (_since > 5) (_view, _on) = (null, null); }
        else Write(_view.Name, craft);
    }

    private void Follow(AirTraffic air, AirTraffic.Craft c, double now)
    {
        var at = c.Position;
        var (ahead, left, up) = _view!.From;
        float k = Mathf.Max(0.55f, (float)c.Frame.Length / 37.6f);
        var s = c.Track.At(now);
        var frame = air.OriginNow!.Frame;
        var to = frame.WorldOfEnu(at, new Vector3(Mathf.Sin(s.Heading), 0f, -Mathf.Cos(s.Heading)));
        var side = to.Cross(Vector3.Up).Normalized();
        var eye = at + (to * ahead - side * left) * k;
        eye.Y = _view.OverGround && air.GroundUnder(eye) is { } g ? g + up : at.Y + up * k;
        _camera.Fov = _view.Fov;
        _camera.GlobalPosition = eye;
        _camera.LookAt(at + Vector3.Up * 4f * k, Vector3.Up);
        _camera.MakeCurrent();
    }

    /// <summary>The player beside where the wheels touch, 90 m off the centreline; back where it was with no runway.</summary>
    private void Stand(AirTraffic air, string? runway)
    {
        if (_local() is not { } me || air.OriginNow is not { } origin || _field?.Host is not { } host) return;
        if (runway == null)
        {
            if (_from is { } back) me.PlaceAt(origin.ToWorld(back) + Vector3.Up, 0f);
            _from = null;
            return;
        }
        foreach (var r in host.Site.Map.Runways)
        {
            var end = r.A.Designator == runway ? r.A : r.B.Designator == runway ? r.B : null;
            if (end == null) continue;
            var far = AirfieldMap.Other(r, end);
            double len = end.At.DistanceTo(far.At), x = (far.At.X - end.At.X) / len, y = (far.At.Y - end.At.Y) / len;
            _from ??= me.Global;
            var at = GlobalPos.FromEcef(_field.Frame.ToEcef(end.Threshold.X + x * 600 - y * 90, 0, -(end.Threshold.Y + y * 600 + x * 90)));
            me.PlaceAt(origin.ToWorld(at) + Vector3.Up * 2f, 0f);
            GD.Print($"[airtrafficshots] the player goes to runway {runway}'s touchdown zone");
            return;
        }
    }

    /// <summary>Where an aircraft is on the nearest runway: what a picture is held against.</summary>
    private string OnRunway(AircraftSample s)
    {
        if (_field?.Host is not { } host) return "";
        var (r, on) = host.Site.Map.Runways.Select(r => (r, AirfieldMap.On(r.A, r.B, new SitePoint(s.X, s.Y)))).MinBy(o => Math.Abs(o.Item2.Side));
        return FormattableString.Invariant($", {on.Along:0} m from {r.A.Designator}'s end of {r.A.At.DistanceTo(r.B.At):0} m, {on.Side:0.0} m beside the centreline");
    }

    private static void Speed(double x)
    {
        if (Math.Abs(SimClock.Scale - x) > 1e-6 && !SimClock.HasPending) SimClock.Schedule(x, ClockSync.ServerNow);
    }

    /// <summary>
    /// Says so when the globe's own ground is drawn over the airport beside the detailed one: a picture once had a plane of grass over the apron
    /// (#3366), and nothing in its log to tell what drew it.
    /// </summary>
    private void Overhead(string name)
    {
        var eye = _camera.GlobalPosition;
        if (UnitSport.World.Globe.Current is not { } globe || AirTraffic.Instance?.OriginNow is not { } origin) return;
        foreach (var off in new[] { Vector3.Zero, _camera.GlobalBasis * new Vector3(0, 0, -40) })
        {
            var at = (eye + off) with { Y = eye.Y };
            if (globe.SurfaceAt(at, origin.ToEcef(at), out float y, out _, out int level))
                GD.Print(FormattableString.Invariant($"[airtrafficshots] {name}: the globe draws a tile of level {level} here, {y - eye.Y:0.0} m from the eye's height, {off.Length():0} m ahead"));
        }
        // and round it, along the view: the globe's coarse ground may stand far over or under an airport's own
        var ahead = (-_camera.GlobalBasis.Z with { Y = 0 }).Normalized();
        foreach (int turn in new[] { -30, 0, 30 })
            foreach (int far in new[] { 300, 600, 1000, 1500, 2500, 4000 })
            {
                var at = eye + ahead.Rotated(Vector3.Up, Mathf.DegToRad(-turn)) * far;
                if (globe.SurfaceAt(at, origin.ToEcef(at), out float y, out _, out int level))
                    GD.Print(FormattableString.Invariant($"[airtrafficshots] {name}: the globe {far} m off, {turn}° right of the view: level {level}, {y - eye.Y:0} m from the eye's height"));
            }
    }

    /// <summary>What the graphics card needs for this view with the apron's floodlights (#3366), without their shadows, without them: the least of many frames each, since
    /// whatever else runs on the PC only ever adds to it.</summary>
    private async System.Threading.Tasks.Task FloodCost(string name)
    {
        var view = GetViewport().GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(view, true);
        var least = new double[3];
        for (int round = 0; round < 3; round++)
            for (int less = 0; less < 3; less++)
            {
                Airfield.AirfieldStanding.FloodsLess = less;
                // (the lights are set every half second)
                for (double from = RealClock.Now; RealClock.Now < from + 1.2;) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                double min = double.MaxValue;
                for (int i = 0; i < 60; i++)
                {
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    if (RenderingServer.ViewportGetMeasuredRenderTimeGpu(view) is > 0 and var gpu) min = Math.Min(min, gpu);
                }
                least[less] = round == 0 ? min : Math.Min(least[less], min);
            }
        Airfield.AirfieldStanding.FloodsLess = 0;
        RenderingServer.ViewportSetMeasureRenderTime(view, false);
        GD.Print(FormattableString.Invariant($"[airtrafficshots] {name}: gpu {least[0]:0.00} ms with the floodlights, {least[1]:0.00} without their shadows, {least[2]:0.00} without them"));
    }

    /// <summary>
    /// The same view again after commands, for pairs that differ in one thing: <c>--airtrafficthen "/look sun.shadow_bias 0.01;/look reset|/style cartoon|/style real+"</c>,
    /// a picture <c>NAME_1</c>, <c>NAME_2</c>... after each group. What the last one leaves holds for the next view.
    /// </summary>
    private async System.Threading.Tasks.Task Again(string name)
    {
        if (CmdArgs.Value("--airtrafficthen") is not { } then) return;
        int n = 0;
        Suns("as it is");
        foreach (string group in then.Split('|'))
        {
            foreach (string line in group.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                GD.Print($"[airtrafficshots] {line}: {StyleCommand.Run(line) ?? "not a command of the look"}");
            for (double from = RealClock.Now; RealClock.Now < from + 6;) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng($"{_dir}/{name}_{++n}.png");
            GD.Print($"[airtrafficshots] wrote {name}_{n}.png after {group}");
            Suns($"{name}_{n}");
        }
    }

    /// <summary>Every light like the sun's as it is now: its shadow's reach and zones, for a shadow that goes missing.</summary>
    private void Suns(string when)
    {
        foreach (var l in GetTree().Root.FindChildren("*", nameof(DirectionalLight3D), true, false).Cast<DirectionalLight3D>())
            GD.Print(FormattableString.Invariant($"[airtrafficshots] {when}: {l.GetPath()} shown {l.IsVisibleInTree()}, shadow {l.ShadowEnabled} to {l.DirectionalShadowMaxDistance:0} m in {l.DirectionalShadowMode}, zones {l.DirectionalShadowMaxDistance * l.DirectionalShadowSplit1:0.0} {l.DirectionalShadowMaxDistance * l.DirectionalShadowSplit2:0.0} {l.DirectionalShadowMaxDistance * l.DirectionalShadowSplit3:0.0} m, blended {l.DirectionalShadowBlendSplits}, bias {l.ShadowBias} {l.ShadowNormalBias}, blur {l.ShadowBlur}, size {l.LightAngularDistance}"));
    }

    private async void Write(string name, AirTraffic.Craft? c)
    {
        _writing = true;
        foreach (var layer in GetTree().Root.FindChildren("*", nameof(CanvasLayer), true, false).OfType<CanvasLayer>()) layer.Visible = false;
        for (int i = 0; i < 2; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        string path = $"{_dir}/{name}.png";
        GetViewport().GetTexture().GetImage().SavePng(path);
        _written++;
        var s = c?.Track.At(AirTraffic.Clock);
        GD.Print(FormattableString.Invariant($"[airtrafficshots] wrote {path}: {c?.Card.Callsign} {c?.Card.Type} as {c?.Dress.Type.Code} in the colours of \"{c?.Dress.Scheme.Title}\" {(c?.Body != null ? "walkable" : "drawn")} at {s?.Speed:0} m/s, {s?.H:0} m up{(s is { } spot ? FormattableString.Invariant($", nose {Mathf.RadToDeg(spot.Pitch):0.0}° up") + OnRunway(spot) : "")}; {AirTraffic.Instance!.Ms.Draw:0.00} ms to draw, {AirTraffic.Instance.Ms.Physics:0.00} ms to move, {Engine.GetFramesPerSecond()} fps"));
        Overhead(name);
        if (CmdArgs.Has("--floodcost")) await FloodCost(name);
        if (CmdArgs.Has("--airtrafficthen")) await Again(name);
        if (_view != null) _views.Remove(_view);
        if (name == "rollout") Stand(AirTraffic.Instance, null);
        (_view, _on, _writing) = (null, null, false);
    }

    /// <summary>Three aircraft of three airlines side by side at gates, the closest together; null while there are none.</summary>
    private List<AirTraffic.Craft>? AtGates(double now)
    {
        var there = _field!.Craft.Values.Where(c => c.Track.Any && c.Position != default && c.Dress.Scheme.Code.Length > 0
            && c.Track.At(now) is var s && (s.Look & (TrafficLook.Airborne | TrafficLook.Engines)) == 0 && Math.Abs(Along(s)) < 0.05f).ToList();
        List<AirTraffic.Craft>? best = null;
        float least = 130f;
        foreach (var mid in there)
        {
            float h = mid.Track.At(now).Heading;
            var beside = there.Where(o => o != mid && Mathf.Abs(Mathf.AngleDifference(o.Track.At(now).Heading, h)) < 0.35f && o.Position.DistanceTo(mid.Position) < 75f)
                .OrderBy(o => o.Position.DistanceTo(mid.Position)).ToList();
            for (int i = 0; i < beside.Count; i++)
                for (int k = i + 1; k < beside.Count; k++)
                {
                    var (a, b) = (beside[i], beside[k]);
                    float far = a.Position.DistanceTo(b.Position);
                    if (far >= least || far < 40f || new[] { a, b, mid }.Select(c => c.Dress.Scheme.Code).Distinct().Count() < 3) continue;
                    (least, best) = (far, [a, mid, b]);
                }
        }
        return best;
    }

    /// <summary>From the taxiway behind them, over their tails to the terminal, and from in front of them.</summary>
    private async void Airlines(AirTraffic air, List<AirTraffic.Craft> three, double now)
    {
        _writing = true;
        Speed(1);
        float h = three[1].Track.At(now).Heading, length = three.Max(c => (float)c.Frame.Length);
        var ahead = air.OriginNow!.Frame.WorldOfEnu(three[1].Position, new Vector3(Mathf.Sin(h), 0f, -Mathf.Cos(h)));
        var left = Vector3.Up.Cross(ahead).Normalized();
        // the ground is drawn finely around the player only
        if (_local() is { } me) me.PlaceAt(three[1].Position - ahead * (length + 45f) + Vector3.Up * 2f, 0f);
        await ToSignal(GetTree().CreateTimer(45), SceneTreeTimer.SignalName.Timeout);
        foreach (var (name, back, side, up) in new[] { ("airlines", 78f, 34f, 17f), ("airlines_low", 62f, -40f, 5f) })
        {
            _writing = true;
            var mid = (three[0].Position + three[1].Position + three[2].Position) / 3f;
            _camera.Fov = 60f;
            _camera.GlobalPosition = mid - ahead * back + left * side + Vector3.Up * up;
            _camera.LookAt(mid + Vector3.Up * 4f, Vector3.Up);
            _camera.MakeCurrent();
            await ToSignal(GetTree().CreateTimer(4), SceneTreeTimer.SignalName.Timeout);
            GD.Print($"[airtrafficshots] at the gates: {string.Join("; ", three.Select(c => $"{c.Card.Callsign} {c.Card.Type} as {c.Dress.Type.Code} in the colours of \"{c.Dress.Scheme.Title}\""))}");
            Write(name, three[1]);
            while (_writing) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            _writing = true;
        }
        End(_written == 2);
    }

    /// <summary>
    /// Terminal by terminal: the gate with the most aircraft beside it from out on the apron (<c>gates_NAME.png</c>), then the hall
    /// behind its street doors (<c>hall_NAME.png</c>). The player goes along, as the people, the ground and the rooms are made round it.
    /// </summary>
    private async void Tour(AirTraffic air)
    {
        _writing = true;
        Speed(1);
        async Task Wait(double s) => await ToSignal(GetTree().CreateTimer(s, ignoreTimeScale: true), SceneTreeTimer.SignalName.Timeout);
        async Task Shoot(string name, TerminalBuilding building, Vector3 from, Vector3 to, Vector3 stand)
        {
            _writing = true;
            if (_local() is { } me)
            {
                me.PlaceAt(building.ToGlobal(stand), 0f);
                me.Visible = false;
            }
            _camera.Fov = 65f;
            _camera.LookAtFromPosition(building.ToGlobal(from), building.ToGlobal(to));
            _camera.MakeCurrent();
            for (int i = 0; i < 90 && !building.Ready(from, 120); i++) await Wait(1);
            await Wait(25);   // the ground, the people, the aircraft's models
            // (the origin may have moved with the player)
            _camera.LookAtFromPosition(building.ToGlobal(from), building.ToGlobal(to));
            Write(name, null);
            while (_writing) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            _writing = true;
        }

        for (int i = 0; i < 180 && (AirportTerminals.Instance is not { } all || all.Standing.Count < AirportTerminals.Known.Count(p => p.Site.Code == _field!.Code)); i++) await Wait(1);
        foreach (var place in AirportTerminals.Known.Where(p => p.Site.Code == _field!.Code).OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            string name = string.Concat($"{place.Terminal.Name}_{place.Key}".Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_'));
            if (AirportTerminals.Instance?.Standing.GetValueOrDefault(place.Key) is not { } building) { GD.Print($"[airtrafficshots] {name} does not stand"); continue; }
            var plan = building.Shape.Plan;
            Vector3 P(int level, Vector2 at, float up) => new(at.X, plan.Levels[level].Y + up, at.Y);

            double now = AirTraffic.Clock;
            var there = _field!.Craft.Values.Where(c => c.Track.Any && c.Position != default && c.Track.At(now) is var s
                && (s.Look & TrafficLook.Airborne) == 0 && Math.Abs(Along(s)) < 0.05f).Select(c => building.ToLocal(c.Position)).Select(v => new Vector2(v.X, v.Z)).ToList();
            var gates = plan.Gates.Select(g => (g.Ref, Door: plan.Doors[g.Door])).ToList();
            if (gates.Count > 0)
            {
                var (gate, door) = gates.MaxBy(g => there.Count(c => c.DistanceTo(g.Door.At) < 90f && (c - g.Door.At).Dot(g.Door.Out) > 0));
                int near = there.Count(c => c.DistanceTo(door.At) < 90f && (c - door.At).Dot(door.Out) > 0);
                GD.Print($"[airtrafficshots] {name}: {near} aircraft near gate {gate}, of {there.Count} standing at the airport");
                var eye = door.At + door.Out * 95 + door.Out.Orthogonal() * 65;
                await Shoot($"gates_{name}", building, P(0, eye, 9), P(0, door.At, 5), P(0, eye + door.Out * 8, 1));
            }
            if (plan.Doors.FirstOrDefault(d => d.Kind == DoorKind.Entrance) is { } desk)
            {
                var eye = desk.At - desk.Out * 3;
                await Shoot($"hall_{name}", building, P(desk.Level, eye, 1.7f), P(desk.Level, desk.At - desk.Out * 30 + desk.Out.Orthogonal() * 15, 1.5f), P(desk.Level, eye + desk.Out.Orthogonal() * 2, 0.2f));
            }
        }
        _views.Clear();
        End(_written > 0);
    }

    /// <summary>All that is on the ground, from above.</summary>
    private async void Apron(AirTraffic air)
    {
        _writing = _apron = true;
        var on = _field!.Craft.Values.Where(c => c.Track.Any && (c.Track.Last.Look & TrafficLook.Airborne) == 0 && c.Position != default).Select(c => c.Position).ToList();
        if (on.Count > 0)
        {
            var mid = on.Aggregate(Vector3.Zero, (a, p) => a + p) / on.Count;
            float wide = Mathf.Clamp(on.Max(p => p.DistanceTo(mid)), 90f, 500f);
            _camera.Fov = 55f;
            _camera.GlobalPosition = mid + new Vector3(wide * 0.5f, wide * 0.75f, -wide * 1.3f);
            _camera.LookAt(mid, Vector3.Up);
            _camera.MakeCurrent();
            await ToSignal(GetTree().CreateTimer(3), SceneTreeTimer.SignalName.Timeout);
            Write("apron", null);
        }
        else _writing = false;
    }

    private void End(bool ok)
    {
        _writing = true;
        ok &= !_undrawn;
        GD.Print($"[airtrafficshots] RESULT: {(ok ? "ok" : "FAILED")} ({_written} pictures; missing: {string.Join(' ', _views.Select(v => v.Name))})");
        GetTree().Quit(ok ? 0 : 1);
    }
}
