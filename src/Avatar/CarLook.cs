using Godot;

namespace UnitSport.Avatar;

/// <summary>How finely a realistic car body is sampled (#310): the same surfaces, fewer points.</summary>
public enum CarDetail
{
    /// <summary>Realistic+ up close: about 20,000 triangles with the cabin.</summary>
    Full,
    /// <summary>Realistic−: about 6,000.</summary>
    Medium,
    /// <summary>A traffic car from 25 m on in Realistic+: closed, no cabin, no shut lines (<see cref="CarMeshBuilder.Distant"/>).</summary>
    Distant,
    /// <summary>The same in Realistic−.</summary>
    DistantLight,
}

internal enum LampKind { Box, PopUp, Slant, Almond }
internal enum TailKind { Box, FourRound, TwoRound, FullWidth, Tall }
internal enum RimKind { FiveSpoke, SixSpoke, EightSpoke, TwinSpoke, Mesh }

/// <summary>
/// What a realistic body adds to a <see cref="CarBody"/>'s catalogue dimensions (#310): how the panels between those
/// dimensions curve and what the face and the tail look like, per model. Never a length, width, height, axle, seat
/// or door of its own: those are the catalogue's. Heights are shares of the car's height, lengths along the car shares of its half
/// length, everything else metres.
/// </summary>
internal sealed record CarLook
{
    // ---- the side view ----
    /// <summary>The bonnet's front edge, and how early the bonnet drops to it (1 straight, more: flat, then down).</summary>
    public float Nose { get; init; } = 0.49f;
    public float BonnetArc { get; init; } = 1.7f;
    /// <summary>The tail's top edge.</summary>
    public float Tail { get; init; } = 0.66f;
    /// <summary>The rear glass as drawn: its top and foot (the cabin still ends where the catalogue says).</summary>
    public float RearTop { get; init; } = -0.22f;
    public float RearFoot { get; init; } = -0.50f;
    /// <summary>How much the roof sinks from its peak to the windscreen's top and to the rear glass's.</summary>
    public float RoofFront { get; init; } = 0.028f;
    public float RoofRear { get; init; } = 0.035f;
    /// <summary>How far the windscreen and the rear glass bow out between foot and top.</summary>
    public float ScreenBow { get; init; } = 0.02f;
    public float RearBow { get; init; } = 0.02f;

    // ---- from above and from the front ----
    /// <summary>The ends' rounding: its length, and how square it is (2 round, 4 a box).</summary>
    public float NoseRound { get; init; } = 0.42f;
    public float NoseSquare { get; init; } = 3f;
    public float TailRound { get; init; } = 0.32f;
    public float TailSquare { get; init; } = 3.4f;
    /// <summary>How much narrower each side is at the nose and the tail.</summary>
    public float NoseTaper { get; init; } = 0.05f;
    public float TailTaper { get; init; } = 0.045f;
    /// <summary>How far each side leans in from the belt to the roof.</summary>
    public float Lean { get; init; } = 0.15f;
    /// <summary>Between the arches the side draws in by this: blistered wings.</summary>
    public float Waist { get; init; } = 0.012f;
    /// <summary>The wings stand this much over the bonnet's middle at the front axle.</summary>
    public float Wings { get; init; } = 0.0f;
    public float BonnetCrown { get; init; } = 0.045f;
    /// <summary>The line pressed along the side: its height (share of the side), and depth.</summary>
    public float Crease { get; init; } = 0.72f;
    public float CreaseDepth { get; init; } = 0.008f;
    /// <summary>How far the face and the tail lean back over the bumpers.</summary>
    public float NoseRake { get; init; } = 0.07f;
    public float TailRake { get; init; } = 0.05f;
    /// <summary>The bumpers' upper edges, and how far they stand out.</summary>
    public float FrontBumper { get; init; } = 0.50f;
    public float RearBumper { get; init; } = 0.52f;
    public float BumperOut { get; init; } = 0.025f;

    // ---- the face ----
    public LampKind Lamps { get; init; } = LampKind.Box;
    /// <summary>The headlamps across the face, from here to here off the middle; past the corner they run on along the wing.</summary>
    public float LampFrom { get; init; } = 0.42f;
    public float LampTo { get; init; } = 0.72f;
    /// <summary>How far the lamp runs back along the wing past the corner, 0 for a lamp that ends on the face.</summary>
    public float LampWrap { get; init; }
    /// <summary>The lamp's height (m); a <see cref="LampKind.Slant"/>'s or <see cref="LampKind.Almond"/>'s narrows inward.</summary>
    public float LampHeight { get; init; } = 0.12f;
    /// <summary>The grille between the lamps, half its width (0 none), and the mouth in the bumper: half width, bottom, top.</summary>
    public float Grille { get; init; } = 0.38f;
    public float Mouth { get; init; } = 0.42f;
    public float MouthFrom { get; init; } = 0.24f;
    public float MouthTo { get; init; } = 0.36f;
    /// <summary>Round fog lamps in the bumper, this far off the middle (0 none).</summary>
    public float Fogs { get; init; } = 0.6f;

    // ---- the tail ----
    public TailKind Tails { get; init; } = TailKind.Box;
    public float TailFrom { get; init; } = 0.38f;
    public float TailTo { get; init; } = 0.74f;
    public float TailWrap { get; init; }
    public float TailHeight { get; init; } = 0.13f;
    /// <summary>How far under the tail's top edge the lamps start.</summary>
    public float TailDown { get; init; } = 0.07f;
    /// <summary>The plate sits between the lamps (true) or in the bumper.</summary>
    public bool PlateHigh { get; init; } = true;
    public int Pipes { get; init; } = 1;

    // ---- wheels and trim ----
    public RimKind Rims { get; init; } = RimKind.FiveSpoke;
    /// <summary>The tyre's sidewall.</summary>
    public float Sidewall { get; init; } = 0.105f;
    /// <summary>A dark strip along the side, at the bumpers' height.</summary>
    public bool RubStrip { get; init; }
    /// <summary>The door windows' frames in black (a frameless coupé's seals) or in the paint.</summary>
    public bool DarkFrames { get; init; } = true;
    /// <summary>Two flat vents in the bonnet, instead of the catalogue's raised scoop, between these shares of the way from its edge to the middle.</summary>
    public bool Vents { get; init; }
    public float VentFrom { get; init; } = 0.38f;
    public float VentTo { get; init; } = 0.8f;
    /// <summary>How round a pop-up lamp's lid is: 0 a rectangle, 1 an ellipse.</summary>
    public float LidRound { get; init; } = 0.12f;
    /// <summary>The panel between full-width tail lamps is smoked, not red.</summary>
    public bool Smoked { get; init; }

    private static readonly CarLook Coupe = new();
    private static readonly CarLook Hatch = Coupe with { RearTop = -0.42f, RearFoot = -0.86f, Tail = 0.64f, TailRound = 0.26f, TailRake = 0.03f };
    private static readonly CarLook Fast = Coupe with
    {
        Nose = 0.46f, RearTop = -0.30f, RearFoot = -0.80f, RearBow = 0.045f, Tail = 0.66f, NoseRound = 0.55f, NoseSquare = 2.6f, TailRound = 0.42f,
        TailSquare = 2.8f, Lean = 0.17f, Lamps = LampKind.PopUp, Grille = 0f, Mouth = 0.45f, Sidewall = 0.095f, LidRound = 0.35f,
    };
    private static readonly CarLook Saloon = Coupe with
    {
        Nose = 0.51f, RearTop = -0.36f, RearFoot = -0.64f, Tail = 0.70f, DarkFrames = false, Lean = 0.14f, Lamps = LampKind.Slant, LampFrom = 0.40f, LampTo = 0.78f, LampWrap = 0.12f,
        Grille = 0.34f, Mouth = 0.5f, MouthFrom = 0.23f, MouthTo = 0.42f, Rims = RimKind.SixSpoke, TailWrap = 0.1f, TailTo = 0.8f,
    };
    private static readonly CarLook Open = Coupe with
    {
        Nose = 0.47f, Tail = 0.63f, NoseRound = 0.55f, NoseSquare = 2.5f, TailRound = 0.45f, TailSquare = 2.5f, Lean = 0.11f, Grille = 0f, Mouth = 0.34f, MouthFrom = 0.27f, MouthTo = 0.40f,
        TailFrom = 0.44f, TailTo = 0.72f, Fogs = 0f, RearTop = -0.18f, RearFoot = -0.30f, CreaseDepth = 0.003f,
    };
    private static readonly CarLook Mid = Coupe with
    {
        Nose = 0.45f, Tail = 0.69f, RearTop = -0.32f, RearFoot = -0.56f, NoseRound = 0.55f, NoseSquare = 2.7f, Lean = 0.19f, Lamps = LampKind.PopUp, Grille = 0f, Tails = TailKind.FullWidth, TailFrom = 0f, TailTo = 0.78f,
        TailHeight = 0.12f, PlateHigh = false, Sidewall = 0.095f, Pipes = 2,
    };
    private static readonly CarLook Tall = Coupe with
    {
        Nose = 0.50f, BonnetArc = 1.25f, Tail = 0.62f, RearTop = -0.72f, RearFoot = -0.93f, RearBow = 0.03f, NoseRound = 0.55f, NoseSquare = 2.5f, TailRound = 0.3f, Lean = 0.13f, NoseRake = 0.12f,
        Lamps = LampKind.Almond, LampFrom = 0.42f, LampTo = 0.8f, LampWrap = 0.12f, LampHeight = 0.17f, Grille = 0.2f, Mouth = 0.5f, MouthFrom = 0.22f, MouthTo = 0.38f, Tails = TailKind.Tall, TailFrom = 0.56f,
        TailTo = 0.8f, TailWrap = 0.1f, TailHeight = 0.34f, TailDown = 0.05f, CreaseDepth = 0.006f, DarkFrames = false, Rims = RimKind.EightSpoke, RoofFront = 0.05f, RoofRear = 0.05f, FrontBumper = 0.52f,
    };
    private static readonly CarLook Lift = Tall with
    {
        Nose = 0.47f, Tail = 0.72f, RearTop = -0.40f, RearFoot = -0.92f, ScreenBow = 0.045f, RearBow = 0.05f, Tails = TailKind.Box, TailFrom = 0.5f, TailHeight = 0.2f, TailDown = 0.06f, TailWrap = 0.14f, LampHeight = 0.18f,
        Mouth = 0.48f, RoofFront = 0.05f, RoofRear = 0.06f,
    };

    /// <summary>By <see cref="CarBody.Model"/>, the catalogue's label. A car not listed looks like its <see cref="BodyShape"/>.</summary>
    private static readonly Dictionary<string, CarLook> Models = new()
    {
        ["AE86 hatch"] = Hatch with { Nose = 0.47f, NoseSquare = 4f, NoseRound = 0.3f, RubStrip = true, Grille = 0f, Mouth = 0.5f, Fogs = 0f, Rims = RimKind.EightSpoke, TailWrap = 0.08f, TailTo = 0.72f, Lamps = LampKind.PopUp, BumperOut = 0.035f },
        ["AE86 coupe"] = Coupe with { Nose = 0.47f, NoseSquare = 4f, NoseRound = 0.3f, RubStrip = true, Grille = 0f, Mouth = 0.5f, Fogs = 0f, Rims = RimKind.EightSpoke, TailWrap = 0.08f, TailTo = 0.72f, Lamps = LampKind.PopUp, BumperOut = 0.035f },
        ["AE85 Levin"] = Coupe with { Nose = 0.47f, NoseSquare = 4f, NoseRound = 0.3f, RubStrip = true, Grille = 0f, Mouth = 0.5f, Fogs = 0f, TailWrap = 0.08f, TailTo = 0.72f, Lamps = LampKind.PopUp, BumperOut = 0.035f },
        ["FD3S"] = Fast with { Nose = 0.44f, NoseSquare = 2.3f, NoseRound = 0.7f, TailRound = 0.55f, TailSquare = 2.4f, Waist = 0.035f, Wings = 0.035f, CreaseDepth = 0f, BumperOut = 0.008f, Mouth = 0.36f, MouthFrom = 0.23f, MouthTo = 0.37f, Fogs = 0.58f, Tails = TailKind.FullWidth, TailFrom = 0f, TailHeight = 0.12f, PlateHigh = false, TailDown = 0.06f, LidRound = 0.7f, Smoked = true },
        ["FC3S"] = Fast with { NoseSquare = 3.2f, NoseRound = 0.42f, Waist = 0.02f, TailFrom = 0.36f, TailTo = 0.78f, TailWrap = 0.06f, Rims = RimKind.Mesh, Crease = 0.6f },
        ["RPS13 180SX"] = Fast with { NoseSquare = 2.8f, TailFrom = 0.34f, TailTo = 0.78f, TailWrap = 0.1f, PlateHigh = true },
        ["PS13 Sileighty"] = Fast with { NoseSquare = 2.8f, Lamps = LampKind.Slant, LampFrom = 0.36f, LampTo = 0.76f, LampHeight = 0.10f, LampWrap = 0.08f, Grille = 0.28f, TailFrom = 0.34f, TailTo = 0.78f, TailWrap = 0.1f, Rims = RimKind.TwinSpoke },
        ["S13 Silvia"] = Coupe with { Nose = 0.47f, NoseSquare = 3f, Lamps = LampKind.PopUp, Grille = 0f, TailFrom = 0.32f, TailTo = 0.78f, TailWrap = 0.08f },
        ["JZA80 Supra"] = Fast with { Nose = 0.47f, NoseSquare = 2.5f, Lamps = LampKind.Slant, LampFrom = 0.44f, LampTo = 0.8f, LampWrap = 0.16f, LampHeight = 0.13f, Grille = 0f, Mouth = 0.5f, MouthTo = 0.42f, Tails = TailKind.FourRound, TailFrom = 0.36f, TailTo = 0.8f, TailHeight = 0.13f, Waist = 0.03f, Wings = 0.02f, CreaseDepth = 0f, PlateHigh = true },
        ["BNR32"] = Coupe with { Nose = 0.52f, NoseSquare = 3.3f, Grille = 0.4f, LampFrom = 0.44f, LampTo = 0.76f, LampHeight = 0.10f, Mouth = 0.5f, MouthTo = 0.42f, Tails = TailKind.FourRound, TailFrom = 0.34f, TailTo = 0.78f, TailHeight = 0.17f, Waist = 0.03f, PlateHigh = true, Sidewall = 0.09f, Tail = 0.70f },
        ["BNR34"] = Coupe with { Nose = 0.54f, NoseSquare = 3.6f, NoseRound = 0.36f, Lamps = LampKind.Slant, Grille = 0.34f, LampFrom = 0.4f, LampTo = 0.8f, LampWrap = 0.08f, LampHeight = 0.13f, Mouth = 0.58f, MouthFrom = 0.22f, MouthTo = 0.44f, Fogs = 0f, Tails = TailKind.FourRound, TailFrom = 0.36f, TailTo = 0.8f, TailHeight = 0.17f, Waist = 0.035f, Sidewall = 0.085f, Tail = 0.72f, Pipes = 1, Rims = RimKind.SixSpoke, Vents = true },
        ["ER34 Skyline"] = Coupe with { Nose = 0.54f, NoseSquare = 3.6f, NoseRound = 0.36f, Lamps = LampKind.Slant, Grille = 0.34f, LampFrom = 0.4f, LampTo = 0.78f, LampWrap = 0.08f, LampHeight = 0.13f, Mouth = 0.5f, Tails = TailKind.FourRound, TailFrom = 0.36f, TailTo = 0.78f, TailHeight = 0.17f, Tail = 0.71f },
        ["DC2 Type R"] = Coupe with { Nose = 0.47f, NoseSquare = 2.6f, NoseRound = 0.5f, Lamps = LampKind.Box, LampFrom = 0.38f, LampTo = 0.66f, LampHeight = 0.10f, Grille = 0f, Mouth = 0.46f, TailFrom = 0.3f, TailTo = 0.78f, TailWrap = 0.1f, RearTop = -0.32f, RearFoot = -0.72f },
        ["Z33"] = Coupe with { Nose = 0.50f, NoseSquare = 2.5f, NoseRound = 0.55f, Lamps = LampKind.Slant, LampFrom = 0.5f, LampTo = 0.82f, LampWrap = 0.22f, LampHeight = 0.16f, Grille = 0f, Mouth = 0.4f, MouthFrom = 0.24f, MouthTo = 0.48f, Fogs = 0f, FrontBumper = 0.56f, RearTop = -0.28f, RearFoot = -0.74f, RearBow = 0.04f, TailFrom = 0.52f, TailTo = 0.84f, TailWrap = 0.14f, TailHeight = 0.15f, Waist = 0.04f, Wings = 0.03f, CreaseDepth = 0f, Sidewall = 0.085f, Pipes = 2, PlateHigh = true },
        ["ZN6"] = Coupe with { Nose = 0.50f, NoseSquare = 2.5f, NoseRound = 0.55f, Lamps = LampKind.Slant, LampFrom = 0.48f, LampTo = 0.8f, LampWrap = 0.2f, LampHeight = 0.14f, Grille = 0f, Mouth = 0.5f, MouthFrom = 0.22f, MouthTo = 0.42f, RearTop = -0.26f, RearFoot = -0.68f, RearBow = 0.035f, TailFrom = 0.5f, TailTo = 0.82f, TailWrap = 0.12f, TailHeight = 0.15f, Waist = 0.03f, Wings = 0.03f, Sidewall = 0.09f, Pipes = 2, Rims = RimKind.TwinSpoke },
        ["EG6 hatch"] = Hatch with { Nose = 0.49f, NoseSquare = 2.6f, NoseRound = 0.48f, LampFrom = 0.42f, LampTo = 0.74f, LampWrap = 0.05f, LampHeight = 0.12f, Grille = 0f, TailWrap = 0.1f, TailFrom = 0.46f, TailTo = 0.78f, TailHeight = 0.2f, RearFoot = -0.88f },
        ["EK9 Type R"] = Hatch with { Nose = 0.50f, NoseSquare = 2.7f, NoseRound = 0.45f, Lamps = LampKind.Slant, LampFrom = 0.38f, LampTo = 0.76f, LampWrap = 0.1f, LampHeight = 0.13f, Grille = 0.32f, Tails = TailKind.Tall, TailWrap = 0.08f, TailFrom = 0.55f, TailTo = 0.78f, TailHeight = 0.26f, RearFoot = -0.9f },
        ["GC8 rally saloon"] = Saloon with { LampHeight = 0.13f, Fogs = 0.52f, Rims = RimKind.FiveSpoke, NoseSquare = 2.8f, Waist = 0.02f },
        ["CE9A Evo III"] = Saloon with { NoseSquare = 3.2f, LampHeight = 0.12f, Mouth = 0.56f, Fogs = 0f, Vents = true },
        ["CN9A Evo IV"] = Saloon with { LampFrom = 0.36f, LampHeight = 0.13f, Fogs = 0.55f, Mouth = 0.4f, Vents = true, TailFrom = 0.45f, TailHeight = 0.18f },
        ["CT9A Evo VII"] = Saloon with { NoseSquare = 3f, LampFrom = 0.38f, LampHeight = 0.16f, LampWrap = 0.16f, Mouth = 0.52f, MouthTo = 0.45f, Fogs = 0f, Vents = true, VentFrom = 0.52f, VentTo = 0.93f, TailFrom = 0.48f, TailHeight = 0.2f, Waist = 0.03f, Sidewall = 0.085f, Crease = 0.8f },
        ["NA1 NSX"] = Mid with { Nose = 0.49f, BonnetArc = 2.3f, NoseSquare = 2.8f, NoseRound = 0.6f, RearTop = -0.30f, RearFoot = -0.62f, Rims = RimKind.FiveSpoke, Waist = 0.015f, Mouth = 0.4f },
        ["SW20 MR2"] = Mid with { Nose = 0.47f, BonnetArc = 2f, TailFrom = 0.3f, Tails = TailKind.Box, TailTo = 0.76f, TailHeight = 0.13f, PlateHigh = true },
        ["ZZW30 MR-S"] = Open with { NoseRound = 0.5f, Lamps = LampKind.Almond, LampFrom = 0.46f, LampTo = 0.76f, LampWrap = 0.16f, LampHeight = 0.17f, Tails = TailKind.Tall, TailFrom = 0.54f, TailTo = 0.74f, TailWrap = 0.06f, TailHeight = 0.2f },
        ["NA6CE Roadster"] = Open with { Lamps = LampKind.PopUp, LidRound = 0.3f, Rims = RimKind.EightSpoke, TailHeight = 0.14f, TailWrap = 0.05f },
        ["NB8C Roadster"] = Open with { Lamps = LampKind.Almond, LampFrom = 0.46f, LampTo = 0.74f, LampWrap = 0.1f, LampHeight = 0.13f, TailHeight = 0.15f, TailWrap = 0.08f },
        ["XP90 Yaris"] = Tall,
        ["XW20 Prius"] = Lift,
        ["XW30 Prius"] = Lift with { LampHeight = 0.19f, LampWrap = 0.16f, Crease = 0.66f, CreaseDepth = 0.012f, NoseSquare = 2.7f, Mouth = 0.55f, Rims = RimKind.FiveSpoke },
    };

    public static CarLook For(CarBody b)
    {
        if (!Models.TryGetValue(b.Model, out var look))
            look = b.Shape switch
            {
                BodyShape.Hatchback => Hatch,
                BodyShape.Fastback => Fast,
                BodyShape.Sedan => Saloon,
                BodyShape.Roadster => Open,
                BodyShape.Midship => Mid,
                BodyShape.TallHatch => Tall,
                BodyShape.Liftback => Lift,
                _ => Coupe,
            };
        // whether the lamps pop up is the catalogue's
        return b.PopUps ? look with { Lamps = LampKind.PopUp, Grille = 0f } : look.Lamps == LampKind.PopUp ? look with { Lamps = LampKind.Slant } : look;
    }

    internal static bool Has(string model) => Models.ContainsKey(model);
}
