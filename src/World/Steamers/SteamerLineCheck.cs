using System.Threading.Tasks;
using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.World.Steamers;

/// <summary>
/// <c>--steamerlinecheck [shots]</c> (#379): the timetabled steamers on a real boat line, offline (the game is its own
/// server). The player stands at the first landing (<c>--at</c>); the line's first steamer comes on the water; once it lies
/// alongside, the player walks onto its upper deck (a passenger) and rides it landing to landing. Passes when it comes
/// alongside <see cref="Arrivals"/> times with the passenger still aboard, never aground, never more than
/// <see cref="MaxOff"/> m off its route, and every arrival after the first within <see cref="MaxLate"/> s of the
/// timetable. With <c>--steamers-per-line 2</c> the second one sails the same round half a period later: both are checked,
/// and their distance apart logged. <c>shots</c> (windowed): PNGs of the steamers under way in <c>--shots-dir</c>
/// (default <c>test_output/steamers</c>). Use <c>--checkspeed 4</c>: a round is 45 timetable minutes.
/// </summary>
public partial class SteamerLineCheck : Node
{
    public static bool Requested => CmdArgs.Has("--steamerlinecheck");

    public const int Arrivals = 3;
    public const float MaxOff = 60f;
    public const double MaxLate = 240;

    private readonly Func<FootPlayer?> _local;
    private readonly bool _shots;
    /// <summary><c>nopassenger</c>: nobody boards (the round trip, timing and spacing alone).</summary>
    private readonly bool _passenger;
    private readonly string _dir;
    private int _failures;
    private Camera3D? _cam;
    private int _stuckShots;

    public SteamerLineCheck(Func<FootPlayer?> local)
    {
        Name = "SteamerLineCheck";
        _local = local;
        string role = CmdArgs.Value("--steamerlinecheck", notFlag: true) ?? "";
        _shots = role.Contains("shots") && DisplayServer.GetName() != "headless";
        _passenger = !role.Contains("nopassenger");
        _dir = CmdArgs.Value("--shots-dir") ?? "res://test_output/steamers";
    }

    public override void _Ready() => _ = Run();

    private static void Log(string s) => GD.Print($"[steamerlinecheck] {s}");

    private void Expect(bool ok, string what)
    {
        Log($"{(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) _failures++;
    }

    private async Task<bool> Until(Func<bool> cond, double seconds)
    {
        double end = Time.GetTicksMsec() / 1000.0 + seconds;
        while (!cond())
        {
            if (Time.GetTicksMsec() / 1000.0 > end) return false;
            await ToSignal(GetTree().CreateTimer(0.2, processAlways: true, processInPhysics: false, ignoreTimeScale: true), SceneTreeTimer.SignalName.Timeout);
        }
        return true;
    }

    private async Task Run()
    {
        try { await Steps(); }
        catch (Exception e)
        {
            GD.PrintErr(e.ToString());
            _failures++;
        }
        SteamerService.WatchAll = false;
        GD.Print(_failures == 0 ? "RESULT: ok" : $"RESULT: FAILED ({_failures})");
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }

    private async Task Steps()
    {
        if (!await Until(() => SteamerService.Instance is { Vessels.Count: > 0 }, 120))
        {
            Expect(false, "a boat line with steamers (transit_lines.json or --steamer-lines)");
            return;
        }
        // the client starts in the fly camera: on foot, at the landing
        int tries = 0;
        if (!await Until(() =>
            {
                if (_local() is { } p && p.IsOnFloor()) return true;
                if (_local() == null && tries++ % 25 == 12)
                {
                    Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = true });
                    Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = false });
                }
                return false;
            }, 300))
        {
            Expect(false, "the player on foot at the landing");
            return;
        }
        var service = SteamerService.Instance!;
        var me = _local()!;
        var first = service.Vessels[0];
        Log($"{service.Vessels.Count} steamers; following {first.Label} on {first.Line.Name}, every {first.Line.PeriodS / 60} min");
        if (CmdArgs.Double("--checkspeed") is double speed && speed > 0)
        {
            GetParent().GetNodeOrNull<Net.ChatManager>(Net.ChatManager.NodeName)?.Send(FormattableString.Invariant($"/speed {speed}"));
            Log($"the simulation at x{speed}");
        }

        var arrivals = new List<(SteamerService.Vessel V, string Landing, double Late)>();
        service.Arrived += (v, landing, late) => arrivals.Add((v, landing, late));

        Expect(await Until(() => first.Captain != null, 240), $"{first.Label} on the water near the player");
        if (first.Captain == null) return;
        // board it at a landing: wait until it lies alongside, then onto its upper deck aft (a shot from above if it sticks)
        bool stuckShot = false;
        Expect(await Until(() =>
        {
            if (_shots && !stuckShot && (first.Stucks > 0 || first.HeldFast > 0) && first.Ship != null)
            {
                stuckShot = true;
                _ = Shot(first, "steamer_stuck.png", above: true);
            }
            return first.Alongside && first.Ship != null;
        }, 1800), $"{first.Label} alongside a landing");
        var visual = first.Captain.Body.Visual;
        if (visual == null) { Expect(false, "the steamer drawn"); return; }
        // the check watches every steamer, as players near them would keep them on the water (the second one for the shots)
        SteamerService.WatchAll = true;
        if (!_passenger) Log("nobody boards (nopassenger)");
        else
        {
        me.Velocity = Vector3.Zero;
        me.StepAboardAt(visual.GlobalTransform * BoatMeshBuilder.Flip(new Vector3(0f, SteamerMeshBuilder.UpperY + 0.1f, SteamerMeshBuilder.Z(55f))));
        Expect(await Until(() => me.Aboard, 10), $"the player aboard ({me.DeckOn})");
        }
        int boardedAt = arrivals.Count(a => a.V == first);

        bool shot = false;
        bool ok = await Until(() =>
        {
            if (_shots && first.Stucks > _stuckShots && first.Ship != null)
            {
                _stuckShots = first.Stucks;
                if (_stuckShots == 1 || _stuckShots == 3) _ = Shot(first, $"steamer_stuck_{_stuckShots}.png", above: true);
            }
            if (_shots && !shot && first.Ship is { } s && new Vector2(s.State.Velocity.X, s.State.Velocity.Z).Length() > 3f)
            {
                shot = true;
                _ = Shot(first, "steamer_under_way.png", above: false);
            }
            return arrivals.Count(a => a.V == first) >= boardedAt + Arrivals || _passenger && !me.Aboard;
        }, 3 * 3600);
        var mine = arrivals.Where(a => a.V == first).ToList();
        Expect(ok && (!_passenger || me.Aboard), $"{Arrivals} landings{(_passenger ? " with the passenger aboard" : "")} ({mine.Count - boardedAt} made, aboard {me.Aboard})");
        for (int i = 0; i < mine.Count; i++)
            Expect(i == 0 || Math.Abs(mine[i].Late) <= MaxLate, $"{mine[i].V.Label} at {mine[i].Landing}: {mine[i].Late:F0} s late");
        foreach (var v in service.Vessels)
        {
            Expect(v.AgroundSteps == 0, $"{v.Label} never aground ({v.AgroundSteps} steps)");
            Expect(v.MaxOff <= MaxOff, $"{v.Label} at most {v.MaxOff:F0} m off its route");
        }
        if (service.Vessels.Count > 1 && service.Vessels[1].Ship is { } other && first.Ship is { } mineShip)
            Log($"the two steamers {mineShip.State.Position.DistanceTo(other.State.Position):F0} m apart");
    }

    /// <summary>A PNG of the steamer under way, from off its beam and above, after a few seconds more.</summary>
    private async Task Shot(SteamerService.Vessel v, string file, bool above)
    {
        if (!above) await Until(() => false, 8);
        if (v.Ship is not { } ship) return;
        AddChild(_cam = new Camera3D { Name = "SteamerLineCamera", Fov = 55f, Far = 6000f });
        var pos = ship.State.Position;
        var fwd = ship.State.Attitude * Vector3.Forward;
        var side = fwd.Cross(Vector3.Up).Normalized();
        _cam.GlobalPosition = above ? pos + Vector3.Up * 130f - fwd * 5f : pos + side * 140f - fwd * 60f + Vector3.Up * 45f;
        _cam.LookAt(pos + Vector3.Up * 4f, above ? fwd : Vector3.Up);
        _cam.MakeCurrent();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(_dir));
        string path = ProjectSettings.GlobalizePath($"{_dir}/{file}");
        GetViewport().GetTexture().GetImage().SavePng(path);
        Log($"shot {path}");
        _cam.QueueFree();
        _cam = null;
    }
}
