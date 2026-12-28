using System.Text.RegularExpressions;
using UnitSport.Audio.Cd.Lyrics;
using UnitSport.Audio.Cd.Motion;
using UnitSport.Ui;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The lyrics version people see and a song row's badges (#3126). The dictionary of an RPC needs the engine, so its
/// "v" is checked through <see cref="LyricGate.VersionOrDefault"/> here and end to end by tools/lyricnetcheck.sh.
/// </summary>
public class LyricVersionTests
{
    /// <summary>
    /// <see cref="LyricGate.Current"/> is raised by hand, so the config and the gate's version are pinned beside it.
    /// The scorer's model is left out: it depends on the machine. CRLF hashes as LF (<see cref="LyricConfig.Parse"/>).
    /// </summary>
    [Fact]
    [Trait("Reads", "Repo")]
    public void A_change_of_the_lyrics_reading_raises_its_number()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "project.godot"))) dir = dir.Parent;
        string now = LyricGate.Hash(LyricConfig.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "assets", "lyrics", "lyric_mood.json"))), "");
        var pinned = Regex.Match(LyricGate.Fingerprint, @"^(\d+):([0-9a-f]+)$");
        Assert.True(pinned.Success, "LyricGate.Fingerprint is \"number:hash\"");
        int of = int.Parse(pinned.Groups[1].Value);

        if (pinned.Groups[2].Value != now)
            Assert.Fail(LyricGate.Current == of
                ? $"assets/lyrics/lyric_mood.json or LyricGate.Version changed and LyricGate.Current is still {of}. "
                    + $"Raise it to {of + 1} and set Fingerprint = \"{of + 1}:{now}\"."
                : $"LyricGate.Current was raised to {LyricGate.Current}: set Fingerprint = \"{LyricGate.Current}:{now}\".");
        Assert.True(LyricGate.Current == of, $"LyricGate.Current is {LyricGate.Current}, its Fingerprint is of {of}: set it to \"{LyricGate.Current}:{now}\".");
    }

    [Theory]
    [InlineData("""{"ConfigHash":"h","Scorer":"s","Events":[]}""", 1)]   // stored before there was a number
    [InlineData("""{"ConfigHash":"h","Scorer":"s","Events":[],"Version":0}""", 1)]
    [InlineData("""{"ConfigHash":"h","Scorer":"s","Events":[],"Version":-4}""", 1)]
    [InlineData("""{"ConfigHash":"h","Scorer":"s","Events":[],"Version":7}""", 7)]
    public void A_stored_timeline_reads_its_number(string json, int version) => Assert.Equal(version, LyricTimeline.FromJson(json)!.Version);

    [Fact]
    public void The_number_survives_a_round_trip_and_no_events_is_still_read()
    {
        var back = LyricTimeline.FromJson(new LyricTimeline { Version = 3 }.ToJson())!;
        Assert.Equal(3, back.Version);
        Assert.Empty(back.Events);
        Assert.Equal(3, SongBadgeFacts.Of(back.Version, 100f, null, current: 3).Lyrics);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(9999, 9999)]
    [InlineData(0, 1)]
    [InlineData(-1, 1)]
    [InlineData(10000, 1)]
    [InlineData(long.MaxValue, 1)]
    [InlineData(4294967298L, 1)]
    public void A_number_off_the_wire_is_one_to_9999(long sent, int read) => Assert.Equal(read, LyricGate.VersionOrDefault(sent));

    private static CdMotion Motion(float dance, float lips, float duration = 100f) => new("", 1, dance, lips, 0f, 1, duration);

    [Fact]
    public void Badges_say_what_is_there()
    {
        var all = SongBadgeFacts.Of(1, 100f, Motion(0.62f, 0.48f));
        Assert.True(all is { Lyrics: 1, Outdated: false, Dance: true, Lips: true });
        Assert.Equal("Lyrics v1 · Dance in 62 % of the song · Lips in 48 % of the song", all.Words);

        var none = SongBadgeFacts.Of(null, 100f, null);
        Assert.True(none is { Lyrics: null, Outdated: false, Dance: false, Lips: false });
        Assert.Equal("Lyrics not read · No dance tracking · No lips tracking", none.Words);
        Assert.False(SongBadgeFacts.Of(null, 100f, Motion(0f, 0f)).Dance);
    }

    [Fact]
    public void Only_an_older_reading_is_outdated()
    {
        var old = SongBadgeFacts.Of(1, 100f, null, current: 2);
        Assert.True(old.Outdated);
        Assert.StartsWith("Lyrics v1, newer exists · ", old.Words);
        Assert.False(SongBadgeFacts.Of(3, 100f, null, current: 2).Outdated);   // a server ahead of this build
    }

    [Fact]
    public void A_share_is_of_the_song_not_of_a_shorter_track()
    {
        Assert.Contains("Dance in 25 % of the song", SongBadgeFacts.Of(null, 200f, Motion(0.5f, 0f)).Words);
        Assert.Contains("Dance in 50 % of the song", SongBadgeFacts.Of(null, 80f, Motion(0.5f, 0f)).Words);
        Assert.Contains("Lips in under 1 % of the song", SongBadgeFacts.Of(null, 100f, Motion(0f, 0.001f)).Words);
    }
}
