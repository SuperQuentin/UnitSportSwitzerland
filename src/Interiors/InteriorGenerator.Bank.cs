using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// A bank's ground floor in one of three layouts (#3301): a counter hall (a row of counter places, ropes, advice
/// rooms), an advice bank (an open reception, a lounge, deposit boxes, more advice) and a village agency (one short
/// counter, one advice desk). All have cash machines, a teller desk and, where the building gives one, a vault. A block's
/// bank unit is an agency in one room. The plans are in <c>docs/notes/terrain/commerce-layouts.md</c>.
/// </summary>
public static partial class InteriorGenerator
{
    /// <summary>Which layout a bank has: by its ground area, and for the large ones by its key.</summary>
    private static BankStyle BankStyleOf(string key, float area) =>
        area >= 140f && Core.Fnv.Unit(key + "|banklayout") < 0.5 ? BankStyle.CounterHall
        : area >= 90f ? BankStyle.Advice
        : BankStyle.Village;

    /// <summary>A bank's ground floor beside its core: the hall at the street, its vault behind it, advice rooms by size.</summary>
    private static List<Item> BankProgram(float area, BankStyle style)
    {
        var list = new List<Item> { new(RoomType.BankHall, 5f), new(RoomType.Vault, 1.8f) };
        int advice = style == BankStyle.Village ? 0 : area >= 150 ? 3 : area >= 70 ? 2 : area > 60 ? 1 : 0;
        // two advice rooms and, with room to spare, a back office
        for (int i = 0; i < advice; i++) list.Add(new(RoomType.Office, 1.3f));
        if (area > 90) list.Add(new(RoomType.WC, 0.6f));
        return list;
    }

    private static readonly Piece CashPiece = new(FurnitureType.CashMachine, 0.75f, 0.55f, 1.7f, true);

    /// <summary>A bank's rooms furnished by its layout; false for the rooms that keep the usual ones (vault, WC).</summary>
    private static bool BankLayout(InteriorLayout l, int f, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
    {
        if (!l.IsBank) return false;
        switch (r.Type)
        {
            case RoomType.Lobby:
                // an open plan's lobby is the stair's, at the back: the machines are in the hall
                if (!r.Openings.Any(o => o.Kind == OpeningKind.Entry)) return true;
                CashMachines(l, f, r, placed, blocked, rng);
                TryPlace(l, f, r, new Piece(FurnitureType.Plant, 0.4f, 0.4f, 1.2f, true), placed, blocked, rng);
                return true;

            case RoomType.BankHall:
            {
                var s = new Laying(l, f, r, placed, blocked, rng);
                if (l.BankStyle == BankStyle.CounterHall) CounterHall(s);
                else if (l.BankStyle == BankStyle.Advice) AdviceHall(s);
                // a building too small for a vault room keeps a safe in the agency
                else Agency(s, l, safe: !l.Floors[f].Rooms.Any(x => x.Type == RoomType.Vault));
                // no lobby by the street door: the machines stand in the hall
                if (l.GroundPlan != GroundStyle.Corridor && !l.Furniture.Any(p => p.Type == FurnitureType.CashMachine))
                {
                    // grouped by the way in: its wall, else the near end of a side wall
                    int want = l.BankStyle == BankStyle.CounterHall ? 3 : l.BankStyle == BankStyle.Advice ? 2 : 1;
                    foreach (var wall in new[] { Wall.Front, Wall.Left, Wall.Right })
                        if (want > 0)
                            want -= s.Run(wall, FurnitureType.CashMachine, 0.75f, 0.55f, 1.7f, want, wall == Wall.Front ? float.NaN : 0.6f, wall == Wall.Front ? float.NaN : s.D * 0.4f);
                }
                // no room for them: just inside the hall
                if (!l.Furniture.Any(p => p.Type == FurnitureType.CashMachine))
                    if (!s.One(Wall.Front, FurnitureType.CashMachine, -s.L / 2, 0.75f, 0.55f, 1.7f))
                        s.Anywhere(FurnitureType.CashMachine, 0.75f, 0.55f, 1.7f);
                FillBankHall(s, l.BankStyle);
                return true;
            }

            case RoomType.Office:
            {
                var s = new Laying(l, f, r, placed, blocked, rng);
                var offices = l.Floors[f].Rooms.Where(x => x.Type == RoomType.Office).ToList();
                // the last of three or more is the back office, the others advise
                if (offices.Count >= 3 && offices[^1] == r || !s.Advice(0, s.D / 2))
                {
                    s.Anywhere(FurnitureType.Desk, 1.2f, 0.6f, 0.75f);
                    s.Anywhere(FurnitureType.Chair, 0.5f, 0.5f, 0.9f);
                }
                s.Anywhere(FurnitureType.Shelf, 0.9f, 0.35f, 1.8f);
                s.Anywhere(FurnitureType.Plant, 0.4f, 0.4f, 1.1f);
                // a corner to sit in before the talk, leaflets, the files
                s.Waiting(0, s.D * 0.75f);
                s.Rug(0, s.D / 2, 2.2f, 2.2f);
                s.Fill(BankShare,
                    new[] { Loose(FurnitureType.Bookcase, 1.0f, 0.35f, 1.9f), Loose(FurnitureType.MagazineRack, 0.8f, 0.35f, 1.4f), Loose(FurnitureType.Armchair, 0.7f, 0.7f, 0.9f) },
                    Array.Empty<Piece>());
                return true;
            }

            default:
                return false;
        }
    }

    /// <summary>Cash machines along the lobby's walls, clear of the stairs: three for a counter hall, one for an agency.</summary>
    private static void CashMachines(InteriorLayout l, int f, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
    {
        int want = l.BankStyle == BankStyle.CounterHall ? 3 : l.BankStyle == BankStyle.Advice ? 2 : 1;
        var walls = Core.Fnv.Unit(l.Key + "|cashwall") < 0.5 ? new[] { Side.Left, Side.Right, Side.Front } : new[] { Side.Right, Side.Left, Side.Front };
        for (int i = 0; i < want; i++)
        {
            int before = l.Furniture.Count;
            TryPlace(l, f, r, CashPiece, placed, blocked, rng, walls);
            if (l.Furniture.Count == before) break;
            var spot = UseSpot(l.Furniture[^1], 0.8f);
            // never one nobody can get to
            if (!CanReach(r, placed, (spot.X0 + spot.X1) / 2, (spot.Z0 + spot.Z1) / 2, 0.6f))
            {
                l.Furniture.RemoveAt(before);
                placed.RemoveAt(placed.Count - 1);
                break;
            }
            blocked.Add(spot);
        }
    }

    /// <summary>The teller desk at the far wall facing the way in, else a side wall, else wherever one stands.</summary>
    private static void TellerCounter(Laying s, float wide, float h)
    {
        foreach (float w in new[] { wide, 3.0f, 2.0f, 1.5f, 1.1f })
        {
            if (w > wide || w > s.L - 0.3f) continue;
            if (s.One(Wall.Back, FurnitureType.TellerDesk, 0, w, ServedDepth, h, shrink: false) || s.One(Wall.Right, FurnitureType.TellerDesk, s.D * 0.65f, w, ServedDepth, h, shrink: false)
                || s.One(Wall.Left, FurnitureType.TellerDesk, s.D * 0.65f, w, ServedDepth, h, shrink: false))
            {
                s.Front();
                return;
            }
        }
        if (!s.Anywhere(FurnitureType.TellerDesk, 1.1f, 0.7f, h)) s.Anywhere(FurnitureType.TellerDesk, 1.1f, 0.6f, h, wall: false);
    }

    /// <summary>A row of two to four counter places, ropes before it and a writing desk.</summary>
    private static void CounterHall(Laying s)
    {
        float wide = Math.Clamp((int)((s.L - 1.2f) / 1.2f), 2, 4) * 1.2f;
        TellerCounter(s, wide, 1.15f);
        s.Near(FurnitureType.Stanchions, 0, s.D - ServedDepth - 1.4f, Math.Min(wide, s.L - 2.2f), 0.3f, 0.98f, Face.Out, 0.8f, 0f);
        s.One(Wall.Left, FurnitureType.Desk, s.D * 0.35f, 1.2f, 0.55f, 0.95f);
        s.Anywhere(FurnitureType.Plant, 0.5f, 0.5f, 1.3f);
        s.Anywhere(FurnitureType.Plant, 0.5f, 0.5f, 1.3f);
    }

    /// <summary>An open reception, a lounge with armchairs round a low table, an advice desk and the deposit boxes.</summary>
    private static void AdviceHall(Laying s)
    {
        TellerCounter(s, 2.0f, 1.1f);
        s.One(Wall.Right, FurnitureType.DepositBoxes, s.D * 0.4f, 2.4f, 0.4f, 1.8f);
        if (s.Near(FurnitureType.CoffeeTable, -s.L / 4, 2.8f, 0.9f, 0.6f, 0.45f, Face.Out, 1.6f, 0.4f))
        {
            if (!s.Near(FurnitureType.Armchair, -s.L / 4 - 1.1f, 2.8f, 0.75f, 0.75f, 0.9f, Face.Right, 0.6f)) s.Anywhere(FurnitureType.Armchair, 0.75f, 0.75f, 0.9f);
            if (!s.Near(FurnitureType.Armchair, -s.L / 4 + 1.1f, 2.8f, 0.75f, 0.75f, 0.9f, Face.Left, 0.6f)) s.Anywhere(FurnitureType.Armchair, 0.75f, 0.75f, 0.9f);
        }
        else
            for (int i = 0; i < 2; i++) s.Anywhere(FurnitureType.Armchair, 0.75f, 0.75f, 0.9f);
        if (s.L * s.D >= 24) s.Advice(s.L / 4, s.D * 0.45f);
        s.Anywhere(FurnitureType.Plant, 0.5f, 0.5f, 1.3f);
        s.Anywhere(FurnitureType.Plant, 0.4f, 0.4f, 1.1f);
    }

    /// <summary>A village agency, also a block's bank unit: a short open counter, a cash machine, one advice desk, chairs.</summary>
    private static void Agency(Laying s, InteriorLayout l, bool safe = false)
    {
        // the machine by the way in first: the counter then leaves a way to it
        if (!l.Furniture.Any(p => p.Type == FurnitureType.CashMachine && (l.IsBank || p.Floor == l.Below
                && p.X > s.Room.X0 && p.X < s.Room.X1 && p.Z > s.Room.Z0 && p.Z < s.Room.Z1))
            && s.One(Wall.Left, FurnitureType.CashMachine, 1.8f, 0.75f, 0.55f, 1.7f))
            s.Front();
        TellerCounter(s, 1.8f, 1.1f);
        // before the desk and chairs, so they keep off the floor it is cracked from
        if (safe)
        {
            if (s.One(Wall.Right, FurnitureType.VaultSafe, s.D * 0.3f, 0.6f, 0.6f, 0.85f)
                || s.One(Wall.Left, FurnitureType.VaultSafe, s.D * 0.3f, 0.6f, 0.6f, 0.85f)
                || s.One(Wall.Front, FurnitureType.VaultSafe, s.L / 3, 0.6f, 0.6f, 0.85f)
                || s.Anywhere(FurnitureType.VaultSafe, 0.6f, 0.6f, 0.85f)) s.Front();
        }
        if (s.Room.Area >= 16f) s.Advice(s.L / 5, s.D * 0.4f);
        s.Anywhere(FurnitureType.Chair, 0.5f, 0.5f, 0.9f);
        s.Anywhere(FurnitureType.Chair, 0.5f, 0.5f, 0.9f);
        s.Anywhere(FurnitureType.Plant, 0.4f, 0.4f, 1.1f);
    }
}
