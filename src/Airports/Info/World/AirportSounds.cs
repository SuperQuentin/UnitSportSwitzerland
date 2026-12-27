using Godot;
using UnitSport.Audio;
using UnitSport.Terrain.Format;

namespace UnitSport.Airports.Info;

/// <summary>
/// An airport's loudspeakers (#2608): <see cref="SpeakerMix"/> with the voice's clips where this game has them (#3026), else babble.
/// One announcement is one sound, made on a worker before it is due.
/// </summary>
public static class AirportSounds
{
    /// <summary>Where a voice's clips may lie, best first: named on the command line, beside the game, downloaded. Asked on the main thread.</summary>
    private static readonly string? Named = Core.CmdArgs.Value("--airportvoice", notFlag: true);
    private static readonly string[] Folders = [System.IO.Path.Combine(System.IO.Path.GetDirectoryName(OS.GetExecutablePath()) ?? ".", "airport_voice"),
        ProjectSettings.GlobalizePath("user://voices/airport")];
    private static readonly Lazy<SpokenBank?> Opened = new(Open);

    /// <summary>The voice's clips; null for babble. The game knows the voice's table but ships without its sounds.</summary>
    public static SpokenBank? Bank => Opened.Value;

    /// <summary>
    /// What the queue is timed by: the game's own table. A folder named on the command line brings its own, to listen to a voice before
    /// it is built in; such a player's queue is no longer the others'.
    /// </summary>
    public static ClipTable Table => Named != null && Bank is { } b ? b.Table : ClipTable.Shipped;

    private static SpokenBank? Open()
    {
        if (Named == null && ClipTable.Shipped.Count == 0) return null;
        foreach (string folder in Named != null ? [Named] : Folders)
        {
            if (Named == null && !System.IO.Directory.Exists(folder)) continue;
            if (SpokenBank.Open(folder, Named != null ? null : ClipTable.Shipped, ReadOgg, out string why) is { } bank)
            {
                GD.Print($"[airport] the speakers have the voice '{bank.Table.Voice}', {bank.Table.Count} clips");
                return bank;
            }
            GD.PushWarning($"[airport] no voice for the speakers in {folder}: {why}");
        }
        return null;
    }

    /// <summary>An Ogg file's samples at <see cref="Dsp.Rate"/>, mixed without a sound card. Any thread.</summary>
    private static float[]? ReadOgg(string path)
    {
        using var stream = AudioStreamOggVorbis.LoadFromFile(path);
        if (stream == null) return null;
        using var play = stream.InstantiatePlayback();
        play.Start(0);
        var s = new float[(int)Math.Round(stream.GetLength() * Dsp.Rate)];
        // (one step of the file per sample, whatever the sound card's rate)
        float step = AudioServer.GetMixRate() / Dsp.Rate;
        for (int n = 0; n < s.Length;)
        {
            var got = play.MixAudio(step, Math.Min(4096, s.Length - n));
            if (got.Length == 0) break;
            foreach (var v in got) if (n < s.Length) s[n++] = (v.X + v.Y) * 0.5f;
        }
        return s;
    }

    /// <summary>An announcement's sound, in the voice where every clip is there. On a worker.</summary>
    public static (float[] Sound, bool Spoken) Render(AnnouncedLine[] lines) => (SpeakerMix.Render(lines, Bank is { } b ? b.Read : null, out bool spoken), spoken);

    [SoundShowcase("Airport")]
    private static IEnumerable<(string, string, Func<float[]>)> Showcase()
    {
        yield return ("Airport", "Chime", () => SpeakerMix.Render([], null, out _));
        foreach (var (name, l) in new[] { ("Geneva, French then English", StreetLanguage.French), ("Zurich, German then English", StreetLanguage.German), ("Ontario, English", StreetLanguage.English) })
            foreach (var call in new[] { InfoCall.Boarding, InfoCall.FinalCall, InfoCall.Belt })
                yield return ("Airport", $"{call}: {name}", () => SpeakerMix.Render(Lines(ClipTable.None, call, l), null, out _));
        // the stitching, with a tone for every clip
        foreach (var (name, l) in new[] { ("French then English", StreetLanguage.French), ("German then English", StreetLanguage.German) })
            foreach (var call in new[] { InfoCall.Boarding, InfoCall.Delay })
                yield return ("Airport", $"{call} stitched from beeps: {name}", () =>
                {
                    var clips = InfoWords.Languages(l).SelectMany(k => SpokenCut.Line(call, k, Airline, Number, SpokenWords.City(City, k), Gate, Time)!).Select(p => p.Clip);
                    return SpeakerMix.Render(Lines(SpokenBeeps.Table(clips), call, l), SpokenBeeps.Make, out _);
                });
    }

    private const string Airline = "Swiss", Number = "LX 1013", City = "London", Gate = "A52", Time = "14:35";

    private static AnnouncedLine[] Lines(ClipTable table, InfoCall call, StreetLanguage place) =>
        [.. InfoWords.Languages(place).Select(k => Announcer.Line(table, call, k, Airline, Number, City, Gate, Time))];
}
