using System;
using Godot;
using UnitSport.Avatar;
using UnitSport.Items;

namespace UnitSport.Airports.Ramp;

/// <summary>What the ramp's crews wear (#2818): high-visibility vests, yellow with whoever loads and drives, orange with whoever sends the aircraft off; navy trousers, dark boots. No company's.</summary>
public static class RampLooks
{
    public const int Count = 6;
    /// <summary>What goes under a pair of ear muffs; the colours are the first four, black to auburn.</summary>
    private static readonly HairStyle[] Hair = [HairStyle.Short, HairStyle.Ponytail, HairStyle.Short, HairStyle.Shaggy, HairStyle.Bun, HairStyle.Quiff];
    private static readonly HumanPalette?[] Made = new HumanPalette?[Count];
    private static readonly FigureSkin?[] Skins = new FigureSkin?[Count * 3];

    /// <summary>The look of one of a crew: the first two numbers are those who guide the aircraft.</summary>
    public static int Of(int who) => who < 20 ? who % 2 : 2 + who * 7 % (Count - 2);
    public static float Scale(int look) => 0.96f + look * 5 % Count * 0.014f;

    private static HumanPalette Palette(int look)
    {
        if (Made[look] is { } had) return had;
        var a = Appearance.ForSeed(look * 41 + 11) with { Build = look % 3 == 2 ? BodyBuild.Broad : BodyBuild.Slim, Hair = Hair[look], HairColour = look * 3 % 4 };
        Color top = look < 2 ? new("ff7a1a") : new("d8e02a"), bottom = look % 2 == 0 ? new("1f2a44") : new("2a2d33");
        var made = (HumanPalette.Default with
        {
            Jersey = top, Shorts = bottom, Shoes = new Color("1a1a1a"), TopTint = top, BottomTint = bottom,
            Outfit = Outfit.Of([ItemId.HiVisVest, ItemId.CargoPants, ItemId.CombatBoots]),
        }).With(a);
        Made[look] = made;
        return made;
    }

    private static int Slot(GripId grip) => grip switch { GripId.Wand => 1, GripId.Cart => 2, _ => 0 };
    /// <summary>A few milliseconds the first time.</summary>
    public static FigureSkin Skin(int look, GripId grip) => Skins[look * 3 + Slot(grip)] ??= HumanMeshBuilder.Skin(new FigureLook(Palette(look), Grip: grip));
    public static bool Has(int look, GripId grip) => Skins[look * 3 + Slot(grip)] != null;
}
