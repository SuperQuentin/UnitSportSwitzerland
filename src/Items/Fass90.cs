namespace UnitSport.Items;

/// <summary>The two Fass 90 versions: the army's rifle and the precision rifle (docs/notes/items/fass-90.md).</summary>
public enum FassVersion { Normal, Precision }

/// <summary>The colours the rifle is really sold in, on its stock, handguard and grip (a blue one also has a blue receiver).</summary>
public enum FassColour { Olive, Black, Blue, Desert, Coyote, Orange, BrightGreen, Pink, White }

/// <summary>One of the 18 Fass 90 items: a version in a colour.</summary>
public readonly record struct FassVariant(ItemId Id, FassVersion Version, FassColour Colour)
{
    public bool Precision => Version == FassVersion.Precision;

    /// <summary>The gun it shoots like: today's assault rifle (<see cref="ItemId.Rifle"/>) or hunting rifle.</summary>
    public ItemId Family => Precision ? ItemId.HuntingRifle : ItemId.Rifle;

    public string ColourName => Fass90.ColourNames[(int)Colour];

    /// <summary>"Fass 90 (olive green)" and "Fass 90 precision (olive green)": the catalogue lists a version's colours together.</summary>
    public string Name => Precision ? $"Fass 90 precision ({ColourName})" : $"Fass 90 ({ColourName})";

    /// <summary>Stock, handguard and grip, as hex.</summary>
    public string Furniture => Fass90.Furnitures[(int)Colour];

    /// <summary>The receiver, as hex: steel grey, blue on the blue one.</summary>
    public string Receiver => Colour == FassColour.Blue ? "#2a58dc" : Colour == FassColour.Black ? "#3d4046" : "#6c7178";

    /// <summary>From the hand to the muzzle along the barrel, m (the mesh's own length from its grip, and the three cm the hand holds it forward).</summary>
    public float MuzzleReach => Precision ? Fass90.PrecisionMuzzle + 0.03f : Fass90.NormalMuzzle + 0.03f;

    public string Blurb => Precision
        ? $"{{aim_item}} looks through the scope, {{use_item}} fires. The Fass 90 precision rifle (SG 550 Sniper), {ColourName}: heavy barrel, one shot at a time."
        : $"{{aim_item}} to shoulder it, {{use_item}} to fire. The army's Fass 90 (Stgw 90, SIG SG 550), {ColourName}.";
}

/// <summary>
/// The army's rifle, the Fass 90 / Stgw 90 (SIG SG 550), in its two versions and nine colours (#2489). The olive normal one IS
/// <see cref="ItemId.Rifle"/>, so nothing is duplicated; the other 17 are appended ids generated from this one table, because the held
/// item id is what replicates the colour. Weapon stats are copied from <see cref="ItemId.Rifle"/> / <see cref="ItemId.HuntingRifle"/>.
/// </summary>
public static class Fass90
{
    /// <summary>Real lengths from the hand-grip origin: the muzzle in front of it, m (998 mm and about 1.13 m long with the stock behind).</summary>
    public const float NormalMuzzle = 0.727f, PrecisionMuzzle = 0.849f;

    public static readonly string[] ColourNames =
        { "olive green", "black", "blue", "desert", "coyote", "orange", "bright green", "pink", "polar white" };

    /// <summary>Stock, handguard and grip per colour, tuned to read in Cartoon and PS1 (the photo's olive is duller than the game's).</summary>
    public static readonly string[] Furnitures =
        { "#5b6640", "#26272b", "#26272b", "#dccb9b", "#8f6a3e", "#f07a1c", "#5ce68c", "#de5cb6", "#eef0f0" };

    private static readonly (FassColour Colour, ItemId Normal, ItemId Precision)[] Rows =
    {
        (FassColour.Olive, ItemId.Rifle, ItemId.Fass90PrecisionOlive),
        (FassColour.Black, ItemId.Fass90Black, ItemId.Fass90PrecisionBlack),
        (FassColour.Blue, ItemId.Fass90Blue, ItemId.Fass90PrecisionBlue),
        (FassColour.Desert, ItemId.Fass90Desert, ItemId.Fass90PrecisionDesert),
        (FassColour.Coyote, ItemId.Fass90Coyote, ItemId.Fass90PrecisionCoyote),
        (FassColour.Orange, ItemId.Fass90Orange, ItemId.Fass90PrecisionOrange),
        (FassColour.BrightGreen, ItemId.Fass90BrightGreen, ItemId.Fass90PrecisionBrightGreen),
        (FassColour.Pink, ItemId.Fass90Pink, ItemId.Fass90PrecisionPink),
        (FassColour.White, ItemId.Fass90White, ItemId.Fass90PrecisionWhite),
    };

    /// <summary>All 18: the nine normal ones, then the nine precision ones.</summary>
    public static readonly FassVariant[] All = Rows.Select(r => new FassVariant(r.Normal, FassVersion.Normal, r.Colour))
        .Concat(Rows.Select(r => new FassVariant(r.Precision, FassVersion.Precision, r.Colour))).ToArray();

    private static readonly Dictionary<ItemId, FassVariant> ById = All.ToDictionary(v => v.Id);

    public static FassVariant? Of(ItemId id) => ById.TryGetValue(id, out var v) ? v : null;

    public static bool Is(ItemId id) => ById.ContainsKey(id);

    /// <summary>
    /// The gun an item behaves like: <see cref="ItemId.Rifle"/> for a normal Fass 90, <see cref="ItemId.HuntingRifle"/> for a precision one,
    /// any other item itself. The one place that knows the family: sounds, recoil, bot hearing, the ranges' rules ask it.
    /// </summary>
    public static ItemId Family(ItemId id) => ById.TryGetValue(id, out var v) ? v.Family : id;

    /// <summary>The ids of all 18, for the crafting list and the like.</summary>
    public static IEnumerable<ItemId> Ids => All.Select(v => v.Id);
}
