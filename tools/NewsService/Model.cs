using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using UnitSport.Npc.News;

namespace UnitSport.NewsService;

/// <summary>An OpenAI-compatible chat endpoint (llama.cpp's server, say) that rewords a fact; its reply is checked by <see cref="NewsWriter"/> before it is kept.</summary>
public sealed class ModelClient : IDisposable
{
    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(60) };
    readonly string _url, _model;

    public ModelClient(string baseUrl, string model)
    {
        _url = baseUrl.TrimEnd('/') + "/chat/completions";
        _model = model;
    }

    public void Dispose() => _http.Dispose();

    /// <summary>Null when the model did not answer: a down server is the normal case on a small host, not an error.</summary>
    public async Task<string?> Ask(string system, string user, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new
        {
            model = _model,
            messages = new[] { new { role = "system", content = system }, new { role = "user", content = user } },
            temperature = 0.1,
            presence_penalty = 1.5,
            max_tokens = 120,
            chat_template_kwargs = new { enable_thinking = false },
        });
        try
        {
            using var resp = await _http.PostAsync(_url, new StringContent(body, Encoding.UTF8, "application/json"), ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            return doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException
                                  || e is TaskCanceledException && !ct.IsCancellationRequested) { return null; }
    }
}

/// <summary>The lines already written, by what the fact says, so only a new fact is ever asked of the model.</summary>
public sealed class LineStore(string path)
{
    public sealed record Line(string Text, NewsWriter.By By);
    static readonly JsonSerializerOptions Opts = new() { Converters = { new JsonStringEnumConverter() } };
    Dictionary<string, Line> _lines = new();

    /// <summary>The fact as the model sees it: not when it was published or expires, or an hourly forecast would be asked again every hour.</summary>
    public static string Key(NewsFact f) =>
        Fmt.Hash(JsonSerializer.Serialize(new[] { f with { Published = default, Expires = default, Url = "" } }, NewsJson.Default.NewsFactArray));

    public void Load()
    {
        try { if (File.Exists(path)) _lines = JsonSerializer.Deserialize<Dictionary<string, Line>>(File.ReadAllText(path), Opts) ?? new(); }
        catch (JsonException) { _lines = new(); }
    }

    public Line? Get(NewsFact f) => _lines.GetValueOrDefault(Key(f));
    public void Set(NewsFact f, string text, NewsWriter.By by) => _lines[Key(f)] = new Line(text, by);

    /// <summary>Keeps only the lines of facts that are still held, then writes the file.</summary>
    public void Save(IEnumerable<NewsFact> live)
    {
        var keep = live.Select(Key).ToHashSet();
        _lines = _lines.Where(l => keep.Contains(l.Key)).ToDictionary(l => l.Key, l => l.Value);
        Files.WriteAtomic(path, JsonSerializer.SerializeToUtf8Bytes(_lines, Opts));
    }

    /// <summary>
    /// Asks the model about every fact it has not been asked about, newest first, for at most <paramref name="budget"/>, and stops at
    /// once when <paramref name="stop"/> says something else is due. Returns how many it asked.
    /// </summary>
    public async Task<int> Ask(IEnumerable<NewsFact> facts, ModelClient model, TimeSpan budget, Func<bool> stop, Action<string> log, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        int asked = 0, kept = 0;
        foreach (var f in facts.Where(f => Get(f) is null).OrderByDescending(f => f.Published))
        {
            if (clock.Elapsed >= budget || stop() || ct.IsCancellationRequested) break;
            bool silent = false;
            var (line, by) = await NewsWriter.WriteAsync(f, async (s, u, c) =>
            {
                var reply = await model.Ask(s, u, c).ConfigureAwait(false);
                silent |= reply is null;
                return reply;
            }, ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested) break;
            // no answer is not a bad answer: the fact keeps its written line for now and is asked again next round
            if (silent) { log("model did not answer; trying again next round"); break; }
            Set(f, line, by);
            asked++;
            if (by != NewsWriter.By.Written) kept++;
        }
        if (asked > 0) log($"model asked {asked.ToString(Fmt.Inv)}, kept {kept.ToString(Fmt.Inv)} in {clock.Elapsed.TotalSeconds.ToString("F0", Fmt.Inv)} s");
        return asked;
    }
}
