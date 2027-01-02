using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// After a shop's or a bank's plan (#3301): what is still bare floor gets more of its own goods, along the walls and on
/// islands, until the pieces take <see cref="ShopShare"/> of the room. Every piece keeps a 1.2 m aisle before it (islands
/// all round) and leaves the walker's way, as the plan's own do.
/// </summary>
public static partial class InteriorGenerator
{
    /// <summary>What of its floor a shop's and a bank's front room is filled to, where the pieces fit.</summary>
    private const float ShopShare = 0.26f, BankShare = 0.2f;

    private static Piece Loose(FurnitureType type, float w, float d, float h) => new(type, w, d, h, false);

    private sealed partial class Laying
    {
        /// <summary>What of the room's floor the pieces standing take.</summary>
        public float Share()
        {
            float taken = 0;
            foreach (var p in _placed) taken += (p.X1 - p.X0) * (p.Z1 - p.Z0);
            return taken / Room.Area;
        }

        /// <summary>
        /// Keeps the floor before everything that serves free, and the way to it: some of it the generic placer stood,
        /// which <see cref="Front"/> never saw.
        /// </summary>
        public void KeepServed()
        {
            foreach (var p in _l.Furniture)
            {
                if (p.Floor != _f || !Room.Holds(p.X, p.Z) || p.Type is not (FurnitureType.ShopCounter or FurnitureType.TellerDesk
                        or FurnitureType.CashMachine or FurnitureType.VaultSafe)) continue;
                var spot = UseSpot(p, 0.8f);
                _blocked.Add(spot);
                var at = new Vector2((spot.X0 + spot.X1) / 2, (spot.Z0 + spot.Z1) / 2);
                if (CanReach(Room, _placed, at.X, at.Y, 0.6f)) _spots.Add(at);
            }
        }

        /// <summary>The piece a kind of shop is told by, wherever it stands, if the plan found no place for one.</summary>
        public void Sign(FurnitureType type, float w, float d, float h)
        {
            if (!_l.Furniture.Any(p => p.Floor == _f && p.Type == type && Room.Holds(p.X, p.Z))) Anywhere(type, w, d, h);
        }

        /// <summary>A piece against a wall with a 1.2 m aisle clear before it, or nothing.</summary>
        private bool Lined(Wall wall, Piece k, float along)
        {
            var (u, v, face) = On(wall, along, k.D);
            var dir = Dir(face);
            var at = At(u, v) + dir * ((k.D + ShopAisle) / 2);
            float hx = dir.X != 0 ? ShopAisle / 2 : k.W / 2, hz = dir.X != 0 ? k.W / 2 : ShopAisle / 2;
            var aisle = new RectPlan(at.X - hx, at.Y - hz, at.X + hx, at.Y + hz);
            if (aisle.X0 < Room.X0 || aisle.X1 > Room.X1 || aisle.Z0 < Room.Z0 || aisle.Z1 > Room.Z1
                || _placed.Any(p => p.Overlaps(aisle))) return false;
            return PutOn(wall, k.Type, along, k.W, k.D, k.H);
        }

        /// <summary><paramref name="walls"/> along whatever wall is bare, then <paramref name="islands"/> in the open floor, in turn.</summary>
        public void Fill(float share, Piece[] walls, Piece[] islands)
        {
            int next = 0;
            foreach (var wall in new[] { Wall.Left, Wall.Right, Wall.Back, Wall.Front })
            {
                bool side = wall is Wall.Left or Wall.Right;
                float end = side ? D - Inset : L / 2 - Inset;
                for (float s = side ? Inset : -L / 2 + Inset; walls.Length > 0 && s < end && Share() < share;)
                {
                    var k = walls[next % walls.Length];
                    if (s + k.W <= end + 0.001f && Lined(wall, k, s + k.W / 2)) { next++; s += k.W + 0.1f; }
                    else s += 0.2f;
                }
            }
            int n = 0;
            for (float v = 2.4f; islands.Length > 0 && v < D - 0.9f && Share() < share; v += 0.3f)
                // from the sides inwards: a first island in the middle would leave no room for two
                    for (float u = MathF.Floor((L / 2 - 1.2f) / 0.3f) * 0.3f; u > -0.15f && Share() < share; u -= 0.3f)
                    for (int way = u < 0.15f ? 1 : -1; way <= 1; way += 2)
                    {
                        var k = islands[n % islands.Length];
                        if (u + k.W / 2 > L / 2 - 0.9f || v + k.D / 2 > D - 0.9f) continue;
                        if (v + k.D * 1.5f <= D - 0.9f && BackToBack(k, way * u, v) || Put(k.Type, way * u, v, k.W, k.D, k.H, Face.Out, ShopAisle)
                            // or turned, its length down the room
                            || Put(k.Type, way * u, v, k.D, k.W, k.H, way > 0 ? Face.Left : Face.Right, ShopAisle)) n++;
                    }
        }

        /// <summary>
        /// Double-sided rows across the room, parallel to the hand-over counter, a 1.2 m aisle all round each, until the
        /// pieces take <paramref name="share"/> of the floor.
        /// </summary>
        public void RackRows(float share, params Piece[] kinds)
        {
            int n = 0;
            foreach (var k in new[] { 1f, 0.5f, 0.375f }.Select(part => kinds.Select(x => Loose(x.Type, x.W * part, x.D, x.H)).ToArray()))
                for (float v = 1.8f; v < D - 0.9f && Share() < share; v += 0.1f)
                    for (float u = MathF.Floor((L / 2 - 1.2f) / 0.1f) * 0.1f; u > 0.6f && Share() < share; u -= 0.1f)
                        foreach (int way in new[] { -1, 1 })
                        {
                            var rack = k[n % k.Length];
                            if (Share() < share && u + rack.W / 2 <= L / 2 - 0.9f && v + rack.D * 1.5f <= D - 0.9f && BackToBack(rack, way * u, v)) n++;
                        }
        }

        /// <summary>Two of a piece back to back, an aisle all round the pair: one in the first's place, one behind it.</summary>
        private bool BackToBack(Piece k, float u, float v)
        {
            float deep = 2 * k.D + 0.02f, mid = v + k.D / 2 + 0.01f;
            var c = At(u, mid);
            bool vert = Math.Abs(_n.Y) > 0.5f;
            float ex = vert ? k.W : deep, ez = vert ? deep : k.W;
            var pair = new RectPlan(c.X - ex / 2, c.Y - ez / 2, c.X + ex / 2, c.Y + ez / 2);
            if (!Free(Room, pair, _placed, _blocked, ShopAisle) || !KeepsWay(Room, _placed, pair) || !Reaches(pair) || k.H > 1.0f && InWindow(pair)) return false;
            foreach (var (at, face) in new[] { (v, Face.Out), (v + k.D + 0.02f, Face.In) })
            {
                var a = At(u, at);
                float hx = (vert ? k.W : k.D) / 2, hz = (vert ? k.D : k.W) / 2;
                var dir = Dir(face);
                Add(_l, _f, k, new RectPlan(a.X - hx, a.Y - hz, a.X + hx, a.Y + hz), dir.Y > 0.5f ? 0 : dir.X > 0.5f ? 1 : dir.Y < -0.5f ? 2 : 3, _placed);
            }
            return true;
        }

        /// <summary>How many of a piece stand in this room.</summary>
        public int Count(FurnitureType type) => _l.Furniture.Count(p => p.Floor == _f && p.Type == type && Room.Holds(p.X, p.Z));

        /// <summary>Keeps a lane of <paramref name="wide"/> clear up the middle, from the way in to before what serves at the far wall.</summary>
        public void Lane(float wide)
        {
            var a = At(-wide / 2, 0);
            var b = At(wide / 2, Math.Max(2f, D - 2.6f));
            _blocked.Add(new RectPlan(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)));
        }

        /// <summary>The advice desks of this room (the writing desk by a wall is narrower).</summary>
        public int AdviceDesks() => _l.Furniture.Count(p => p.Floor == _f && p.Type == FurnitureType.Desk && p.W >= 1.4f && Room.Holds(p.X, p.Z));

        /// <summary>An advice desk exactly where asked, so a row of them lines up: a chair either side, a rug under.</summary>
        public bool AdviceRow(float u, float v)
        {
            if (!Put(FurnitureType.Desk, u, v, 1.4f, 0.7f, 0.75f, Face.In, 0.1f)) return false;
            Put(FurnitureType.Chair, u, v - 0.65f, 0.5f, 0.5f, 0.9f, Face.In, 0f);
            Put(FurnitureType.Chair, u, v + 0.65f, 0.5f, 0.5f, 0.9f, Face.Out, 0f);
            Rug(u, v, 2.0f, 2.2f);
            return true;
        }

        /// <summary>A rug under a group of pieces: flat, so it takes no floor; never over another rug.</summary>
        public void Rug(float u, float v, float au, float av)
        {
            var c = At(u, v);
            bool vert = Math.Abs(_n.Y) > 0.5f;
            float ex = vert ? au : av, ez = vert ? av : au;
            var rect = new RectPlan(c.X - ex / 2, c.Y - ez / 2, c.X + ex / 2, c.Y + ez / 2);
            if (rect.X0 < Room.X0 + 0.1f || rect.X1 > Room.X1 - 0.1f || rect.Z0 < Room.Z0 + 0.1f || rect.Z1 > Room.Z1 - 0.1f) return;
            foreach (var p in _l.Furniture)
                if (p.Type == FurnitureType.Rug && p.Floor == _f && MathF.Abs(p.X - c.X) < (p.W + ex) / 2 && MathF.Abs(p.Z - c.Y) < (p.D + ez) / 2) return;
            _l.Furniture.Add(new FurniturePlan { Type = FurnitureType.Rug, Floor = _f, X = c.X, Z = c.Y, W = ex, D = ez, H = 0.02f });
        }

        /// <summary>Two armchairs across a low table on a rug: somewhere to wait.</summary>
        public bool Waiting(float u, float v)
        {
            if (!Near(FurnitureType.CoffeeTable, u, v, 0.9f, 0.6f, 0.45f, Face.Out, 1.8f, 0.9f)) return false;
            var table = _l.Furniture[^1];
            var c = new Vector2(table.X, table.Z) - _o;
            float du = c.Dot(_r) * (_mirror ? -1 : 1), dv = c.Dot(_n);
            Put(FurnitureType.Armchair, du - 1.05f, dv, 0.75f, 0.75f, 0.9f, Face.Right, 0f);
            Put(FurnitureType.Armchair, du + 1.05f, dv, 0.75f, 0.75f, 0.9f, Face.Left, 0f);
            Rug(du, dv, 3.2f, 2.0f);
            return true;
        }
    }

    /// <summary>More of each kind's own goods on the floor its plan left bare. A vacant shop stays bare.</summary>
    private static void FillShop(Laying s, ShopFrontKind kind)
    {
        var shelf = Loose(FurnitureType.Shelf, 1.0f, 0.35f, 1.8f);
        var bench = Loose(FurnitureType.Bench, 1.2f, 0.4f, 0.45f);
        var table = Loose(FurnitureType.DisplayTable, 1.0f, 0.7f, 0.85f);
        var standing = Loose(FurnitureType.HighTable, 0.9f, 0.9f, 1.05f);
        var rail = Loose(FurnitureType.ClothesRail, 1.4f, 0.55f, 1.6f);
        var glass = Loose(FurnitureType.GlassCase, 1.2f, 0.45f, 1.05f);
        var magazines = Loose(FurnitureType.MagazineRack, 1.0f, 0.35f, 1.6f);
        var armchair = Loose(FurnitureType.Armchair, 0.7f, 0.7f, 0.9f);
        var low = Loose(FurnitureType.CoffeeTable, 0.9f, 0.6f, 0.45f);
        var workbench = Loose(FurnitureType.Workbench, 1.2f, 0.6f, 0.9f);
        var shoes = Loose(FurnitureType.ShoeRack, 1.2f, 0.4f, 1.8f);
        var chilled = Loose(FurnitureType.ChilledCabinet, 1.2f, 0.65f, 1.0f);
        var wine = Loose(FurnitureType.WineRack, 1.0f, 0.4f, 1.9f);
        var gondola = Loose(FurnitureType.Gondola, 0.7f, 1.2f, 1.2f);
        var produce = Loose(FurnitureType.ProduceTable, 1.2f, 0.7f, 0.95f);
        var books = Loose(FurnitureType.Bookcase, 1.0f, 0.35f, 2.0f);
        var screen = Loose(FurnitureType.FoldingScreen, 1.2f, 0.35f, 1.7f);
        var mannequin = Loose(FurnitureType.Mannequin, 0.55f, 0.55f, 1.8f);
        var bike = Loose(FurnitureType.BikeStand, 1.7f, 0.6f, 1.0f);
        var skis = Loose(FurnitureType.BikeStand, 1.2f, 0.4f, 1.9f);
        // a bank in a unit is a bank hall too
        if (kind == ShopFrontKind.Bank) { FillBankHall(s, s.Room.Area >= 60f ? BankStyle.Advice : BankStyle.Village); return; }
        s.KeepServed();
        // what tells apart two kinds that a small unit would furnish alike
        if (kind == ShopFrontKind.Bakery) s.Sign(FurnitureType.HighTable, 0.6f, 0.6f, 1.05f);
        if (kind == ShopFrontKind.Jeweller) s.Sign(FurnitureType.Armchair, 0.65f, 0.65f, 0.9f);
        if (kind == ShopFrontKind.VillageShop) s.Sign(FurnitureType.WineRack, 0.8f, 0.35f, 1.9f);
        if (kind == ShopFrontKind.Souvenir) s.Sign(FurnitureType.GlassCase, 0.8f, 0.4f, 1.05f);
        var (walls, islands) = kind switch
        {
            ShopFrontKind.Grocery => (new[] { shelf, Loose(FurnitureType.Rack, 1.2f, 0.45f, 1.6f) }, new[] { produce, table }),
            ShopFrontKind.VillageShop => (new[] { shelf, wine }, new[] { produce, standing }),
            ShopFrontKind.Bakery => (new[] { shelf, bench }, new[] { standing, table }),
            ShopFrontKind.Butcher => (new[] { chilled, shelf }, new[] { table }),
            ShopFrontKind.Deli => (new[] { wine, shelf }, new[] { table, standing }),
            ShopFrontKind.Pharmacy => (new[] { shelf, bench }, new[] { gondola }),
            ShopFrontKind.Drugstore => (new[] { shelf }, new[] { gondola, table }),
            ShopFrontKind.Optician => (new[] { glass, workbench }, new[] { table, screen }),
            ShopFrontKind.Jeweller => (new[] { glass, armchair }, new[] { glass, low }),
            ShopFrontKind.Boutique => (new[] { rail, bench, shelf }, new[] { rail, table, mannequin }),
            ShopFrontKind.Shoes => (new[] { shoes, bench }, new[] { Loose(FurnitureType.ShoeRack, 1.6f, 0.4f, 1.4f), table, bench }),
            ShopFrontKind.Electronics => (new[] { Loose(FurnitureType.DisplayTable, 1.4f, 0.6f, 0.9f), shelf, glass }, new[] { table }),
            ShopFrontKind.Sport => (new[] { Loose(FurnitureType.BallRack, 1.2f, 0.45f, 1.0f), shoes, rail, bench }, new[] { rail, Loose(FurnitureType.BallRack, 1.2f, 0.45f, 1.0f), mannequin }),
            ShopFrontKind.Bicycle => (new[] { bike, shelf }, new[] { bike, workbench }),
            ShopFrontKind.SportRental => (new[] { skis, shoes }, Array.Empty<Piece>()),
            ShopFrontKind.Hardware => (new[] { Loose(FurnitureType.Rack, 1.2f, 0.5f, 2.1f), workbench }, new[] { gondola }),
            ShopFrontKind.Interior => (new[] { books, shelf }, new[] { Loose(FurnitureType.Settee, 1.9f, 0.9f, 0.9f), armchair, low }),
            ShopFrontKind.Kiosk => (new[] { magazines, chilled, shelf, bench }, new[] { gondola, Loose(FurnitureType.MagazineRack, 0.7f, 0.7f, 1.6f), table }),
            ShopFrontKind.Souvenir => (new[] { shelf, glass }, new[] { table, Loose(FurnitureType.MagazineRack, 0.7f, 0.7f, 1.6f) }),
            ShopFrontKind.Toys => (new[] { Loose(FurnitureType.Shelf, 1.0f, 0.4f, 1.2f) }, new[] { table }),
            ShopFrontKind.Books => (new[] { books }, new[] { table, armchair }),
            ShopFrontKind.Florist => (new[] { produce, shelf }, new[] { produce, Loose(FurnitureType.PlantBig, 0.7f, 0.7f, 1.7f) }),
            ShopFrontKind.Post => (new[] { Loose(FurnitureType.DepositBoxes, 1.4f, 0.4f, 1.8f), bench, table }, new[] { table }),
            ShopFrontKind.Travel => (new[] { magazines, armchair }, new[] { low, armchair }),
            ShopFrontKind.Laundry => (new[] { Loose(FurnitureType.WashingMachine, 0.65f, 0.65f, 0.9f), table, bench }, new[] { table, bench }),
            ShopFrontKind.Office => (new[] { books }, Array.Empty<Piece>()),
            ShopFrontKind.Hairdresser => (new[] { shelf }, Array.Empty<Piece>()),
            ShopFrontKind.Beauty => (new[] { shelf }, new[] { Loose(FurnitureType.TreatmentBed, 0.7f, 1.9f, 0.75f), screen }),
            _ => (Array.Empty<Piece>(), Array.Empty<Piece>()),
        };
        s.Fill(kind == ShopFrontKind.Office ? 0.18f : ShopShare, walls, islands);
        // a rental whose walls are full and still bare stands rows of racks, back to back, across the floor
        if (kind == ShopFrontKind.SportRental)
        {
            s.Lane(1.4f);
            s.RackRows(0.165f, Loose(FurnitureType.BikeStand, 2.4f, 0.4f, 1.9f), Loose(FurnitureType.ShoeRack, 2.4f, 0.4f, 1.6f));
        }
    }

    /// <summary>
    /// A bank hall by what is done in it, nothing as filler: a clear lane from the way in to the tellers, the advice desks in
    /// one row on either side of it with screens between them, two places to wait at most, two leaflet stands, three plants.
    /// </summary>
    private static void FillBankHall(Laying s, BankStyle style)
    {
        s.KeepServed();
        s.Lane(1.4f);
        if (style != BankStyle.Village)
        {
            float v = Math.Max(3.6f, s.D * 0.45f);
            foreach (int way in new[] { -1, 1 })
            {
                bool before = false;
                for (float u = 1.6f; u + 0.7f <= s.L / 2 - 0.3f; u += 2.4f)
                    {
                        bool here = s.AdviceRow(way * u, v);
                        if (here && before) s.Put(FurnitureType.FoldingScreen, way * (u - 1.2f), v, 0.35f, 1.2f, 1.7f, Face.Right, 0f);
                        before = here;
                    }
            }
            // a large hall has a desk per 35 m2: what the row could not take stands in further rows, each desk with its screen
            var rows = new List<float> { v };
            // (and more while it is still bare: a hall of this size is advice places)
            bool More() => s.Room.Area > 100f && (s.AdviceDesks() < (int)(s.Room.Area / 35f) || s.Share() < 0.095f);
            for (float at = 3.2f; at <= s.D - 2.4f && More(); at += 0.2f)
            {
                if (rows.Any(x => Math.Abs(x - at) < 3f)) continue;
                bool any = false;
                for (float u = 1.6f; u + 0.7f <= s.L / 2 - 0.3f && More(); u += 2.4f)
                    foreach (int way in new[] { -1, 1 })
                        if (More() && s.AdviceRow(way * u, at))
                        {
                            s.Put(FurnitureType.FoldingScreen, way * (u + 1.2f), at, 0.35f, 1.2f, 1.7f, Face.Right, 0f);
                            any = true;
                        }
                if (any) rows.Add(at);
            }
        }
        for (int i = s.Count(FurnitureType.CoffeeTable), n = 0; i < (s.Room.Area >= 90f ? 2 : 1) && n < 2; n++)
            if (s.Waiting((n == 0 ? -1 : 1) * s.L / 3, 2.4f)) i++;
        for (int n = 0; n < 2; n++) s.One(n == 0 ? Wall.Left : Wall.Right, FurnitureType.MagazineRack, 1.6f, 0.5f, 0.35f, 1.3f, shrink: false);
        for (int i = s.Count(FurnitureType.Plant) + s.Count(FurnitureType.PlantBig), n = 0; i < 3 && n < 2; n++)
            if (s.Near(FurnitureType.PlantBig, (n == 0 ? -1 : 1) * (s.L / 2 - 0.6f), 0.8f, 0.6f, 0.6f, 1.7f, Face.Out, 1.6f)) i++;
    }

}
