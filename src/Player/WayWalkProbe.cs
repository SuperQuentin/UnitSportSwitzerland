using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.World.Ropeways;

namespace UnitSport.Player;

/// <summary>
/// <c>--waywalk "E,N E,N E,N; E,N E,N" --at E,N</c> (#3383): whether a player gets there on foot. Each route is a list of LV95 places in
/// a straight line of sight of each other; a body stands at the first on whatever is solid there and walks to each next one with the real
/// input actions, never running or jumping. Says where it is stuck. RESULT ok when every route is walked to its end.
/// <c>--waywalk-cabin E,N</c>: each route is set out on as soon as a lift's carrier stands with open doors within 2 m of that place.
/// </summary>
public partial class WayWalkProbe : Node
{
    /// <summary>A place is reached within this, m; with no nearer step for so many seconds the body is stuck.</summary>
    private const float Reached = 0.6f, StuckSeconds = 5f, SettleSeconds = 12f, CabinSeconds = 600f;

    private readonly IWorldGround _ground;
    private readonly WorldOrigin _origin;
    private readonly List<(double E, double N)[]> _routes;
    /// <summary>Who walks, and who walked before: that one keeps the ground loaded until the next stands.</summary>
    private FootPlayer? _player, _last;
    private int _route, _next;
    private float _best;
    private double _t, _nearer, _set;
    private bool _ok = true, _down;
    private readonly (double E, double N)? _cabin;

    public WayWalkProbe(IWorldGround ground, WorldOrigin origin)
    {
        (_ground, _origin) = (ground, origin);
        if (CmdArgs.Value("--waywalk-cabin") is { } at && at.Split(',') is { Length: 2 } c)
            _cabin = (double.Parse(c[0], CultureInfo.InvariantCulture), double.Parse(c[1], CultureInfo.InvariantCulture));
        _routes = [.. (CmdArgs.Value("--waywalk") ?? "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(route =>
            route.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split(',')).Select(p =>
                (double.Parse(p[0], CultureInfo.InvariantCulture), double.Parse(p[1], CultureInfo.InvariantCulture))).ToArray())];
    }

    public WayWalkProbe() : this(null!, null!) { }

    public static bool Requested() => CmdArgs.Has("--waywalk");

    public override void _PhysicsProcess(double delta)
    {
        _t += delta;
        if (_route >= _routes.Count) { Finish(); return; }
        var route = _routes[_route];
        if (_player == null)
        {
            if (!_ground.TryGetHeight(World(route[0]), out float ground)) { if (_t > 240) Say(false, "no ground"); return; }
            _player = new FootPlayer { Name = "Probe" + _route, Terrain = _ground };
            AddChild(_player);
            _player.GlobalPosition = World(route[0]) with { Y = ground + 1f };
            _ground.AddAnchor(_player, collision: true);
            Leave(ref _last);
            (_t, _next, _down) = (0, 1, false);
            return;
        }
        if (!_down)
        {
            // what is built here comes some seconds after the ground: then from above onto whatever is solid
            if (_t < SettleSeconds) return;
            if (_cabin is { } place && !Stands(place))
            {
                if (_t > SettleSeconds + CabinSeconds) Say(false, "no cabin came");
                return;
            }
            _set = _t;
            var over = World(route[0]) with { Y = _player.GlobalPosition.Y };
            var ray = PhysicsRayQueryParameters3D.Create(over + Vector3.Up * 12, over + Vector3.Down * 30);
            ray.Exclude = [_player.GetRid()];
            if (_player.GetWorld3D().DirectSpaceState.IntersectRay(ray) is { Count: > 0 } hit) _player.GlobalPosition = (Vector3)hit["position"] + Vector3.Up * 0.1f;
            (_down, _best, _nearer) = (true, float.MaxValue, _t);
            return;
        }
        var to = World(route[_next]) - _player.GlobalPosition;
        to.Y = 0;
        float left = to.Length();
        if (left < Reached)
        {
            var at = _player.GlobalPosition;
            GD.Print(FormattableString.Invariant($"[waywalk] route {_route}: at place {_next} after {_t - _set:0.0} s, {Altitude(at):0.0} m{(_cabin is { } c ? Stands(c) ? ", the cabin stands" : ", no cabin" : "")}"));
            (_best, _nearer) = (float.MaxValue, _t);
            if (++_next >= route.Length) Say(true, "walked to its end");
            return;
        }
        if (left < _best - 0.1f) (_best, _nearer) = (left, _t);
        if (_t - _nearer > StuckSeconds)
        {
            var (e, n) = _origin.ToLv95(_player.GlobalPosition);
            Say(false, FormattableString.Invariant($"stuck {_best:0.0} m before place {_next}, at {e:0.0},{n:0.0}, {Altitude(_player.GlobalPosition):0.0} m, floor {_player.IsOnFloor()}, wall {_player.IsOnWall()}"));
            return;
        }
        _player.LookYaw = Mathf.Atan2(-to.X, -to.Z);
        Input.ActionPress(PlayerInput.MoveForward);
    }

    /// <summary>Whether a carrier stands with open doors within 2 m of a place.</summary>
    private static bool Stands((double E, double N) at)
    {
        if (RopewayService.Instance is not { } lifts) return false;
        double now = RopewayService.Sim;
        foreach (var line in lifts.Near(at.E, at.N))
            for (int i = 0; i < RopewayMotion.Count(line); i++)
                if (RopewayMotion.Doors(line, i, now) >= 1 && RopewayMotion.Place(line, i, now) is var p && Math.Abs(p.E - at.E) < 2 && Math.Abs(p.N - at.N) < 2) return true;
        return false;
    }

    private Vector3 World((double E, double N) p) => _origin.ToWorld(p.E, p.N, 0);

    /// <summary>How high it stands over the first place's ground, m.</summary>
    private float Altitude(Vector3 at) => _ground.TryGetHeight(World(_routes[_route][0]), out float ground) ? at.Y - ground : 0;

    private void Say(bool ok, string what)
    {
        GD.Print($"[waywalk] route {_route}: {(ok ? "ok" : "FAILED")}, {what}");
        _ok &= ok;
        Input.ActionRelease(PlayerInput.MoveForward);
        Leave(ref _last);
        (_last, _player) = (_player, null);
        _route++;
        _t = 0;
    }

    private void Leave(ref FootPlayer? body)
    {
        if (body == null) return;
        if (_ground.HasAnchor(body)) _ground.RemoveAnchor(body);
        body.QueueFree();
        body = null;
    }

    private void Finish()
    {
        GD.Print($"[waywalk] RESULT: {(_ok && _routes.Count > 0 ? "ok" : "FAILED")}");
        SetPhysicsProcess(false);
        GetTree().Quit(_ok && _routes.Count > 0 ? 0 : 1);
    }
}
