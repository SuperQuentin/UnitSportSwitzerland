using System.Text.RegularExpressions;

namespace UnitSport.Airports.Airfield;

/// <summary>Which names of the open data go on a sign or the ground, and how.</summary>
public static partial class SignText
{
    [GeneratedRegex(@"^[A-Z]{1,2}\d{0,2}$")]
    private static partial Regex Taxiway();

    [GeneratedRegex(@"^[A-Z0-9][A-Z0-9 .\-]{0,5}$")]
    private static partial Regex Stand();

    /// <summary>A taxiway's designator (A, B7, TA2), not a remark or a name.</summary>
    public static bool IsTaxiway(string reference) => Taxiway().IsMatch(reference);

    /// <summary>A stand's ref as painted; empty for what is no number (a list, a sentence).</summary>
    public static string Painted(string reference)
    {
        string s = reference.Trim().ToUpperInvariant();
        return Stand().IsMatch(s) && s.All(PaintFont.Has) ? s : "";
    }
}
