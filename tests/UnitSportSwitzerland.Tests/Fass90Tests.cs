using UnitSport.Items;
using UnitSport.ShootingRange;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The Fass 90 in two versions and nine colours (#2489): one table, 18 items, every one shooting like its family's gun.</summary>
public class Fass90Tests
{
    private static string Source(string path) =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "src", path));

    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string here = "") => here;

    [Fact]
    public void There_are_eighteen_items_and_the_olive_normal_one_is_the_old_rifle()
    {
        Assert.Equal(18, Fass90.All.Length);
        Assert.Equal(18, Fass90.All.Select(v => v.Id).Distinct().Count());
        Assert.Equal(9, Fass90.All.Count(v => v.Precision));
        Assert.Equal(54, (int)ItemId.Rifle);   // nothing renumbered, nothing duplicated
        Assert.Equal((ItemId.Rifle, FassVersion.Normal, FassColour.Olive), (Fass90.All[0].Id, Fass90.All[0].Version, Fass90.All[0].Colour));
        // the others are appended after the last id of before (BirthdayRocket = 553), in order
        var appended = Fass90.All.Where(v => v.Id != ItemId.Rifle).Select(v => (int)v.Id).Order().ToArray();
        Assert.Equal(Enumerable.Range(554, 17), appended);
    }

    [Fact]
    public void Every_name_says_the_version_and_the_colour_and_groups_in_the_catalogue()
    {
        var names = Fass90.All.Select(v => v.Name).ToArray();
        Assert.Equal(18, names.Distinct().Count());
        Assert.All(names, n => Assert.StartsWith("Fass 90", n));
        foreach (var v in Fass90.All)
        {
            Assert.Contains(v.ColourName, v.Name);
            Assert.Equal(v.Precision, v.Name.Contains("precision"));
        }
        // the catalogue sorts a category by name, ordinal and ignoring case: the nine normal ones, then the nine precision ones
        var sorted = names.Order(StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.All(sorted.Take(9), n => Assert.DoesNotContain("precision", n));
        Assert.All(sorted.Skip(9), n => Assert.Contains("precision", n));
    }

    [Fact]
    public void The_nine_colours_are_all_different_and_desert_is_not_coyote()
    {
        Assert.Equal(9, Fass90.Furnitures.Length);
        // the blue one has black furniture, like the black one: its receiver is what tells them apart
        Assert.Equal(8, Fass90.Furnitures.Distinct().Count());
        Assert.Equal(9, Fass90.All.Where(v => !v.Precision).Select(v => (v.Furniture, v.Receiver)).Distinct().Count());
        Assert.Equal(9, Fass90.ColourNames.Length);
        var desert = Rgb(Fass90.Furnitures[(int)FassColour.Desert]);
        var coyote = Rgb(Fass90.Furnitures[(int)FassColour.Coyote]);
        // a pale sand and a brown tan: far apart in lightness, not a shade of each other
        Assert.True(Light(desert) - Light(coyote) > 0.1, $"desert {Light(desert):F2} vs coyote {Light(coyote):F2}");
        Assert.NotEqual(Fass90.All.First(v => v.Colour == FassColour.Blue).Receiver, Fass90.All.First(v => v.Colour == FassColour.Olive).Receiver);
        Assert.Equal(Fass90.Furnitures[(int)FassColour.Black], Fass90.Furnitures[(int)FassColour.Blue]);   // the blue one's furniture is black
    }

    private static double[] Rgb(string hex) => Enumerable.Range(0, 3).Select(i => Convert.ToInt32(hex.Substring(1 + 2 * i, 2), 16) / 255.0).ToArray();
    private static double Light(double[] c) => 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2];

    [Fact]
    public void Every_normal_one_shoots_exactly_like_the_old_rifle_and_every_precision_one_like_the_hunting_rifle()
    {
        // today's numbers, pinned: the match loot's and the balance's
        var rifle = Weapons.Get(ItemId.Rifle)!;
        Assert.Equal((22f, 1, 0.3f, 300f, 80f, 0.16f, 40f, 1.3f, 2f, 0.4f, 2.5f, 4, ItemId.Ammo75),
            (rifle.Damage, rifle.Pellets, rifle.SpreadDeg, rifle.Range, rifle.FalloffFrom, rifle.Interval, rifle.AimFov, rifle.Pitch, rifle.HeadMultiplier, rifle.FarFactor, rifle.BloomDeg, rifle.BloomShots, rifle.Ammo));
        var hunting = Weapons.Get(ItemId.HuntingRifle)!;
        Assert.Equal((70f, 1, 0.03f, 700f, 400f, 1.4f, 9f, 0.82f, 1.8f, 0.55f, 0f, 1, ItemId.Ammo75),
            (hunting.Damage, hunting.Pellets, hunting.SpreadDeg, hunting.Range, hunting.FalloffFrom, hunting.Interval, hunting.AimFov, hunting.Pitch, hunting.HeadMultiplier, hunting.FarFactor, hunting.BloomDeg, hunting.BloomShots, hunting.Ammo));
        foreach (var v in Fass90.All)
        {
            var own = Weapons.Get(v.Id);
            Assert.NotNull(own);
            Assert.Equal(Weapons.Get(v.Precision ? ItemId.HuntingRifle : ItemId.Rifle)! with { Id = v.Id }, own);
            Assert.Equal(v.Precision, own!.AimFov < 20f);   // the precision ones look through the scope
        }
        Assert.Equal(Weapons.All.Length, Weapons.All.Select(w => w.Id).Distinct().Count());
    }

    [Fact]
    public void The_family_is_one_helper()
    {
        foreach (var v in Fass90.All) Assert.Equal(v.Precision ? ItemId.HuntingRifle : ItemId.Rifle, Fass90.Family(v.Id));
        foreach (var other in new[] { ItemId.Pistol, ItemId.Shotgun, ItemId.Knife, ItemId.HuntingRifle, ItemId.Rifle, ItemId.None }) Assert.Equal(other, Fass90.Family(other));
        Assert.True(Fass90.Is(ItemId.Fass90Pink));
        Assert.False(Fass90.Is(ItemId.HuntingRifle));
    }

    [Fact]
    public void The_range_takes_every_one_at_rifle_distances_and_lends_the_olive_one_from_100_m()
    {
        foreach (var v in Fass90.All)
        {
            foreach (int d in new[] { 50, 100, 200, 300 }) Assert.True(RangeBook.Fits(v.Id, d), $"{v.Name} at {d} m");
            Assert.False(RangeBook.Fits(v.Id, 25), $"{v.Name} is no pistol");
        }
        Assert.Equal(ItemId.Pistol, RangeBook.Lent(25));
        Assert.Equal(ItemId.HuntingRifle, RangeBook.Lent(50));
        foreach (int d in new[] { 100, 200, 300 }) Assert.Equal(ItemId.Rifle, RangeBook.Lent(d));
        foreach (int d in new[] { 25, 50, 100, 300 }) Assert.True(RangeBook.Fits(RangeBook.Lent(d), d));
    }

    [Fact]
    public void The_muzzle_is_where_the_mesh_ends()
    {
        // 998 mm and about 1.13 m long, from a butt at -271 mm and -281 mm behind the grip
        Assert.InRange(Fass90.NormalMuzzle + 0.271f, 0.997f, 0.999f);
        Assert.InRange(Fass90.PrecisionMuzzle + 0.281f, 1.129f, 1.131f);
        Assert.True(Fass90.All.First(v => v.Precision).MuzzleReach > Fass90.All.First(v => !v.Precision).MuzzleReach);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void The_texts_name_no_wrong_calibre()
    {
        string items = Source("Items/Item.cs");
        Assert.DoesNotContain("7.5 mm", items);   // the real rifle fires 5.6 mm: the shared round is just "Rifle rounds"
        Assert.Contains("new(ItemId.Ammo75, \"Rifle rounds\"", items);
        Assert.DoesNotContain("Assault rifle", items);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void A_scoped_gun_gets_the_rifle_scope_and_the_binoculars_keep_their_own_overlay()
    {
        // scoped = a weapon with AimFov < 20: the hunting rifle and the nine precision ones, none of the others
        Assert.True(Weapons.Get(ItemId.HuntingRifle)!.AimFov < 20f);
        Assert.All(Fass90.All.Where(v => v.Precision), v => Assert.True(Weapons.Get(v.Id)!.AimFov < 20f));
        Assert.All(Fass90.All.Where(v => !v.Precision), v => Assert.True(Weapons.Get(v.Id)!.AimFov >= 20f));
        Assert.Null(Weapons.Get(ItemId.Binoculars));   // not a weapon: never the rifle scope
        Assert.Contains("_ui.RifleScope = scoped;", Source("Items/ItemController.cs"));
        Assert.Contains("uniform float rifle", Source("Items/InventoryUi.cs"));
    }
}
