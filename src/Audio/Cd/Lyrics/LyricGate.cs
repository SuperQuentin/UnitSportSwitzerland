using System;
using System.Linq;

namespace UnitSport.Audio.Cd.Lyrics;

/// <summary>
/// The music has the last word on excitement (#2552): a sung "everybody jump" over a quiet bed is dropped, and so is a
/// sung "sleep in peace" over a loud one. The other axes are the words' own. Pure.
/// </summary>
public static class LyricGate
{
    /// <summary>Bump when the gate's maths changes: it is in the hash, so stored timelines from before are stale.</summary>
    public const int Version = 1;

    /// <summary>
    /// The number people see for the lyrics reading (#3126), stored with each timeline. Raised by hand when the lyric
    /// config or the gate changes. It decides nothing: what is re-read is still <see cref="LyricTimeline.ConfigHash"/>.
    /// </summary>
    public const int Current = 1;

    /// <summary>"<see cref="Current"/>:hash of the config and <see cref="Version"/>": a test fails when one moves alone.</summary>
    public const string Fingerprint = "1:71829f644d2b";

    /// <summary>A version off the wire: anything but 1..9999 is 1.</summary>
    public static int VersionOrDefault(long v) => v is >= 1 and <= 9999 ? (int)v : 1;

    /// <summary>The axis the gate judges, <c>excitement_calm</c>.</summary>
    public const byte Axis = 2;

    /// <summary>What a <see cref="LyricTimeline"/> made now is stamped with: the config, the scorer and this gate.</summary>
    public static string Hash(LyricConfig config, string scorerName) =>
        config.Hash($"{scorerName}+gate{Version.ToString(System.Globalization.CultureInfo.InvariantCulture)}");

    /// <summary>No timeline, or one of another config, scorer or gate. Never stale when nothing can score here (null hash).</summary>
    public static bool IsStale(LyricTimeline? stored, string? currentHash) =>
        currentHash != null && (stored == null || stored.ConfigHash != currentHash);

    /// <summary>
    /// The events the music agrees with: excited needs the mean energy over it at least <paramref name="excitedMin"/>,
    /// calm at most <paramref name="calmMax"/>. No energy (no analysis) drops both.
    /// </summary>
    public static LyricEvent[] Apply(LyricEvent[] events, Func<float, float, float?> meanEnergy, float excitedMin, float calmMax) =>
        events.Where(e => e.Axis != Axis
            || meanEnergy(e.T0, e.T1) is { } energy && (e.Positive ? energy >= excitedMin : energy <= calmMax)).ToArray();
}
