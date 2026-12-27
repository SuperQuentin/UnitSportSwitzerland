namespace UnitSport.Tools.RoadGen.Design;

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

/// <summary>
/// A <see cref="RoadDesign"/> as JSON (#2069): camelCase, points as <c>[e, n]</c>, unset values left out. Source-generated
/// (<see cref="DesignJsonContext"/>), so it needs no reflection: a trimmed WebAssembly build reads it as the desktop does.
/// Doubles are written shortest-round-trip: a design read back builds the same bytes.
/// </summary>
public static class DesignJson
{
    /// <summary>The design's JSON, laid out for reading and diffs: an object's members a line each, an array of numbers or strings (a point, a road's points, a lane's arrows) on one line while it is short.</summary>
    public static string Write(RoadDesign design)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(design, Relaxed.RoadDesign));
        var sb = new StringBuilder();
        Pretty(doc.RootElement, sb, 0);
        return sb.ToString();
    }

    /// <summary>The context writing text as it is (quotes, umlauts): a design file is read by people and by JSON parsers, never pasted into HTML.</summary>
    private static readonly DesignJsonContext Relaxed = new(new JsonSerializerOptions(DesignJsonContext.Default.Options)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    /// <summary>Short arrays of scalars (or of short scalar arrays) stay on one line up to this many characters.</summary>
    private const int InlineWidth = 100;

    private static void Pretty(JsonElement e, StringBuilder sb, int depth)
    {
        string indent = new(' ', 2 * (depth + 1)), close = new(' ', 2 * depth);
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                if (!e.EnumerateObject().Any()) { sb.Append("{}"); return; }
                sb.Append("{\n");
                bool first = true;
                foreach (var p in e.EnumerateObject())
                {
                    if (!first) sb.Append(",\n");
                    first = false;
                    sb.Append(indent).Append(JsonSerializer.Serialize(p.Name, Relaxed.String)).Append(": ");
                    Pretty(p.Value, sb, depth + 1);
                }
                sb.Append('\n').Append(close).Append('}');
                return;
            case JsonValueKind.Array:
                if (Inline(e) is { } line) { sb.Append(line); return; }
                sb.Append("[\n");
                int i = 0;
                foreach (var item in e.EnumerateArray())
                {
                    if (i++ > 0) sb.Append(",\n");
                    sb.Append(indent);
                    Pretty(item, sb, depth + 1);
                }
                sb.Append('\n').Append(close).Append(']');
                return;
            default:
                sb.Append(e.GetRawText());   // numbers as the serializer wrote them: shortest round-trip
                return;
        }
    }

    /// <summary>An array of scalars, or of arrays of scalars, on one line; null when it holds objects or runs past <see cref="InlineWidth"/>.</summary>
    private static string? Inline(JsonElement array)
    {
        var parts = new List<string>();
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object) return null;
            if (item.ValueKind == JsonValueKind.Array)
            {
                if (item.EnumerateArray().Any(x => x.ValueKind is JsonValueKind.Object or JsonValueKind.Array)) return null;
                parts.Add("[" + string.Join(", ", item.EnumerateArray().Select(x => x.GetRawText())) + "]");
            }
            else parts.Add(item.GetRawText());
        }
        string line = "[" + string.Join(", ", parts) + "]";
        return line.Length <= InlineWidth || parts.All(p => !p.StartsWith('[')) && line.Length <= 2 * InlineWidth ? line : null;
    }

    /// <summary>
    /// A design from its JSON, upgraded to <see cref="RoadDesign.CurrentSchema"/>. Throws <see cref="DesignException"/> on JSON that is
    /// no design (its path and line in the message) or a schema newer than this build reads.
    /// </summary>
    public static RoadDesign Read(string json)
    {
        int schema;
        try
        {
            var node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            schema = node?["schema"]?.GetValue<int>() ?? 0;
        }
        catch (JsonException e) { throw new DesignException([new DesignError(DesignSeverity.Error, "", "", $"not JSON: {e.Message}")]); }
        if (schema < 1 || schema > RoadDesign.CurrentSchema)
            throw new DesignException([new DesignError(DesignSeverity.Error, "", "schema",
                schema < 1 ? "no \"schema\": not a RoadGen design" : $"schema {schema} is newer than this RoadGen reads ({RoadDesign.CurrentSchema})")]);
        try
        {
            // an upgrade from an older schema goes here, field by field on the JsonNode; schema 1 -> 2 (#2113) only added the optional
            // explicit profiles, so a schema 1 design reads as it is
            var design = JsonSerializer.Deserialize(json, DesignJsonContext.Default.RoadDesign)
                ?? throw new DesignException([new DesignError(DesignSeverity.Error, "", "", "empty design")]);
            design.Schema = RoadDesign.CurrentSchema;
            return design;
        }
        catch (JsonException e)
        {
            throw new DesignException([new DesignError(DesignSeverity.Error, "", e.Path ?? "", $"{e.Message}")]);
        }
    }

    public static RoadDesign ReadFile(string path) => Read(File.ReadAllText(path));
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true)]
[JsonSerializable(typeof(RoadDesign))]
[JsonSerializable(typeof(DesignRoad))]
[JsonSerializable(typeof(DesignSignal))]
[JsonSerializable(typeof(DesignCrossing))]
[JsonSerializable(typeof(DesignStop))]
[JsonSerializable(typeof(DesignRestriction))]
[JsonSerializable(typeof(DesignTramStop))]
[JsonSerializable(typeof(DesignBusStop))]
[JsonSerializable(typeof(DesignBuilding))]
[JsonSerializable(typeof(List<DesignZone>))]
[JsonSerializable(typeof(List<DesignError>))]
[JsonSerializable(typeof(string))]
public sealed partial class DesignJsonContext : JsonSerializerContext;

/// <summary>A point as <c>[e, n]</c>.</summary>
public sealed class DesignPointConverter : JsonConverter<DesignPoint>
{
    public override DesignPoint Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("a point is [e, n]");
        reader.Read();
        double e = reader.GetDouble();
        reader.Read();
        double n = reader.GetDouble();
        reader.Read();
        if (reader.TokenType != JsonTokenType.EndArray) throw new JsonException("a point is [e, n]: two numbers");
        return new DesignPoint(e, n);
    }

    public override void Write(Utf8JsonWriter writer, DesignPoint value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(value.E);
        writer.WriteNumberValue(value.N);
        writer.WriteEndArray();
    }
}

/// <summary>A road kind as <c>"road"</c>, <c>"tram"</c> or <c>"rail"</c>.</summary>
public sealed class DesignRoadKindConverter : JsonConverter<DesignRoadKind>
{
    public override DesignRoadKind Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetString() switch
    {
        "road" => DesignRoadKind.Road,
        "tram" => DesignRoadKind.Tram,
        "rail" => DesignRoadKind.Rail,
        var s => throw new JsonException($"kind \"{s}\": road, tram or rail"),
    };

    public override void Write(Utf8JsonWriter writer, DesignRoadKind value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value switch { DesignRoadKind.Tram => "tram", DesignRoadKind.Rail => "rail", _ => "road" });
}
