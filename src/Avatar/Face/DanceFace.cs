using System;
using UnitSport.Audio.Cd;
using UnitSport.Audio.Cd.Motion;

namespace UnitSport.Avatar.Face;

// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, DanceFaceTests).

/// <summary>
/// The music as a dancer's face hears it (#728): what the CD's analysis says is happening now,
/// on the shared clock, so every peer draws the same face with nothing on the wire.
/// </summary>
/// <param name="Style">The CD's <c>MusicStyle</c> number (0 Pop, 1 Rock, 2 Electronic, 3 HipHop, 4 Chill, 5 Folk, 6 RatDance).</param>
/// <param name="Section">The section's kind: 0 calm, 1 groove, 2 peak, 3 chorus.</param>
/// <param name="Level">Loudness now, 0..1 of the song's own range.</param>
/// <param name="Kick">The hit now, 0..1, decaying.</param>
/// <param name="BarKick">1 on a bar's first beat, decaying; 0 on the others.</param>
/// <param name="Burst">1 as a new section starts, decaying over a second or two.</param>
/// <param name="Beat">The beat count from the bar's one, for alternating shapes.</param>
/// <param name="Bar">The bar count, for the once-in-a-while gestures.</param>
/// <param name="Floor">0 standing, 1 a breakdance power move or footwork, 2 the freeze.</param>
/// <param name="Voice">The singer's level now, 0..1 (#1153); -1 when the CD has no vocal analysis.</param>
/// <param name="Syllable">A sung syllable's onset, 0..1, decaying.</param>
/// <param name="Vowel">-1 "oo" .. +1 "ee".</param>
/// <param name="Aperture">The mouth's opening from the vocal's spectrum, 0..1 (v4); -1 on a v3 block, which falls back to the level and the vowel.</param>
/// <param name="Consonant">A consonant's high-band burst now, 0..1: the lips close for it (v4).</param>
/// <param name="Mood">The song's musical mood now (#2501, <see cref="SongMoodReader"/>); the default is neutral and changes nothing.</param>
/// <param name="Hold">0..1 through a long sung note, 0 outside one: a sad face closes its eyes on it.</param>
/// <param name="Phrase">A number that changes every phrase (two bars), so the expression varies instead of staying on one.</param>
public readonly record struct DanceHearing(int Style, int Section, float Level, float Kick, float BarKick, float Burst,
    int Beat, int Bar, int Floor, float Voice = -1f, float Syllable = 0f, float Vowel = 0f,
    float Aperture = -1f, float Consonant = 0f, SongMood Mood = default, float Hold = 0f, int Phrase = 0);

/// <summary>
/// A dancing face (#728): the expression follows the music instead of one fixed "happy". Calm
/// parts dream with the eyes half shut, a groove smiles, a peak grins wider and the mouth opens
/// on the kicks, a chorus sings along (the mouth shaping "oh" and "ee" a beat each); a new section
/// is a "wow", the bar's one lifts the brows. Each style has its own temper (rock snarls and
/// squints, hip-hop is cool and smirks, folk beams, chill floats), and each dancer a personality
/// from its seed (one sings along, one winks on the bar now and then, one blushes). Breaking, the
/// face concentrates, and the freeze holds a cool smirk.
/// </summary>
public static class DanceFace
{
    public static FaceState Target(in DanceHearing h, uint seed)
    {
        var s = FaceState.Neutral;
        float kick = Clamp01(h.Kick), level = Clamp01(h.Level);
        bool singer = (seed & 3u) == 0u, winker = (seed & 3u) == 1u, blusher = (seed >> 2 & 3u) == 0u;

        // the section sets the mood
        switch (h.Section)
        {
            case 0: // calm: dreaming along
                s.OpenL = s.OpenR = 0.45f; s.Smile = 0.35f; s.Brow = 0.1f; s.GazeY = 0.2f;
                break;
            case 2: // peak: a grin, the mouth opening on the hits
                s.Smile = 0.85f; s.Jaw = 0.15f + 0.45f * kick; s.Brow = 0.25f; s.Wide = 0.3f;
                break;
            case 3: // chorus: singing along, an "oh" on one beat and an "ee" on the next
                s.Smile = 0.6f; s.Brow = 0.45f;
                s.Jaw = 0.2f + 0.5f * level * (0.5f + 0.5f * kick);
                s.Wide = (h.Beat & 1) == 0 ? -0.5f : 0.6f;
                if (!singer) s.Jaw *= 0.5f;
                break;
            default: // groove
                s.Smile = 0.65f; s.Brow = 0.15f; s.Jaw = 0.08f * kick;
                break;
        }

        // each style's temper
        switch (h.Style)
        {
            case 1: // rock: a snarl and a squint on the big parts, the jaw dropping on the hits
                if (h.Section >= 2) { s.Smile = 0.1f; s.Brow = -0.6f; s.Squint = 0.6f; s.Jaw = 0.4f + 0.4f * kick; s.Wide = 0.4f; }
                break;
            case 2: // electronic: eyes shut in bliss on the kicks of a peak
                if (h.Section >= 2) { s.Special = kick > 0.6f ? FaceEyes.Happy : FaceEyes.Normal; s.Brow += 0.2f; }
                break;
            case 3: // hip-hop: cool, half-lidded, a smirk; the head nods do the rest
                s.Squint = Math.Max(s.Squint, 0.35f); s.Wide = Math.Max(s.Wide, 0.4f); s.Smile = Math.Min(s.Smile, 0.55f);
                if (h.Section < 3) s.Jaw *= 0.4f;
                break;
            case 4: // chill: floating, the eyes mostly closed
                s.OpenL = s.OpenR = Math.Min(s.OpenL, 0.35f); s.Jaw *= 0.3f;
                break;
            case 5: // folk: beaming
                s.Smile = Math.Max(s.Smile, 0.9f); s.Blush = Math.Max(s.Blush, 0.3f);
                break;
            case 6: // the rat dance: in love with the chess type beat
                s.Special = FaceEyes.Hearts; s.Smile = 0.8f; s.Blush = 0.6f;
                break;
        }

        // the song's mood (#2501): the eyes, brows and smile follow how it feels; the singing below still owns the mouth
        if (h.Floor == 0) Mood(ref s, h.Mood, kick, h.Hold, h.Phrase, seed);

        // the song's own singer (#1153): the mouth follows the voice instead of the kick. A singer
        // personality mouths every line, the others join the chorus and mumble the rest
        if (h.Voice >= 0f && h.Floor == 0)
            Sing(ref s, h.Voice, h.Syllable, h.Vowel, singer || h.Section == 3 ? 1f : 0.5f, h.Aperture, h.Consonant);

        // the bar's one lifts the brows; a hit narrows the eyes a little
        s.Brow = Math.Clamp(s.Brow + 0.35f * Clamp01(h.BarKick), -1f, 1f);
        s.Squint = Clamp01(s.Squint + 0.15f * kick);

        // personality
        if (blusher && h.Section >= 2) s.Blush = Math.Max(s.Blush, 0.5f);
        if (winker && s.Special == FaceEyes.Normal && h.Bar % 4 == 3 && h.Beat % 4 == 3) s.Special = FaceEyes.Wink;

        // breaking: concentration, then the freeze's cool smirk
        if (h.Floor == 1) { s.Special = FaceEyes.Normal; s.Squint = 0.5f; s.Brow = -0.3f; s.Smile = 0.1f; s.Jaw = 0.1f; s.Wide = 0.5f; }
        else if (h.Floor == 2) { s.Special = FaceEyes.Normal; s.Squint = 0.3f; s.Brow = 0.2f; s.Smile = 0.5f; s.Jaw = 0f; s.Wide = 0.7f; }

        // a new section: "wow", eyes wide, brows up, mouth open, fading as the burst does
        float wow = h.Floor == 0 ? Clamp01(h.Burst) : 0f;   // breaking, the concentration wins
        if (wow > 0.01f)
        {
            var surprised = FaceState.Neutral;
            surprised.Jaw = 0.6f; surprised.Wide = -0.6f; surprised.Brow = 1f;
            var special = s.Special;
            s = FaceState.Lerp(s, surprised, wow * 0.8f);
            if (wow < 0.5f) s.Special = special;
        }

        // nearly silent: the face rests
        if (level < 0.06f && h.Floor == 0) s = FaceState.Lerp(s, Calm(), 0.7f);
        return s;
    }

    /// <summary>
    /// The song's feel on the face (#2501), over whatever the section's face was: tender is soft eyes and a small smile, melancholic
    /// sad brows with the eyes closing on a long note, euphoric a wide grin, joyful a bright smile, intense effort, dreamy a drifting
    /// half-lidded gaze, calm a serene closed smile under lowered lids. Each feel has three looks, one per phrase for each dancer (<paramref name="phrase"/> and
    /// <paramref name="seed"/>), so it varies instead of staying on one. The jaw and the lips' width are set too: sing after it, and
    /// the voice owns the mouth again. A neutral mood changes nothing.
    /// </summary>
    public static void Mood(ref FaceState s, in SongMood mood, float kick, float hold, int phrase, uint seed)
    {
        if (mood.Feel == SongFeel.Neutral) return;
        uint v = DancePick.Hash(seed * 2654435761u ^ (uint)phrase * 40503u) % 3u;
        float e = Clamp01(mood.Energy), k = Clamp01(kick);
        var m = s;
        switch (mood.Feel)
        {
            case SongFeel.Tender:
                m.OpenL = m.OpenR = 0.6f; m.Smile = v == 2u ? 0.4f : 0.3f; m.Brow = 0.15f; m.GazeY = 0.15f;
                m.Blush = Math.Max(m.Blush, 0.25f); m.Jaw = 0f;
                if (v == 1u && e < 0.4f) m.Special = FaceEyes.Happy;   // eyes shut, content
                break;
            case SongFeel.Melancholic:
                m.Smile = -0.25f - 0.15f * (1f - e); m.Brow = 0.55f; m.Squint = 0.1f; m.Jaw = 0f;
                m.GazeY = v == 2u ? -0.3f : 0.3f;
                m.OpenL = m.OpenR = hold > 0.15f ? 0.1f : v == 1u ? 0.55f : 0.75f;   // shut on the long notes
                break;
            case SongFeel.Euphoric:
                m.Smile = 1f; m.Brow = 0.5f; m.Wide = 0.4f; m.Jaw = 0.3f + 0.3f * k; m.Blush = Math.Max(m.Blush, 0.3f);
                m.Special = v == 0u ? FaceEyes.Sparkle : v == 1u && k > 0.6f ? FaceEyes.Happy : FaceEyes.Normal;
                break;
            case SongFeel.Joyful:
                m.Smile = 0.85f; m.Brow = 0.3f; m.Blush = Math.Max(m.Blush, 0.2f); m.Jaw = Math.Max(m.Jaw, 0.1f);
                if (v == 1u && k > 0.6f) m.Special = FaceEyes.Happy;
                break;
            case SongFeel.Intense:
                m.Squint = 0.5f + 0.2f * k; m.Brow = -0.5f; m.Smile = v == 2u ? 0.3f : 0f; m.Wide = 0.3f; m.Jaw = 0.25f + 0.35f * k;
                if (v == 1u) m.Special = FaceEyes.Angry;
                break;
            case SongFeel.Calm:   // only the words say calm (#2552): the Calm face, lids lowered but still blinking
                m.OpenL = m.OpenR = v == 2u ? 0.5f : 0.6f; m.Smile = v == 1u ? 0.45f : 0.35f; m.Wide = -0.2f; m.Brow = 0.2f;
                m.GazeY = v == 2u ? -0.15f : 0.25f; m.Blush = Math.Max(m.Blush, 0.3f); m.Jaw = 0f; m.Squint = 0f;
                break;
            case SongFeel.Dreamy:
                m.OpenL = m.OpenR = 0.45f; m.GazeY = -0.25f; m.GazeX = (v - 1f) * 0.3f; m.Smile = 0.25f; m.Brow = 0.1f; m.Jaw = 0f;
                if (v == 2u) m.Special = FaceEyes.Half;
                break;
        }
        s = FaceState.Lerp(s, m, 0.8f);
        s.Special = m.Special;
    }

    /// <summary>
    /// Lip sync from a CD's vocal (#1153), shared by dancers and the concert's singer: the jaw opens
    /// with the voice and pops on each syllable, the lips round for "oo" and spread for "ee";
    /// <paramref name="amount"/> 1 sings the line, less mouths it. Silence closes the mouth.
    ///
    /// <para>
    /// The level is expanded (<c>v^0.6</c>) because it is normalised against the track's loudest
    /// vocal: a verse sung at a third of the chorus's level must still move the lips. The sustained
    /// opening keeps more than half of the full voice's jaw, so a held note stays open between the
    /// syllable spikes instead of closing to a line (#1153). The vowel sets the aperture as well as
    /// the width: an "ah" opens wider than an "ee" or an "oo" at the same level.
    /// </para>
    /// <para>
    /// With a v4 analysis, <paramref name="aperture"/> is the mouth's own opening measured from the
    /// vocal's low band, so the jaw follows the vowel through a long note instead of the level's
    /// guess; a consonant's burst closes the lips for an instant between the syllables. A v3 block
    /// (or a CD still waiting for its backfill) passes -1 and gets the level-and-vowel fallback.
    /// </para>
    /// </summary>
    public static void Sing(ref FaceState s, float voice, float syllable, float vowel, float amount,
        float aperture = -1f, float consonant = 0f)
    {
        float level = Clamp01(voice);
        float v = MathF.Pow(level, 0.6f);
        float open;
        if (aperture >= 0f)
        {
            open = Clamp01(aperture) * (0.85f + 0.15f * Clamp01(syllable));
            open *= Math.Min(1f, level * 8f);            // the voice's presence, not its loudness, gates it
        }
        else
        {
            open = v * (0.55f + 0.45f * Clamp01(syllable));
            open *= 1f - 0.30f * MathF.Abs(Math.Clamp(vowel, -1f, 1f));
        }
        // a consonant presses the lips together: only the strong bursts (the band's top decile),
        // so an airy voice does not keep the mouth half shut through every vowel
        float bite = Math.Clamp((Clamp01(consonant) - 0.5f) * 2.5f, 0f, 1f);
        open *= 1f - 0.6f * bite * bite * (3f - 2f * bite);
        s.Jaw = Math.Clamp(amount * (0.10f + 0.90f * open), 0f, 1f);
        if (v > 0.02f)
        {
            float w = MathF.Pow(MathF.Abs(Math.Clamp(vowel, -1f, 1f)), 0.8f);
            s.Wide = Math.Clamp((vowel < 0f ? -w : w) * (0.4f + 0.6f * amount), -1f, 1f);
        }
        // singing is effort: the brows lift and the eyes narrow a little as the voice opens
        s.Brow = Math.Clamp(s.Brow + 0.4f * amount * v, -1f, 1f);
        s.Squint = Clamp01(s.Squint + 0.12f * amount * v);
    }

    /// <summary>
    /// The mouth and brows of a tracked performance (<see cref="MotionTrack"/>) over the face so far, <paramref name="weight"/> 0 none of it .. 1:
    /// the jaw, the lips' width ("oo" to "ee"), the smile and the brows are the singer's own; the eyes stay the music's.
    /// </summary>
    public static void Tracked(ref FaceState s, in LipShape lips, float weight)
    {
        float w = Clamp01(weight);
        if (w <= 0f) return;
        void To(ref float v, float to) => v += (to - v) * w;
        // pressed lips close the mouth whatever the jaw does
        To(ref s.Jaw, Clamp01(lips.Open) * (1f - Clamp01(lips.Press)));
        To(ref s.Wide, Math.Clamp(lips.Wide - lips.Round, -1f, 1f));
        To(ref s.Smile, Math.Clamp(lips.Smile, -1f, 1f));
        To(ref s.Brow, Math.Clamp(lips.Brow, -1f, 1f));
        // a drawn mouth would hide the lips
        if (w > 0.5f) s.MouthKind = FaceMouth.Auto;
    }

    private static FaceState Calm()
    {
        var c = FaceState.Neutral;
        c.Smile = 0.2f;
        c.OpenL = c.OpenR = 0.7f;
        return c;
    }

    private static float Clamp01(float x) => x < 0f ? 0f : x > 1f ? 1f : x;
}
