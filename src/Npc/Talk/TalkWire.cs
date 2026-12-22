using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using UnitSport.Npc.Model;

namespace UnitSport.Npc.Talk;

/// <summary>
/// A model request as text, for the server to ask a player's own model (#2345): what the server sends is small and bounded, and a client
/// reads it with the same limits, so a hostile server cannot make it write a novel or hold its model for minutes.
/// </summary>
public static class TalkWire
{
    public const int MaxChars = 12_000, MaxMessages = 16, MaxTokens = 400;
    public static readonly TimeSpan MaxTimeout = TimeSpan.FromSeconds(20);

    public static string Encode(NpcRequest r)
    {
        var o = new Dictionary<string, object?>
        {
            ["system"] = r.System,
            ["messages"] = r.Messages.Select(m => new Dictionary<string, string> { ["role"] = m.Role, ["text"] = m.Text }).ToList(),
            ["schema"] = r.Schema,
            ["maxTokens"] = r.MaxTokens,
            ["temperature"] = r.Temperature,
            ["presence"] = r.PresencePenalty,
            ["topP"] = r.TopP,
            ["topK"] = r.TopK,
            ["minP"] = r.MinP,
            ["timeout"] = r.Timeout.TotalSeconds,
        };
        return JsonSerializer.Serialize(o);
    }

    /// <summary>The request, or null when it is not one this client will run (too long, too many messages, not JSON).</summary>
    public static NpcRequest? Decode(string json)
    {
        if (json.Length is 0 or > MaxChars) return null;
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 6 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("system", out var sys) || sys.ValueKind != JsonValueKind.String) return null;
            if (!root.TryGetProperty("messages", out var msgs) || msgs.ValueKind != JsonValueKind.Array || msgs.GetArrayLength() is 0 or > MaxMessages) return null;
            var list = new List<NpcMessage>();
            foreach (var m in msgs.EnumerateArray())
            {
                if (m.ValueKind != JsonValueKind.Object || !m.TryGetProperty("role", out var role) || !m.TryGetProperty("text", out var text)
                    || role.ValueKind != JsonValueKind.String || text.ValueKind != JsonValueKind.String) return null;
                string r = role.GetString()!;
                if (r is not ("user" or "assistant")) return null;
                list.Add(new NpcMessage(r, text.GetString()!));
            }
            string? schema = root.TryGetProperty("schema", out var sc) && sc.ValueKind == JsonValueKind.String ? sc.GetString() : null;
            int tokens = root.TryGetProperty("maxTokens", out var t) && t.TryGetInt32(out int tk) ? Math.Clamp(tk, 16, MaxTokens) : 220;
            double temp = root.TryGetProperty("temperature", out var te) && te.TryGetDouble(out double tp) ? Math.Clamp(tp, 0, 1.2) : 0.1;
            double pres = root.TryGetProperty("presence", out var pr) && pr.TryGetDouble(out double pp) ? Math.Clamp(pp, 0, 2) : 1.5;
            double secs = root.TryGetProperty("timeout", out var to) && to.TryGetDouble(out double ts) ? Math.Clamp(ts, 2, MaxTimeout.TotalSeconds) : 12;
            double? topP = root.TryGetProperty("topP", out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetDouble(out double pv) ? Math.Clamp(pv, 0, 1) : null;
            int? topK = root.TryGetProperty("topK", out var k) && k.ValueKind == JsonValueKind.Number && k.TryGetInt32(out int kv) ? Math.Clamp(kv, 0, 200) : null;
            double? minP = root.TryGetProperty("minP", out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetDouble(out double nv) ? Math.Clamp(nv, 0, 1) : null;
            return new NpcRequest(sys.GetString()!, list) { Schema = schema, MaxTokens = tokens, Temperature = temp, PresencePenalty = pres, TopP = topP, TopK = topK, MinP = minP, Timeout = TimeSpan.FromSeconds(secs) };
        }
        catch (JsonException) { return null; }
    }
}
