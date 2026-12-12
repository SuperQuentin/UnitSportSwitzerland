namespace UnitSport.Terrain.Format;

/// <summary>An Ontario sign's kind: a <see cref="PointPropType.OtmSign"/>'s variant (below <see cref="OtmSigns.SpeedBase"/>).</summary>
public enum OtmSignKind : byte
{
    /// <summary>Ra-1 STOP: a red octagon, white border and letters.</summary>
    Stop = 0,
    /// <summary>Ra-1 STOP with the Ra-1t ALL-WAY tab under it.</summary>
    StopAllWay = 1,
    /// <summary>Ra-2 YIELD: a white triangle on its tip with a red border.</summary>
    Yield = 2,
    /// <summary>Rb-79R NO RIGHT TURN ON RED.</summary>
    NoRightTurnOnRed = 3,
    /// <summary>Rb-21 ONE WAY, the arrow pointing right as the driver sees it.</summary>
    OneWayRight = 4,
    /// <summary>Rb-21 ONE WAY, the arrow pointing left.</summary>
    OneWayLeft = 5,
    /// <summary>A street-name blade on a corner pole: white letters on green.</summary>
    StreetName = 6,
    /// <summary>A 400-series guide sign on two posts: white on green.</summary>
    Guide400 = 7,
}

/// <summary>
/// Ontario's road signs (#2223, P6a of #2183), shared by RoadGen that places them and the game that draws them: sizes from
/// the Ontario Traffic Manual, Book 5 (regulatory signs) and Book 8 (guide signs), mounting from Book 1B s. 12. Sources and
/// what is not verified: <c>docs/notes/tools/ontario-street-sources.md</c>. A Rb-1 MAXIMUM speed sign is the variant
/// <see cref="SpeedBase"/> + km/h / 10.
/// </summary>
public static class OtmSigns
{
    /// <summary>A speed sign's variant: this plus the speed in tens of km/h (<see cref="Speed"/>).</summary>
    public const byte SpeedBase = 0x80;

    /// <summary>The variant of a Rb-1 MAXIMUM sign for <paramref name="kmh"/> (rounded to tens).</summary>
    public static byte Speed(int kmh) => (byte)(SpeedBase + Math.Clamp((kmh + 5) / 10, 1, 12));

    /// <summary>The speed a variant shows, or null when it is no speed sign.</summary>
    public static int? SpeedOf(byte variant) => variant >= SpeedBase + 1 && variant <= SpeedBase + 12 ? (variant - SpeedBase) * 10 : null;

    /// <summary>The kind of a variant (<see cref="OtmSignKind"/>); a speed sign has none.</summary>
    public static OtmSignKind? KindOf(byte variant) => variant < SpeedBase && Enum.IsDefined((OtmSignKind)variant) ? (OtmSignKind)variant : null;

    /// <summary>A steel U-channel post (Book 1B s. 12: square tube or U-channel, about 6 cm), drawn as the Swiss 76 mm tube's square.</summary>
    public const float PoleDiameter = 0.065f;

    /// <summary>Ra-1 STOP: 750 mm across the flats (Book 5 s. 2.1, urban 750; 600 small, 900 and 1200 on fast roads); border 20 mm.</summary>
    public const float StopSide = 0.75f, StopBorder = 0.02f;

    /// <summary>Ra-1t ALL-WAY tab: 600 x 300 mm (Book 5 s. 2.1, the larger of the two sizes under a 750 mm STOP), 50 mm under it.</summary>
    public const float AllWayWidth = 0.60f, AllWayHeight = 0.30f, AllWayGap = 0.05f;

    /// <summary>Ra-2 YIELD: 750 mm sides (Book 5 s. 2.2; 900 on fast roads), a red border a sixth of the side.</summary>
    public const float YieldSide = 0.75f;

    /// <summary>Rb-1 MAXIMUM speed: 600 wide x 750 high (Book 5 s. 3.1).</summary>
    public const float SpeedWidth = 0.60f, SpeedHeight = 0.75f;

    /// <summary>Rb-79R NO RIGHT TURN ON RED: 600 x 900 (Book 5, turn control signs).</summary>
    public const float NoRedWidth = 0.60f, NoRedHeight = 0.90f;

    /// <summary>Rb-21 ONE WAY: 900 x 300 (Book 5, the small size used at junction corners).</summary>
    public const float OneWayWidth = 0.90f, OneWayHeight = 0.30f;

    /// <summary>A street-name blade: 200 mm high (Book 8 s. 4, the urban size), long enough for a name; above a STOP when on one post.</summary>
    public const float BladeWidth = 1.20f, BladeHeight = 0.20f;

    /// <summary>A 400-series guide sign's panel on two posts (Book 8: white legend on green), 2.1 m clear under it.</summary>
    public const float GuideWidth = 4.2f, GuideHeight = 2.4f, GuideClear = 2.1f;

    /// <summary>A STOP post's red retroreflective strip starts this high and runs up to the plate (OTM Book 5, unverified length).</summary>
    public const float StripFrom = 0.6f;

    /// <summary>The lower edge above the ground where people walk: 2.0-3.0 m (Book 1B s. 12); 2.1 m.</summary>
    public const float LowerEdge = 2.1f;

    /// <summary>The plate's width and height (the tab included for an all-way STOP).</summary>
    public static (float Width, float Height) Plate(byte variant)
    {
        if (SpeedOf(variant) is not null) return (SpeedWidth, SpeedHeight);
        return KindOf(variant) switch
        {
            OtmSignKind.Stop => (StopSide, StopSide),
            OtmSignKind.StopAllWay => (StopSide, StopSide + AllWayGap + AllWayHeight),
            OtmSignKind.Yield => (YieldSide, YieldSide * MathF.Sqrt(3f) * 0.5f),
            OtmSignKind.NoRightTurnOnRed => (NoRedWidth, NoRedHeight),
            OtmSignKind.OneWayRight or OtmSignKind.OneWayLeft => (OneWayWidth, OneWayHeight),
            OtmSignKind.StreetName => (BladeWidth, BladeHeight),
            OtmSignKind.Guide400 => (GuideWidth, GuideHeight),
            _ => (StopSide, StopSide),
        };
    }

    /// <summary>The overall height of a sign on its post: plate over the lower edge.</summary>
    public static float Height(byte variant) =>
        (KindOf(variant) == OtmSignKind.Guide400 ? GuideClear : LowerEdge) + Plate(variant).Height;

    /// <summary>
    /// The sign a Swiss junction sign becomes under <paramref name="set"/> (#2223): the minor road's "Kein Vortritt" a STOP
    /// (most Ontario side streets stop; P5 settles which yield), the main road's "Hauptstrasse" nothing (no Ontario
    /// equivalent: the main road is the one without signs). Null: no sign there. Every other sign is kept.
    /// </summary>
    public static (PointPropType Type, byte Variant)? Translate(PointPropType type, byte variant, SignSet set) =>
        set != SignSet.OntarioOtm ? (type, variant) : type switch
        {
            PointPropType.YieldSign => (PointPropType.OtmSign, (byte)OtmSignKind.Stop),
            PointPropType.MainRoadSign => null,
            _ => (type, variant),
        };

    /// <summary>The words on a sign's face, top line first (null: no words).</summary>
    public static string? Words(byte variant) => SpeedOf(variant) is int kmh ? $"MAXIMUM\n{kmh}" : KindOf(variant) switch
    {
        OtmSignKind.Stop or OtmSignKind.StopAllWay => "STOP",
        OtmSignKind.NoRightTurnOnRed => "NO\nRIGHT TURN\nON RED",
        OtmSignKind.OneWayRight or OtmSignKind.OneWayLeft => "ONE WAY",
        _ => null,
    };
}
