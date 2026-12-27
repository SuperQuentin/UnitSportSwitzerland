using System;
using System.IO;

namespace UnitSport.Core;

/// <summary>
/// The players' own saves (structures, placed objects) under the town paving's grade (#2673): a save from before the grade
/// is moved with the ground once, on load, and marked <c>pavingGraded</c> so it never moves twice. That rewrite cannot be
/// undone, so the untouched file is kept next to it first (<see cref="BackupSuffix"/>, one per file, never overwritten).
/// Pure (no engine): <c>PavingSavesTests</c>.
/// </summary>
public static class PavingSaves
{
    /// <summary>The copy of a save as it was before its first move with the grade: <c>server.json.pregrade</c>.</summary>
    public const string BackupSuffix = ".pregrade";

    /// <summary>
    /// Whether a save marked <paramref name="savedGraded"/> moves with the grade now: only when the grade is on here
    /// (<paramref name="gradeOn"/>: the earth frame, without <c>--nopavinggrade</c>) and the file is not marked yet.
    /// </summary>
    public static bool MustFollow(bool savedGraded, bool gradeOn) => gradeOn && !savedGraded;

    /// <summary>
    /// The mark the save is written back with: graded once it stands on the graded ground. A store loaded or started with the
    /// grade off keeps what the file said, so a later graded launch still moves an old save.
    /// </summary>
    public static bool GradedAfter(bool savedGraded, bool gradeOn) => savedGraded || gradeOn;

    /// <summary>
    /// Keeps the untouched save next to itself before its first rewrite with the grade: <c>path + ".pregrade"</c>, written only
    /// when there is none yet, never overwritten. True when the copy exists afterwards (made now or before).
    /// </summary>
    public static bool KeepOriginal(string path)
    {
        if (!File.Exists(path)) return false;
        string copy = path + BackupSuffix;
        if (File.Exists(copy)) return true;
        try
        {
            File.Copy(path, copy, overwrite: false);
            return true;
        }
        catch (IOException) when (File.Exists(copy))
        {
            return true;
        }
    }

    /// <summary>The one log line of a save moved with the grade: how many moved, of how many, and the most any moved.</summary>
    public static string Report(string what, int moved, int total, float maxMove, bool kept, string path) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{moved} of {total} {what} moved with the graded town paving (#2673), at most {maxMove * 100:F0} cm; " +
            (kept ? $"the file as it was kept as {Path.GetFileName(path)}{BackupSuffix}" : "no copy of the file could be kept"));
}
