using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Leaves;

/// <summary>
/// <c>--pavingdoorcheck [--leaves dir] [--spots name:E,N[:R];...]</c> (#2673): does the town paving's grade cost doors? Every leaf
/// with buildings within R (600 m) of each spot, a fixed list, is prepared as the collision source does (with its neighbours),
/// once without the grade and once with it. Their doors (<see cref="LeafStand.Doors"/>, what the door index is given) are
/// compared by id: the leaf, the building and the door's place in plan (the grade moves heights only). A building with fewer doors with the grade is printed with its floor
/// both ways and where its doors went. The default spots are #2854's worst towns, Servette, Cully and Renens; the leaves
/// default to B4's. Builds no world; prints a RESULT line and exits 0, or 1 when the grade loses a door.
/// </summary>
public static class PavingDoorCheck
{
    public static bool Requested => Array.IndexOf(OS.GetCmdlineUserArgs(), "--pavingdoorcheck") >= 0;

    private const string DefaultSpots = "servette:2499506,1118630;cully:2545664,1148818;renens:2535359,1154645";

    public static int Run()
    {
        var args = OS.GetCmdlineUserArgs();
        string? Arg(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var store = LeafStore.Open(Arg("--leaves") ?? "D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube");
        bool was = LeafCollision.NoPavingGrade;
        int lostAll = 0;
        foreach (var spec in (Arg("--spots") ?? DefaultSpots).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = spec.Split(':');
            var en = p[1].Split(',').Select(s => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            double r = p.Length > 2 ? double.Parse(p[2], System.Globalization.CultureInfo.InvariantCulture) : 600;
            var keys = new SortedDictionary<string, CubeKey>();
            for (double e = en[0] - r; e <= en[0] + r; e += 40)
                for (double n = en[1] - r; n <= en[1] + r; n += 40)
                {
                    var key = CubeKey.FromEcef(SwissGeodesy.ToEcef(e, n, 500), LeafFrames.LeafLevel);
                    if (store.Get(key) is { Heights: not null, Buildings.Buildings.Count: > 0 }) keys[key.ToString()] = key;
                }
            int off = 0, on = 0, lost = 0, gained = 0, moved = 0, fewer = 0, more = 0;
            var wallMoves = new List<float>();
            var lines = new List<string>();
            foreach (var key in keys.Values)
            {
                var content = store.Get(key)!;
                LeafCollision.NoPavingGrade = true;
                Interiors.StreetShops.Why = new();
                var sa = LeafCollision.Prepare(content, k => store.Get(k)?.Roads, neighbours: k => store.Get(k)).Stand;
                var a = Doors(sa);
                var fa = Floors(sa);
                var whyA = Interiors.StreetShops.Why;
                LeafCollision.NoPavingGrade = false;
                Interiors.StreetShops.Why = new();
                var sb = LeafCollision.Prepare(content, k => store.Get(k)?.Roads, neighbours: k => store.Get(k)).Stand;
                var b = Doors(sb);
                var fb = Floors(sb);
                var whyB = Interiors.StreetShops.Why;
                Interiors.StreetShops.Why = null;
                off += a.Count;
                on += b.Count;
                lost += a.Keys.Count(id => !b.ContainsKey(id));
                gained += b.Keys.Count(id => !a.ContainsKey(id));
                moved += a.Count(kv => b.TryGetValue(kv.Key, out var d1) && d1.At.DistanceTo(kv.Value.At) > 0.05f);
                // a building's doors counted both ways: fewer with the grade is a door lost, wherever along its walls it stood
                var ca = a.Values.GroupBy(d => d.Building).ToDictionary(g => g.Key, g => g.ToList());
                var cb = b.Values.GroupBy(d => d.Building).ToDictionary(g => g.Key, g => g.ToList());
                foreach (var (bi, da) in ca)
                {
                    var db = cb.GetValueOrDefault(bi) ?? [];
                    if (db.Count >= da.Count) continue;
                    fewer += da.Count - db.Count;
                    var gone = da.Where(d => !db.Any(x => x.At.DistanceTo(d.At) < 1.5f)).ToList();
                    lines.Add($"{key} #{bi} ({da[0].What}): {da.Count} -> {db.Count} doors; floor {fa[bi].Floor:F2} -> {fb[bi].Floor:F2} (lift {fa[bi].Lift:F2} -> {fb[bi].Lift:F2}), base {fa[bi].Base:F2}; "
                        + string.Join(", ", gone.Take(3).Select(d => $"gone at {d.At.X:F1},{d.At.Z:F1} sill {d.At.Y:F2}, ground at the wall {d.Wall:F2} -> {Ground(sb, d.At):F2}, 0.8 m out {d.Front:F2} -> {Ground(sb, d.At + d.Out * 0.8f):F2}")));
                    string Why(System.Collections.Concurrent.ConcurrentDictionary<string, string> w) =>
                        string.Join(" | ", w.Where(kv => kv.Key.EndsWith("_" + bi)).Select(kv => kv.Value));
                    lines.Add($"    why without: {Why(whyA)}");
                    lines.Add($"    why with:    {Why(whyB)}");
                    wallMoves.AddRange(gone.Select(d => Math.Abs(Ground(sb, d.At) - d.Wall)));
                }
                foreach (var (bi, db) in cb) more += Math.Max(0, db.Count - (ca.GetValueOrDefault(bi)?.Count ?? 0));
            }
            lostAll += fewer;
            GD.Print($"[pavingdoorcheck] {p[0]}: {keys.Count} leaves with buildings within {r:F0} m; doors without the grade {off}, with it {on}; "
                + $"by building: {fewer} fewer, {more} more; by place (0.5 m): {lost} gone, {gained} new, {moved} sills moved over 5 cm");
            foreach (var l in lines.Take(36)) GD.Print($"[pavingdoorcheck]   {l}");
            if (wallMoves.Count > 0)
            {
                wallMoves.Sort();
                GD.Print($"[pavingdoorcheck]   the ground at the wall under the lost doors moved: median {wallMoves[wallMoves.Count / 2] * 100:F0} cm, max {wallMoves[^1] * 100:F0} cm, over 10 cm {wallMoves.Count(m => m > 0.1f)} of {wallMoves.Count}");
            }
        }
        LeafCollision.NoPavingGrade = was;
        GD.Print($"[pavingdoorcheck] RESULT {(lostAll == 0 ? "PASS" : "FAIL")} {lostAll} door(s) lost with the grade");
        return lostAll == 0 ? 0 : 1;
    }

    private record struct Door(int Building, Vector3 At, Vector3 Out, float Wall, float Front, string What);

    private static float Ground(LeafStand stand, Vector3 at)
    {
        var (e, n) = stand.Buildings!.Id.Global(at.X, at.Z);
        return (float)stand.Grid.SampleMeshHeight(e, n);
    }

    private static Dictionary<int, (float Floor, float Lift, float Base)> Floors(LeafStand stand) =>
        stand.Buildings is { } bt ? bt.Buildings.Select((b, i) => (b, i)).ToDictionary(x => x.i, x => (x.b.FloorY, x.b.FloorLift, x.b.MinY)) : [];

    // a stand-in's doors by id (the building's index and the door's place in plan), with the ground 0.8 m in front
    private static Dictionary<string, Door> Doors(LeafStand stand)
    {
        var map = new Dictionary<string, Door>();
        if (stand.Doors is not { } doors || stand.Buildings is not { } bt) return map;
        foreach (var d in doors)
        {
            // the grade moves heights only: a door is its building and its place in plan, to half a metre
            map[$"#{d.Index} {MathF.Round(d.Position.X * 2) / 2:F1},{MathF.Round(d.Position.Z * 2) / 2:F1}"] = new Door(d.Index, d.Position, d.Outward, Ground(stand, d.Position), Ground(stand, d.Position + d.Outward * 0.8f), bt.Buildings[d.Index].Kind.ToString());
        }
        return map;
    }
}
