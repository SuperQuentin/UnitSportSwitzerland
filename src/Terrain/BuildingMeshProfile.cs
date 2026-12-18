using System.Diagnostics;
using System.Threading;

namespace UnitSport.Terrain;

/// <summary>
/// Where a High building mesh's time goes (#2283): the roof cover, the overhangs, the balconies' plan and append, summed in
/// stopwatch ticks across threads while <see cref="On"/> (`--balconycheck --profile`). Off, each probe is one branch.
/// </summary>
public static class Prof
{
    public static bool On;
    public static long Cover, Blocked, Overhangs, OverhangAppend, BalconyPlan, BalconyAppend;
    public static long Now => On ? Stopwatch.GetTimestamp() : 0;
    public static void Add(ref long slot, long from, long to) { if (On) Interlocked.Add(ref slot, to - from); }
    public static void Reset() => Cover = Blocked = Overhangs = OverhangAppend = BalconyPlan = BalconyAppend = 0;
    public static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
    public static string Line() =>
        $"cover {Ms(Cover):F0} ms, overhang plan {Ms(Overhangs):F0} ms (blocked {Ms(Blocked):F0}), overhang append {Ms(OverhangAppend):F0} ms, balcony plan {Ms(BalconyPlan):F0} ms, append {Ms(BalconyAppend):F0} ms";
}
