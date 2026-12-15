using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// An OpenAI-compatible chat completion server (llama.cpp, vLLM, Ollama...) asked for one area description at a time (#2346): temperature 0,
/// the caller's seed, thinking off, the answer forced into <c>{"description": "..."}</c>.
/// </summary>
public sealed class NpcAreaModel : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(120) };
    private readonly string _base;

    public string Name { get; }

    public NpcAreaModel(string baseUrl, string? name)
    {
        _base = baseUrl.TrimEnd('/');
        if (_base.EndsWith("/chat/completions", StringComparison.Ordinal)) _base = _base[..^"/chat/completions".Length];
        if (_base.EndsWith("/v1", StringComparison.Ordinal)) _base = _base[..^3];
        Name = name ?? ListedName() ?? "default";
    }

    private string? ListedName()
    {
        try
        {
            using var doc = JsonDocument.Parse(_http.GetStringAsync(_base + "/v1/models").GetAwaiter().GetResult());
            return doc.RootElement.GetProperty("data")[0].GetProperty("id").GetString();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    /// <summary>The model's answer, empty when it broke the schema, null when the server gave no completion.</summary>
    public string? Describe(string prompt, int seed)
    {
        var body = new
        {
            model = Name,
            messages = new[] { new { role = "user", content = prompt } },
            temperature = 0,
            seed,
            max_tokens = 200,
            chat_template_kwargs = new { enable_thinking = false },
            response_format = new
            {
                type = "json_schema",
                json_schema = new
                {
                    name = "area_description", strict = true,
                    schema = new { type = "object", properties = new { description = new { type = "string" } }, required = new[] { "description" }, additionalProperties = false },
                },
            },
        };
        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            using var response = _http.PostAsync(_base + "/v1/chat/completions", content).GetAwaiter().GetResult();
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            string message = doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
            try
            {
                using var answer = JsonDocument.Parse(message);
                return answer.RootElement.GetProperty("description").GetString() ?? "";
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { return ""; }   // one broken reply, the server is there
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            Console.Error.WriteLine($"npc-areas: the model gave nothing ({e.GetType().Name})");
            return null;
        }
    }

    public static string Key(string model, string prompt) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(model + "\n" + prompt))).ToLowerInvariant();

    public void Dispose() => _http.Dispose();
}
