using System.IO;
using Godot;

namespace UnitSport.Audio.Cd.Lyrics;

/// <summary>Where <c>tools/deploy/get-lyric-models.sh</c> puts the lyric models (never shipped). Ask on the main thread first.</summary>
public static class LyricModels
{
    public static string Root { get; } = Path.Combine(ProjectSettings.GlobalizePath("user://models"), "lyrics");
}
