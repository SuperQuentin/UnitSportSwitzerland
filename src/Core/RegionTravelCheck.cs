using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Core;

/// <summary>
/// <c>--regiontravelcheck [NAME]</c> (#2236, Ontario P7c): the play bar of a region published beside the leaves
/// (<c>regions/&lt;name&gt;/</c>, <c>tools/publish-region.sh</c>), reached the way a player does from a normal launch. The
/// world starts where it would; the place search opens on the Map action (M, the quick menu's Map on a pad, the wrist
/// menu in VR); "London" (or NAME) is typed into its box and Enter pressed. The first row must be the region's place
/// (its own <c>places.json</c>, a province or state after its name), and the jump must land within 0.01° of it, standing
/// on the ground, on a leaf whose rules profile is the region's (only real leaves carry one). No <c>--leaves</c> or
/// <c>--chunks</c> needed: the chunk folder is the copy's usual one (<c>terrain_location.json</c>), the leaves its
/// <c>_cube</c> sibling. Logs <c>[regiontravel]</c>; <c>RESULT: ok</c> or <c>FAILED</c>.
/// </summary>
public partial class RegionTravelCheck : Node
{
    public static bool Requested => CmdArgs.Has("--regiontravelcheck");

    private readonly ClientWorld _world;
    private readonly WorldOrigin _origin;
    private int _failed;
    private bool _arrived;

    public RegionTravelCheck(ClientWorld world, WorldOrigin origin)
    {
        _world = world;
        _origin = origin;
        Name = "RegionTravelCheck";
    }

    public override void _Ready()
    {
        Teleporter.Arrived += OnArrived;
        _ = Run();
    }

    public override void _ExitTree() => Teleporter.Arrived -= OnArrived;

    private void OnArrived() => _arrived = true;

    private static void Log(string what) => GD.Print(string.Create(CultureInfo.InvariantCulture, $"[regiontravel] {what}"));

    private async Task Frames(double realSeconds)
    {
        double until = RealClock.Now + realSeconds;
        while (RealClock.Now < until) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    /// <summary>
    /// Waits on the wall clock (the ground is built on threads) until the ground is under the active body: a body that walks
    /// standing on it, a flying camera (a headless launch keeps it, #2251) once the same height over it holds for 2 s.
    /// </summary>
    private async Task<float> Standing(double seconds)
    {
        double until = RealClock.Now + seconds, steadySince = double.NaN;
        float over = float.NaN, last = float.NaN;
        while (RealClock.Now < until)
        {
            if (Teleporter.Instance?.ActiveTarget() is { } t && _world.GroundForChecks?.TryGetSurface(t.GlobalPosition, out float y) == true)
            {
                over = t.GlobalPosition.Y - y;
                if (t is CharacterBody3D body)
                {
                    if (over is > -0.6f and < 2.5f && body.IsOnFloor()) return over;
                }
                else
                {
                    if (float.IsNaN(last) || System.Math.Abs(over - last) > 0.5f) steadySince = RealClock.Now;
                    else if (RealClock.Now - steadySince > 2) return over;
                    last = over;
                }
            }
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        return over;
    }

    /// <summary>#2251: the process's working set and the managed heap after a full collection (what a jump left held), MB.</summary>
    private static void LogMemory(string when)
    {
        System.GC.Collect();
        System.GC.WaitForPendingFinalizers();
        System.GC.Collect();
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        Log($"memory {when}: working set {self.WorkingSet64 >> 20} MB (peak {self.PeakWorkingSet64 >> 20} MB), managed {System.GC.GetTotalMemory(false) >> 20} MB after a full collection");
    }

    private async Task Run()
    {
        string wanted = CmdArgs.Value("--regiontravelcheck") is { Length: > 0 } v && !v.StartsWith("--") ? v : "London";
        if (Teleporter.Instance is not { } tp || _world.FindChild("PlaceSearchUi", true, false) is not PlaceSearchUi search)
        {
            Finish("no teleporter or place search");
            return;
        }
        // a copy with no region beside its leaves has nothing to reach (a check run without the data)
        if (RegionFolders.Extra(TerrainPaths.FindLeafDir()).Count == 0)
        {
            Log($"no region beside the leaves in {TerrainPaths.FindLeafDir()}: skipped");
            GD.Print("[regiontravel] RESULT: ok (skipped)");
            GetTree().Quit(0);
            return;
        }
        // where a normal launch starts, standing
        float start = await Standing(240);
        if (tp.ActiveTarget() is not { } body) { Finish("nothing to move"); return; }
        bool walks = body is CharacterBody3D;
        LogMemory("at the start");
        var from = _origin.ToGlobal(body.GlobalPosition).Geodetic;
        Log($"start: {from.LatDeg:F4}, {from.LonDeg:F4}, {start:F1} m over the ground; leaves from {TerrainPaths.FindLeafDir()}, "
            + $"regions beside them: {string.Join(", ", RegionFolders.Extra(TerrainPaths.FindLeafDir()).Select(System.IO.Path.GetFileName))}");

        // the region's place in the copy's own index (its places.json merged with the chunk folder's)
        var place = search.Search(wanted, 1).FirstOrDefault();
        Expect(place is { Geo: not null } && place.Name.Equals(wanted, System.StringComparison.OrdinalIgnoreCase),
            place is null ? $"no place named {wanted} among {search.All.Count}" : $"{wanted} in the index: {PlaceSearchUi.Describe(place)}, of {search.All.Count} places");
        if (place?.Geo is not { } geo) { Finish($"{_failed} expectation(s) failed"); return; }

        // the Map action, as M or the quick menu's Map press it
        Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.Teleport, Pressed = true });
        await Frames(0.3);
        Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.Teleport, Pressed = false });
        await Frames(0.2);
        // adventuring (a normal launch's default), Map is the adventure map: its Town search button opens the place search
        if (!search.IsOpen && GetTree().Root.FindChild("AdventureMap", true, false) is Node map)
        {
            var town = map.FindChildren("*", nameof(Button), true, false).OfType<Button>().FirstOrDefault(b => b.Text == "Town search");
            Log($"the Map action opened the adventure map; its Town search button: {(town is null ? "missing" : "pressed")}");
            town?.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(0.3);
        }
        Expect(search.IsOpen, "the Map action opened the place search");
        var box = search.FindChildren("*", nameof(LineEdit), true, false).OfType<LineEdit>().FirstOrDefault();
        var list = search.FindChildren("*", nameof(ItemList), true, false).OfType<ItemList>().FirstOrDefault();
        if (box is null || list is null) { Finish("the place search has no box or list"); return; }
        box.Text = wanted;
        box.EmitSignal(LineEdit.SignalName.TextChanged, wanted);
        await Frames(0.2);
        Expect(list.ItemCount > 0 && list.GetItemText(0) == PlaceSearchUi.Describe(place), $"the first row: {(list.ItemCount > 0 ? list.GetItemText(0) : "none")}");

        // Enter: the first row
        _arrived = false;
        double t0 = RealClock.Now;
        box.EmitSignal(LineEdit.SignalName.TextSubmitted, wanted);
        double until = RealClock.Now + 300;
        while (!_arrived && RealClock.Now < until) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Expect(_arrived && !search.IsOpen, $"the jump arrived ({RealClock.Now - t0:F0} s) and the search closed");
        float over = await Standing(240);
        if (tp.ActiveTarget() is not { } there) { Finish("nothing arrived"); return; }
        // (what the region's ground and traffic hold once they settle)
        await Frames(20);
        LogMemory("20 s after arriving");
        var at = _origin.ToGlobal(there.GlobalPosition);
        var g = at.Geodetic;
        double dLat = System.Math.Abs(g.LatDeg - geo.Lat), dLon = System.Math.Abs(g.LonDeg - geo.Lon) * System.Math.Cos(geo.Lat * System.Math.PI / 180);
        Expect(dLat < 0.01 && dLon < 0.01, $"at {g.LatDeg:F4}, {g.LonDeg:F4} (the place {geo.Lat:F4}, {geo.Lon:F4})");
        // a walker stands on the region's ground; the flying camera a headless launch keeps arrives as high over it as it left
        Expect(walks ? over is > -0.6f and < 2.5f : System.Math.Abs(over - start) < 5f,
            $"{(walks ? "standing" : $"the flying camera over the ground as at the start ({start:F1} m)")}: {over:F2} m over the ground, {RealClock.Now - t0:F0} s after Enter");
        var rules = World.Rules.PlaceRules.KnownAt(at);
        Expect(rules is { } r && r != RulesProfileId.Switzerland,
            $"the leaf underfoot is the region's real one: rules profile {(rules is { } k ? RulesProfile.Of(k).Name : "none (the fill)")}");
        Finish(_failed == 0 ? null : $"{_failed} expectation(s) failed");
    }

    private void Expect(bool ok, string what)
    {
        if (ok) Log($"ok   {what}");
        else
        {
            _failed++;
            GD.PrintErr($"[regiontravel] FAIL {what}");
        }
    }

    private void Finish(string? fail)
    {
        if (fail == null) GD.Print("[regiontravel] RESULT: ok");
        else GD.PrintErr($"[regiontravel] RESULT: FAILED — {fail}");
        GetTree().Quit(fail == null ? 0 : 1);
    }
}
