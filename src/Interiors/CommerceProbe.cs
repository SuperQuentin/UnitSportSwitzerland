using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// <c>godot --headless --path . -- --commercecheck --systems ui</c> (#3301): every kind of shop and the three bank
/// layouts in hand-made buildings of many sizes: one counter per shop room that sells, pieces inside their room and
/// apart, the ways in clear, a walker's way to the counter and through every doorway, the same plan twice, different
/// furniture for different kinds. SVG plans in <c>test_output/commerce/</c>.
/// </summary>
public partial class CommerceProbe : Node
{
    private bool _ok = true;
    private int _checked;

    public static bool ParseArgs() => CmdArgs.All.Contains("--commercecheck");

    /// <summary>Prints what fails; what passes only counts, there are thousands.</summary>
    private void Check(bool condition, string what)
    {
        _checked++;
        if (!condition) GD.Print($"[commerce] FAIL {what}");
        _ok &= condition;
    }

    private void Said(bool condition, string what)
    {
        GD.Print($"[commerce] {(condition ? "ok  " : "FAIL")} {what}");
        _ok &= condition;
    }

    private static readonly (float W, float D)[] ShopSizes =
        { (4f, 5f), (5f, 8f), (6f, 10f), (8f, 7f), (8f, 11f), (11f, 9f), (10f, 14f), (14f, 12f), (16f, 18f) };

    private static readonly (float W, float D)[] BankSizes = { (8f, 8f), (9f, 9f), (10f, 11f), (12f, 14f), (14f, 16f), (18f, 20f), (24f, 16f) };

    private static readonly TileId Tile = new(2600, 1200);

    private static BuildingTile Boxes(float w, float d, int count) => new()
    {
        Id = Tile,
        Buildings = Enumerable.Range(0, count)
            .Select(i => BowlingProbe.Box(100 + i % 10 * 40, 100 + i / 10 * 40, w, d, 4f, BuildingKind.Commercial)).ToList(),
    };

    public override void _Ready()
    {
        try
        {
            Shops();
            Banks();
        }
        catch (Exception e) { Said(false, $"planning threw {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); }
        InteriorGenerator.FrontOverride = null;
        GD.Print($"[commerce] {_checked} checks");
        GD.Print($"[commerce] RESULT: {(_ok ? "ok" : "FAILED")}");
        GetTree().Quit(_ok ? 0 : 1);
    }

    private static bool Sells(ShopFrontKind k) => k is not (ShopFrontKind.Vacant or ShopFrontKind.Office or ShopFrontKind.Bank);

    private void Shops()
    {
        var kinds = Enum.GetValues<ShopFrontKind>().Where(k => k != ShopFrontKind.None).ToArray();
        var furnished = new Dictionary<ShopFrontKind, string>();
        foreach (var kind in kinds)
        {
            InteriorGenerator.FrontOverride = kind;
            int rooms = 0, before = _checked;
            bool was = _ok;
            foreach (var (w, d) in ShopSizes)
            {
                // the first building of this size that is no bank
                var tile = Boxes(w, d, 40);
                int i = Enumerable.Range(0, 39).FirstOrDefault(i => BuildingFootprint.Compute(tile, i, null, null) is { } fp && !BuildingFootprint.IsBank(fp));
                var l = InteriorGenerator.Generate(tile, i, null, null);
                if (l == null || l.IsBank) continue;
                string what = $"{kind} {w}x{d}";
                Check(Json(l) == Json(InteriorGenerator.Generate(tile, i, null, null)!), $"{what}: the same plan twice");
                Plan(l, what);
                if ((w, d) == (10f, 14f))
                {
                    furnished[kind] = string.Join(";", l.Furniture.Select(p => FormattableString.Invariant($"{p.Type},{p.X:F2},{p.Z:F2},{p.H:F2}")).Order());
                    Write($"shop-{kind}", l);
                }
                rooms += l.Floors[l.Below].Rooms.Count(r => r.Type == RoomType.Shop);
            }
            Said(rooms > 0 && (was == _ok || _ok), $"{kind}: {rooms} shop room(s), {_checked - before} checks");
        }
        // two kinds at one size are furnished differently; a hairdresser and a beauty salon, a sports shop and a
        // rental share their plan
        var twins = new[] { (ShopFrontKind.Hairdresser, ShopFrontKind.Beauty), (ShopFrontKind.Sport, ShopFrontKind.SportRental) };
        foreach (var a in furnished.Keys)
            foreach (var b in furnished.Keys)
                if (a < b && !twins.Contains((a, b)))
                    Check(furnished[a] != furnished[b], $"{a} and {b} are furnished the same at 10x14");
    }

    private void Banks()
    {
        InteriorGenerator.FrontOverride = null;
        var seen = new Dictionary<BankStyle, int>();
        foreach (var (w, d) in BankSizes)
        {
            var tile = Boxes(w, d, 60);
            int done = 0;
            for (int i = 0; i < tile.Buildings.Count && done < 6; i++)
            {
                if (BuildingFootprint.Compute(tile, i, null, null) is not { } fp || !BuildingFootprint.IsBank(fp)) continue;
                var l = InteriorGenerator.Generate(tile, i, null, null)!;
                done++;
                string what = $"bank {w}x{d} #{i} {l.BankStyle}";
                seen[l.BankStyle] = seen.GetValueOrDefault(l.BankStyle) + 1;
                Check(l.IsBank && l.HasTeller(), $"{what}: a teller desk");
                if (done == 1)
                    GD.Print($"[commerce] info {what}: {string.Join(", ", l.Furniture.Where(p => p.Floor == l.Below).GroupBy(p => p.Type).Select(g => $"{g.Count()} {g.Key}{(g.Key == FurnitureType.TellerDesk ? $" {g.First().W:F1} m" : "")}"))}");
                Check(l.Furniture.Any(p => p.Type == FurnitureType.CashMachine), $"{what}: a cash machine");
                Check(l.Furniture.Any(p => p.Type == FurnitureType.VaultSafe), $"{what}: a vault safe");
                Check(Json(l) == Json(InteriorGenerator.Generate(tile, i, null, null)!), $"{what}: the same plan twice");
                Plan(l, what);
                if (done == 1) Write($"bank-{l.BankStyle}-{w}x{d}", l);
            }
            Said(done > 0, $"banks {w}x{d}: {done} planned");
        }
        Said(seen.Count == 3, $"all three bank layouts occur: {string.Join(", ", seen.Select(s => $"{s.Key} {s.Value}"))}");
    }

    private static string Json(InteriorLayout l) => System.Text.Json.JsonSerializer.Serialize(l);

    private static RectPlan Rect(FurniturePlan p)
    {
        float w = (p.Turns & 1) == 0 ? p.W : p.D, d = (p.Turns & 1) == 0 ? p.D : p.W;
        return new RectPlan(p.X - w / 2, p.Z - d / 2, p.X + w / 2, p.Z + d / 2);
    }

    private void Plan(InteriorLayout l, string what)
    {
        var problems = InteriorValidator.Validate(l);
        Check(problems.Count == 0, $"{what}: validates: {string.Join("; ", problems.Take(4))}");

        // what stands on the floor: hung and flat things take none
        var pieces = l.Furniture.Where(p => p.Floor == l.Below && p.Lift < 0.3f && p.H > 0.05f
            && p.Type is not (FurnitureType.Mirror or FurnitureType.Rug)).ToList();
        var rooms = l.Floors[l.Below].Rooms;
        foreach (var r in rooms)
        {
            var mine = pieces.Where(p => p.X > r.X0 && p.X < r.X1 && p.Z > r.Z0 && p.Z < r.Z1).ToList();
            var rects = mine.Select(Rect).ToList();
            bool commerce = r.Type is RoomType.Shop or RoomType.BankHall || l.IsBank && r.Type is RoomType.Lobby or RoomType.Office or RoomType.Vault;
            if (!commerce) continue;
            string room = $"{what} {r.Type} {r.Width:F1}x{r.Depth:F1}";
            for (int i = 0; i < mine.Count; i++)
            {
                var a = rects[i];
                Check(a.X0 >= r.X0 && a.X1 <= r.X1 && a.Z0 >= r.Z0 && a.Z1 <= r.Z1, $"{room}: the {mine[i].Type} is inside");
                for (int k = i + 1; k < mine.Count; k++)
                    Check(!a.Overlaps(rects[k], 0.001f), $"{room}: {mine[i].Type} and {mine[k].Type} overlap");
                foreach (var o in r.Openings)
                {
                    if (o.Kind == OpeningKind.Window || o.Edge != null) continue;
                    float deep = o.Kind == OpeningKind.Entry && r.Type == RoomType.Shop && r.Front != ShopFrontKind.None ? 1.9f : 0.9f;
                    Check(!a.Overlaps(Before(r, o, deep), 0.005f), $"{room}: the {mine[i].Type} stands before a {o.Kind}");
                }
            }
            Check(InteriorGenerator.ShutDoorways(r, rects) == 0, $"{room}: every doorway is reachable");

            // the walker's way to what serves (CanReach walks a body of 0.34 m from the first doorway)
            foreach (var c in mine.Where(p => p.Type is FurnitureType.ShopCounter or FurnitureType.TellerDesk
                         or FurnitureType.CashMachine or FurnitureType.VaultSafe))
            {
                var spot = InteriorGenerator.UseSpot(c, 0.8f);
                Check(InteriorGenerator.CanReach(r, rects, (spot.X0 + spot.X1) / 2, (spot.Z0 + spot.Z1) / 2, 0.6f),
                    $"{room}: a walker reaches the {c.Type}");
            }

            if (r.Type != RoomType.Shop || r.Front == ShopFrontKind.None) continue;
            int counters = mine.Count(p => p.Type == FurnitureType.ShopCounter);
            if (Sells(r.Front)) Check(counters == 1, $"{room}: {counters} shop counter(s)");
            else Check(counters <= 1, $"{room}: {counters} shop counter(s) in a shop that sells nothing");
            if (r.Front == ShopFrontKind.Bank)
                Check(mine.Any(p => p.Type == FurnitureType.TellerDesk) && mine.Any(p => p.Type == FurnitureType.CashMachine),
                    $"{room}: a teller desk and a cash machine");
        }
        var mesh = InteriorMeshBuilder.Build(l);
        Check(mesh.Vertices.Length > 0 && mesh.Collision.Length > 0, $"{what}: meshes with collision");
    }

    /// <summary>The floor before a doorway, <paramref name="deep"/> into the room.</summary>
    private static RectPlan Before(RoomPlan r, OpeningPlan o, float deep)
    {
        float a = o.Center - o.Width / 2, b = o.Center + o.Width / 2;
        return o.Side switch
        {
            Side.Front => new RectPlan(a, r.Z0, b, r.Z0 + deep),
            Side.Back => new RectPlan(a, r.Z1 - deep, b, r.Z1),
            Side.Left => new RectPlan(r.X0, a, r.X0 + deep, b),
            _ => new RectPlan(r.X1 - deep, a, r.X1, b),
        };
    }

    private static void Write(string name, InteriorLayout l)
    {
        try
        {
            string dir = ProjectSettings.GlobalizePath("res://test_output/commerce");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, $"{name}.svg"), InteriorValidator.ToSvg(l));
        }
        catch (Exception e) { GD.Print($"[commerce] could not write the plan: {e.Message}"); }
    }
}
