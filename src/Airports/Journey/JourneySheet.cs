using System.Globalization;
using System.Text;

namespace UnitSport.Airports.Journey;

/// <summary>What the frames of one part of the journey took, milliseconds.</summary>
public sealed class FrameTimes
{
    private readonly List<double> _ms = [];
    public int Count => _ms.Count;
    public void Add(double ms) => _ms.Add(ms);
    public double Mean => _ms.Count == 0 ? 0 : _ms.Average();
    public double Worst => _ms.Count == 0 ? 0 : _ms.Max();
}

/// <summary>One part of the way from the road to the seat (#3025): how long it took, what the signs promised, what was wrong.</summary>
public sealed class JourneyPart(string name)
{
    public string Name => name;
    /// <summary>On the way, seconds of the game; what was only waited for is not in it.</summary>
    public double Seconds { get; set; }
    public double Metres { get; set; }
    /// <summary>What the first sign on the way said, minutes on foot; null where none gives a time.</summary>
    public int? Promised { get; set; }
    /// <summary>The time is to the furthest of several places the sign names together, as the signs give it: more than it takes to this one is right.</summary>
    public bool ToFurthest { get; set; }
    /// <summary>Why it failed, null for a part that was done.</summary>
    public string? Why { get; set; }
    /// <summary>What is worth knowing but stops nobody.</summary>
    public List<string> Notes { get; } = [];
    public FrameTimes Frames { get; } = new();

    /// <summary>Minutes for the metres walked, at the pace the signs are made for.</summary>
    public double Needs => Metres / JourneySheet.Pace / 60;

    /// <summary>
    /// Whether the promise is one to go by: the signs give whole minutes, to the furthest place they name, so a minute less than it takes
    /// is wrong, and so is over twice as much and two minutes more.
    /// </summary>
    public bool Kept => Promised is not { } p || Needs <= p + 1 && (ToFurthest || p <= Needs * 2 + 2);
}

/// <summary>The journey's result as a table.</summary>
public static class JourneySheet
{
    /// <summary>A traveller with a bag, metres a second: what the fingerposts and the terminal's signs count with.</summary>
    public const double Pace = 1.2;

    public static bool Good(IEnumerable<JourneyPart> parts) => parts.All(p => p.Why == null && p.Kept);

    public static List<string> Table(IReadOnlyList<JourneyPart> parts)
    {
        string N(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
        var rows = new List<string[]> { new[] { "part", "result", "time", "way", "signs say", "at 1.2 m/s", "frame mean", "worst" } };
        foreach (var p in parts)
            rows.Add([p.Name, p.Why != null ? "FAIL" : p.Kept ? "ok" : "WRONG TIME", N($"{p.Seconds:0} s"), N($"{p.Metres:0} m"), p.Promised is { } m ? N($"{m} min") : "-",
                p.Promised != null ? N($"{p.Needs:0.0} min") : "-", p.Frames.Count == 0 ? "-" : N($"{p.Frames.Mean:0.0} ms"), p.Frames.Count == 0 ? "-" : N($"{p.Frames.Worst:0} ms")]);
        rows.Add(["in all", N($"{parts.Count(p => p.Why == null && p.Kept)} of {parts.Count}"), N($"{parts.Sum(p => p.Seconds):0} s"), N($"{parts.Sum(p => p.Metres):0} m"), "", "", "", ""]);
        var wide = Enumerable.Range(0, rows[0].Length).Select(c => rows.Max(r => r[c].Length)).ToArray();
        var lines = new List<string>();
        foreach (var r in rows)
        {
            var b = new StringBuilder("|");
            for (int c = 0; c < r.Length; c++) b.Append(' ').Append(r[c].PadRight(wide[c])).Append(" |");
            lines.Add(b.ToString());
            if (lines.Count == 1) lines.Add("|" + string.Concat(wide.Select(w => new string('-', w + 2) + "|")));
        }
        foreach (var p in parts)
        {
            if (p.Why != null) lines.Add($"{p.Name}: {p.Why}");
            else if (!p.Kept) lines.Add(N($"{p.Name}: the signs say {p.Promised} min, it is {p.Needs:0.0} at their own pace"));
            foreach (string note in p.Notes) lines.Add($"{p.Name}: ({note})");
        }
        return lines;
    }
}
