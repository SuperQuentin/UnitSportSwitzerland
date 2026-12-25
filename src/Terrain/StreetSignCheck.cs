using System.IO;
using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// <c>--signcheck --chunks &lt;dir&gt; [--tiles E,N;E,N] [--signname text]</c> (#2462): the street sign plan of real tiles, no world: per tile
/// the addresses read, the name plates, house numbers and one-way / no-entry signs placed, the share of addressed buildings
/// with a number, and the first few plates in LV95 notation (where to aim a shot). RESULT ok when every town tile asked for
/// has a name plate or a number.
/// </summary>
public partial class StreetSignCheck : Node
{
    public static bool ParseArgs() => CmdArgs.Has("--signcheck");

    /// <summary>Geneva old town and Pâquis, Lausanne's centre and its residential blocks, a Valais village.</summary>
    private static readonly (int E, int N)[] Defaults = [(2500, 1117), (2500, 1118), (2538, 1152), (2537, 1151), (2585, 1112)];

    public override void _Ready()
    {
        string? dir = CmdArgs.Value("--chunks") ?? OS.GetEnvironment("CHUNKS");
        bool ok = !string.IsNullOrEmpty(dir) && Directory.Exists(dir);
        if (!ok) GD.Print("[signs] FAIL no --chunks directory");
        var tiles = CmdArgs.Value("--tiles") is { } list
            ? list.Split(';').Select(p => p.Split(',')).Select(p => (int.Parse(p[0]), int.Parse(p[1]))).ToArray()
            : Defaults;
        int towns = 0, shown = 0;
        var source = new CachingChunkSource(new LocalChunkSource(dir ?? ""));
        if (CmdArgs.Value("--signname") is { } traced)
        {
            StreetSignPlan.TraceName = traced;
            StreetSignPlan.Trace = line => GD.Print($"[signs]   trace {line}");
        }
        foreach (var (e, n) in ok ? tiles : [])
        {
            var id = new TileId(e, n);
            string bpath = Path.Combine(dir!, BuildingFormat.FileName(id)), rpath = Path.Combine(dir!, RoadFormat.FileName(id));
            string apath = Path.Combine(dir!, AddressFormat.FileName(id));
            if (!File.Exists(bpath)) { GD.Print($"[signs] skip {id}: no buildings"); continue; }
            // through the game's own chain: the cache lifts each floor to the street (#2271), which moves the window grid
            var b = source.LoadBuildingsAsync(id).GetAwaiter().GetResult()!;
            var roads = source.LoadRoadsAsync(id).GetAwaiter().GetResult();
            var addr = File.Exists(apath) ? AddressFormat.Read(apath) : null;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            // the game's doors: seated on the tile's ground and only those with a doorway (ChunkManager, DoorWarden)
            var grid = source.LoadChunkAsync(id).GetAwaiter().GetResult();
            var doors = DoorWarden.Openable(b, BuildingFootprint.ComputeDoors(b, roads, grid is { Stride: 1 } ? grid : null))
                .Select(d => new SignDoor(d.Index, d.Position, d.Outward, d.Width, d.Height, d.Slot == 0, d.Vehicle)).ToArray();
            double doorsMs = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            var grids = StreetSignBuilder.GridsOf(b.Buildings);
            var beyond = roads != null ? StreetSigns.BeyondAsync(source, id, roads, null).GetAwaiter().GetResult() : null;
            var names = roads != null ? StreetSignPlan.Names(roads, b.Buildings, addr, doors, grids, beyond) : new();
            var numbers = StreetSignPlan.Numbers(b.Buildings, addr, doors, grids);
            var posts = roads != null ? StreetSignPlan.OneWays(roads, beyond) : new();
            var zones = roads != null ? StreetSignPlan.Zones(roads, beyond) : new();   // #2523
            posts.AddRange(zones);
            double planMs = clock.Elapsed.TotalMilliseconds;
            var addressed = addr?.Entrances.Select(x => x.Egid).ToHashSet() ?? new();
            int buildingsAddressed = b.Buildings.Count(x => addressed.Contains(x.Egid));
            int junctions = roads != null ? StreetSignPlan.Junctions(roads, beyond).Count : 0;
            var body = new SignMesh();
            var ink = new SignMesh();
            var style = PlateStyle.Of(BuildingMeshBuilder.CantonOf(b));
            foreach (var p in names) StreetSignBuilder.NamePlate(p, style, body, ink);
            foreach (var p in numbers) StreetSignBuilder.NumberPlate(p, style, body, ink);
            foreach (var p in posts) StreetSignBuilder.PostPlate(p, body, ink, style);
            GD.Print($"[signs] {id} ({BuildingMeshBuilder.CantonOf(b)}): {addr?.Entrances.Length ?? 0} entrances on {addr?.Streets.Length ?? 0} streets, " +
                $"{buildingsAddressed}/{b.Buildings.Count} buildings addressed, {junctions} junctions -> {names.Count} name plates, " +
                $"{numbers.Count} numbers, {posts.Count(p => p.Kind == StreetSignKind.OneWay)} one-way, {posts.Count(p => p.Kind == StreetSignKind.NoEntry)} no-entry, " +
                $"{zones.Count} zone signs ({string.Join(" ", zones.GroupBy(z => z.Kind).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}"))}); " +
                $"{body.Triangles} + {ink.Triangles} letter triangles; doors {doorsMs:F0} ms, plan {planMs:F0} ms");
            // --signname <text>: every plate of the streets whose name holds it, else the first six
            var only = CmdArgs.Value("--signname");
            foreach (var p in only != null ? names.Where(n => n.Text.Contains(only, StringComparison.OrdinalIgnoreCase)) : names.Take(6))
            {
                // a camera 8 m out from the plate and 2 m aside, looking back at it: where a before/after shot stands
                var cam = p.Position + p.Outward * 8f + StreetSignPlan.RightOf(p.Outward) * 2f;
                GD.Print($"[signs]   name '{p.Text}' at {Lv95(id, p.Position)} ({p.Position.X:F1},{p.Position.Y:F1},{p.Position.Z:F1}) facing {Heading(p.Outward)}; aim --at {Lv95(id, cam)} yaw {Heading(p.Position - cam)}");
            }
            foreach (var p in numbers.Take(3)) GD.Print($"[signs]   number '{p.Text}' at {Lv95(id, p.Position)} facing {Heading(p.Outward)}");
            foreach (var p in posts.Where(p => p.Kind <= StreetSignKind.NoEntry).Take(4)) GD.Print($"[signs]   {p.Kind} at {Lv95(id, p.Foot)} facing {Heading(p.Facing)}");
            foreach (var p in zones.Take(8))
            {
                // a driver's eye 12 m before the sign, on the road 3 m to its left (RightOf(facing) is the drivers' right):
                // where a before/after shot stands (#2523)
                var cam = p.Foot + p.Facing * 12f - StreetSignPlan.RightOf(p.Facing) * 3f;
                GD.Print($"[signs]   {p.Kind} at {Lv95(id, p.Foot)} facing {Heading(p.Facing)}; aim --at {Lv95(id, cam)} yaw {Heading(p.Foot - cam)}");
            }
            if (addr != null && addr.Entrances.Length > 50)
            {
                towns++;
                if (names.Count + numbers.Count > 0) shown++;
            }
        }
        bool pass = ok && towns > 0 && shown == towns;
        GD.Print($"[signs] {shown}/{towns} addressed tiles show a plate or a number");
        GD.Print($"[signs] RESULT: {(pass ? "ok" : "FAILED")}");
        GetTree().Quit(pass ? 0 : 1);
    }

    private static string Lv95(TileId id, Vector3 p) => $"{id.MinE + p.X:F0},{id.MaxN - p.Z:F0} (y {p.Y:F1})";

    /// <summary>A direction as the shot queue's yaw: degrees, 0 = facing north (-Z), positive turning west.</summary>
    private static string Heading(Vector3 v) => $"{Mathf.RadToDeg(Mathf.Atan2(-v.X, -v.Z)):F0}";
}
