using System.Buffers.Binary;
using System.IO;

namespace UnitSport.Airports.Info;

// Plain C#, no Godot: linked into the unit tests and tools/AirportVoice (docs/notes/world/airport-voice.md).

/// <summary>
/// A voice's clips in a folder (#3026): <c>clips.tsv</c> (<see cref="ClipTable"/>) and one sound per clip, mono at
/// <see cref="SpokenBank.Rate"/>. Read clip by clip when an announcement is made, on its worker; several may read at once.
/// </summary>
public sealed class SpokenBank
{
    public const string Index = "clips.tsv";
    /// <summary>Samples a second of every clip, and of the speakers.</summary>
    public const int Rate = 22050;
    /// <summary>A sound this much longer or shorter than the table says is another voice's, seconds.</summary>
    private const double Off = 0.06;

    private readonly string _folder;
    private readonly Func<string, float[]?>? _ogg;

    public ClipTable Table { get; }

    private SpokenBank(string folder, ClipTable table, Func<string, float[]?>? ogg) => (_folder, Table, _ogg) = (folder, table, ogg);

    /// <summary>The bank of a folder, or null with the reason.</summary>
    /// <param name="must">The table the queue is timed by: a folder of another voice, or an older one, is of no use. Null: the folder's own.</param>
    /// <param name="ogg">Reads an Ogg file into samples; without it only WAV is read.</param>
    public static SpokenBank? Open(string folder, ClipTable? must, Func<string, float[]?>? ogg, out string why)
    {
        why = "";
        try
        {
            string index = Path.Combine(folder, Index);
            if (!File.Exists(index)) why = $"no {Index} in it";
            else if (ClipTable.Parse(File.ReadAllText(index)) is not { } table) why = $"{Index} cannot be read";
            else if (must != null && !must.Same(table)) why = $"its voice '{table.Voice}' is not this game's '{must.Voice}'";
            else return new SpokenBank(folder, table, ogg);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { why = e.Message; }
        return null;
    }

    /// <summary>A clip's samples; null when it is not there, cannot be read, or is not as long as the table says.</summary>
    public float[]? Read(SpokenClip clip) => Read(clip.File);

    /// <summary>The clips of the table that cannot be had: for the checks.</summary>
    public List<string> Unreadable() => [.. Table.Files.Where(f => Read(f) == null)];

    private float[]? Read(string file)
    {
        if (Table.Seconds(file) is not { } takes) return null;
        string path = Path.Combine(_folder, file);
        try
        {
            var s = File.Exists(path + ".ogg") ? _ogg?.Invoke(path + ".ogg") : File.Exists(path + ".wav") ? ReadWav(path + ".wav") : null;
            return s != null && Math.Abs(s.Length / (double)SpokenBank.Rate - takes) <= Off ? s : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>16-bit mono WAV at <see cref="SpokenBank.Rate"/>; null for any other.</summary>
    private static float[]? ReadWav(string path)
    {
        var b = File.ReadAllBytes(path).AsSpan();
        if (b.Length < 12 || !b[..4].SequenceEqual("RIFF"u8) || !b[8..12].SequenceEqual("WAVE"u8)) return null;
        bool right = false;
        for (int i = 12; i + 8 <= b.Length;)
        {
            long size = BinaryPrimitives.ReadUInt32LittleEndian(b[(i + 4)..]);
            var name = b.Slice(i, 4);
            var body = b[(i + 8)..(int)Math.Min(b.Length, i + 8 + size)];
            if (name.SequenceEqual("fmt "u8) && body.Length >= 16)
                right = body[0] == 1 && body[2] == 1 && BinaryPrimitives.ReadInt32LittleEndian(body[4..]) == SpokenBank.Rate && body[14] == 16;
            else if (name.SequenceEqual("data"u8))
            {
                if (!right) return null;
                var s = new float[body.Length / 2];
                for (int k = 0; k < s.Length; k++) s[k] = BinaryPrimitives.ReadInt16LittleEndian(body[(k * 2)..]) / 32768f;
                return s;
            }
            long next = i + 8 + size + (size & 1);
            if (next > b.Length) return null;
            i = (int)next;
        }
        return null;
    }
}

/// <summary>
/// Clips without a voice (#3026): a tone of each clip's length, higher or lower by its words and falling where a sentence ends.
/// They prove the stitching, and give the ear its rhythm before a voice is chosen.
/// </summary>
public static class SpokenBeeps
{
    public const string Voice = "beeps";

    public static ClipTable Table(IEnumerable<SpokenClip> clips) => new(Voice, clips.Select(c => (c, SpokenCut.About(c))));

    public static float[] Make(SpokenClip c)
    {
        var s = new float[(int)Math.Round(SpokenCut.About(c) * SpokenBank.Rate)];
        double hz = 420 + Flights.FlightRules.Hash(c.Say) % 500, phase = 0;
        for (int i = 0; i < s.Length; i++)
        {
            double u = i / (double)s.Length;
            phase += Math.Tau * hz * (c.End ? 1 - 0.3 * u : 1) / SpokenBank.Rate;
            s[i] = (float)(Math.Sin(phase) * 0.35 * Math.Min(1, Math.Min(u, 1 - u) * 12));
        }
        return s;
    }

    /// <summary>A folder as a voice would fill it, in WAV.</summary>
    public static void Write(string folder, IReadOnlyCollection<SpokenClip> clips)
    {
        foreach (var c in clips)
        {
            string path = Path.Combine(folder, c.File + ".wav");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var s = Make(c);
            using var w = new BinaryWriter(File.Create(path));
            w.Write("RIFF"u8); w.Write(36 + s.Length * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(SpokenBank.Rate); w.Write(SpokenBank.Rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(s.Length * 2);
            foreach (float v in s) w.Write((short)(v * 32767));
        }
        File.WriteAllText(Path.Combine(folder, SpokenBank.Index), ClipTable.Write(Voice, clips.Select(c => (c, SpokenCut.About(c)))));
    }
}
