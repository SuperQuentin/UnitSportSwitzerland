using System.Text.RegularExpressions;
using UnitSport.Tools.RoadGen.TestRegion;

namespace UnitSport.Tests;

/// <summary>
/// The signal test region (#386) built once per test run for each set of flags, shared by every class that reads it (#1716).
/// Its fixtures were <c>IClassFixture</c>s, which xUnit builds once per class: seven classes built the same region side by
/// side. The tests only read the built tiles, so one build serves them all; it is deleted when the test process exits.
/// A build takes ~40 s of CPU, RoadGen being optimized in Debug too (175 s unoptimized, which made it the unit stage's critical
/// path); a disk cache between runs was tried and measured no faster on a loaded machine, so there is none.
/// A test process that is killed never deletes its regions (~150 MB each; 20 GB had piled up in a week, #2593), so a run
/// first deletes what earlier runs left behind.
/// </summary>
public static partial class TestRegionBuilds
{
    /// <summary>Longer than any test run: a younger folder may belong to a run going on in another worktree.</summary>
    public static readonly TimeSpan LeftoverAge = TimeSpan.FromHours(3);

    // every prefix given to Run below, and the build's own "_temp" folder beside its output
    [GeneratedRegex("^unitsport-(386|818|2323)-[0-9a-f]{32}(_temp)?$")]
    private static partial Regex RegionFolder();

    private static readonly Lazy<int> Swept = new(() => DeleteLeftovers(Path.GetTempPath(), DateTime.UtcNow));

    public sealed record Build(string Dir, int Code, IReadOnlyList<string> Log);

    // the planner writing its junctions (the game's --test-region), and the planner reporting over the old layout
    private static readonly Lazy<Build> Written = new(() => Run("unitsport-386-", newJunctions: true, writeJunctions: true));
    private static readonly Lazy<Build> Planned = new(() => Run("unitsport-818-", newJunctions: true, writeJunctions: false));

    // #2323: the planner writing its junctions with every tile under Ontario's rules (--rules ontario)
    private static readonly Lazy<Build> WrittenOntario = new(() => Run("unitsport-2323-", newJunctions: true, writeJunctions: true, rules: "ontario"));

    public static Build Get(bool writeJunctions) => writeJunctions ? Written.Value : Planned.Value;

    /// <summary>The written test region under Ontario's rules profile (#2223's <c>--rules ontario</c>).</summary>
    public static Build Ontario => WrittenOntario.Value;

    private static Build Run(string prefix, bool newJunctions, bool writeJunctions, string? rules = null)
    {
        _ = Swept.Value;
        string dir = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
        if (!RegionFolder().IsMatch(Path.GetFileName(dir)))
            throw new ArgumentException($"{prefix} is not in RegionFolder's pattern: its leftovers would never be deleted", nameof(prefix));
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Delete(dir);
        var log = new List<string>();
        int code = SignalTestRegion.Run(dir, null, log.Add, newJunctions, writeJunctions, rules);
        return new Build(dir, code, log);
    }

    /// <summary>Deletes the region folders in <paramref name="temp"/> last written more than <see cref="LeftoverAge"/> ago;
    /// returns how many are gone. One that cannot be deleted now is left for the next run.</summary>
    public static int DeleteLeftovers(string temp, DateTime nowUtc)
    {
        int gone = 0;
        foreach (string dir in Directory.GetDirectories(temp, "unitsport-*"))
        {
            if (!RegionFolder().IsMatch(Path.GetFileName(dir)) || nowUtc - Directory.GetLastWriteTimeUtc(dir) < LeftoverAge) continue;
            DeleteFolder(dir);
            if (!Directory.Exists(dir)) gone++;
        }
        return gone;
    }

    private static void Delete(string dir)
    {
        DeleteFolder(dir);
        DeleteFolder(dir + "_temp");
    }

    private static void DeleteFolder(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
