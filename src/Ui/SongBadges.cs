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

    /// <summary>A row's badges (104) and duration (40), over the row's right end so they line up.</summary>
    public const float RowDetails = 152;
    private const float TimeWidth = 40;

    /// <summary>The badges and length over a song row's button, its right end; the row's <see cref="Paint"/> keeps the title clear of them.</summary>
    public static HBoxContainer Details(Button row, Control? badges, string length)
    {
        var details = UiKit.HBox(8);
        details.MouseFilter = Control.MouseFilterEnum.Ignore;
        details.Alignment = BoxContainer.AlignmentMode.End;
        details.SetAnchorsPreset(Control.LayoutPreset.RightWide);
        details.OffsetLeft = -RowDetails - 8;
        details.OffsetRight = -8;
        if (badges != null)
        {
            badges.MouseFilter = Control.MouseFilterEnum.Ignore;   // the row's tooltip says it
            details.AddChild(badges);
        }
        var time = UiKit.Text(length, UiTheme.FontSmall, UiTheme.TextDim, align: HorizontalAlignment.Right);
        time.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        time.CustomMinimumSize = new Vector2(TimeWidth, 0);
        details.AddChild(time);
        row.AddChild(details);
        return details;
    }

    /// <summary>A song row's look: plain, or amber while it plays; <paramref name="left"/> px kept before the title.</summary>
    public static void Paint(Button b, bool on, int left = 8, int right = 0)
    {
        StyleBoxFlat Row(Color bg, Color? border = null, int width = 0)
        {
            var box = UiKit.Box(bg, border, width);
            box.ContentMarginLeft = left;
            box.ContentMarginRight = RowDetails + 16 + right;   // the title is clipped before the badges and the length
            return box;
        }
        var rest = on ? Row(new Color(UiTheme.Amber, 0.16f), UiTheme.Amber, 1) : Row(Colors.Transparent);
        var hover = on ? rest : Row(new Color(1, 1, 1, 0.06f));
        b.AddThemeStyleboxOverride("normal", rest);
        b.AddThemeStyleboxOverride("disabled", rest);
        foreach (string s in new[] { "hover", "pressed", "hover_pressed" }) b.AddThemeStyleboxOverride(s, hover);
        b.AddThemeStyleboxOverride("focus", Row(Colors.Transparent, UiTheme.Amber, 2));
        foreach (string c in new[] { "font_color", "font_focus_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color" })
            b.AddThemeColorOverride(c, on ? UiTheme.Amber : c == "font_color" ? UiTheme.Text : Colors.White);
        b.AddThemeColorOverride("font_disabled_color", on ? UiTheme.Amber : UiTheme.TextFaint);
    }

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
