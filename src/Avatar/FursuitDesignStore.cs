using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// <c>user://fursuits.json</c> (#2178): the player's saved suit designs. A file that does not parse is kept as <c>fursuits.json.bak</c>
/// (once, never over an older backup) and the list starts empty, so a damaged file never crashes the menu and is never lost.
/// </summary>
public static class FursuitDesignStore
{
    public const string File = "user://fursuits.json";

    public static List<FursuitDesign> Load()
    {
        try
        {
            if (!Godot.FileAccess.FileExists(File)) return [];
            var list = FursuitDesigns.Parse(Godot.FileAccess.GetFileAsString(File), out bool ok);
            if (!ok) KeepBackup();
            return list;
        }
        catch (Exception e)
        {
            GD.PushWarning($"[fursuit] could not read {File}: {e.Message}");
            return [];
        }
    }

    public static void Save(IReadOnlyList<FursuitDesign> designs)
    {
        try { Core.SaveQueue.WriteAtomic(ProjectSettings.GlobalizePath(File), FursuitDesigns.ToJson(designs)); }
        catch (Exception e) { GD.PushWarning($"[fursuit] could not write {File}: {e.Message}"); }
    }

    private static void KeepBackup()
    {
        string bak = File + ".bak";
        if (Godot.FileAccess.FileExists(bak)) return;
        DirAccess.CopyAbsolute(ProjectSettings.GlobalizePath(File), ProjectSettings.GlobalizePath(bak));
        GD.PushWarning($"[fursuit] {File} did not parse: kept as {bak}, starting with no designs");
    }
}
