using System;
using System.Collections.Generic;
using UnitSport.Audio.Cd.Lyrics;
using UnitSport.Audio.Cd.Motion;

namespace UnitSport.Ui;

/// <summary>
/// What a song row's three badges show (<see cref="SongBadges"/>, #3126), and the same in words for its tooltip. Pure.
/// </summary>
/// <param name="Lyrics">The version its words were read with; null: not read. Read and leaning no way is still read.</param>
/// <param name="Outdated">Read before the reading's current version.</param>
public readonly record struct SongBadgeFacts(int? Lyrics, bool Outdated, bool Dance, bool Lips, string Words)
{
    public static SongBadgeFacts Of(int? lyrics, float duration, CdMotion? motion, int current = LyricGate.Current)
    {
        bool outdated = lyrics < current, dance = motion is { Dance: > 0f }, lips = motion is { Lips: > 0f };
        var words = new List<string>(3)
        {
            lyrics is not { } v ? "Lyrics not read" : FormattableString.Invariant($"Lyrics v{v}{(outdated ? ", newer exists" : "")}"),
            dance ? Share("Dance", motion!.Dance, motion.Duration, duration) : "No dance tracking",
            lips ? Share("Lips", motion!.Lips, motion.Duration, duration) : "No lips tracking",
        };
        return new(lyrics, outdated, dance, lips, string.Join(" · ", words));
    }

    // as the desk's Singer's moves page: a track runs from the song's start and may end before it
    private static string Share(string part, float seen, float track, float song)
    {
        float share = seen * (song > track ? track / song : 1f);
        return share < 0.01f ? $"{part} in under 1 % of the song" : FormattableString.Invariant($"{part} in {share * 100:F0} % of the song");
    }
}
