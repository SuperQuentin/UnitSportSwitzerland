using Godot;
using UnitSport.Combat;
using UnitSport.Core;
using UnitSport.Items;

namespace UnitSport.Avatar;

// The figure's entries in the model viewer (--models, docs/notes/avatar/model-viewer.md): one per
// enum value or table row, so a new pose, emote, fight move, hair style or hat shows without
// touching this file.
public static partial class HumanMeshBuilder
{
    private static MeshInstance3D Figure(ArrayMesh mesh) => ModelViewer.Shaded(mesh, figure: true);

    // a fursuit's figure: with its own paint material (FursuitPaint, #2178)
    private static MeshInstance3D SuitFigure(Fursuit suit, int rider = 1, Headwear hat = Headwear.None)
    {
        var node = Figure(Build(HumanPalette.ForRider(rider) with { Fursuit = suit }, hat: hat));
        node.MaterialOverride = FursuitPaint.MaterialFor(suit);
        return node;
    }

    private static IEnumerable<(string, Func<Node3D>)> Each<T>(IEnumerable<T> values, Func<T, int, ArrayMesh> build) =>
        values.Select((v, i) => (v!.ToString()!, (Func<Node3D>)(() => Figure(build(v, i)))));

    [Showcase("Figures", "Pose")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcasePoses() =>
        Each(Enum.GetValues<HumanPose>(), (pose, i) => Build(HumanPalette.ForRider(i), pose));

    [Showcase("Figures", "Holding")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseArmPoses() =>
        Each(Enum.GetValues<ItemArmPose>().Where(arm => arm != ItemArmPose.None),
            (arm, i) => BuildPosed(HumanPalette.ForRider(i), HumanPose.Standing, arm, 1f));

    // the items with a place of their own in the open hand (ItemDefs.InHand), held: the close look the hand and object rules ask for
    [Showcase("Figures", "In hand")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseInHand() =>
        Enum.GetValues<ItemId>().Where(id => ItemDefs.InHand(id) != Transform3D.Identity).Select(id => (id.ToString(), (Func<Node3D>)(() =>
        {
            var figure = Skinned(HumanPalette.ForRider(3), f => PoseStride(f, 0f, 0f, ItemArmPose.Hold, 1f));
            var mounts = MountsForRig(ApplyArms(GaitWithDance(0f, 0f, null), ItemArmPose.Hold, 1f));
            figure.AddChild(new MeshInstance3D
            {
                Mesh = ItemDefs.HandMesh(id), MaterialOverride = ItemDefs.Material,
                Transform = new Transform3D(mounts.HandBasis, mounts.HandL + mounts.HandBasis * new Vector3(0f, -0.05f, -0.03f)) * ItemDefs.InHand(id),
            });
            return figure;
        })));

    // #1202: skinned figures (built once, posed by their bones on the GPU), to set beside the rebuilt ones
    [Showcase("Figures", "Skinned")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseSkinned()
    {
        var plain = HumanPalette.ForRider(2);
        HumanPalette Wearing(GarmentShape shape, int rider) =>
            Garments.All.First(g => g.Shape == shape) is var g ? HumanPalette.ForRider(rider) with { Outfit = Outfit.Empty.With(g.Slot, g.Code) } : plain;
        var kart = KartMeshBuilder.SeatFor(1.05f);
        yield return ("Walking", () => Skinned(plain, f => PoseStride(f, 1.6f, 0.3f)));
        yield return ("Sprinting", () => Skinned(plain, f => PoseStride(f, 7f, 0.2f)));
        yield return ("Dancing", () => Skinned(plain, f => PoseStride(f, 0f, 0f, dance: new DanceParams(Audio.Cd.MusicStyle.HipHop, 10, 0.55f, 0.3f, 1, 1f))));
        yield return ("Aiming", () => Skinned(plain, f => PoseStride(f, 1.6f, 0.7f, ItemArmPose.ShoulderAim, 1f)));
        yield return ("Driving", () => Skinned(plain, f => PoseDriver(f, kart, 1.2f, 0.5f, 0f)));
        yield return ("Swimming", () => Skinned(plain, f => PoseSwim(f, SwimStyle.Crawl, 0.3f)));
        yield return ("Wall climbing", () => Skinned(plain, f => PoseWallClimb(f, 0.05f, 0f)));
        yield return ("Climb-jump", () => Skinned(plain, f => PoseWallClimb(f, 0.3f, 1f)));
        yield return ("Lying behind a rifle", () =>
        {
            var figure = Skinned(plain, PoseProne);   // laid down as FootPlayer.PoseProne lays it
            figure.Transform = new Transform3D(new Basis(Vector3.Right, -Mathf.Pi / 2f), new Vector3(0f, 0.12f, 0.8f));
            return figure;
        });
        yield return ("Robe, running", () => Skinned(Wearing(GarmentShape.Robe, 4), f => PoseStride(f, 4.6f, 0.3f)));
        yield return ("Dress, seated", () => Skinned(Wearing(GarmentShape.Dress, 5), f => PoseDriver(f, kart, 0f, 0.3f, 0f)));
        yield return ("Ruffle, running", () => Skinned(Wearing(GarmentShape.RuffleMini, 6), f => PoseStride(f, 4.6f, 0.6f)));
    }

    private static Node3D Skinned(HumanPalette palette, Action<SkinnedFigure> pose)
    {
        var figure = new SkinnedFigure { MaterialOverride = FigureMaterial() };
        figure.Show(new FigureLook(palette));
        pose(figure);
        return figure;
    }

    [Showcase("Figures", "Build")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseBuilds() =>
        Each(Enum.GetValues<BodyBuild>(),
            (build, i) => Build(HumanPalette.ForRider(i).With(Appearance.Default with { Build = build })));

    // every garment of the wardrobe on a figure that keeps the rest plain, so a new look shows by itself (#716)
    [Showcase("Clothes")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseClothes() =>
        Garments.All.Select((g, i) => (g.Name, (Func<Node3D>)(() =>
            Figure(Build(HumanPalette.ForRider(i) with { Outfit = Outfit.Empty.With(g.Slot, g.Code) })))));

    [Showcase("Figures", "Hair")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseHair() =>
        Each(Enum.GetValues<HairStyle>(),
            (hair, i) => Build(HumanPalette.ForRider(i).With(Appearance.Default with { Hair = hair, HairColour = i })));

    [Showcase("Figures", "Hat")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseHats() =>
        Each(Enum.GetValues<Headwear>().Where(hat => hat != Headwear.None),
            (hat, i) => Build(HumanPalette.ForRider(i + 1), hat: hat));

    // the procedural faces (#657): bald, so nothing hides them
    [Showcase("Faces", "Preset")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseFaces() =>
        Enumerable.Range(0, Face.FaceGenome.PresetCount).Select(f => (Face.FaceGenome.PresetName(f), (Func<Node3D>)(() =>
            Figure(Build(HumanPalette.ForRider(f).With(Appearance.Default with { Face = f, Hair = HairStyle.None }))))));

    [Showcase("Faces", "Expression")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseExpressions() =>
        Enum.GetValues<Face.FaceExpression>().Select(e => (e.ToString(), (Func<Node3D>)(() =>
        {
            var node = Figure(Build(HumanPalette.ForRider(3).With(Appearance.Default with { Hair = HairStyle.None })));
            Face.FaceAnimator.Apply(node, Face.FaceExpressions.Of(e));
            return node;
        })));

    // #2556: the stage makeup preset with the stage expressions, then the same expressions on the small-eyed preset
    [Showcase("Faces", "Stage")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseStageFaces()
    {
        var stage = new[] { Face.FaceExpression.Neutral, Face.FaceExpression.Scream, Face.FaceExpression.Belt, Face.FaceExpression.Snarl };
        foreach (var e in stage)
            yield return ($"{Face.FaceGenome.PresetName(Face.FaceGenome.PresetCount - 1)} {e}", () =>
            {
                var node = Figure(Build(HumanPalette.ForRider(3).With(Appearance.Default with { Face = Face.FaceGenome.PresetCount - 1, Hair = HairStyle.None })));
                Face.FaceAnimator.Apply(node, Face.FaceExpressions.Of(e));
                return node;
            });
    }

    // the held faces' effects over the head (#2168): each face that has some, its effects at the head's mount;
    // then a few held over a wheel dance, as a player shows them
    [Showcase("Faces", "Head fx")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseHeadFx()
    {
        foreach (var e in Enum.GetValues<Face.FaceExpression>().Where(e => Face.HeldFaces.HeadFxOf(e) != Face.HeadFx.None))
            yield return ($"{e} ({Face.HeldFaces.HeadFxOf(e)})", () => WithHeadFx(
                Figure(Build(HumanPalette.ForRider(3).With(Appearance.Default with { Hair = HairStyle.None }))),
                e, MountsForPose(HumanPose.Standing).Head));
        foreach (var (e, emote, rider) in new[] { (Face.FaceExpression.InLove, 12, 1), (Face.FaceExpression.Angry, 16, 2), (Face.FaceExpression.Sleepy, 10, 5) })
        {
            var dance = new DanceParams(Audio.Cd.MusicStyle.Pop, EmoteMoves + emote, 0.25f, 0.25f, 0, 1f);
            yield return ($"{e} dancing {EmoteName(emote)}", () => WithHeadFx(
                Figure(BuildStride(HumanPalette.ForRider(rider), 0f, 0f, dance: dance)), e, MountsFor(0f, 0f, dance: dance).Head));
        }
    }

    private static Node3D WithHeadFx(MeshInstance3D figure, Face.FaceExpression e, Vector3 head)
    {
        Face.FaceAnimator.Apply(figure, Face.FaceExpressions.Of(e));
        var fx = new Face.HeadFxNode { Position = head };
        fx.Show(Face.HeldFaces.HeadFxOf(e));
        figure.AddChild(fx);
        return figure;
    }

    [Showcase("Faces", "Seeded")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseSeededFaces() =>
        Enumerable.Range(0, 8).Select(i => ($"seed {i}", (Func<Node3D>)(() =>
            Figure(BuildBody(BodyLook.Of(Appearance.ForSeed(i) with { Hair = HairStyle.None })
                with { Genome = Face.FaceGenome.ForSeed((uint)i * 7919u + 13u) })))));

    // #880: the aliens, the named presets dressed, dancing, waving, and their faces' moods
    private static HumanPalette Dressed(AlienLook alien, int rider) =>
        HumanPalette.ForRider(rider).With(alien.Looks) with { Outfit = alien.Outfit };

    [Showcase("Aliens")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseAliens()
    {
        for (int i = 0; i < Aliens.Crew.Length; i++)
        {
            var alien = Aliens.Crew[i];
            int rider = i;
            yield return (alien.Name, () => Figure(Build(Dressed(alien, rider))));
        }
        yield return ("Zorp doing the robot", () => Figure(BuildStride(Dressed(Aliens.Zorp, 1), 0f, 0f,
            dance: new DanceParams(Audio.Cd.MusicStyle.Pop, EmoteMoves + 16, 0.25f, 0.25f, 0, 1f))));
        yield return ("Zib waving", () => Figure(BuildStride(Dressed(Aliens.Zib, 2), 0f, 0f,
            dance: new DanceParams(Audio.Cd.MusicStyle.Pop, EmoteMoves, 0.25f, 0.25f, 0, 1f))));
        foreach (var e in new[] { Face.FaceExpression.Happy, Face.FaceExpression.Surprised, Face.FaceExpression.Sad })
            yield return ($"Gleeb {e}", () =>
            {
                var node = Figure(Build(Dressed(Aliens.Gleeb, 3)));
                Face.FaceAnimator.Apply(node, Face.FaceExpressions.Of(e));
                return node;
            });
        for (int skin = Appearance.HumanSkins; skin < Appearance.SkinTones.Length; skin++)
        {
            var bare = new AlienLook(Appearance.SkinNames[skin], Aliens.Look(skin), []);
            yield return (bare.Name, () => Figure(Build(HumanPalette.ForRider(0).With(bare.Looks))));
        }
    }

    // #2178: the fursuits, head types x legs, the builds and a few colourings; the species parts come with the next slice
    [Showcase("Fursuits")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseFursuits() =>
        Fursuits.All().Select((f, i) => (f.Name, (Func<Node3D>)(() => SuitFigure(f.Suit, i))));

    // the named presets (#2178): ten species
    [Showcase("Fursuits", "Preset")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseFursuitPresets() =>
        Fursuits.Presets.Select((f, i) => (f.Name, (Func<Node3D>)(() => SuitFigure(f.Suit, i))));

    // one part at a time on the kemono fox with no paint, so a new enum value shows by itself
    private static Fursuit PlainSuit() => Fursuits.Presets[0].Suit.WithLayers([]);

    private static IEnumerable<(string, Func<Node3D>)> FursuitPart<T>(Func<Fursuit, T, Fursuit> with) where T : struct, Enum =>
        Enum.GetValues<T>().Select((v, i) => (v.ToString(), (Func<Node3D>)(() => SuitFigure(with(PlainSuit(), v), i))));

    // #2168: the expressions on the three fursuit eyes (kemono, toon, snout): lids, growth and drawn eyes on huge eyes
    [Showcase("Fursuits", "Expression")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseFursuitExpressions()
    {
        var moods = new[]
        {
            Face.FaceExpression.Happy, Face.FaceExpression.Angry, Face.FaceExpression.Sad, Face.FaceExpression.Smug,
            Face.FaceExpression.Surprised, Face.FaceExpression.Shocked, Face.FaceExpression.Sleepy, Face.FaceExpression.Excited,
        };
        foreach (byte eyes in new byte[] { 1, 2, 3 })
            foreach (var e in moods)
                yield return ($"{(eyes == 1 ? "kemono" : eyes == 2 ? "toon" : "snout")} {e}", () =>
                {
                    var node = SuitFigure(new Fursuit(PlainSuit()) { EyeShape = eyes });
                    Face.FaceAnimator.Apply(node, Face.FaceExpressions.Of(e));
                    return node;
                });
    }

    [Showcase("Fursuits", "Ears")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseFursuitEars() => FursuitPart<FursuitEars>((s, v) => s.With(ears: v));

    [Showcase("Fursuits", "Muzzles")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseFursuitMuzzles() => FursuitPart<FursuitMuzzle>((s, v) => s.With(muzzle: v));

    [Showcase("Fursuits", "Tails")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseFursuitTails() => FursuitPart<FursuitTail>((s, v) => s.With(tail: v));

    [Showcase("Fursuits", "Tufts")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseFursuitTufts() => FursuitPart<FursuitTufts>((s, v) => s.With(tufts: v));

    [Showcase("Fursuits", "Paws")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseFursuitPaws() => FursuitPart<FursuitPaws>((s, v) => s.With(paws: v));

    // each pattern over the whole body in a dark colour, and the tips one on the legs and arms
    [Showcase("Fursuits", "Patterns")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseFursuitPatterns() =>
        Enum.GetValues<FursuitPattern>().Select((v, i) => (v.ToString(), (Func<Node3D>)(() =>
        {
            var dark = new Rgb(40, 30, 40);
            var layers = v == FursuitPattern.Tips
                ? new[] { new PaintLayer(FursuitRegion.Legs, v, dark, 5, 0, true), new PaintLayer(FursuitRegion.Arms, v, dark, 3, 0, true), new PaintLayer(FursuitRegion.Tail, v, dark, 3, 0, true) }
                : [new PaintLayer(FursuitRegion.WholeBody, v, dark, 6, 0, true)];
            return SuitFigure(PlainSuit().WithLayers(layers), i);
        })));

    // the three head types side by side (the model viewer's front and 3/4 views judge them together)
    [Showcase("Fursuits", "Sheet")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseFursuitSheet()
    {
        foreach (var legs in Enum.GetValues<FursuitLegs>())
            yield return ($"Head types, {legs}", () =>
            {
                var row = new Node3D();
                int i = 0;
                foreach (var head in Enum.GetValues<FursuitHead>())
                {
                    var suit = Fursuits.Make(head, legs, FursuitBuild.Standard, head switch { FursuitHead.Kemono => Fursuits.Orange, FursuitHead.Toonie => Fursuits.Pink, _ => Fursuits.Grey }, Fursuits.Cream);
                    var figure = Figure(Build(HumanPalette.ForRider(i) with { Fursuit = suit }));
                    figure.Position = new Vector3((i - 1) * 0.85f, 0f, 0f);
                    row.AddChild(figure);
                    i++;
                }
                return row;
            });
    }

    [Showcase("Fursuits", "Dressed")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseFursuitsDressed()
    {
        var suit = Fursuits.Make(FursuitHead.Kemono, FursuitLegs.Digitigrade, FursuitBuild.Padded, Fursuits.Orange, Fursuits.Cream);
        yield return ("Witch hat", () => Figure(Build(HumanPalette.ForRider(1) with { Fursuit = suit }, hat: Headwear.WitchHat)));
        yield return ("Walking", () => Figure(BuildStride(HumanPalette.ForRider(1) with { Fursuit = suit }, 1.4f, 0.25f)));
        yield return ("Running", () => Figure(BuildStride(HumanPalette.ForRider(1) with { Fursuit = suit }, 5f, 0.25f)));
        yield return ("Skinned, walking", () => Skinned(HumanPalette.ForRider(1) with { Fursuit = suit }, f => PoseStride(f, 1.6f, 0.3f)));
        yield return ("Skinned, aiming", () => Skinned(HumanPalette.ForRider(1) with { Fursuit = suit }, f => PoseStride(f, 1.6f, 0.7f, ItemArmPose.ShoulderAim, 1f)));
        var jeans = Garments.All.FirstOrDefault(g => g.Shape == GarmentShape.Pants);
        var tee = Garments.All.FirstOrDefault(g => g.Shape == GarmentShape.TShirt);
        var shoes = Garments.All.FirstOrDefault(g => g.Shape == GarmentShape.Sneakers);
        if (jeans != null && tee != null && shoes != null)
            yield return ("T-shirt, jeans and sneakers", () => Figure(Build(HumanPalette.ForRider(2) with
            {
                Fursuit = suit, Outfit = Outfit.Empty.With(tee.Slot, tee.Code).With(jeans.Slot, jeans.Code).With(shoes.Slot, shoes.Code),
            })));
        // leg garments follow the digitigrade curve (#2178): shorts over thigh-highs, cargo pockets over combat boots
        var shorts = Garments.All.FirstOrDefault(g => g.Shape == GarmentShape.Shorts);
        var cargo = Garments.All.FirstOrDefault(g => g.Shape == GarmentShape.Cargo);
        var thighs = Garments.All.FirstOrDefault(g => g.Shape == GarmentShape.ThighHigh);
        var combat = Garments.All.FirstOrDefault(g => g.Shape == GarmentShape.CombatBoots);
        if (shorts != null && tee != null && thighs != null)
            yield return ("Shorts and thigh-highs", () => Figure(Build(HumanPalette.ForRider(2) with
            {
                Fursuit = suit, Outfit = Outfit.Empty.With(tee.Slot, tee.Code).With(shorts.Slot, shorts.Code).With(thighs.Slot, thighs.Code),
            })));
        if (cargo != null && tee != null && combat != null)
            yield return ("Cargo pants and combat boots", () => Figure(Build(HumanPalette.ForRider(2) with
            {
                Fursuit = suit, Outfit = Outfit.Empty.With(tee.Slot, tee.Code).With(cargo.Slot, cargo.Code).With(combat.Slot, combat.Code),
            })));
    }

    // the tail's idle sway at two moments, and the suit seated or riding with its tail tucked and its head shortened (#2178)
    [Showcase("Fursuits", "Pose")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseFursuitPoses()
    {
        var suit = Fursuits.Presets[0].Suit;
        var palette = HumanPalette.ForRider(1) with { Fursuit = suit };
        Node3D Still(double at, Action<SkinnedFigure> pose) => Skinned(palette, f => { f.TailClock = at; pose(f); });
        foreach (double at in new[] { 0.0, 1.6 })
            yield return ($"Standing, tail at {at:0.0} s", () => Still(at, f => PoseStride(f, 0f, 0f)));
        var kart = KartMeshBuilder.SeatFor(1.05f);
        yield return ("Driver, kart", () => Still(0.0, f => PoseDriver(f, kart, 0.2f, 0.3f, 0f)));
        yield return ("Seated, chair, lift or airliner", () =>
        {
            var node = Still(0.0, f => SeatedFigure.Pose(f, new SeatAnchor(0, new Vector3(0, 0.45f, 0), 0.2f, 0f)));
            node.Position = new Vector3(0, 0.45f, 0);
            return node;
        });
        yield return ("Astride, motorbike", () => Still(0.0, f => PoseRider(f, new Vector3(0, 0.8f, -0.1f), new Vector3(0.32f, 1.0f, 0.5f), new Vector3(0.16f, 0.35f, 0.05f))));
        yield return ("Cyclist", () => Still(0.0, f => PoseCyclist(f, Player.BikeFrame.Default, Player.RidingPosition.Hoods, Player.RidingPosition.Hoods, 1f, 0.5f, 0f, Vector3.Zero)));
    }

    /// <summary>
    /// The digitigrade legs judged on sheets (#2342): rows of skinned figures from the side, still from every side, in motion, seated and
    /// riding, in clothes, every build, pad depth and species. A leg that reads in one pose can still break in the next.
    /// </summary>
    [Showcase("Fursuits", "Digitigrade")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseDigitigrade()
    {
        var fox = Fursuits.Presets[0].Suit;
        const float sideOn = Mathf.Pi / 2f;
        static Node3D Row(float gap, params (float Yaw, float Up, HumanPalette Who, Action<SkinnedFigure> Pose)[] figures)
        {
            var row = new Node3D();
            for (int i = 0; i < figures.Length; i++)
            {
                var (yaw, up, who, pose) = figures[i];
                var figure = Skinned(who, pose);
                figure.Transform = new Transform3D(new Basis(Vector3.Up, yaw), new Vector3((i - (figures.Length - 1) * 0.5f) * gap, up, 0f));
                row.AddChild(figure);
            }
            return row;
        }
        static HumanPalette In(Fursuit suit, params GarmentShape[] wear)
        {
            var outfit = Outfit.Empty;
            foreach (var shape in wear)
                if (Garments.All.FirstOrDefault(g => g.Shape == shape) is { } g) outfit = outfit.With(g.Slot, g.Code);
            return HumanPalette.ForRider(1) with { Fursuit = suit, Outfit = outfit };
        }
        static void Stand(SkinnedFigure f) => PoseStride(f, 0f, 0f);
        static Action<SkinnedFigure> Dance(Audio.Cd.MusicStyle style, int move, float beat) =>
            f => PoseStride(f, 0f, 0f, dance: new DanceParams(style, move, beat, beat * 0.5f, 1, 1f));

        yield return ("Turned", () => Row(0.95f, new[] { sideOn, 0f, Mathf.Pi, Mathf.Pi * 0.75f, Mathf.Pi * 0.25f }
            .Select(yaw => (yaw, 0f, In(fox), (Action<SkinnedFigure>)Stand)).ToArray()));
        yield return ("Walk and run", () => Row(1.25f, new[] { (1.6f, 0f), (1.6f, 0.25f), (1.6f, 0.6f), (5f, 0.1f), (5f, 0.35f) }
            .Select(g => (sideOn, 0f, In(fox), (Action<SkinnedFigure>)(f => PoseStride(f, g.Item1, g.Item2)))).ToArray()));
        yield return ("Dances", () => Row(1.2f, new[]
            {
                (Audio.Cd.MusicStyle.Pop, 0, 0.3f), (Audio.Cd.MusicStyle.Pop, 2, 0.3f), (Audio.Cd.MusicStyle.HipHop, 4, 0.55f),
                (Audio.Cd.MusicStyle.Electronic, 1, 0.1f), (Audio.Cd.MusicStyle.HipHop, 10, 0.55f), (Audio.Cd.MusicStyle.Pop, 6, 0.8f),
            }.Select(d => (sideOn * 0.8f, 0f, In(fox), Dance(d.Item1, d.Item2, d.Item3))).ToArray()));
        yield return ("Seated, driving, riding, crouched, climbing", () => Row(1.35f,
            (sideOn, 0.45f, In(fox), f => SeatedFigure.Pose(f, new SeatAnchor(0, new Vector3(0, 0.45f, 0), 0.2f, 0f))),
            (sideOn, 0f, In(fox), f => PoseDriver(f, KartMeshBuilder.SeatFor(1.05f), 0.2f, 0.3f, 0f)),
            (sideOn, 0f, In(fox), f => PoseCyclist(f, Player.BikeFrame.Default, Player.RidingPosition.Hoods, Player.RidingPosition.Hoods, 1f, 0.5f, 0f, Vector3.Zero)),
            (sideOn, 0f, In(fox), f => PoseRig(f, Crouch(), Vector3.Zero)),
            (sideOn, 0f, In(fox), f => PosePosed(f, HumanPose.ClimbLeft))));
        yield return ("Dressed", () => Row(0.95f, new[]
            {
                new[] { GarmentShape.TShirt, GarmentShape.Shorts }, new[] { GarmentShape.TShirt, GarmentShape.Pants },
                new[] { GarmentShape.TShirt, GarmentShape.Pants, GarmentShape.Sneakers }, new[] { GarmentShape.TShirt, GarmentShape.Cargo, GarmentShape.CombatBoots },
                new[] { GarmentShape.TShirt, GarmentShape.Shorts, GarmentShape.PlatformBoots }, new[] { GarmentShape.TShirt, GarmentShape.Shorts, GarmentShape.ThighHigh },
                new[] { GarmentShape.TShirt, GarmentShape.PleatedSkirt },
            }.Select(w => (sideOn, 0f, In(fox, w), (Action<SkinnedFigure>)Stand)).ToArray()));
        yield return ("Dressed, running", () => Row(1.25f, new[]
            {
                new[] { GarmentShape.TShirt, GarmentShape.Shorts }, new[] { GarmentShape.TShirt, GarmentShape.Pants },
                new[] { GarmentShape.TShirt, GarmentShape.Cargo, GarmentShape.CombatBoots },
                new[] { GarmentShape.TShirt, GarmentShape.Shorts, GarmentShape.PlatformBoots }, new[] { GarmentShape.TShirt, GarmentShape.Shorts, GarmentShape.StripedThighHigh },
            }.Select(w => (sideOn, 0f, In(fox, w), (Action<SkinnedFigure>)(f => PoseStride(f, 4.6f, 0.3f)))).ToArray()));
        yield return ("Builds and pads", () => Row(0.95f, Enum.GetValues<FursuitBuild>()
            .Select(b => Fursuits.Make(FursuitHead.Kemono, FursuitLegs.Digitigrade, b, Fursuits.Pink, Fursuits.Cream))
            .Concat(new[] { (byte)0, (byte)255 }.Select(pad => fox.WithTune(Fursuit.Tune.DigiPad, pad)))
            .Select(s => (sideOn, 0f, In(s), (Action<SkinnedFigure>)Stand)).ToArray()));
        var species = Fursuits.Presets.Where(p => p.Suit.Legs == FursuitLegs.Digitigrade).Select(p => p.Suit).ToArray();
        for (int from = 0; from < species.Length; from += 6)
        {
            int at = from;
            yield return ($"Species {from / 6 + 1}", () => Row(0.95f, species.Skip(at).Take(6)
                .Select(s => (Mathf.Pi * 0.65f, 0f, In(s), (Action<SkinnedFigure>)Stand)).ToArray()));
        }
    }

    [Showcase("Figures")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseMisc()
    {
        // built around the hip: raised by the hip's height so it sits on the floor
        yield return ("Seated passenger", () =>
        {
            var node = Figure(SeatedFigure.Build(HumanPalette.ForRider(5), new SeatAnchor(0, new Vector3(0, 0.45f, 0), 0.2f, 0f)));
            node.Position = new Vector3(0, 0.45f, 0);
            return node;
        });
        yield return ("Helmet", () => Figure(Build(HumanPalette.ForRider(4), helmet: true)));
        yield return ("Walking", () => Figure(BuildStride(HumanPalette.ForRider(1), 1.4f, 0.25f)));
        yield return ("Running", () => Figure(BuildStride(HumanPalette.ForRider(2), 5f, 0.25f)));
    }

    // laid the way FootPlayer.Swim lays the swimmer: face down for the crawl, nearly upright treading
    [Showcase("Figures", "Swim")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseSwim() =>
        Enum.GetValues<SwimStyle>().Select((style, i) => (style.ToString(), (Func<Node3D>)(() =>
        {
            var node = Figure(BuildSwim(HumanPalette.ForRider(i + 3), style, 0.3f));
            node.Rotation = new Vector3(style switch { SwimStyle.Crawl => -1.45f, SwimStyle.Under => -1.57f, _ => -0.12f }, 0, 0);
            return node;
        })));

    // a frame a quarter into the move's bar: the arms are up, not at rest
    private static ArrayMesh Danced(int move, int rider, float barPhase = 0.25f) =>
        BuildStride(HumanPalette.ForRider(rider), 0f, 0f,
            dance: new DanceParams(Audio.Cd.MusicStyle.Pop, move, 0.25f, barPhase, 0, 1f));

    [Showcase("Emotes")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseEmotes() =>
        Enumerable.Range(0, EmoteCount).Select(i => (EmoteName(i), (Func<Node3D>)(() => Figure(Danced(EmoteMoves + i, i)))));

    [Showcase("Fights")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseFights() =>
        Enum.GetValues<FightStance>().Where(s => s is not FightStance.None and < FightStance.MoveBase)
            .Select(s => ($"Stance - {s}", (Func<Node3D>)(() => Figure(Danced(FightMoves + (int)s, (int)s, 0.5f)))))
            .Concat(Enum.GetValues<FightMove>().Where(m => m != FightMove.None)
                .Select(m => ($"Move - {m}", (Func<Node3D>)(() => Figure(Danced(FightMoves + FightRules.PoseOf(m), (int)m, 0.4f))))));

    // Schwingen (#1269): the grip, the leans, the ground work and the six throws at their moment of effort
    [Showcase("Schwingen")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseSchwingen() =>
        Enum.GetValues<SchwingStance>().Where(s => s is not SchwingStance.None and < SchwingStance.ThrowBase)
            .Select(s => ($"Stance - {s}", (Func<Node3D>)(() => Figure(Danced(SchwingMoves + (int)s, (int)s, 0.3f)))))
            .Concat(SchwingRules.Throws
                .Select(d => ($"Throw - {d.Name}", (Func<Node3D>)(() => Figure(Danced(SchwingMoves + SchwingRules.PoseOf(d.Throw), (int)d.Throw, 0.5f))))));

    // the aura battle (#907): its stances, then each move most of the way through (the pose held)
    [Showcase("Aura")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseAura() =>
        Enum.GetValues<AuraStance>().Where(s => s is not AuraStance.None and < AuraStance.MoveBase)
            .Select(s => ($"Stance - {s}", (Func<Node3D>)(() => Figure(Danced(AuraMoves + (int)s, (int)s, 0.5f)))))
            .Concat(AuraRules.Moves
                .Select(m => ($"Move - {AuraRules.Name(m)}", (Func<Node3D>)(() => Figure(Danced(AuraMoves + AuraRules.PoseOf(m), (int)m, 0.7f))))));
}
