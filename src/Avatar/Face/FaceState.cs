namespace UnitSport.Avatar.Face;

// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests).

/// <summary>
/// Eyes drawn as something else: crosses, hearts, spirals, closed happy arcs, a wink; since #2168
/// the anime set: sparkling, tight shut <c>&gt; &lt;</c>, smug half-lids, blank white circles, dots,
/// flat lines, teary, stars, half-lidded, angry and sad lid cuts, big. <b>Append only</b> (the shader
/// reads the number). Sparkle, Smug, Teary, Half, Angry, Sad and Big are eyes that still blink and glance.
/// </summary>
public enum FaceEyes { Normal, Cross, Hearts, Spirals, Happy, Wink, Sparkle, Tight, Smug, Blank, Dot, Flat, Teary, Star, Half, Angry, Sad, Big }

/// <summary>
/// A drawn mouth (#2168) over the genome's own: <see cref="Auto"/> is the parametric one (the genome's
/// shape bent by smile, opened by jaw); the others are fixed shapes from the anime sheet.
/// <b>Append only</b> (the shader reads the number).
/// </summary>
public enum FaceMouth { Auto, Laugh, Shark, Wail, Wavy, WavyOpen, Pout, Tongue, Yawn, Grin, Flat, Cat, Scream, Smirk, O,
    /// <summary>#2556: a roar: a wide D with the top teeth, a deep jaw, the tongue low.</summary>
    Roar,
    /// <summary>#2556: a held note: a round open mouth, the top teeth, the tongue.</summary>
    Belt,
    /// <summary>#2556: a snarl: the lip curled up on one side, bared teeth.</summary>
    Snarl }

/// <summary>Marks drawn over the face (#2168), bits the shader reads. <b>Append only.</b></summary>
[System.Flags]
public enum FaceFx
{
    None = 0,
    /// <summary>A hatched blush band across both cheeks and the nose.</summary>
    FullBlush = 1,
    /// <summary>A sweat drop at the temple.</summary>
    Sweat = 2,
    /// <summary>One tear under an eye.</summary>
    Tear = 4,
    /// <summary>Tears streaming from both eyes.</summary>
    Streams = 8,
    /// <summary>An anger vein on the forehead.</summary>
    Vein = 16,
    /// <summary>Gloom lines down the forehead.</summary>
    Gloom = 32,
    /// <summary>Blue lines down the face (cold).</summary>
    Pale = 64,
    /// <summary>Green lines down the face (nauseous).</summary>
    Green = 128,
    /// <summary>No brows at all.</summary>
    NoBrows = 256,
}

/// <summary>
/// A face's mood: a <see cref="FaceState"/> to ease towards (<see cref="FaceExpressions.Of"/>).
/// <b>Append only</b>: it will be replicated. Laughing onwards are #2168's, after the anime sheet.
/// </summary>
public enum FaceExpression
{
    Neutral, Happy, Joy, Sad, Angry, Surprised, Pain, Sleepy, Dizzy, Love, Wink, Focused, Unsure, Rock, Out,
    Laughing, Excited, InLove, Embarrassed, Smug, Furious, Crying, Pleading, Shocked, Terrified, Nervous, Confused,
    Deadpan, Determined, Pouting, Disgusted, Mischievous, KnockedOut, Cold, Exhausted, Whistling, Thinking, Blep,
    Starstruck, Nauseous, Proud,
    /// <summary>#2556 stage faces, from the measured concert clusters: a full scream, a held note, a snarl.</summary>
    Scream, Belt, Snarl,
    /// <summary>#2552: serene, for a calm song: lids softly lowered (still blinking), a small closed smile.</summary>
    Calm,
}

/// <summary>
/// What a face is doing (#657): a small expression vector shaped like the ARKit / VRM blendshapes
/// it will one day be fed from (mic, webcam, VR face tracking), so any of them maps onto it. The
/// shader reads it as four instance uniforms (<see cref="Eyes"/>, <see cref="Mouth"/>,
/// <see cref="Mood"/>, <see cref="Extra"/>); blinking and glances it adds by itself on top.
/// </summary>
public struct FaceState
{
    /// <summary>Each eye 0 shut .. 1 open (the viewer's left, then right), times the shader's own blink.</summary>
    public float OpenL, OpenR;
    /// <summary>Where the eyes look, −1..1 (x the viewer's right, y down), plus the shader's glances.</summary>
    public float GazeX, GazeY;
    /// <summary>−1 a frown .. 1 a smile.</summary>
    public float Smile;
    /// <summary>0 shut .. 1 wide open.</summary>
    public float Jaw;
    /// <summary>−1 pursed (an "oo") .. 1 stretched wide (an "ee").</summary>
    public float Wide;
    /// <summary>
    /// −1 knitted down (anger) .. 1 raised (surprise). Raised with a frown (<see cref="Smile"/> &lt; 0)
    /// the inner ends lift too: worried, sad brows (#2168).
    /// </summary>
    public float Brow;
    /// <summary>0..1 blush over the face's own.</summary>
    public float Blush;
    /// <summary>0..1: the eyes narrowed.</summary>
    public float Squint;
    public FaceEyes Special;
    /// <summary>A drawn mouth shape over the parametric one (#2168).</summary>
    public FaceMouth MouthKind;
    /// <summary>Marks over the face: blush band, sweat, tears, vein, gloom, tints (#2168).</summary>
    public FaceFx Fx;
    /// <summary>−1..1: the viewer's right brow up and the left down (a sly, quizzical look), or the other way.</summary>
    public float BrowSkew;

    public static FaceState Neutral => new() { OpenL = 1f, OpenR = 1f };

    /// <summary>From <paramref name="a"/> to <paramref name="b"/> by <paramref name="t"/>; the special eyes, the mouth kind and the marks switch halfway.</summary>
    public static FaceState Lerp(in FaceState a, in FaceState b, float t) => new()
    {
        OpenL = L(a.OpenL, b.OpenL, t), OpenR = L(a.OpenR, b.OpenR, t),
        GazeX = L(a.GazeX, b.GazeX, t), GazeY = L(a.GazeY, b.GazeY, t),
        Smile = L(a.Smile, b.Smile, t), Jaw = L(a.Jaw, b.Jaw, t), Wide = L(a.Wide, b.Wide, t),
        Brow = L(a.Brow, b.Brow, t), Blush = L(a.Blush, b.Blush, t), Squint = L(a.Squint, b.Squint, t),
        Special = t < 0.5f ? a.Special : b.Special,
        MouthKind = t < 0.5f ? a.MouthKind : b.MouthKind,
        Fx = t < 0.5f ? a.Fx : b.Fx,
        BrowSkew = L(a.BrowSkew, b.BrowSkew, t),
    };

    private static float L(float a, float b, float t) => a + (b - a) * t;

    /// <summary>The three uniforms' values, each a vec4: eyes (open L, open R, gaze x, gaze y).</summary>
    public (float, float, float, float) Eyes => (OpenL, OpenR, GazeX, GazeY);

    /// <summary>Mouth and brow: (smile, jaw, wide, brow).</summary>
    public (float, float, float, float) Mouth => (Smile, Jaw, Wide, Brow);

    /// <summary>Mood: (blush, squint, special eyes, the blink seed's offset, here 0).</summary>
    public (float, float, float, float) Mood => (Blush, Squint, (float)Special, 0f);

    /// <summary>Extra (#2168): (mouth kind, the marks' bits, brow skew, spare 0).</summary>
    public (float, float, float, float) Extra => ((float)MouthKind, (float)(int)Fx, BrowSkew, 0f);
}

/// <summary>The expressions, and which an emote or a state shows.</summary>
public static class FaceExpressions
{
    /// <summary>The face <paramref name="e"/> eases towards; gaze stays where the caller puts it.</summary>
    public static FaceState Of(FaceExpression e)
    {
        var s = FaceState.Neutral;
        // #2168: the recipes follow an anime expression sheet. Raised brows with a frown draw worried,
        // inner-up brows. "head fx": what phase B draws above the head.
        switch (e)
        {
            case FaceExpression.Happy: s.Smile = 0.75f; s.Brow = 0.25f; break;
            case FaceExpression.Joy: s.Smile = 1f; s.Jaw = 0.55f; s.Brow = 0.5f; s.Special = FaceEyes.Happy; s.Blush = 0.4f; break;
            case FaceExpression.Sad:   // head fx: none
                s.Smile = -0.7f; s.Brow = 0.5f; s.Special = FaceEyes.Sad; s.GazeY = 0.4f; s.Fx = FaceFx.Tear; break;
            case FaceExpression.Angry:   // head fx: steam
                s.Smile = -0.6f; s.Brow = -1f; s.Squint = 0.2f; s.Wide = 0.3f; s.Special = FaceEyes.Angry; s.Fx = FaceFx.Vein; break;
            case FaceExpression.Surprised:   // head fx: exclaim
                s.Jaw = 0.6f; s.Wide = -0.6f; s.Brow = 1f; s.Special = FaceEyes.Big; s.MouthKind = FaceMouth.O; break;
            case FaceExpression.Pain: s.Smile = -0.6f; s.Jaw = 0.3f; s.Wide = 0.8f; s.Brow = -0.6f; s.Squint = 1f; s.Special = FaceEyes.Tight; break;
            case FaceExpression.Sleepy:   // head fx: zzz
                s.Special = FaceEyes.Half; s.Brow = -0.1f; s.MouthKind = FaceMouth.Yawn; s.Jaw = 0.5f; break;
            case FaceExpression.Dizzy:   // head fx: dizzy stars
                s.Special = FaceEyes.Spirals; s.Jaw = 0.4f; s.Smile = -0.4f; s.Brow = 0.5f; s.MouthKind = FaceMouth.WavyOpen; break;
            case FaceExpression.Love:   // head fx: hearts
                s.Special = FaceEyes.Hearts; s.Smile = 0.8f; s.Blush = 1f; s.Brow = 0.3f; break;
            case FaceExpression.Wink: s.Special = FaceEyes.Wink; s.Smile = 0.6f; s.Brow = 0.2f; break;
            case FaceExpression.Focused: s.Squint = 0.4f; s.Brow = -0.3f; s.Smile = 0.1f; break;
            case FaceExpression.Unsure: s.Smile = -0.25f; s.Brow = 0.8f; s.Wide = -0.3f; s.GazeY = -0.3f; break;   // head fx: question
            case FaceExpression.Rock: s.Jaw = 0.8f; s.Wide = 0.4f; s.Brow = -0.7f; s.Squint = 0.8f; break;   // head fx: notes
            case FaceExpression.Out: s.Special = FaceEyes.Cross; s.Jaw = 0.35f; s.Smile = -0.3f; break;   // head fx: dizzy stars

            case FaceExpression.Laughing:   // head fx: none
                s.Special = FaceEyes.Happy; s.Brow = 0.6f; s.MouthKind = FaceMouth.Laugh; s.Smile = 1f; s.Jaw = 0.8f; s.Blush = 0.7f; break;
            case FaceExpression.Excited:   // head fx: sparkles
                s.Special = FaceEyes.Sparkle; s.Brow = 0.8f; s.MouthKind = FaceMouth.Laugh; s.Smile = 1f; s.Jaw = 0.8f; break;
            case FaceExpression.InLove:   // head fx: hearts
                s.Special = FaceEyes.Hearts; s.Brow = 0.6f; s.Smile = 0.9f; s.Jaw = 0.15f; s.Blush = 1f; s.Fx = FaceFx.FullBlush; break;
            case FaceExpression.Embarrassed:   // head fx: none
                s.Special = FaceEyes.Tight; s.Brow = 0.6f; s.Smile = -0.4f; s.MouthKind = FaceMouth.Wavy; s.Blush = 1f;
                s.Fx = FaceFx.FullBlush | FaceFx.Sweat; break;
            case FaceExpression.Smug:   // head fx: none
                s.Special = FaceEyes.Smug; s.GazeX = 0.6f; s.Brow = 0.1f; s.BrowSkew = 0.7f; s.MouthKind = FaceMouth.Smirk; s.Smile = 0.6f; break;
            case FaceExpression.Furious:   // head fx: steam
                s.Special = FaceEyes.Blank; s.Brow = -1f; s.MouthKind = FaceMouth.Shark; s.Smile = -0.5f; s.Jaw = 0.9f; s.Fx = FaceFx.Vein; break;
            case FaceExpression.Crying:   // head fx: none
                s.Special = FaceEyes.Tight; s.Brow = 0.8f; s.Smile = -1f; s.MouthKind = FaceMouth.Wail; s.Jaw = 0.8f; s.Fx = FaceFx.Streams; break;
            case FaceExpression.Pleading:   // head fx: none
                s.Special = FaceEyes.Teary; s.Brow = 0.8f; s.Smile = -0.5f; s.MouthKind = FaceMouth.Wavy; s.Blush = 0.8f; s.GazeY = -0.2f; break;
            case FaceExpression.Shocked:   // head fx: shock lines, exclaim
                s.Special = FaceEyes.Blank; s.Brow = 1f; s.MouthKind = FaceMouth.Scream; s.Jaw = 1f; s.Fx = FaceFx.Sweat; break;
            case FaceExpression.Terrified:   // head fx: shock lines
                s.Special = FaceEyes.Blank; s.Brow = 0.9f; s.Smile = -0.8f; s.MouthKind = FaceMouth.WavyOpen; s.Jaw = 0.6f;
                s.Fx = FaceFx.Gloom | FaceFx.Sweat; break;
            case FaceExpression.Nervous:   // head fx: none
                s.GazeX = -0.7f; s.Brow = 0.7f; s.Smile = -0.4f; s.MouthKind = FaceMouth.Wavy; s.Fx = FaceFx.Sweat; break;
            case FaceExpression.Confused:   // head fx: question
                s.Special = FaceEyes.Dot; s.Brow = 0.2f; s.BrowSkew = 0.8f; s.MouthKind = FaceMouth.Wavy; s.Smile = -0.2f; break;
            case FaceExpression.Deadpan:   // head fx: none
                s.Special = FaceEyes.Flat; s.MouthKind = FaceMouth.Flat; s.Brow = -0.1f; break;
            case FaceExpression.Determined:   // head fx: sparkles
                s.Special = FaceEyes.Sparkle; s.Brow = -1f; s.Squint = 0.1f; s.MouthKind = FaceMouth.Grin; s.Smile = 0.6f; break;
            case FaceExpression.Pouting:   // head fx: steam
                s.Special = FaceEyes.Angry; s.Brow = 0.6f; s.Smile = -0.6f; s.MouthKind = FaceMouth.Pout; s.Blush = 0.8f; break;
            case FaceExpression.Disgusted:   // head fx: none
                s.Special = FaceEyes.Smug; s.Brow = -0.9f; s.Smile = -0.6f; s.MouthKind = FaceMouth.WavyOpen; s.Jaw = 0.4f; s.Fx = FaceFx.Gloom; break;
            case FaceExpression.Mischievous:   // head fx: sparkles
                s.Special = FaceEyes.Smug; s.GazeX = 0.6f; s.Brow = 0.1f; s.BrowSkew = -0.7f; s.MouthKind = FaceMouth.Cat; s.Smile = 0.6f; break;
            case FaceExpression.KnockedOut:   // head fx: dizzy stars
                s.Special = FaceEyes.Cross; s.MouthKind = FaceMouth.Tongue; s.Jaw = 0.2f; s.Fx = FaceFx.NoBrows; break;
            case FaceExpression.Cold:   // head fx: snow
                s.Brow = 0.6f; s.Smile = -0.3f; s.Squint = 0.2f; s.MouthKind = FaceMouth.Grin; s.Fx = FaceFx.Pale; break;
            case FaceExpression.Exhausted:   // head fx: none
                s.Special = FaceEyes.Half; s.Brow = 0.5f; s.Smile = -0.3f; s.Jaw = 0.6f; s.Wide = 0.4f; s.Fx = FaceFx.Sweat; break;
            case FaceExpression.Whistling:   // head fx: notes
                s.Special = FaceEyes.Happy; s.Brow = 0.4f; s.MouthKind = FaceMouth.O; s.Jaw = 0f; s.Wide = -1f; break;
            case FaceExpression.Thinking:   // head fx: question
                s.GazeX = 0.7f; s.GazeY = -0.8f; s.Brow = 0.1f; s.BrowSkew = 0.7f; s.MouthKind = FaceMouth.Flat; break;
            case FaceExpression.Blep:   // head fx: none
                s.MouthKind = FaceMouth.Tongue; s.Smile = 0.3f; s.Brow = 0.2f; break;
            case FaceExpression.Starstruck:   // head fx: sparkles
                s.Special = FaceEyes.Star; s.Brow = 0.8f; s.MouthKind = FaceMouth.Laugh; s.Smile = 1f; s.Jaw = 0.7f; s.Blush = 0.5f; break;
            case FaceExpression.Nauseous:   // head fx: none
                s.Brow = 0.5f; s.Smile = -0.6f; s.Squint = 0.3f; s.MouthKind = FaceMouth.Wavy; s.Fx = FaceFx.Green; break;
            case FaceExpression.Proud:   // head fx: sparkles
                s.Special = FaceEyes.Happy; s.Brow = 0.7f; s.MouthKind = FaceMouth.Grin; s.Smile = 0.8f; break;

            // #2556, from the stage clusters (jawOpen / mouthLowerDown ~0.7, brows up, eyes narrowed by the shadow)
            case FaceExpression.Scream:   // head fx: none
                s.Special = FaceEyes.Big; s.Brow = 1f; s.Jaw = 1f; s.Smile = 0.2f; s.Squint = 0.1f; s.MouthKind = FaceMouth.Roar; break;
            case FaceExpression.Belt:   // head fx: notes
                s.Special = FaceEyes.Half; s.Brow = 0.7f; s.Smile = -0.3f; s.Jaw = 0.85f; s.MouthKind = FaceMouth.Belt; break;
            case FaceExpression.Snarl:   // head fx: none
                s.Special = FaceEyes.Angry; s.Brow = -0.9f; s.Squint = 0.4f; s.Jaw = 0.5f; s.Smile = -0.2f; s.MouthKind = FaceMouth.Snarl; break;

            // #2552: held long, so no special eyes: the lids are only lowered and it still blinks
            case FaceExpression.Calm:   // head fx: none
                s.OpenL = s.OpenR = 0.5f; s.GazeY = 0.35f; s.Smile = 0.55f; s.Wide = -0.3f; s.Brow = 0.4f; s.Blush = 0.35f; break;
        }
        return s;
    }

    /// <summary>
    /// What emote <paramref name="index"/> of the wheel's catalog (<c>HumanMeshBuilder.EmoteTable</c>,
    /// append only) shows: the gestures by name, the dances happy or joyful in turn.
    /// </summary>
    public static FaceExpression ForEmote(int index) => index switch
    {
        0 => FaceExpression.Happy,      // wave
        1 => FaceExpression.Joy,        // cheer
        2 => FaceExpression.Focused,    // salute
        3 => FaceExpression.Unsure,     // shrug
        4 => FaceExpression.Happy,      // clap
        5 => FaceExpression.Wink,       // dab
        6 => FaceExpression.Joy,        // fist pump
        7 or 8 => FaceExpression.Rock,  // headbang, air guitar
        9 => FaceExpression.Happy,      // arm wave
        29 => FaceExpression.Love,      // rat dance
        < 0 => FaceExpression.Neutral,
        // a dance lasts minutes: plain happy, whose eyes still blink and glance (#802: Joy's arcs and
        // Wink's shut eye held for a whole dance froze them); with music near it follows the song instead
        _ => FaceExpression.Happy,
    };

    /// <summary>The wheel's first dance (page 2 onwards, <c>HumanMeshBuilder.EmotesPerPage</c>); below it the gestures.</summary>
    public const int FirstDanceEmote = 10;

    /// <summary>
    /// Whether emote <paramref name="index"/> is a dance whose face follows the music near it
    /// (<see cref="DanceFace"/>, #802), as the radio's own dance does: not the gestures, and not the
    /// rat dance, which keeps its hearts.
    /// </summary>
    public static bool FollowsMusic(int index) => index >= FirstDanceEmote && index != 29;

    /// <summary>How long a hit's grimace lasts, s.</summary>
    public const float PainSeconds = 0.7f;
}
