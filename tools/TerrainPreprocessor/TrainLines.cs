namespace UnitSport.Tools.Preprocessor;

/// <summary>The train lines' pure rules (#76 T1), shared by <c>TransitStage</c> and the tests.</summary>
public static class TrainLines
{
    /// <summary>The index range [from, to) from the first true to the last; (0, 0) when there is none.</summary>
    public static (int From, int To) Span(IReadOnlyList<bool> inside)
    {
        int first = -1, last = -1;
        for (int i = 0; i < inside.Count; i++)
            if (inside[i]) { if (first < 0) first = i; last = i; }
        return first < 0 ? (0, 0) : (first, last + 1);
    }

    /// <summary>
    /// A train operator's id part (#76): the first acronym its name carries, three capitals or more first (<c>Schweizerische Bundesbahnen
    /// SBB</c> → <c>sbb</c>, <c>BLS AG (bls)</c> → <c>bls</c>), else <see cref="Gtfs.Slug"/>.
    /// </summary>
    public static string OperatorSlug(string name)
    {
        var words = name.Split(' ', '(', ')').Where(w => w.Length >= 2 && w.All(char.IsLetter)).ToList();
        var caps = words.Where(w => w.All(char.IsUpper)).ToList();
        var acronym = caps.FirstOrDefault(w => w.Length >= 3) ?? caps.FirstOrDefault();
        return (acronym ?? Gtfs.Slug(name)).ToLowerInvariant();
    }

    /// <summary>
    /// A track number as the platforms' OSM refs write it (#76): trimmed, a sector suffix dropped (<c>3AB</c>, <c>3 A-D</c> →
    /// <c>3</c>); letters alone (a bus quay) kept.
    /// </summary>
    public static string NormalisePlatform(string code)
    {
        var c = code.Trim();
        int digits = 0;
        while (digits < c.Length && char.IsDigit(c[digits])) digits++;
        return digits > 0 ? c[..digits] : c;
    }
}
