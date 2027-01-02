using System.Text;
using System.Text.RegularExpressions;

namespace UnitSport.Map.Engines;

/// <summary>A build that is refused before it touches anything (exit 3); <see cref="BadArgumentException"/> is exit 2.</summary>
public sealed class RefusedException(string why) : Exception(why);

public sealed class BadArgumentException(string why) : Exception(why);

/// <summary>
/// The only door to the disk for a region build (#3565, docs/notes/tools/terrain-engines.md): a name that is a plain folder name, a path that stays
/// under its root, a delete that only takes folders carrying our own marker and never goes through a link.
/// </summary>
public static partial class SafePaths
{
    public const string Marker = "terrain_build.json";

    [GeneratedRegex(@"^[a-z0-9][a-z0-9_-]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    [GeneratedRegex(@"^(con|prn|aux|nul|com[0-9]|lpt[0-9])\z", RegexOptions.CultureInvariant)]
    private static partial Regex DeviceName();

    public static string Name(string name) => NamePattern().IsMatch(name) && !DeviceName().IsMatch(name) ? name
        : throw new BadArgumentException("a name is 1 to 64 of a-z 0-9 _ - (starting with a letter or digit, no Windows device name)");

    /// <summary>A name from free text (a town): lower case ASCII, everything else a dash.</summary>
    public static string Slug(string text)
    {
        var b = new StringBuilder();
        foreach (char c in text.Normalize(NormalizationForm.FormD).ToLowerInvariant())
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9') b.Append(c);
            else if (b.Length > 0 && b[^1] != '-' && System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark) b.Append('-');
        string s = b.ToString().Trim('-');
        return s.Length == 0 ? "region" : s[..Math.Min(s.Length, 40)].Trim('-');
    }

    /// <summary>A path of ours below <paramref name="root"/>: it may not leave it, nor pass through a link below it.</summary>
    public static string Under(string root, params string[] parts)
    {
        string full = Path.GetFullPath(root).TrimEnd('/', '\\');
        string path = Path.GetFullPath(Path.Combine([full, .. parts]));
        var compare = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!path.StartsWith(full + Path.DirectorySeparatorChar, compare)) throw new RefusedException($"{Clean(path)} is outside {full}");
        for (string? p = path; p != null && p.Length > full.Length; p = Path.GetDirectoryName(p))
            if (IsLink(p)) throw new RefusedException($"{Clean(p)} is a link: nothing is written or deleted through one");
        return path;
    }

    public static bool IsLink(string path) => (File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    /// <summary>Deletes a folder of ours: under the root, with our marker in it, and with no link anywhere inside.</summary>
    public static void DeleteOwned(string root, string dir)
    {
        string path = Under(root, Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(dir)));
        if (!Directory.Exists(path)) return;
        if (!File.Exists(Path.Combine(path, Marker))) throw new RefusedException($"{path} has no {Marker}: it was not made by this tool, so it stays");
        foreach (var e in Directory.EnumerateFileSystemEntries(path, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false }))
            if (IsLink(e)) throw new RefusedException($"{e} is a link: {path} is not deleted");
        Directory.Delete(path, recursive: true);
    }

    /// <summary>Copies a folder's files; links are refused.</summary>
    public static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.EnumerateFiles(from))
        {
            if (IsLink(f)) throw new RefusedException($"{f} is a link");
            File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        }
        foreach (var d in Directory.EnumerateDirectories(from))
        {
            if (IsLink(d)) throw new RefusedException($"{d} is a link");
            Copy(d, Path.Combine(to, Path.GetFileName(d)));
        }
    }

    /// <summary>Text from data or a person, safe to print and to log: no control characters (escape sequences, line breaks), at most 500 characters.</summary>
    public static string Clean(string text)
    {
        var b = new StringBuilder(Math.Min(text.Length, 500));
        foreach (char c in text)
        {
            if (b.Length == 500) break;
            b.Append(char.IsControl(c) || c is '\u2028' or '\u2029' or (>= '\u202a' and <= '\u202e') or (>= '\u2066' and <= '\u2069') ? ' ' : c);
        }
        return b.ToString();
    }
}
