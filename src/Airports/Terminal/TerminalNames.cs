namespace UnitSport.Airports.Terminal;

/// <summary>Gates in few words, for a sign that leads to a building full of them (#2977).</summary>
public static class TerminalNames
{
    /// <summary>A gate's name apart: the letters before its number, and the number (-1 without one).</summary>
    public static (string Letters, int Number) Split(string gate)
    {
        int i = 0, n = 0;
        while (i < gate.Length && !char.IsAsciiDigit(gate[i])) i++;
        string letters = gate[..i];
        if (i == gate.Length) return (letters, -1);
        for (; i < gate.Length && char.IsAsciiDigit(gate[i]) && n < 100000; i++) n = n * 10 + gate[i] - '0';
        return (letters, n);
    }

    /// <summary>
    /// Each building's gates as a sign says them: their letter where no other building has it ("E"), else from the first number to
    /// the last ("A50–A86"); "" for one without gates.
    /// </summary>
    public static string[] Groups(IReadOnlyList<IReadOnlyList<string>> buildings)
    {
        var letters = buildings.Select(b => b.Select(g => Split(g).Letters).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList()).ToList();
        return [.. buildings.Select((b, i) => string.Join(", ", letters[i].Select(l =>
        {
            if (l.Trim().Length > 0 && !letters.Where((_, k) => k != i).Any(o => o.Contains(l))) return l.Trim();
            var its = b.Where(g => Split(g).Letters == l).OrderBy(g => Split(g).Number).ThenBy(g => g, StringComparer.Ordinal).ToList();
            return its.Count == 1 ? its[0] : $"{its[0]}–{its[^1]}";
        })))];
    }
}
