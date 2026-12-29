using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using UnitSport.Terrain.Format;

namespace UnitSport.World.Ropeways;

/// <summary>
/// Every lift of Switzerland, known without a map's help (#2659, #3383): what OpenStreetMap says of it, the ground under its
/// stations and which of them are closed halls. Embedded, so that every peer runs and builds the same lifts whichever layers its
/// map has. Written by <c>TerrainPreprocessor --ropeways</c>, ODbL.
/// </summary>
public static class KnownLifts
{
    public const string ResourceName = "ropeways.json.gz";

    private static readonly Lazy<IReadOnlyList<RopewayInfo>> Loaded = new(Load);
    public static IReadOnlyList<RopewayInfo> All => Loaded.Value;

    private static IReadOnlyList<RopewayInfo> Load()
    {
        using var stream = typeof(KnownLifts).Assembly.GetManifestResourceStream(ResourceName);
        if (stream == null) return [];
        using var text = new StreamReader(new GZipStream(stream, CompressionMode.Decompress), Encoding.UTF8);
        return RopewayInfoIndex.FromJson(text.ReadToEnd()).Ropeways;
    }

    /// <summary>
    /// <see cref="All"/>, and those the map's own <c>ropeways.json</c> has besides (another country's, a fixture's). These come
    /// first: their ends are the ones of the lines the game joins, and they know the ground.
    /// </summary>
    public static RopewayInfoIndex With(RopewayInfoIndex? map)
    {
        var known = new RopewayInfoIndex { Ropeways = [.. All] };
        var more = (map?.Ropeways ?? []).Where(m => known.Match(m.E0, m.N0, m.E1, m.N1) == null).ToList();
        known.Ropeways.AddRange(more);
        return known;
    }
}
