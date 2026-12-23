using Godot;
using UnitSport.Core;

namespace UnitSport.World;

/// <summary>
/// <c>--airportsitescheck CODE</c> (#2580, <c>tools/airportsitesnetcheck.sh</c>): a client with no airport of its own is given its
/// server's networks. The debug view is switched on before they come, as a reader that loaded once: it must have them too.
/// </summary>
public partial class AirportSitesCheck : Node
{
    public static bool Requested => CmdArgs.Has("--airportsitescheck");

    private int _failures;

    private void Expect(bool ok, string what)
    {
        GD.Print($"[airportsitescheck] {(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) _failures++;
    }

    // on both clocks: a starved machine passes a minute with little game time
    private async Task<bool> Until(Func<bool> condition, double seconds)
    {
        ulong end = Time.GetTicksMsec() + (ulong)(seconds * 1000);
        double gameEnd = GameClock.Now + seconds;
        while (!condition())
        {
            if (Time.GetTicksMsec() > end && GameClock.Now > gameEnd) return false;
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }
        return true;
    }

    public override async void _Ready()
    {
        string code = CmdArgs.Value("--airportsitescheck") ?? "";
        // what this copy has by itself: its region folders
        var own = TerrainPaths.FindRegionDirs().SelectMany(AirportSites.Read).Select(s => s.Code).ToList();
        Expect(!own.Contains(code), $"{code} is not on this copy's disk ({own.Count} networks are)");
        AirportDebug? view = null;
        Expect(await Until(() => (view = GetTree().Root.FindChild("AirportDebug", recursive: true, owned: false) as AirportDebug) != null, 60), "the debug view is there");
        if (view != null) view.On = true;
        Expect(await Until(() => AirportSites.Served.Any(s => s.Code == code), 120), $"the server's networks came: {string.Join(", ", AirportSites.Served.Select(s => s.Code))}");
        var all = await AirportSites.LoadAsync(null);
        var site = all.FirstOrDefault(s => s.Code == code);
        Expect(site is { Stands.Count: > 0, Taxi.Nodes.Count: > 0 }, $"a reader that asks now gets {code}: {site?.Stands.Count} stands, {site?.Taxi.Nodes.Count} taxi nodes, {site?.Terminals.Count} terminals");
        Expect(await Until(() => view!.Known.Any(s => s.Code == code), 30), $"a reader that was there before has it too ({view?.Known.Count} networks)");
        GD.Print(_failures == 0 ? "[airportsitescheck] RESULT: ok" : $"[airportsitescheck] RESULT: FAILED ({_failures})");
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }
}
