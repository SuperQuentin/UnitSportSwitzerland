using System.Runtime.CompilerServices;
using UnitSport.Audio.Cd;

namespace UnitSport.Concert;

/// <summary>The <see cref="VocalMap"/> of each CD, built once from its analysis' vocal lane and kept as long as that analysis is (#2501).</summary>
public static class VocalMaps
{
    private static readonly ConditionalWeakTable<CdAnalysis, VocalMap> Cache = new();

    /// <summary>When the lead sings in <paramref name="cd"/>: nothing for a CD with no vocal analysis yet (a CD is ready before its singer, #1405).</summary>
    public static VocalMap For(CdInfo cd)
    {
        if (cd.Analysis is not { } a) return VocalMap.None;
        if (Cache.TryGetValue(a, out var map)) return map;
        map = new VocalMap(a.VocalBytes(), a.Version >= 4 ? VocalAnalyzer.FrameBytes : 4);
        Cache.Add(a, map);
        return map;
    }
}
