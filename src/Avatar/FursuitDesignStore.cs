using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// <c>user://fursuits.json</c> (#2178): the player's saved suit designs. A file that does not parse is kept aside
/// (<see cref="Core.StoreFile"/>) and the list starts empty, so a damaged file never crashes the menu and is never lost.
/// </summary>
public static class FursuitDesignStore
{
    public const string File = "user://fursuits.json";

    public static List<FursuitDesign> Load()
    {
        List<FursuitDesign> list = [];
        Core.JsonStore.Read(File, json =>
        {
            var read = FursuitDesigns.Parse(json, out bool ok);
            if (!ok) throw new System.IO.InvalidDataException("not a list of designs");
            list = read;
        });
        return list;
    }

    public static void Save(IReadOnlyList<FursuitDesign> designs)
    {
        try { Core.JsonStore.SaveText(File, FursuitDesigns.ToJson(designs)); }
        catch (Exception e) { GD.PushWarning($"[fursuit] could not write {File}: {e.Message}"); }
    }
}
