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
    /// <summary>A Level 1 (Type A) pedestrian crossover's Ra-4 PEDESTRIAN X over its Ra-4t STOP FOR PEDESTRIANS tab (#2231).</summary>
    PxoX = 8,
    /// <summary>A Level 2 (Types B-D) crossover's Ra-5R RIGHT SIDE PEDESTRIAN CROSSWALK over its Ra-4t tab, on the drivers' right.</summary>
    PxoWalkRight = 9,
    /// <summary>Ra-5L LEFT SIDE PEDESTRIAN CROSSWALK over its Ra-4t tab, on the drivers' left (the far kerb or a median).</summary>
    PxoWalkLeft = 10,
    /// <summary><see cref="PxoX"/> with a pair of amber flashers under it (Types A-C, <see cref="PxoVariant.Beacons"/>).</summary>
    PxoXBeacons = 11,
    /// <summary><see cref="PxoWalkRight"/> with its amber flashers.</summary>
    PxoWalkRightBeacons = 12,
    /// <summary><see cref="PxoWalkLeft"/> with its amber flashers.</summary>
    PxoWalkLeftBeacons = 13,
    /// <summary>Ra-10 NO PASSING HERE TO CROSSING: 30 m before a crossover on the right (O.Reg. 402/15 s. 4(3), 7(4); #2242).</summary>
    PxoNoPassing = 14,
    /// <summary>
    /// Rb-78 STOP HERE ON RED SIGNAL on the drivers' right, in line with a signalled stop line (#2438: every one in the ontario
    /// profile, the user's playtest rule, snow hides the line; Book 5 Dec 2021 s. 3 p. 207-210), its arrow pointing down to the left.
    /// </summary>
    StopHereOnRed = 15,
    /// <summary>G121 EXIT (#2488): white on green, 3 m past a freeway exit's physical gore, in the gore (OTM Book 8 p. 35-37).</summary>
    ExitGore = 16,
    /// <summary>Rb-19 DO NOT ENTER, 900 mm at a freeway ramp: a red disc with a white bar on white (OTM Book 5 Dec 2021 p. 97-98).</summary>
    DoNotEnter = 17,
    /// <summary>Rb-20 DO NOT ENTER over WRONG WAY: on the back of an exit gore's sign, facing wrong-way traffic (Book 5 p. 100-101).</summary>
    WrongWay = 18,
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

    /// <summary>Rb-78 STOP HERE ON RED SIGNAL: 600 x 900 mm, its one size (Book 5 Dec 2021 p. 207).</summary>
    public const float StopHereWidth = 0.60f, StopHereHeight = 0.90f;

    /// <summary>Rb-21 ONE WAY: 900 x 300 (Book 5, the small size used at junction corners).</summary>
    public const float OneWayWidth = 0.90f, OneWayHeight = 0.30f;

    /// <summary>A street-name blade: 200 mm high (Book 8 s. 4, the urban size), long enough for a name; above a STOP when on one post.</summary>
    public const float BladeWidth = 1.20f, BladeHeight = 0.20f;

    /// <summary>A 400-series guide sign's panel on two posts (Book 8: white legend on green), 2.1 m clear under it.</summary>
    public const float GuideWidth = 4.2f, GuideHeight = 2.4f, GuideClear = 2.1f;

    /// <summary>G121 EXIT (1200 x 1500 mm), Rb-19 DO NOT ENTER at a freeway ramp (900 mm), Rb-20 (600 x 1200 mm): OTM Books 8 and 5 (#2488).</summary>
    public const float ExitWidth = 1.2f, ExitHeight = 1.5f, DoNotEnterSide = 0.9f, WrongWayWidth = 0.6f, WrongWayHeight = 1.2f;

    /// <summary>
    /// Ra-4 PEDESTRIAN X and Ra-5L/R PEDESTRIAN CROSSWALK: 600 x 750 mm; the Ra-4t STOP FOR PEDESTRIANS tab under them 450 x 600 mm
    /// (OTM Book 5, Dec 2021, s. 4.2 p. 41-42). The tab is mounted under the sign (s. 4.2), with no gap given: 25 mm here.
    /// </summary>
    public const float PxoWidth = 0.60f, PxoHeight = 0.75f, PxoTabWidth = 0.45f, PxoTabHeight = 0.60f, PxoTabGap = 0.025f;

    /// <summary>A crossover's flashers (Book 15 Types A-C): a black bar with two amber lamps under the tab, as wide as the sign.</summary>
    public const float BeaconHeight = 0.18f, BeaconGap = 0.05f;

    /// <summary>
    /// A crossover's sign assembly stands this far upstream of its crosswalk's near edge (Book 5 s. 4.2: within 2 m upstream) and
    /// this far out from the road's edge (s. 4.2: at most 4 m).
    /// </summary>
    public const float PxoUpstream = 1.0f, PxoOut = 0.6f;

    /// <summary>Ra-10 NO PASSING HERE TO CROSSING: 600 x 750 mm (Book 5 s. 4.2 p. 42), its upper fifth red (#2242).</summary>
    public const float NoPassingWidth = 0.60f, NoPassingHeight = 0.75f;

    /// <summary>The Ra-10 stands this far before the crossover's near edge (O.Reg. 402/15 s. 4(3): 30 m), m.</summary>
    public const float NoPassingBefore = 30f;

    /// <summary>
    /// A Level 1 crossover's overhead X (Wc-20, O.Reg. 402/15 s. 3(1) 4: about 40 cm high, 90 cm wide) and a Type B's overhead
    /// Ra-5 (600 x 750); their lower edge 4.5 m over the road's crown at least (s. 4), the beacons 0.3 m clear of the X's ends
    /// (s. 4(7)), 300 mm lamps.
    /// </summary>
    public const float OverheadXWidth = 0.90f, OverheadXHeight = 0.40f, OverheadClear = 4.6f, OverheadBeaconOff = 0.3f, OverheadLamp = 0.30f;

    /// <summary>Whether a kind is a crossover's sign assembly.</summary>
    public static bool IsPxo(OtmSignKind? kind) => kind is >= OtmSignKind.PxoX and <= OtmSignKind.PxoWalkLeftBeacons;

    /// <summary>Whether a crossover's assembly carries its flashers.</summary>
    public static bool HasBeacons(OtmSignKind? kind) => kind is >= OtmSignKind.PxoXBeacons and <= OtmSignKind.PxoWalkLeftBeacons;

    /// <summary>The crossover sign a <see cref="PxoVariant"/> puts on a side: Type A the Ra-4 both sides, B-D the Ra-5R/L.</summary>
    public static OtmSignKind PxoSign(byte pxoVariant, bool right)
    {
        bool level1 = PxoVariant.Type(pxoVariant) == PxoVariant.TypeA;
        var kind = level1 ? OtmSignKind.PxoX : right ? OtmSignKind.PxoWalkRight : OtmSignKind.PxoWalkLeft;
        return PxoVariant.HasBeacons(pxoVariant) ? kind + 3 : kind;
    }

    /// <summary>
    /// Hints a Swiss give-way sign spot carries in its variant's high bits while RoadGen builds an Ontario tile (#2223, from #2231's
    /// <c>RoadEndControl</c>): what <see cref="Translate"/> turns it into. The low bits keep its Swiss size; a Swiss tile never has them.
    /// </summary>
    public const byte HintMask = 0xF0, HintStop = 0x10, HintAllWay = 0x20, HintYield = 0x30, HintNoTurnOnRed = 0x40;

    /// <summary><paramref name="variant"/> with <paramref name="hint"/> in place of its hint bits.</summary>
    public static byte Hinted(byte variant, byte hint) => (byte)((variant & ~HintMask) | hint);

    /// <summary>A name blade's street (#2242): its index in <see cref="RoadTile.Names"/>, plus one, in its prop's flags above this bit.</summary>
    public const int NameShift = 4;

    /// <summary>A blade's flags naming <see cref="RoadTile.Names"/>[<paramref name="index"/>].</summary>
    public static PropFlags Named(PropFlags flags, int index) => (PropFlags)(((int)flags & ((1 << NameShift) - 1)) | ((index + 1) << NameShift));

    /// <summary>The index in <see cref="RoadTile.Names"/> a blade's flags give, null for none.</summary>
    public static int? NameIndex(PropFlags flags) => ((int)flags >> NameShift) is int n and > 0 ? n - 1 : null;

    /// <summary>The street a blade names in <paramref name="tile"/>, null for none.</summary>
    public static string? NameOf(RoadTile tile, RoadPointProp p) => NameIndex(p.Flags) is int i && i < tile.Names.Count ? tile.Names[i] : null;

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
            var k when IsPxo(k) => (PxoWidth, PxoHeight + PxoTabGap + PxoTabHeight + (HasBeacons(k) ? BeaconGap + BeaconHeight : 0)),
            OtmSignKind.PxoNoPassing => (NoPassingWidth, NoPassingHeight),
            OtmSignKind.StopHereOnRed => (StopHereWidth, StopHereHeight),
            OtmSignKind.ExitGore => (ExitWidth, ExitHeight),
            OtmSignKind.DoNotEnter => (DoNotEnterSide, DoNotEnterSide),
            OtmSignKind.WrongWay => (WrongWayWidth, WrongWayHeight),
            _ => (StopSide, StopSide),
        };
    }

    /// <summary>The overall height of a sign on its post: plate over the lower edge.</summary>
    public static float Height(byte variant) =>
        (KindOf(variant) == OtmSignKind.Guide400 ? GuideClear : LowerEdge) + Plate(variant).Height;

    /// <summary>
    /// The sign a Swiss junction sign becomes under <paramref name="set"/> (#2223): the minor road's "Kein Vortritt" what its
    /// hint says (#2231's control: STOP, STOP with ALL-WAY, YIELD, or a lit approach's NO RIGHT TURN ON RED), a STOP without
    /// one (most Ontario side streets stop); the main road's "Hauptstrasse" nothing (no Ontario equivalent: the main road is
    /// the one without signs). Null: no sign there. Every other sign is kept.
    /// </summary>
    public static (PointPropType Type, byte Variant)? Translate(PointPropType type, byte variant, SignSet set) =>
        set != SignSet.OntarioOtm ? (type, variant) : type switch
        {
            PointPropType.YieldSign => (PointPropType.OtmSign, (byte)((variant & HintMask) switch
            {
                HintAllWay => OtmSignKind.StopAllWay,
                HintYield => OtmSignKind.Yield,
                HintNoTurnOnRed => OtmSignKind.NoRightTurnOnRed,
                _ => OtmSignKind.Stop,
            })),
            PointPropType.MainRoadSign => null,
            _ => (type, variant),
        };

    /// <summary>The words on a sign's face, top line first (null: no words).</summary>
    public static string? Words(byte variant) => SpeedOf(variant) is int kmh ? $"MAXIMUM\n{kmh}" : KindOf(variant) switch
    {
        OtmSignKind.Stop or OtmSignKind.StopAllWay => "STOP",
        OtmSignKind.NoRightTurnOnRed => "NO\nRIGHT TURN\nON RED",
        OtmSignKind.PxoNoPassing => "NO\nPASSING\nHERE TO\nCROSSING",
        OtmSignKind.OneWayRight or OtmSignKind.OneWayLeft => "ONE WAY",
        OtmSignKind.StopHereOnRed => "STOP\nHERE\nON RED",
        OtmSignKind.ExitGore => "EXIT",
        OtmSignKind.WrongWay => "WRONG\nWAY",
        _ => null,
    };
}

/// <summary>
/// The pieces of Ontario street furniture a <see cref="PointPropType.StreetFurniture"/> prop's variant names (#2242), the game's
/// <c>OntarioPiece</c> values; <see cref="Wired"/> marks a wooden pole the overhead lines reach from the one before it.
/// </summary>
public static class StreetPieces
{
    public const byte WoodPole = 0, WoodPoleLight = 1, LightSingle = 2, LightTwin = 3, Hydrant = 4, Bollard = 5, BusStopPole = 6;
    public const byte Wired = 0x80, PieceMask = 0x7F;

    public static byte Piece(byte variant) => (byte)(variant & PieceMask);
    public static bool IsWoodPole(byte variant) => Piece(variant) is WoodPole or WoodPoleLight;
    public static bool IsWired(byte variant) => (variant & Wired) != 0;
}
