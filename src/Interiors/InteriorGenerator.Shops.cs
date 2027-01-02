using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// A layout per kind of shop (#3301): every <see cref="RoomType.Shop"/> room whose front says what it sells
/// (<see cref="RoomPlan.Front"/>) is furnished by that kind, from a few shared pieces of a plan: a wall run,
/// gondola rows, a served counter, a till, centre tables. The plans are in
/// <c>docs/notes/terrain/commerce-layouts.md</c>. A plan is drawn in the room's own frame (<see cref="Laying"/>):
/// u along the wall of the way in, positive to the right of someone coming in, v from that wall into the room;
/// a key's dice mirrors it, so two shops of a kind side by side differ. A room with no kind keeps the generic pieces.
/// </summary>
public static partial class InteriorGenerator
{
    /// <summary>Every shop room takes this kind instead of its front's, for <c>--commercecheck</c> and the model viewer.</summary>
    internal static ShopFrontKind? FrontOverride;

    /// <summary>
    /// Each shop room's kind (#3301): the front of its own street door, else the building's (a shop building's), else
    /// what the building sells in play. After <see cref="DiningUnits"/> (a venue's room is no shop) and before
    /// <see cref="Furnish(InteriorLayout, Random)"/>. A block of flats' unit with no front of its own stays generic.
    /// </summary>
    private static void ShopKinds(InteriorLayout l, Footprint fp)
    {
        for (int f = 0; f < l.Floors.Count; f++)
        {
            var rooms = l.Floors[f].Rooms;
            for (int i = 0; i < rooms.Count; i++)
            {
                if (rooms[i].Type != RoomType.Shop) continue;
                var kind = ShopFrontKind.None;
                if (f == l.Below)
                    foreach (var d in fp.Doors)
                    {
                        // a unit's own door, glazed front first (a side door may show another kind)
                        if (d.Front == ShopFrontKind.None || d.Venue > 0 || kind != ShopFrontKind.None && d.Span <= 0
                            || l.EntranceOf(new DoorKey(fp.Key, d.Slot).ToString()) is not { Level: 0 } e || EntryRoom(rooms, e) != i) continue;
                        kind = d.Front;
                        if (d.Span > 0) break;
                    }
                // a shop building's rooms with no door of their own; upstairs never a bank or an empty unit
                if (kind == ShopFrontKind.None && l.Shop != Loot.ShopType.None)
                {
                    var main = f == l.Below ? fp.Door.Front : ShopFrontKind.None;
                    kind = main != ShopFrontKind.None ? main : StreetShops.FrontOfPlayShop(l.Shop, default, l.Key);
                }
                rooms[i].Front = FrontOverride ?? kind;
            }
        }
    }

    // ---- a plan in its room's frame ------------------------------------------------------------

    /// <summary>Which way a piece faces in a plan: into the room, back at the way in, to the right, to the left.</summary>
    private enum Face { In, Out, Right, Left }

    /// <summary>A wall of a plan: the back one (facing the way in), the two sides, the front one (the way in's).</summary>
    private enum Wall { Back, Left, Right, Front }

    private const float ShopAisle = 1.2f;

    /// <summary>A served counter's depth: 0.6 m of counter and the 0.9 m strip its staff stand in, inside the piece.</summary>
    private const float ServedDepth = 1.5f;

    private sealed partial class Laying
    {
        private readonly InteriorLayout _l;
        private readonly int _f;
        public readonly RoomPlan Room;
        private readonly List<RectPlan> _placed, _blocked;
        private readonly Random _rng;
        private readonly Vector2 _o, _n, _r;
        private readonly bool _mirror;
        private readonly string _key;
        private readonly List<Vector2> _spots = new();

        /// <summary>The way in's wall length and how deep the room runs from it, m.</summary>
        public readonly float L, D;

        private const float Inset = WallInset + 0.021f;

        public Laying(InteriorLayout l, int f, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
        {
            (_l, _f, Room, _placed, _blocked, _rng) = (l, f, r, placed, blocked, rng);
            _key = $"{l.Key}|{f}|{l.Floors[f].Rooms.IndexOf(r)}";
            _mirror = Odds("mirror") < 0.5;
            var way = r.Openings.Where(o => o.Kind is OpeningKind.Entry or OpeningKind.Door or OpeningKind.Arch)
                .OrderByDescending(o => o.Kind == OpeningKind.Entry).FirstOrDefault();
            float cx = (r.X0 + r.X1) / 2, cz = (r.Z0 + r.Z1) / 2;
            var side = way?.Side ?? Side.Front;
            // a narrow deep unit entered through its long side: laid out from its end, so the long walls hold the goods
            if (side is Side.Left or Side.Right ? r.Depth > 1.5f * r.Width : r.Width > 1.5f * r.Depth)
                side = side is Side.Left or Side.Right ? Side.Front : Side.Left;
            (_o, _n, _r, L, D) = side switch
            {
                Side.Front => (new Vector2(cx, r.Z0), new Vector2(0, 1), new Vector2(-1, 0), r.Width, r.Depth),
                Side.Back => (new Vector2(cx, r.Z1), new Vector2(0, -1), new Vector2(1, 0), r.Width, r.Depth),
                Side.Left => (new Vector2(r.X0, cz), new Vector2(1, 0), new Vector2(0, 1), r.Depth, r.Width),
                _ => (new Vector2(r.X1, cz), new Vector2(-1, 0), new Vector2(0, -1), r.Depth, r.Width),
            };
            // the way in stays clear 2 m into the room from a street door, 1.2 m from an inner one
            foreach (var o in r.Openings)
            {
                if (o.Kind == OpeningKind.Window) continue;
                float deep = o.Kind == OpeningKind.Entry ? 2.0f : 1.2f;
                blocked.Add(o.Edge != null ? Across(r, o, o.Width / 2 + 0.2f, deep) : Walk(r, o, deep));
            }
        }

        public double Odds(string what) => Core.Fnv.Unit(_key + "|" + what);

        /// <summary>A plan point's place in the room, world (interior-local) x and z.</summary>
        private Vector2 At(float u, float v) => _o + _r * (_mirror ? -u : u) + _n * v;

        private Vector2 Dir(Face face)
        {
            var right = _mirror ? -_r : _r;
            return face switch { Face.In => _n, Face.Out => -_n, Face.Right => right, _ => -right };
        }

        /// <summary>
        /// Stands a piece with its middle at (<paramref name="u"/>, <paramref name="v"/>), <paramref name="au"/> m along u and
        /// <paramref name="av"/> along v, facing <paramref name="face"/>, where it is free and leaves a way through.
        /// </summary>
        public bool Put(FurnitureType type, float u, float v, float au, float av, float h, Face face, float gap = 0.02f)
        {
            var c = At(u, v);
            bool vert = Math.Abs(_n.Y) > 0.5f;
            float ex = vert ? au : av, ez = vert ? av : au;
            var rect = new RectPlan(c.X - ex / 2, c.Y - ez / 2, c.X + ex / 2, c.Y + ez / 2);
            if (!Free(Room, rect, _placed, _blocked, gap) || !KeepsWay(Room, _placed, rect) || !Reaches(rect)) return false;
            // a served counter's body stands off its wall, so a window behind its staff is no matter; shelving
            // under a window is built low
            bool served = type == FurnitureType.TellerDesk || type == FurnitureType.ShopCounter && h <= 1.2f;
            if (!served && h > 1.0f && InWindow(rect))
            {
                if (type is not (FurnitureType.Shelf or FurnitureType.Rack or FurnitureType.Bookcase or FurnitureType.WineRack
                    or FurnitureType.ChilledCabinet or FurnitureType.GlassCase or FurnitureType.MagazineRack or FurnitureType.DepositBoxes
                    or FurnitureType.ShoeRack or FurnitureType.ClothesRail or FurnitureType.BikeStand)) return false;
                h = 1.0f;
            }
            var dir = Dir(face);
            int turns = dir.Y > 0.5f ? 0 : dir.X > 0.5f ? 1 : dir.Y < -0.5f ? 2 : 3;
            bool deepOnV = face is Face.In or Face.Out;
            Add(_l, _f, new Piece(type, deepOnV ? au : av, deepOnV ? av : au, h, false), rect, turns, _placed);
            return true;
        }

        /// <summary>Whether a tall piece there would stand in a window of the wall it is against.</summary>
        private bool InWindow(RectPlan p)
        {
            foreach (var o in Room.Openings)
            {
                if (o.Kind != OpeningKind.Window || o.Edge != null) continue;
                var (at, lo, hi) = o.Side switch
                {
                    Side.Front => (p.Z0 - Room.Z0, p.X0, p.X1),
                    Side.Back => (Room.Z1 - p.Z1, p.X0, p.X1),
                    Side.Left => (p.X0 - Room.X0, p.Z0, p.Z1),
                    _ => (Room.X1 - p.X1, p.Z0, p.Z1),
                };
                if (at < 0.2f && lo < o.Center + o.Width / 2 && hi > o.Center - o.Width / 2) return true;
            }
            return false;
        }

        /// <summary><see cref="Put"/> at the spot, else the nearest free one within <paramref name="reach"/>.</summary>
        public bool Near(FurnitureType type, float u, float v, float au, float av, float h, Face face, float reach = 2f, float gap = 0.02f)
        {
            for (int ring = 0; ring * 0.2f <= reach; ring++)
                for (int i = -ring; i <= ring; i++)
                    for (int k = -ring; k <= ring; k++)
                        if (Math.Max(Math.Abs(i), Math.Abs(k)) == ring && Put(type, u + i * 0.2f, v + k * 0.2f, au, av, h, face, gap)) return true;
            return false;
        }

        /// <summary>A wall's place for a piece <paramref name="deep"/> m off it, <paramref name="standoff"/> clear of it: its middle and way of facing.</summary>
        private (float U, float V, Face Face) On(Wall wall, float along, float deep, float standoff = 0) => wall switch
        {
            Wall.Back => (along, D - Inset - standoff - deep / 2, Face.Out),
            Wall.Front => (along, Inset + standoff + deep / 2, Face.In),
            Wall.Left => (-L / 2 + Inset + standoff + deep / 2, along, Face.Right),
            _ => (L / 2 - Inset - standoff - deep / 2, along, Face.Left),
        };

        private bool PutOn(Wall wall, FurnitureType type, float along, float len, float deep, float h, float standoff = 0)
        {
            var (u, v, face) = On(wall, along, deep, standoff);
            bool sideWall = wall is Wall.Left or Wall.Right;
            return Put(type, u, v, sideWall ? deep : len, sideWall ? len : deep, h, face, 0.012f);
        }

        /// <summary>
        /// Pieces side by side along a wall, up to <paramref name="max"/>, between <paramref name="from"/> and
        /// <paramref name="to"/> along it (v on a side wall, u on the back or front one; NaN: the wall's end).
        /// </summary>
        public int Run(Wall wall, FurnitureType type, float len, float deep, float h, int max, float from = float.NaN, float to = float.NaN)
        {
            bool sideWall = wall is Wall.Left or Wall.Right;
            float a = float.IsNaN(from) ? (sideWall ? Inset : -L / 2 + Inset) : from;
            float b = float.IsNaN(to) ? (sideWall ? D - Inset : L / 2 - Inset) : to;
            int n = 0;
            for (float s = a + len / 2; s <= b - len / 2 + 0.001f && n < max;)
                if (PutOn(wall, type, s, len, deep, h)) { n++; s += len + 0.04f; }
                else s += 0.15f;
            return n;
        }

        /// <summary>One piece against a wall as near <paramref name="along"/> as it stands, else a shorter one, else none.</summary>
        public bool One(Wall wall, FurnitureType type, float along, float len, float deep, float h, float standoff = 0, bool shrink = true)
        {
            bool sideWall = wall is Wall.Left or Wall.Right;
            foreach (float w in shrink ? new[] { len, len * 0.75f, len * 0.55f } : new[] { len })
                for (float off = 0; off <= (sideWall ? D : L); off += 0.15f)
                    if (PutOn(wall, type, along + off, w, deep, h, standoff) || off > 0 && PutOn(wall, type, along - off, w, deep, h, standoff)) return true;
            return false;
        }

        /// <summary>Any wall the generic placer finds, for what the plan could not stand where it wanted it.</summary>
        public bool Anywhere(FurnitureType type, float w, float d, float h, bool wall = true)
        {
            int before = _l.Furniture.Count;
            TryPlace(_l, _f, Room, new Piece(type, w, d, h, wall), _placed, _blocked, _rng);
            if (_l.Furniture.Count == before) return false;
            if (Reaches(null)) return true;
            _l.Furniture.RemoveAt(before);
            _placed.RemoveAt(_placed.Count - 1);
            return false;
        }

        /// <summary>Whether a walker still gets to everyone who serves, with <paramref name="add"/> standing too.</summary>
        private bool Reaches(RectPlan? add)
        {
            if (_spots.Count == 0) return true;
            var pieces = add == null ? _placed : new List<RectPlan>(_placed) { add };
            foreach (var spot in _spots)
                if (!CanReach(Room, pieces, spot.X, spot.Y, 0.6f)) return false;
            return true;
        }

        /// <summary>Keeps the floor before the last piece free for whoever it serves.</summary>
        public void Front(float deep = 0.8f)
        {
            var spot = UseSpot(_l.Furniture[^1], deep);
            _blocked.Add(spot);
            var at = new Vector2((spot.X0 + spot.X1) / 2, (spot.Z0 + spot.Z1) / 2);
            if (CanReach(Room, _placed, at.X, at.Y, 0.6f)) _spots.Add(at);
        }

        /// <summary>
        /// Rows running from the way in to the back, an aisle apart, between <paramref name="vFrom"/> and
        /// <paramref name="vTo"/>, <paramref name="margin"/> m kept from each side wall.
        /// </summary>
        public void Rows(FurnitureType type, float wide, float len, float h, float vFrom, float vTo, float margin, int max = 8)
        {
            float free = L - 2 * margin;
            int n = Math.Min(max, (int)((free + ShopAisle) / (wide + ShopAisle)));
            if (n < 1 && L >= wide + 2 * ShopAisle) n = 1;
            float pitch = wide + ShopAisle, u0 = -(n - 1) * pitch / 2;
            for (int i = 0; i < n; i++)
                for (float v = vFrom; v + len <= vTo + 0.001f; v += len + 0.02f)
                    Put(type, u0 + i * pitch, v + len / 2, wide, len, h, i % 2 == 0 ? Face.Right : Face.Left, 0.012f);
        }

        /// <summary>Pieces in a centred grid over the floor between <paramref name="vFrom"/> and <paramref name="vTo"/>, an aisle apart.</summary>
        public int Grid(FurnitureType type, float au, float av, float h, float vFrom, float vTo, float margin, int max = 6, Face face = Face.Out)
        {
            int nx = (int)((L - 2 * margin + ShopAisle) / (au + ShopAisle)), nz = (int)((vTo - vFrom + ShopAisle) / (av + ShopAisle));
            if (nx < 1) nx = 1;
            int n = 0;
            for (int k = 0; k < nz && n < max; k++)
                for (int i = 0; i < nx && n < max; i++)
                    if (Put(type, (i - (nx - 1) / 2f) * (au + ShopAisle), vFrom + av / 2 + k * (av + ShopAisle), au, av, h, face, 0.3f)) n++;
            return n;
        }

        /// <summary>
        /// The room's one <see cref="FurnitureType.ShopCounter"/>: served at the back wall, or along a side when
        /// <paramref name="side"/>, else a smaller one, else anywhere it stands.
        /// </summary>
        public void Served(float wide, float h, bool side = false, float along = 0f)
        {
            foreach (float w in new[] { wide, 2.0f, 1.5f, 1.1f })
            {
                if (w > wide) continue;
                // tall shelves behind it want a wall without a window: the back one, else a side one, else none
                foreach (float high in h > 1.2f ? new[] { h, 1.2f } : new[] { h })
                {
                    bool Right() => One(Wall.Right, FurnitureType.ShopCounter, Math.Max(D - Inset - w / 2 - 0.2f, D / 2), w, ServedDepth, high, shrink: false);
                    bool Back() => One(Wall.Back, FurnitureType.ShopCounter, along, w, ServedDepth, high, shrink: false);
                    if (side ? Right() || Back() : Back() || h > 1.2f && Right())
                    {
                        Front();
                        return;
                    }
                }
            }
            Counter();
        }

        /// <summary>The counter as a till by the door, on the left wall past the clear zone, its staff strip inside.</summary>
        public void Till(float wide = 1.6f)
        {
            if (PutOn(Wall.Left, FurnitureType.ShopCounter, Math.Min(1.2f + wide / 2, D - Inset - wide / 2), wide, ServedDepth, 1.0f)
                || PutOn(Wall.Left, FurnitureType.ShopCounter, 2.0f + wide / 2, wide, ServedDepth, 1.0f))
            {
                Front();
                return;
            }
            Served(wide, 1.0f, along: -L / 2);
        }

        /// <summary>A shop's counter wherever it stands: every shop that sells has one.</summary>
        private void Counter()
        {
            foreach (var (w, d) in new[] { (1.5f, ServedDepth), (1.5f, 0.6f), (1.1f, 0.6f), (0.8f, 0.5f) })
                foreach (bool wall in new[] { true, false })
                    if (Anywhere(FurnitureType.ShopCounter, w, d, 1.0f, wall)) return;
        }

        /// <summary>A table with a chair on the client's side (toward the way in) and one behind it: an advice place.</summary>
        public bool Advice(float u, float v)
        {
            if (!Near(FurnitureType.Desk, u, v, 1.4f, 0.7f, 0.75f, Face.In, 2.4f, 0.5f)) return false;
            var desk = _l.Furniture[^1];
            var c = new Vector2(desk.X, desk.Z) - _o;
            float du = c.Dot(_r) * (_mirror ? -1 : 1), dv = c.Dot(_n);
            Put(FurnitureType.Chair, du, dv - 0.65f, 0.5f, 0.5f, 0.9f, Face.In, 0f);
            Put(FurnitureType.Chair, du, dv + 0.65f, 0.5f, 0.5f, 0.9f, Face.Out, 0f);
            return true;
        }

        /// <summary>A mirror on a side wall at <paramref name="v"/>: hung, so it takes no floor.</summary>
        public bool Mirror(Wall wall, float v)
        {
            var (u, at, face) = On(wall, v, 0.025f);
            var c = At(u, at);
            var dir = Dir(face);
            var rect = new RectPlan(c.X - 0.27f, c.Y - 0.27f, c.X + 0.27f, c.Y + 0.27f);
            if (InWindow(rect) || _blocked.Any(b => b.Overlaps(rect))) return false;
            // its own thin footprint: nothing is placed where it hangs, and it hangs behind nothing
            float hx = dir.X != 0 ? 0.0125f : 0.27f, hz = dir.X != 0 ? 0.27f : 0.0125f;
            var thin = new RectPlan(c.X - hx, c.Y - hz, c.X + hx, c.Y + hz);
            if (_placed.Any(x => x.Overlaps(thin))) return false;
            _placed.Add(thin);
            _l.Furniture.Add(new FurniturePlan
            {
                Type = FurnitureType.Mirror, Floor = _f, X = c.X, Z = c.Y, W = 0.54f, D = 0.025f, H = 0.64f, Lift = 1.1f,
                Turns = dir.Y > 0.5f ? 0 : dir.X > 0.5f ? 1 : dir.Y < -0.5f ? 2 : 3,
            });
            return true;
        }

        /// <summary>A salon chair facing its mirror on a wall, or nothing where no mirror hangs.</summary>
        public bool Station(Wall wall, float along, bool tight = false)
        {
            // the chair's middle 0.85 m off the wall, turned to it; a narrow salon's stands closer
            var (u, v, face) = On(wall, along, 0.75f, (tight ? 0.6f : 0.85f) - Inset - 0.375f);
            var toWall = face switch { Face.Left => Face.Right, Face.Right => Face.Left, Face.In => Face.Out, _ => Face.In };
            bool side = wall is Wall.Left or Wall.Right;
            if (!Put(FurnitureType.SalonChair, u, v, side ? 0.75f : 0.7f, side ? 0.7f : 0.75f, 1.1f, toWall, tight ? 0.05f : 0.3f)) return false;
            if (Mirror(wall, along)) return true;
            _l.Furniture.RemoveAt(_l.Furniture.Count - 1);
            _placed.RemoveAt(_placed.Count - 1);
            return false;
        }
    }

    // ---- the kinds ---------------------------------------------------------------------------

    /// <summary>A shop room furnished by its front's kind (<see cref="RoomPlan.Front"/>).</summary>
    private static void ShopLayout(InteriorLayout l, int f, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
    {
        var s = new Laying(l, f, r, placed, blocked, rng);
        float len = s.L, deep = s.D;
        bool big = r.Area >= 60f;
        // a side run keeps this clear of the far wall, where the back run or the counter stands
        float sideTo = deep - 0.9f;

        // a gun shop's front is a sports shop's; a unit with another front beside it keeps its own plan
        if (l.Shop == Loot.ShopType.GunShop && r.Front == ShopFrontKind.Sport) { GunShop(s); return; }

        switch (r.Front)
        {
            case ShopFrontKind.Vacant:
                s.Anywhere(FurnitureType.Crate, 0.8f, 0.8f, 0.6f);
                s.Anywhere(FurnitureType.Shelf, 0.6f, 0.3f, 1.9f);
                break;

            case ShopFrontKind.Office:
                if (!s.Advice(len / 5, deep * 0.45f)) s.Anywhere(FurnitureType.Desk, 1.4f, 0.7f, 0.75f);
                if (big) { s.Advice(-len / 4, deep * 0.45f); s.Advice(0, deep * 0.75f); }
                s.Run(Wall.Back, FurnitureType.Shelf, 1.0f, 0.4f, 1.9f, 3);
                s.Anywhere(FurnitureType.Plant, 0.4f, 0.4f, 1.2f);
                break;

            case ShopFrontKind.Bank:
                Agency(s, l);
                break;

            case ShopFrontKind.Grocery:
            case ShopFrontKind.VillageShop:
            {
                bool village = r.Front == ShopFrontKind.VillageShop;
                s.Till();
                // the chilled wall at the back; a village shop's is its short cheese counter
                if (village) s.One(Wall.Back, FurnitureType.ChilledCabinet, len / 6, 1.6f, 0.7f, 1.2f);
                else s.Run(Wall.Back, FurnitureType.ChilledCabinet, 1.2f, 0.65f, 2.0f, 8);
                // fruit and vegetables to the right past the clear zone, the bread wall beyond
                s.Near(FurnitureType.ProduceTable, len / 4, 2.7f, 1.2f, 0.8f, 0.95f, Face.Out, 1.2f);
                if (!village) s.Near(FurnitureType.ProduceTable, len / 4, 4.0f, 1.2f, 0.8f, 0.95f, Face.Out, 1.2f);
                s.Run(Wall.Right, FurnitureType.Shelf, 1.2f, 0.4f, 1.8f, 2, 1.6f, sideTo);
                s.Run(Wall.Right, FurnitureType.Rack, 1.2f, 0.45f, 1.6f, 6, 1.6f, sideTo);
                s.Run(Wall.Left, FurnitureType.Shelf, 1.2f, 0.4f, 1.8f, 6, 3.2f, sideTo);
                s.Rows(FurnitureType.Gondola, 0.8f, 1.2f, 1.4f, 3.0f, deep - 0.7f - ShopAisle, 0.45f + ShopAisle, village ? 2 : 8);
                break;
            }

            case ShopFrontKind.Bakery:
            case ShopFrontKind.Butcher:
            case ShopFrontKind.Deli:
            {
                s.Served(Math.Min(len - 0.6f, 3.2f), 1.9f, side: deep >= 5.5f && s.Odds("counterside") < 0.5);
                if (r.Front == ShopFrontKind.Bakery)
                {
                    s.Near(FurnitureType.HighTable, len / 2 - 0.9f, 2.6f, 1.1f, 1.1f, 1.05f, Face.Out, 1.4f, 0.2f);
                    if (big) s.Near(FurnitureType.HighTable, -len / 2 + 0.9f, 2.6f, 1.1f, 1.1f, 1.05f, Face.Out, 1.4f, 0.2f);
                    s.Run(Wall.Left, FurnitureType.Shelf, 1.0f, 0.35f, 1.8f, 2, 1.4f, sideTo);
                }
                else if (r.Front == ShopFrontKind.Butcher)
                {
                    s.Run(Wall.Left, FurnitureType.ChilledCabinet, 1.2f, 0.65f, 1.2f, 3, 1.4f, sideTo);
                    s.One(Wall.Right, FurnitureType.Bench, 1.6f, 1.2f, 0.4f, 0.45f);
                }
                else
                {
                    s.Run(Wall.Left, FurnitureType.WineRack, 1.0f, 0.4f, 1.9f, 3, 1.4f, sideTo);
                    s.Run(Wall.Right, FurnitureType.WineRack, 1.0f, 0.4f, 1.9f, 2, 1.4f, sideTo);
                    s.Grid(FurnitureType.DisplayTable, 1.1f, 0.8f, 0.9f, 2.4f, deep - ServedDepth - ShopAisle, 1.4f, 2);
                }
                s.Anywhere(FurnitureType.Plant, 0.4f, 0.4f, 1.1f);
                break;
            }

            case ShopFrontKind.Pharmacy:
                // the Sichtwahl stands behind the counter, drawn with it; open shelves before it
                s.Served(Math.Min(len - 0.6f, 3.6f), 2.0f);
                s.Run(Wall.Left, FurnitureType.Shelf, 1.0f, 0.35f, 1.7f, 4, 1.4f, deep - ServedDepth - 0.9f);
                s.Run(Wall.Right, FurnitureType.Shelf, 1.0f, 0.35f, 1.7f, 4, 1.4f, deep - ServedDepth - 0.9f);
                s.Rows(FurnitureType.Gondola, 0.7f, 1.2f, 1.1f, 2.6f, deep - ServedDepth - 1.0f, 0.35f + ShopAisle, 2);
                s.Anywhere(FurnitureType.Armchair, 0.7f, 0.7f, 0.9f);
                break;

            case ShopFrontKind.Drugstore:
                s.Till();
                s.Run(Wall.Back, FurnitureType.Shelf, 1.2f, 0.4f, 1.8f, 8);
                s.Run(Wall.Right, FurnitureType.Shelf, 1.2f, 0.4f, 1.8f, 8, 1.4f, sideTo);
                s.Run(Wall.Left, FurnitureType.Shelf, 1.2f, 0.4f, 1.8f, 8, 3.2f, sideTo);
                s.Rows(FurnitureType.Gondola, 0.7f, 1.2f, 1.4f, 2.8f, deep - 0.4f - ShopAisle, 0.4f + ShopAisle);
                break;

            case ShopFrontKind.Optician:
            case ShopFrontKind.Jeweller:
            {
                bool jewels = r.Front == ShopFrontKind.Jeweller;
                s.Served(Math.Min(len - 0.6f, 1.6f), 1.0f, along: len / 4);
                float caseH = jewels ? 1.0f : 1.8f;
                s.Run(Wall.Left, FurnitureType.GlassCase, 1.2f, 0.45f, caseH, 6, 1.2f, sideTo);
                s.Run(Wall.Right, FurnitureType.GlassCase, 1.2f, 0.45f, caseH, 6, 1.2f, deep - ServedDepth);
                s.Advice(0, deep * 0.45f);
                s.Mirror(Wall.Left, deep - 0.5f);
                s.Mirror(Wall.Right, deep - ServedDepth - 0.2f);
                break;
            }

            case ShopFrontKind.Boutique:
            {
                // fitting cabins in the back corner, the till at the back beside them
                int cabins = s.Run(Wall.Back, FurnitureType.FittingCabin, 1.0f, 1.0f, 2.1f, big ? 3 : 1, len >= 3.6f ? len / 2 - 0.05f - (big ? 3.1f : 1.05f) : float.NaN);
                s.Served(Math.Min(len - 1.6f, 1.6f), 1.0f, along: -len / 4);
                s.Run(Wall.Left, FurnitureType.ClothesRail, 1.4f, 0.55f, 1.6f, 4, 1.4f, sideTo);
                s.Run(Wall.Right, FurnitureType.ClothesRail, 1.4f, 0.55f, 1.6f, 4, 1.4f, deep - (cabins > 0 ? 1.1f : 0.2f));
                s.Grid(FurnitureType.DisplayTable, 1.1f, 0.8f, 0.8f, 2.8f, deep - ServedDepth - ShopAisle, 0.55f + ShopAisle, big ? 4 : 1);
                s.Near(FurnitureType.Mannequin, len / 4, 2.4f, 0.55f, 0.55f, 1.8f, Face.Out, 1.6f, 0.1f);
                if (big) s.Near(FurnitureType.Mannequin, -len / 4, 2.4f, 0.55f, 0.55f, 1.8f, Face.Out, 1.6f, 0.1f);
                s.Mirror(Wall.Left, deep - 0.5f);
                break;
            }

            case ShopFrontKind.Shoes:
                s.Served(Math.Min(len - 1.0f, 1.6f), 1.0f, along: -len / 4);
                s.Run(Wall.Left, FurnitureType.Shelf, 1.2f, 0.35f, 1.8f, 8, 1.2f, sideTo);
                s.Run(Wall.Right, FurnitureType.Shelf, 1.2f, 0.35f, 1.8f, 8, 1.2f, sideTo);
                s.Near(FurnitureType.Bench, 0, deep * 0.5f, 0.5f, 1.3f, 0.45f, Face.Right, 1.6f, 0.4f);
                if (big) s.Near(FurnitureType.Bench, 0, deep * 0.5f + 2.0f, 0.5f, 1.3f, 0.45f, Face.Right, 1.6f, 0.4f);
                s.Near(FurnitureType.DisplayTable, len / 5, 2.6f, 1.0f, 0.7f, 0.6f, Face.Out, 1.4f, 0.3f);
                s.Mirror(Wall.Right, deep - 0.6f);
                break;

            case ShopFrontKind.Electronics:
                s.Served(Math.Min(len - 0.8f, 2.0f), 1.0f, along: len / 5);
                // screens on a wall, demo tables in two rows
                s.Run(Wall.Left, FurnitureType.Tv, 1.2f, 0.45f, 1.5f, 5, 1.2f, sideTo);
                s.Rows(FurnitureType.DisplayTable, 0.8f, 1.4f, 0.9f, 2.4f, deep - ServedDepth - 1.0f, 0.45f + ShopAisle, 2);
                s.Run(Wall.Right, FurnitureType.GlassCase, 1.2f, 0.45f, 1.05f, 4, 1.4f, sideTo);
                break;

            case ShopFrontKind.Sport:
                // balls and shoes on the walls, clothes on rails in the middle, a figure by the way in
                s.Served(Math.Min(len - 0.8f, 1.8f), 1.0f, along: len / 5);
                s.Run(Wall.Left, FurnitureType.BallRack, 1.2f, 0.45f, 1.0f, 3, 1.4f, sideTo);
                s.Run(Wall.Right, FurnitureType.ShoeRack, 1.2f, 0.4f, 1.8f, 4, 1.4f, sideTo);
                s.Near(FurnitureType.Mannequin, -len / 4, 2.4f, 0.55f, 0.55f, 1.8f, Face.Out, 1.6f, 0.1f);
                s.Near(FurnitureType.Bench, 0, deep * 0.55f, 0.45f, 1.2f, 0.45f, Face.Right, 1.6f, 0.4f);
                s.Grid(FurnitureType.ClothesRail, 1.2f, 0.55f, 1.6f, 2.6f, deep - ServedDepth - ShopAisle, 0.5f + ShopAisle, big ? 4 : 1);
                break;

            case ShopFrontKind.SportRental:
                // a long hand-over counter, the service bench, boot fitting in the middle, skis and boots round the walls
                s.Served(Math.Min(len - 0.6f, 3.2f), 1.0f);
                s.One(Wall.Left, FurnitureType.Workbench, deep - 1.0f, 1.4f, 0.6f, 0.9f);
                for (int g = 0; g < (r.Area >= 90f ? 2 : 1); g++)
                {
                    float v = deep * (r.Area >= 90f ? 0.35f + g * 0.3f : 0.45f);
                    s.Near(FurnitureType.Bench, -0.8f, v, 0.45f, 1.4f, 0.45f, Face.Right, 1.0f, 0.3f);
                    s.Near(FurnitureType.Bench, 0.8f, v, 0.45f, 1.4f, 0.45f, Face.Left, 1.0f, 0.3f);
                    s.Rug(0, v, 2.6f, 1.8f);
                }
                s.Run(Wall.Left, FurnitureType.BikeStand, 1.2f, 0.4f, 1.9f, 8, 1.4f, sideTo);
                s.Run(Wall.Right, FurnitureType.ShoeRack, 1.2f, 0.4f, 1.8f, 8, 1.4f, sideTo);
                s.Run(Wall.Back, FurnitureType.BikeStand, 1.2f, 0.4f, 1.9f, 4);
                s.Run(Wall.Front, FurnitureType.ShoeRack, 1.2f, 0.4f, 1.8f, 4);
                break;

            case ShopFrontKind.Bicycle:
                // the workshop corner at the back, bikes on stands along the wall and on the floor
                s.Served(Math.Min(len - 0.8f, 1.8f), 1.0f, along: len / 5);
                s.One(Wall.Back, FurnitureType.Workbench, -len / 2, 1.4f, 0.6f, 0.9f);
                s.Run(Wall.Left, FurnitureType.BikeStand, 1.7f, 0.6f, 1.0f, 4, 1.4f, sideTo);
                s.Run(Wall.Right, FurnitureType.Shelf, 1.4f, 0.5f, 1.6f, 3, 1.4f, sideTo);
                if (len >= 5f) s.Near(FurnitureType.BikeStand, len / 6, deep * 0.4f, 0.6f, 1.7f, 1.0f, Face.Left, 1.6f, 0.4f);
                break;

            case ShopFrontKind.Hardware:
                // the till with the cutting and key bench beside it, then tall dense aisles
                s.Till(1.4f);
                s.Run(Wall.Left, FurnitureType.Workbench, 1.2f, 0.6f, 0.9f, 1, 2.6f, sideTo);
                s.Run(Wall.Left, FurnitureType.Rack, 1.6f, 0.5f, 2.1f, 6, 2.6f, sideTo);
                s.Run(Wall.Right, FurnitureType.Rack, 1.6f, 0.5f, 2.1f, 8, 1.4f, sideTo);
                s.Run(Wall.Back, FurnitureType.Rack, 1.6f, 0.5f, 2.1f, 6);
                s.Rows(FurnitureType.Gondola, 0.8f, 1.2f, 2.0f, 2.6f, deep - 0.5f - ShopAisle, 0.5f + ShopAisle);
                break;

            case ShopFrontKind.Interior:
                // a furniture shop: settees and chairs set out to sit in, shelves round them
                s.Served(Math.Min(len - 0.8f, 1.6f), 1.0f, along: len / 4);
                s.Run(Wall.Left, FurnitureType.Bookcase, 1.2f, 0.35f, 2.0f, 4, 1.4f, sideTo);
                s.Run(Wall.Right, FurnitureType.Shelf, 1.2f, 0.4f, 1.8f, 3, 1.4f, sideTo);
                s.Near(FurnitureType.Settee, -len / 6, deep * 0.45f, 1.9f, 0.9f, 0.9f, Face.Out, 1.8f, 0.5f);
                s.Near(FurnitureType.Armchair, len / 4, deep * 0.45f, 0.8f, 0.8f, 0.9f, Face.Out, 1.8f, 0.5f);
                s.Grid(FurnitureType.DisplayTable, 1.1f, 0.8f, 0.7f, deep * 0.6f, deep - ServedDepth - ShopAisle, 1.2f, 3);
                s.Anywhere(FurnitureType.Plant, 0.5f, 0.5f, 1.3f);
                break;

            case ShopFrontKind.Kiosk:
            case ShopFrontKind.Souvenir:
                s.Till(1.4f);
                s.Run(Wall.Right, FurnitureType.MagazineRack, 1.0f, 0.35f, 1.6f, 6, 1.2f, sideTo);
                s.Run(Wall.Back, FurnitureType.Shelf, 1.0f, 0.4f, 1.8f, 6);
                s.Run(Wall.Left, FurnitureType.MagazineRack, 1.0f, 0.35f, 1.6f, 4, 3.0f, sideTo);
                if (r.Front == ShopFrontKind.Souvenir) s.Grid(FurnitureType.DisplayTable, 1.0f, 0.7f, 0.85f, 2.6f, deep - 0.5f - ShopAisle, 0.4f + ShopAisle, 3);
                else s.Grid(FurnitureType.MagazineRack, 0.7f, 0.7f, 1.6f, 2.8f, deep - 0.5f - ShopAisle, 0.4f + ShopAisle, 2);
                break;

            case ShopFrontKind.Toys:
                s.Till(1.4f);
                s.Run(Wall.Right, FurnitureType.Shelf, 1.2f, 0.4f, 1.8f, 8, 1.2f, sideTo);
                s.Run(Wall.Back, FurnitureType.Shelf, 1.2f, 0.4f, 1.8f, 6);
                s.Run(Wall.Left, FurnitureType.Shelf, 1.2f, 0.4f, 1.2f, 4, 3.0f, sideTo);
                s.Grid(FurnitureType.DisplayTable, 1.0f, 0.8f, 0.6f, 2.6f, deep - 0.4f - ShopAisle, 0.4f + ShopAisle, 4);
                s.Anywhere(FurnitureType.ToyBox, 0.8f, 0.5f, 0.5f);
                break;

            case ShopFrontKind.Books:
                s.Till(1.4f);
                s.Run(Wall.Right, FurnitureType.Bookcase, 1.2f, 0.35f, 2.1f, 8, 1.2f, sideTo);
                s.Run(Wall.Back, FurnitureType.Bookcase, 1.2f, 0.35f, 2.1f, 6);
                s.Run(Wall.Left, FurnitureType.Bookcase, 1.2f, 0.35f, 2.1f, 6, 3.0f, sideTo);
                s.Grid(FurnitureType.DisplayTable, 1.2f, 0.8f, 0.8f, 2.6f, deep - 0.35f - 1.6f, 0.35f + ShopAisle, big ? 3 : 1);
                s.Anywhere(FurnitureType.Armchair, 0.8f, 0.8f, 0.9f);
                break;

            case ShopFrontKind.Hairdresser:
            {
                // two or three waiting seats by the way in, basins at the back, every chair at a mirror of its own
                s.Till(1.2f);
                int chairs = 0;
                // the side walls first, then what the back and front walls have left between windows, door and basins
                void Stations(int most, bool tight = false)
                {
                    foreach (var wall in new[] { Wall.Right, Wall.Left, Wall.Back, Wall.Front })
                    {
                        bool across = wall is Wall.Back or Wall.Front;
                        float end = across ? len / 2 - 0.8f : deep - 0.8f;
                        for (float at = across ? -end : 0.8f; at <= end && chairs < most; at += 0.1f)
                            if (s.Station(wall, at, tight)) chairs++;
                    }
                }
                // two chairs before anything else takes their walls
                Stations(2);
                Stations(2, tight: true);
                for (int i = 0; i < (big ? 3 : 2); i++) s.One(Wall.Left, FurnitureType.Armchair, 0.6f + i * 0.85f, 0.7f, 0.7f, 0.9f, shrink: false);
                s.Run(Wall.Back, FurnitureType.Sink, 0.7f, 0.55f, 0.9f, 2);
                Stations(10);
                if (chairs == 0) s.Anywhere(FurnitureType.SalonChair, 0.7f, 0.75f, 1.1f);
                s.Run(Wall.Back, FurnitureType.Shelf, 1.0f, 0.4f, 1.8f, 1);
                s.Anywhere(FurnitureType.Plant, 0.4f, 0.4f, 1.1f);
                break;
            }

            case ShopFrontKind.Beauty:
            {
                // treatment beds with a screen between them, a nail table, the products on shelves
                s.Till(1.2f);
                int beds = 0;
                for (float v = 1.8f; v <= deep - 0.8f && beds < 3; v += 0.25f)
                    if (s.Put(FurnitureType.TreatmentBed, len / 2 - 1.0f, v, 1.9f, 0.7f, 0.75f, Face.Left, 0.5f))
                    {
                        s.Put(FurnitureType.FoldingScreen, len / 2 - 0.65f, v + 0.6f, 1.2f, 0.35f, 1.7f, Face.In, 0f);
                        beds++;
                    }
                if (beds == 0) s.Anywhere(FurnitureType.TreatmentBed, 0.7f, 1.9f, 0.75f);
                s.Advice(-len / 5, deep * 0.45f);
                s.Run(Wall.Back, FurnitureType.Shelf, 1.0f, 0.4f, 1.8f, 3);
                s.One(Wall.Left, FurnitureType.Armchair, 3.2f, 0.7f, 0.7f, 0.9f);
                s.Anywhere(FurnitureType.Plant, 0.4f, 0.4f, 1.1f);
                break;
            }

            case ShopFrontKind.Florist:
                s.Served(Math.Min(len - 1.0f, 1.6f), 1.0f, along: -len / 4);
                // buckets on their steps, along both walls and in the middle
                s.Run(Wall.Right, FurnitureType.ProduceTable, 1.2f, 0.7f, 0.95f, 4, 1.2f, sideTo);
                s.Run(Wall.Left, FurnitureType.ProduceTable, 1.2f, 0.7f, 0.95f, 3, 1.6f, sideTo);
                s.Grid(FurnitureType.ProduceTable, 1.0f, 0.7f, 0.8f, 2.6f, deep - ServedDepth - ShopAisle, 0.7f + ShopAisle, 2);
                s.Anywhere(FurnitureType.Plant, 0.5f, 0.5f, 1.3f);
                s.Anywhere(FurnitureType.Plant, 0.5f, 0.5f, 1.3f);
                break;

            case ShopFrontKind.Post:
                s.Served(Math.Min(len - 0.6f, 3.2f), 1.1f);
                s.Run(Wall.Right, FurnitureType.Shelf, 1.2f, 0.4f, 1.8f, 3, 1.4f, deep - ServedDepth - 0.9f);
                s.Near(FurnitureType.Stanchions, 0, deep - ServedDepth - 1.3f, Math.Min(1.8f, len - 2f), 0.3f, 0.98f, Face.Out, 0.8f, 0f);
                s.One(Wall.Left, FurnitureType.DisplayTable, 2.6f, 1.2f, 0.55f, 0.95f);
                break;

            case ShopFrontKind.Travel:
                // the counter at the side, two advice desks, brochures on a wall
                s.Served(Math.Min(len - 0.8f, 1.5f), 1.0f, along: len / 4);
                s.Advice(-len / 5, deep * 0.4f);
                s.Advice(len / 5, deep * 0.55f);
                s.Run(Wall.Left, FurnitureType.MagazineRack, 1.0f, 0.3f, 1.6f, 4, 1.4f, sideTo);
                s.Anywhere(FurnitureType.Plant, 0.4f, 0.4f, 1.2f);
                break;

            case ShopFrontKind.Laundry:
                s.Till(1.3f);
                s.Run(Wall.Right, FurnitureType.WashingMachine, 0.65f, 0.65f, 0.9f, 8, 1.2f, sideTo);
                s.Run(Wall.Back, FurnitureType.Dryer, 0.65f, 0.65f, 0.9f, 4);
                s.Near(FurnitureType.Bench, 0, deep * 0.5f, 0.45f, 1.4f, 0.45f, Face.Right, 1.6f, 0.4f);
                break;

            default:
                // a kind without a plan of its own (a new one): a counter and racks
                s.Served(Math.Min(len - 0.8f, 2.0f), 1.0f);
                s.Run(Wall.Right, FurnitureType.Rack, 1.6f, 0.5f, 1.6f, 3, 1.4f, sideTo);
                break;
        }
        FillShop(s, r.Front);
    }

    /// <summary>A gun shop: the counter at the back, the locked racks on the wall behind it, gear on the walls.</summary>
    private static void GunShop(Laying s)
    {
        float along = Math.Min(s.L - 1.2f, 2.0f);
        // the racks first, a strip left before them for the staff, then the counter before the strip
        s.One(Wall.Back, FurnitureType.GunLocker, -0.35f, 0.6f, 0.45f, 1.8f);
        s.One(Wall.Back, FurnitureType.GunLocker, 0.35f, 0.6f, 0.45f, 1.8f);
        if (s.One(Wall.Back, FurnitureType.ShopCounter, 0, along, 0.6f, 1.0f, standoff: 1.35f)) s.Front();
        else s.Served(along, 1.0f);
        s.Run(Wall.Left, FurnitureType.GlassCase, 1.2f, 0.45f, 1.05f, 2, 1.4f, s.D - 1.6f);
        s.Run(Wall.Right, FurnitureType.Shelf, 1.2f, 0.4f, 1.8f, 3, 1.4f, s.D - 1.6f);
        s.Near(FurnitureType.ClothesRail, 0, s.D * 0.4f, 0.55f, 1.2f, 1.6f, Face.Right, 1.2f, 0.4f);
    }

    /// <summary>The pieces of #3301 at the sizes the plans place them, for the model viewer.</summary>
    private static readonly Piece[] CommercePieces =
    {
        new(FurnitureType.CashMachine, 0.75f, 0.55f, 1.7f, true),
        new(FurnitureType.DepositBoxes, 1.6f, 0.4f, 1.8f, true),
        new(FurnitureType.Gondola, 1.2f, 0.8f, 1.4f, false),
        new(FurnitureType.ChilledCabinet, 1.2f, 0.65f, 2.0f, true),
        new(FurnitureType.ProduceTable, 1.2f, 0.8f, 0.95f, false),
        new(FurnitureType.ClothesRail, 1.4f, 0.55f, 1.6f, true),
        new(FurnitureType.FittingCabin, 1.0f, 1.0f, 2.1f, true),
        new(FurnitureType.DisplayTable, 1.1f, 0.8f, 0.85f, false),
        new(FurnitureType.GlassCase, 1.2f, 0.45f, 1.05f, true),
        new(FurnitureType.SalonChair, 0.7f, 0.75f, 1.1f, false),
        new(FurnitureType.BikeStand, 1.7f, 0.6f, 1.1f, true),
        new(FurnitureType.Mannequin, 0.55f, 0.55f, 1.8f, false),
        new(FurnitureType.MagazineRack, 1.0f, 0.35f, 1.6f, true),
        new(FurnitureType.TreatmentBed, 0.7f, 1.9f, 0.75f, false),
        new(FurnitureType.FoldingScreen, 1.2f, 0.35f, 1.7f, false),
    };

    /// <summary>Whole rooms in the model viewer: each kind of shop in a 10 x 13 m building, and the three bank layouts.</summary>
    [Core.Showcase("Interiors")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseCommerce()
    {
        foreach (var kind in Enum.GetValues<ShopFrontKind>())
            if (kind != ShopFrontKind.None)
                yield return ($"Shop - {kind}", () =>
                {
                    FrontOverride = kind;
                    // the first of them that is no bank
                    var tile = CommerceBuilding(9f, 11f, 40);
                    int i = Enumerable.Range(0, 39).FirstOrDefault(i => BuildingFootprint.Compute(tile, i, null, null) is { } fp && !BuildingFootprint.IsBank(fp));
                    try { return ShowcaseRoom(tile, i); }
                    finally { FrontOverride = null; }
                });
        foreach (var (style, w, d) in new[] { (BankStyle.CounterHall, 16f, 14f), (BankStyle.Advice, 14f, 12f), (BankStyle.Village, 9f, 9f) })
            yield return ($"Bank - {style}", () =>
            {
                var tile = CommerceBuilding(w, d, 80);
                for (int i = 0; i < tile.Buildings.Count; i++)
                    if (BuildingFootprint.Compute(tile, i, null, null) is { } fp && BuildingFootprint.IsBank(fp)
                        && Generate(tile, i, null, null) is { BankStyle: var made } && made == style)
                        return ShowcaseRoom(tile, i);
                return new Node3D();
            });
    }

    private static BuildingTile CommerceBuilding(float w, float d, int count) => new()
    {
        Id = new TileId(2600, 1200),
        Buildings = Enumerable.Range(0, count).Select(i => BowlingProbe.Box(500, 500, w, d, 4f, BuildingKind.Commercial)).ToList(),
    };

    private static Node3D ShowcaseRoom(BuildingTile tile, int index)
    {
        var layout = Generate(tile, index, null, null)!;
        // cut open for the viewer: no ceiling, so the room is seen from above
        var mesh = InteriorMeshBuilder.Build(layout);
        var v = new List<Vector3>();
        var c = new List<Color>();
        for (int i = 0; i + 2 < mesh.Vertices.Length; i += 3)
            if (Math.Min(mesh.Vertices[i].Y, Math.Min(mesh.Vertices[i + 1].Y, mesh.Vertices[i + 2].Y)) < 2.5f)
                for (int k = 0; k < 3; k++) { v.Add(mesh.Vertices[i + k]); c.Add(mesh.Colors[i + k]); }
        var node = InteriorNode.Create(layout, mesh with { Vertices = v.ToArray(), Colors = c.ToArray() },
            Styles.StyleKit.Material(Styles.MaterialRole.Interior), Transform3D.Identity);
        foreach (var leaf in node.GetChildren().OfType<DoorLeaf>()) leaf.Visible = false;
        node.Position = new Vector3(0, 0.05f, 0);   // clear of the viewer's floor plane
        return node;
    }
}
