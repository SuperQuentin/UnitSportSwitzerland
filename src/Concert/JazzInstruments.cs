using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Styles;
using static UnitSport.Occasions.PropColors;

namespace UnitSport.Concert;

/// <summary>
/// The band's instruments (#1394): an upright bass, a saxophone, a piano with its stool, a drum kit and an
/// electric guitar (the rock band's, #2560). Each is one mesh built once from boxes and tubes
/// (<see cref="MeshScratch"/>), authored in the mesh's own frame — the player at the origin facing -Z, +X his
/// right, feet on the floor — so every coordinate reads as the prop renders; they are built with
/// <see cref="MeshScratch.BuildMeshSpace"/>, which cancels <see cref="MeshScratch.Build"/>'s half turn (#2560:
/// through plain <see cref="MeshScratch.Build"/> they rendered turned round, the sax's mouthpiece behind its
/// player). Each is put on the stage as a node beside a performer's figure: nothing is rebuilt per frame or
/// per beat (the band's sway turns the figure's node, the bass and the sax follow it as its children). Shown
/// in the model viewer under "Concert", with the whole quartet on its stage.
/// </summary>
public static class JazzInstruments
{
    private static readonly Color Spruce = Matte(0.78f, 0.55f, 0.28f), Maple = Matte(0.55f, 0.32f, 0.16f), Ebony = Matte(0.08f, 0.07f, 0.07f);
    private static readonly Color Brass = Matte(0.88f, 0.70f, 0.24f), BrassDark = Matte(0.62f, 0.46f, 0.14f), Pearl = Matte(0.96f, 0.95f, 0.90f);
    private static readonly Color Black = Matte(0.10f, 0.10f, 0.11f), Ivory = Matte(0.94f, 0.93f, 0.88f), Chrome = Matte(0.74f, 0.76f, 0.78f);
    private static readonly Color Red = Matte(0.62f, 0.10f, 0.14f), Skin = Matte(0.90f, 0.86f, 0.78f), Steel = Matte(0.55f, 0.56f, 0.58f);

    /// <summary>Which instrument.</summary>
    public enum Kind { Bass, Sax, Piano, Kit, Guitar, ElectricBass, Stick }

    private static readonly ArrayMesh?[] Cache = new ArrayMesh?[7];

    /// <summary>The instrument's mesh, built once.</summary>
    public static ArrayMesh Mesh(Kind kind) => Cache[(int)kind] ??= kind switch
    {
        Kind.Bass => BuildBass(),
        Kind.Sax => BuildSax(),
        Kind.Piano => BuildPiano(),
        Kind.Kit => BuildKit(),
        Kind.Guitar => BuildElectric(false),
        Kind.ElectricBass => BuildElectric(true),
        _ => BuildStick(),
    };

    /// <summary>The instrument as a node with its mesh, in the style's prop material, for a stage or the viewer.</summary>
    public static MeshInstance3D Node(Kind kind) => new()
    {
        Name = kind.ToString(), Mesh = Mesh(kind), MaterialOverride = StyleKit.Material(MaterialRole.Prop),
    };

    [Showcase("Concert", "Upright bass")]
    private static ArrayMesh ShowBass() => Mesh(Kind.Bass);

    [Showcase("Concert", "Saxophone")]
    private static ArrayMesh ShowSax() => Mesh(Kind.Sax);

    [Showcase("Concert", "Piano and stool")]
    private static ArrayMesh ShowPiano() => Mesh(Kind.Piano);

    [Showcase("Concert", "Drum kit")]
    private static ArrayMesh ShowKit() => Mesh(Kind.Kit);

    [Showcase("Concert", "Electric guitar")]
    private static ArrayMesh ShowGuitar() => Mesh(Kind.Guitar);

    [Showcase("Concert", "Electric bass")]
    private static ArrayMesh ShowElectricBass() => Mesh(Kind.ElectricBass);

    [Showcase("Concert", "Drumstick")]
    private static ArrayMesh ShowStick() => Mesh(Kind.Stick);

    // ---- the upright bass: in front of its player, a little to his right -------------------------------------------

    private static ArrayMesh BuildBass()
    {
        var s = new MeshScratch();
        // the body: a lower and an upper bout round a waist, standing on its endpin; its face looks -Z, the player's side
        s.Tube(new Vector3(0.2f, 0.28f, -0.35f), new Vector3(0.2f, 0.52f, -0.35f), 0.30f, 0.26f, Spruce, 12);
        s.Tube(new Vector3(0.2f, 0.52f, -0.35f), new Vector3(0.2f, 0.62f, -0.35f), 0.26f, 0.19f, Spruce, 12);
        s.Tube(new Vector3(0.2f, 0.62f, -0.35f), new Vector3(0.2f, 0.88f, -0.35f), 0.19f, 0.23f, Spruce, 12);
        s.Tube(new Vector3(0.2f, 0.88f, -0.35f), new Vector3(0.2f, 1.02f, -0.35f), 0.23f, 0.16f, Spruce, 12);
        // the neck, the fingerboard down its face, the scroll with its pegs
        s.Box(new Vector3(0.2f, 1.42f, -0.35f), new Vector3(0.06f, 0.84f, 0.05f), Maple);
        s.Box(new Vector3(0.2f, 1.30f, -0.385f), new Vector3(0.05f, 1.08f, 0.02f), Ebony);
        s.Tube(new Vector3(0.2f, 1.84f, -0.35f), new Vector3(0.2f, 1.96f, -0.35f), 0.04f, 0.045f, Maple, 8);
        foreach (float side in new[] { -1f, 1f })
            s.Box(new Vector3(0.2f + side * 0.045f, 1.86f, -0.35f), new Vector3(0.03f, 0.07f, 0.03f), Ebony);
        // the bridge, the tailpiece, four strings and the endpin
        s.Box(new Vector3(0.2f, 0.60f, -0.385f), new Vector3(0.14f, 0.07f, 0.02f), Maple);
        s.Box(new Vector3(0.2f, 0.34f, -0.385f), new Vector3(0.08f, 0.26f, 0.015f), Ebony);
        foreach (float x in new[] { -0.018f, -0.006f, 0.006f, 0.018f })
            s.Tube(new Vector3(0.2f + x, 0.60f, -0.39f), new Vector3(0.2f + x, 1.86f, -0.375f), 0.003f, 0.003f, Chrome, 3);
        s.Tube(new Vector3(0.2f, 0.0f, -0.35f), new Vector3(0.2f, 0.12f, -0.35f), 0.006f, 0.012f, Steel, 5);
        // the f-holes
        foreach (float side in new[] { -1f, 1f })
            s.Box(new Vector3(0.2f + side * 0.09f, 0.58f, -0.384f), new Vector3(0.02f, 0.13f, 0.01f), Ebony, new Basis(Vector3.Back, side * 0.12f));
        return s.BuildMeshSpace();
    }

    // ---- the saxophone: hung at the player's front, the bell low and forward ---------------------------------------

    private static ArrayMesh BuildSax()
    {
        var s = new MeshScratch();
        // the mouthpiece and neck at the mouth, the body falling down the front, the bow, the bell turned up and out
        s.Tube(new Vector3(0.02f, 1.48f, -0.14f), new Vector3(0.03f, 1.50f, -0.26f), 0.012f, 0.014f, Black, 6);
        s.Tube(new Vector3(0.03f, 1.50f, -0.26f), new Vector3(0.05f, 1.38f, -0.34f), 0.014f, 0.018f, Brass, 8);
        s.Tube(new Vector3(0.05f, 1.38f, -0.34f), new Vector3(0.10f, 0.74f, -0.40f), 0.018f, 0.034f, Brass, 10);
        s.Tube(new Vector3(0.10f, 0.74f, -0.40f), new Vector3(0.12f, 0.60f, -0.42f), 0.034f, 0.040f, BrassDark, 10);
        s.Tube(new Vector3(0.12f, 0.60f, -0.42f), new Vector3(0.12f, 0.54f, -0.50f), 0.040f, 0.048f, Brass, 10);
        s.Tube(new Vector3(0.12f, 0.54f, -0.50f), new Vector3(0.12f, 0.64f, -0.62f), 0.048f, 0.075f, Brass, 12);
        s.Tube(new Vector3(0.12f, 0.64f, -0.62f), new Vector3(0.12f, 0.80f, -0.68f), 0.075f, 0.11f, Brass, 12);
        // the keys: little pearl buttons down the body
        for (int i = 0; i < 6; i++)
            s.Box(new Vector3(0.115f - 0.01f * i, 1.28f - 0.085f * i, -0.40f - 0.012f * i), new Vector3(0.03f, 0.02f, 0.02f), Pearl);
        // the strap round the player's neck
        s.Tube(new Vector3(0.05f, 1.38f, -0.34f), new Vector3(0.0f, 1.55f, -0.04f), 0.005f, 0.005f, Black, 3);
        return s.BuildMeshSpace();
    }

    // ---- the piano and its stool: a grand seen side-on, the keys towards the player ----------------------------------

    private static ArrayMesh BuildPiano()
    {
        var s = new MeshScratch();
        // the case, one long box for the body with a curved tail made of two steps, on three turned legs
        s.Box(new Vector3(0f, 0.74f, -0.95f), new Vector3(1.50f, 0.28f, 1.55f), Black);
        s.Box(new Vector3(0f, 0.74f, -2.05f), new Vector3(1.10f, 0.28f, 0.70f), Black);
        s.Box(new Vector3(0f, 0.74f, -2.50f), new Vector3(0.70f, 0.28f, 0.28f), Black);
        foreach (var leg in new[] { new Vector2(-0.62f, -0.3f), new Vector2(0.62f, -0.3f), new Vector2(0f, -2.4f) })
            s.Tube(new Vector3(leg.X, 0f, leg.Y), new Vector3(leg.X, 0.62f, leg.Y), 0.05f, 0.07f, Black, 7);
        // the lid, propped open on its stick, the music desk, the keyboard and its fall board
        s.Box(new Vector3(0f, 0.95f, -1.25f), new Vector3(1.46f, 0.03f, 2.30f), Black, new Basis(Vector3.Back, 0.0f));
        s.Box(new Vector3(0f, 1.18f, -2.10f), new Vector3(1.30f, 0.62f, 0.03f), Black, new Basis(Vector3.Right, -0.55f));
        s.Tube(new Vector3(0.55f, 0.88f, -0.8f), new Vector3(0.55f, 1.15f, -1.55f), 0.012f, 0.012f, Chrome, 4);
        s.Box(new Vector3(0f, 0.90f, -0.20f), new Vector3(1.22f, 0.04f, 0.26f), Ivory);
        for (int k = 0; k < 11; k++)
            s.Box(new Vector3(-0.50f + k * 0.1f + (k % 7 == 2 || k % 7 == 6 ? 0.1f : 0f), 0.94f, -0.26f), new Vector3(0.06f, 0.04f, 0.14f), Black);
        s.Box(new Vector3(0f, 1.02f, -0.12f), new Vector3(1.24f, 0.2f, 0.04f), Black);
        // the stool, pushed back a step to the player's side
        s.Tube(new Vector3(0.95f, 0.46f, 0.55f), new Vector3(0.95f, 0.52f, 0.55f), 0.22f, 0.22f, Red, 10);
        foreach (var l in new[] { new Vector2(-0.14f, -0.14f), new Vector2(0.14f, -0.14f), new Vector2(-0.14f, 0.14f), new Vector2(0.14f, 0.14f) })
            s.Tube(new Vector3(0.95f + l.X, 0f, 0.55f + l.Y), new Vector3(0.95f + l.X * 0.9f, 0.46f, 0.55f + l.Y * 0.9f), 0.02f, 0.025f, Maple, 5);
        return s.BuildMeshSpace();
    }

    // ---- the drum kit: kick, snare, two toms, hi-hat and two cymbals round the drummer ------------------------------

    private static ArrayMesh BuildKit()
    {
        var s = new MeshScratch();
        // the kick drum in front of the feet, its pedals under them and the pearl front head
        s.Tube(new Vector3(0f, 0.30f, -0.72f), new Vector3(0f, 0.30f, -1.12f), 0.30f, 0.30f, Red, 14);
        s.Tube(new Vector3(0f, 0.30f, -1.12f), new Vector3(0f, 0.30f, -1.13f), 0.28f, 0.28f, Pearl, 14);
        foreach (float x in new[] { -0.2f, 0.2f })
            s.Tube(new Vector3(x, 0.26f, -1.12f), new Vector3(x, 0.02f, -1.24f), 0.012f, 0.012f, Chrome, 4);
        s.Box(new Vector3(0.18f, 0.05f, -0.45f), new Vector3(0.10f, 0.03f, 0.24f), Steel);
        s.Box(new Vector3(-0.18f, 0.05f, -0.45f), new Vector3(0.10f, 0.03f, 0.24f), Steel);
        // the snare between the knees on its stand, and the hi-hat on the left at the seated player's elbow
        DrumAt(s, new Vector3(0f, 0.62f, -0.50f), 0.17f, 0.12f, Pearl);
        s.Tube(new Vector3(0f, 0.0f, -0.50f), new Vector3(0f, 0.55f, -0.50f), 0.012f, 0.012f, Chrome, 4);
        s.Tube(new Vector3(-0.48f, 0.0f, -0.55f), new Vector3(-0.48f, 0.81f, -0.55f), 0.012f, 0.012f, Chrome, 4);
        Cymbal(s, new Vector3(-0.48f, 0.82f, -0.55f), 0.17f);
        Cymbal(s, new Vector3(-0.48f, 0.85f, -0.55f), 0.17f);
        // two toms over the kick on its mount, a floor tom on the right
        DrumAt(s, new Vector3(-0.16f, 0.74f, -0.88f), 0.15f, 0.14f, Red);
        DrumAt(s, new Vector3(0.16f, 0.77f, -0.88f), 0.14f, 0.13f, Red);
        s.Tube(new Vector3(0f, 0.58f, -0.88f), new Vector3(0f, 0.71f, -0.88f), 0.014f, 0.014f, Chrome, 4);
        DrumAt(s, new Vector3(0.58f, 0.56f, -0.75f), 0.20f, 0.2f, Red);
        foreach (float a in new[] { 0f, 2.1f, 4.2f })
            s.Tube(new Vector3(0.58f + 0.17f * MathF.Cos(a), 0.0f, -0.75f + 0.17f * MathF.Sin(a)), new Vector3(0.58f + 0.17f * MathF.Cos(a), 0.38f, -0.75f + 0.17f * MathF.Sin(a)), 0.01f, 0.01f, Chrome, 4);
        // a crash on the left and a ride on the right, on their stands, just over the seated player's head
        s.Tube(new Vector3(-0.60f, 0.0f, -0.95f), new Vector3(-0.60f, 1.27f, -0.95f), 0.012f, 0.012f, Chrome, 4);
        Cymbal(s, new Vector3(-0.60f, 1.28f, -0.95f), 0.22f);
        s.Tube(new Vector3(0.72f, 0.0f, -1.05f), new Vector3(0.72f, 1.19f, -1.05f), 0.012f, 0.012f, Chrome, 4);
        Cymbal(s, new Vector3(0.72f, 1.20f, -1.05f), 0.26f);
        // the throne, its seat under the pelvis (HumanMeshBuilder.DrummerSeatMount), not behind it
        s.Tube(new Vector3(0f, 0.38f, 0.16f), new Vector3(0f, 0.43f, 0.16f), 0.17f, 0.17f, Black, 10);
        s.Tube(new Vector3(0f, 0.0f, 0.16f), new Vector3(0f, 0.38f, 0.16f), 0.02f, 0.02f, Chrome, 5);
        return s.BuildMeshSpace();
    }

    // ---- the electric guitar and bass: origin at the neck's grip point, +Y towards the headstock, the face (the strings' side) at -Z ----------
    // Held per the hand-object rules (#2560): the fretting hand's fist closes on the neck where the mesh's origin is (HandGrip.Guitar, AtHandle 0),
    // so the neck is a tube of the grip's radius where the fingers sit, and the fretboard and strings keep clear of the hand's zone
    // (the fingers span y -0.033..+0.033 along the neck, the thumb reaches ~+0.06) in two runs either side of it. The body hangs 0.52 below
    // the grip (0.56 for the bass): far enough that the hold reads right-handed � the neck up to the figure's left, the body at his right hip.

    /// <summary>The neck tube's radius where the fingers sit: <see cref="HandGrip.Guitar"/>'s handle radius, so fist and neck cannot drift apart.</summary>
    private const float NeckRadius = 0.019f;

    private static ArrayMesh BuildElectric(bool bass)
    {
        var s = new MeshScratch();
        float up = bass ? 1.4f : 1f;                     // a bass's neck is longer
        float neckLow = bass ? -0.40f : -0.36f;
        // the neck: a tube of the grip's radius where the fingers sit, from the body joint towards the headstock
        s.Tube(new Vector3(0f, neckLow, 0f), new Vector3(0f, 0.30f * up, 0f), NeckRadius, NeckRadius, Maple, 10);
        // the fretboard on the face side, in two runs clear of the hand's zone and of the checker's reach
        // (GripCheck.GripReach, 20 mm, past the fingers at y -0.033 and the thumb's tip at y +0.068)
        s.Box(new Vector3(0f, -0.19f, -0.0215f), new Vector3(0.042f, 0.16f, 0.005f), Ebony);
        s.Box(new Vector3(0f, 0.20f * up, -0.0215f), new Vector3(0.042f, 0.20f * up, 0.005f), Ebony);
        // the headstock and its tuners
        float hy = 0.37f * up;
        s.Box(new Vector3(0f, hy, 0.008f), new Vector3(0.055f, 0.13f * up, 0.025f), Ebony);
        foreach (float side in new[] { -1f, 1f })
            for (int i = -1; i <= 1; i++)
                s.Tube(new Vector3(side * 0.030f, hy + i * 0.05f * up, 0.008f), new Vector3(side * 0.052f, hy + i * 0.05f * up, 0.008f), 0.005f, 0.005f, Chrome, 5);
        // the body, its face at -Z, and the upper horn towards the neck
        float bodyY = bass ? -0.56f : -0.52f, bodyH = bass ? 0.40f : 0.36f, bodyW = bass ? 0.36f : 0.33f;
        s.Box(new Vector3(0f, bodyY, 0f), new Vector3(bodyW, bodyH, 0.055f), Red);
        s.Box(new Vector3(-0.11f, neckLow + 0.02f, 0f), new Vector3(0.09f, 0.12f, 0.05f), Red);
        // two pickups and the bridge on the face
        s.Box(new Vector3(0f, bodyY + 0.08f, -0.0315f), new Vector3(0.19f, 0.045f, 0.008f), Ebony);
        s.Box(new Vector3(0f, bodyY - 0.02f, -0.0315f), new Vector3(0.19f, 0.045f, 0.008f), Ebony);
        s.Box(new Vector3(0f, bodyY - 0.12f, -0.0315f), new Vector3(0.15f, 0.025f, 0.008f), Chrome);
        // the strings, in two runs clear of the hand's zone and of the checker's reach: from the bridge to below the
        // hand, and from above the thumb towards the headstock
        int strings = bass ? 4 : 6;
        for (int i = 0; i < strings; i++)
        {
            float x = (i - (strings - 1) / 2f) * (bass ? 0.016f : 0.0104f);
            s.Tube(new Vector3(x, bodyY - 0.12f, -0.037f), new Vector3(x * 0.7f, -0.065f, -0.026f), 0.0015f, 0.0015f, Chrome, 3);
            s.Tube(new Vector3(x * 0.7f, 0.10f * up, -0.026f), new Vector3(x * 0.55f, 0.30f * up, -0.022f), 0.0015f, 0.0015f, Chrome, 3);
        }
        return s.BuildMeshSpace();
    }

    // ---- a drumstick: origin at the fingers' middle, +Y towards the tip -------------------------------------------------------------------------

    private static ArrayMesh BuildStick()
    {
        var s = new MeshScratch();
        // the shaft: a tube of the grip's radius where the fingers sit (HandGrip.Stick), from the butt to the shoulder
        s.Tube(new Vector3(0f, -0.15f, 0f), new Vector3(0f, 0.10f, 0f), 0.0075f, 0.0075f, Maple, 8);
        // the taper to the tip and its bead
        s.Tube(new Vector3(0f, 0.10f, 0f), new Vector3(0f, 0.25f, 0f), 0.0075f, 0.004f, Maple, 8);
        s.Tube(new Vector3(0f, 0.25f, 0f), new Vector3(0f, 0.262f, 0f), 0.004f, 0.004f, Ivory, 8);
        return s.BuildMeshSpace();
    }

    private static void DrumAt(MeshScratch s, Vector3 top, float radius, float height, Color shell)
    {
        s.Tube(top - new Vector3(0, height, 0), top, radius, radius, shell, 12);
        s.Tube(top, top + new Vector3(0, 0.012f, 0), radius * 0.96f, radius * 0.96f, Skin, 12);
    }

    private static void Cymbal(MeshScratch s, Vector3 centre, float radius)
    {
        s.Tube(centre, centre + new Vector3(0, 0.012f, 0), radius, radius * 0.9f, Brass, 12);
        s.Tube(centre + new Vector3(0, 0.012f, 0), centre + new Vector3(0, 0.03f, 0), radius * 0.18f, radius * 0.1f, BrassDark, 6);
    }

    // ---- a figure playing an instrument, for the model viewer (#2560) -------------------------------------------------------------------

    /// <summary>A figure playing an instrument, the instrument placed from its hand's grip frame (what the game places it by).</summary>
    private static Node3D PlayingFigure(HumanMeshBuilder.InstrumentKind kind, float beat)
    {
        var play = new HumanMeshBuilder.InstrumentPlay(kind, beat);
        var figure = new SkinnedFigure { MaterialOverride = HumanMeshBuilder.FigureMaterial() };
        figure.Show(new FigureLook(HumanPalette.ForRider(4), Grip: kind == HumanMeshBuilder.InstrumentKind.Drums ? GripId.Stick : GripId.Guitar));
        HumanMeshBuilder.GaitMounts mounts;
        if (kind == HumanMeshBuilder.InstrumentKind.Drums)
        {
            // the drummer seated at the kit, the sticks placed from the hands' grip frames
            HumanMeshBuilder.PoseDrummer(figure, play);
            mounts = HumanMeshBuilder.MountsForDrummer(play);
            figure.AddChild(Node(Kind.Kit));
            var item = Node(Kind.Stick); item.Transform = HumanMeshBuilder.StickNodeAt(mounts, true); figure.AddChild(item);
            var other = Node(Kind.Stick); other.Transform = HumanMeshBuilder.StickNodeAt(mounts, false); figure.AddChild(other);
        }
        else
        {
            HumanMeshBuilder.PoseStride(figure, 0f, 0f, instrument: play);
            mounts = HumanMeshBuilder.MountsFor(0f, 0f, instrument: play);
            var held = Node(kind == HumanMeshBuilder.InstrumentKind.Bass ? Kind.ElectricBass : Kind.Guitar);
            held.Transform = HumanMeshBuilder.GuitarNodeAt(mounts);
            figure.AddChild(held);
        }
        return figure;
    }

    [Showcase("Concert", "Guitarist playing")]
    private static Node3D ShowGuitarist() => PlayingFigure(HumanMeshBuilder.InstrumentKind.Guitar, 0.25f);

    [Showcase("Concert", "Bassist playing")]
    private static Node3D ShowBassist() => PlayingFigure(HumanMeshBuilder.InstrumentKind.Bass, 0.25f);

    [Showcase("Concert", "Drummer playing")]
    private static Node3D ShowDrummer() => PlayingFigure(HumanMeshBuilder.InstrumentKind.Drums, 0.25f);
}
