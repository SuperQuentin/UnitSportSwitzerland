namespace UnitSport.Tools.RoadGen.Design;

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
    public static string Write(RoadDesign design) => JsonSerializer.Serialize(design, DesignJsonContext.Default.RoadDesign);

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
            // (schema 1 is the first: an upgrade from an older one goes here, field by field on the JsonNode)
            return JsonSerializer.Deserialize(json, DesignJsonContext.Default.RoadDesign)
                ?? throw new DesignException([new DesignError(DesignSeverity.Error, "", "", "empty design")]);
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
[JsonSerializable(typeof(DesignTramStop))]
[JsonSerializable(typeof(List<DesignError>))]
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
