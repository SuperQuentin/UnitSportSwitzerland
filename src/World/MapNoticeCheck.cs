using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Leaves;

namespace UnitSport.World;

/// <summary>
/// <c>--mapnoticecheck only|other|airport|none</c> (#3187, <c>tools/mapnoticecheck.sh</c>): a client whose own map is not its server's is told
/// so where it stands: by ground only it has, by another build of it, or by an airport only it knows; one without a map of its own is told nothing.
/// </summary>
public partial class MapNoticeCheck : Node
{
    public static bool Requested => CmdArgs.Has("--mapnoticecheck");

    private async Task<bool> Until(Func<bool> condition, double seconds)
    {
        ulong end = Time.GetTicksMsec() + (ulong)(seconds * 1000);
        while (!condition())
        {
            if (Time.GetTicksMsec() > end) return false;
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }
        return true;
    }

    public override async void _Ready()
    {
        string want = CmdArgs.Value("--mapnoticecheck") ?? "";
        MapNotice? notice = null;
        bool ok = await Until(() => (notice = MapNotice.Instance) is { Compared: true }, 180);
        GD.Print($"[mapnoticecheck] {(ok ? "ok  " : "FAIL")} the two maps were compared");
        if (ok)
        {
            // where the player stands is looked at at least once after that, whatever is found
            int looks = notice!.Looks;
            ok = await Until(() => notice.Told != null || want == "none" && notice.Looks > looks + 1, 60) && (notice.Told ?? "none") == want;
            GD.Print($"[mapnoticecheck] {(ok ? "ok  " : "FAIL")} told: {notice.Told ?? "none"}, wanted: {want}");
        }
        GD.Print($"[mapnoticecheck] RESULT: {(ok ? "ok" : "FAILED")}");
        GetTree().Quit(ok ? 0 : 1);
    }
}
