using System;
using System.Globalization;
using System.IO;

namespace UnitSport.Npc.Model;

// Plain C#, no Godot: linked into the unit tests (docs/notes/npc/model-connection.md).

/// <summary>
/// The language model file players may download (#2377): its name, where it comes from, its exact size and checksum. The one place that names
/// it, so another model is an edit of <see cref="Current"/> alone.
/// </summary>
public sealed record NpcModelFile(string Name, Uri Url, long Size, string Sha256, long MemoryMiB, string Source)
{
    /// <summary>
    /// Gemma 4 E4B, Q4_K_M, Unsloth's conversion on Hugging Face at a pinned revision (never "main", so the checksum stays true).
    /// <see cref="MemoryMiB"/> is measured, with a margin: less than the file, part of which stays in the computer's own memory
    /// (docs/notes/npc/model-connection.md).
    /// </summary>
    public static readonly NpcModelFile Current = new("gemma-4-E4B-it-Q4_K_M.gguf",
        new("https://huggingface.co/unsloth/gemma-4-E4B-it-GGUF/resolve/bfc15c382204943c3a8fff0c750b94ae2364d7a3/gemma-4-E4B-it-Q4_K_M.gguf"),
        4_977_171_584, "85a896a047553e842f25297ee5b031d64ff30147d9c4af17b1e4b394cd1fab87", 4608, "Hugging Face (Unsloth)");

    /// <summary>Memory the model needs on its GPU, in GiB as video cards state it.</summary>
    public string MemoryText => (MemoryMiB / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " GB";

    /// <summary>
    /// What a .gguf of <paramref name="bytes"/> needs on its GPU: this file's measured number, else (a file of the player's own,
    /// <c>npcModelFile</c>) its size plus <see cref="LocalNpcModel.HeadroomMiB"/>.
    /// </summary>
    public long NeedMiB(long bytes) => bytes == Size ? MemoryMiB : bytes / (1024 * 1024) + LocalNpcModel.HeadroomMiB;

    public string SizeText => Gb(Size);

    public static string Gb(long bytes) => (bytes / 1e9).ToString("0.0", CultureInfo.InvariantCulture) + " GB";

    public string PathIn(string dir) => Path.Combine(dir, Name);

    public string PartIn(string dir) => PathIn(dir) + ".part";

    /// <summary>The file is there and has its size (it was renamed from its part only after the checksum matched).</summary>
    public bool IsComplete(string dir)
    {
        try { return new FileInfo(PathIn(dir)).Length == Size; }
        catch (IOException) { return false; }
    }

    /// <summary>
    /// The .gguf to run: the <c>npcModelFile</c> setting when set, else the downloaded file when it is complete, else "".
    /// </summary>
    public string Resolve(string? setting, string dir) =>
        !string.IsNullOrWhiteSpace(setting) ? setting : IsComplete(dir) ? PathIn(dir) : "";

    /// <summary>A redirect is followed only to https, resolved against the address it came from.</summary>
    public static Uri? SafeRedirect(Uri from, string? location) =>
        location != null && Uri.TryCreate(from, location, out var to) && to.Scheme == Uri.UriSchemeHttps ? to : null;
}
