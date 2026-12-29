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
        private float Share()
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
            ShopFrontKind.SportRental => (new[] { skis, shoes, bench }, new[] { skis, bench }),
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
            ShopFrontKind.Bank => (new[] { magazines, bench, Loose(FurnitureType.PlantBig, 0.6f, 0.6f, 1.7f) }, new[] { table, armchair }),
            ShopFrontKind.Hairdresser => (new[] { armchair, shelf }, new[] { Loose(FurnitureType.SalonChair, 0.75f, 0.7f, 1.1f), low }),
            ShopFrontKind.Beauty => (new[] { shelf }, new[] { Loose(FurnitureType.TreatmentBed, 0.7f, 1.9f, 0.75f), screen }),
            _ => (Array.Empty<Piece>(), Array.Empty<Piece>()),
        };
        s.Fill(kind == ShopFrontKind.Office ? 0.18f : ShopShare, walls, islands);
    }

    /// <summary>A bank hall's groups, as many as its floor holds: advice desks on rugs, places to wait, leaflets, plants.</summary>
    private static void FillBankHall(Laying s, BankStyle style)
    {
        s.KeepServed();
        float area = s.Room.Area;
        // a large counter hall has a second row of places on a side wall
        if (style == BankStyle.CounterHall && area >= 150f && s.One(Wall.Left, FurnitureType.TellerDesk, s.D * 0.7f, 2.4f, ServedDepth, 1.15f, shrink: false))
            s.Front();
        int desks = style == BankStyle.Village ? 0 : Math.Min(6, (int)(area / 40f));
        for (int i = 0; i < desks; i++)
        {
            float u = (i % 2 == 0 ? 1 : -1) * s.L / 4, v = s.D * (i < 2 ? 0.35f : i < 4 ? 0.6f : 0.2f);
            if (s.Advice(u, v)) s.Rug(u, v, 2.2f, 2.2f);
        }
        for (int i = 0, groups = Math.Min(3, 1 + (int)(area / 90f)); i < groups; i++)
            s.Waiting((i % 2 == 0 ? -1 : 1) * s.L / 4, i < 2 ? 3.0f : s.D * 0.5f);
        if (s.Put(FurnitureType.DisplayTable, 0, s.D * 0.4f, 1.1f, 0.6f, 1.05f, Face.Out, ShopAisle)) s.Rug(0, s.D * 0.4f, 2.0f, 1.6f);
        s.Fill(BankShare,
            new[] { Loose(FurnitureType.MagazineRack, 1.0f, 0.35f, 1.6f), Loose(FurnitureType.Bench, 1.2f, 0.4f, 0.45f), Loose(FurnitureType.PlantBig, 0.6f, 0.6f, 1.7f), Loose(FurnitureType.Armchair, 0.75f, 0.75f, 0.9f) },
            new[] { Loose(FurnitureType.PlantBig, 0.7f, 0.7f, 1.8f), Loose(FurnitureType.DisplayTable, 1.1f, 0.6f, 1.05f) });
    }
}
