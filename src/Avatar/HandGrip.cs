using System.Numerics;

namespace UnitSport.Avatar;

// Plain C#, no Godot: linked into the unit tests (docs/notes/general/testing.md).

/// <summary>Which grips a figure's look can be built with (<c>FigureLook.Grip</c>): the closed fist's mesh is part of the look, built when what is held changes.</summary>
public enum GripId : byte
{
    None = 0,
    /// <summary>A sword's handle (#1371), both fists.</summary>
    Sword,
    /// <summary>The Sing emote's microphone (#2546), the item hand's fist.</summary>
    Microphone,
    /// <summary>The two upright handles of a coaster's lap bar (#2585), both fists.</summary>
    LapBar,
    /// <summary>A rolling case's pulled-up handle (#2609), the item hand's fist: the case stands upright beside the body.</summary>
    Case,
    /// <summary>The two uprights of an airport's luggage trolley (#2609), both fists.</summary>
    Cart,
    /// <summary>A guitar's neck (#2560), the fretting hand's fist (the figure's left, the rig's right).</summary>
    Guitar,
    /// <summary>A drumstick (#2560), both fists.</summary>
    Stick,
    /// <summary>A marshaller's two lit wands (#2818), both fists.</summary>
    Wand,
    /// <summary>The microphone in the rig's right hand: a tracked singer who holds it there (#3058).</summary>
    MicrophoneOther,
    /// <summary>A drag lift's stem (#3383) in the figure's right hand, the item hand: the lower of a T-bar's two fists.</summary>
    StemRight,
    /// <summary>The same in the figure's left hand: the upper fist.</summary>
    StemLeft,
    /// <summary>A pair of ski poles (#3383), both fists.</summary>
    SkiPoles,
    /// <summary>A thumbs-up (#3291): the item hand's fist round nothing, the thumb out. No object.</summary>
    ThumbsUp,
}

/// <summary>The kinds of grip built so far (docs/notes/avatar/hand-object-rules.md, "Which grip"): add a kind to the table there, then here.</summary>
public enum GripKind : byte
{
    /// <summary>Four fingers round the handle, the thumb closing over the index and middle fingers (sword, hammer, pole).</summary>
    Wrap,
    /// <summary>The same, the thumb lying along the handle on the open side, towards the working end (microphone, torch, brush).</summary>
    WrapThumbAlong,
}

/// <summary>
/// The grip of a closed fist on a handle (#1371, #2546): ONE description of where the handle is in the hand and where each finger wraps round it,
/// used both to build the fist (<c>HumanMeshBuilder.Hand</c>) and to place the object (<c>HumanMeshBuilder.GripFrame</c>), so the two cannot drift apart
/// (rule 2 of the hand and object rules). A grip is a few numbers: its <see cref="Kind"/>, the handle's radius where the fingers sit, the
/// angle of the handle's axis across the palm, where along the object the fingers sit (<see cref="AtHandle"/>).
/// To add a grip: a <see cref="GripId"/>, a static value below, and (for a new <see cref="GripKind"/>) its finger and thumb paths in
/// <see cref="RingPoints"/> and <see cref="ThumbPoints"/>.
/// Coordinates are the hand's own, measured from the wrist: x along its thumb side, y along the hand (the forearm's direction), z towards the palm's
/// inside (the way the fingers curl). The handle lies diagonally across the palm, from the index finger's base towards the heel of the hand; the four
/// fingers sit stacked along it, each curling round it in a ring perpendicular to its axis.
/// </summary>
public readonly struct HandGrip
{
    /// <summary>A finger's width along the handle and its thickness round it.</summary>
    public const float FingerWide = 0.0145f, FingerThick = 0.019f;
    /// <summary>The thumb's radius.</summary>
    public const float ThumbRadius = 0.0085f;
    /// <summary>A fursuit paw's finger thickness round the handle (<see cref="FingerThick"/> wider).</summary>
    public const float PawFingerThick = 0.026f;
    /// <summary>Segments a finger's ring is built in (a polygon whose flat sides are tangent to the finger's circle).</summary>
    public const int Segments = 6;
    /// <summary>How far round the handle a finger wraps, radians (about 240 degrees).</summary>
    public const float Wrap = 4.2f;
    /// <summary>Where the thumb lies round the handle when it is along it, radians from the palm side: in the open side of the fingers' ring.</summary>
    public const float ThumbAlongAt = 5.0f;
    /// <summary>How far past the index finger's ring the thumb reaches along the handle, metres.</summary>
    public const float ThumbAlongReach = 0.034f;

    /// <summary>The sword's grip: the handle runs diagonally across the palm and the thumb closes over the index and middle fingers.</summary>
    public static readonly HandGrip Sword = new(GripKind.Wrap, 0.013f, 50f, 0.005f);

    /// <summary>
    /// The microphone's grip: the fist round the handle below the red collar, its axis nearer the forearm's own line than the sword's (the grille
    /// points where the forearm does), the thumb along the handle towards the head. <see cref="AtHandle"/> is where on the mesh (<c>MicModel</c>) the fingers' middle is.
    /// </summary>
    public static readonly HandGrip Microphone = new(GripKind.WrapThumbAlong, 0.0146f, 65f, -0.030f);

    /// <summary>
    /// A guitar neck's grip (#2560): the fretting hand round the neck, the fingers curling over the fretboard, the thumb along the back of the
    /// neck towards the headstock (the open side of the fingers' ring). The neck is authored as a tube of this radius where the fingers sit
    /// (<c>JazzInstruments</c>), so the fist and the neck cannot drift apart; <see cref="AtHandle"/> is 0, the mesh's origin at the fingers' middle.
    /// </summary>
    public static readonly HandGrip Guitar = new(GripKind.WrapThumbAlong, 0.019f, 70f, 0f);

    /// <summary>
    /// A coaster's lap bar (#2585): an upright handle for each fist, palms facing each other, the thumb over the fingers as on a
    /// handlebar's bar end. The handles are built where the hands of a seated rider are (<c>HumanMeshBuilder.LapBarHandles</c>).
    /// </summary>
    public static readonly HandGrip LapBar = new(GripKind.Wrap, 0.016f, 20f, 0f);

    /// <summary>
    /// A drumstick's grip (#2560): the fist round the stick a hand's width from its butt, the thumb closing over the fingers as on a hammer.
    /// The stick is authored as a tube of this radius (<c>JazzInstruments</c>), its origin at the fingers' middle, +Y towards the tip.
    /// </summary>
    public static readonly HandGrip Stick = new(GripKind.Wrap, 0.0075f, 50f, 0f);

    /// <summary>
    /// A rolling case's handle: its bar lies fore and aft in the hanging hand, square to the forearm (four wheels under it, pushed along upright). The bar's
    /// middle is the object's origin along its axis.
    /// </summary>
    public static readonly HandGrip Case = new(GripKind.Wrap, 0.012f, 0f, 0f);

    /// <summary>A luggage trolley's upright, held with the palms facing each other: upright while the forearm slopes down by the angle the hand
    /// gives back. (Past 20 degrees the thumb goes through the upright on its way over the fingers.)</summary>
    public static readonly HandGrip Cart = new(GripKind.Wrap, 0.013f, -18f, 0f);

    /// <summary>A marshaller's wand (#2818), held like a torch by its dark handle: the origin at the fingers' middle, +Y towards the lit end.</summary>
    public static readonly HandGrip Wand = new(GripKind.Wrap, 0.015f, 50f, 0f);

    /// <summary>
    /// A drag lift's stem (#3383), leaning forward past the rider's side, the fist round it at the chest. Two riders share a T-bar's: the angle across
    /// the palm sets how the forearm comes to it, and so the height, which keeps their two fists apart.
    /// </summary>
    public static readonly HandGrip StemLow = new(GripKind.Wrap, 0.014f, 12f, 0f), StemHigh = new(GripKind.Wrap, 0.014f, 45f, 0f);
    /// <summary>A ski pole's grip (#3383): upright beside the hip in a hand whose forearm slopes a little down, palms facing each other, the thumb
    /// over the fingers. The origin at the fingers' middle, +Y up the pole.</summary>
    public static readonly HandGrip SkiPole = new(GripKind.Wrap, 0.014f, -16f, 0f);
    /// <summary>A thumbs-up (#3291): a closed fist (a thin handle that is not there) with the thumb straight out on its thumb side.</summary>
    public static readonly HandGrip ThumbsUp = new(GripKind.WrapThumbAlong, 0.003f, 0f, 0f);

    /// <summary>The grip a look's <see cref="GripId"/> stands for.</summary>
    public static HandGrip Of(GripId id) => id switch
    {
        GripId.Microphone or GripId.MicrophoneOther => Microphone,
        GripId.LapBar => LapBar,
        GripId.Case => Case,
        GripId.Cart => Cart,
        GripId.Guitar => Guitar,
        GripId.Stick => Stick,
        GripId.Wand => Wand,
        GripId.StemRight => StemLow,
        GripId.StemLeft => StemHigh,
        GripId.SkiPoles => SkiPole,
        GripId.ThumbsUp => ThumbsUp,
        _ => Sword,
    };

    /// <summary>Whether the fist of <paramref name="id"/> is built on a hand: the sword, the trolley, the lap bar, the drumstick, the wand and the ski poles on both, the microphone
    /// and the case on the item hand alone (the rig's left, <paramref name="left"/>), the guitar on the fretting hand alone (the figure's left, the rig's right), a drag lift's stem on the hand it is beside.</summary>
    public static bool Closes(GripId id, bool left) => id switch
    {
        GripId.Sword or GripId.Cart or GripId.LapBar or GripId.Stick or GripId.Wand or GripId.SkiPoles => true,
        GripId.Microphone or GripId.Case or GripId.StemRight or GripId.ThumbsUp => left,
        GripId.Guitar or GripId.MicrophoneOther or GripId.StemLeft => !left,
        _ => false,
    };

    public readonly GripKind Kind;
    /// <summary>The handle's radius where the fingers sit, metres (the item mesh's grip tube).</summary>
    public readonly float HandleRadius;
    /// <summary>Angle of the handle's axis from the hand's thumb side towards its direction, degrees.</summary>
    public readonly float DiagonalDeg;
    /// <summary>Along the object (its own axis, towards the working end) where the middle of the four fingers sits, metres from the mesh origin.</summary>
    public readonly float AtHandle;
    /// <summary>Radius of a finger's ring: the handle plus half a finger.</summary>
    public readonly float RingRadius;
    /// <summary>The handle's axis (towards the working end), in the hand's coordinates: thumb side and forward.</summary>
    public readonly Vector3 Axis;
    /// <summary>The direction the fingers leave the knuckles in: perpendicular to the axis in the palm's plane.</summary>
    public readonly Vector3 Finger;

    private HandGrip(GripKind kind, float handleRadius, float diagonalDeg, float atHandle)
    {
        Kind = kind;
        HandleRadius = handleRadius;
        DiagonalDeg = diagonalDeg;
        AtHandle = atHandle;
        RingRadius = handleRadius + FingerThick * 0.5f;
        float phi = diagonalDeg * MathF.PI / 180f;
        Axis = new Vector3(MathF.Cos(phi), MathF.Sin(phi), 0f);
        Finger = new Vector3(-MathF.Sin(phi), MathF.Cos(phi), 0f);
    }

    /// <summary>The knuckle row's middle: past the palm's end, a hair above its plane so the handle clears the palm.</summary>
    public static Vector3 Knuckles => new(0f, 0.082f, 0.006f);

    /// <summary>The ring centre at the middle of the four fingers: the handle's axis passes through it.</summary>
    public Vector3 Centre => Knuckles + new Vector3(0f, 0f, RingRadius);

    /// <summary>Where along the handle (towards the working end) finger <paramref name="i"/> (0 index, 3 little) sits from the middle, metres.</summary>
    public static float Offset(int i) => (1.5f - i) * 0.0168f;

    /// <summary>The ring centre of finger <paramref name="i"/>.</summary>
    public Vector3 RingCentre(int i) => Centre + Axis * Offset(i);

    /// <summary>
    /// The points a finger's ring is built through: <see cref="Segments"/> + 1 of them, from the knuckle round the handle, the vertices of a polygon
    /// whose flat sides touch the finger's own circle (so a straight box between two of them lies at <see cref="RingRadius"/> from the axis).
    /// </summary>
    public void RingPoints(int i, Span<Vector3> points) => RingPoints(i, points, FingerThick);

    /// <summary>The same for a finger <paramref name="thick"/> thick (a paw's): its inner face stays on the handle, its centre line moves out, the axis is the same.</summary>
    public void RingPoints(int i, Span<Vector3> points, float thick)
    {
        float ring = HandleRadius + thick * 0.5f;
        float step = Wrap / Segments, vertexRadius = ring / MathF.Cos(step * 0.5f);
        var c = RingCentre(i);
        var f = Finger;
        var n = new Vector3(0f, 0f, 1f);
        for (int k = 0; k <= Segments; k++)
        {
            float a = k * step;
            points[k] = c + (f * MathF.Sin(a) - n * MathF.Cos(a)) * vertexRadius;
        }
    }

    /// <summary>
    /// The thumb's path, three points: for <see cref="GripKind.Wrap"/> from its root on the palm's thumb side, over the index finger, over the middle
    /// finger; for <see cref="GripKind.WrapThumbAlong"/> from the root to the handle's surface on the open side of the fingers' ring, then along
    /// the handle towards the working end.
    /// </summary>
    public void ThumbPoints(Span<Vector3> points)
    {
        var f = Finger;
        var n = new Vector3(0f, 0f, 1f);
        points[0] = new Vector3(0.026f, 0.048f, 0.012f);
        if (Kind == GripKind.WrapThumbAlong)
        {
            var dir = f * MathF.Sin(ThumbAlongAt) - n * MathF.Cos(ThumbAlongAt);
            var on = RingCentre(0) + dir * (HandleRadius + ThumbRadius);
            points[1] = on;
            points[2] = on + Axis * ThumbAlongReach;
            return;
        }
        float over = RingRadius + FingerThick * 0.5f + ThumbRadius;
        const float a = 3.6f;
        var d = f * MathF.Sin(a) - n * MathF.Cos(a);
        points[1] = RingCentre(0) + d * over;
        points[2] = RingCentre(1) + d * over;
    }

    /// <summary>The distance from a point to the handle's axis (a line through <see cref="Centre"/> along <see cref="Axis"/>).</summary>
    public float DistanceToAxis(Vector3 p)
    {
        var d = p - Centre;
        var along = Axis * Vector3.Dot(d, Axis);
        return (d - along).Length();
    }

    /// <summary>The palm's box in hand coordinates (centre and half extents), for the clearance check: the 0.068 x 0.072 x 0.028 box <c>Hand</c> builds.</summary>
    public static (Vector3 Centre, Vector3 Half) PalmBox => (new Vector3(0f, 0.042f, 0f), new Vector3(0.034f, 0.036f, 0.014f));
}
