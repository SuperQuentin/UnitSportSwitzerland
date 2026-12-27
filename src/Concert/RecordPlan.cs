using System.Text;
using Godot;

namespace UnitSport.Concert;

// Plain C# (linked into the unit tests).

/// <summary>The sums behind <see cref="ConcertRecorder"/>: the timeline, the file's name, the encoder, the sound's mix.</summary>
public static class RecordPlan
{
    public const int Fps = 30, MaxName = 80;

    /// <summary>The 1/30 s slot a moment (seconds since the start) falls in; also the frames a recording that long holds.</summary>
    public static int Slot(double seconds) => seconds <= 0 ? 0 : (int)(seconds * Fps + 1e-6);

    /// <summary>
    /// Whether a camera feed drawn at <see cref="Fps"/> draws now: on the first frame of each new slot (<paramref name="last"/>:
    /// the slot drawn last, -1 to draw at once). Under 30 fps every frame (#3115).
    /// </summary>
    public static bool Due(double seconds, ref int last)
    {
        int slot = Slot(seconds);
        if (slot == last) return false;
        last = slot;
        return true;
    }

    /// <summary>
    /// Keeps a sound track on the wall clock: with <paramref name="written"/> samples so far, <paramref name="got"/>
    /// new ones and <paramref name="due"/> by now, the silence to put before them or the surplus to leave out of them.
    /// Within <paramref name="tolerance"/> (the mixer works in bursts) they go in as they are.
    /// </summary>
    public static (long Silence, int Skip) Align(long written, int got, long due, int tolerance)
    {
        long off = due - written - got;
        if (off > tolerance) return (off, 0);
        if (-off > tolerance) return (0, (int)Math.Min(-off, got));
        return (0, 0);
    }

    /// <summary>One sample of the mix: untouched up to 0.9, then bent so a loud song never passes full scale.</summary>
    public static short Sample(float v)
    {
        float a = MathF.Abs(v);
        if (float.IsNaN(a)) return 0;
        if (a > 0.9f) a = 0.9f + 0.1f * MathF.Tanh((a - 0.9f) / 0.1f);
        return (short)MathF.Round(MathF.CopySign(a, v) * 32767f);
    }

    /// <summary>
    /// A surround output runs a bus effect once per speaker pair each mix (front, centre + LFE, rear, side), so a capture
    /// holds that many blocks a round: folds them into stereo in place (the centre at -3 dB to both sides, the LFE left
    /// out), returning the frames left.
    /// </summary>
    public static int Downmix(Span<Vector2> frames, int pairs, int block)
    {
        if (pairs <= 1) return frames.Length;
        int rounds = frames.Length / (block * pairs);
        for (int r = 0; r < rounds; r++)
            for (int i = 0; i < block; i++)
            {
                int at = r * block * pairs + i;
                var v = frames[at] + Vector2.One * (0.707f * frames[at + block].X);
                for (int p = 2; p < pairs; p++) v += frames[at + p * block];
                frames[r * block + i] = v;
            }
        return rounds * block;
    }

    /// <summary>The loudest the limiter lets a sample be (-1 dB: the AAC encoder overshoots a little).</summary>
    public const float Ceiling = 0.89f;
    private const int GainBlock = 64;

    /// <summary>
    /// The feed into interleaved 16-bit stereo through a limiter: a modern CD decodes to peaks over full scale, and
    /// the capture sits before the game's own limiter. The gain moves in straight lines over blocks of 64 frames, down
    /// before a loud one arrives, back up over about 0.2 s. <paramref name="gain"/> is kept by the caller from call to call (1 at first).
    /// </summary>
    public static void Mix(ReadOnlySpan<Vector2> a, Span<short> to, ref float gain)
    {
        float here = Wanted(a, 0);
        for (int at = 0; at < a.Length; at += GainBlock)
        {
            int n = Math.Min(GainBlock, a.Length - at);
            float next = Wanted(a, at + GainBlock);
            float end = MathF.Min(MathF.Min(here, next), gain + 0.006f), step = (end - gain) / n;
            for (int i = 0; i < n; i++)
            {
                gain += step;
                var v = a[at + i] * gain;
                to[2 * (at + i)] = Sample(v.X);
                to[2 * (at + i) + 1] = Sample(v.Y);
            }
            gain = end;
            here = next;
        }
    }

    /// <summary>The gain that keeps the block at <paramref name="at"/> under the ceiling, at most 1.</summary>
    private static float Wanted(ReadOnlySpan<Vector2> a, int at)
    {
        float peak = Ceiling;
        for (int i = at, end = Math.Min(at + GainBlock, a.Length); i < end; i++)
        {
            var v = a[i].Abs();
            peak = MathF.Max(peak, MathF.Max(v.X, v.Y));   // Max drops nothing: a NaN is silenced by Sample
        }
        return float.IsFinite(peak) ? Ceiling / peak : 1f;
    }

    /// <summary>A file name from what the player typed or the artist's name: no path, no reserved character or device name.</summary>
    public static string SafeName(string? wanted, string fallback = "concert")
    {
        var sb = new StringBuilder();
        foreach (char c in (wanted ?? "").Trim())
            sb.Append(char.IsControl(c) || "<>:\"/\\|?*".Contains(c) ? '_' : c);
        if (sb.Length > MaxName) sb.Length = MaxName;
        if (sb.Length > 0 && char.IsHighSurrogate(sb[^1])) sb.Length--;
        string name = sb.ToString().Trim(' ', '.', '_');
        if (name.Length == 0) return wanted == fallback ? "concert" : SafeName(fallback, fallback);
        string stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        bool device = stem is "CON" or "PRN" or "AUX" or "NUL"
            || stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3]);
        return device ? "_" + name : name;
    }

    /// <summary><paramref name="name"/>, or the first <c>name_2</c>, <c>name_3</c>... not taken: nothing is overwritten.</summary>
    public static string FreeName(string name, Func<string, bool> taken)
    {
        string free = name;
        for (int n = 2; taken(free); n++) free = $"{name}_{n}";
        return free;
    }

    /// <summary><c>start [name ...] [720|1080]</c>: the name (null: none given) and the picture's height.</summary>
    public static (string? Name, int Height) ParseStart(ReadOnlySpan<string> args)
    {
        int height = 1080;
        if (args.Length > 0 && args[^1] is "720" or "1080" or "720p" or "1080p")
        {
            height = args[^1].StartsWith('7') ? 720 : 1080;
            args = args[..^1];
        }
        return (args.Length == 0 ? null : string.Join(' ', args.ToArray()), height);
    }

    /// <summary>
    /// ffmpeg's H.264 arguments for what it was built with (<c>ffmpeg -encoders</c>): x264 by quality, else Cisco's
    /// openh264 (all the release's LGPL ffmpeg has) by bit rate; null with neither.
    /// </summary>
    public static string[]? Encoder(string encoders, int height) =>
        encoders.Contains("libx264 ") ? ["-c:v", "libx264", "-preset", "veryfast", "-crf", "19"]
        : encoders.Contains("libopenh264 ") ? ["-c:v", "libopenh264", "-profile:v", "high", "-b:v", height > 720 ? "12M" : "7M",
            "-allow_skip_frames", "0", "-slices", "4", "-threads", "4"]
        : null;

    /// <summary>A 16-bit stereo WAV header with its lengths unknown (ffmpeg reads to the end: a game that died leaves it usable).</summary>
    public static byte[] WavHeader(int rate, long dataBytes = -1)
    {
        var w = new byte[44];
        uint data = dataBytes < 0 ? uint.MaxValue : (uint)Math.Min(dataBytes, uint.MaxValue - 36);
        "RIFF"u8.CopyTo(w);
        BitConverter.TryWriteBytes(w.AsSpan(4), dataBytes < 0 ? uint.MaxValue : 36 + data);
        "WAVEfmt "u8.CopyTo(w.AsSpan(8));
        BitConverter.TryWriteBytes(w.AsSpan(16), 16);
        BitConverter.TryWriteBytes(w.AsSpan(20), (short)1);
        BitConverter.TryWriteBytes(w.AsSpan(22), (short)2);
        BitConverter.TryWriteBytes(w.AsSpan(24), rate);
        BitConverter.TryWriteBytes(w.AsSpan(28), rate * 4);
        BitConverter.TryWriteBytes(w.AsSpan(32), (short)4);
        BitConverter.TryWriteBytes(w.AsSpan(34), (short)16);
        "data"u8.CopyTo(w.AsSpan(36));
        BitConverter.TryWriteBytes(w.AsSpan(40), data);
        return w;
    }
}
