using Godot;
using UnitSport.Items;

namespace UnitSport.Avatar;

/// <summary>What a street walker carries (#2253, #2693): part of its look, built into the figure's skin (<c>HumanMeshBuilder.Bags.cs</c>).</summary>
public enum StreetBag : byte
{
    None,
    /// <summary>A rounded pack with a front pocket and a top handle.</summary>
    Daypack,
    /// <summary>A pack with its top rolled over and one buckle strap.</summary>
    RollTop,
    /// <summary>A tall pack with a lid, a hip belt and a rolled mat.</summary>
    HikingPack,
    /// <summary>The boxy Swiss school satchel (children).</summary>
    SchoolThek,
    /// <summary>A small bag on the right hip, its strap across to the left shoulder.</summary>
    Crossbody,
    /// <summary>A wide flapped bag on the left hip, its strap across to the right shoulder.</summary>
    Messenger,
    /// <summary>A tote on the left shoulder, under the arm.</summary>
    ShoulderTote,
    /// <summary>A structured bag in the right hand.</summary>
    Handbag,
    /// <summary>A paper shopping bag in the right hand, a baguette or a leek in some.</summary>
    PaperBag,
    /// <summary>A cotton tote in the right hand.</summary>
    ClothBag,
    /// <summary>A small bag at the front of the waist.</summary>
    BeltBag,
}

/// <summary>
/// One street walker's look (#2253): the figure (<see cref="Look"/>, built once and shared as a skin), how tall it stands
/// (<see cref="Scale"/>, the node's scale: the rig's bones are everyone's), how fast it walks against the mode's cruise
/// (<see cref="Pace"/>). A child is a small figure (0.55-0.7) that walks beside a grown-up.
/// </summary>
public readonly record struct StreetPerson(FigureLook Look, float Scale, float Pace, bool Child)
{
    /// <summary>The style's figure it was made for (<see cref="HumanMeshBuilder.FigureDetail"/>): another style's needs another look.</summary>
    public int Detail { get; private init; } = HumanMeshBuilder.FigureDetail;

    /// <summary>How it carries itself (realistic styles only, #309; every other style walks as ever).</summary>
    public Bearing Bearing { get; init; }

    /// <summary>The same person as the style in use draws them.</summary>
    public StreetPerson InStyle() => this with { Look = Look.InStyle(), Detail = HumanMeshBuilder.FigureDetail };
}

/// <summary>
/// The people on the sidewalks (#2253, street life S2, plan <c>docs/plans/street-life.md</c>): a fixed set of looks (adults and
/// children) drawn from an index, the same on every peer, in the muted colours of a Swiss street with a few bright ones; their
/// skins built once each (<see cref="Skin"/>) and kept here, so a full shared skin cache never makes a walker rebuild; a far
/// walker's stride as a few baked frames (<see cref="Frame"/>, a flipbook on a plain mesh: no skinning, no bones); their bags (part of each look).
/// Drawn by <c>World/Traffic.WalkerFigures.cs</c>; docs: <c>docs/notes/world/traffic-walkers.md</c>.
/// </summary>
public static class StreetPeople
{
    /// <summary>How many grown-up and child looks there are: every skin is built once and kept, so the set is small.</summary>
    public const int Adults = TrafficCars.People, Children = 8;   // (#3546) the traffic's drivers are these

    /// <summary>A far walker's stride: this many baked frames over one gait cycle.</summary>
    public const int Frames = 4;

    /// <summary>The speed the far frames are posed at (m/s): the walkers' mean.</summary>
    public const float FrameSpeed = 1.35f;

    private static readonly Color[] Tops =
    {
        new("1f2a44"), new("333438"), new("1b1b1d"), new("eeeeea"), new("a9abad"), new("c8b89a"), new("b08a5a"), new("5b6340"),
        new("6e2230"), new("4a6a96"), new("2f5a44"), new("c99a2e"), new("d8644f"), new("8fb6d8"), new("b02a2a"), new("d88aa0"),
        new("7a6a8e"), new("e0d8c4"),
    };

    private static readonly Color[] Bottoms =
    {
        new("33476b"), new("23314d"), new("1c1c1e"), new("3a3b3f"), new("c2b392"), new("8c845e"), new("76787c"), new("222b44"),
        new("5a4330"),
    };

    private static readonly Color[] Shoes = { new("1a1a1a"), new("3a2a1e"), new("eeeeea"), new("5a5a5e"), new("7a4a2a") };

    private static readonly Color[] Hats = { new("2a2a2e"), new("5a4a3a"), new("1f2a44"), new("8a3a2a"), new("c8c0b0"), new("3a5a3a") };

    /// <summary>Bright children's colours.</summary>
    private static readonly Color[] Kids = { new("e84a3a"), new("f2c21a"), new("3a8ad8"), new("4ab86a"), new("e86aa8"), new("8a5ad8"), new("f28a2a") };

    private static readonly ItemId[] TopShapes = { ItemId.WhiteTee, ItemId.GreenPolo, ItemId.StripedLongsleeve, ItemId.PastelHoodie, ItemId.TazJacket };

    /// <summary>What a stranger's top is in the realistic styles (#309): what a Swiss street wears, one in eight in a strong colour.</summary>
    private static readonly Color[] RealTops =
    {
        new("1f2a44"), new("333438"), new("1b1b1d"), new("dedcd5"), new("8f9194"), new("4f5638"), new("4a6186"), new("a89a80"),
        new("2b3a52"), new("5a5c60"), new("6d6357"), new("c4c4c0"),
    };
    private static readonly Color[] RealBrights = { new("a8443a"), new("b88a34"), new("2f6a80"), new("7a2f3c"), new("3f7050") };

    /// <summary>A stranger's top colour in the realistic styles, the same on every peer.</summary>
    internal static Color RealTop(int index)
    {
        uint h = Hash(index, 0x70B5u);
        uint pick = h >> 8;
        return h % 8 == 0 ? RealBrights[pick % (uint)RealBrights.Length] : RealTops[pick % (uint)RealTops.Length];
    }

    private static uint Hash(int index, uint salt)
    {
        uint h = (uint)index * 2654435761u ^ salt * 2246822519u;
        h ^= h >> 15;
        h *= 2246822519u;
        h ^= h >> 13;
        h *= 3266489917u;
        return h ^ (h >> 16);
    }

    /// <summary>Grown-up look <paramref name="index"/> (any int, wrapped to <see cref="Adults"/>).</summary>
    public static StreetPerson Adult(int index)
    {
        index = (int)((uint)index % Adults);
        if (AdultCache[index] is { } done && done.Detail == HumanMeshBuilder.FigureDetail) return done;
        uint h = Hash(index, 0x5713u);
        int Next(int n) { h = h * 1103515245u + 12345u; return (int)((h >> 16) % (uint)n); }
        var a = Appearance.ForSeed(index * 7919 + 17);
        // one in five a grey head (the older walkers, slower), the rest their own
        bool older = Next(5) == 0;
        if (older) a = a with { HairColour = Next(2) == 0 ? 7 : 8, Hair = a.Build >= BodyBuild.Broad ? HairStyle.Short : HairStyle.Bob };
        bool real = HumanMeshBuilder.RealFigures != HumanMeshBuilder.RealNone;
        if (real) a = Everyday(a, index, older);
        bool masc = a.Build >= BodyBuild.Broad;
        var items = new List<ItemId>(5);
        // a top: a T-shirt, a polo, a long sleeve, a hoodie or a jacket in the crowd's colours (none: the plain jersey)
        int topPick = Next(TopShapes.Length + 1);
        if (topPick < TopShapes.Length) items.Add(TopShapes[topPick]);
        // trousers mostly; a skirt now and then (a figure with a skirt carries its drape's bones: kept few), shorts in summer
        int bottomPick = Next(10);
        items.Add(bottomPick switch
        {
            < 6 => ItemId.Jeans,
            6 => ItemId.BlackShorts,
            7 when !masc => ItemId.PinkPleated,
            8 when !masc => ItemId.PostalSkirt,
            _ => ItemId.Jeans,
        });
        int shoePick = Next(4);
        if (shoePick == 0) items.Add(ItemId.WhiteSneakers);
        else if (shoePick == 1) items.Add(ItemId.CombatBoots);
        // a hat on one in five (a felt hat for the older ones, a beanie else), glasses on one in four
        bool hat = Next(older ? 3 : 6) == 0;
        if (hat) items.Add(older ? ItemId.StammgastHat : ItemId.BlackBeanie);
        int eyes = Next(8);
        if (eyes < 2 || older && eyes < 4) items.Add(ItemId.RoundGlasses);
        else if (eyes == 2) items.Add(ItemId.BlackShades);
        var top = Tops[Next(Tops.Length)];
        if (HumanMeshBuilder.RealFigures != HumanMeshBuilder.RealNone) top = RealTop(index);
        var bottom = bottomPick == 0 || bottomPick > 3 ? Bottoms[Next(Bottoms.Length)] : Bottoms[Next(4)];
        var palette = (HumanPalette.Default with
        {
            Jersey = top,
            Shorts = bottom,
            Shoes = Shoes[Next(Shoes.Length)],
            Outfit = Outfit.Of(items),
            TopTint = top,
            BottomTint = items.Contains(ItemId.Jeans) && Next(3) == 0 ? null : bottom,
            HatTint = Hats[Next(Hats.Length)],
        }).With(a);
        Next(10);   // once the bag's draw: still taken, so nobody's height or pace moved (#2693)
        float scale = (masc ? 1.02f : 0.96f) + (Next(100) - 50) * 0.0012f;
        float pace = (older ? 0.78f : 1f) + (Next(100) - 50) * 0.002f;
        // the bag from a hash of its own, spread over every kind; a hiking pack rare
        uint b = Hash(index, 0xBA12u);
        var bag = (b % 100) switch
        {
            < 11 => StreetBag.Daypack, < 16 => StreetBag.RollTop, < 18 => StreetBag.HikingPack, < 24 => StreetBag.Crossbody,
            < 29 => StreetBag.Messenger, < 36 => StreetBag.ShoulderTote, < 43 => StreetBag.Handbag, < 47 => StreetBag.PaperBag,
            < 51 => StreetBag.ClothBag, < 54 => StreetBag.BeltBag, _ => StreetBag.None,
        };
        var p = new StreetPerson(new FigureLook(palette) { Bag = BagOf(bag, b >> 8), Finest = HumanMeshBuilder.RealFull, Age = real ? AgeOf(index, older) : 0f }.InStyle(), scale, pace, false)
            { Bearing = HumanMeshBuilder.RealFigures != HumanMeshBuilder.RealNone ? BearingOf(index, older) : default };
        AdultCache[index] = p;
        return p;
    }

    /// <summary>The same adult with a Swiss street's hair, skin and eyes: natural colours (one head in forty dyed), everyday cuts (#309).</summary>
    private static Appearance Everyday(in Appearance a, int index, bool older)
    {
        uint h = Hash(index, 0x4A1Eu);
        int Next(int n) { h = h * 1103515245u + 12345u; return (int)((h >> 16) % (uint)n); }
        int skin = Next(100) switch { < 20 => 0, < 48 => 1, < 68 => 2, < 80 => 3, < 86 => 4, < 92 => 5, < 97 => 6, _ => 7 };
        int hair = Next(40) == 0 ? 9 + Next(3) : skin >= 5 ? Next(4) == 0 ? 1 : 0
            : Next(100) switch { < 14 => 0, < 46 => 1, < 74 => 2, < 80 => 3, < 83 => 5, < 97 => 6, _ => 8 };
        bool masc = a.Build >= BodyBuild.Broad;
        ReadOnlySpan<HairStyle> cuts = masc
            ? [HairStyle.Short, HairStyle.Quiff, HairStyle.Short, HairStyle.Bob, HairStyle.Quiff, HairStyle.Short, HairStyle.Short, HairStyle.Shaggy]
            : [HairStyle.Ponytail, HairStyle.Long, HairStyle.Bob, HairStyle.SideSwept, HairStyle.Bun, HairStyle.Short, HairStyle.Ponytail, HairStyle.BluntBangs];
        int eyes = skin >= 5 ? 0 : Next(100) switch { < 38 => 0, < 70 => 1, < 82 => 2, < 87 => 5, _ => 6 };
        var cut = cuts[Next(cuts.Length)];
        // a man in ten is bald, twice as many of the older
        if (masc && Next(older ? 5 : 12) == 0) cut = HairStyle.None;
        // a plain face, one in five freckled if pale, two men in five with a few days' beard
        int face = masc && Next(5) < 2 ? 7 : skin < 3 && Next(5) == 0 ? 4 : 1;
        return a with { Face = face, Skin = skin, Eyes = eyes, HairColour = older ? a.HairColour : hair, Hair = cut };
    }

    /// <summary>A stranger's age as their face has it: twenty to fifty-five, the grey ones sixty to eighty.</summary>
    private static float AgeOf(int index, bool older)
    {
        float t = Hash(index, 0xA6E1u) % 1000u / 999f;
        return older ? 0.7f + 0.3f * t : 0.02f + 0.55f * t;
    }

    private static Bearing BearingOf(int index, bool older)
    {
        uint h = Hash(index, 0xBEA2u);
        float Next() { h = h * 1103515245u + 12345u; return (h >> 16) % 1000u / 999f; }
        float stoop = Next() * Next() * 0.16f + (older ? 0.10f : 0f);
        return new Bearing(Lean: (Next() - 0.4f) * 0.07f, Stoop: stoop, Nod: (Next() - 0.45f) * 0.22f, Swing: older ? 0.55f + 0.4f * Next() : 0.6f + 0.75f * Next(),
            Splay: Next() * 0.07f, On: true);
    }

    /// <summary>Child look <paramref name="index"/> (any int, wrapped to <see cref="Children"/>): bright colours, most with a school bag.</summary>
    public static StreetPerson Child(int index)
    {
        index = (int)((uint)index % Children);
        if (ChildCache[index] is { } done && done.Detail == HumanMeshBuilder.FigureDetail) return done;
        uint h = Hash(index, 0xC41Du);
        int Next(int n) { h = h * 1103515245u + 12345u; return (int)((h >> 16) % (uint)n); }
        var a = Appearance.ForSeed(index * 104729 + 3);
        var items = new List<ItemId>(3) { Next(2) == 0 ? ItemId.WhiteTee : ItemId.PastelHoodie, Next(3) == 0 ? ItemId.BlackShorts : ItemId.Jeans };
        if (Next(2) == 0) items.Add(ItemId.WhiteSneakers);
        var top = Kids[Next(Kids.Length)];
        var palette = (HumanPalette.Default with
        {
            Jersey = top,
            Shorts = Bottoms[Next(Bottoms.Length)],
            Shoes = Kids[Next(Kids.Length)],
            Outfit = Outfit.Of(items),
            TopTint = top,
            BottomTint = Bottoms[Next(Bottoms.Length)],
        }).With(a);
        uint b = Hash(index, 0xBA12u);
        var bag = (b % 100) switch { < 55 => StreetBag.SchoolThek, < 75 => StreetBag.Daypack, _ => StreetBag.None };
        var p = new StreetPerson(new FigureLook(palette) { Bag = BagOf(bag, b >> 8), Finest = HumanMeshBuilder.RealNone }.InStyle(), 0.55f + Next(16) * 0.01f, 1f, true);
        ChildCache[index] = p;
        return p;
    }

    /// <summary>The same person without the street's bag, for who borrows a look: a seat, a counter, luggage in the hands.</summary>
    public static StreetPerson Unbagged(in StreetPerson p) => p with { Look = p.Look with { Bag = default } };

    private static readonly StreetPerson?[] AdultCache = new StreetPerson?[Adults], ChildCache = new StreetPerson?[Children];

    // ---- skins and far frames, built once per look and kept --------------------------------------------------------

    private static readonly Dictionary<FigureLook, FigureSkin> SkinsKept = new();
    private static readonly Dictionary<FigureLook, ArrayMesh[]> FramesKept = new();

    /// <summary>Whether <paramref name="p"/>'s skin is built (a walker may wait for one: a frame builds at most one, <see cref="Skin"/>).</summary>
    public static bool HasSkin(in StreetPerson p) => SkinsKept.ContainsKey(p.Look);

    /// <summary>The skin of <paramref name="p"/>'s look, built the first time and kept (the shared cache may be emptied; this one never is).</summary>
    public static FigureSkin Skin(in StreetPerson p)
    {
        if (SkinsKept.TryGetValue(p.Look, out var skin)) return skin;
        return SkinsKept[p.Look] = HumanMeshBuilder.Skin(p.Look);
    }

    /// <summary>Whether <paramref name="p"/>'s far frames are baked.</summary>
    public static bool HasFrames(in StreetPerson p) => FramesKept.ContainsKey(p.Look);

    /// <summary>
    /// Frame <paramref name="frame"/> of <paramref name="p"/>'s stride (0..<see cref="Frames"/>-1, about phase (frame + 0.5)/Frames;
    /// <see cref="Frames"/> itself: standing) as a still mesh, in the figure's own space (-Z forward): baked from a posed skinned
    /// figure the first time any is asked for, all of them at once.
    /// </summary>
    public static ArrayMesh Frame(in StreetPerson p, int frame)
    {
        if (!FramesKept.TryGetValue(p.Look, out var frames))
        {
            frames = new ArrayMesh[Frames + 1];
            var f = new SkinnedFigure();
            // far off: a realistic figure's coarsest mesh (a baked copy has no finer ones to choose from)
            f.Show(p.Look.Real != HumanMeshBuilder.RealNone ? HumanMeshBuilder.Skin(p.Look with { Real = HumanMeshBuilder.RealFar }) : Skin(p));
            for (int i = 0; i < Frames; i++)
            {
                HumanMeshBuilder.PoseStride(f, FrameSpeed, (i + 0.5f) / Frames, bearing: p.Bearing);
                frames[i] = f.Baked();
            }
            // the last: standing (a walker waiting at a kerb)
            HumanMeshBuilder.PoseStride(f, 0f, 0f, bearing: p.Bearing);
            frames[Frames] = f.Baked();
            f.Free();
            FramesKept[p.Look] = frames;
        }
        return frames[Math.Clamp(frame, 0, Frames)];
    }

    // ---- bags ------------------------------------------------------------------------------------------------------------

    /// <summary>A bag of <paramref name="kind"/> in the colours that kind comes in, picked by <paramref name="pick"/> (the same on every peer).</summary>
    public static BagLook BagOf(StreetBag kind, uint pick)
    {
        string[] colours = kind switch
        {
            StreetBag.Daypack => ["23252a", "2a3a5a", "5b6340", "6e2230", "1f6a6e", "6a6e74", "c99a2e"],
            StreetBag.RollTop => ["2c2d30", "5a5f66", "59613c", "25344e", "a4502a"],
            StreetBag.HikingPack => ["c8322a", "e07818", "2a6ac0", "2f8a4a", "d8b41a"],
            StreetBag.SchoolThek => ["d8322a", "2a68c8", "e0509a", "2f9a5a", "18a0b0", "7a48b8"],
            StreetBag.Crossbody => ["1c1c1e", "6a4228", "a8784a", "2a3450", "8a805c"],
            StreetBag.Messenger => ["5a3c26", "55593a", "565a60", "222224"],
            StreetBag.ShoulderTote => ["c8b490", "1e1e20", "6e2432", "9a6a40", "263252"],
            StreetBag.Handbag => ["1a1a1c", "9a5428", "4a2c1c", "701f2c", "d8ccb0"],
            StreetBag.PaperBag => ["b48a58", "b48a58", "ece8e0"],
            StreetBag.ClothBag => ["ddd4ba", "ddd4ba", "26262a", "2c3854"],
            StreetBag.BeltBag => ["1c1c1e", "56603a", "d0661c", "5a3a80"],
            _ => ["000000"],
        };
        var colour = new Color(colours[pick % colours.Length]);
        uint more = pick / (uint)colours.Length;
        var accent = kind switch
        {
            // two-tone: the satchel's flap and the hiking pack's lid in a colour of their own
            StreetBag.SchoolThek => new Color(new[] { "f2c21a", "f28a2a", "28306a", "8ad83a" }[more % 4]),
            StreetBag.HikingPack => new Color(new[] { "2a2c32", "4a4e56" }[more % 2]),
            StreetBag.ClothBag => new Color(new[] { "d8442a", "2a8a7a", "e0a81a", "3a5ab0" }[more % 4]),
            StreetBag.RollTop => new Color(colour.R * 0.55f, colour.G * 0.55f, colour.B * 0.55f),
            _ => colour.Lightened(colour.Luminance < 0.25f ? 0.14f : 0f).Darkened(colour.Luminance < 0.25f ? 0f : 0.28f),
        };
        return new BagLook(kind, colour, accent, (byte)(more % (kind == StreetBag.PaperBag ? 3u : 2u)));
    }

    /// <summary>The street people in the model viewer (--models): rows of grown-ups mid-stride with their bags, the children, every bag, three on every build.</summary>
    [Core.Showcase("Traffic")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseStreetPeople()
    {
        static Node3D Row(Func<int, StreetPerson> make, int count, float spacing)
        {
            var root = new Node3D();
            for (int i = 0; i < count; i++)
            {
                var p = make(i);
                var n = ModelViewer.Shaded(Frame(p, i % Frames), figure: true);
                n.Scale = Vector3.One * p.Scale;
                n.Position = new Vector3((i - (count - 1) * 0.5f) * spacing, 0f, 0f);
                root.AddChild(n);
            }
            return root;
        }
        static StreetPerson With(int look, StreetBag bag, uint pick) =>
            Adult(look) with { Look = Adult(look).Look with { Bag = BagOf(bag, pick) }, Scale = 1f };
        yield return ("Street people", () => Row(Adult, 10, 0.75f));
        yield return ("Street people, more", () => Row(i => Adult(i + 10), 10, 0.75f));
        yield return ("Street children", () => Row(Child, Children, 0.6f));
        yield return ("Street bags, worn", () => Row(i => With(i * 3, (StreetBag)(i + 1), (uint)(i * 5 + (i == (int)StreetBag.PaperBag - 1 ? 1 : 0))), (int)StreetBag.BeltBag, 0.8f));
        yield return ("Street bags, builds", () => Row(i =>
        {
            var p = With(2, i % 3 == 0 ? StreetBag.Daypack : i % 3 == 1 ? StreetBag.Crossbody : StreetBag.Handbag, (uint)i);
            var a = p.Look.Palette.Appearance with { Build = (BodyBuild)(i / 3) };
            return p with { Look = p.Look with { Palette = p.Look.Palette.With(a) } };
        }, Appearance.HumanBuilds * 3, 0.7f));
    }
}
