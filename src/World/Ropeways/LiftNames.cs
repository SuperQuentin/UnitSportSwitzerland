using System;

namespace UnitSport.World.Ropeways;

/// <summary>
/// A lift's name as a board, a prompt or the control panel writes it (#3383). Most have under 30 letters, but a line joined
/// from sections carries all their names ("FlemXpress Flims - Foppa - … - Nagens Sura", 121). Pure.
/// </summary>
public static class LiftNames
{
    /// <summary>The most letters one line of a board takes at the big size, and at the smaller one of two lines.</summary>
    public const int OneLine = 24, TwoLines = 44;

    private const string Sep = " - ", Gap = " … ";

    /// <summary>The name, or its first and last place when it is too long for two lines of a board.</summary>
    public static string Short(string name)
    {
        if (Fits(name)) return name;
        int first = name.IndexOf(Sep, StringComparison.Ordinal), last = name.LastIndexOf(Sep, StringComparison.Ordinal);
        if (first > 0 && last > first)
        {
            string ends = name[..first] + Gap + name[(last + Sep.Length)..];
            // a cut inside brackets would leave one open
            if (Fits(ends) && ends.Split('(').Length == ends.Split(')').Length) return ends;
        }
        return name[..(TwoLines - 1)].TrimEnd(' ', '-', '(') + "…";
    }

    /// <summary>The name on a board: one line, or two of about the same length, parted at a dash if one is near the middle.</summary>
    public static (string First, string Second) Lines(string name)
    {
        name = Short(name);
        if (name.Length <= OneLine || Split(name) is not { } at) return (name, "");
        return (name[..at].TrimEnd(), name[at..].TrimStart());
    }

    /// <summary>What to call a lift: its name and what it is, "Médran gondola"; a name that already ends so says it once.</summary>
    public static string Called(string name, string kind) =>
        name.Length == 0 ? kind : name.Equals(kind, StringComparison.OrdinalIgnoreCase) || name.EndsWith(" " + kind, StringComparison.OrdinalIgnoreCase)
            ? Short(name) : $"{Short(name)} {kind}";

    /// <summary>With a capital letter, as a line of its own starts.</summary>
    public static string Sentence(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private static bool Fits(string name) =>
        name.Length <= OneLine || (Split(name) is { } at ? Math.Max(at, name.Length - at - 1) : name.Length) <= TwoLines;

    /// <summary>The space nearest the middle to break at; one behind a dash counts as 6 letters nearer. Null: no space.</summary>
    private static int? Split(string name)
    {
        int? best = null;
        int least = int.MaxValue;
        for (int i = 1; i < name.Length - 1; i++)
        {
            // never leave a dash to start the second line
            if (name[i] != ' ' || name[i + 1] is '-' or '…') continue;
            int off = Math.Abs(2 * i - name.Length) - (name[i - 1] is '-' or '…' ? 12 : 0);
            if (off < least) (least, best) = (off, i);
        }
        return best;
    }
}
