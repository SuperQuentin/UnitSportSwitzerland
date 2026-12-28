using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Terrain;

namespace UnitSport.Birds;

/// <summary>
/// <c>godot --path . -- --cootcheck[,dir] --world fixture --chunks fixture:lake</c> (#3290): a raft of coots off the
/// lake's beach. Looking away leaves them swimming; looking at them sets the dance off (ring on the water, tune);
/// it ends by itself and they rest; a shot, or someone walking up, ends a dance and they all fly. Windowed, with a
/// folder, saves pictures of the phases there. Non-zero exit on any failure.
/// </summary>
public partial class CootProbe : Node
{
    private readonly IWorldGround _ground;
    private readonly WorldOrigin _origin;
    private readonly BirdLife _birds;
    private readonly string? _shots;
    private bool _ok = true;

    public CootProbe(IWorldGround ground, WorldOrigin origin, BirdLife birds, string? shots)
    {
        _ground = ground;
        _origin = origin;
        _birds = birds;
        _shots = shots;
    }

    public static (bool Requested, string? Shot) ParseArgs() => CmdArgs.FlagWithShot("--cootcheck");

    private void Check(bool condition, string what)
    {
        GD.Print($"[coots] {(condition ? "ok  " : "FAIL")} {what}");
        _ok &= condition;
    }

    private SignalAwaiter Frame() => ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    private async Task<bool> Until(Func<bool> done, double seconds)
    {
        for (double t = 0; t < seconds; t += GetProcessDeltaTime())
        {
            if (done()) return true;
            await Frame();
        }
        return done();
    }

    private Task Wait(double seconds) => Until(() => false, seconds);

    private List<Bird> Dancers() => _birds.Birds.Where(b => b.Dancing).ToList();

    public override async void _Ready()
    {
        _birds.AutoSpawn = false;
        var (e, n) = SpawnPoint.ParseTarget();
        var start = _origin.ToWorld(e, n, 0);
        var player = new FootPlayer { Name = "CootProbe", Terrain = _ground };
        AddChild(player);
        _ground.AddAnchor(player, collision: true);
        _birds.PlayerOverride = () => player;
        // the lake's beach: the water starts 40 m east of the course's start
        var beach = start + Vector3.Right * 28f;
        var raft = start + Vector3.Right * 52f;
        player.LeaveInterior(beach with { Y = 3000 }, 0f);
        Check(await Until(() => _ground.TryGetHeight(beach, out _) && _ground.TryGetWaterLevel(raft, out _), 30), "the lake is loaded");

        // the yaws that look east (at the raft) and west
        const float east = -Mathf.Pi * 0.5f, west = Mathf.Pi * 0.5f;
        async Task Stand(Vector3 at, float yaw)
        {
            player.LeaveInterior(at with { Y = _birds.Ground(at) + 0.5f }, 0f);
            player.Velocity = Vector3.Zero;
            player.LookYaw = yaw;
            player.LookPitch = -0.1f;
            await Until(() => player.IsOnFloor(), 3);
        }
        foreach (var b in _birds.Birds.ToList()) { b.Node.QueueFree(); _birds.Remove(b); }
        await Stand(beach, west);
        Check(_birds.SpawnRaft(raft, 7), "a raft of 7 coots on the water");
        await Wait(3);
        Check(Dancers().Count == 0, "looking away, they only swim");

        player.LookYaw = east;
        Check(await Until(() => Dancers().Count >= CootDance.MinRaft, 3), $"looking at them, they dance ({Dancers().Count})");
        var dancers = Dancers();
        if (dancers.Count > 0)
        {
            var first = dancers[0];
            double began = first.DanceStart;
            float Age() => (float)(Net.ClockSync.SimNow - began);
            Check(dancers.Count == 7 && first.DanceRadius > 0f, $"all seven, in a ring of {first.DanceRadius:F1} m");
            Check(await Until(() => _birds.TunePlaying, 1), "the tune plays");
            foreach (var (age, name) in new[] { (9f, "bob"), (24.6f, "wings"), (31.5f, "chase"), (37.3f, "finale") })
            {
                await Until(() => Age() >= age, 45);
                float worst = dancers.Max(b => Mathf.Abs(new Vector2(b.Node.GlobalPosition.X - b.DanceCentre.X, b.Node.GlobalPosition.Z - b.DanceCentre.Z).Length() - b.DanceRadius));
                Check(dancers.All(b => b.Dancing && b.State == Bird.Mode.Swimming) && worst < 0.1f, $"at {age:F0} s all on the ring (off by {worst:F2} m)");
                await Picture(first.DanceCentre, name);
            }
            Check(await Until(() => Dancers().Count == 0, 10) && Age() is > 39.5f and < 41f, $"the dance ends after {Age():F1} s");
            Check(dancers.All(b => b.State == Bird.Mode.Swimming), "and they swim on");
            await Wait(5);
            Check(Dancers().Count == 0, "still looked at, they rest");
            Check(!_birds.TunePlaying, "the tune has faded out");
        }

        // a shot ends the next raft's dance
        var second = raft + Vector3.Back * 14f;
        foreach (var b in _birds.Birds.ToList()) { b.Node.QueueFree(); _birds.Remove(b); }
        await Stand(beach, east - 0.45f);
        Check(_birds.SpawnRaft(second, 5) && await Until(() => Dancers().Count == 5, 3), $"a second raft dances ({Dancers().Count})");
        dancers = Dancers();
        _birds.Shoot(player.GlobalPosition + Vector3.Up * 1.6f, Vector3.Up, player);
        Check(dancers.Count > 0 && dancers.All(b => !b.Dancing && b.State == Bird.Mode.Flying), "a shot ends it and they all fly");

        // bolder than swimmers, but not to be walked into
        var third = raft + Vector3.Forward * 14f;
        foreach (var b in _birds.Birds.ToList()) { b.Node.QueueFree(); _birds.Remove(b); }
        await Stand(beach, east + 0.45f);
        Check(_birds.SpawnRaft(third, 5) && await Until(() => Dancers().Count == 5, 3), $"a third raft dances ({Dancers().Count})");
        dancers = Dancers();
        await Wait(CootDance.Gather + 1);
        if (dancers.Count > 0)
        {
            var centre = dancers[0].DanceCentre;
            await Stand(centre + Vector3.Left * (dancers[0].DanceRadius + 8f), east);
            await Wait(1);
            Check(dancers.All(b => b.Dancing), "they dance on with someone 8 m off");
            await Stand(centre + Vector3.Left * (dancers[0].DanceRadius + 2f), east);
            Check(await Until(() => dancers.All(b => !b.Dancing && b.State == Bird.Mode.Flying), 2), "walked up to, the whole raft flies");
        }

        GD.Print(_ok ? "[coots] RESULT: ok" : "[coots] RESULT: FAILED");
        if (_ground.HasAnchor(player)) _ground.RemoveAnchor(player);
        GetTree().Quit(_ok ? 0 : 1);
    }

    /// <summary>Windowed with a folder: the raft from a few metres, no HUD.</summary>
    private async Task Picture(Vector3 centre, string name)
    {
        if (_shots == null || DisplayServer.GetName() == "headless") return;
        var was = GetViewport().GetCamera3D();
        var cam = new Camera3D { Fov = 35f };
        AddChild(cam);
        cam.GlobalPosition = centre + new Vector3(-5.5f, 2.3f, 1.5f);
        cam.LookAt(centre + Vector3.Up * 0.2f);
        cam.MakeCurrent();
        var layers = GetTree().Root.FindChildren("*", "CanvasLayer", true, false).OfType<CanvasLayer>().Where(l => l.Visible).ToList();
        foreach (var l in layers) l.Visible = false;
        await Wait(0.15);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var dir = ProjectSettings.GlobalizePath("res://" + _shots);
        System.IO.Directory.CreateDirectory(dir);
        GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(dir, $"coots_{name}.png"));
        foreach (var l in layers) l.Visible = true;
        was?.MakeCurrent();
        cam.QueueFree();
    }
}
