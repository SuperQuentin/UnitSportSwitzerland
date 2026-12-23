using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Traffic;

/// <summary>
/// <c>--airtrafficshots [dir]</c>, windowed and offline: pictures of an airport's aircraft at work, each as soon as one does it (an
/// approach, the last metres, the roll-out, taxiing, a stand with its stairs, a pushback, a take-off), the camera going with it, and
/// the apron from above. Fast between them, at normal speed for each. Into <c>test_output/airtraffic</c>.
/// </summary>
public partial class AirTrafficShots : Node
{
    public static bool Requested => CmdArgs.Has("--airtrafficshots");

    /// <param name="From">Where the camera stands from the aircraft: ahead, to its left, up from the ground, m.</param>
    private sealed record View(string Name, Func<AircraftSample, bool> When, (float Ahead, float Left, float Up) From, float Fov, float Settle = 1.2f, bool OverGround = true);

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
    private bool _writing, _apron;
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
        if (_view != null) _views.Remove(_view);
        if (name == "rollout") Stand(AirTraffic.Instance, null);
        (_view, _on, _writing) = (null, null, false);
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
        GD.Print($"[airtrafficshots] RESULT: {(ok ? "ok" : "FAILED")} ({_written} pictures; missing: {string.Join(' ', _views.Select(v => v.Name))})");
        GetTree().Quit(ok ? 0 : 1);
    }
}
