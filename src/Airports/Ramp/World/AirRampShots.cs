using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Traffic;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.Airports.Ramp;

/// <summary>
/// <c>--airrampshots [dir]</c>, windowed and offline: an airport's ramp at work (#2818), each picture as soon as there is one to take: the marshaller, a
/// stand with a bridge and one without, the push, the tug on its way home, a bus, and a vehicle that stops for the player put in its way, who then walks into
/// its side. ok when all were seen, it stopped, and nobody got into it. Into <c>test_output/airramp</c>.
/// </summary>
public partial class AirRampShots : Node
{
    public static bool Requested => CmdArgs.Has("--airrampshots");

    private readonly Func<FootPlayer?> _local;
    private readonly Camera3D _camera = new() { Fov = 55f, Near = 0.1f, Far = 20000f };
    /// <summary>All, or those named: <c>--sights Station,Wreck</c>.</summary>
    private readonly List<AirRamp.Sight> _open = [.. Enum.GetValues<AirRamp.Sight>().Where(s => CmdArgs.Value("--sights") is not { } named || named.Split(',').Contains(s.ToString()))];
    private bool _staged;
    private double _stagedAt;
    private string _dir = "";
    private double _wait, _pressed, _since;
    private AirRamp.Sight? _on;
    private Vector3 _put;
    private int _stage, _frames;
    private ulong _told;
    private bool _writing, _ok = true;

    public AirRampShots(Func<FootPlayer?> local)
    {
        Name = "AirRampShots";
        _local = local;
        ProcessPriority = 2000;
    }

    public override void _Ready()
    {
        _dir = ProjectSettings.GlobalizePath(CmdArgs.Value("--airrampshots", notFlag: true) ?? "res://test_output/airramp");
        System.IO.Directory.CreateDirectory(_dir);
        AddChild(_camera);
    }

    private static void Speed(double x)
    {
        if (Math.Abs(SimClock.Scale - x) > 1e-6 && !SimClock.HasPending) SimClock.Schedule(x, ClockSync.ServerNow);
    }

    public override void _Process(double delta)
    {
        if (_writing || AirRamp.Instance is not { } ramp || AirTraffic.Instance is not { } air) return;
        double real = delta / Math.Max(0.05, Engine.TimeScale);
        _wait += real;
        AirTrafficCheck.OnFoot(_local(), _wait, ref _pressed);
        if (_local() is not { Placed: true } me) { if (_wait > 300) End("no player"); return; }
        air.Eye = () => air.OriginNow?.ToGlobal(_camera.GlobalPosition);
        if (_since == 0 && _on == null && _frames++ == 0)
        {
            _camera.GlobalPosition = me.GlobalPosition + Vector3.Up * 30;
            _camera.MakeCurrent();
        }
        if (Time.GetTicksMsec() > _told + 30_000)
        {
            _told = Time.GetTicksMsec();
            var (mean, most) = ramp.ServiceMs;
            GD.Print(FormattableString.Invariant($"[airrampshots] the services {mean:0.000} ms a frame, most {most:0.00}"));
            GD.Print(FormattableString.Invariant($"[airrampshots] {AirTraffic.At(AirTraffic.Clock):HH:mm:ss} x{SimClock.Scale:0.#}: {ramp.Counts}, still to see: {string.Join(", ", _open)}"));
        }
        if (_wait > 1100) { End($"not seen: {string.Join(", ", _open)}"); return; }
        if (_on == null)
        {
            // an airport may have no stand that needs one
            if (_open is [AirRamp.Sight.Bus] && !ramp.Buses) { GD.Print("[airrampshots] no buses here"); _open.Clear(); }
            if (_open.Count == 0) { End(null); return; }
            // a taxiway somebody stands on, then a wreck there: seen last, and only once nothing else is to be waited for
            if (_open.TrueForAll(o => o is AirRamp.Sight.Guard or AirRamp.Sight.Wreck or AirRamp.Sight.Driving) && _open.Exists(o => o != AirRamp.Sight.Driving) && ramp.Serving) Stage(me, air, _open.Contains(AirRamp.Sight.Guard));
            Speed(_open is [AirRamp.Sight.Driving] ? 1 : _open is [AirRamp.Sight.Wreck] && _staged ? 2 : _open.TrueForAll(o => o >= AirRamp.Sight.Station) ? 9 : 6);
            foreach (var o in _open)
                if ((o != AirRamp.Sight.Driving || _open.Count == 1 || SimClock.Scale < 1.5) && ramp.Find(o) != null) { (_on, _since, _stage) = (o, 0, 0); Speed(1); break; }
            return;
        }
        if (SimClock.Scale > 1.01) { Speed(1); }
        _since += real;
        if (ramp.Find(_on.Value) is not { } seen)
        {
            if (_on == AirRamp.Sight.Driving && _stage > 0) Stopped(me, ramp);
            else if (_since > 4) _on = null;
            return;
        }
        if (_on == AirRamp.Sight.Driving) { if (_stage == 0) InTheWay(me, seen); else Stopped(me, ramp); return; }
        var side = seen.Ahead.Cross(Vector3.Up).Normalized();
        float r = Math.Clamp(seen.Reach, 12, 60);
        // the bridge is on the left: from the right and ahead, where the vehicles are
        _camera.GlobalPosition = seen.At + seen.Ahead * r * (_on == AirRamp.Sight.Push ? 0.95f : 0.75f) + side * r * 0.75f + Vector3.Up * r * 0.3f;
        // something in between: from another side
        if (_on is >= AirRamp.Sight.Station and < AirRamp.Sight.Spare)
            for (int k = 1; k < 4 && me.GetWorld3D().DirectSpaceState.IntersectRay(PhysicsRayQueryParameters3D.Create(_camera.GlobalPosition, seen.At + Vector3.Up * 4.2f)).Count > 0; k++)
                _camera.GlobalPosition = seen.At + seen.Ahead * r * (k == 1 ? 0.75f : -0.75f) + side * r * (k == 3 ? 0.75f : -0.75f) + Vector3.Up * r * 0.3f;
        _camera.LookAt(seen.At + seen.Ahead * r * 0.15f + Vector3.Up * 1.5f, Vector3.Up);
        // from behind, to where the water goes
        if (_on == AirRamp.Sight.Wreck)
        {
            _camera.GlobalPosition = seen.At - seen.Ahead * 6 + side * 17 + Vector3.Up * 6;
            _camera.LookAt(seen.At + seen.Ahead * 17 + Vector3.Up, Vector3.Up);
        }
        // beside it, with the wing before it
        if (_on == AirRamp.Sight.Ice)
        {
            _camera.GlobalPosition = seen.At - seen.Ahead * 1 + side * 16 + Vector3.Up * 5;
            _camera.LookAt(seen.At + seen.Ahead * 6 + Vector3.Up * 3, Vector3.Up);
        }
        _camera.MakeCurrent();
        // with one of its crackers in the air
        if (_on == AirRamp.Sight.Birds && !(_since > 2 && AirTraffic.Clock - ramp.Cracked is > 0.4 and < 1.6)) return;
        if (_since > (_on == AirRamp.Sight.Birds ? 2 : _on is AirRamp.Sight.Coming or AirRamp.Sight.TugHome or AirRamp.Sight.Bus or AirRamp.Sight.Engine ? 2.2 : 5)) Write(_on.Value.ToString().ToLowerInvariant(), seen.What, true);
    }

    /// <summary>The player onto a taxiway, where the guard asks them to leave; or a car that burns there. The guard comes once an aircraft has waited for them, or, where none passes, is called after a while.</summary>
    private void Stage(FootPlayer me, AirTraffic air, bool guard)
    {
        if (AirCalls.Instance is not { } calls || air.Fields.FirstOrDefault(f => f.Host != null) is not { } f || calls.Taxiway(f.Code) is not { } at) return;
        double now = AirTraffic.Clock;
        if (!_staged)
        {
            (_staged, _stagedAt) = (true, now);
            if (guard && calls.Place(f.Code, at) is { } there) me.PlaceAt(there + Vector3.Up * 0.3f, 0f);
            else if (!guard) GD.Print($"[airrampshots] a car burns: {calls.Wreck(f.Code, at + new Vector2(0, 6))}");
        }
        else if (guard && now > _stagedAt + 400 && calls.Of(f.Code).Calls.Count(c => c.Kind == AirCallKind.Blocked) == 0) { calls.Raise(f.Code, AirCallKind.Blocked, at); GD.Print("[airrampshots] nobody had to wait: the guard is called"); }
    }

    private double _stood, _stageAt;

    /// <summary>The player on the way of a vehicle that drives.</summary>
    private void InTheWay(FootPlayer me, (Vector3 At, Vector3 Ahead, float Reach, string What) seen)
    {
        _put = seen.At;
        // at the wheel of the crash tender instead (#3163)
        if (CmdArgs.Has("--atthewheel") && me.Ride != HeavyCatalog.FireEngine) GD.Print($"[airrampshots] at the wheel: {me.SetRide(HeavyCatalog.FireEngine)}");
        me.PlaceAt(_put + Vector3.Up * 0.2f, 0f);
        (_stage, _stageAt, _stood) = (1, _since, 0);
        _camera.GlobalPosition = seen.At - seen.Ahead * 4 + seen.Ahead.Cross(Vector3.Up).Normalized() * 13 + Vector3.Up * 4;
        _camera.LookAt(seen.At - seen.Ahead * 5 + Vector3.Up, Vector3.Up);
        _camera.MakeCurrent();
        GD.Print($"[airrampshots] in the way of the {seen.What}");
    }

    private void Stopped(FootPlayer me, AirRamp ramp)
    {
        double on = _since - _stageAt;
        if (_stage == 1)
        {
            _stood += ramp.Counts.Held > 0 ? GetProcessDeltaTime() : 0;
            if (on < 9) return;
            bool held = _stood > 2, solid = ramp.Counts.Solid > 0, there = me.GlobalPosition.DistanceTo(_put) < 1.5f;
            GD.Print(FormattableString.Invariant($"[airrampshots] held up for {_stood:0.0} s of {on:0.0}, {ramp.Counts.Solid} vehicles solid, the player {me.GlobalPosition.DistanceTo(_put):0.00} m from where they stood"));
            _ok &= held && solid && there;
            // against the side of what is near: a ray from the player finds its body
            _stage = 2;
            var hit = Ray(me, out float far);
            GD.Print(FormattableString.Invariant($"[airrampshots] something solid {(hit ?? "nowhere")} at {far:0.0} m"));
            _ok &= hit != null;
            Write("stopped", "it waits for the player", true);
        }
    }

    private string? Ray(FootPlayer me, out float far)
    {
        far = float.PositiveInfinity;
        string? name = null;
        var space = _camera.GetWorld3D().DirectSpaceState;
        var from = me.GlobalPosition + Vector3.Up;
        for (int i = 0; i < 72; i++)
        {
            var q = PhysicsRayQueryParameters3D.Create(from, from + Vector3.Forward.Rotated(Vector3.Up, i * Mathf.Tau / 72) * 25);
            q.Exclude = [me.GetRid()];
            var hit = space.IntersectRay(q);
            if (hit.Count == 0 || hit["collider"].AsGodotObject() is not AnimatableBody3D b || !Enum.TryParse<RampVehicle>(b.Name.ToString().TrimStart('@').Split('@')[0], out _)) continue;
            float d = from.DistanceTo(hit["position"].AsVector3());
            if (d < far) (far, name) = (d, b.Name);
        }
        return name;
    }

    private async void Write(string name, string what, bool done)
    {
        _writing = true;
        foreach (var layer in GetTree().Root.FindChildren("*", nameof(CanvasLayer), true, false).OfType<CanvasLayer>()) layer.Visible = false;
        for (int i = 0; i < 2; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng($"{_dir}/{name}.png");
        GD.Print($"[airrampshots] wrote {_dir}/{name}.png: {what}");
        if (done && _on == AirRamp.Sight.Guard) _staged = false;
        if (done) _open.Remove(_on!.Value);
        (_on, _writing) = (null, false);
    }

    private void End(string? why)
    {
        _writing = true;
        GD.Print($"[airrampshots] RESULT: {(why == null && _ok ? "ok" : "FAILED")} {why}");
        GetTree().Quit(why == null && _ok ? 0 : 1);
    }
}
