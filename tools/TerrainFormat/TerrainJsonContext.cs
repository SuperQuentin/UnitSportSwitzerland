using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace UnitSport.Terrain.Format;

/// <summary>
/// Source-generated JSON metadata for TerrainFormat's own files (#2088): a trimmed build (the browser's, #2061) has no
/// reflection serializer and would trim the properties it reads by name. Each file keeps its own
/// <see cref="JsonSerializerOptions"/> (naming, indenting, number handling, converters) with this context as its resolver, so
/// the bytes are those the reflection serializer wrote. A new file type written here gets a line below.
/// </summary>
[JsonSerializable(typeof(AirportIndex))]
[JsonSerializable(typeof(Airports.AirportSite))]
[JsonSerializable(typeof(CubeManifest))]
[JsonSerializable(typeof(HouseLayout))]
[JsonSerializable(typeof(LandingIndex))]
[JsonSerializable(typeof(PlaceIndex))]
[JsonSerializable(typeof(RopewayInfoIndex))]
[JsonSerializable(typeof(TerrainManifest))]
[JsonSerializable(typeof(TransitLineFile))]
internal sealed partial class TerrainJsonContext : JsonSerializerContext;

internal static class TerrainJson
{
    /// <summary><paramref name="options"/>' settings over the generated metadata.</summary>
    public static JsonSerializerOptions Generated(JsonSerializerOptions options) =>
        new(options) { TypeInfoResolver = TerrainJsonContext.Default };

    /// <summary>The contract of <typeparamref name="T"/> under <paramref name="options"/> (made by <see cref="Generated"/>).</summary>
    public static JsonTypeInfo<T> Info<T>(JsonSerializerOptions options) => (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
}
