using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Village;

namespace UnitSport.Terrain.Leaves;

/// <summary>
/// <c>--fencecheck [--leaves dir] [--spots name:E,N[:R];...]</c> (#3557): which buildings the village dressing's frontages stand before.
/// Every leaf with buildings within R (500 m) of each spot is prepared as the collision source does; its dressing's fence pieces (hedges,
/// picket, rail and low-wall fences, dry-stone walls) are given the building behind them (the nearest middle within 30 m on the side away
/// from the street) and counted in metres by that building's kind: a house, a block of flats, an estate's block, a building with a shop
/// front or a venue, any other. Also counted: pieces across a door's way out (8 m straight out), and pieces before a shop front (within
/// 6 m of its door). The worst places with their LV95 point. Builds no world; prints a RESULT line, failing only on pieces across a door.
/// </summary>
public static class FenceCheck
{
    public static bool Requested => Array.IndexOf(OS.GetCmdlineUserArgs(), "--fencecheck") >= 0;

    private const string DefaultSpots = "meyrin:2495135,1121194;onex:2496700,1115800;renens:2535359,1154645;cully:2545664,1148818";

    private enum Owner { House, Flats, Estate, Shops, OtherKind, Nobody }

    private static bool Fence(DressKind k) => k is DressKind.Hedge or DressKind.PicketFence or DressKind.RailFence or DressKind.StoneWall or DressKind.WallFence;

    public static int Run()
    {
        var args = OS.GetCmdlineUserArgs();
        string? Arg(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var store = LeafStore.Open(Arg("--leaves") ?? "E:/UnitSportSwitzerland/rebuild-street/cube");
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        var owners = Enum.GetNames<Owner>();
        var all = new double[owners.Length];
        double allHedge = 0, allAcross = 0, allShopFront = 0;
        long allLeaves = 0;
        foreach (var spec in (Arg("--spots") ?? DefaultSpots).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = spec.Split(':');
            var en = p[1].Split(',').Select(s => double.Parse(s, ci)).ToArray();
            double r = p.Length > 2 ? double.Parse(p[2], ci) : 500;
            var keys = new SortedDictionary<string, CubeKey>();
            for (double e = en[0] - r; e <= en[0] + r; e += 40)
                for (double n = en[1] - r; n <= en[1] + r; n += 40)
                {
                    var key = CubeKey.FromEcef(SwissGeodesy.ToEcef(e, n, 500), LeafFrames.LeafLevel);
                    if (store.Get(key) is { Heights: not null, Buildings.Buildings.Count: > 0 }) keys[key.ToString()] = key;
                }
            var metres = new double[owners.Length];
            var byKind = new Dictionary<(Owner, DressKind), double>();
            double hedge = 0, across = 0, shopFront = 0;
            // 25 m squares of fence before what is no house, for pictures
            var places = new Dictionary<(long, long), (double M, double E, double N, Owner Owner)>();
            foreach (var key in keys.Values)
            {
                var content = store.Get(key)!;
                var stand = LeafCollision.Prepare(content, k => store.Get(k)?.Roads, neighbours: k => store.Get(k)).Stand;
                if (stand.Buildings is not { } tile || stand.Dressing?.VillageItems is not { } items) continue;
                allLeaves++;
                var middles = tile.Buildings.Select(VillagePlan.Centre).ToArray();
                var doors = stand.Doors ?? [];
                var shopBuildings = doors.Where(d => d.Front != ShopFrontKind.None || d.Venue > 0).Select(d => d.Index).ToHashSet();
                foreach (var it in items)
                {
                    if (!Fence(it.Kind) || it.Length <= 0) continue;
                    var face = new Vector2(Mathf.Sin(it.Yaw), Mathf.Cos(it.Yaw));   // +Z: toward the street
                    var along = new Vector2(face.Y, -face.X);
                    // the building behind it
                    int best = -1;
                    float bestD = 30f * 30f;
                    for (int b = 0; b < middles.Length; b++)
                    {
                        var rel = middles[b] - it.At;
                        if (rel.Dot(face) > 0) continue;
                        float d = rel.LengthSquared();
                        if (d < bestD) { bestD = d; best = b; }
                    }
                    var who = best < 0 ? Owner.Nobody : shopBuildings.Contains(best) ? Owner.Shops
                        : tile.Buildings[best].Estate != EstateRule.Form.None ? Owner.Estate
                        : tile.Buildings[best].Kind switch { BuildingKind.House => Owner.House, BuildingKind.Apartment => Owner.Flats, _ => Owner.OtherKind };
                    metres[(int)who] += it.Length;
                    byKind[(who, it.Kind)] = byKind.GetValueOrDefault((who, it.Kind)) + it.Length;
                    if (it.Kind == DressKind.Hedge) hedge += it.Length;
                    Vector2 a = it.At - along * (it.Length / 2), c = it.At + along * (it.Length / 2);
                    foreach (var d in doors)
                    {
                        var at = new Vector2(d.Position.X, d.Position.Z);
                        var outward = new Vector2(d.Outward.X, d.Outward.Z).Normalized();
                        if (Cross(a, c, at + outward * 0.3f, at + outward * 8f)) { across += it.Length; break; }
                    }
                    foreach (var d in doors)
                    {
                        if (d.Front == ShopFrontKind.None && d.Venue <= 0) continue;
                        var rel = it.At - new Vector2(d.Position.X, d.Position.Z);
                        var outward = new Vector2(d.Outward.X, d.Outward.Z).Normalized();
                        float ahead = rel.Dot(outward), aside = Math.Abs(rel.Dot(new Vector2(outward.Y, -outward.X)));
                        if (ahead > 0 && ahead < 6f && aside < d.Width / 2 + 3f) { shopFront += it.Length; break; }
                    }
                    if (who is Owner.House) continue;
                    var (pe, pn) = stand.Id.Global(it.At.X, it.At.Y);
                    var pk = ((long)Math.Floor(pe / 25), (long)Math.Floor(pn / 25));
                    var p0 = places.GetValueOrDefault(pk);
                    places[pk] = (p0.M + it.Length, pe, pn, who);
                }
            }
            GD.Print($"[fencecheck] {p[0]}: {keys.Count} leaves; fence metres by the building behind: {string.Join(", ", owners.Select((o, k) => $"{o} {metres[k]:F0}"))}; "
                + $"of them hedge {hedge:F0}; across a door's way out {across:F0}; before a shop front {shopFront:F0}");
            foreach (var ((who, kind), m) in byKind.OrderBy(kv => kv.Key))
                GD.Print($"[fencecheck]   {who} {kind}: {m:F0} m");
            foreach (var (_, c) in places.OrderByDescending(kv => kv.Value.M).Take(6))
                GD.Print($"[fencecheck]   before no house: {c.E:F1},{c.N:F1}: {c.M:F0} m, {c.Owner}");
            for (int k = 0; k < owners.Length; k++) all[k] += metres[k];
            allHedge += hedge; allAcross += across; allShopFront += shopFront;
        }
        bool pass = allAcross < 0.5;
        GD.Print($"[fencecheck] RESULT {(pass ? "PASS" : "FAIL")} {allLeaves} leaves; fence metres by the building behind: "
            + $"{string.Join(", ", owners.Select((o, k) => $"{o} {all[k]:F0}"))}; hedge {allHedge:F0}; across a door's way out {allAcross:F0}; "
            + $"before a shop front {allShopFront:F0}");
        return pass ? 0 : 1;
    }

    private static bool Cross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        float d1 = (b - a).Cross(c - a), d2 = (b - a).Cross(d - a), d3 = (d - c).Cross(a - c), d4 = (d - c).Cross(b - c);
        return d1 * d2 < 0 && d3 * d4 < 0;
    }
}
