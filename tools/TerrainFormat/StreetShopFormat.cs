using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace UnitSport.Terrain.Format;

/// <summary>
/// What a ground-floor shop front shows (#2261, street life S7): the kind of shop behind the glass, from its OSM tag where one
/// is mapped (<see cref="StreetShopFormat.KindOf"/>), else drawn by the game. Only the front's look (sign word, icon, paint,
/// awning, goods outside): what a shop sells in play is still <c>Loot.ShopType</c>. Stored as a number in
/// <c>shops.tsv.gz</c>: never renumber, new kinds go on the end.
/// </summary>
public enum ShopFrontKind : byte
{
    None = 0,
    Bakery = 1,
    Butcher = 2,
    /// <summary>A grocery: a supermarket in town, the Dorfladen in a village.</summary>
    Grocery = 3,
    /// <summary>Newspapers, tobacco, lottery: a kiosk or a newsagent.</summary>
    Kiosk = 4,
    /// <summary>A pharmacy, with the green cross.</summary>
    Pharmacy = 5,
    /// <summary>A Drogerie: chemist, cosmetics, perfumery.</summary>
    Drugstore = 6,
    Optician = 7,
    Hairdresser = 8,
    Florist = 9,
    Bank = 10,
    /// <summary>A post office or a post agency.</summary>
    Post = 11,
    /// <summary>Clothes, fashion.</summary>
    Boutique = 12,
    Shoes = 13,
    Books = 14,
    /// <summary>Jewellery and watches.</summary>
    Jeweller = 15,
    /// <summary>Electronics, phones, computers.</summary>
    Electronics = 16,
    Sport = 17,
    Bicycle = 18,
    /// <summary>Gifts and souvenirs.</summary>
    Souvenir = 19,
    Hardware = 20,
    Travel = 21,
    /// <summary>A dry cleaner's or a laundrette.</summary>
    Laundry = 22,
    /// <summary>A delicatessen: cheese, wine, chocolate, sweets.</summary>
    Deli = 23,
    Toys = 24,
    /// <summary>An empty unit, to let.</summary>
    Vacant = 25,
    /// <summary>A mountain village's ski and bike hire.</summary>
    SportRental = 26,
    /// <summary>A beauty or nail salon.</summary>
    Beauty = 27,
    /// <summary>Furniture and interiors.</summary>
    Interior = 28,
    /// <summary>A village's grocery, the Dorfladen (a grocery in a village or a mountain village: never in the list).</summary>
    VillageShop = 29,
    /// <summary>An office or a practice on a city block's ground floor (#2715; drawn, never in the list).</summary>
    Office = 30,
}

/// <summary>
/// One shop: where it is on the Earth (WGS84, the base of its solid or the ground in the open: a G2 Earth position, never an
/// LV95 one), and how its point was placed against the built tiles when the list was written (<see cref="VenueFix"/>'s meanings).
/// </summary>
public sealed record StreetShopRecord(string Osm, ShopFrontKind Kind, GeoPoint Geo, VenueFix Fix);

/// <summary>
/// <c>shops.tsv.gz</c> (#2261): every shop OSM maps in Switzerland, written by <c>TerrainPreprocessor --shops</c> and embedded in
/// the game. Line 1 is a <c># shops v1</c> header with the source, line 2 the column names, then one row per shop sorted by
/// latitude, longitude and OSM id. Columns: <c>osm kind lat lon h fix</c> (degrees to 1e-7, about a centimetre; the ellipsoidal
/// height to the centimetre). No names: a front shows its kind's word, never a brand (owner, #2250).
/// </summary>
public static class StreetShopFormat
{
    public const string Header = "# shops v1";
    public const string Columns = "osm\tkind\tlat\tlon\th\tfix";

    /// <summary>
    /// A shop front's kind from an OSM object's <c>shop</c> and <c>amenity</c> values; <see cref="ShopFrontKind.None"/> for
    /// anything that is no street shop (a car dealer, a garden centre) or a shop the list has no look for.
    /// </summary>
    public static ShopFrontKind KindOf(string? shop, string? amenity)
    {
        switch (amenity)
        {
            case "pharmacy": return ShopFrontKind.Pharmacy;
            case "bank": return ShopFrontKind.Bank;
            case "post_office": return ShopFrontKind.Post;
        }
        return shop switch
        {
            "bakery" or "pastry" => ShopFrontKind.Bakery,
            "butcher" or "seafood" => ShopFrontKind.Butcher,
            "supermarket" or "convenience" or "grocery" or "greengrocer" or "general" or "farm" or "health_food" or "organic" or "frozen_food"
                => ShopFrontKind.Grocery,
            "kiosk" or "newsagent" or "tobacco" or "lottery" or "e-cigarette" => ShopFrontKind.Kiosk,
            "chemist" or "cosmetics" or "perfumery" or "herbalist" or "medical_supply" or "hearing_aids" => ShopFrontKind.Drugstore,
            "optician" => ShopFrontKind.Optician,
            "hairdresser" or "barber" => ShopFrontKind.Hairdresser,
            "beauty" or "massage" or "tattoo" => ShopFrontKind.Beauty,
            "florist" => ShopFrontKind.Florist,
            "clothes" or "boutique" or "fashion" or "fashion_accessories" or "bag" or "second_hand" or "charity" or "tailor" or "fabric"
                or "leather" or "department_store" => ShopFrontKind.Boutique,
            "shoes" or "shoe_repair" => ShopFrontKind.Shoes,
            "books" or "stationery" or "copyshop" => ShopFrontKind.Books,
            "jewelry" or "watches" or "gold_buyer" => ShopFrontKind.Jeweller,
            "electronics" or "mobile_phone" or "computer" or "hifi" or "video_games" or "appliance" or "camera" or "telecommunication"
                or "music" or "musical_instrument" => ShopFrontKind.Electronics,
            "sports" or "outdoor" or "ski" or "fishing" or "golf" or "scuba_diving" or "hunting" => ShopFrontKind.Sport,
            "bicycle" => ShopFrontKind.Bicycle,
            "gift" or "souvenir" or "art" or "crafts" => ShopFrontKind.Souvenir,
            "hardware" or "doityourself" or "paint" or "houseware" or "tools" or "locksmith" or "pet" => ShopFrontKind.Hardware,
            "travel_agency" => ShopFrontKind.Travel,
            "dry_cleaning" or "laundry" => ShopFrontKind.Laundry,
            "deli" or "cheese" or "wine" or "alcohol" or "beverages" or "chocolate" or "confectionery" or "coffee" or "tea" or "spices"
                or "dairy" => ShopFrontKind.Deli,
            "toys" or "games" or "model" => ShopFrontKind.Toys,
            "vacant" => ShopFrontKind.Vacant,
            "furniture" or "interior_decoration" or "kitchen" or "bed" or "lighting" or "carpet" or "curtain" => ShopFrontKind.Interior,
            _ => ShopFrontKind.None,
        };
    }

    public static void Write(Stream stream, string source, IEnumerable<StreetShopRecord> rows)
    {
        // no file name or time in the gzip header (.NET writes none), so the same rows give the same bytes
        using var gz = new GZipStream(stream, CompressionLevel.SmallestSize, leaveOpen: true);
        using var w = new StreamWriter(gz, new UTF8Encoding(false)) { NewLine = "\n" };
        w.WriteLine($"{Header} {source.Replace('\t', ' ').Replace('\n', ' ')}");
        w.WriteLine(Columns);
        var inv = CultureInfo.InvariantCulture;
        foreach (var r in rows)
            w.WriteLine(string.Join('\t', r.Osm, ((int)r.Kind).ToString(inv), r.Geo.Lat.ToString("F7", inv), r.Geo.Lon.ToString("F7", inv),
                r.Geo.H.ToString("F2", inv), ((int)r.Fix).ToString(inv)));
    }

    public static List<StreetShopRecord> Read(Stream stream)
    {
        using var gz = new GZipStream(stream, CompressionMode.Decompress);
        using var r = new StreamReader(gz, Encoding.UTF8);
        var rows = new List<StreetShopRecord>();
        var inv = CultureInfo.InvariantCulture;
        string? line = r.ReadLine();
        if (line == null || !line.StartsWith(Header, StringComparison.Ordinal))
            throw new InvalidDataException("not a shops v1 file");
        r.ReadLine();   // the column names
        while ((line = r.ReadLine()) != null)
        {
            if (line.Length == 0) continue;
            var c = line.Split('\t');
            if (c.Length < 6) throw new InvalidDataException($"shops: {c.Length} columns in \"{line}\"");
            rows.Add(new StreetShopRecord(c[0], (ShopFrontKind)int.Parse(c[1], inv),
                new GeoPoint(double.Parse(c[2], inv), double.Parse(c[3], inv), double.Parse(c[4], inv)), (VenueFix)int.Parse(c[5], inv)));
        }
        return rows;
    }
}
