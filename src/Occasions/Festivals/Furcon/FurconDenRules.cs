// Plain C#, no Godot: linked into the unit tests (docs/notes/occasions/festival-furcon.md, "Dealers and meets (phase 5)").

using System.Text.Json.Serialization;
using UnitSport.Adventure;
using UnitSport.Items;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The goods the NPC dealers of the dealers' den sell for Batzen (#2342, phase 5): one row per stall, the stall's index being the dealers' hall's
/// <c>stall-N</c> place. A ware marked Halloween-only is sold only while the Halloween edition runs (the con's Halloween shirt). Stalls past the table
/// have no dealer this year (their desk stands empty). Prices are whole Batzen; the Christmas market's pattern (<c>FestivalRules.Spend</c>, then the item).
/// </summary>
public static class DenGoods
{
    public sealed record Ware(ItemId Item, int Price, bool HalloweenOnly = false);

    public sealed record Stall(string Name, string Sign, Ware[] Wares);

    /// <summary>The dealers, in stall order (<c>stall-1</c> first).</summary>
    public static readonly Stall[] Stalls =
    [
        new("Shirts", "Con shirts", [new(ItemId.ConShirt, 30)]),
        new("Badges", "Badges", [new(ItemId.ConBadge, 6)]),
        new("Prints", "Art prints", [new(ItemId.ArtPrint, 15)]),
        new("Plush", "Marmot plush", [new(ItemId.PlushMarmot, 20)]),
        new("Halloween corner", "Halloween shirts", [new(ItemId.HalloweenShirt, 30, HalloweenOnly: true)]),
    ];

    /// <summary>Whether stall <paramref name="stall"/> (0..7) has a dealer.</summary>
    public static bool Has(int stall) => stall >= 0 && stall < Stalls.Length;

    /// <summary>The wares stall <paramref name="stall"/> offers now (none when it has no dealer or its wares are out of season).</summary>
    public static Ware[] Sold(int stall, bool halloween) =>
        Has(stall) ? Stalls[stall].Wares.Where(w => !w.HalloweenOnly || halloween).ToArray() : [];

    public static Ware? Find(int stall, ItemId item, bool halloween) => Sold(stall, halloween).FirstOrDefault(w => w.Item == item);
}

/// <summary>The rules of the dealers' den that need no world (#2342, phase 5): the den's hours, what may go on a table, the prices, the reach.</summary>
public static class DenRules
{
    public const int Tables = FurconPlace.Tables, Stalls = FurconPlace.Stalls;

    /// <summary>A listed price, Batzen. A festival pays at most 400 from games, so 500 is far beyond anything a table needs, and small enough that no sum overflows.</summary>
    public const int MinPrice = 1, MaxPrice = 500;

    /// <summary>At most this many separate listings on a table, and this many units in one.</summary>
    public const int MaxListings = 6, MaxPerListing = 20;

    /// <summary>How far from a table or stall's middle, in the plan's metres, a peer may be to use it (the client's prompt reaches a little less).</summary>
    public const float Reach = 2.6f, PromptReach = 2.2f;

    /// <summary>A client's requests the server answers per second (a button held down is not a flood).</summary>
    public const int RequestsPerSecond = 8;

    /// <summary>The prices a seller steps through (a fixed ladder: no typed numbers), cheap first.</summary>
    public static readonly int[] PriceLadder = [1, 2, 3, 5, 8, 10, 15, 20, 30, 50, 80, 120, 200];

    /// <summary>The next price of the ladder after <paramref name="price"/> (round to the start).</summary>
    public static int NextPrice(int price)
    {
        int i = Array.FindIndex(PriceLadder, p => p > price);
        return i < 0 ? PriceLadder[0] : PriceLadder[i];
    }

    /// <summary>The den is open: a dealers' item runs on the programme now.</summary>
    public static bool IsOpen(IEnumerable<ProgrammeItem> now) => now.Any(i => i.Activity == FurconActivity.Dealers);

    /// <summary>What may be put on a table: any item but money and nothing. (A stack with per-item data, a photo, never goes: the request carries none.)</summary>
    public static bool Sellable(ItemId id) => id != ItemId.None && id != ItemId.Francs && Enum.IsDefined(id);

    public static string? PriceProblem(int price) =>
        price < MinPrice ? "A price starts at 1 Batzen." : price > MaxPrice ? $"A price is at most {MaxPrice} Batzen." : null;

    /// <summary>Whether a stall or table index is one of the hall's.</summary>
    public static bool IsTable(int table) => table >= 0 && table < Tables;

    /// <summary>
    /// Buying a ware from an NPC dealer (the Christmas market's way): the money leaves the player and does not come back (a dealer is a sink, as every
    /// stall of the framework is). False with <paramref name="why"/> when the player cannot: the wares are not on sale, the price they saw is not the
    /// price, they hold fewer Batzen than that. All checks come before the one change.
    /// </summary>
    public static bool BuyFromStall(FestivalInstance wallet, int stall, ItemId item, int seenPrice, bool halloween, out int paid, out string why)
    {
        paid = 0;
        if (!Has(stall)) { why = "No dealer is at that stall this year."; return false; }
        if (DenGoods.Find(stall, item, halloween) is not { } ware) { why = "The dealer does not sell that now."; return false; }
        if (seenPrice != ware.Price) { why = $"The price is {ware.Price} Batzen now."; return false; }
        if (!FestivalRules.Spend(wallet, ware.Price)) { why = $"That costs {ware.Price} Batzen; you hold {wallet.Batzen}."; return false; }
        paid = ware.Price;
        why = "";
        return true;
    }

    private static bool Has(int stall) => DenGoods.Has(stall);
}

/// <summary>One line of a table: <see cref="Count"/> units of <see cref="Item"/> at <see cref="Price"/> Batzen each. The id is the server's, never reused, so a price seen on one line is never read as another's.</summary>
public sealed class DenListing
{
    public int Id { get; init; }
    public ItemId Item { get; init; }
    public int Count { get; set; }
    public int Price { get; set; }
}

/// <summary>A rentable table: its owner (0 = free), their name as the room reads it, and the lines on it.</summary>
public sealed class DenTable
{
    public long Owner { get; set; }
    public string OwnerName { get; set; } = "";
    public List<DenListing> Listings { get; } = [];

    public bool Claimed => Owner != 0;

    public int Units => Listings.Sum(l => l.Count);
}

/// <summary>What the world must say for the market to judge a request; the service fills it, a test fakes it.</summary>
public interface IDenWorld
{
    /// <summary>The den is open (a dealers' programme item runs).</summary>
    bool Open { get; }

    /// <summary>The peer is a human who adventures now (its progress is loaded, not in a match).</summary>
    bool Active(long peer);

    /// <summary>The peer stands within reach of table <paramref name="table"/> (0..7).</summary>
    bool Near(long peer, int table);

    /// <summary>The peer's festival wallet, or null.</summary>
    FestivalInstance? Wallet(long peer);

    /// <summary>The peer's goods ledger (what the den holds for them), or null.</summary>
    FurconBook? Book(long peer);
}

/// <summary>An item the keeper hands (back) to a peer; the service turns it into the server's item grant.</summary>
public readonly record struct DenGrant(long Peer, ItemId Item, int Count, string Why);

/// <summary>One sale, for the log and the checks.</summary>
public readonly record struct DenSale(long Buyer, long Seller, ItemId Item, int Count, int Total);

/// <summary>
/// The goods the den holds for a player (#2342, phase 5), as a section of their progress (<c>furcon</c>): every unit they put on a table is written
/// here in the same step, and removed in the same step as it sells or goes back. After a server restart the tables are empty and this is what the den
/// still owes: it is handed back when the player next loads. So the sum of what players carry and what the den holds for them never changes.
/// </summary>
public sealed class FurconBook
{
    public static readonly SectionKey<FurconBook> Section = new("furcon", Version: 1);

    public List<HeldStack> Held { get; set; } = [];

    [JsonIgnore]
    public int Units => Held.Sum(h => h.Count);

    public int Of(ItemId id) => Held.Where(h => h.Item == (int)id).Sum(h => h.Count);

    public void Add(ItemId id, int count)
    {
        if (count <= 0) return;
        var h = Held.FirstOrDefault(x => x.Item == (int)id);
        if (h == null) Held.Add(new HeldStack { Item = (int)id, Count = count });
        else h.Count += count;
    }

    /// <summary>Takes <paramref name="count"/> units off the ledger: false (nothing changes) when it holds fewer.</summary>
    public bool Remove(ItemId id, int count)
    {
        var h = Held.FirstOrDefault(x => x.Item == (int)id);
        if (count <= 0 || h == null || h.Count < count) return false;
        h.Count -= count;
        if (h.Count == 0) Held.Remove(h);
        return true;
    }
}

public sealed class HeldStack
{
    public int Item { get; set; }
    public int Count { get; set; }
}

/// <summary>
/// The player tables of the dealers' den as pure state and rules (#2342, phase 5): claim a free table (one each), put goods on it with a price, take
/// them back, and buy. <b>The server owns every number.</b> A purchase is one synchronous step: every check first (the den open, both players active,
/// the buyer near, the line still there, the price the buyer saw the price now, stock, the buyer's Batzen, no overflow on the seller's side), then the
/// three changes together: Batzen buyer to seller (never created, never lost), the line's stock down, the goods to hand to the buyer. The goods themselves
/// are never trusted to a client: they sit on a table (and in the owner's <see cref="FurconBook"/>) until they are sold or given back.
/// </summary>
public sealed class DenKeeper(IDenWorld world)
{
    private readonly IDenWorld _w = world;
    private int _nextId = 1;

    public DenTable[] Tables { get; } = Enumerable.Range(0, DenRules.Tables).Select(_ => new DenTable()).ToArray();

    /// <summary>The grants the last calls made (the service hands them over and clears the list).</summary>
    public List<DenGrant> Out { get; } = [];

    /// <summary>Sales made since start (checks).</summary>
    public List<DenSale> Sales { get; } = [];

    /// <summary>The table a peer owns, or -1.</summary>
    public int TableOf(long peer) => peer == 0 ? -1 : Array.FindIndex(Tables, t => t.Owner == peer);

    private DenTable? Mine(long peer, int table) => DenRules.IsTable(table) && Tables[table].Owner == peer && peer != 0 ? Tables[table] : null;

    /// <summary>Claims a free table for a human who is near it: one table each, only while the den is open.</summary>
    public string? Claim(long peer, string name, int table)
    {
        if (peer <= 0) return "Only a visitor rents a table.";
        if (!DenRules.IsTable(table)) return "There is no such table.";
        if (!_w.Open) return "The dealers' den is closed.";
        if (!_w.Active(peer)) return "No adventuring now.";
        if (!_w.Near(peer, table)) return "Go to the table first.";
        if (TableOf(peer) >= 0) return $"You have table {TableOf(peer) + 1} already.";
        if (Tables[table].Claimed) return "That table is taken.";
        Tables[table].Owner = peer;
        Tables[table].OwnerName = name.Length > 24 ? name[..24] : name;
        return null;
    }

    /// <summary>
    /// Puts <paramref name="count"/> units of <paramref name="item"/> on the owner's table at <paramref name="price"/> each: the goods arrive from the
    /// owner's client (their pack is theirs), so the den writes them into the owner's ledger here and the caller never grants them back on a refusal.
    /// </summary>
    public string? Put(long peer, int table, ItemId item, int count, int price, out int listing)
    {
        listing = 0;
        if (Mine(peer, table) is not { } t) return "That is not your table.";
        if (!_w.Open) return "The dealers' den is closed.";
        if (!_w.Active(peer) || _w.Book(peer) is not { } book) return "No adventuring now.";
        if (!_w.Near(peer, table)) return "Stay at your table.";
        if (!DenRules.Sellable(item)) return "That cannot go on a table.";
        if (count < 1 || count > DenRules.MaxPerListing) return $"Put 1 to {DenRules.MaxPerListing} on a line.";
        if (DenRules.PriceProblem(price) is { } bad) return bad;
        var line = t.Listings.FirstOrDefault(l => l.Item == item && l.Price == price && l.Count + count <= DenRules.MaxPerListing);
        if (line == null && t.Listings.Count >= DenRules.MaxListings) return $"A table holds {DenRules.MaxListings} lines.";
        if (line == null) t.Listings.Add(line = new DenListing { Id = _nextId++, Item = item, Price = price });
        line.Count += count;
        book.Add(item, count);
        listing = line.Id;
        return null;
    }

    /// <summary>Changes the price of a line. A buyer who saw the old price is refused at the buy.</summary>
    public string? Reprice(long peer, int table, int listing, int price)
    {
        if (Mine(peer, table) is not { } t) return "That is not your table.";
        if (t.Listings.FirstOrDefault(l => l.Id == listing) is not { } line) return "That line is gone.";
        if (DenRules.PriceProblem(price) is { } bad) return bad;
        line.Price = price;
        return null;
    }

    /// <summary>Takes a whole line back: the goods go back to the owner (a grant), off the ledger in the same step.</summary>
    public string? Take(long peer, int table, int listing)
    {
        if (Mine(peer, table) is not { } t) return "That is not your table.";
        if (!_w.Active(peer) || _w.Book(peer) is not { } book) return "No adventuring now.";
        if (t.Listings.FirstOrDefault(l => l.Id == listing) is not { } line) return "That line is gone.";
        if (!book.Remove(line.Item, line.Count)) return "The ledger does not hold that (the den keeps it for you).";
        t.Listings.Remove(line);
        Out.Add(new DenGrant(peer, line.Item, line.Count, "table"));
        return null;
    }

    /// <summary>The owner gives the table up: every line goes back, then the table is free.</summary>
    public string? Free(long peer, int table)
    {
        if (Mine(peer, table) is not { } t) return "That is not your table.";
        if (!_w.Active(peer) || _w.Book(peer) is not { } book) return "No adventuring now.";
        foreach (var line in t.Listings.ToArray())
            if (book.Remove(line.Item, line.Count))
            {
                Out.Add(new DenGrant(peer, line.Item, line.Count, "table"));
                t.Listings.Remove(line);
            }
        if (t.Listings.Count > 0) return "Some goods could not go back yet.";
        t.Owner = 0;
        t.OwnerName = "";
        return null;
    }

    /// <summary>
    /// A purchase, atomic: the buyer pays <paramref name="seenPrice"/> x <paramref name="qty"/> to the table's owner and the goods are granted to the
    /// buyer. The buyer sends the price they saw: if the line's price is not that, nothing happens.
    /// </summary>
    public string? Buy(long buyer, int table, int listing, int seenPrice, int qty, out DenSale sale)
    {
        sale = default;
        if (qty < 1 || qty > DenRules.MaxPerListing) return "Buy 1 to 20 at a time.";
        if (!DenRules.IsTable(table) || !Tables[table].Claimed) return "That table has no one at it.";
        var t = Tables[table];
        if (!_w.Open) return "The dealers' den is closed.";
        if (buyer == t.Owner) return "That is your own table.";
        if (buyer == 0 || !_w.Active(buyer)) return "No adventuring now.";
        if (!_w.Active(t.Owner)) return "The seller is not here.";
        if (!_w.Near(buyer, table)) return "Go to the table first.";
        if (t.Listings.FirstOrDefault(l => l.Id == listing) is not { } line) return "That is gone.";
        if (seenPrice != line.Price) return $"The price is {line.Price} Batzen now.";
        if (line.Count < qty) return line.Count == 0 ? "That is gone." : $"Only {line.Count} left.";
        if (_w.Wallet(buyer) is not { } from || _w.Wallet(t.Owner) is not { } to || _w.Book(t.Owner) is not { } book) return "No adventuring now.";
        long total = (long)line.Price * qty;
        if (total < 1 || total > int.MaxValue) return "That is too much.";
        if (from.Batzen < total) return $"That costs {total} Batzen; you hold {from.Batzen}.";
        if ((long)to.Batzen + total > int.MaxValue) return "The seller cannot take that much.";
        if (!book.Remove(line.Item, qty)) return "The seller's ledger does not hold that.";
        // the one change: Batzen over, stock down, goods out
        from.Batzen -= (int)total;
        to.Batzen += (int)total;
        line.Count -= qty;
        if (line.Count == 0) t.Listings.Remove(line);
        sale = new DenSale(buyer, t.Owner, line.Item, qty, (int)total);
        Sales.Add(sale);
        Out.Add(new DenGrant(buyer, line.Item, qty, "bought"));
        return null;
    }

    /// <summary>
    /// The once-a-second sweep: a table whose den closed or whose owner is gone is cleared. An owner who is still here (the den closed) gets the goods
    /// back; one who is gone keeps them in the ledger, handed over when they next load. Returns whether anything changed.
    /// </summary>
    public bool Sweep()
    {
        bool changed = false;
        for (int i = 0; i < Tables.Length; i++)
        {
            var t = Tables[i];
            if (!t.Claimed) continue;
            bool here = _w.Active(t.Owner) && _w.Book(t.Owner) != null;
            if (_w.Open && here) continue;
            if (here && _w.Book(t.Owner) is { } book)
                foreach (var line in t.Listings)
                    if (book.Remove(line.Item, line.Count)) Out.Add(new DenGrant(t.Owner, line.Item, line.Count, "den closed"));
            t.Listings.Clear();
            t.Owner = 0;
            t.OwnerName = "";
            changed = true;
        }
        return changed;
    }

    /// <summary>A peer's table is forgotten without handing anything back (its goods stay in the ledger): the same player came back under another peer id.</summary>
    public bool Drop(long peer)
    {
        int i = TableOf(peer);
        if (i < 0) return false;
        Tables[i].Listings.Clear();
        Tables[i].Owner = 0;
        Tables[i].OwnerName = "";
        return true;
    }

    /// <summary>A player's progress is loaded: whatever the den still holds for them goes back, once.</summary>
    public void ReturnHeld(long peer)
    {
        if (_w.Book(peer) is not { } book || TableOf(peer) >= 0) return;
        foreach (var h in book.Held.ToArray())
        {
            if (h.Count <= 0) { book.Held.Remove(h); continue; }
            if (!Enum.IsDefined((ItemId)h.Item)) continue;   // an item of a build this one does not know stays on the ledger
            Out.Add(new DenGrant(peer, (ItemId)h.Item, h.Count, "table"));
            book.Held.Remove(h);
        }
    }
}
