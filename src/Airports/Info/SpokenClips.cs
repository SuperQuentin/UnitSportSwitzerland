using System.Globalization;
using System.Text;
using UnitSport.Airports.Flights;
using UnitSport.Terrain.Format;

namespace UnitSport.Airports.Info;

// Plain C#, no Godot: linked into the unit tests and tools/AirportVoice (docs/notes/world/airport-voice.md).

public enum ClipKind { Phrase, Airline, City, Letter, Digit, Hour, Minute, Number }

/// <summary>A few words recorded once (#3026): what the voice says, and whether it falls because a sentence ends there.</summary>
public readonly record struct SpokenClip(StreetLanguage Language, string Say, bool End, ClipKind Kind)
{
    /// <summary>Its file in the bank's folder, without the ending. Two that sound alike are one.</summary>
    public string File
    {
        get
        {
            var b = new StringBuilder(SpokenWords.Code(Language)).Append('/');
            foreach (char c in Say.Normalize(NormalizationForm.FormD).ToLowerInvariant())
                if (char.IsAsciiLetterOrDigit(c)) b.Append(c);
                else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && b[^1] is not ('-' or '/')) b.Append('-');
            // (the letters alone would make one of "Málaga" and "Malaga")
            return b.Append(b[^1] is '-' or '/' ? "" : "-").Append((FlightRules.Hash(Say) & 0xffff).ToString("x4", CultureInfo.InvariantCulture)).Append(End ? "-end" : "").ToString();
        }
    }
}

/// <summary>A clip of a sentence, and the quiet after it, seconds.</summary>
public readonly record struct SpokenPart(SpokenClip Clip, double Pause);

/// <summary>Cuts what the speakers say into the clips real airports stitch: phrases, airline, city, letters and digits, hour and minutes.</summary>
public static class SpokenCut
{
    /// <summary>The quiet between two words, two digits, an airline's code and the number, and at a sentence's marks, seconds.</summary>
    public const double Word = 0.05, Digit = 0.04, Group = 0.12, Comma = 0.2, Colon = 0.28, Stop = 0.45;

    /// <summary>The clips of a line with these values in it, as <see cref="InfoWords.Call"/> writes it; null when it cannot be said in clips.</summary>
    public static List<SpokenPart>? Line(InfoCall call, StreetLanguage l, string airline, string number, string city, string place, string time)
    {
        if (!SpokenWords.Speaks(l)) return null;
        var parts = new List<SpokenPart>();
        string text = InfoWords.Template(call, l);
        void Add(string say, ClipKind kind, double pause = Word) => parts.Add(new(new(l, say, false, kind), pause));
        void Mark(double pause, bool end)
        {
            if (parts.Count > 0) parts[^1] = new(parts[^1].Clip with { End = end }, pause);
        }
        int from = 0;
        // (a capital is not heard: "Le vol" and "le vol" are one clip; a German noun keeps its own)
        void Words(int to)
        {
            if (text[from..to].Trim() is { Length: > 0 } words) Add(l == StreetLanguage.German ? words : char.ToLowerInvariant(words[0]) + words[1..], ClipKind.Phrase);
        }
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is '.' or ':' or ',')
            {
                Words(i);
                Mark(c == '.' ? Stop : c == ':' ? Colon : Comma, c == '.');
                from = i + 1;
            }
            else if (c == '{')
            {
                Words(i);
                int value = text[i + 1] - '0';
                bool said = value switch
                {
                    0 => Name(airline, ClipKind.Airline),
                    1 => Spell(number),
                    2 => Name(SpokenWords.Placed(city, l), ClipKind.City),
                    3 => Spell(place),
                    _ => call == InfoCall.DelayMinutes ? Minutes(time) : Clock(time),
                };
                if (!said) return null;
                from = (i += 2) + 1;
            }
        }
        Words(text.Length);
        if (parts.Count > 0) parts[^1] = parts[^1] with { Pause = 0 };
        return parts;

        bool Name(string s, ClipKind kind) { if (s.Length > 0) Add(s, kind); return s.Length > 0; }
        bool Spell(string s)
        {
            int before = parts.Count;
            foreach (char c in s)
                if (char.IsAsciiDigit(c)) Add(SpokenWords.Number(l, c - '0'), ClipKind.Digit, Digit);
                else if (char.IsAsciiLetter(c)) Add(SpokenWords.Letter(l, char.ToUpperInvariant(c)), ClipKind.Letter, Digit);
                else if (c is ' ' or '-' && parts.Count > before) parts[^1] = parts[^1] with { Pause = Group };
                else return false;
            if (parts.Count == before) return false;
            parts[^1] = parts[^1] with { Pause = Word };
            return true;
        }
        bool Clock(string s)
        {
            if (!TimeOnly.TryParseExact(s, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return false;
            var (hour, minutes) = SpokenWords.Time(l, t.Hour, t.Minute);
            Add(hour, ClipKind.Hour);
            if (minutes != null) Add(minutes, ClipKind.Minute);
            return true;
        }
        bool Minutes(string s)
        {
            if (!int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n > 99) return false;
            Add(SpokenWords.Number(l, n, feminine: true), ClipKind.Number);
            return true;
        }
    }

    /// <summary>A shorter delay is only on the boards, minutes.</summary>
    public const int ShortestDelay = 15;
    /// <summary>The longest delay with clips under the game's clock, minutes: that clock holds none much over an hour.</summary>
    public const int LongestDelay = 90;

    /// <summary>
    /// Every clip some flights can ever need, once each: every sentence with every airline, every city, every letter and digit,
    /// every minute of the day. In the order of the sentences.
    /// </summary>
    public static List<SpokenClip> All(IEnumerable<(StreetLanguage Language, IReadOnlyCollection<string> Airlines, IReadOnlyCollection<string> Cities)> places)
    {
        var all = new Dictionary<string, SpokenClip>(StringComparer.Ordinal);
        foreach (var (l, airlines, cities) in places)
            foreach (var call in Enum.GetValues<InfoCall>())
            {
                string usual = call == InfoCall.DelayMinutes ? "15" : "10:10";
                void Take(string airline = "Swiss", string number = "LX 1", string city = "London", string place = "1", string? time = null)
                {
                    foreach (var p in Line(call, l, airline, number, city, place, time ?? usual) ?? [])
                        // (the stand-ins above are listed only where they are really flown)
                        if (p.Clip.Kind switch { ClipKind.Airline => airlines.Contains(airline), ClipKind.City => cities.Contains(city), _ => true }) all.TryAdd(p.Clip.File, p.Clip);
                }
                foreach (string a in airlines.Order(StringComparer.Ordinal)) Take(airline: a);
                foreach (string c in cities.Order(StringComparer.Ordinal)) Take(city: c);
                foreach (char c in "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789") Take(number: $"{c}", place: $"{c}");
                foreach (char c in "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789") Take(place: $"{c}1");
                if (call == InfoCall.DelayMinutes) for (int n = ShortestDelay; n <= LongestDelay; n++) Take(time: n.ToString(CultureInfo.InvariantCulture));
                if (call != InfoCall.Delay) continue;
                for (int m = 0; m < 60; m++) Take(time: FormattableString.Invariant($"10:{m:00}"));
                for (int h = 0; h < 24; h++) foreach (string m in new[] { "00", "10" }) Take(time: FormattableString.Invariant($"{h:00}:{m}"));
            }
        return [.. all.Values];
    }

    /// <summary>About how long a voice takes for a clip, seconds: fourteen letters a second, and its first and last sound.</summary>
    public static double About(SpokenClip c) => Math.Round(0.2 + c.Say.Length / 14.0 + (c.End ? 0.08 : 0), 2);
}

/// <summary>
/// How long every clip of a voice is. The game carries this table whether or not it has the sounds, so everybody's queue of
/// announcements runs alike: who has no sounds hears babble in the same seconds.
/// </summary>
public sealed class ClipTable
{
    private const string Resource = "airport_voice.tsv", Head = "# voice: ";
    private readonly Dictionary<string, double> _seconds = new(StringComparer.Ordinal);

    public static readonly ClipTable None = new("");
    /// <summary>The table built into the game; empty until a voice has been chosen.</summary>
    public static ClipTable Shipped { get; } = ReadShipped();

    public string Voice { get; }
    public int Count => _seconds.Count;

    private ClipTable(string voice) => Voice = voice;

    public ClipTable(string voice, IEnumerable<(SpokenClip Clip, double Seconds)> clips) : this(voice)
    {
        foreach (var (c, s) in clips) _seconds[c.File] = Math.Round(s, 3);
    }

    public double? Seconds(SpokenClip c) => Seconds(c.File);
    public double? Seconds(string file) => _seconds.TryGetValue(file, out double s) ? s : null;
    public IEnumerable<string> Files => _seconds.Keys;

    public bool Same(ClipTable o) => Voice == o.Voice && Count == o.Count && _seconds.All(p => o._seconds.TryGetValue(p.Key, out double s) && Math.Abs(s - p.Value) < 1e-6);

    /// <summary>
    /// The text of <c>clips.tsv</c>: <c># voice: name</c>, then file, kind, seconds and words, with tabs. Null without a voice's name:
    /// the list of what is to be recorded, whose seconds are guessed, is no table.
    /// </summary>
    public static ClipTable? Parse(string text)
    {
        ClipTable? t = null;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.StartsWith(Head, StringComparison.Ordinal)) t = new ClipTable(line[Head.Length..].Trim());
            else if (line.Length > 0 && line[0] != '#')
            {
                string[] c = line.Split('\t');
                if (t == null || c.Length < 3 || !double.TryParse(c[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double s) || s is not (> 0 and < 60)) return null;
                t._seconds[c[0]] = s;
            }
        }
        return t is { Voice.Length: > 0, Count: > 0 } ? t : null;
    }

    /// <summary>Lines for <see cref="Parse"/>, or for the list of what is to be recorded (<paramref name="voice"/> null).</summary>
    public static string Write(string? voice, IEnumerable<(SpokenClip Clip, double Seconds)> clips)
    {
        var b = new StringBuilder(voice == null ? "# to be recorded; the seconds are guessed\n" : Head + voice + "\n").Append("# file\tkind\tseconds\twords\n");
        foreach (var (c, s) in clips) b.Append(CultureInfo.InvariantCulture, $"{c.File}\t{c.Kind}\t{s:0.###}\t{c.Say}\n");
        return b.ToString();
    }

    private static ClipTable ReadShipped()
    {
        using var s = typeof(ClipTable).Assembly.GetManifestResourceStream(Resource);
        if (s == null) return None;
        using var r = new System.IO.StreamReader(s, Encoding.UTF8);
        return Parse(r.ReadToEnd()) ?? None;
    }
}

/// <summary>A line with the moment each of its clips starts, seconds from the line's start.</summary>
public sealed record SpokenLine((SpokenClip Clip, double At, double Seconds)[] Clips, double Seconds)
{
    /// <summary>Null when a clip is missing: then the sentence is babbled.</summary>
    public static SpokenLine? Plan(IReadOnlyList<SpokenPart>? parts, ClipTable table)
    {
        if (parts is not { Count: > 0 } || table.Count == 0) return null;
        var l = new (SpokenClip, double, double)[parts.Count];
        double at = 0;
        for (int i = 0; i < l.Length; i++)
        {
            if (table.Seconds(parts[i].Clip) is not { } takes) return null;
            l[i] = (parts[i].Clip, at, takes);
            at += takes + parts[i].Pause;
        }
        return new SpokenLine(l, at);
    }
}
