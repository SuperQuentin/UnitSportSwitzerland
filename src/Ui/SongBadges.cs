using System.Globalization;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Audio.Cd.Lyrics;

namespace UnitSport.Ui;

/// <summary>
/// A song row's three badges (#3126): lyrics with their version, dance tracked, lips tracked. Each in a column of its
/// own width, so rows line up. Built when a list is; no focus stops, the words are in the tooltip.
/// </summary>
public static class SongBadges
{
    /// <summary>The control's name, for the checks.</summary>
    public const string NodeName = "song_badges";

    public static HBoxContainer Make(CdInfo cd, int current = LyricGate.Current)
    {
        var facts = SongBadgeFacts.Of(cd.Lyrics?.Version, cd.Duration, cd.Motion, current);
        var box = UiKit.HBox(8);
        box.Name = NodeName;
        box.TooltipText = facts.Words;
        box.MouseFilter = Control.MouseFilterEnum.Pass;
        box.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;

        var tint = facts.Lyrics == null ? UiTheme.TextFaint : facts.Outdated ? UiTheme.Warn : UiTheme.Text;
        var lyrics = UiKit.HBox(2);
        lyrics.MouseFilter = Control.MouseFilterEnum.Ignore;
        lyrics.CustomMinimumSize = new Vector2(52, 0);
        lyrics.AddChild(Icon(facts.Lyrics == null ? Icons.LyricsOff : Icons.Lyrics, tint));
        if (facts.Lyrics is { } v)
        {
            var number = UiKit.Text("v" + v.ToString(CultureInfo.InvariantCulture) + (facts.Outdated ? "↑" : ""), UiTheme.FontSmall, tint);
            number.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            lyrics.AddChild(number);
        }
        box.AddChild(lyrics);
        box.AddChild(Icon(facts.Dance ? Icons.Dance : Icons.DanceOff, facts.Dance ? UiTheme.Text : UiTheme.TextFaint));
        box.AddChild(Icon(facts.Lips ? Icons.Lips : Icons.LipsOff, facts.Lips ? UiTheme.Text : UiTheme.TextFaint));
        return box;
    }

    private static TextureRect Icon(Texture2D texture, Color tint) => new()
    {
        Texture = texture,
        Modulate = tint,
        StretchMode = TextureRect.StretchModeEnum.KeepCentered,
        SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        MouseFilter = Control.MouseFilterEnum.Ignore,
    };
}
