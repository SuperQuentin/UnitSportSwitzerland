using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using UnitSport.Npc.News;
using UnitSport.Terrain.Format;

namespace UnitSport.NewsService;

/// <summary>What a source reads its feed through: the <see cref="Fetcher"/>, or a stand-in in tests.</summary>
public interface IFetch
{
    Task<byte[]> Get(string url, string? bearer = null, CancellationToken ct = default);
}

/// <summary>The whole document could not be read: the fetch counts as failed, so the source keeps the facts it had.</summary>
public sealed class UnreadableException(string message) : Exception(message);

/// <summary>A feed fetched on a schedule. Parsing is a pure static method of each source: text in, facts out, no clock, no network.</summary>
public interface ISource
{
    string Name { get; }
    TimeSpan Every { get; }
    /// <summary>True: a good fetch replaces all of the source's facts. False: merged by id, kept until they expire.</summary>
    bool Snapshot { get; }
    Task<IReadOnlyList<NewsFact>> Fetch(Intake ctx, CancellationToken ct);
}

/// <summary>What a parser is given and what it reports back: the places, "now", the facts already known, and the unread items.</summary>
public sealed class Intake(PlaceFinder places, DateTime now, IFetch? http = null, IReadOnlyList<NewsFact>? known = null, Action<string>? log = null)
{
    public PlaceFinder Places { get; } = places;
    public DateTime Now { get; } = now;
    public IFetch Http => http ?? throw new InvalidOperationException("no fetcher");
    public IReadOnlyList<NewsFact> Known { get; } = known ?? [];
    /// <summary>Items that could not be read: counted, and logged with their id, never dropped silently.</summary>
    public int Unread { get; private set; }

    public void Skip(string item, string why)
    {
        Unread++;
        log?.Invoke($"unread {item}: {why}");
    }

    /// <summary>A fact is published only if its written line passes the checker; otherwise it is a bug of the parser.</summary>
    public bool Ok(NewsFact f)
    {
        var line = NewsWriter.Written(f);
        var check = FactChecker.Check(line, f);
        if (check.Ok && NewsWriter.Speakable(line)) return true;
        Skip(f.Id, $"BUG: the written line fails ({check})");
        return false;
    }
}

/// <summary>Swiss civil time, English dates and the ids the parsers share.</summary>
public static class Fmt
{
    public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static DateTime Local(DateTime utc) => CivilZone.Zurich.ToLocal(utc);
    /// <summary>"15 December"; <paramref name="local"/> is Swiss wall-clock time.</summary>
    public static string Day(DateTime local) => local.ToString("d MMMM", Inv);
    /// <summary>"15.12", the form a fact lists a day in.</summary>
    public static string DayNum(DateTime local) => $"{local.Day.ToString(Inv)}.{local.Month.ToString(Inv)}";
    public static string Clock(DateTime local) => local.ToString("HH:mm", Inv);
    /// <summary>The UTC instant the local day of <paramref name="local"/> ends.</summary>
    public static DateTime EndOfDay(DateTime local) => CivilZone.Zurich.ToUtc(DateOnly.FromDateTime(local).AddDays(1), 0);
    public static string Hash(params string[] parts) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\u001f', parts))))[..12].ToLowerInvariant();
    public static string Num(double v, int decimals = 0) => v.ToString("F" + decimals.ToString(Inv), Inv);
    public static bool TryUtc(string? s, out DateTime utc) =>
        DateTime.TryParse(s, Inv, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out utc);
    public static bool TryDouble(string? s, out double v) =>
        double.TryParse(s, NumberStyles.Float, Inv, out v) && double.IsFinite(v);
    /// <summary>yyyyMMddHHmm as a UTC instant.</summary>
    public static bool TryStamp(string? s, out DateTime utc) =>
        DateTime.TryParseExact(s, "yyyyMMddHHmm", Inv, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out utc);
    /// <summary>Whitespace folded, control characters dropped, so a name is fit to be said.</summary>
    public static string Tidy(string? s) =>
        string.Join(' ', new string((s ?? "").Where(c => !char.IsControl(c) || char.IsWhiteSpace(c)).ToArray())
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>';'-separated text with quoted fields, read by its header names.</summary>
public static class Csv
{
    /// <summary>A row with the wrong number of columns is reported to <paramref name="ctx"/>, not dropped silently.</summary>
    public static List<Dictionary<string, string>> Table(string text, Intake? ctx = null, char sep = ';')
    {
        var rows = Rows(text, sep);
        var res = new List<Dictionary<string, string>>();
        if (rows.Count == 0) return res;
        var head = rows[0].Select(h => h.Trim().TrimStart('#')).ToArray();
        int line = 1;
        foreach (var r in rows.Skip(1))
        {
            line++;
            if (r.Count != head.Length) { ctx?.Skip("row " + line.ToString(Fmt.Inv), "wrong number of columns"); continue; }
            var d = new Dictionary<string, string>(head.Length);
            for (int i = 0; i < head.Length; i++) d[head[i]] = r[i].Trim();
            res.Add(d);
        }
        return res;
    }

    static List<List<string>> Rows(string text, char sep)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var sb = new StringBuilder();
        bool quoted = false, any = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; } else quoted = false; }
                else sb.Append(c);
            }
            else if (c == '"' && sep == ';') { quoted = true; any = true; }   // the pipe text of the SED has no quoting
            else if (c == sep) { row.Add(sb.ToString()); sb.Clear(); any = true; }
            else if (c is '\n' or '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                if (any || sb.Length > 0) { row.Add(sb.ToString()); rows.Add(row); }
                row = []; sb.Clear(); any = false;
            }
            else { sb.Append(c); any = true; }
        }
        if (any || sb.Length > 0) { row.Add(sb.ToString()); rows.Add(row); }
        return rows;
    }
}
