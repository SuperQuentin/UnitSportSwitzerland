using System.Security.Cryptography;

namespace UnitSport.Core;

/// <summary>
/// The pure half of the realistic materials' pack (#3299, <c>Styles/RealisticPack</c>): what the build expects to
/// download (stamped by <c>tools/release.sh</c>), whether a file is that, and which older packs may go. No Godot,
/// so tier-0 tests cover it.
/// </summary>
public static class PackFile
{
    /// <summary>Every pack file starts with this: nothing else in the folder is ever deleted.</summary>
    public const string Prefix = "realistic-materials-";

    public sealed record Spec(string Name, long Size, string Sha256);

    /// <summary>"name|size|sha256", or null when it is not that: a build without a pack (editor, dev export).</summary>
    public static Spec? Parse(string? stamp)
    {
        var parts = stamp?.Split('|');
        if (parts is not { Length: 3 } || !long.TryParse(parts[1], out long size) || size <= 0) return null;
        string name = parts[0], sha = parts[2].ToLowerInvariant();
        bool named = name.StartsWith(Prefix) && name.EndsWith(".zip") && name.IndexOfAny(['/', '\\']) < 0;
        return named && sha.Length == 64 && sha.All(char.IsAsciiHexDigit) ? new Spec(name, size, sha) : null;
    }

    /// <summary>The cheap test a start makes: there, and of the expected length. The hash was checked when it arrived.</summary>
    public static bool Looks(string path, Spec spec) => new FileInfo(path) is { Exists: true } f && f.Length == spec.Size;

    /// <summary>Size and SHA-256. Reads the whole file: off the main thread.</summary>
    public static bool Verify(string path, Spec spec)
    {
        if (!Looks(path, spec)) return false;
        using var file = OpenShared(path);
        return Convert.ToHexString(SHA256.HashData(file)).Equals(spec.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A finished download <paramref name="part"/> takes its name <paramref name="path"/> if it is the expected file,
    /// and is deleted if not. Off the main thread. A program the game started while downloading may hold the part
    /// file open (Windows children inherit the download's handle): then the rename is refused and it is copied, and
    /// the next start clears the part.
    /// </summary>
    public static bool Keep(string part, string path, Spec spec)
    {
        if (!Verify(part, spec))
        {
            TryDelete(part);
            return false;
        }
        try { File.Move(part, path, overwrite: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            using (var from = OpenShared(part))
            using (var to = File.Create(path))
                from.CopyTo(to);
            TryDelete(part);
        }
        return true;
    }

    private static FileStream OpenShared(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Of the folder's <paramref name="names"/>, the packs and half downloads of this feature that are not <paramref name="keep"/>.</summary>
    public static IEnumerable<string> Stale(IEnumerable<string> names, string keep) =>
        names.Where(n => n != keep && n.StartsWith(Prefix) && (n.EndsWith(".zip") || n.EndsWith(".zip.part")));
}
