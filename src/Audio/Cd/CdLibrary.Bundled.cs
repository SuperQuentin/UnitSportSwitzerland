using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Godot;

namespace UnitSport.Audio.Cd;

/// <summary>
/// The bundled chess type beat, burnt once per PC (#2827). A test run starts with an empty user://, so each one burnt the
/// same song again: two decodes, the beat, the vocal and three encodes, minutes of processor beside what it was run for.
/// The finished CD is kept in the temp folder instead, named after the song's hash, the analyser's version and the vocal
/// model, and copied. The editor build only: a release has no bundled song and burns the CD from its link.
/// </summary>
public partial class CdLibrary
{
    private static string? _beatKept;

    private static string BeatFolder(byte[] song) => Path.Combine(Path.GetTempPath(), "unitsport-cd",
        $"beat-{Convert.ToHexString(SHA256.HashData(song))[..12]}-v{CdAnalysis.CurrentVersion}-{VocalSeparator.ModelName ?? VocalSeparator.Centre}");

    /// <summary>Lists the chess type beat from the kept CD. False when there is none, or not a whole one: it is burnt.</summary>
    private bool TakeKeptBeat(byte[] song)
    {
        string kept = _beatKept = BeatFolder(song);
        if (!File.Exists(Path.Combine(kept, "cd.json"))) return false;
        try
        {
            if (JsonSerializer.Deserialize<CdInfo>(File.ReadAllText(Path.Combine(kept, "cd.json")), CdInfo.Json) is not { } cd
                || CdAnalysis.IsStale(cd)) return false;
            int id = _nextId;
            string ogg = Path.Combine(Directory, $"{id}.ogg");
            System.IO.Directory.CreateDirectory(Directory);
            foreach (var (name, to) in BeatFiles(ogg)) File.Copy(Path.Combine(kept, name), to, overwrite: true);
            _nextId++;
            Store(Note(cd with { Id = id }), personal: false);
            GD.Print($"[cd] CD {id} ready, burnt at an earlier start of this PC: {cd.Describe()}");
            return true;
        }
        catch (Exception e)
        {
            GD.PushWarning($"[cd] the kept chess type beat could not be read, burning it: {e.Message}");
            return false;
        }
    }

    /// <summary>Keeps the chess type beat once its analysis is whole. Written beside, then named, so a start never reads half of one.</summary>
    private void KeepBeat(CdInfo cd)
    {
        if (cd.Source != RatBeatSource || _beatKept is not { } kept || System.IO.Directory.Exists(kept) || CdAnalysis.IsStale(cd)) return;
        string part = $"{kept}.{Guid.NewGuid():N}";
        try
        {
            System.IO.Directory.CreateDirectory(part);
            foreach (var (name, from) in BeatFiles(Path.Combine(Directory, $"{cd.Id}.ogg"))) File.Copy(from, Path.Combine(part, name));
            File.WriteAllText(Path.Combine(part, "cd.json"), JsonSerializer.Serialize(cd with { Lyrics = null, Motion = null }, CdInfo.Json));
            System.IO.Directory.Move(part, kept);
        }
        catch (Exception e)
        {
            // another start kept its own first, or a stem could not be encoded: the next start burns it again
            GD.Print($"[cd] the chess type beat was not kept: {e.Message}");
            try { System.IO.Directory.Delete(part, recursive: true); } catch (IOException) { }
        }
    }

    private static (string Name, string File)[] BeatFiles(string ogg) => new[]
    {
        ("cd.ogg", ogg), ("voice.ogg", CdBurner.StemPath(ogg, CdStem.Voice)), ("music.ogg", CdBurner.StemPath(ogg, CdStem.Music)),
    };
}
