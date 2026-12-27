using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using HttpClient = System.Net.Http.HttpClient;

namespace UnitSport.Npc.Model;

// Plain C#, no Godot: linked into the unit tests (docs/notes/npc/model-connection.md).

/// <summary>
/// An OpenAI-compatible server (llama.cpp's, Ollama, vLLM) over HTTP (#2344): <c>chat/completions</c>, streamed. Thinking is off
/// (<c>chat_template_kwargs</c>) and llama.cpp keeps the prompt's shared beginning (<c>cache_prompt</c>); a server that knows neither
/// ignores them. Any number of requests may run at once, from any thread.
/// </summary>
public sealed class HttpNpcModel(Uri baseUrl, string model) : INpcModel
{
    /// <summary>A reply longer than this is not an NPC's: it is dropped.</summary>
    public const int MaxChars = 32_768;

    /// <summary>The model's control words. Raon-1 nano wrote them inside a valid JSON string once in 30 replies (docs/notes/npc/model-connection.md).</summary>
    private static readonly string[] TemplateMarks = ["<think>", "</think>", "<tool_call>", "</tool_call>", "<|", "<turn|>", "<channel|>"];

    private readonly Uri _chat = new(baseUrl, "chat/completions");

    // each request has its own timeout; a redirect would send the prompt somewhere nobody chose
    private readonly HttpClient _http = new(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(3), PooledConnectionIdleTimeout = TimeSpan.FromSeconds(3) })
    {
        Timeout = System.Threading.Timeout.InfiniteTimeSpan,
    };

    public bool Available => true;

    public void Dispose() => _http.Dispose();

    public async Task<NpcReply> Ask(NpcRequest request, Action<string>? onText = null, CancellationToken cancel = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(request.Timeout);
        try
        {
            string body = Body(request, model);
            // a pooled keep-alive connection the server closed meanwhile fails at once, before any byte of the reply: one new attempt on a fresh
            // connection is safe then (nothing was streamed). Never after the headers: a stream that breaks off is the reply's problem.
            HttpResponseMessage res;
            for (int attempt = 0; ; attempt++)
            {
                using var post = new HttpRequestMessage(HttpMethod.Post, _chat) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                try { res = await _http.SendAsync(post, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false); break; }
                catch (HttpRequestException) when (attempt == 0 && !limit.IsCancellationRequested) { }
            }
            using var _res = res;
            if (!res.IsSuccessStatusCode) return new(NpcReplyState.BadReply, "", $"the model server answered {(int)res.StatusCode}");
            using var stream = await res.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            return await Read(stream, request.Schema != null, onText, limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return cancel.IsCancellationRequested ? new(NpcReplyState.Cancelled, "") : new(NpcReplyState.TimedOut, "", FormattableString.Invariant($"no full reply in {request.Timeout.TotalSeconds:0.#} s"));
        }
        catch (Exception e) when (e is HttpRequestException or IOException or ObjectDisposedException)
        {
            return new(NpcReplyState.Unavailable, "", e.Message);
        }
    }

    /// <summary>The request's JSON. Throws <see cref="JsonException"/> for a schema that is no JSON: a bug of the caller's, never of the model's.</summary>
    public static string Body(NpcRequest request, string model)
    {
        var messages = new JsonArray { Message("system", request.System) };
        foreach (var m in request.Messages) messages.Add(Message(m.Role, m.Text));
        var body = new JsonObject
        {
            ["model"] = model,
            ["messages"] = messages,
            ["stream"] = true,
            ["max_tokens"] = request.MaxTokens,
            ["temperature"] = request.Temperature,
            ["presence_penalty"] = request.PresencePenalty,
            ["cache_prompt"] = true,
            ["chat_template_kwargs"] = new JsonObject { ["enable_thinking"] = false },
            // Gemma 4 sometimes thinks all the same and is then cut at max_tokens: no tokens for it
            ["thinking_budget_tokens"] = 0,
        };
        if (request.TopP is { } topP) body["top_p"] = topP;
        if (request.TopK is { } topK) body["top_k"] = topK;
        if (request.MinP is { } minP) body["min_p"] = minP;
        if (request.Schema is { } schema)
            body["response_format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject { ["name"] = "npc", ["strict"] = true, ["schema"] = JsonNode.Parse(schema) },
            };
        return body.ToJsonString();
    }

    private static JsonNode Message(string role, string text) => new JsonObject { ["role"] = role, ["content"] = text };

    /// <summary>The server-sent events of a streamed reply, put back together.</summary>
    private static async Task<NpcReply> Read(Stream stream, bool json, Action<string>? onText, CancellationToken cancel)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var text = new StringBuilder();
        string? finish = null;
        while (await reader.ReadLineAsync(cancel).ConfigureAwait(false) is { } line)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            string data = line[5..].Trim();
            if (data == "[DONE]") break;
            string piece;
            try
            {
                using var doc = JsonDocument.Parse(data);
                var root = doc.RootElement;
                if (root.TryGetProperty("error", out var error)) return new(NpcReplyState.BadReply, "", "the model server: " + error);
                if (!root.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0) continue;
                var choice = choices[0];
                if (choice.TryGetProperty("finish_reason", out var f) && f.ValueKind == JsonValueKind.String) finish = f.GetString();
                if (!choice.TryGetProperty("delta", out var delta) || !delta.TryGetProperty("content", out var c) || c.ValueKind != JsonValueKind.String) continue;
                piece = c.GetString()!;
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException)
            {
                return new(NpcReplyState.BadReply, "", "not the stream of an OpenAI-compatible server: " + e.Message);
            }
            if (piece.Length == 0) continue;
            text.Append(piece);
            if (text.Length > MaxChars) return new(NpcReplyState.BadReply, "", "the reply does not end");
            onText?.Invoke(piece);
        }
        string all = text.ToString().Trim();
        if (finish == null) return new(NpcReplyState.BadReply, all, "the reply broke off");
        if (finish == "length") return new(NpcReplyState.BadReply, all, "the reply was cut at max_tokens");
        if (all.Length == 0) return new(NpcReplyState.BadReply, "", "an empty reply");
        foreach (string mark in TemplateMarks)
            if (all.Contains(mark, StringComparison.Ordinal)) return new(NpcReplyState.BadReply, all, $"the chat template's own '{mark}' in the text");
        if (json)
        {
            try { using var _ = JsonDocument.Parse(all); }
            catch (JsonException e) { return new(NpcReplyState.BadReply, all, "not JSON: " + e.Message); }
        }
        return new(NpcReplyState.Ok, all);
    }
}
