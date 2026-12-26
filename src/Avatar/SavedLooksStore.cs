using Godot;
using UnitSport.Core;
using FaceGenome = UnitSport.Avatar.Face.FaceGenome;

namespace UnitSport.Avatar;

/// <summary>
/// <c>user://looks.json</c> (#2550, <see cref="SavedLooks"/>): read when the Character menu opens, so a look the refsheet tool
/// installed while the game ran shows up; written through <see cref="JsonStore"/>. Never throws: a bad file is an empty list, and kept aside.
/// </summary>
public static class SavedLooksStore
{
    public const string Path = "user://looks.json";

    public static SavedLooks.Limits Limits => new(Appearance.Builds, FaceGenome.PresetCount, Appearance.EyeColours.Length,
        Appearance.SkinTones.Length, Appearance.HairStyles, Appearance.HairColours.Length);

    public static SavedLooks Load()
    {
        var looks = SavedLooks.Parse(null, Limits);
        JsonStore.Read(Path, json =>
        {
            looks = SavedLooks.Parse(json, Limits);
            if (looks.Warning != null) throw new System.IO.InvalidDataException(looks.Warning);
        });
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
