using Godot;
using UnitSport.Core;

namespace UnitSport.Styles;

/// <summary>
/// The realistic styles' material sets (<c>assets/realistic/materials</c>) as a download of their own (#3299,
/// docs/notes/styles/realistic-pack.md): a desktop export leaves them out, and the player gets them once, into
/// <c>user://realistic</c>, when a realistic style is first picked. Where the project has the files (editor, tests,
/// phones) none of this does anything. <c>Ui/RealisticPackPrompt</c> asks and downloads.
/// </summary>
public static class RealisticPack
{
    /// <summary>The release that holds every pack ever named: not a version tag, never "latest".</summary>
    private const string Release = $"https://github.com/{UpdateInfo.Repo}/releases/download/realistic-pack/";
    private const string Probe = "res://assets/realistic/materials/meadow_ah.webp";

    /// <summary>What this build expects, stamped beside <c>config/version</c>; null in an unstamped build.</summary>
    public static PackFile.Spec? Spec { get; } =
        PackFile.Parse((string)ProjectSettings.GetSetting("application/config/realistic_pack", ""));

    /// <summary>Whether a realistic style would draw without its textures. Never on a server.</summary>
    public static bool Missing => Spec != null && DisplayServer.GetName() != "headless" && !ResourceLoader.Exists(Probe);

    /// <summary><c>--packfeed http://…/</c> downloads from somewhere else (end-to-end checks); what it must be stays the stamp's.</summary>
    public static string Url => (CmdArgs.Value("--packfeed") is { } feed ? feed.TrimEnd('/') + "/" : Release) + Spec!.Name;

    public static string Dir => ProjectSettings.GlobalizePath("user://realistic");
    public static string File => System.IO.Path.Combine(Dir, Spec!.Name);
    public static string PartFile => File + ".part";

    /// <summary>Mounts a pack already downloaded. At a start, before any style draws.</summary>
    public static void MountStored()
    {
        if (Missing && PackFile.Looks(File, Spec!)) Mount();
    }

    /// <summary>Off the main thread: checks the finished download and puts it in place (<see cref="PackFile.Keep"/>).</summary>
    public static bool Keep() => PackFile.Keep(PartFile, File, Spec!);

    /// <summary>Mounts the pack in place. Main thread; false (and no file left) when it does not mount.</summary>
    public static bool Mount()
    {
        if (!ProjectSettings.LoadResourcePack(File, replaceFiles: false) || Missing)
        {
            GD.PushWarning($"[pack] {File} does not mount: deleted, it can be downloaded again");
            Delete(File);
            return false;
        }
        GD.Print($"[pack] realistic textures mounted: {Spec!.Name}");
        // the older packs go only now that this one works
        foreach (string name in PackFile.Stale(System.IO.Directory.GetFiles(Dir).Select(System.IO.Path.GetFileName)!, Spec.Name))
            Delete(System.IO.Path.Combine(Dir, name));
        return true;
    }

    private static void Delete(string path)
    {
        try { System.IO.File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { GD.PushWarning($"[pack] {e.Message}"); }
    }
}
