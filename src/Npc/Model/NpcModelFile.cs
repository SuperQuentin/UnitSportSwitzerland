using System;
using System.Globalization;
using System.IO;

namespace UnitSport.Npc.Model;

// Plain C#, no Godot: linked into the unit tests (docs/notes/npc/model-connection.md).

/// <summary>
/// The language model file players may download (#2377): its name, where it comes from, its exact size and checksum. The one place that names
/// it, so another model (Raon-1 mini) is an edit of <see cref="Current"/> alone.
/// </summary>
public sealed record NpcModelFile(string Name, Uri Url, long Size, string Sha256, string Source)
{
    /// <summary>Raon-1 nano, Q4_K_M, KRAFTON's Hugging Face repository at a pinned revision (never "main", so the checksum stays true).</summary>
    public static readonly NpcModelFile Current = new("raon-1-nano-Q4_K_M.gguf",
        new("https://huggingface.co/KRAFTON/Raon-1-nano-gguf/resolve/680b8f82004a5de0a0726c8611739baeb20bea3a/raon-1-nano-Q4_K_M.gguf"),
        2_082_677_632, "90e9ea83613626457c1249bb85e8d8471dd8874e62b4fa707d40c96737d764b6", "Hugging Face (KRAFTON)");

    /// <summary>Memory the model needs on its GPU, in GiB as video cards state it: the file plus <see cref="LocalNpcModel.HeadroomMiB"/>.</summary>
    public string MemoryText => ((Size / (1024.0 * 1024) + LocalNpcModel.HeadroomMiB) / 1024).ToString("0.0", CultureInfo.InvariantCulture) + " GB";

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
