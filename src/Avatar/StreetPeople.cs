using Godot;
using UnitSport.Items;

namespace UnitSport.Avatar;

/// <summary>What a street walker carries (#2253): drawn as a rigid part on the figure's node, never in its skin.</summary>
public enum StreetBag : byte
{
    None,
    /// <summary>A daypack on the back.</summary>
    Backpack,
    /// <summary>A bag on a strap at the right hip.</summary>
    Shoulder,
    /// <summary>A shopping bag at the left hip (its handles in the hand's reach).</summary>
    Shopping,
}

/// <summary>
/// One street walker's look (#2253): the figure (<see cref="Look"/>, built once and shared as a skin), how tall it stands
/// (<see cref="Scale"/>, the node's scale: the rig's bones are everyone's), how fast it walks against the mode's cruise
/// (<see cref="Pace"/>), its bag. A child is a small figure (0.55-0.7) that walks beside a grown-up.
/// </summary>
public readonly record struct StreetPerson(FigureLook Look, float Scale, float Pace, StreetBag Bag, Color BagColour, bool Child);

/// <summary>
/// The people on the sidewalks (#2253, street life S2, plan <c>docs/plans/street-life.md</c>): a fixed set of looks (adults and
/// children) drawn from an index, the same on every peer, in the muted colours of a Swiss street with a few bright ones; their
/// skins built once each (<see cref="Skin"/>) and kept here, so a full shared skin cache never makes a walker rebuild; a far
/// walker's stride as a few baked frames (<see cref="Frame"/>, a flipbook on a plain mesh: no skinning, no bones); their bags.
/// Drawn by <c>World/Traffic.WalkerFigures.cs</c>; docs: <c>docs/notes/world/traffic-walkers.md</c>.
/// </summary>
public static class StreetPeople
{
    /// <summary>How many grown-up and child looks there are: every skin is built once and kept, so the set is small.</summary>
    public const int Adults = 40, Children = 8;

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

    private static readonly Color[] Bags = { new("1a1a1c"), new("5a3a26"), new("2a3a5a"), new("8a2a2a"), new("c8b490"), new("3a5a3a"), new("d87a2a") };

    /// <summary>Bright children's colours.</summary>
    private static readonly Color[] Kids = { new("e84a3a"), new("f2c21a"), new("3a8ad8"), new("4ab86a"), new("e86aa8"), new("8a5ad8"), new("f28a2a") };

    private static readonly ItemId[] TopShapes = { ItemId.WhiteTee, ItemId.GreenPolo, ItemId.StripedLongsleeve, ItemId.PastelHoodie, ItemId.TazJacket };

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
        if (AdultCache[index] is { } done) return done;
        uint h = Hash(index, 0x5713u);
        int Next(int n) { h = h * 1103515245u + 12345u; return (int)((h >> 16) % (uint)n); }
        var a = Appearance.ForSeed(index * 7919 + 17);
        // one in five a grey head (the older walkers, slower), the rest their own
        bool older = Next(5) == 0;
        if (older) a = a with { HairColour = Next(2) == 0 ? 7 : 8, Hair = a.Build >= BodyBuild.Broad ? HairStyle.Short : HairStyle.Bob };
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
        var bag = Next(10) switch { < 2 => StreetBag.Backpack, < 4 => StreetBag.Shoulder, 4 => StreetBag.Shopping, _ => StreetBag.None };
        float scale = (masc ? 1.02f : 0.96f) + (Next(100) - 50) * 0.0012f;
        float pace = (older ? 0.78f : 1f) + (Next(100) - 50) * 0.002f;
        var p = new StreetPerson(new FigureLook(palette), scale, pace, bag, Bags[Next(Bags.Length)], false);
        AdultCache[index] = p;
        return p;
    }

    /// <summary>Child look <paramref name="index"/> (any int, wrapped to <see cref="Children"/>): bright colours, a school bag now and then.</summary>
    public static StreetPerson Child(int index)
    {
        index = (int)((uint)index % Children);
        if (ChildCache[index] is { } done) return done;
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
        var p = new StreetPerson(new FigureLook(palette), 0.55f + Next(16) * 0.01f, 1f, Next(3) == 0 ? StreetBag.Backpack : StreetBag.None,
            Kids[Next(Kids.Length)], true);
        ChildCache[index] = p;
        return p;
    }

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
            f.Show(Skin(p));
            for (int i = 0; i < Frames; i++)
            {
                HumanMeshBuilder.PoseStride(f, FrameSpeed, (i + 0.5f) / Frames);
                frames[i] = f.Baked();
            }
            // the last: standing (a walker waiting at a kerb)
            HumanMeshBuilder.PoseStride(f, 0f, 0f);
            frames[Frames] = f.Baked();
            f.Free();
            FramesKept[p.Look] = frames;
        }
        return frames[Math.Clamp(frame, 0, Frames)];
    }

    // ---- bags ------------------------------------------------------------------------------------------------------------

    private static readonly Dictionary<(StreetBag, Color), ArrayMesh> BagMeshes = new();

    /// <summary>
    /// A bag in the figure's own space (-Z forward, +X its right, metres of a 1.0-scale figure): a daypack on the back, a bag at
    /// the right hip, a paper shopping bag at the left hand. Shared per bag and colour: do not change it. Null for none.
    /// </summary>
    public static ArrayMesh? Bag(StreetBag bag, Color colour)
    {
        if (bag == StreetBag.None) return null;
        if (BagMeshes.TryGetValue((bag, colour), out var mesh)) return mesh;
        var s = new MeshScratch();
        var dark = new Color(colour.R * 0.6f, colour.G * 0.6f, colour.B * 0.6f);
        switch (bag)
        {
            case StreetBag.Backpack:
                s.RoundedBox(new Vector3(0f, 1.18f, 0.19f), new Vector3(0.28f, 0.38f, 0.14f), colour);
                s.Box(new Vector3(0f, 1.08f, 0.27f), new Vector3(0.2f, 0.14f, 0.04f), dark);                  // the front pocket
                foreach (float x in stackalloc[] { -0.09f, 0.09f })
                    s.Box(new Vector3(x, 1.36f, 0.05f), new Vector3(0.04f, 0.03f, 0.22f), dark);                 // straps over the shoulders
                break;
            case StreetBag.Shoulder:
                s.RoundedBox(new Vector3(0.2f, 0.93f, 0.02f), new Vector3(0.07f, 0.22f, 0.28f), colour);
                s.Box(new Vector3(0.24f, 0.99f, 0.02f), new Vector3(0.012f, 0.08f, 0.24f), dark);               // the flap
                break;
            case StreetBag.Shopping:
                s.Box(new Vector3(-0.27f, 0.62f, 0f), new Vector3(0.1f, 0.3f, 0.24f), colour);
                s.Box(new Vector3(-0.27f, 0.79f, 0f), new Vector3(0.012f, 0.05f, 0.1f), dark);                 // the handles
                break;
        }
        return BagMeshes[(bag, colour)] = s.Build();
    }

    /// <summary>The street people in the model viewer (--models): a row of grown-ups mid-stride with their bags, and the children.</summary>
    [Core.Showcase("Traffic")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseStreetPeople()
    {
        static Node3D Row(Func<int, StreetPerson> make, int count, float spacing)
        {
            var root = new Node3D();
            for (int i = 0; i < count; i++)
            {
                var p = make(i);
                var n = ModelViewer.Shaded(Frame(p, i), figure: true);
                n.Scale = Vector3.One * p.Scale;
                if (Bag(p.Bag, p.BagColour) is { } bag) n.AddChild(ModelViewer.Shaded(bag));
                n.Position = new Vector3((i - (count - 1) * 0.5f) * spacing, 0f, 0f);
                root.AddChild(n);
            }
            return root;
        }
        yield return ("Street people", () => Row(Adult, 10, 0.75f));
        yield return ("Street people, more", () => Row(i => Adult(i + 10), 10, 0.75f));
        yield return ("Street children", () => Row(Child, Children, 0.6f));
        yield return ("Street bags", () =>
        {
            var root = new Node3D();
            int i = 0;
            foreach (var bag in new[] { StreetBag.Backpack, StreetBag.Shoulder, StreetBag.Shopping })
            {
                var n = ModelViewer.Shaded(Bag(bag, Bags[i])!);
                n.Position = new Vector3((i - 1) * 0.8f, 0f, 0f);
                root.AddChild(n);
                i++;
            }
            return root;
        });
    }
}
