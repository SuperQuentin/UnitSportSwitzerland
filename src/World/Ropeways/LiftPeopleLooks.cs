using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Interiors.Patrons;
using UnitSport.Items;
using J = UnitSport.Avatar.HumanMeshBuilder.Joint;

namespace UnitSport.World.Ropeways;

/// <summary>
/// What the people of a lift look like (#3383): skiers in jacket, trousers, helmet and gloves, walkers in summer
/// (<see cref="StreetPeople"/>), and the attendants in the lift's red. Clothes are the catalogue's in a crowd's colours.
/// </summary>
public static class LiftPeopleLooks
{
    public const int Skiers = 12, Walkers = 8, Staff = 4;
    /// <summary>First the skiers, then the walkers, then the attendants: two for the snow, two for summer.</summary>
    public const int FirstWalker = Skiers, FirstStaff = Skiers + Walkers, Count = FirstStaff + Staff;

    private static readonly Color[] Jackets =
    [
        new("c8342c"), new("1f4f8f"), new("e8a020"), new("2f7d5b"), new("26282e"), new("d9dcdf"),
        new("7a2f5a"), new("1f8aa0"), new("e06a2a"), new("4a4f8a"), new("6f8a3a"), new("b0304a"),
    ];
    private static readonly Color[] Trousers = [new("1b1d22"), new("2b2f38"), new("d6d6d2"), new("23304a"), new("5a5f66"), new("3c2f2a")];
    private static readonly Color[] Helmets = [new("1d1f24"), new("e4e4e0"), new("2a4a78"), new("a83028"), new("4a4d52")];
    private static readonly Color[] Glasses = [new("d8782a"), new("2a6fb0"), new("33373f"), new("c8a23a"), new("6a4a9a")];
    /// <summary>The walkers' tops: none near a skin's colour (<see cref="Appearance"/>), which from afar would look like none at all.</summary>
    private static readonly Color[] Tops =
        [new("2f6fa8"), new("3f7d4e"), new("a8283a"), new("26324f"), new("1f8a94"), new("6a4a8c"), new("4a5560"), new("7fa83a")];
    private static readonly Color[] Caps = [new("26324f"), new("e4e4de"), new("3d6b4a")], SunHats = [new("d9cba4"), new("c9c4b4")];
    private static readonly Color StaffRed = new("b3231f"), StaffDark = new("22252c");

    private static readonly StreetPerson?[] Made = new StreetPerson?[Count];

    /// <summary>One look, as the style in use draws it.</summary>
    public static StreetPerson Person(int look)
    {
        if (Made[look] is { } had && had.Detail == HumanMeshBuilder.FigureDetail) return had;
        var made = look < FirstWalker ? Skier(look) : look < FirstStaff ? Walker(look - FirstWalker) : Attendant(look - FirstStaff);
        Made[look] = made;
        return made;
    }

    private static StreetPerson Skier(int i)
    {
        var street = StreetPeople.Adult(i * 3 + 2);
        Color top = Jackets[i % Jackets.Length], bottom = Trousers[i * 5 % Trousers.Length];
        // (no shoes of their own: the boot is the ski's, the trousers go over it)
        var person = street.Look.Palette.Appearance;
        var palette = street.Look.Palette.With(person with { HairColour = person.HairColour is 7 or 8 ? person.HairColour : i * 5 % 4 }) with
        {
            SkiBoots = true, GloveTint = i % 4 == 2 ? top : Trousers[i % 2], Goggles = Glasses[i % Glasses.Length],
            Jersey = top, Shorts = bottom, Shoes = StaffDark, TopTint = top, BottomTint = bottom, HatTint = null, SkiHelmet = Helmets[i * 3 % Helmets.Length], Outfit = Outfit.Of([ItemId.TazJacket, ItemId.CargoPants, ItemId.AlpineGloves]),
        };
        return new StreetPerson(new FigureLook(palette) { Finest = HumanMeshBuilder.RealLight, Age = street.Look.Age }.InStyle(), street.Scale, 1f, false);
    }

    private static StreetPerson Walker(int i)
    {
        var street = StreetPeople.Adult(i * 5 + 1);
        var p = street.Look.Palette;
        var hair = p.Appearance.Hair is HairStyle.Mohawk or HairStyle.Spiky or HairStyle.PunkBeehive ? HairStyle.Shaggy
            : p.Appearance.Hair is HairStyle.Long or HairStyle.BluntBangs ? HairStyle.Ponytail : p.Appearance.Hair;
        int colour = p.Appearance.HairColour is 7 or 8 ? p.Appearance.HairColour : i * 3 % 4;
        // out in the sun: three caps, two sun hats, three heads bare
        bool sun = i % 4 == 2;
        p = p with
        {
            Appearance = p.Appearance with { Hair = hair, HairColour = colour }, Jersey = Tops[i % Tops.Length], TopTint = Tops[i % Tops.Length],
            Cap = i % 3 == 1 && !sun ? Caps[i / 3 % Caps.Length] : null, SunHat = sun ? SunHats[i / 4 % SunHats.Length] : null,
            Outfit = p.Outfit.With(WearSlot.Head, 0),
        };
        // no pack: a chair's back would go through it
        return street with { Look = street.Look with { Palette = p, Bag = default } };
    }

    /// <summary>An attendant of no company's: red over dark, gloves and a helmet in the snow, dark glasses and a cap in summer.</summary>
    private static StreetPerson Attendant(int i)
    {
        bool snow = i < 2, broad = i % 2 == 0;
        var a = Appearance.ForSeed(i * 37 + 9) with
        {
            Build = broad ? BodyBuild.Broad : BodyBuild.Slim, HairColour = 1 + i % 3, Hair = broad ? HairStyle.Short : HairStyle.Ponytail,
        };
        ItemId[] items = snow
            ? [ItemId.TazJacket, ItemId.CargoPants, ItemId.CombatBoots, ItemId.AlpineGloves]
            : [ItemId.BlackShades, ItemId.NavyPolo, ItemId.CargoPants, ItemId.CombatBoots];
        var palette = (HumanPalette.Default with
        {
            Jersey = StaffRed, Shorts = StaffDark, Shoes = new Color("1a1a1a"), TopTint = StaffRed, BottomTint = StaffDark, GloveTint = StaffDark, SkiHelmet = snow ? StaffDark : null, Cap = snow ? null : StaffDark, Outfit = Outfit.Of(items),
        }).With(a);
        return new StreetPerson(new FigureLook(palette) { Finest = HumanMeshBuilder.RealLight }.InStyle(), broad ? 1.02f : 0.97f, 1f, false);
    }

    /// <summary>
    /// An attendant at the loading place, the eyes on who comes: hands before the belt, and as <paramref name="wave"/> goes to 1 an arm out that shows
    /// where to stand.
    /// </summary>
    public static void PoseAttendant(SkinnedFigure f, Vector3[] j, float wave, double t, int who)
    {
        PatronPoser.Standing.CopyTo(j, 0);
        float s = who % 97 / 97f;
        var hip = j[(int)J.Hip];
        var rest = hip + new Vector3(-0.045f, 0.10f, 0.21f);
        var shown = j[(int)J.ShoulderL] + new Vector3(-0.24f, -0.20f + 0.03f * MathF.Sin((float)t * 5f), 0.38f);
        PatronPoser.Arm(j, true, rest.Lerp(shown, wave));
        PatronPoser.Arm(j, false, hip + new Vector3(0.05f, 0.09f, 0.23f));
        PatronPoser.Head(j, 0.04f, 0.05f * MathF.Sin((float)t * 0.5f + s * 9));
        HumanMeshBuilder.PoseJoints(f, j);
    }

    // ---- skins and still poses, each made once and kept -------------------------------------------------------------

    /// <summary>
    /// The still poses of who is far off: standing, four moments of the way, on a chair with the bar up and down, and on a drag lift with the stem to
    /// the right, to the left, and to the left of who is alone on it.
    /// </summary>
    public const int Stand = 0, Way = 1, Ways = 4, Sit = 5, SitBar = 6, DragRight = 7, DragLeft = 8, DragAlone = 9,
        Boots = 10, BootsWay = 11, Bench = 15, Poses = 16;

    /// <summary>The fists a look has: its own (round its poles, or none), open ones, on a chair's bar, and round a drag lift's stem.</summary>
    public const int Own = 0, Open = 1, OnBar = 2, OnStemRight = 3, OnStemLeft = 4, Fists = 5;

    private static readonly FigureSkin?[] Skins = new FigureSkin?[Count * Fists * 2];
    private static readonly System.Threading.Tasks.Task<FigureSkin>?[] Making = new System.Threading.Tasks.Task<FigureSkin>?[Count * Fists * 2];
    private static readonly ArrayMesh?[] Stills = new ArrayMesh?[Count * Poses];
    private static readonly SkierGear[] StillGear = new SkierGear[Poses];
    private static SkinnedFigure? _model;
    private static int _detail = -1;

    /// <summary>Forgets what was built for another style; true when it did.</summary>
    public static bool Restyled()
    {
        if (_detail == HumanMeshBuilder.FigureDetail) return false;
        _detail = HumanMeshBuilder.FigureDetail;
        Array.Clear(Skins);
        Array.Clear(Making);
        Array.Clear(Stills);
        return true;
    }

    /// <summary>For the checks: how many skins are there, and how many are being made, by the state of their work.</summary>
    public static string Status() =>
        $"{Skins.Count(s => s != null)} skins, {Stills.Count(s => s != null)} still poses, making [{string.Join(", ", Making.Where(m => m != null).GroupBy(m => m!.Status).Select(g => $"{g.Count()} {g.Key}"))}]";

    private static FigureLook LookOf(int look, bool far, int fist)
    {
        var l = Person(look).Look with
        {
            Grip = fist switch
            {
                OnBar => GripId.LapBar, OnStemRight => GripId.StemRight, OnStemLeft => GripId.StemLeft,
                Own when look < FirstWalker => GripId.SkiPoles, _ => GripId.None,
            },
        };
        return far && l.Real != HumanMeshBuilder.RealNone ? l with { Real = HumanMeshBuilder.RealFar } : l;
    }

    /// <summary>A look's skin, begun on a worker the first time it is asked for (6 to 9 ms each); null until it is there.</summary>
    public static FigureSkin? Skin(int look, bool far = false, int fist = Own)
    {
        if (fist == Open && look >= FirstWalker) fist = Own;
        int i = (look * Fists + fist) * 2 + (far && Person(look).Look.Real != HumanMeshBuilder.RealNone ? 1 : 0);
        if (Skins[i] is { } had) return had;
        if (Making[i] is not { } on)
        {
            var its = LookOf(look, far, fist);
            Making[i] = Airports.Ramp.AirRamp.AtOnce(() => HumanMeshBuilder.SkinApart(its));
            return null;
        }
        if (!on.IsCompleted) return null;
        Making[i] = null;
        // (one that failed is made here, where the error is seen)
        return Skins[i] = on.IsCompletedSuccessfully ? on.Result : HumanMeshBuilder.Skin(LookOf(look, far, fist));
    }

    /// <summary>A still pose, made now if <paramref name="mayMake"/> and its skin is there; null until then.</summary>
    public static ArrayMesh? Still(int look, int pose, ref bool mayMake)
    {
        int i = look * Poses + pose;
        if (Stills[i] is { } had) return had;
        if (!mayMake || Skin(look, far: true, FistOf(pose)) is not { } skin) return null;
        mayMake = false;
        _model ??= new SkinnedFigure();
        _model.Show(skin);
        float along = pose == Stand ? 0f : 1f, phase = pose == Stand ? 0f : (pose - Way + 0.5f) / Ways;
        if (pose == Bench) StillGear[pose] = PoseBench(_model, look, 0);
        else if (pose >= Boots) StillGear[pose] = HumanMeshBuilder.PoseBootStride(_model, pose == Boots ? 0f : LiftPeopleCrowd.Pace, pose == Boots ? 0f : (pose - BootsWay + 0.5f) / Ways);
        else if (pose >= Sit) StillGear[pose] = PoseRider(_model, look < FirstWalker, pose);
        else if (look < FirstWalker) StillGear[pose] = HumanMeshBuilder.PoseSkier(_model, along, phase);
        else if (look < FirstStaff) HumanMeshBuilder.PoseStride(_model, along * LiftPeopleCrowd.Pace, phase);
        else PoseAttendant(_model, _joints ??= new Vector3[PatronPoser.Standing.Length], 0f, 0, look);
        return Stills[i] = _model.Baked();
    }

    private static Vector3[]? _joints;

    /// <summary>From a rider to the stem of its drag lift, m to the right: between the two of a T-bar, and beside who is alone.</summary>
    private const float StemBeside = LiftBoarding.SeatPitch / 2, StemAlone = -0.35f;

    private static int FistOf(int pose) => pose switch { Sit or >= Boots => Open, SitBar => OnBar, DragRight => OnStemRight, DragLeft or DragAlone => OnStemLeft, _ => Own };

    private static SkierGear PoseRider(SkinnedFigure f, bool skis, int pose)
    {
        if (pose is Sit or SitBar) return PoseSeated(f, skis, pose == SitBar ? 1 : 0);
        return HumanMeshBuilder.PoseDragSkier(f, pose switch { DragRight => StemBeside, DragLeft => -StemBeside, _ => StemAlone }, 1, 0);
    }

    /// <summary>A chair's rider round the hip, the bar at <paramref name="reach"/> 0 up, 1 in the hands.</summary>
    public static SkierGear PoseSeated(SkinnedFigure f, bool skis, float reach)
    {
        if (skis) return HumanMeshBuilder.PoseChairSkier(f, reach);
        HumanMeshBuilder.PoseChairlift(f, reach);
        return default;
    }

    /// <summary>On a cabin's bench, round the hip, the hands on the thighs and the eyes now here, now there.</summary>
    public static SkierGear PoseBench(SkinnedFigure f, int who, double t)
    {
        var j = _joints ??= new Vector3[PatronPoser.Standing.Length];
        PatronPoser.SeatedJoints(BenchHip).CopyTo(j, 0);
        PatronPoser.Head(j, 0.04f, 0.25f * MathF.Sin((float)t * 0.35f + who * 1.7f));
        HumanMeshBuilder.PoseJoints(f, j);
        return HumanMeshBuilder.BootsOf(j);
    }

    /// <summary>The hip of who sits on a cabin's bench, over its floor, m.</summary>
    public const float BenchHip = CabinShape.BenchHeight + 0.1f;

    /// <summary>The still pose of a drag lift's rider whose stem is <paramref name="stem"/> m to the right.</summary>
    public static int DragPose(float stem) => stem > 0 ? DragRight : stem < -0.32f ? DragAlone : DragLeft;

    /// <summary>The still pose nearest to a moment of the way.</summary>
    public static int PoseAt(bool moves, float phase) => !moves ? Stand : Way + (int)((phase - MathF.Floor(phase)) * Ways) % Ways;

    /// <summary>The same for a skier who has the skis off.</summary>
    public static int BootsAt(bool moves, float phase) => !moves ? Boots : BootsWay + PoseAt(true, phase) - Way;

    /// <summary>The skis and poles of a skier's still pose, once it is made.</summary>
    public static SkierGear GearOf(int pose) => StillGear[pose];

    /// <summary>The people of a lift in the model viewer.</summary>
    [Showcase("Ropeways")]
    private static IEnumerable<(string, Func<Node3D>)> Showcase()
    {
        static Node3D Row(int first, int n, float spacing, Func<SkinnedFigure, int, SkierGear?> pose, bool boots = false)
        {
            var root = new Node3D();
            for (int i = 0; i < n; i++)
            {
                var who = Person(first + i);
                var f = new SkinnedFigure();
                var gear = default(SkierGear?);
                f.Show(who.Look with { Grip = first + i < FirstWalker ? GripId.SkiPoles : GripId.None });
                gear = pose(f, i);
                var one = ModelViewer.Shaded(f.Baked(), figure: true);
                f.Free();
                if (gear is { } g)
                    foreach (var (mesh, at) in new[] { (Foot(i), g.SkiL), (Foot(i), g.SkiR),
                        (SkiGearMeshes.Cuff(i % SkiGearMeshes.Colours), g.CuffL), (SkiGearMeshes.Cuff(i % SkiGearMeshes.Colours), g.CuffR),
                        (SkiGearMeshes.Pole(i % SkiGearMeshes.Colours), g.PoleL), (SkiGearMeshes.Pole(i % SkiGearMeshes.Colours), g.PoleR) }.Take(boots ? 4 : 6))
                    {
                        var thing = ModelViewer.Shaded(mesh);
                        thing.Transform = at;
                        one.AddChild(thing);
                    }
                one.Scale = Vector3.One * who.Scale;
                one.Position = new Vector3((i - (n - 1) / 2f) * spacing, 0f, 0f);
                root.AddChild(one);
            }
            return root;

            ArrayMesh Foot(int i) => boots ? SkiGearMeshes.Boot(i % SkiGearMeshes.Colours) : SkiGearMeshes.Ski(i % SkiGearMeshes.Colours);
        }
        yield return ("Lift - skiers waiting", () => Row(0, 6, 0.95f, (f, _) => HumanMeshBuilder.PoseSkier(f, 0f, 0f)));
        yield return ("Lift - skiers sliding along", () => Row(6, 6, 0.95f, (f, i) => HumanMeshBuilder.PoseSkier(f, 1f, i / 6f)));
        yield return ("Lift - one skier waiting", () => Row(1, 1, 1f, (f, _) => HumanMeshBuilder.PoseSkier(f, 0f, 0f)));
        yield return ("Lift - one skier sliding along", () => Row(2, 1, 1f, (f, _) => HumanMeshBuilder.PoseSkier(f, 1f, 0.25f)));
        yield return ("Lift - the largest skier, from two sides", () =>
        {
            var both = new Node3D();
            for (int side = 0; side < 2; side++)
            {
                var one = Row(0, 1, 1f, (f, _) => HumanMeshBuilder.PoseSkier(f, 0f, 0f));
                one.Position = new Vector3(side * 1.5f - 0.75f, 0f, 0f);
                one.Rotation = new Vector3(0f, side * Mathf.Pi / 2f, 0f);
                both.AddChild(one);
            }
            return both;
        });
        Node3D Riders(int first, int n, int pose)
        {
            var row = Row(first, n, 0.75f, (f, i) => Seat(f, i));
            // (on a chair they are posed round the hip)
            if (pose is Sit or SitBar) foreach (var one in row.GetChildren().OfType<Node3D>()) one.Position += Vector3.Up * 0.75f;
            return row;

            SkierGear? Seat(SkinnedFigure f, int i)
            {
                f.Show(LookOf(first + i, false, FistOf(pose)));
                var gear = PoseRider(f, first < FirstWalker, pose);
                return first < FirstWalker ? gear : null;
            }
        }
        yield return ("Lift - skiers on a chair, bar up", () => Riders(0, 4, Sit));
        yield return ("Lift - skiers on a chair, bar down", () => Riders(4, 4, SitBar));
        yield return ("Lift - walkers on a chair, bar down", () => Riders(FirstWalker, 4, SitBar));
        yield return ("Lift - on a drag lift, stem right", () => Riders(8, 1, DragRight));
        yield return ("Lift - on a drag lift, stem left", () => Riders(9, 1, DragLeft));
        yield return ("Lift - walkers", () => Row(FirstWalker, Walkers, 0.85f, (f, i) => { HumanMeshBuilder.PoseStride(f, i % 2 == 0 ? 0f : 1.2f, i / 8f); return null; }));
        yield return ("Lift - skiers on a cabin's bench", () =>
        {
            var row = Row(0, 4, 0.6f, (f, i) => { f.Show(LookOf(i, false, Open)); return PoseBench(f, i, i); }, boots: true);
            foreach (var one in row.GetChildren().OfType<Node3D>()) one.Position += Vector3.Up * BenchHip;
            return row;
        });
        yield return ("Lift - skiers in boots", () => Row(4, 4, 0.85f, (f, i) => { f.Show(LookOf(4 + i, false, Open)); return HumanMeshBuilder.PoseBootStride(f, i % 2 == 0 ? 0f : 1.2f, i / 4f); }, boots: true));
        yield return ("Lift - attendants", () => Row(FirstStaff, Staff, 1f, (f, i) => { PoseAttendant(f, new Vector3[PatronPoser.Standing.Length], i % 2, 1, i); return null; }));
    }
}
