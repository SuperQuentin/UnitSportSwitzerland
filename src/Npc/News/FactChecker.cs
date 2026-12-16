using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace UnitSport.Npc.News;

// Plain C# (linked into the unit tests and tools/NewsService). Port of tools/npc-eval/factcheck.py (#2343).

/// <summary>
/// Does a written line keep every number, date, time and name of a <see cref="NewsFact"/>, name its source and add no
/// number of its own? A small model's line is untrusted: the regexes carry a timeout and nothing here throws on it.
/// </summary>
public static class FactChecker
{
    public sealed record Result(IReadOnlyList<string> Missing, IReadOnlyList<string> Invented)
    {
        public bool Ok => Missing.Count == 0 && Invented.Count == 0;
        public override string ToString() => Ok ? "ok" : $"missing: [{string.Join(", ", Missing)}]; invented: [{string.Join(", ", Invented)}]";
    }

    static readonly Dictionary<string, int> Months = BuildMonths();

    static Dictionary<string, int> BuildMonths()
    {
        string[] names =
        [
            "januar janvier gennaio january janner", "februar fevrier febbraio february", "marz maerz mars marzo march",
            "april avril aprile", "mai mai maggio may", "juni juin giugno june", "juli juillet luglio july",
            "august aout agosto", "september septembre settembre", "oktober octobre ottobre october",
            "november novembre novembre", "dezember decembre dicembre december",
        ];
        var d = new Dictionary<string, int>();
        for (int i = 0; i < names.Length; i++)
            foreach (var n in names[i].Split(' ')) d[n] = i + 1;
        return d;
    }

    // Thousands separators after folding: space (NFKD turns no-break and narrow no-break spaces into it), ' and the typographic '.
    const string Sep = @"[ '’   ]";
    const string Digits = "[0-9]";
    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);
    const RegexOptions Opts = RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture;

    // One named group per alternative and per part (the Python reads m.lastgroup and numbered groups). The am/pm
    // alternative comes first so "2:30 pm" is not read as "2:30". "one".."twelve" are read only in the line.
    static readonly Regex Pat = new(
        @"(?<ampm>(?<![0-9.,:])(?<ah>[0-9]{1,2})(?:[:.](?<amin>[0-9]{2}))?\s?(?<ap>[ap])\.?m\.?(?![a-z]))"
        + @"|(?<date>(?<![0-9.])(?<dd>[0-9]{1,2})\.\s?(?<dm>[0-9]{1,2})\.(?:\s?[0-9]{4}|\s?[0-9]{2})?(?![0-9]))"
        + @"|(?<mdate>(?<![0-9])(?<md>[0-9]{1,2})(?:er|\.|e|°|º|st|nd|rd|th)?\s*(?:of\s+)?(?<mm>" + string.Join("|", Months.Keys.OrderByDescending(k => k.Length).ThenBy(k => k, StringComparer.Ordinal)) + @")\b)"
        + @"|(?<time>(?<![0-9.,])(?<th>[0-9]{1,2})\s?[:h]\s?(?<tm>[0-9]{2})(?![0-9]))"
        + @"|(?<time2>(?<![0-9.,])(?<t2h>[0-9]{1,2})\.(?<t2m>[0-9]{2})(?=\s?(?:uhr|h\b|heures?|ore\b)))"
        + @"|(?<hour>(?<![0-9.,:])(?<hh>[0-9]{1,2})\s?(?:uhr|h\b|heures?\b))"
        + @"|(?<ore>\bore\s+(?<oh>[0-9]{1,2})\b)"
        + @"|(?<num>[0-9]+(?:" + Sep + @"[0-9]{3})*(?:[.,][0-9]+)?)"
        + @"|(?<word>\b(?:zero|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve)\b)",
        Opts, Timeout);

    static readonly string[] Words = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve"];
    // "-3", "minus 3", "3 degrees below zero". A dash after a digit is a range ("8 - 10"), after a letter a hyphen.
    const string Value = @"(?<v>[0-9]+(?:[.,][0-9]+)?|zero|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve)";
    static readonly Regex Negative = new(
        @"(?:(?<![0-9]\s?)(?<![a-z])[-\u2212\u2013]\s?|\bminus\s+)" + Value
        + "|" + Value + @"\s*(?:°\s?c?|degrees?)?\s*(?:celsius\s+)?below\s+(?:zero|freezing)", Opts, Timeout);
    static readonly Regex BelowZero = new(@"\bbelow\s+zero\b", Opts | RegexOptions.IgnoreCase, Timeout);
    static readonly Regex SepRe = new(Sep, Opts, Timeout);
    static readonly Regex NonAlnum = new("[^a-z0-9]+", Opts, Timeout);
    static readonly Regex Saint = new(@"\b(?:sankt|saint|sant|san)\b", Opts, Timeout);
    static readonly Regex Spaces = new(@"\s+", Opts, Timeout);

    static string Fold(string text)
    {
        var t = text.ToLowerInvariant().Replace("ß", "ss", StringComparison.Ordinal).Normalize(NormalizationForm.FormKD);
        var sb = new StringBuilder(t.Length);
        foreach (var c in t)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString();
    }

    static string Clean(string intPart, string frac = "")
    {
        var i = intPart.TrimStart('0');
        if (i.Length == 0) i = "0";
        var f = frac.TrimEnd('0');
        return f.Length > 0 ? i + "." + f : i;
    }

    static int I(string s) => int.Parse(s, NumberStyles.None, CultureInfo.InvariantCulture);
    static string T(int h, int m) => "t:" + h.ToString(CultureInfo.InvariantCulture) + ":" + m.ToString("00", CultureInfo.InvariantCulture);
    static string T(string h, string m) => T(I(h), I(m));
    static string D(string d, string m) => "d:" + I(d).ToString(CultureInfo.InvariantCulture) + "." + I(m).ToString(CultureInfo.InvariantCulture);

    /// <summary>Each number, date and time in the text with its candidate readings (n: number, t: time, d: date).</summary>
    static List<(string Raw, HashSet<string> Cands)> Extract(string text, bool words)
    {
        var res = new List<(string, HashSet<string>)>();
        foreach (Match m in Pat.Matches(Fold(text)))
        {
            var c = new HashSet<string>();
            string G(string g) => m.Groups[g].Value;
            if (m.Groups["ampm"].Success)
            {
                int h = I(G("ah"));
                int min = m.Groups["amin"].Success ? I(G("amin")) : 0;
                if (h is >= 1 and <= 12 && min < 60)
                {
                    int h24 = G("ap") == "p" ? h % 12 + 12 : h % 12;
                    c.Add(T(h24, min));
                    if (!m.Groups["amin"].Success) { c.Add("n:" + h24.ToString(CultureInfo.InvariantCulture)); c.Add("n:" + h.ToString(CultureInfo.InvariantCulture)); }
                }
            }
            else if (m.Groups["date"].Success) c.Add(D(G("dd"), G("dm")));
            else if (m.Groups["mdate"].Success) c.Add(D(G("md"), Months[G("mm")].ToString(CultureInfo.InvariantCulture)));
            else if (m.Groups["time"].Success)
            {
                if (I(G("th")) < 24 && I(G("tm")) < 60) c.Add(T(G("th"), G("tm")));
            }
            else if (m.Groups["time2"].Success) c.Add(T(G("t2h"), G("t2m")));
            else if (m.Groups["hour"].Success) { c.Add(T(G("hh"), "0")); c.Add("n:" + Clean(G("hh"))); }
            else if (m.Groups["ore"].Success) { c.Add(T(G("oh"), "0")); c.Add("n:" + Clean(G("oh"))); }
            else if (m.Groups["word"].Success)
            {
                if (!words) continue;
                c.Add("n:" + Array.IndexOf(Words, m.Value).ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                var s = SepRe.Replace(m.Value, "");
                int p = s.IndexOfAny(['.', ',']);
                if (p < 0) c.Add("n:" + Clean(s));
                else
                {
                    string a = s[..p], b = s[(p + 1)..];
                    c.Add("n:" + Clean(a, b));
                    if (b.Length == 3 && a.Length is >= 1 and <= 3 && a != "0") c.Add("n:" + Clean(a + b)); // 1.200 / 1,200 may be a thousand separator
                    if (a.Length <= 2 && b.Length == 2 && I(a) < 24 && I(b) < 60) c.Add(T(a, b));
                    if (a.Length <= 2 && b.Length <= 2 && I(a) is >= 1 and <= 31 && I(b) is >= 1 and <= 12) c.Add(D(a, b));
                }
            }
            // a reading that cannot be ("13 pm") stays in the line's list with no candidate: nothing in the fact allows it
            if (c.Count > 0 || words) res.Add((m.Value.Trim(), c));
        }
        return res;
    }

    /// <summary>The values written as negative: a line that loses a frost's minus sign is wrong, whatever its digits say.</summary>
    static HashSet<string> Negatives(string text)
    {
        var res = new HashSet<string>();
        foreach (Match m in Negative.Matches(Fold(text)))
        {
            var v = m.Groups["v"].Value;
            int w = Array.IndexOf(Words, v);
            int p = v.IndexOfAny(['.', ',']);
            res.Add(w >= 0 ? w.ToString(CultureInfo.InvariantCulture) : p < 0 ? Clean(v) : Clean(v[..p], v[(p + 1)..]));
        }
        return res;
    }

    // A time or date also allows its parts: "14:30" allows a bare 14 and 30.
    static HashSet<string> Components(IEnumerable<string> cands)
    {
        var comp = new HashSet<string>();
        foreach (var c in cands)
        {
            if (c.StartsWith("t:", StringComparison.Ordinal))
            {
                var p = c[2..].Split(':');
                comp.Add("n:" + Clean(p[0])); comp.Add("n:" + Clean(p[1]));
            }
            else if (c.StartsWith("d:", StringComparison.Ordinal))
            {
                var p = c[2..].Split('.');
                comp.Add("n:" + Clean(p[0])); comp.Add("n:" + Clean(p[1]));
            }
        }
        return comp;
    }

    // Folded, "Sankt/Saint/San" = "St", ae/oe/ue = a/o/u, padded with spaces so a name matches whole words only.
    static string NameNorm(string s)
    {
        var t = NonAlnum.Replace(Fold(s), " ");
        t = Saint.Replace(t, "st");
        t = t.Replace("ae", "a", StringComparison.Ordinal).Replace("oe", "o", StringComparison.Ordinal).Replace("ue", "u", StringComparison.Ordinal);
        return " " + Spaces.Replace(t, " ").Trim() + " ";
    }

    public static Result Check(string line, NewsFact fact)
    {
        var missing = new List<string>();
        var invented = new List<string>();
        try
        {
            var lineNeg = Negatives(line);
            var lineToks = Extract(BelowZero.Replace(line, "below freezing"), words: true);
            var lineC = new HashSet<string>(lineToks.SelectMany(t => t.Cands));
            var allowed = new HashSet<string>();
            foreach (var n in fact.Numbers)
            {
                var toks = Extract(n, words: false);
                foreach (var (_, c) in toks) { allowed.UnionWith(c); allowed.UnionWith(Components(c)); }
                if (toks.Count > 0 && !toks.Any(t => t.Cands.Overlaps(lineC)) || Negatives(n).Any(v => !lineNeg.Contains(v))) missing.Add(n);
            }
            var ctx = Context(fact);
            foreach (var (_, c) in Extract(ctx, words: false)) { allowed.UnionWith(c); allowed.UnionWith(Components(c)); }

            var factNeg = Negatives(ctx);
            foreach (var n in fact.Numbers) factNeg.UnionWith(Negatives(n));
            foreach (var v in lineNeg) if (!factNeg.Contains(v)) invented.Add("-" + v);

            var nline = NameNorm(line);
            foreach (var alts in fact.Names)
                if (alts.Length > 0 && !alts.Any(a => nline.Contains(NameNorm(a), StringComparison.Ordinal))) missing.Add(alts[0]);
            // "the Swiss Seismological Service" is said as "Swiss Seismological Service" too.
            var src = fact.Source.StartsWith("the ", StringComparison.OrdinalIgnoreCase) ? fact.Source[4..] : fact.Source;
            if (!nline.Contains(NameNorm(src), StringComparison.Ordinal)) missing.Add(fact.Source);

            // "one" is mostly a pronoun: it satisfies a fact number of 1 but is never invented.
            foreach (var (raw, c) in lineToks)
                if (!c.Overlaps(allowed) && raw != "one") invented.Add(raw);
        }
        catch (RegexMatchTimeoutException)
        {
            invented.Add("<unreadable line>");
        }
        return new Result(missing, invented);
    }

    static string Context(NewsFact fact) =>
        string.Join(" ", fact.What, fact.Where, fact.When, string.Join(" ", fact.Names.Select(a => string.Join(" ", a))), fact.Source);

    // ---- remarks (#2412): what an NPC says in passing. It may leave details out; it may not add or change one.

    // Padded, folded words: a word or a phrase is found whole, never inside another word.
    static string Pad(string s) => " " + Spaces.Replace(NonAlnum.Replace(Fold(s), " "), " ").Trim() + " ";

    static readonly Regex ClockTime = new(@"[0-9]\s?[:h]\s?[0-9]{2}|[0-9]\s?[ap]\.?m\b|o'clock|\b[0-9]{1,2}\s?(?:uhr|h)\b", Opts, Timeout);
    static readonly Regex LevelRe = new(@"\blevel\s+([0-9])\b", Opts, Timeout);
    static readonly Regex Capital = new(@"\p{Lu}\p{L}*", Opts, Timeout);

    /// <summary>
    /// Words that make a fact smaller, bigger, over, earlier or later than it is, or point it another way. A remark may use one
    /// only if the fact already does: "the avalanche danger is considerable" never becomes "low" or "nothing to worry about".
    /// </summary>
    static readonly string[] Shifts =
    [
        // smaller, calmer, over
        "minor", "slight", "slightly", "mild", "harmless", "safe", "safely", "calm", "quiet", "small", "tiny", "little", "light", "gentle", "low", "moderate",
        "limited", "manageable", "fine", "okay", "ok", "normal", "worry", "worries", "worried", "panic", "ended", "finished", "lifted", "cancelled", "canceled",
        "resolved", "cleared", "stopped", "no longer", "all clear", "called off", "under control", "no danger", "no risk", "not dangerous", "not serious", "is over", "are over", "was over",
        // bigger
        "severe", "extreme", "extremely", "huge", "massive", "major", "serious", "deadly", "terrible", "awful", "dramatic", "catastrophic", "record", "worst", "biggest",
        "big", "bigger", "very", "really", "incredibly", "high", "higher", "heavy", "torrential",
        // a feeling the figures do not give ("5 to 8 degrees" is not "warm"), and a hedge that changes a forecast
        "warm", "hot", "chilly", "cold", "freezing", "cool", "balmy", "sunny", "mostly", "plenty",
        // "just moderate" shrinks it, "still" and "again" say it has been so before
        "just", "only", "merely", "simply", "still", "again", "already", "anymore", "yet", "usual", "usually", "normally", "typical", "typically",
        // it stays so, it remains so; and the speaker is not there ("we'll have 3 degrees")
        "stays", "remains", "remain", "keeps", "we", "our", "us",
        // direction and trend
        "north", "south", "east", "west", "northern", "southern", "eastern", "western", "rising", "falling", "dropping", "climbing", "increasing", "decreasing",
        "warmer", "colder", "cooler", "hotter", "stronger", "weaker", "worse", "better", "earlier", "later",
        // when: the pack is read hours after the fact
        "today", "tonight", "tomorrow", "yesterday", "morning", "afternoon", "evening", "noon", "midnight", "weekend", "now", "currently", "moment", "recently",
        "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday",
    ];

    // A remark about a kind of news has to be about it.
    static readonly Dictionary<NewsKind, Regex> Subjects = new()
    {
        [NewsKind.Weather] = new(@"rain|snow|wind|gust|storm|frost|freez|cold|warm|hot|heat|sun|cloud|fog|weather|forecast|degree|temperature|chill|mild|thunder|\bice|icy|dry|wet|shower|drizzle|hail|breez|blow", Opts, Timeout),
        [NewsKind.Avalanche] = new(@"avalanche", Opts, Timeout),
        [NewsKind.Quake] = new(@"quake|tremor|shak|magnitude|rumbl", Opts, Timeout),
        [NewsKind.Rail] = new(@"train|rail|track|line|station|delay|service|connection|cancel", Opts, Timeout),
        [NewsKind.Road] = new(@"bus|tram|road|traffic|delay|service|line|cancel|transport", Opts, Timeout),
        [NewsKind.Fire] = new(@"fire|blaze|smoke|burn|flame", Opts, Timeout),
        [NewsKind.Accident] = new(@"accident|crash|collision|hurt|injur|dead|died|killed|victim|death", Opts, Timeout),
    };
    static readonly Regex Canton = new(@"\s*\([^)]*\)", Opts, Timeout); // "Wil (SG)": the code tells apart two towns, nobody says it
    static readonly Regex Caution = new(@"danger|risk|warning|careful|care\b|caution|alert|beware|watch out|unstable|treacherous", Opts, Timeout);
    // parts of a name that say what it is, not where
    static readonly HashSet<string> Generic = ["area", "region", "valley", "upper", "lower", "lake", "mountain", "canton", "station", "centre", "center"];

    // Rough place: a whole word of the name that is not generic and has five letters or more ("Bagnes" for "Haut Val de Bagnes"), else the whole name.
    static bool SaysPlace(string paddedLine, string name)
    {
        var parts = NameNorm(Canton.Replace(name, "")).Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var sig = parts.Where(p => p.Length >= 5 && !Generic.Contains(p)).ToList();
        return sig.Count > 0 ? sig.Any(p => paddedLine.Contains(" " + p + " ", StringComparison.Ordinal)) : paddedLine.Contains(NameNorm(Canton.Replace(name, "")), StringComparison.Ordinal);
    }

    /// <summary>
    /// The lighter check for a remark (#2412): nothing is required but the subject and a rough place; nothing may be invented or changed.
    /// Rejects a number the fact does not hold (or one that lost its minus sign), a wrong "level", a clock time, a capitalised name the fact
    /// does not hold, and a <see cref="Shifts">word that shifts</see> the fact. Not caught: a place at the start of a sentence, a swapped low and high.
    /// </summary>
    public static Result CheckRemark(string line, NewsFact fact)
    {
        var missing = new List<string>();
        var invented = new List<string>();
        try
        {
            var ctx = Context(fact);
            var nctx = NameNorm(ctx);
            var nline = NameNorm(line);

            // numbers: any number in the line must be one the fact has, with its sign
            var allowed = new HashSet<string>();
            foreach (var n in fact.Numbers)
                foreach (var (_, c) in Extract(n, words: false)) { allowed.UnionWith(c); allowed.UnionWith(Components(c)); }
            foreach (var (_, c) in Extract(ctx, words: false)) { allowed.UnionWith(c); allowed.UnionWith(Components(c)); }
            var toks = Extract(BelowZero.Replace(line, "below freezing"), words: true);
            var lineC = new HashSet<string>(toks.SelectMany(t => t.Cands));
            foreach (var (raw, c) in toks)
                if (!c.Overlaps(allowed) && raw != "one") invented.Add(raw);
            var lineNeg = Negatives(line);
            var factNeg = Negatives(ctx);
            foreach (var n in fact.Numbers) factNeg.UnionWith(Negatives(n));
            foreach (var v in lineNeg) if (!factNeg.Contains(v)) invented.Add("-" + v);
            foreach (var v in factNeg) if (lineC.Contains("n:" + v) && !lineNeg.Contains(v)) invented.Add(v + " without its minus");

            var factLevels = LevelRe.Matches(Fold(ctx)).Select(m => m.Groups[1].Value).ToHashSet();
            foreach (Match m in LevelRe.Matches(Fold(line)))
                if (!factLevels.Contains(m.Groups[1].Value)) invented.Add("level " + m.Groups[1].Value);

            var clock = ClockTime.Match(Fold(line));
            if (clock.Success) invented.Add(clock.Value.Trim() + " (no clock time in a remark)");

            // names: a capitalised word inside a sentence that the fact does not hold is a place or a name made up
            foreach (Match m in Capital.Matches(line))
            {
                string w = m.Value;
                int i = m.Index - 1;
                while (i >= 0 && line[i] == ' ') i--;
                if (i < 0 || ".!?\"“”«»—–:".Contains(line[i])) continue; // opens a sentence
                if (w == "I" || w is "Swiss" or "Switzerland") continue;
                if (!nctx.Contains(NameNorm(w), StringComparison.Ordinal)) invented.Add(w);
            }

            // words that shift the fact
            string pl = Pad(line), pc = Pad(ctx);
            foreach (var q in Shifts)
                if (pl.Contains(" " + q + " ", StringComparison.Ordinal) && !pc.Contains(" " + q + " ", StringComparison.Ordinal)) invented.Add(q);

            // subject and rough place
            if (Subjects.TryGetValue(fact.Kind, out var subject) && (!subject.IsMatch(Fold(line)) || fact.Kind == NewsKind.Avalanche && !Caution.IsMatch(Fold(line))))
                missing.Add(fact.Kind.ToString().ToLowerInvariant());
            if (fact.Names.Length > 0 && !fact.Names.Any(alts => alts.Any(a => SaysPlace(nline, a))))
                missing.Add(fact.Names[0].FirstOrDefault() ?? "place");
        }
        catch (RegexMatchTimeoutException)
        {
            invented.Add("<unreadable line>");
        }
        return new Result(missing, invented.Distinct().ToList());
    }
}
