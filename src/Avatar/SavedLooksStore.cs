using Godot;
using FileAccess = Godot.FileAccess;
using UnitSport.Core;
using FaceGenome = UnitSport.Avatar.Face.FaceGenome;

namespace UnitSport.Avatar;

/// <summary>
/// <c>user://looks.json</c> (#2550, <see cref="SavedLooks"/>): read when the Character menu opens, so a look the refsheet tool
/// installed while the game ran shows up; written through <see cref="JsonStore"/>. Never throws: a bad file is an empty list.
/// </summary>
public static class SavedLooksStore
{
    public const string Path = "user://looks.json";

    public static SavedLooks.Limits Limits => new(Appearance.Builds, FaceGenome.PresetCount, Appearance.EyeColours.Length,
        Appearance.SkinTones.Length, Appearance.HairStyles, Appearance.HairColours.Length);

    public static SavedLooks Load()
    {
        string? text = null;
        if (FileAccess.FileExists(Path))
        {
            using var f = FileAccess.Open(Path, FileAccess.ModeFlags.Read);
            if (f == null) GD.PushWarning($"[looks] cannot read {Path}: {FileAccess.GetOpenError()}");
            else text = f.GetAsText();
        }
        var looks = SavedLooks.Parse(text, Limits);
        if (looks.Warning != null) GD.PushWarning($"[looks] {Path} ignored: {looks.Warning}");
        return looks;
    }

    /// <summary>False (and a warning) when the file could not be written.</summary>
    public static bool Save(SavedLooks looks)
    {
        try { JsonStore.Save(Path, looks.ToNode(), JsonStore.Indented); return true; }
        catch (Exception e) { GD.PushWarning($"[looks] cannot save {Path}: {e.Message}"); return false; }
    }

    public static Appearance ToAppearance(AppearanceCode c) =>
        new((BodyBuild)c.Build, c.Face, c.Eyes, c.Skin, (HairStyle)c.Hair, c.HairColour);

    public static AppearanceCode ToCode(Appearance a) => new((int)a.Build, a.Face, a.Eyes, a.Skin, (int)a.Hair, a.HairColour);
}
