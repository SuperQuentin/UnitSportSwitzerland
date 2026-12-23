using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Godot;

namespace UnitSport.Audio.Cd.Lyrics;

/// <summary>
/// The words of a CD with their times, from the whisper.cpp executable run like ffmpeg (argument list,
/// killed with its tree on cancel). It reads the vocal stem when the CD has one. Nothing it hears is logged.
/// </summary>
public static class WhisperTranscriber
{
    public const string Model = "ggml-small";
    private const int Rate = 16000;

    private static string Folder => Path.Combine(LyricModels.Root, "whisper");
    public static string ModelPath => Path.Combine(Folder, Model + ".bin");

    /// <summary>The fetched whisper-cli, else the bundled or PATH one.</summary>
    public static string Executable
    {
        get
        {
            string fetched = Path.Combine(Folder, OperatingSystem.IsWindows() ? "whisper-cli.exe" : "whisper-cli");
            return File.Exists(fetched) ? fetched : Core.BundledTools.Resolve("whisper-cli");
        }
    }

    public static bool Available => !Core.Platform.IsMobile && File.Exists(ModelPath);

    /// <summary>
    /// Transcribes <paramref name="audio"/> (its <c>.voc.ogg</c> stem when there is one) in
    /// <paramref name="language"/> ("auto" or a code) and filters it (<see cref="WhisperJson.Filter"/>).
    /// Null when ffmpeg or whisper fails or times out.
    /// </summary>
    public static async Task<LyricTranscript?> TranscribeAsync(string audio, string language, LyricConfig config, CancellationToken ct,
        Action<int, int>? counts = null)
    {
        if (!Available) return null;
        string stem = CdBurner.StemPath(audio, CdStem.Voice);
        string source = File.Exists(stem) ? stem : audio;
        string temp = Path.Combine(Path.GetTempPath(), $"unitsport-lyr-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temp);
        try
        {
            using var raw = new MemoryStream();
            int code = await CdBurner.RunAsync("ffmpeg", new[]
            {
                "-nostdin", "-loglevel", "error", "-i", source, "-t", CdBurner.MaxSeconds.ToString(CultureInfo.InvariantCulture),
                "-vn", "-ac", "1", "-ar", Rate.ToString(CultureInfo.InvariantCulture), "-f", "s16le", "-",
            }, null, raw, ct);
            if (code != 0 || raw.Length < 2) return null;
            var bytes = raw.GetBuffer();
            var samples = new float[raw.Length / 2];
            for (int i = 0; i < samples.Length; i++) samples[i] = BitConverter.ToInt16(bytes, i * 2) / 32768f;
            string wav = Path.Combine(temp, "in.wav"), output = Path.Combine(temp, "out");
            // the decoder's own samples: one step of rounding off and whisper heard 38 words of a rap instead of 367
            WriteWav(wav, bytes.AsSpan(0, 2 * samples.Length));

            // small runs at about 0.2x real time on 10 threads: this leaves a slow machine room
            var timeout = TimeSpan.FromSeconds(120 + 5.0 * samples.Length / Rate);
            code = await CdBurner.RunAsync(Executable, new[]
            {
                "-m", ModelPath, "-f", wav, "-l", language, "-t", VocalSeparator.Threads.ToString(CultureInfo.InvariantCulture),
                "--max-len", "1", "--split-on-word", "-ojf", "-of", output, "-np",
                // no text carried from one 30 s window to the next: a bad one no longer silences the rest of a song
                "-mc", "0",
            }, null, null, ct, timeout, Prepare, belowNormal: !Net.NetworkManager.DedicatedServer);
            if (code != 0 || !File.Exists(output + ".json")) return null;
            var (detected, words) = WhisperJson.Parse(await File.ReadAllBytesAsync(output + ".json", ct));
            var kept = WhisperJson.Filter(detected, words, samples, Rate, config.VocalGate, config.Languages);
            counts?.Invoke(kept.Length, words.Count - kept.Length);
            return new LyricTranscript { Model = Model, Language = detected, Words = kept, Gate = config.VocalGate, Languages = config.Languages };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            GD.PushWarning("[lyrics] transcription timed out");
            return null;
        }
        catch (Exception e) when (e is IOException or JsonException or System.ComponentModel.Win32Exception)
        {
            GD.PushWarning($"[lyrics] transcription failed: {e.GetType().Name}");
            return null;
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The fetched Linux build keeps its libraries beside it.</summary>
    private static void Prepare(ProcessStartInfo start)
    {
        if (!OperatingSystem.IsLinux() || Path.GetDirectoryName(start.FileName) != Folder) return;
        string? had = System.Environment.GetEnvironmentVariable("LD_LIBRARY_PATH");
        start.Environment["LD_LIBRARY_PATH"] = string.IsNullOrEmpty(had) ? Folder : Folder + ":" + had;
    }

    /// <summary>Mono 16-bit PCM at <see cref="Rate"/> as a WAV.</summary>
    private static void WriteWav(string path, ReadOnlySpan<byte> pcm)
    {
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8); w.Write(36 + pcm.Length); w.Write("WAVEfmt "u8);
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(pcm.Length);
        w.Write(pcm);
    }
}
