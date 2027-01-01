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
    private readonly SortedDictionary<string, List<(float Share, float Least)>> _fill = new();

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
            GroundPlans();
            Fill();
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
        var types = new Dictionary<(float, float), Dictionary<ShopFrontKind, string>>();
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
                if (!types.TryGetValue((w, d), out var at)) types[(w, d)] = at = new();
                // what a room is told by: the set of its furniture types (a plant and a rug tell nothing)
                at[kind] = string.Join(" ", l.Furniture.Where(p => p.Floor == l.Below
                        && p.Type is not (FurnitureType.Plant or FurnitureType.PlantBig or FurnitureType.Rug or FurnitureType.Mirror))
                    .Select(p => p.Type.ToString()).Distinct().Order());
                if ((w, d) == (10f, 14f))
                {
                    furnished[kind] = string.Join(";", l.Furniture.Select(p => FormattableString.Invariant($"{p.Type},{p.X:F2},{p.Z:F2},{p.H:F2}")).Order());
                    Write($"shop-{kind}", l);
                }
                rooms += l.Floors[l.Below].Rooms.Count(r => r.Type == RoomType.Shop);
            }
            Said(rooms > 0 && (was == _ok || _ok), $"{kind}: {rooms} shop room(s), {_checked - before} checks");
        }
        foreach (var (size, at) in types)
        {
            var alike = at.GroupBy(k => k.Value).Where(g => g.Count() > 1).ToList();
            Said(alike.Count == 0, $"every kind has its own set of furniture at {size.Item1}x{size.Item2}: "
                + string.Join("; ", alike.Select(g => $"{string.Join("=", g.Select(k => k.Key))} [{g.Key}]")));
        }
        // two kinds at one size are furnished differently; a hairdresser and a beauty salon, a sports shop and a
        // rental share their plan
        var twins = new[] { (ShopFrontKind.Hairdresser, ShopFrontKind.Beauty), (ShopFrontKind.Sport, ShopFrontKind.SportRental) };
        foreach (var a in furnished.Keys)
            foreach (var b in furnished.Keys)
                if (a < b && !twins.Contains((a, b)))
                    Check(furnished[a] != furnished[b], $"{a} and {b} are furnished the same at 10x14");
    }

    /// <summary>
    /// The plans without the corridor through them (#3301): most footprints have one, no street door arrives in a
    /// staff room, every staff room has exactly one way in, and the stair's lobby opens off the front room.
    /// </summary>
    private void GroundPlans()
    {
        InteriorGenerator.FrontOverride = null;
        var seen = new Dictionary<GroundStyle, int>();
        int fits = 0, kept = 0;
        var fitting = new Dictionary<GroundStyle, int>();
        var drawn = new HashSet<GroundStyle>();
        var locks = new Dictionary<DoorLock, int>();
        int businesses = 0, keptKey = 0, hidden = 0;
        var reasons = new Dictionary<string, int>();
        var large = new Dictionary<GroundStyle, (float Low, int Rooms)>();
        foreach (var (w, d) in ShopSizes.Concat(BankSizes))
            foreach (float high in new[] { 4f, 10f })
            {
                var tile = new BuildingTile
                {
                    Id = Tile,
                    Buildings = Enumerable.Range(0, 40)
                        .Select(i => BowlingProbe.Box(100 + i % 10 * 40, 100 + i / 10 * 40, w, d, high, BuildingKind.Commercial)).ToList(),
                };
                for (int i = 0; i < (high > 5f ? 40 : 8); i++)
                {
                    if (InteriorGenerator.Generate(tile, i, null, null) is not { } l || l.Type is not (BuildingType.None or BuildingType.Bank)) continue;
                    // too small for more than one room
                    if (l.Floors[l.Below].Rooms.Count < 2) continue;
                    seen[l.GroundPlan] = seen.GetValueOrDefault(l.GroundPlan) + 1;
                    if (l.OpenFits) { fitting[l.GroundPlan] = fitting.GetValueOrDefault(l.GroundPlan) + 1; fits++; if (l.GroundPlan == GroundStyle.Corridor) kept++; }
                    if (drawn.Add(l.GroundPlan)) WritePlan(l);
                    string what = $"{l.GroundPlan} {(l.IsBank ? "bank" : "shop")} {w}x{d}x{high} #{i}";
                    var problems = InteriorValidator.Validate(l);
                    Check(problems.Count == 0, $"{what}: validates: {string.Join("; ", problems.Take(4))}");
                    var staffDoors = l.InnerDoors.Where(d => d.Lock != DoorLock.None).ToList();
                    foreach (var door in staffDoors) locks[door.Lock] = locks.GetValueOrDefault(door.Lock) + 1;
                    foreach (int unit in staffDoors.Select(d => d.Unit).Distinct())
                    {
                        businesses++;
                        int place = Loot.LootTables.KeyPlace(l, unit);
                        if (place >= 0) keptKey++;
                        if (place >= 0 && Loot.LootTables.StaffItem(l, place) != null) hidden++;
                    }
                    StaffRooms(l, what);
                    foreach (var door in staffDoors)
                        Check(InteriorGenerator.LockClear(l, door, InteriorGenerator.LockSide(l, door)),
                            $"{what}: bare wall beside the staff door of room {door.Room} for its {door.Lock} lock");
                    // a large open bank hall is where the floor was emptiest
                    if (l.IsBank && (w, d) == (16f, 18f) && l.GroundPlan is GroundStyle.OpenFront or GroundStyle.CornerOffice)
                    {
                        var hall = l.Floors[l.Below].Rooms.First(r => r.Type == RoomType.BankHall);
                        float share = l.Furniture.Where(p => p.Floor == l.Below && p.Lift < 0.3f && p.H > 0.05f && hall.Holds(p.X, p.Z)
                            && p.Type != FurnitureType.Mirror).Sum(p => p.W * p.D) / hall.Area;
                        var (low, n) = large.GetValueOrDefault(l.GroundPlan, (1f, 0));
                        large[l.GroundPlan] = (Math.Min(low, share), n + 1);
                    }
                    if (l.GroundPlan == GroundStyle.Corridor)
                    {
                        string why = l.CorridorWhy ?? "no plan without it tried (flats, too few floors' depth)";
                        reasons[why] = reasons.GetValueOrDefault(why) + 1;
                        continue;
                    }
                    if (l.GroundPlan == GroundStyle.SideOffice) { SidePlan(l, what); continue; }
                    var rooms = l.Floors[l.Below].Rooms;
                    var front = rooms.Single(r => r.Type is RoomType.Shop or RoomType.BankHall);
                    int at = rooms.IndexOf(front);
                    Check(rooms.All(r => r == front || r.Openings.All(o => o.Kind != OpeningKind.Entry)), $"{what}: the street doors arrive in the front room");
                    foreach (var r in rooms.Where(r => r != front))
                        Check(r.Openings.Count(o => o.Kind is OpeningKind.Door or OpeningKind.Arch) == 1
                              && r.Openings.Any(o => o.Kind is OpeningKind.Door or OpeningKind.Arch && o.Other == at), $"{what}: the {r.Type} has one way in, off the front");
                }
            }
        string Shares(Dictionary<GroundStyle, int> of) => string.Join(", ", of.OrderBy(s => s.Key).Select(s => FormattableString.Invariant($"{s.Key} {s.Value} ({100f * s.Value / of.Values.Sum():F0} %)")));
        GD.Print($"[commerce] info plan shares, deep enough: {Shares(fitting)}");
        GD.Print($"[commerce] info plan shares, all: {Shares(seen)}");
        GD.Print($"[commerce] info staff doors: {string.Join(", ", locks.Select(s => $"{s.Key} {s.Value}"))}; a place for the key or card in {keptKey} of {businesses} businesses, the item really in it in {hidden}");
        Said(locks.GetValueOrDefault(DoorLock.Card) > 0 && locks.GetValueOrDefault(DoorLock.Key) > 0 && keptKey * 10 >= businesses * 8,
            $"staff doors: both kinds of lock, and a piece for the key or card in most businesses ({keptKey} of {businesses})");
        GD.Print($"[commerce] info why the corridor: {string.Join(", ", reasons.OrderByDescending(r => r.Value).Select(r => $"{r.Key} {r.Value}"))}");
        int corridor = seen.GetValueOrDefault(GroundStyle.Corridor), all = seen.Values.Sum();
        Said(fits > 0 && kept * 3 < fits && corridor * 3 < all && seen.Count == 5,
            $"ground plans: corridor in {corridor} of all {all} and in {kept} of the {fits} that could do without (both under a third); {string.Join(", ", seen.Select(s => $"{s.Key} {s.Value}"))}");
        Said(_vaults > 0 && _openVaults == 0, $"ground-floor vaults: {_vaults}, without a locked door {_openVaults}");
        SmallestShop();
        Said(large.Count == 2 && large.Values.All(v => v.Low >= MinHallFill),
            $"16 x 18 m bank halls filled to {MinHallFill:P0} at least: {string.Join(", ", large.Select(v => FormattableString.Invariant($"{v.Key} {v.Value.Low:F3} ({v.Value.Rooms})")))}");
    }

    /// <summary>A side office: the core and one side are one front through an arch of 1.5 m or more, one staff room off it.</summary>
    private void SidePlan(InteriorLayout l, string what)
    {
        var rooms = l.Floors[l.Below].Rooms;
        Check(rooms.Count == 3 && rooms[0].Openings.Any(o => o.Kind == OpeningKind.Entry), $"{what}: core, front and staff room");
        Check(rooms[0].Openings.Any(o => o.Kind == OpeningKind.Arch && o.Width >= 1.5f && rooms[o.Other].Type is RoomType.Shop or RoomType.BankHall),
            $"{what}: the shop or hall is open to the entrance through 1.5 m or more");
        Check(rooms[2].Type is RoomType.Storage or RoomType.Vault && rooms[2].Openings.Count(o => o.Kind is OpeningKind.Door or OpeningKind.Arch) == 1,
            $"{what}: one way into the staff room");
    }

    /// <summary>The 8 x 5 m box that had a corridor between two shops: a side office, unless the dice keep the corridor.</summary>
    private void SmallestShop()
    {
        var tile = new BuildingTile
        {
            Id = Tile,
            Buildings = Enumerable.Range(0, 12).Select(i => BowlingProbe.Box(100 + i * 40, 500, 8, 5, 4, BuildingKind.Commercial)).ToList(),
        };
        var plans = Enumerable.Range(0, 12).Select(i => InteriorGenerator.Generate(tile, i, null, null))
            .Where(l => l is { Type: BuildingType.None or BuildingType.Bank }).ToList();
        int side = plans.Count(l => l!.GroundPlan == GroundStyle.SideOffice), dice = plans.Count(l => l!.CorridorWhy == "the dice");
        Said(side > 0 && side + dice == plans.Count, $"8 x 5 m: a side office in {side} of {plans.Count}, the corridor by the dice in {dice}");
    }

    private int _vaults, _openVaults;

    /// <summary>
    /// With every staff door locked (#3301): each stockroom and vault has exactly one leaf with a lock and is not reached
    /// from the street, everything else that was reached still is (the stairs above all), and no street door leads in.
    /// </summary>
    private void StaffRooms(InteriorLayout l, string what)
    {
        var floor = l.Floors[l.Below];
        int start = floor.Rooms.FindIndex(r => r.Openings.Any(o => o.Kind == OpeningKind.Entry));
        if (start < 0) return;
        var locked = InteriorNav.Reachable(floor, start, l.InnerDoors, l.Below);
        var all = InteriorNav.Reachable(floor, start);
        for (int i = 0; i < floor.Rooms.Count; i++)
        {
            var r = floor.Rooms[i];
            int leaves = l.InnerDoors.Count(d => d.Lock != DoorLock.None && d.Floor == l.Below && d.Room == i);
            if (leaves == 0)
            {
                if (r.Type == RoomType.Vault) { _vaults++; _openVaults++; Check(false, $"{what}: the vault has a staff door"); }
                continue;
            }
            if (r.Type == RoomType.Vault) _vaults++;
            Check(leaves == 1, $"{what}: one staff door into the {r.Type}, not {leaves}");
            Check(!locked.Contains(i), $"{what}: the {r.Type} is not reached with its staff door locked");
            Check(r.Openings.All(o => o.Kind != OpeningKind.Entry), $"{what}: no street door into the {r.Type}");
        }
        foreach (int i in all)
            Check(locked.Contains(i) || l.InnerDoors.Any(d => d.Lock != DoorLock.None && d.Floor == l.Below && d.Room == i),
                $"{what}: the {floor.Rooms[i].Type} (room {i}) is still reached with the staff doors locked");
        if (l.Floors.Count > 1)
            Check(locked.Contains(0), $"{what}: the stair is reached with the staff doors locked");
    }

    /// <summary>The first plan of each kind as data, for a top-down drawing of it.</summary>
    private static void WritePlan(InteriorLayout l)
    {
        string dir = ProjectSettings.GlobalizePath("res://test_output/commerce");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, $"plan-{l.GroundPlan}.json"), Json(l));
    }

    /// <summary>
    /// The least of its floor a room's pieces take, over the probe's sizes. A bank and a salon keep open floor, so theirs
    /// is low and they are checked for what is done in them instead (<see cref="BankHallWorks"/>, <see cref="SalonWorks"/>).
    /// </summary>
    private const float MinShopFill = 0.16f, MinHallFill = 0.09f, MinBankFill = 0.08f, MinSalonFill = 0.08f;

    /// <summary>A bank hall of a bank's own building over this is a large one.</summary>
    private const float LargeHall = 100f;

    private void BankHallWorks(List<FurniturePlan> mine, bool cash, float area, string room)
    {
        int Of(params FurnitureType[] types) => mine.Count(p => types.Contains(p.Type));
        int desks = mine.Count(p => p.Type == FurnitureType.Desk && p.W >= 1.4f);
        Check(Of(FurnitureType.TellerDesk) > 0 || desks > 0, $"{room}: a served teller or advice desk");
        Check(cash, $"{room}: a cash machine");
        Check(Of(FurnitureType.Armchair, FurnitureType.Bench, FurnitureType.Chair) > 0, $"{room}: a waiting seat");
        Check(Of(FurnitureType.MagazineRack) > 0, $"{room}: a leaflet stand");
        if (area > LargeHall) Check(desks >= (int)(area / 35f), $"{room}: {desks} advice desk(s), one per 35 m2 asked");
    }

    private void SalonWorks(List<FurniturePlan> mine, List<FurniturePlan> hung, string room)
    {
        int chairs = mine.Count(p => p.Type == FurnitureType.SalonChair);
        Check(chairs >= 2 && hung.Count >= chairs, $"{room}: {chairs} salon chair(s), {hung.Count} mirror(s)");
        Check(mine.Any(p => p.Type == FurnitureType.Sink), $"{room}: a basin");
        Check(mine.Any(p => p.Type is FurnitureType.Armchair or FurnitureType.Bench), $"{room}: a waiting seat");
    }

    private void Fill()
    {
        foreach (var (key, shares) in _fill)
        {
            GD.Print(FormattableString.Invariant($"[commerce] fill {key}: min {shares.Min(s => s.Share):F3} avg {shares.Average(s => s.Share):F3} ({shares.Count} room(s))"));
            // a vacant shop is bare on purpose, an office front is desks and files
            if (key is "shop Vacant" or "shop Office") continue;
            var worst = shares.MinBy(s => s.Share - s.Least);
            Said(worst.Share >= worst.Least, FormattableString.Invariant($"{key}: at least {worst.Least:F2} of the floor in every room ({worst.Share:F3})"));
        }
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
                StaffRooms(l, what);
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
            && p.Type is not (FurnitureType.Mirror or FurnitureType.Rug or FurnitureType.RoundRug or FurnitureType.RunnerRug)).ToList();
        var rooms = l.Floors[l.Below].Rooms;
        foreach (var r in rooms)
        {
            var mine = pieces.Where(p => p.X > r.X0 && p.X < r.X1 && p.Z > r.Z0 && p.Z < r.Z1).ToList();
            var rects = mine.Select(Rect).ToList();
            bool commerce = r.Type is RoomType.Shop or RoomType.BankHall || l.IsBank && r.Type is RoomType.Lobby or RoomType.Office or RoomType.Vault;
            if (!commerce) continue;
            // how much of the floor the furniture takes (hung and flat things none), per kind of room
            string? key = r.Type == RoomType.Shop && r.Front != ShopFrontKind.None && !l.IsBank ? $"shop {r.Front}"
                : l.IsBank && r.Type is RoomType.BankHall or RoomType.Office ? $"bank {l.BankStyle} {r.Type}" : null;
            if (key != null)
            {
                float share = rects.Sum(a => (a.X1 - a.X0) * (a.Z1 - a.Z0)) / r.Area;
                if (!_fill.TryGetValue(key, out var shares)) _fill[key] = shares = new();
                float least = l.IsBank && r.Type == RoomType.BankHall && r.Area > LargeHall ? MinHallFill
                    : l.IsBank || r.Front == ShopFrontKind.Bank ? MinBankFill
                    : r.Front == ShopFrontKind.Hairdresser ? MinSalonFill : MinShopFill;
                shares.Add((share, least));
                if (share < least) GD.Print($"[commerce] thin {key}: {share:F3} {r.Width:F1}x{r.Depth:F1} {string.Join(" ", mine.Select(p => p.Type))} ({what})");
            }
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
            // a bank's machines may stand in the lobby it is entered through
            if (r.Type == RoomType.BankHall || r.Type == RoomType.Shop && r.Front == ShopFrontKind.Bank)
                BankHallWorks(mine, (l.IsBank ? pieces : mine).Any(p => p.Type == FurnitureType.CashMachine), r.Area, room);
            if (r.Type == RoomType.Shop && r.Front == ShopFrontKind.Hairdresser && !l.IsBank)
                SalonWorks(mine, l.Furniture.Where(p => p.Floor == l.Below && p.Type == FurnitureType.Mirror && r.Holds(p.X, p.Z)).ToList(), room);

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
