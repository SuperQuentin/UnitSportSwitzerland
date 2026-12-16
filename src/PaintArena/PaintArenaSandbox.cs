using System;
using System.IO;
using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.PaintArena;

/// <summary>
/// <c>--world flat --paintarena[,dir] [--paintdemo]</c> (#2408): the Dorfplatz with a light and the local player standing at
/// spawn A, to walk in. <c>--paintdemo</c> paints some splats of both teams first. With <c>,dir</c> (convention of the model
/// viewer's <c>--models,dir</c>) it takes four pictures, <c>dir/&lt;renderer&gt;_{overhead,spawn,wall,middle}.png</c>, and quits.
/// The arena stands 100 m up, clear of the flat world's plane.
/// </summary>
public partial class PaintArenaSandbox : Node3D
{
    public static bool Requested() => CmdArgs.FlagWithShot("--paintarena").Requested;

    private const float ArenaY = 100f;

    private readonly string? _shotDir = CmdArgs.FlagWithShot("--paintarena").Shot;
    private ArenaNode _arena = null!;
    private FootPlayer? _player;
    private Camera3D? _camera;
    private int _view, _wait;
    private double _told;
    private uint _rng = 88172645u;
    private double _applyMs;
    private int _applied;
    private readonly bool _bench = CmdArgs.Has("--paintbench");

    private static readonly (string Name, Vector3 At, Vector3 Look)[] Views =
    [
        ("overhead", new Vector3(0, 40, 14), new Vector3(0, 0, -1)),
        ("spawn", new Vector3(-21.5f, 3.1f, 0), new Vector3(-8, 1.2f, 0)),
        ("wall", new Vector3(10.6f, 1.6f, -9.6f), new Vector3(7, 0.6f, -6)),
        ("middle", new Vector3(1, 6.5f, 13), new Vector3(0, 0.6f, -2)),
    ];

    public override void _Ready()
    {
        MouseCapture.Disabled = false;
        if (GetParent()?.GetNodeOrNull<DirectionalLight3D>("Sun") is { } sun)
        {
            sun.ShadowEnabled = true;
            sun.LightEnergy = 0.8f;
            sun.ShadowBias = 0.05f;
            sun.ShadowNormalBias = 1.5f;
            sun.DirectionalShadowMaxDistance = 90f;
            sun.RotationDegrees = new Vector3(-52, -35, 0);
        }
        _arena = ArenaNode.Create(ArenaLayout.Dorfplatz());
        AddChild(_arena);
        _arena.Position = new Vector3(0, ArenaY, 0);
        if (CmdArgs.Has("--paintdemo")) Demo();
        GD.Print($"[paintarena] {_arena.Layout.Boxes.Count} boxes, {_arena.Grid.Panels.Count} panels, atlas {_arena.Grid.Width} x {_arena.Grid.Height} "
            + $"({_arena.Grid.Cells.Length} bytes), renderer {RenderingServer.GetCurrentRenderingMethod()}");
        if (_shotDir != null)
        {
            Directory.CreateDirectory(_shotDir);
            _camera = new Camera3D { Fov = 62f, Far = 400f };
            AddChild(_camera);
            _camera.MakeCurrent();
            return;
        }
        var spawn = _arena.Layout.SpawnsA[0];
        _player = new FootPlayer { Name = "Player" };
        AddChild(_player);
        _player.GlobalPosition = _arena.ToWorld(spawn.Position) + Vector3.Up * 0.3f;
        _player.Rotation = new Vector3(0, spawn.Yaw, 0);
        _player.DebugLaunch(_player.GlobalPosition, Vector3.Zero);
        // the match: marker, dive, swim, climb, dummies, HUD (#2408); without the HUD for the paint-only pictures
        PaintPlay.Attach(_player, _arena);
        MouseCapture.Capture();
    }

    /// <summary>Splats of both teams: a scatter over the floor, and the corners the pictures look at.</summary>
    private void Demo()
    {
        uint x = 2463534242u;
        uint Next() { x ^= x << 13; x ^= x >> 17; x ^= x << 5; return x; }
        for (int i = 0; i < 46; i++)
        {
            float px = (Next() % 4400) / 100f - 22f, pz = (Next() % 2800) / 100f - 14f;
            bool flip = Next() % 100 < 14;
            var team = (px < 0) != flip ? PaintTeam.A : PaintTeam.B;
            _arena.Paint(Splat.At(new Vector3(px, 0f, pz), 0.9f + (Next() % 170) / 100f, team, (ushort)Next()));
        }
        // the middle's corner, both ways round, and both teams' walls
        _arena.Paint(Splat.At(new Vector3(7.2f, 0.6f, -6.2f), 2.2f, PaintTeam.A, 11));
        _arena.Paint(Splat.At(new Vector3(-7.2f, 0.6f, 6.2f), 2.2f, PaintTeam.B, 12));
        _arena.Paint(Splat.At(new Vector3(-21.7f, 1.6f, -14f), 2.5f, PaintTeam.A, 13));
        _arena.Paint(Splat.At(new Vector3(21.7f, 1.6f, 14f), 2.5f, PaintTeam.B, 14));
        _arena.Paint(Splat.At(new Vector3(-0.8f, 0f, 7.5f), 2f, PaintTeam.A, 15));
        _arena.Paint(Splat.At(new Vector3(1.7f, 0f, 7.5f), 2f, PaintTeam.B, 16));
        _arena.Paint(Splat.At(new Vector3(-3f, 1.25f, 0f), 2.4f, PaintTeam.A, 17));
        _arena.Paint(Splat.At(new Vector3(3f, 1.25f, 0f), 2.4f, PaintTeam.B, 18));
        GD.Print($"[paintarena] demo: A {_arena.Grid.Count(PaintTeam.A)} B {_arena.Grid.Count(PaintTeam.B)} of {_arena.Grid.ScoringCells} scoring cells");
    }

    public override void _Process(double delta)
    {
        if (_camera == null)
        {
            // once settled, say where the player stands, in arena coordinates (it should be on spawn A's platform)
            if (_player != null && (_told += delta) > 3.0 && _told < 100.0)
            {
                var local = _arena.ToLocal(_player.GlobalPosition);
                GD.Print($"[paintarena] player at local {local.X:F1}, {local.Y:F2}, {local.Z:F1}, on floor {_player.IsOnFloor()}");
                _told = 100.0;
            }
            return;
        }
        if (_bench) { Bench(); return; }
        if (_view >= Views.Length) { Report(); GetTree().Quit(); return; }
        var v = Views[_view];
        _camera.GlobalPosition = _arena.ToWorld(v.At);
        _camera.LookAt(_arena.ToWorld(v.Look), Vector3.Up);
        if (++_wait < 8) return;   // frames for the upload, the shadow maps and the shader to settle
        _wait = 0;
        RenderingServer.FramePostDraw += Save;
        void Save()
        {
            RenderingServer.FramePostDraw -= Save;
            string path = Path.Combine(_shotDir!, $"{RenderingServer.GetCurrentRenderingMethod()}_{v.Name}.png");
            GD.Print(GetViewport().GetTexture().GetImage().SavePng(path) == Error.Ok ? $"[paintarena] wrote {path}" : $"[paintarena] FAILED to write {path}");
        }
        _view++;
    }

    /// <summary>--paintbench: a 2.5 m splat every frame for 300 frames, the cost of Apply and of the upload it causes.</summary>
    private void Bench()
    {
        uint Next() { _rng ^= _rng << 13; _rng ^= _rng >> 17; _rng ^= _rng << 5; return _rng; }
        _camera!.GlobalPosition = _arena.ToWorld(Views[0].At);
        _camera.LookAt(_arena.ToWorld(Views[0].Look), Vector3.Up);
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var at = new Vector3((Next() % 4400) / 100f - 22f, 0f, (Next() % 2800) / 100f - 14f);
        _arena.Paint(Splat.At(at, 2.5f, (Next() & 1) == 0 ? PaintTeam.A : PaintTeam.B, (ushort)Next()));
        _applyMs += System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        if (++_applied < 300) return;
        GD.Print($"[paintarena] bench: {_applied} splats of 2.5 m, Apply {_applyMs / _applied * 1000:F1} us each; A {_arena.Grid.Count(PaintTeam.A)} B {_arena.Grid.Count(PaintTeam.B)}");
        Report();
        GetTree().Quit();
    }

    private void Report() =>
        GD.Print($"[paintarena] texture uploads {_arena.Uploads}, {(_arena.Uploads == 0 ? 0 : _arena.UploadMs / _arena.Uploads):F3} ms each");
}
