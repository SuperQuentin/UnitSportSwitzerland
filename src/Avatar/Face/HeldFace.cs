namespace UnitSport.Avatar.Face;

// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests).

/// <summary>
/// What a face puts over the head (#2168, phase B): small pixel billboards (<c>Avatar.Face.HeadFxNode</c>).
/// Bits, so a face can show two (Shocked: the lines and a "!"). <b>Append only</b> (the shader's glyph rows).
/// </summary>
[System.Flags]
public enum HeadFx
{
    None = 0,
    Exclaim = 1,
    Question = 2,
    Zzz = 4,
    Hearts = 8,
    Steam = 16,
    Sparkles = 32,
    Notes = 64,
    Snow = 128,
    DizzyStars = 256,
    ShockLines = 512,
}

/// <summary>
/// The face a player picks (#2168): on the emote wheel's Faces pages, replicated as
/// <c>FootPlayer.HeldFace</c> (a <see cref="FaceExpression"/>, 0 Neutral = none), shown for its
/// <see cref="LifeOf"/> and then let go. The pages, the names, the lifetimes, what each face puts over the
/// head, and which face wins.
/// </summary>
public static class HeldFaces
{
    /// <summary>The last expression there is: a replicated number past it draws as none.</summary>
    public const FaceExpression Last = FaceExpression.Calm;

    /// <summary>How long a picked face shows before it eases back to none, s.</summary>
    public const double LifeSeconds = 6.0;

    /// <summary>
    /// How long <paramref name="e"/> shows, s: <see cref="LifeSeconds"/>, a start shorter (a gasp is
    /// over fast), dozing and lying knocked out longer.
    /// </summary>
    public static double LifeOf(FaceExpression e) => e switch
    {
        FaceExpression.Surprised or FaceExpression.Shocked => 3.0,
        FaceExpression.Sleepy or FaceExpression.KnockedOut => 10.0,
        _ => LifeSeconds,
    };

    /// <summary>
    /// Whether <paramref name="e"/>, picked at <paramref name="pickedAt"/> (game clock), has had its time
    /// at <paramref name="now"/>. No face never expires. A new pick, the same face or another, restarts it.
    /// </summary>
    public static bool Expired(FaceExpression e, double pickedAt, double now) =>
        e != FaceExpression.Neutral && now - pickedAt >= LifeOf(e);

    /// <summary>All expressions, so a held number reads safely whatever a peer sent.</summary>
    public static FaceExpression Clamp(int value) =>
        value > 0 && value <= (int)Last ? (FaceExpression)value : FaceExpression.Neutral;

    /// <summary>The wheel's Faces pages (ten slots each), grouped by feel; Neutral first, at the top of the first.</summary>
    public static readonly string[] PageNames = { "Faces: happy", "Faces: cheeky", "Faces: sad & mad", "Faces: shocked", "Faces: worn out" };

    /// <summary>The faces of each page in slot order (the first at the top, clockwise). Every expression once.</summary>
    public static readonly FaceExpression[][] Pages =
    {
        new[] { FaceExpression.Neutral, FaceExpression.Happy, FaceExpression.Joy, FaceExpression.Laughing, FaceExpression.Excited,
            FaceExpression.Proud, FaceExpression.Starstruck, FaceExpression.Love, FaceExpression.InLove, FaceExpression.Calm },
        new[] { FaceExpression.Wink, FaceExpression.Smug, FaceExpression.Mischievous, FaceExpression.Blep, FaceExpression.Whistling,
            FaceExpression.Rock, FaceExpression.Determined, FaceExpression.Deadpan, FaceExpression.Belt },
        new[] { FaceExpression.Sad, FaceExpression.Crying, FaceExpression.Pleading, FaceExpression.Pouting, FaceExpression.Angry,
            FaceExpression.Furious, FaceExpression.Disgusted, FaceExpression.Embarrassed, FaceExpression.Snarl },
        new[] { FaceExpression.Surprised, FaceExpression.Shocked, FaceExpression.Terrified, FaceExpression.Nervous, FaceExpression.Unsure,
            FaceExpression.Confused, FaceExpression.Thinking, FaceExpression.Focused, FaceExpression.Scream },
        new[] { FaceExpression.Pain, FaceExpression.Exhausted, FaceExpression.Sleepy, FaceExpression.Cold, FaceExpression.Nauseous,
            FaceExpression.Dizzy, FaceExpression.Out, FaceExpression.KnockedOut },
    };

    /// <summary>The page and slot <paramref name="e"/> is on.</summary>
    public static (int Page, int Slot) Where(FaceExpression e)
    {
        for (int p = 0; p < Pages.Length; p++)
        {
            int s = System.Array.IndexOf(Pages[p], e);
            if (s >= 0) return (p, s);
        }
        return (0, 0);
    }

    /// <summary>A face's name for the wheel: "In love", "Knocked out", Neutral "No face".</summary>
    public static string Name(FaceExpression e) => e switch
    {
        FaceExpression.Neutral => "No face",
        FaceExpression.Out => "Seeing stars",
        FaceExpression.Rock => "Rocking",
        FaceExpression.Love => "Lovely",
        FaceExpression.InLove => "In love",
        FaceExpression.KnockedOut => "Knocked out",
        FaceExpression.Belt => "Belting",
        _ => e.ToString(),
    };

    /// <summary>What <paramref name="e"/> puts over the head (the <c>// head fx:</c> notes of <see cref="FaceExpressions.Of"/>).</summary>
    public static HeadFx HeadFxOf(FaceExpression e) => e switch
    {
        FaceExpression.Angry or FaceExpression.Furious or FaceExpression.Pouting => HeadFx.Steam,
        FaceExpression.Surprised => HeadFx.Exclaim,
        FaceExpression.Sleepy => HeadFx.Zzz,
        FaceExpression.Dizzy or FaceExpression.Out or FaceExpression.KnockedOut => HeadFx.DizzyStars,
        FaceExpression.Love or FaceExpression.InLove => HeadFx.Hearts,
        FaceExpression.Unsure or FaceExpression.Confused or FaceExpression.Thinking => HeadFx.Question,
        FaceExpression.Rock or FaceExpression.Whistling or FaceExpression.Belt => HeadFx.Notes,
        FaceExpression.Excited or FaceExpression.Determined or FaceExpression.Mischievous or FaceExpression.Starstruck
            or FaceExpression.Proud => HeadFx.Sparkles,
        FaceExpression.Shocked => HeadFx.ShockLines | HeadFx.Exclaim,
        FaceExpression.Terrified => HeadFx.ShockLines,
        FaceExpression.Cold => HeadFx.Snow,
        _ => HeadFx.None,
    };

    /// <summary>
    /// Which face a walker shows (#2168): knocked out or down (<paramref name="knockedOut"/>,
    /// <paramref name="downed"/>) for its moment, then the held face, then <paramref name="below"/> (an
    /// emote's, the dance's, a selfie's, or none). A blow's grimace goes over all of it in
    /// <c>FaceAnimator.Step</c>.
    /// </summary>
    public static FaceExpression Mood(bool knockedOut, bool downed, FaceExpression held, FaceExpression below) =>
        knockedOut ? FaceExpression.Out
        : downed ? FaceExpression.Pain
        : held != FaceExpression.Neutral ? held
        : below;

    /// <summary>Whether a held face is what shows, so the dance's face to the music (<c>DanceFace</c>) stands aside.</summary>
    public static bool HeldShows(bool knockedOut, bool downed, FaceExpression held) =>
        !knockedOut && !downed && held != FaceExpression.Neutral;
}
