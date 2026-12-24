using System;
using UnitSport.Audio.Cd;

// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, ScreenFxTests).

namespace UnitSport.Concert;

/// <summary>A video mixer effect on the camera picture of the stage's screens (#2597). The name in lower case is the cue's word. Append only: the cue sends the number.</summary>
public enum ScreenEffect : byte
{
    None,
    // geometry
    Kaleidoscope, Mirror, QuadMirror, Tiles, Split, Tunnel, Fisheye, Ripple, Twirl, ZoomPulse, Droste, Mosaic, Slices, Shatter,
    // colour
    Duotone, Posterize, Thermal, NightVision, Negative, HueCycle, Solarize, Glow, Vintage, OneColour, GradientMap,
    // print and line
    Halftone, Cmyk, Dither, PixelArt, Ascii, NeonEdge, Hatching, Comic,
    // signal
    RgbSplit, Vhs, Glitch, ScanRoll, Interlace, Crt,
    // earlier frames
    Echo, Feedback, Freeze, Stutter, DoubleExposure, SlitScan, Smear, ScreenInScreen,
    // framing
    Vignette, LightLeak, Letterbox, Title,
}

/// <summary>The player's "Concert screen effects" setting.</summary>
public enum ScreenFxLevel : byte { Off, Gentle, Full }

/// <summary>
/// The show at this moment, as the desk reads it. <paramref name="Pick"/>: the operator's cue (<see cref="ScreenFx.PickAuto"/>).
/// <paramref name="ScreenInShot"/>: the camera on air films a stage screen. <paramref name="Strobe"/>: a strobe burst flashes the
/// picture in this bar. <paramref name="SectionStartBar"/>: the bar the section began on, when the song knows it.
/// </summary>
public readonly record struct ScreenFxInput(float Beat, int Seed, ShowSection Section, SongFeel Feel, bool SoftGenre, int SectionBar,
    float Build, float BeatsSinceDrop, ScreenFxLevel Level, int Pick, bool FaceClose, bool ScreenInShot = false, bool Strobe = false, int SectionStartBar = int.MinValue);

/// <summary>A big moment of the show: a drop's first bars, or a chorus' or peak's. <paramref name="Since"/> and <paramref name="Length"/> in beats;
/// <paramref name="EndBar"/>: the bar line a drop's ends on.</summary>
public readonly record struct ScreenFxMoment(bool Drop, int Key, float Since, float Length, int EndBar);

/// <summary>The effect to show: its strength 0..1 (the mix over the clean picture), the beats since it came in and a 0..1 draw for its variations.</summary>
public readonly record struct ScreenFxFrame(ScreenEffect Effect, float Strength, float Since, float Variant);

/// <summary>
/// Which effect the screens show (#2597): a pure function of the show's moment, so every peer's screens agree with nothing sent.
/// Mostly the clean picture; effects come in on musical moments (a drop, a chorus start, a fill bar, the end of a build, now and then
/// the top of a phrase), last one to eight bars and ease or cut in on the beat. Calm and tender songs get the gentle ones only.
/// <para>
/// Each moment draws from its own pool (no effect is in two), stepped by the 4 bar slot it falls in: two effects in a row are never the
/// same one. Nothing here flashes: an effect comes in at most once a bar, and a picture a strobe flashes is left clean.
/// </para>
/// </summary>
public static class ScreenFx
{
    public const int PickAuto = 0, PickOff = 1;
    /// <summary>The cue's number for a held effect.</summary>
    public static int PickOf(ScreenEffect e) => 1 + (int)e;

    public static readonly int Count = Enum.GetValues<ScreenEffect>().Length;

    private static readonly ScreenEffect[] Gentle =
    {
        ScreenEffect.Vignette, ScreenEffect.Duotone, ScreenEffect.DoubleExposure, ScreenEffect.Echo,
        ScreenEffect.Glow, ScreenEffect.LightLeak, ScreenEffect.GradientMap,
    };
    private static readonly ScreenEffect[] Accent =
    {
        ScreenEffect.Mirror, ScreenEffect.Halftone, ScreenEffect.QuadMirror, ScreenEffect.RgbSplit, ScreenEffect.Tiles, ScreenEffect.Title,
        ScreenEffect.Split, ScreenEffect.Vhs, ScreenEffect.Posterize, ScreenEffect.Fisheye, ScreenEffect.Dither, ScreenEffect.Letterbox,
        ScreenEffect.OneColour, ScreenEffect.ScreenInScreen, ScreenEffect.Comic, ScreenEffect.Crt, ScreenEffect.Mosaic, ScreenEffect.Vintage,
        ScreenEffect.Freeze, ScreenEffect.Hatching, ScreenEffect.Ripple, ScreenEffect.NightVision, ScreenEffect.ScanRoll,
    };
    private static readonly ScreenEffect[] Impact =
    {
        ScreenEffect.Kaleidoscope, ScreenEffect.ZoomPulse, ScreenEffect.NeonEdge, ScreenEffect.Tunnel, ScreenEffect.Slices,
        ScreenEffect.Thermal, ScreenEffect.Feedback, ScreenEffect.Shatter, ScreenEffect.Glitch, ScreenEffect.Negative,
        ScreenEffect.Droste, ScreenEffect.Ascii, ScreenEffect.HueCycle, ScreenEffect.Stutter, ScreenEffect.Solarize,
    };
    private static readonly ScreenEffect[] Build =
    {
        ScreenEffect.Twirl, ScreenEffect.SlitScan, ScreenEffect.Interlace, ScreenEffect.Smear, ScreenEffect.PixelArt, ScreenEffect.Cmyk,
    };

    public static bool IsGentle(ScreenEffect e) => Array.IndexOf(Gentle, e) >= 0;

    /// <summary>How much of an effect a close shot of a singing face takes and stays a face.</summary>
    public static float FaceMix(ScreenEffect e) => e switch
    {
        ScreenEffect.Tunnel or ScreenEffect.Kaleidoscope or ScreenEffect.Ascii or ScreenEffect.Mosaic or ScreenEffect.Smear => 0.4f,
        ScreenEffect.Twirl or ScreenEffect.Shatter or ScreenEffect.Droste or ScreenEffect.SlitScan or ScreenEffect.PixelArt
            or ScreenEffect.Glitch or ScreenEffect.Slices or ScreenEffect.Feedback or ScreenEffect.NeonEdge => 0.55f,
        ScreenEffect.Ripple or ScreenEffect.Fisheye or ScreenEffect.Cmyk or ScreenEffect.Halftone or ScreenEffect.Hatching
            or ScreenEffect.Negative or ScreenEffect.Thermal or ScreenEffect.Solarize => 0.75f,
        _ => 1f,
    };

    /// <summary>Whether a held effect is drawn for a player with this setting.</summary>
    public static bool HeldShows(int pick, ScreenFxLevel level) =>
        pick > PickOff && level != ScreenFxLevel.Off && (level != ScreenFxLevel.Gentle || IsGentle(Held(pick)));

    private static ScreenEffect Held(int pick) => (ScreenEffect)Math.Min(pick - 1, Count - 1);

    /// <summary>A show that gets the gentle effects only, whatever the player's setting.</summary>
    private static bool Soft(in ScreenFxInput s) => s.SoftGenre || s.Section == ShowSection.Calm
        || s.Feel is SongFeel.Tender or SongFeel.Dreamy or SongFeel.Melancholic or SongFeel.Calm;

    /// <summary>The big moment running now, if any: a drop (not in a gentle show) comes before a chorus or a peak coming in.</summary>
    private static bool Moment(in ScreenFxInput s, bool gentle, out ScreenFxMoment moment)
    {
        float beat = MathF.Max(0f, s.Beat);
        int bar = (int)(beat / 4f);
        // the drop: four or eight bars from the hit
        if (!gentle && s.BeatsSinceDrop >= 0f && s.BeatsSinceDrop < 32f)
        {
            int dropBeat = Math.Max(0, (int)MathF.Round(beat - s.BeatsSinceDrop));
            int key = dropBeat / 16;
            float len = (Hash(s.Seed, key, 1) & 1) == 0 ? 16f : 32f;
            if (s.BeatsSinceDrop < len)
            {
                moment = new ScreenFxMoment(true, key, s.BeatsSinceDrop, len, (dropBeat + (int)len + 2) / 4);
                return true;
            }
        }
        // a chorus or a peak coming in: two to four bars (the desk's bars since the section began)
        if (s.Section is ShowSection.Chorus or ShowSection.Peak && s.SectionBar >= 0)
        {
            int start = s.SectionStartBar != int.MinValue ? s.SectionStartBar : bar - s.SectionBar;
            int key = Math.Max(0, start) / 4;
            int bars = 2 + (int)(Hash(s.Seed, key, 2) % 3);
            if (s.SectionBar < bars)
            {
                moment = new ScreenFxMoment(false, key, s.SectionBar * 4f + (beat - bar * 4f), bars * 4f, int.MaxValue);
                return true;
            }
        }
        moment = default;
        return false;
    }

    /// <summary>
    /// Whether a stage with only a centre wall gives it to the camera for this moment: about half of the drops, choruses and peaks, for the bars
    /// the automatic effect lasts there, from the seed and where the moment starts, so every peer agrees. The player's setting plays no part.
    /// </summary>
    public static bool WallOnCamera(in ScreenFxInput s) => Running(s, out var m) && (Hash(s.Seed, m.Key, m.Drop ? 11 : 12) & 1) == 0;

    /// <summary>Whether a big moment runs (a drop, a chorus or a peak coming in), to its last bar, whatever the player's setting.</summary>
    public static bool InBigMoment(in ScreenFxInput s) => Running(s, out _);

    private static bool Running(in ScreenFxInput s, out ScreenFxMoment moment)
    {
        moment = default;
        return s.Section is not (ShowSection.WalkIn or ShowSection.Blackout) && Moment(s, Soft(s), out moment)
            && (int)(MathF.Max(0f, s.Beat) / 4f) < moment.EndBar;
    }

    public static ScreenFxFrame At(in ScreenFxInput s)
    {
        if (s.Level == ScreenFxLevel.Off || s.Pick == PickOff) return default;
        // no effect on a flashing picture, not even a held one: several would make the flashes harder (solarize, negative, dither...)
        if (s.Strobe) return default;
        if (s.Section is ShowSection.WalkIn or ShowSection.Blackout) return default;
        float beat = MathF.Max(0f, s.Beat);
        if (s.Pick > PickOff)
        {
            return HeldShows(s.Pick, s.Level) ? Frame(Held(s.Pick), 1f, beat % 32f, 0.5f, s) : default;
        }

        bool gentle = s.Level == ScreenFxLevel.Gentle || Soft(s);
        int bar = (int)(beat / 4f);
        int slot = bar / 4;

        // a drop or a chorus coming in; a drop has its own pool
        if (Moment(s, gentle, out var m))
            return m.Drop
                ? Windowed(Pool(Impact, s.Seed, m.Key), m.Since, m.Length, 0.2f, 1f, m.Key, s)
                : Windowed(Pool(gentle ? Gentle : Impact, s.Seed, m.Key), m.Since, m.Length, gentle ? 2f : 0.2f, 2f, m.Key, s);

        if (!gentle)
        {
            // the second half of a build, growing with it
            if (s.Build >= 0.5f)
            {
                int key = bar / 8;
                var e = Pool(Build, s.Seed, key);
                float grow = Math.Clamp((s.Build - 0.5f) * 3f, 0f, 1f);
                return Frame(e, grow, (s.Build - 0.5f) * 16f, Draw(s.Seed, key), s);
            }
            // the fill bar that closes an eight bar phrase
            if (bar % 8 == 7) return Windowed(Pool(Accent, s.Seed, slot), beat - bar * 4f, 4f, 0.15f, 0.5f, slot, s);
        }

        // now and then the top of a phrase: two bars, or four gentle ones every sixteen
        int every = gentle ? 4 : 2;
        if (slot % every == 0 && Hash(s.Seed, slot, 3) % 3 != 0)
        {
            float len = gentle ? 16f : 8f;
            float since = beat - slot * 16f;
            if (since < len) return Windowed(Pool(gentle ? Gentle : Accent, s.Seed, slot), since, len, gentle ? 4f : 0.25f, gentle ? 4f : 1f, slot, s);
        }
        return default;
    }

    private static ScreenFxFrame Windowed(ScreenEffect e, float since, float length, float attack, float release, int key, in ScreenFxInput s)
    {
        float a = Smooth(since / attack), r = Smooth((length - since) / release);
        return Frame(e, MathF.Min(a, r), since, Draw(s.Seed, key), s);
    }

    private static ScreenFxFrame Frame(ScreenEffect e, float strength, float since, float variant, in ScreenFxInput s)
    {
        // a filmed screen already shows the title: a second one over the picture reads as a mistake
        if (e == ScreenEffect.Title && s.ScreenInShot && s.Pick == PickAuto) return default;
        // a held effect must be seen for what it is: all of it, a little less where all of it would hide the face
        if (s.FaceClose) strength = MathF.Min(strength, s.Pick == PickAuto ? FaceMix(e) : FaceMix(e) < 0.5f ? 0.85f : 1f);
        if (s.Level == ScreenFxLevel.Gentle) strength *= 0.7f;
        return new ScreenFxFrame(e, strength, since, variant);
    }

    private static float Smooth(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    // steps through the whole pool, one effect a slot, from the seed: never the same two slots running
    private static ScreenEffect Pool(ScreenEffect[] pool, int seed, int key) =>
        pool[(int)((Hash(seed, 0, pool.Length) + (uint)key) % (uint)pool.Length)];

    private static float Draw(int seed, int key) => (Hash(seed, key, 7) & 0xffff) / 65535f;

    private static uint Hash(int a, int b, int c)
    {
        uint h = (uint)a * 374761393u + (uint)b * 668265263u + (uint)c * 2246822519u;
        h = (h ^ (h >> 13)) * 1274126177u;
        return h ^ (h >> 16);
    }
}
