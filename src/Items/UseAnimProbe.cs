using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.Items;

/// <summary>
/// <c>--useanim A|B</c> with <c>--connect</c> (driven by <c>tools/useanimcheck.sh</c>): the use animations over loopback.
/// A (first person) hurts itself, drinks, eats, looks at the GPS, holds and puts on a hat, screenshotting its own view
/// mid-animation, then dresses (#251); B stands nearby and must see A's replicated <c>ItemAction</c> turn into the Mouth
/// arm pose for both the drink and the hat, then A's worn hat and outfit, and screenshots A in third person. Uses a
/// scratch inventory.
/// </summary>
public partial class UseAnimProbe : ChatProbe
{
    public static string? Role => RoleArg("--useanim");

    public UseAnimProbe(ItemController items) : base(items, "useanim", "UA", "useanim_") { }
    public UseAnimProbe() : this(null!) { }

    private FootPlayer? Other() =>
        Find(GetTree().Root);

    private FootPlayer? Find(Node n)
    {
        if (n is FootPlayer p && p != Me && !p.IsMultiplayerAuthority()) return p;
        foreach (var c in n.GetChildren())
            if (Find(c) is { } f) return f;
        return null;
    }

    /// <summary>A burst of frames, for picking the moment and the pose.</summary>
    private async Task Burst(string name, int n, double every)
    {
        for (int i = 0; i < n; i++) { Shot($"{name}_{i}"); await Seconds(every); }
    }

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (!await Joined(150)) return;
        await Seconds(2.0);
        if (_role == "A") await RunA(Me!); else await RunB(Me!);
        await Finish(1.0);
    }

    private async Task RunA(FootPlayer me)
    {
        var inv = _items.Inventory;
        inv.Put(0, new ItemStack(ItemId.WaterBottle, 2));
        inv.Put(1, new ItemStack(ItemId.EnergyBar, 2));
        inv.Put(2, new ItemStack(ItemId.Gps, 1));
        inv.Put(3, new ItemStack(ItemId.WitchHat, 1));
        inv.Put(5, new ItemStack(ItemId.BeerBottle, 2));   // two, so it is still held (and seen) when the first is drunk (#716)
        Expect(await Heard("B", "ready", 150), "B joined");
        Say("here");
        me.Heal(FootPlayer.MaxHealth);   // a spawn fall may have hurt it: start full so 60 damage never knocks it out
        me.TakeDamage(60f);
        inv.Select(0);
        await Seconds(1.0);
        float hp = me.Health;

        _items.UseSlot(me, 0);
        Say("drinking");
        await Burst("drink_1p", 8, 0.16);
        await Until(() => me.Health > hp && inv[0].Count == 1, 3);
        Expect(me.Health > hp, $"drinking healed ({hp:F0} -> {me.Health:F0})");
        Expect(inv[0].Count == 1, "one bottle was used up");

        // the beer (#716): a drink like the others, so B must see the same Mouth arm pose with a beer in the hand
        inv.Select(5);
        await Seconds(0.8);
        me.Heal(FootPlayer.MaxHealth);   // the later steps hurt it again: do not start them near knocked out
        me.TakeDamage(30f);
        float beerHp = me.Health;
        _items.UseSlot(me, 5);
        Say("beer");
        await Burst("beer_1p", 6, 0.16);
        await Until(() => me.Health > beerHp && inv[5].Count == 1, 3);
        Expect(me.Health > beerHp, $"the beer healed ({beerHp:F0} -> {me.Health:F0})");
        Expect(inv[5].Count == 1, "one beer was used up");

        inv.Select(1);
        await Seconds(0.8);
        me.TakeDamage(30f);
        _items.UseSlot(me, 1);
        await Burst("eat_1p", 4, 0.2);
        await Seconds(1.0);

        // a second use while the first runs is ignored
        inv.Select(0);
        await Seconds(0.8);
        me.TakeDamage(40f);
        hp = me.Health;
        _items.UseSlot(me, 0);
        await Seconds(0.1);
        _items.UseSlot(me, 0);
        await Seconds(1.6);
        Expect(inv[0].IsEmpty || inv[0].Count == 0, "two quick uses consumed exactly one bottle more");

        // switching away mid-animation cancels it: nothing is eaten
        me.TakeDamage(30f);
        inv.Put(4, new ItemStack(ItemId.EnergyBar, 1));
        int bars = inv[1].Count;
        inv.Select(1);
        await Seconds(0.8);
        _items.UseSlot(me, 1);
        await Seconds(0.1);
        inv.Select(2);
        await Seconds(1.0);
        Expect(inv[1].Count == bars, "switching item cancelled the bite");

        // GPS held
        if (DisplayServer.GetName() != "headless") await Seconds(1.0);
        Shot("gps_1p");

        // hat in hand, then put on
        inv.Select(3);
        if (DisplayServer.GetName() != "headless") await Seconds(1.0);
        Shot("hat_hand_1p");
        _items.UseSlot(me, 3);
        Say("hat");
        await Burst("hat_up_1p", 6, 0.12);
        await Until(() => inv.Worn == ItemId.WitchHat, 3);
        Expect(inv.Worn == ItemId.WitchHat, "the hat is worn");

        // clothes (#251): one put on with Use (the head-height animation), the rest straight into their slots
        for (int i = 0; i < Outfit.Length; i++) inv.Put(Inventory.HotbarSize + i, new ItemStack(Outfit[i], 1));
        inv.Move(Inventory.HotbarSize, 3);
        inv.Select(3);
        await Seconds(0.8);
        _items.UseSlot(me, 3);
        await Until(() => inv.WornIn(Avatar.WearSlot.Face).Id == Outfit[0], 4);
        Expect(inv.WornIn(Avatar.WearSlot.Face).Id == Outfit[0], "Use put the mask on");
        for (int i = 1; i < Outfit.Length; i++) inv.Wear(Inventory.HotbarSize + i);
        Expect(inv.Outfit.Bits == Dressed.Bits, "every piece is in its body slot");
        Expect(await Until(() => me.OutfitBits == Dressed.Bits, 5), "the outfit is published on A's player");
        // and a figure of A's choosing (#394), as the Character menu sets it (in memory: the probe saves nothing; ClientWorld publishes it)
        Core.GameSettings.Current.AppearanceBits = Chosen;
        Expect(await Until(() => me.AppearanceBits == Chosen, 5), "the appearance is published on A's player");
        Expect(await Until(() => me.DrawnAppearance == Chosen, 5), "A's own body is redrawn as the chosen figure");
        Say("dressed");
        // dressed on a bike too: B must see the cyclist in the same clothes
        await Heard("B", "seen", 60);
        bool mounted = me.SetRide(RideKind.RoadBike);
        if (!mounted) { me.DebugLaunch(me.GlobalPosition, Vector3.Zero); mounted = me.SetRide(RideKind.RoadBike); }
        Expect(mounted, "A mounts a road bike");
        Say("riding");
        Say("done");
        await Heard("B", "done", 30);
    }

    /// <summary>What A puts on, and so what B must see: a mask, a corset, tartan, stockings, boots, lace and a disco finish.</summary>
    private static readonly ItemId[] Outfit =
    {
        ItemId.MaskUwu, ItemId.BuckleCorset, ItemId.TartanSkirt, ItemId.BeeStockings, ItemId.PlatformBoots,
        ItemId.LaceArmWarmers, ItemId.DiscoShades,
    };

    private static readonly Avatar.Outfit Dressed = Avatar.Outfit.Of(Outfit);

    /// <summary>The figure A chooses, and so the one B must draw: a stocky one with a mohawk, the grin, red eyes.</summary>
    private static readonly int Chosen = new Avatar.Appearance(Avatar.BodyBuild.Stocky, 6, 4, 6, Avatar.HairStyle.Mohawk, 10).Pack();

    private async Task RunB(FootPlayer me)
    {
        // A may join after the first line (its ground loads at its own pace): say it again until it answers
        for (int i = 0; i < 50; i++)
        {
            Say("ready");
            if (await Heard("A", "here", 3)) break;
        }
        Expect(await Until(() => Other() != null, 30), "A is visible here");
        if (Other() == null) return;
        me.LookPitch = -0.1f;
        bool saw = false;
        // the drink
        Expect(await Until(() => Other() is { } a && a.DrawnArmPose == Avatar.ItemArmPose.Mouth && a.ItemAction == 2, 60), "A's drink is seen as ItemAction 2 / Mouth arm pose");
        if (DisplayServer.GetName() != "headless") await Seconds(0.3);
        Shot("drink_3p_remote");
        saw = await Until(() => Other() is { } a && a.ItemAction == 0, 5);
        Expect(saw, "ItemAction returns to 0 after the drink");
        // the beer (#716)
        Expect(await Until(() => Other() is { } a && a.DrawnArmPose == Avatar.ItemArmPose.Mouth && a.ItemAction == 2 && a.HeldItemId == (int)ItemId.BeerBottle, 30),
            "A's beer is seen as ItemAction 2 / Mouth arm pose with a BeerBottle held");
        if (DisplayServer.GetName() != "headless") await Seconds(0.3);
        Shot("beer_3p_remote");
        Expect(await Until(() => Other() is { } a && a.ItemAction == 0, 5), "ItemAction returns to 0 after the beer");
        Expect(await Until(() => Other() is { } a && a.HeadwearId == (int)Avatar.Headwear.WitchHat, 60), "A's hat arrived as Headwear.WitchHat");
        if (DisplayServer.GetName() != "headless") await Seconds(0.5);
        Shot("hat_on_3p_remote");
        // the clothes (#251): one replicated long, drawn here from it
        Expect(await Until(() => Other() is { } a && a.OutfitBits == Dressed.Bits, 60), "A's outfit arrived as OutfitBits");
        Expect(await Until(() => Other() is { } a && a.AppearanceBits == Chosen, 60), "A's chosen figure arrived as AppearanceBits");
        if (DisplayServer.GetName() != "headless") await Seconds(0.8);
        Shot("outfit_3p_remote");
        Say("seen");
        // A gets on a bike (#251): the remote cyclist wears the outfit, drawn in the figure shader
        Expect(await Until(() => Other() is { } a && a.RideKindId == (int)RideKind.RoadBike
            && a.FindChild("Rider", true, false) is MeshInstance3D { MaterialOverride: ShaderMaterial }, 60),
            "A's cyclist is drawn dressed");
        if (DisplayServer.GetName() != "headless") await Seconds(0.8);
        Shot("outfit_bike_3p_remote");
        Say("done");
    }

    protected override string Shot(string name)
    {
        if (DisplayServer.GetName() == "headless") return "";   // nothing is drawn: reading the picture back would throw and end the script
        string path = base.Shot(name);
        GD.Print($"{Log} screenshot {name}");
        return path;
    }
}
