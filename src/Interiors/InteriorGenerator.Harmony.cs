using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;
using HVec = System.Numerics.Vector2;

namespace UnitSport.Interiors;

/// <summary>
/// A custom interior's rooms furnished by rule (#2486, <c>docs/notes/tools/custom-interiors.md</c>): a bed that sees the door and stands
/// out of its line, a sofa with a wall behind it, a stove apart from the sink, a clear path from door to door, a plant in an empty
/// corner, and decor (paintings, curtains, lamps, vases, a rug in the room's colours) hung and set by the Bagua grid laid from the main
/// door. The rules are in <see cref="HarmonyRules"/> and the candidate search in <see cref="HarmonyPlacer"/>, both pure; this part reads a
/// plan's room into them and writes what they choose back as furniture. Only a layout from the custom folder gets it (its plan's
/// <c>House</c> hash carries <see cref="HouseLayouts.FurnishingRules"/>); generated and approved interiors are furnished as before.
/// </summary>
public static partial class InteriorGenerator
{
    /// <summary>Whether this plan is a custom interior, furnished by the rules (its hash carries their version).</summary>
    private static bool Harmonic(InteriorLayout l) => HouseLayouts.RulesOf(l.House) > 0;

    internal static HKind HKindOf(RoomType t) => t switch
    {
        RoomType.Living => HKind.Living,
        RoomType.Bedroom or RoomType.GuestRoom => HKind.Bedroom,
        RoomType.Office or RoomType.Study => HKind.Office,
        RoomType.Kitchen => HKind.Kitchen,
        RoomType.Dining => HKind.Dining,
        RoomType.Bathroom or RoomType.WC => HKind.Bathroom,
        RoomType.Hall or RoomType.Lobby => HKind.Hall,
        _ => HKind.Other,
    };

    private static HRole HRoleOf(FurnitureType t) => t switch
    {
        FurnitureType.Bed or FurnitureType.SingleBed => HRole.Bed,
        FurnitureType.Sofa => HRole.Sofa,
        FurnitureType.Desk => HRole.Desk,
        FurnitureType.Table => HRole.Table,
        FurnitureType.CoffeeTable => HRole.CoffeeTable,
        FurnitureType.Stove => HRole.Stove,
        FurnitureType.Fridge => HRole.Fridge,
        FurnitureType.Counter => HRole.Counter,
        FurnitureType.Sink => HRole.Sink,
        FurnitureType.Toilet => HRole.Toilet,
        FurnitureType.Tv => HRole.Tv,
        FurnitureType.Mirror => HRole.Mirror,
        FurnitureType.Armchair => HRole.Armchair,
        FurnitureType.Chair => HRole.Chair,
        FurnitureType.Nightstand => HRole.Nightstand,
        FurnitureType.Plant or FurnitureType.PlantBig => HRole.Plant,
        FurnitureType.Rug or FurnitureType.RoundRug or FurnitureType.RunnerRug => HRole.Rug,
        FurnitureType.Painting => HRole.Painting,
        FurnitureType.Curtains => HRole.Curtain,
        FurnitureType.FloorLamp or FurnitureType.TableLamp => HRole.Lamp,
        FurnitureType.Candles => HRole.Candles,
        FurnitureType.Vase => HRole.Vase,
        FurnitureType.WallClock => HRole.Clock,
        FurnitureType.Shelf or FurnitureType.Bookcase or FurnitureType.WallShelf => HRole.Shelf,
        FurnitureType.Aquarium => HRole.Aquarium,
        FurnitureType.Bowl => HRole.Bowl,
        FurnitureType.Cushions => HRole.Cushions,
        _ => HRole.Other,
    };

    private static HPiece HPieceOf(FurniturePlan p) =>
        new(HRoleOf(p.Type), p.X, p.Z, p.W, p.D, p.H, p.Lift, p.Turns, DecorLook.ElementOf(p.Type, p.Look));


    /// <summary>The decor pieces at the size the furnishing gives them: the model viewer's "Furniture" set shows each at it (#2486).</summary>
    private static readonly Piece[] DecorPieces =
    {
        new(FurnitureType.Painting, 1.0f, 0.06f, 0.65f, true), new(FurnitureType.Curtains, 1.9f, 0.1f, 2.2f, true),
        new(FurnitureType.FloorLamp, 0.35f, 0.35f, 1.55f, false), new(FurnitureType.TableLamp, 0.22f, 0.22f, 0.4f, false),
        new(FurnitureType.Vase, 0.18f, 0.18f, 0.36f, false), new(FurnitureType.Candles, 0.3f, 0.12f, 0.2f, false),
        new(FurnitureType.WallClock, 0.34f, 0.06f, 0.34f, true), new(FurnitureType.WallShelf, 0.9f, 0.22f, 0.28f, true),
        new(FurnitureType.Bowl, 0.3f, 0.3f, 0.1f, false), new(FurnitureType.Aquarium, 1.0f, 0.4f, 1.2f, true),
        new(FurnitureType.Cushions, 0.8f, 0.28f, 0.2f, false), new(FurnitureType.PlantBig, 0.6f, 0.6f, 1.6f, false),
        new(FurnitureType.RoundRug, 1.5f, 1.5f, 0.02f, false), new(FurnitureType.RunnerRug, 0.8f, 2.4f, 0.02f, false),
    };

    /// <summary>Every look of the custom interiors' decor: each painting's picture, each plant, a rug in each palette, a set room (#2486).</summary>
    [Showcase("Furniture", "Decor")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseDecor()
    {
        Func<Node3D> One(FurnitureType type, float w, float d, float h, float lift, int look) => () =>
        {
            var layout = new InteriorLayout { StoreyHeight = 3f };
            layout.Furniture.Add(new FurniturePlan { Type = type, W = w, D = d, H = h, Lift = lift, Look = look });
            var node = InteriorNode.Create(layout, InteriorMeshBuilder.Build(layout), Styles.StyleKit.Material(Styles.MaterialRole.Interior), Transform3D.Identity);
            foreach (var leaf in node.GetChildren().OfType<DoorLeaf>()) leaf.Visible = false;
            return node;
        };
        for (int m = 0; m < DecorLook.Motifs; m++)
            yield return ($"Painting {m} ({DecorLook.Palettes[m % DecorLook.Palettes.Length].Name})", One(FurnitureType.Painting, 1.0f, 0.06f, 0.65f, 0, DecorLook.Make(m, m)));
        for (int m = 0; m < DecorLook.Plants; m++)
            yield return ($"Plant {m}", One(FurnitureType.PlantBig, 0.6f, 0.6f, 1.6f, 0, DecorLook.Make(0, m)));
        for (int pal = 0; pal < DecorLook.Palettes.Length; pal++)
        {
            string name = DecorLook.Palettes[pal].Name;
            yield return ($"Rug {name}", One(FurnitureType.Rug, 2.2f, 1.6f, 0.02f, 0, DecorLook.Make(pal, 0)));
            yield return ($"Round rug {name}", One(FurnitureType.RoundRug, 1.5f, 1.5f, 0.02f, 0, DecorLook.Make(pal, 0)));
            yield return ($"Curtains {name}", One(FurnitureType.Curtains, 1.9f, 0.1f, 2.2f, 0.05f, DecorLook.Make(pal, 0)));
            yield return ($"Cushions {name}", One(FurnitureType.Cushions, 0.8f, 0.28f, 0.2f, 0, DecorLook.Make(pal, 0)));
            yield return ($"Vase {name}", One(FurnitureType.Vase, 0.18f, 0.18f, 0.36f, 0, DecorLook.Make(pal, 0)));
        }
    }

    /// <summary>The room as the rules see it: its core, polygon and openings, the way people come in, and the walls it shares with a toilet.</summary>
    internal static HRoom HRoomOf(InteriorLayout l, int f, int ri)
    {
        var floor = l.Floors[f];
        var r = floor.Rooms[ri];
        var room = new HRoom
        {
            Kind = HKindOf(r.Type), X0 = r.X0, Z0 = r.Z0, X1 = r.X1, Z1 = r.Z1, Ceiling = l.ClearOf(r),
            Poly = r.Corners().Select(c => new HVec(c.X, c.Y)).ToArray(),
        };
        foreach (var o in r.Openings)
        {
            var (at, outward, _) = r.WallFrame(o);
            room.Openings.Add(new HOpening(o.Kind == OpeningKind.Window, o.Kind == OpeningKind.Arch, new HVec(at.X, at.Y), new HVec(-outward.X, -outward.Y), o.Width, o.Bottom, o.Top));
        }
        // the way in: a doorway to the circulation (hall, lobby, landing), else the street door, else the widest
        int best = -1;
        float bestScore = float.MinValue;
        for (int i = 0; i < r.Openings.Count; i++)
        {
            var o = r.Openings[i];
            if (o.Kind == OpeningKind.Window) continue;
            float score = o.Width + (o.Kind == OpeningKind.Entry ? 5 : 0) + (o.Kind == OpeningKind.Arch ? -0.5f : 0)
                + (o.Other >= 0 && o.Other < floor.Rooms.Count && floor.Rooms[o.Other].Type is RoomType.Hall or RoomType.Lobby or RoomType.Landing or RoomType.Corridor ? 10 : 0);
            if (score > bestScore) { best = i; bestScore = score; }
        }
        room.MainDoor = best;
        for (int j = 0; j < floor.Rooms.Count; j++)
        {
            var o = floor.Rooms[j];
            if (j == ri || o.Type is not (RoomType.WC or RoomType.Bathroom)) continue;
            float z0 = Math.Max(r.Z0, o.Z0), z1 = Math.Min(r.Z1, o.Z1), x0 = Math.Max(r.X0, o.X0), x1 = Math.Min(r.X1, o.X1);
            if (z1 - z0 > 0.3f && (Math.Abs(r.X1 - o.X0) < 0.4f || Math.Abs(r.X0 - o.X1) < 0.4f))
                room.ToiletWalls.Add((new HVec(Math.Abs(r.X1 - o.X0) < 0.4f ? r.X1 : r.X0, z0), new HVec(Math.Abs(r.X1 - o.X0) < 0.4f ? r.X1 : r.X0, z1)));
            if (x1 - x0 > 0.3f && (Math.Abs(r.Z1 - o.Z0) < 0.4f || Math.Abs(r.Z0 - o.Z1) < 0.4f))
                room.ToiletWalls.Add((new HVec(x0, Math.Abs(r.Z1 - o.Z0) < 0.4f ? r.Z1 : r.Z0), new HVec(x1, Math.Abs(r.Z1 - o.Z0) < 0.4f ? r.Z1 : r.Z0)));
        }
        return room;
    }

    /// <summary>The rules judged on one room of a finished plan, from the furniture standing in it (what <c>--houselayoutcheck</c> prints).</summary>
    public static HReport HarmonyReport(InteriorLayout l, int f, int ri)
    {
        var room = HRoomOf(l, f, ri);
        var pieces = l.Furniture.Where(p => p.Floor == f && p.X > room.X0 && p.X < room.X1 && p.Z > room.Z0 && p.Z < room.Z1).Select(HPieceOf).ToList();
        return HarmonyRules.Score(room, pieces);
    }

    /// <summary>
    /// After everything else is placed (a gun locker or a safe comes last, from its own pass): a custom interior's rooms are looked at
    /// once more. A wall piece that something now stands in front of is taken down, and a piece that shuts the way is taken out.
    /// </summary>
    private static void HarmonyFinish(InteriorLayout l)
    {
        for (int f = 0; f < l.Floors.Count; f++)
            for (int ri = 0; ri < l.Floors[f].Rooms.Count; ri++)
            {
                if (HKindOf(l.Floors[f].Rooms[ri].Type) == HKind.Other) continue;
                var room = HRoomOf(l, f, ri);
                bool In(FurniturePlan p) => p.Floor == f && p.X > room.X0 && p.X < room.X1 && p.Z > room.Z0 && p.Z < room.Z1;
                for (int guard = 0; guard < 40; guard++)
                {
                    var mine = l.Furniture.Where(In).ToList();
                    var pieces = mine.Select(HPieceOf).ToList();
                    int bad = pieces.FindIndex(q => HarmonyRules.IsWallPiece(q) && q.Role != HRole.Curtain && !HarmonyRules.WallClear(room, pieces, q));
                    if (bad >= 0) { l.Furniture.Remove(mine[bad]); continue; }
                    if (!HarmonyWalk.Reaches(room, pieces))
                    {
                        int k = pieces.FindLastIndex(q => q.OnFloor && q.Role is not (HRole.Bed or HRole.Sofa or HRole.Desk or HRole.Stove or HRole.Toilet or HRole.Table));
                        if (k >= 0) { l.Furniture.Remove(mine[k]); continue; }
                    }
                    break;
                }
            }
    }

    /// <summary>The wall pieces of a finished room that are not clear (for a message): what they are, where, and what they hit.</summary>
    public static string HarmonyWhyWall(InteriorLayout l, int f, int ri)
    {
        var room = HRoomOf(l, f, ri);
        var pieces = l.Furniture.Where(p => p.Floor == f && p.X > room.X0 && p.X < room.X1 && p.Z > room.Z0 && p.Z < room.Z1).Select(HPieceOf).ToList();
        return string.Join("; ", pieces.Where(HarmonyRules.IsWallPiece).Where(q => q.Role != HRole.Curtain && !HarmonyRules.WallClear(room, pieces, q))
            .Select(q => string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0} at ({1:F2}, {2:F2}) lift {3:F2} hits {4}", q.Role, q.X, q.Z, q.Lift,
                string.Join(",", pieces.Where(t => t != q && t.Rect.Overlaps(q.Rect.Grow(0.04f))).Select(t => $"{t.Role}@{t.X:F2},{t.Z:F2} lift {t.Lift:F2} h {t.H:F2}")))));
    }

    /// <summary>Quarter turns of a piece whose front faces <paramref name="dir"/>.</summary>
    private static int TurnsFacing(HVec dir) =>
        Math.Abs(dir.X) > Math.Abs(dir.Y) ? (dir.X > 0 ? 1 : 3) : (dir.Y > 0 ? 0 : 2);

    /// <summary>
    /// Furnishes one room of a custom interior by the rules. False for a room type the rules do not cover (it is furnished as any
    /// other room is); true when it is done.
    /// </summary>
    private static bool Dress(InteriorLayout l, int f, int ri, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
    {
        if (HKindOf(l.Floors[f].Rooms[ri].Type) == HKind.Other) return false;
        new Dresser(l, f, ri, placed, blocked, rng).Run();
        return true;
    }

    private sealed class Dresser
    {
        private readonly InteriorLayout _l;
        private readonly int _f, _ri;
        private readonly RoomPlan _r;
        private readonly HRoom _room;
        private readonly List<HPiece> _hp = new();
        private readonly List<RectPlan> _placed, _blocked;
        private readonly Random _rng;
        private readonly int _palette;
        private readonly float _clear;
        private readonly HKind _kind;
        private FurniturePlan? _main;

        public Dresser(InteriorLayout l, int f, int ri, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
        {
            (_l, _f, _ri, _placed, _blocked, _rng) = (l, f, ri, placed, blocked, rng);
            var floor = l.Floors[f];
            _r = floor.Rooms[ri];
            _room = HRoomOf(l, f, ri);
            _kind = _room.Kind;
            _palette = (int)((uint)StableHash($"{l.Key}|palette|{f}|{ri}") % (uint)DecorLook.Palettes.Length);
            _clear = l.ClearOf(_r);
            // a stair, a landing or a hole under the room's footprint is no place for furniture
            var rect = new RectPlan(_r.X0, _r.Z0, _r.X1, _r.Z1);
            foreach (var fl in floor.AllFlights())
                if (fl.Area(0.6f, 0.6f).Overlaps(rect)) _blocked.Add(fl.Area(0.6f, 0.6f));
            foreach (var g in floor.Landings)
            {
                var gr = new RectPlan(g.X0 - 0.5f, g.Z0 - 0.5f, g.X1 + 0.5f, g.Z1 + 0.5f);
                if (gr.Overlaps(rect)) _blocked.Add(gr);
            }
        }

        private List<HRect> Blocked() => _blocked.Select(b => new HRect(b.X0, b.Z0, b.X1, b.Z1)).ToList();
        private static RectPlan Plan(HRect r) => new(r.X0, r.Z0, r.X1, r.Z1);
        private int Look(int shape = 0) => DecorLook.Make(_palette, shape);
        private int Roll(int salt, int n) => (int)((uint)StableHash($"{_l.Key}|decor|{_f}|{_ri}|{salt}") % (uint)n);
        private float Load => _hp.Sum(q => q.Role is HRole.Rug or HRole.Curtain ? 0f : q.OnFloor ? 1f : 0.4f);
        private float CapLoad => 3 + 0.6f * _room.Area - 1.2f;
        private HPiece? MainPiece => _main == null ? null : HPieceOf(_main);

        // what was added, in order: the walk can be given back by taking the last of it away (decor and extras first)
        private readonly List<(FurniturePlan Plan, HPiece Piece, List<RectPlan> Rects)> _log = new();

        private FurniturePlan Commit(FurnitureType type, HPiece p, int look = 0, bool track = true)
        {
            var fp = new FurniturePlan { Type = type, Floor = _f, X = p.X, Z = p.Z, Turns = p.Turns, W = p.W, D = p.D, H = p.H, Lift = p.Lift, Look = look };
            _l.Furniture.Add(fp);
            var hpiece = p with { Element = DecorLook.ElementOf(type, look) | p.Element };
            _hp.Add(hpiece);
            var rects = new List<RectPlan>();
            if (track && p.OnFloor) { var rc = Plan(p.Rect); _placed.Add(rc); rects.Add(rc); }
            _log.Add((fp, hpiece, rects));
            return fp;
        }

        private static bool IsMainRole(HRole r) => r is HRole.Bed or HRole.Sofa or HRole.Desk or HRole.Stove or HRole.Toilet or HRole.Table;

        /// <summary>The walk from door to door and to each main piece is a hard rule: the last floor pieces that are not a main piece go until it holds.</summary>
        private void Enforce()
        {
            while (!HarmonyWalk.Reaches(_room, _hp))
            {
                int k = _log.FindLastIndex(e => e.Piece.OnFloor && !IsMainRole(e.Piece.Role));
                if (k < 0) return;
                var (fp, piece, rects) = _log[k];
                _log.RemoveAt(k);
                _l.Furniture.Remove(fp);
                _hp.Remove(piece);
                foreach (var rc in rects) _placed.Remove(rc);
                // what stood on it goes with it
                foreach (var e in _log.Where(e => !e.Piece.OnFloor && e.Piece.Lift >= piece.Lift + piece.H - 0.02f && e.Piece.Role is HRole.Lamp or HRole.Vase or HRole.Bowl or HRole.Candles or HRole.Cushions && e.Piece.Rect.Overlaps(piece.Rect)).ToList())
                {
                    _log.Remove(e);
                    _l.Furniture.Remove(e.Plan);
                    _hp.Remove(e.Piece);
                }
            }
        }

        /// <summary>Whether a floor piece would stand in front of something hung on the wall.</summary>
        private bool ClearsWalls(HPiece p)
        {
            if (!p.OnFloor || p.H <= 0.5f) return true;
            var after = _hp.Append(p).ToList();
            return _hp.Where(q => HarmonyRules.IsWallPiece(q) && q.Role != HRole.Curtain).All(q => HarmonyRules.WallClear(_room, after, q));
        }

        /// <summary>Wall pieces that ended up covering an opening, tall furniture or each other are taken down: skipped, not squeezed in.</summary>
        private void Prune()
        {
            for (bool again = true; again;)
            {
                again = false;
                foreach (var e in _log.Where(e => HarmonyRules.IsWallPiece(e.Piece) && e.Piece.Role != HRole.Curtain).Reverse().ToList())
                    if (!HarmonyRules.WallClear(_room, _hp, e.Piece))
                    {
                        _log.Remove(e); _l.Furniture.Remove(e.Plan); _hp.Remove(e.Piece);
                        again = true;
                        break;
                    }
            }
        }

        /// <summary>Where the bedside tables stand: flush with the head, one each side of a double bed, one at the left of a single.</summary>
        private static IEnumerable<HPiece> Stands(HPiece bed)
        {
            var side = new HVec(-bed.Front.Y, bed.Front.X);
            int sides = bed.W >= 1.3f ? 2 : 1;
            foreach (int sign in new[] { 1, -1 }.Take(sides))
            {
                var spot = bed.Centre + side * (sign * (bed.W / 2 + 0.05f + 0.225f)) + bed.Back * (bed.D / 2 - 0.22f);
                yield return new HPiece(HRole.Nightstand, spot.X, spot.Y, 0.45f, 0.4f, 0.5f, 0, bed.Turns);
            }
        }

        private bool StandsFit(HPiece bed)
        {
            var with = _hp.Append(bed).ToList();
            return Stands(bed).All(n => HarmonyPlacer.Valid(_room, with, Blocked(), n, 0f));
        }

        /// <summary>A tall piece across a line from a door to a door or a window shuts the path.</summary>
        private bool Crosses(HPiece c) => c.H > 0.95f && c.Role != HRole.Plant && HarmonyRules.PathLines(_room).Any(l => c.Rect.Grow(0.15f).Crosses(l.A, l.B));

        /// <summary>The best candidate by the rules that the plan's own checks (Free, KeepsWay) and the room's walk also take.</summary>
        private FurniturePlan? Main(FurnitureType type, float w, float d, float h, HFamily fam, float[] gaps, float gap = 0.05f, int look = 0, float lift = 0,
            Func<HPiece, float>? bonus = null, Func<HPiece, bool>? accept = null, int maxTurns = 4)
        {
            var proto = new HPiece(HRoleOf(type), 0, 0, w, d, h, lift, 0, DecorLook.ElementOf(type, look));
            foreach (var c in HarmonyPlacer.Rank(_room, _hp, Blocked(), proto, fam, gaps, gap, maxTurns, bonus, accept))
            {
                var rc = Plan(c.Piece.Rect);
                bool solid = c.Piece.OnFloor;
                if (solid && (!Free(_r, rc, _placed, _blocked, gap) || !KeepsWay(_r, _placed, rc))) continue;
                if (solid && (!HarmonyWalk.Reaches(_room, _hp.Append(c.Piece).ToList()) || !ClearsWalls(c.Piece))) continue;
                return Commit(type, c.Piece, look);
            }
            return null;
        }

        /// <summary>A piece at a given spot, when the hard constraints and the plan's own checks allow it.</summary>
        private FurniturePlan? At(FurnitureType type, HVec centre, int turns, float w, float d, float h, float lift = 0, int look = 0, float gap = 0.02f)
        {
            var p = new HPiece(HRoleOf(type), centre.X, centre.Y, w, d, h, lift, turns, DecorLook.ElementOf(type, look));
            if (!HarmonyPlacer.Valid(_room, _hp, Blocked(), p, gap)) return null;
            var rc = Plan(p.Rect);
            if (p.OnFloor && (!Free(_r, rc, _placed, _blocked, gap) || !KeepsWay(_r, _placed, rc))) return null;
            if (p.OnFloor && (!HarmonyWalk.Reaches(_room, _hp.Append(p).ToList()) || !ClearsWalls(p))) return null;
            return Commit(type, p, look);
        }

        /// <summary>A mat: flat, anywhere inside the room, over what is there, not over another mat nor across a doorway.</summary>
        private FurniturePlan? Mat(FurnitureType type, HVec centre, int turns, float w, float d, int look)
        {
            var p = new HPiece(HRole.Rug, centre.X, centre.Y, w, d, 0.02f, 0, turns, DecorLook.ElementOf(type, look));
            var rc = p.Rect;
            if (rc.X0 < _r.X0 + 0.15f || rc.X1 > _r.X1 - 0.15f || rc.Z0 < _r.Z0 + 0.15f || rc.Z1 > _r.Z1 - 0.15f) return null;
            foreach (var q in new[] { new HVec(rc.X0, rc.Z0), new HVec(rc.X1, rc.Z0), new HVec(rc.X1, rc.Z1), new HVec(rc.X0, rc.Z1) })
                if (!_room.Contains(q) || _room.EdgeDistance(q) < 0.12f) return null;
            if (_hp.Any(q => q.Role == HRole.Rug && q.Rect.Overlaps(rc))) return null;
            return Commit(type, p, look, track: false);
        }

        /// <summary>A wall piece, flush on the wall's face at a height, in the best spot the bonus gives, clear of every opening and of tall furniture.</summary>
        private FurniturePlan? Hang(FurnitureType type, float w, float h, float lift, Func<HPiece, float>? bonus = null, float d = 0.06f, int look = 0)
        {
            if (lift + h > _clear - 0.1f) return null;
            var proto = new HPiece(HRoleOf(type), 0, 0, w, d, h, lift, 0, DecorLook.ElementOf(type, look));
            foreach (var c in HarmonyPlacer.Rank(_room, _hp, [], proto, HFamily.Wall, [0f], 0f, 4, bonus, c => HarmonyRules.WallClear(_room, _hp, c) && OnSolidWall(c)))
            {
                var back = c.Piece.Back;
                // the placer keeps its pieces off the wall by the furniture inset; a picture goes the last centimetre
                return Commit(type, c.Piece with { X = c.Piece.X + back.X * 0.015f, Z = c.Piece.Z + back.Y * 0.015f }, look, false);
            }
            return null;
        }

        private bool OnSolidWall(HPiece c)
        {
            var b = c.Back;
            HVec a0, a1;
            if (Math.Abs(b.X) > 0.5f) { a0 = new HVec(c.X + b.X * c.HalfX, c.Z - c.HalfZ); a1 = new HVec(c.X + b.X * c.HalfX, c.Z + c.HalfZ); }
            else { a0 = new HVec(c.X - c.HalfX, c.Z + b.Y * c.HalfZ); a1 = new HVec(c.X + c.HalfX, c.Z + b.Y * c.HalfZ); }
            return _room.Cover(a0, a1, b * 0.14f).Solid >= 0.95f;
        }

        /// <summary>A small thing on a piece's top, <paramref name="along"/> across it and <paramref name="across"/> toward its front.</summary>
        private FurniturePlan? OnTop(FurniturePlan host, FurnitureType type, float w, float d, float h, float along = 0, float across = 0, int look = 0)
        {
            var hz = HPieceOf(host);
            var side = new HVec(-hz.Front.Y, hz.Front.X);
            var centre = hz.Centre + side * along + hz.Front * across;
            var p = new HPiece(HRoleOf(type), centre.X, centre.Y, w, d, h, host.Lift + host.H, host.Turns, DecorLook.ElementOf(type, look));
            if (!hz.Rect.Grow(0.02f).Contains(centre)) return null;
            if (_hp.Any(q => !q.OnFloor && q.Lift >= host.Lift + host.H - 0.01f && q.Role is not (HRole.Painting or HRole.Clock or HRole.Rug or HRole.Curtain) && q.Rect.Overlaps(p.Rect))) return null;
            return Commit(type, p, look, false);
        }

        private FurniturePlan? Host(FurnitureType t) =>
            _l.Furniture.LastOrDefault(p => p.Floor == _f && p.Type == t && p.X > _room.X0 && p.X < _room.X1 && p.Z > _room.Z0 && p.Z < _room.Z1);

        private int N(params FurnitureType[] t) =>
            _l.Furniture.Count(p => p.Floor == _f && t.Contains(p.Type) && p.X > _room.X0 && p.X < _room.X1 && p.Z > _room.Z0 && p.Z < _room.Z1);

        /// <summary>The plain placement, for what the rules found no room for: a wall piece the room still needs.</summary>
        private void Plain(Piece pc)
        {
            int before = _l.Furniture.Count, placedBefore = _placed.Count;
            TryPlace(_l, _f, _r, pc, _placed, _blocked, _rng);
            for (int i = before; i < _l.Furniture.Count; i++)
            {
                var hpiece = HPieceOf(_l.Furniture[i]);
                _hp.Add(hpiece);
                _log.Add((_l.Furniture[i], hpiece, _placed.Skip(placedBefore).ToList()));
            }
        }

        private void Wall(Piece pc, Func<HPiece, float>? bonus = null)
        {
            if (Main(pc.Type, pc.W, pc.D, pc.H, HFamily.Wall, [0f], 0.05f, 0, 0, bonus, c => !Crosses(c)) == null
                && Main(pc.Type, pc.W, pc.D, pc.H, HFamily.Wall, [0f], 0.05f, 0, 0, bonus) == null) Plain(pc);
        }

        // ---- the program of each room ------------------------------------------------------------------------------------------
        public void Run()
        {
            var list = Pieces(_r.Type, _r, _rng, _l.Kind).ToList();
            var handled = new HashSet<Piece>();
            FurniturePlan? mainB = null;
            switch (_kind)
            {
                case HKind.Living:
                {
                    var sofa = list.FirstOrDefault(p => p.Type == FurnitureType.Sofa);
                    if (sofa != null)
                    {
                        handled.Add(sofa);
                        _main = Main(sofa.Type, sofa.W, sofa.D, sofa.H, HFamily.Wall, [0f])
                            ?? Main(sofa.Type, 1.6f, 0.85f, 0.8f, HFamily.Wall | HFamily.Grid, [0f, 0.5f]);
                    }
                    var tv = list.FirstOrDefault(p => p.Type == FurnitureType.Tv);
                    if (tv != null)
                    {
                        handled.Add(tv);
                        var s = MainPiece;
                        // on the wall the sofa faces, as near its middle as it fits
                        FurniturePlan? t = s == null ? null : Main(tv.Type, tv.W, tv.D, tv.H, HFamily.Wall, [0f],
                            bonus: c => (HGeo.AngleBetween(c.Front, -s.Front) < 20f ? 4f : -4f) - Math.Abs((c.Centre - s.Centre).Dot(new HVec(-s.Front.Y, s.Front.X))) * 0.5f,
                            accept: c => !Crosses(c));
                        if (t == null) Wall(tv);
                    }
                    if (MainPiece is { } sf)
                    {
                        var coffee = list.FirstOrDefault(p => p.Type == FurnitureType.CoffeeTable);
                        FurniturePlan? ct = null;
                        if (coffee != null)
                        {
                            handled.Add(coffee);
                            ct = At(coffee.Type, sf.Centre + sf.Front * (sf.D / 2 + 0.4f + coffee.D / 2), _main!.Turns, coffee.W, coffee.D, coffee.H, gap: 0f);
                        }
                        // armchairs close the group, turned to the table
                        if (ct != null && _room.Area >= 16)
                        {
                            var side = new HVec(-sf.Front.Y, sf.Front.X);
                            foreach (int sign in new[] { -1, 1 })
                                At(FurnitureType.Armchair, HPieceOf(ct).Centre + side * (sign * (ct.W / 2 + 0.7f)), TurnsFacing(-side * sign), 0.8f, 0.8f, 0.9f, gap: 0f);
                        }
                    }
                    break;
                }
                case HKind.Bedroom:
                {
                    var bed = list.FirstOrDefault(p => p.Type is FurnitureType.Bed or FurnitureType.SingleBed);
                    if (bed != null)
                    {
                        handled.Add(bed);
                        // the spot along the wall where a table fits at each side of the head, else any
                        _main = Main(bed.Type, bed.W, bed.D, bed.H, HFamily.Wall, [0f], accept: c => StandsFit(c))
                            ?? Main(bed.Type, bed.W, bed.D, bed.H, HFamily.Wall, [0f])
                            ?? Main(bed.Type, bed.W, bed.D, bed.H, HFamily.Wall | HFamily.Grid, [0f, 0.6f]);
                        // the bedside tables first: nothing else may take their place at the head
                        if (MainPiece is { } placedBed)
                            foreach (var n in Stands(placedBed)) At(FurnitureType.Nightstand, n.Centre, _main!.Turns, 0.45f, 0.4f, 0.5f, gap: 0f);
                    }
                    break;
                }
                case HKind.Office:
                {
                    foreach (var dk in list.Where(p => p.Type == FurnitureType.Desk).Take(2))
                    {
                        handled.Add(dk);
                        var d = Main(dk.Type, dk.W, dk.D, dk.H, HFamily.Wall | HFamily.Facing, [0f, 0.55f, 0.9f, 1.15f], 0.3f)
                            ?? Main(dk.Type, dk.W, dk.D, dk.H, HFamily.Wall, [0f]);
                        if (d == null) continue;
                        if (_main == null) _main = d; else mainB = d;
                        // the chair, on the sitter's side, turned to the desk
                        var dp = HPieceOf(d);
                        At(FurnitureType.Chair, dp.Centre + dp.Front * (dp.D / 2 + 0.35f), (d.Turns + 2) & 3, 0.5f, 0.5f, 0.9f, gap: 0f);
                    }
                    break;
                }
                case HKind.Kitchen:
                {
                    var counter = list.FirstOrDefault(p => p.Type == FurnitureType.Counter);
                    FurniturePlan? cn = null;
                    if (counter != null)
                    {
                        handled.Add(counter);
                        cn = Main(counter.Type, counter.W, counter.D, counter.H, HFamily.Wall, [0f]);
                        if (cn == null) Plain(counter);
                    }
                    if (cn != null)
                    {
                        // the sink is the counter's end farthest from the door: the stove keeps its distance from it
                        var cp = HPieceOf(cn);
                        var along = new HVec(-cp.Front.Y, cp.Front.X);
                        var door = _room.Main?.At ?? cp.Centre;
                        int sign = (cp.Centre + along - door).Length() > (cp.Centre - along - door).Length() ? 1 : -1;
                        _hp.Add(new HPiece(HRole.Sink, cp.X + along.X * sign * (cp.W / 2 - 0.35f), cp.Z + along.Y * sign * (cp.W / 2 - 0.35f), 0.6f, 0.5f, 0, 0, cp.Turns, HElement.Water));
                    }
                    var fridge = list.FirstOrDefault(p => p.Type == FurnitureType.Fridge);
                    if (fridge != null) { handled.Add(fridge); Wall(fridge); }
                    var stove = list.FirstOrDefault(p => p.Type == FurnitureType.Stove);
                    if (stove != null)
                    {
                        handled.Add(stove);
                        _main = Main(stove.Type, stove.W, stove.D, stove.H, HFamily.Wall, [0f], bonus: c => cn == null ? 0 : -0.3f * c.Centre.DistanceTo(HPieceOf(cn).Centre));
                        if (_main == null) Plain(stove);
                    }
                    break;
                }
                case HKind.Dining:
                {
                    var table = list.FirstOrDefault(p => p.Type == FurnitureType.Table);
                    if (table != null)
                    {
                        handled.Add(table);
                        // the spot where the most chairs fit round it (at least four), else any
                        _main = Main(table.Type, table.W, table.D, table.H, HFamily.Grid, [0f], 0.45f, accept: c => ChairPairs(c).Count >= 2, maxTurns: 2)
                            ?? Main(table.Type, table.W, table.D, table.H, HFamily.Grid, [0f], 0.45f, maxTurns: 2)
                            ?? Main(table.Type, 1.4f, 0.8f, table.H, HFamily.Grid, [0f], 0.3f, maxTurns: 2);
                        if (_main != null) Chairs(HPieceOf(_main));
                    }
                    break;
                }
                case HKind.Bathroom:
                {
                    foreach (var pc in list.Where(p => p.Type is FurnitureType.Bathtub or FurnitureType.Sink)) { handled.Add(pc); Wall(pc); }
                    foreach (var pc in list.Where(p => p.Type == FurnitureType.Toilet)) { handled.Add(pc); if (Main(pc.Type, pc.W, pc.D, pc.H, HFamily.Wall, [0f]) == null) Plain(pc); }
                    break;
                }
            }
            // the rest of the room's list: against the walls, the windows kept clear
            foreach (var pc in list.Where(p => !handled.Contains(p)))
            {
                if (pc.Type is FurnitureType.Plant or FurnitureType.Rug or FurnitureType.Nightstand) continue;   // by the decor below
                if (pc.Type == FurnitureType.Desk) { Main(pc.Type, pc.W, pc.D, pc.H, HFamily.Wall | HFamily.Facing, [0f, 0.55f, 0.9f], 0.3f); continue; }
                Wall(pc);
            }
            Decorate(mainB);
            Enforce();
            Prune();
        }

        /// <summary>Chairs in pairs round a table: two on each long side, and one at each end when it is long.</summary>
        private void Chairs(HPiece t)
        {
            foreach (var (a, b) in ChairPairs(t))
            {
                var ra = Plan(a.Rect);
                if (!Free(_r, ra, _placed, _blocked, 0f) || !Free(_r, Plan(b.Rect), _placed.Append(ra).ToList(), _blocked, 0f)) continue;
                Commit(FurnitureType.Chair, a);
                Commit(FurnitureType.Chair, b);
            }
        }

        /// <summary>The pairs of chairs that fit round a table: two on each long side, one at each end when it is long.</summary>
        private List<(HPiece, HPiece)> ChairPairs(HPiece t)
        {
            var side = new HVec(-t.Front.Y, t.Front.X);
            var pairs = new List<((HVec, int), (HVec, int))>();
            float k = Math.Min(0.5f, t.W / 4);
            foreach (int sign in new[] { -1, 1 })
                foreach (int s in new[] { -1, 1 })
                    pairs.Add(((t.Centre + side * (s * k) + t.Front * (sign * (t.D / 2 + 0.28f)), TurnsFacing(-t.Front * sign)),
                        (t.Centre - side * (s * k) + t.Front * (sign * (t.D / 2 + 0.28f)), TurnsFacing(-t.Front * sign))));
            if (t.W >= 1.7f)
                pairs.Add(((t.Centre + side * (t.W / 2 + 0.28f), TurnsFacing(-side)), (t.Centre - side * (t.W / 2 + 0.28f), TurnsFacing(side))));
            var fit = new List<(HPiece, HPiece)>();
            var done = new HashSet<(int, int)>();
            foreach (var ((pa, ta), (pb, tb)) in pairs)
            {
                var key = ((int)(MathF.Round(pa.X * 10)) + (int)MathF.Round(pb.X * 10), (int)MathF.Round(pa.Y * 10) + (int)MathF.Round(pb.Y * 10));
                if (!done.Add(key)) continue;
                var a = new HPiece(HRole.Chair, pa.X, pa.Y, 0.5f, 0.5f, 0.9f, 0, ta);
                var b = new HPiece(HRole.Chair, pb.X, pb.Y, 0.5f, 0.5f, 0.9f, 0, tb);
                if (!HarmonyPlacer.Valid(_room, _hp.Append(t).ToList(), Blocked(), a, 0f) || !HarmonyPlacer.Valid(_room, _hp.Append(t).Append(a).ToList(), Blocked(), b, 0f)) continue;
                fit.Add((a, b));
            }
            return fit;
        }

        // ---- what the room gets beyond its furniture -----------------------------------------------------------------------------
        private void Decorate(FurniturePlan? mainB)
        {
            var mp = MainPiece;
            bool dwell = _kind is HKind.Living or HKind.Bedroom or HKind.Office or HKind.Dining;
            bool walls = dwell || _kind == HKind.Hall;
            var main = _main;

            // a mat under the group it belongs to
            if (_kind == HKind.Living && mp is { } sofa && _room.Area >= 12)
            {
                var c = sofa.Centre + sofa.Front * (sofa.D / 2 + 0.85f);
                if (Mat(FurnitureType.Rug, c, main!.Turns, sofa.W + 0.5f, 1.9f, Look()) == null) Mat(FurnitureType.Rug, c, main.Turns, sofa.W, 1.5f, Look());
            }
            if (_kind == HKind.Bedroom && mp is { } bed)
            {
                var c = bed.Centre + bed.Front * (bed.D * 0.18f);
                if (Mat(FurnitureType.Rug, c, main!.Turns, bed.W + 0.9f, bed.D * 0.62f + 0.4f, Look()) == null)
                    Mat(FurnitureType.Rug, c, main.Turns, bed.W + 0.5f, bed.D * 0.5f, Look());
                // bedside tables flush with the head, a lamp on each: a pair
                int sides = bed.W >= 1.3f ? 2 : 1;
                var stands = _l.Furniture.Where(q => q.Floor == _f && q.Type == FurnitureType.Nightstand && q.X > _room.X0 && q.X < _room.X1 && q.Z > _room.Z0 && q.Z < _room.Z1).ToList();
                if (stands.Count == sides) foreach (var ns in stands) OnTop(ns, FurnitureType.TableLamp, 0.22f, 0.22f, 0.4f, 0, 0, Look());
                commitCushions(bed, 0.78f, 0.3f, 0.14f, 0.5f, bed.D / 2 - 0.45f, 0);
            }

            // curtains on every window that has the wall beside it free
            foreach (var o in _room.Windows.ToList())
            {
                if (o.Width < 0.6f || _kind == HKind.Bathroom || o.Top + 0.2f > _clear) continue;
                var cp = o.At + o.In * 0.07f;
                var piece = new HPiece(HRole.Curtain, cp.X, cp.Y, o.Width + 0.7f, 0.1f, Math.Min(o.Top + 0.13f, _clear - 0.1f), 0.05f, TurnsFacing(o.In));
                if (_room.Doors.Any(dr => dr.At.DistanceTo(cp) < (o.Width + 0.7f) / 2 + dr.Width / 2 + 0.05f)) continue;
                if (_hp.Any(q => q.OnFloor && q.H > 0.9f && q.Rect.Overlaps(piece.Rect))) continue;
                Commit(FurnitureType.Curtains, piece, Look(), false);
            }

            // the small things on the tables
            if (Host(FurnitureType.CoffeeTable) is { } coffee && Load < CapLoad + 2)
                OnTop(coffee, Roll(1, 2) == 0 ? FurnitureType.Vase : FurnitureType.Bowl, 0.2f, 0.2f, 0.3f, 0, 0, Look());
            if (_kind == HKind.Dining && Host(FurnitureType.Table) is { } table)
            {
                OnTop(table, FurnitureType.Vase, 0.18f, 0.18f, 0.36f, 0, 0, Look());
                OnTop(table, FurnitureType.Candles, 0.3f, 0.12f, 0.2f, table.W * 0.3f, 0, Look());
                OnTop(table, FurnitureType.Candles, 0.3f, 0.12f, 0.2f, -table.W * 0.3f, 0, Look());
            }
            foreach (var dk in _l.Furniture.Where(p => p.Floor == _f && p.Type == FurnitureType.Desk && p.X > _room.X0 && p.X < _room.X1 && p.Z > _room.Z0 && p.Z < _room.Z1).ToList())
                if (OnTop(dk, FurnitureType.TableLamp, 0.22f, 0.22f, 0.4f, dk.W / 2 - 0.2f, -dk.D / 2 + 0.2f, Look()) != null) break;

            // pictures and the clock: over the sofa or the bed, centred, above its back; else on the wall the door looks at
            if (walls)
            {
                int motif = Roll(2, DecorLook.Motifs);
                float pw = _kind == HKind.Hall ? 0.6f : 0.9f + 0.15f * Roll(3, 4), ph = _kind == HKind.Hall ? 0.45f : 0.55f + 0.05f * Roll(4, 4);
                if (mp is { } m && m.Role is HRole.Sofa or HRole.Bed)
                {
                    float low = Math.Max(m.H + 0.35f, m.Role == HRole.Bed ? 1.25f : 1.15f);
                    Hang(FurnitureType.Painting, pw, ph, low, c => -3f * Math.Abs((c.Centre - m.Centre).Dot(new HVec(-m.Front.Y, m.Front.X))) - (c.Front.Dot(m.Front) > 0.9f ? 0 : 6f)
                        - 1.5f * Math.Max(0, c.Centre.DistanceTo(m.Centre) - m.D / 2 - 0.3f), look: Look(motif));
                }
                else Hang(FurnitureType.Painting, pw, ph, 1.5f - ph / 2, c => Facing(c), look: Look(motif));
                if (_room.Area >= 14 && Load < CapLoad)
                    Hang(FurnitureType.Painting, 0.6f, 0.45f, 1.28f, c => Facing(c) + 0.5f, look: Look((motif + 3) % DecorLook.Motifs));
                if (_kind is HKind.Living or HKind.Office or HKind.Dining && _hp.All(q => q.Role != HRole.Clock))
                    Hang(FurnitureType.WallClock, 0.34f, 0.34f, 1.9f, c => -Math.Abs(c.Centre.DistanceTo(_room.Main?.At ?? c.Centre) - 3f), 0.06f);
            }

            // the Bagua grid, laid from the main door: books near left, a plant or an aquarium far left, light far centre
            Func<HPiece, float> Cell(int col, int row, float w = 3f) => c => _room.Bagua(c.Centre) is { } b && b.Col == col && b.Row == row ? w : 0f;
            if (dwell && _room.Main != null)
            {
                if (N(FurnitureType.Bookcase, FurnitureType.Shelf, FurnitureType.WallShelf) == 0 || _kind == HKind.Office)
                    Hang(FurnitureType.WallShelf, 0.9f, 0.28f, 1.3f, Cell(0, 0), 0.22f, Look());
                if (_kind == HKind.Living && _room.Area >= 20 && Roll(5, 2) == 0)
                    Main(FurnitureType.Aquarium, 1.0f, 0.4f, 1.2f, HFamily.Wall, [0f], 0.05f, 0, 0, Cell(0, 2, 4f), null, 4);
                else if (N(FurnitureType.PlantBig) == 0 && Load < CapLoad + 1)
                    Main(FurnitureType.PlantBig, 0.6f, 0.6f, 1.45f + 0.15f * Roll(6, 3), HFamily.Wall, [0f], 0.05f, DecorLook.Make(0, Roll(7, DecorLook.Plants)), 0, Cell(0, 2, 4f), null, 1);
                if (_kind is HKind.Living or HKind.Dining or HKind.Office && Load < CapLoad + 1)
                {
                    FurniturePlan? lamp = null;
                    if (mp is { } s2 && s2.Role == HRole.Sofa)
                    {
                        var side = new HVec(-s2.Front.Y, s2.Front.X);
                        foreach (int sign in new[] { 1, -1 })
                            lamp ??= At(FurnitureType.FloorLamp, s2.Centre + side * (sign * (s2.W / 2 + 0.3f)) + s2.Back * 0.2f, 0, 0.35f, 0.35f, 1.55f, gap: 0f);
                    }
                    lamp ??= Main(FurnitureType.FloorLamp, 0.35f, 0.35f, 1.55f, HFamily.Wall, [0f], 0.05f, 0, 0, Cell(1, 2, 3f), null, 1);
                }
                if (mp is { } sf && sf.Role == HRole.Sofa) commitCushions(sf, 0.8f, 0.28f, 0.2f, 0.42f, sf.D / 2 - 0.3f, sf.W / 2 - 0.55f);
            }

            // a big office or study uses its empty part: a reading corner (an armchair, a lamp and shelves) where the floor is emptiest
            if (_kind == HKind.Office && _room.Area >= 18)
            {
                float Empty(HPiece c) => MathF.Min(3f, _hp.Where(q => q.OnFloor).Select(q => q.Centre.DistanceTo(c.Centre)).DefaultIfEmpty(3f).Min());
                var chair = Main(FurnitureType.Armchair, 0.8f, 0.8f, 0.9f, HFamily.Wall, [0f], 0.05f, 0, 0, Empty, c => Empty(c) > 1.5f);
                if (chair != null)
                {
                    var cp = HPieceOf(chair);
                    var side = new HVec(-cp.Front.Y, cp.Front.X);
                    foreach (int sign in new[] { 1, -1 })
                        if (At(FurnitureType.FloorLamp, cp.Centre + side * (sign * 0.65f) + cp.Back * 0.2f, 0, 0.35f, 0.35f, 1.55f, gap: 0f) != null) break;
                    Main(FurnitureType.Bookcase, 1.0f, 0.35f, 1.8f, HFamily.Wall, [0f], 0.05f, 0, 0, c => -c.Centre.DistanceTo(cp.Centre), c => c.Centre.DistanceTo(cp.Centre) < 2.5f);
                }
            }

            // a hall: a runner on the way in, a mirror on a side wall
            if (_kind == HKind.Hall && _room.Main is { } door)
            {
                if (_room.Area >= 6 && Math.Min(_r.Width, _r.Depth) < 3.2f)
                {
                    float len = Math.Min(2.6f, _room.Area / 2f);
                    Mat(FurnitureType.RunnerRug, door.At + door.In * (0.9f + len / 2), Math.Abs(door.In.Y) > Math.Abs(door.In.X) ? 0 : 1, 0.8f, len, Look());
                }
                Main(FurnitureType.Mirror, 0.54f, 0.025f, 0.64f, HFamily.Wall, [0f], 0.05f, 0, 1.2f, c => Math.Abs(c.Front.Dot(door.In)) < 0.4f ? 2f : 0f, c => HarmonyRules.WallClear(_room, _hp, c));
            }

            // the path: a rug, or a plant beside it, where a door looks straight at a window or a door
            foreach (var (a, b) in HarmonyRules.StraightOn(_room).ToList())
            {
                var mid = (a + b) / 2;
                if (_hp.Any(q => q.Role == HRole.Rug && q.Rect.Contains(mid))) continue;
                bool alongZ = Math.Abs(b.Y - a.Y) > Math.Abs(b.X - a.X);
                bool done = _kind == HKind.Hall || _room.Area < 10
                    ? Mat(FurnitureType.RunnerRug, mid, alongZ ? 0 : 1, 0.8f, Math.Max(1.0f, Math.Min(2.4f, (b - a).Length() - 1.2f)), Look()) != null
                    : Mat(FurnitureType.RoundRug, mid, 0, 1.5f, 1.5f, Look()) != null;
                if (done) continue;
                // a plant stands by a wall, near the line: never in the open floor
                var from = a; var to = b;
                Main(FurnitureType.PlantBig, 0.5f, 0.5f, 1.35f, HFamily.Wall, [0f], 0.05f, DecorLook.Make(0, Roll(9, DecorLook.Plants)), 0,
                    c => -c.Centre.DistanceTo(mid), c => HGeo.SegDistance(from, to, c.Centre) is > 0.2f and < 1.3f);
            }

            // plants in empty corners: a tall one or a small one, up to two in a big room
            if (_room.Area >= 9 && walls)
            {
                int planted = 0;
                foreach (var corner in HarmonyRules.EmptyCorners(_room, _hp).ToList())
                {
                    if (planted >= (_room.Area >= 18 ? 2 : 1) || Load >= CapLoad + 2) break;
                    if (_hp.Any(q => q.Role == HRole.Plant && q.Centre.DistanceTo(corner) < 1.2f)) continue;
                    var spot = corner + HVec.Normalize(_room.FreeCentre() - corner) * 0.6f;
                    var got = At(FurnitureType.PlantBig, spot, 0, 0.5f, 0.5f, 1.35f + 0.15f * Roll(11, 3), 0, DecorLook.Make(0, Roll(12 + planted, DecorLook.Plants)), 0f);
                    if (got != null) planted++;
                }
            }
            _ = mainB;

            // cushions on a bed or a sofa: at the head or a seat end, <across> off the middle
            void commitCushions(HPiece host, float w, float d, float h, float lift, float back, float across)
            {
                var side = new HVec(-host.Front.Y, host.Front.X);
                var c = host.Centre + host.Back * back + side * (-across);
                if (_hp.Any(q => q.Role == HRole.Cushions && q.Rect.Overlaps(new HRect(c.X - 0.1f, c.Y - 0.1f, c.X + 0.1f, c.Y + 0.1f)))) return;
                Commit(FurnitureType.Cushions, new HPiece(HRole.Cushions, c.X, c.Y, w, d, h, lift, host.Turns), Look(), false);
            }
        }

        /// <summary>A candidate wall piece's score for facing the main door's view: the wall a person looks at from the door.</summary>
        private float Facing(HPiece c)
        {
            if (_room.Main is not { } d) return 0;
            var to = c.Centre - d.At;
            return to.LengthSquared() < 1e-4f ? 0 : 1.5f * Math.Max(0, c.Front.Dot(-HVec.Normalize(to)));
        }
    }
}
