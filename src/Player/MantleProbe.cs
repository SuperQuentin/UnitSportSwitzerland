using Godot;
using UnitSport.Core;
using UnitSport.Terrain;

namespace UnitSport.Player;

/// <summary>
/// <c>godot --path . -- --mantlecheck [--at E,N | --world flat]</c>: runs a player at a 1.4 m block (must
/// climb onto it), a 2.8 m one (reachable only thanks to the jump: must climb) and a 3.6 m one
/// (must not). Then the same under a ceiling built like an interior's (one face, solid from both
/// sides): a car in a garage (no room on its roof: must stay down), a wall up to a room's ceiling,
/// and a block under a high ceiling (room to stand: must climb). The feet must never get near the
/// ceiling. Then a slide out of a run (launched faster than the run, over by itself with the key still
/// held) and a jump off a 6 m wall (thrown back from it, once per face). Drives the real input actions, so it tests the whole path from the button to the
/// pull-up; exits non-zero if any verdict is wrong.
/// </summary>
public partial class MantleProbe : Node
{
    private readonly IWorldGround? _terrain;   // null on --world flat
    private readonly WorldOrigin _origin;
    private FootPlayer? _player;
    private StaticBody3D? _block, _ceiling;
    private int _case;
    private double _t, _wait, _up;
    private bool _anchored;
    private float _ground, _highest;
    private bool _ok = true;
    // a jump lifts the feet ~0.9 m and the hands reach 2.1 m above them: ~3 m is the limit.
    // Ceiling 0 = open sky.
    private static readonly (float Block, float Ceiling, bool Climb)[] Cases =
    {
        (1.4f, 0, true), (2.8f, 0, true), (3.6f, 0, false),
        (1.4f, 2.6f, false),   // a car roof under a garage ceiling
        (2.5f, 2.5f, false),   // a wall up to a room's ceiling
        (1.4f, 3.5f, true),    // room enough to stand on it
    };

    public MantleProbe(IWorldGround? ground, WorldOrigin origin)
    {
        _terrain = ground;
        _origin = origin;
    }

    public static bool Requested() => CmdArgs.Has("--mantlecheck");

    public override void _PhysicsProcess(double delta)
    {
        _wait += delta;
        if (_wait > 120) { GD.Print("[mantle] TIMEOUT"); Finish(2); return; }

        var (e, n) = SpawnPoint.ParseTarget();
        var at = _origin.ToWorld(e, n, 0);

        if (_player == null)
        {
            if (!_anchored) { _anchored = true; TestWorld.AnchorEarthTarget(this, _terrain, _origin, e, n); }
            if (!TestWorld.TryGround(_terrain, at, out _ground)) return;
            _player = new FootPlayer { Name = "Probe", Terrain = _terrain };
            AddChild(_player);
            _terrain?.AddAnchor(_player, collision: true);
            var from = new Vector3(at.X, _ground + 1f, at.Z);
            if (_terrain == null) _player.DebugLaunch(from, Vector3.Zero);   // no terrain to be put down on
            else _player.GlobalPosition = from;
            return;
        }
        if (_case == Cases.Length) { Slide(at, (float)delta); return; }
        if (_case > Cases.Length) { WallJump((float)delta); return; }
        if (_block == null)
        {
            // each case starts standing still on the ground
            if (_terrain?.HasCollisionAt(at) == false || !_player.IsOnFloor()) return;
            StartCase();
            return;
        }

        _t += delta;
        _highest = Mathf.Max(_highest, _player.GlobalPosition.Y - _blockBase);
        // up: the pull-up holds the body still, then lets it run on over the top
        if (_up == 0 && _highest > Cases[_case].Block && _player.Velocity.Z < -1f) _up = _t;
        // walk at it, press jump just short of it, and again once on top (into the ceiling): as the pull-up ends,
        // when that press must not kick off the face just climbed. Then stop: the block is 3 m deep
        double again = _up > 0 ? _up : 1.4;
        if (_t > 0.05 && _t < again + 0.1) Input.ActionPress(PlayerInput.MoveForward);
        else Input.ActionRelease(PlayerInput.MoveForward);
        if ((_t > 0.55 && _t < 0.65) || (_t >= again && _t < again + 0.1)) Input.ActionPress(PlayerInput.Jump);
        else Input.ActionRelease(PlayerInput.Jump);

        if (_t < 2.5) return;
        Input.ActionRelease(PlayerInput.MoveForward);

        var c = Cases[_case];
        float rise = _player.GlobalPosition.Y - _blockBase;
        bool onTop = Mathf.Abs(rise - c.Block) < 0.25f;
        // the head may touch the ceiling, never pass it
        bool through = c.Ceiling > 0 && _highest > c.Ceiling - 1.5f;
        bool right = onTop == c.Climb && !through;
        GD.Print($"[mantle] block {c.Block:0.0} m" + (c.Ceiling > 0 ? $" under a {c.Ceiling:0.0} m ceiling" : "")
            + $": feet {rise:+0.00;-0.00} m above its base (highest {_highest:+0.00;-0.00}) -> "
            + (through ? "THROUGH THE CEILING" : onTop ? "ON TOP" : "not on top") + (right ? "  ok" : "  WRONG"));
        _ok &= right;

        _block.QueueFree();
        _block = null;
        _ceiling?.QueueFree();
        _ceiling = null;
        _case++;
        BackToStart(at);
    }

    /// <summary>Back to the start for the next case, at rest.</summary>
    private void BackToStart(Vector3 at)
    {
        _player!.GlobalPosition = new Vector3(at.X, _ground + 0.5f, at.Z);
        _player.Velocity = Vector3.Zero;
        _t = 0;
    }

    // --- the slide and the wall jump, after the blocks ---
    private float _runSpeed, _slideTop, _slideFor, _kick;
    private int _slides, _kicks;
    private bool _wasSliding, _started;
    private Vector3 _slideFrom, _slideTo;

    /// <summary>Runs 1.5 s, then holds the slide key 4 s: one slide, faster than the run, that gives out by itself.</summary>
    private void Slide(Vector3 at, float dt)
    {
        if (!_started) { if (!_player!.IsOnFloor()) return; _started = true; _t = 0; }
        _t += dt;
        Input.ActionPress(PlayerInput.MoveForward);
        Input.ActionPress(PlayerInput.Sprint);
        float speed = MathX.FlatLength(_player!.Velocity);
        if (_t < 1.5) { _runSpeed = speed; return; }
        Input.ActionPress(PlayerInput.CrouchSlide);
        bool sliding = _player.IsSliding;
        if (sliding && !_wasSliding) { _slides++; _slideFrom = _player.GlobalPosition; }
        if (sliding) { _slideTop = Mathf.Max(_slideTop, speed); _slideFor += dt; _slideTo = _player.GlobalPosition; }
        _wasSliding = sliding;
        if (_t < 5.5) return;
        foreach (var key in new[] { PlayerInput.MoveForward, PlayerInput.Sprint, PlayerInput.CrouchSlide }) Input.ActionRelease(key);
        float far = MathX.FlatLength(_slideTo - _slideFrom);
        bool right = _slides == 1 && !sliding && _slideTop > _runSpeed + 1f && _slideFor < 3.1f;
        GD.Print(FormattableString.Invariant($"[mantle] slide out of a {_runSpeed:F2} m/s run: {_slides} slide, {_slideTop:F2} m/s at most, {_slideFor:F2} s, {far:F2} m{(right ? "  ok" : "  WRONG")}"));
        _ok &= right;
        _started = false;
        _case++;
        BackToStart(at);
    }

    /// <summary>Walks at a 6 m wall and presses jump four times: one kick off the face, thrown back from it, and no second.</summary>
    private void WallJump(float dt)
    {
        if (!_started)
        {
            if (!_player!.IsOnFloor()) return;
            _started = true;
            _t = 0;
            var p = _player.GlobalPosition;
            _block = new StaticBody3D();
            _block.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(4, 6, 3) } });
            _block.Position = new Vector3(p.X, p.Y + 3f, p.Z - 1.6f - 1.5f);
            AddChild(_block);
        }
        _t += dt;
        Input.ActionPress(PlayerInput.MoveForward);
        // off the ground at the wall, then a press every 0.2 s in the air
        bool press = _t > 1.0 && _t < 1.8 && (_t - 1.0) % 0.2 < 0.1;
        if (press) Input.ActionPress(PlayerInput.Jump);
        else Input.ActionRelease(PlayerInput.Jump);
        float back = _player!.Velocity.Z;
        if (back > 3f && _kick <= 3f) _kicks++;
        _kick = back;
        _highest = Mathf.Max(_kicks > 0 ? _highest : 0f, back);
        if (_t < 2.5) return;
        Input.ActionRelease(PlayerInput.MoveForward);
        bool right = _kicks == 1 && _highest > 4f;
        GD.Print(FormattableString.Invariant($"[mantle] wall jump: {_kicks} off one face, thrown back at {_highest:F2} m/s{(right ? "  ok" : "  WRONG")}"));
        _ok &= right;
        GD.Print(_ok ? "[mantle] RESULT: ok" : "[mantle] RESULT: FAILED");
        Finish(_ok ? 0 : 1);
    }

    private float _blockBase;

    private void StartCase()
    {
        var c = Cases[_case];
        var p = _player!.GlobalPosition;
        _blockBase = p.Y;
        _highest = 0;
        _up = 0;
        // 1.6 m ahead along -Z, which is where the player faces at spawn
        _block = new StaticBody3D();
        _block.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(4, c.Block, 3) } });
        _block.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(4, c.Block, 3) } });
        // placed before it is added: a body added at the origin shoves the player standing there
        _block.Position = new Vector3(p.X, p.Y + c.Block * 0.5f, p.Z - 1.6f - 1.5f);
        AddChild(_block);
        if (c.Ceiling > 0)
        {
            // as InteriorNode builds it: a single face (seen from below), solid from both sides
            const float r = 8f;
            _ceiling = new StaticBody3D();
            _ceiling.AddChild(new CollisionShape3D
            {
                Shape = new ConcavePolygonShape3D
                {
                    Data = new[]
                    {
                        new Vector3(-r, 0, -r), new Vector3(r, 0, -r), new Vector3(r, 0, r),
                        new Vector3(-r, 0, -r), new Vector3(r, 0, r), new Vector3(-r, 0, r),
                    },
                    BackfaceCollision = true,
                },
            });
            _ceiling.Position = new Vector3(p.X, p.Y + c.Ceiling, p.Z);
            AddChild(_ceiling);
        }
        _t = 0;
    }

    private void Finish(int code)
    {
        Input.ActionRelease(PlayerInput.MoveForward);
        Input.ActionRelease(PlayerInput.Jump);
        Input.ActionRelease(PlayerInput.Sprint);
        Input.ActionRelease(PlayerInput.CrouchSlide);
        SetPhysicsProcess(false);
        GetTree().Quit(code);
    }
}
