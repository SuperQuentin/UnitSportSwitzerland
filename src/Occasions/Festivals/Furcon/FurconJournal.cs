using Godot;
using UnitSport.Core;
using UnitSport.Ui;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The convention's part of the Journal's Festival tab (#2342), under its day table: "Travel to Pfotenalp" (the jump the phone's map makes,
/// <see cref="Teleporter"/>, where this server allows free travel; otherwise the button is off and says why), then today's programme,
/// what runs now in green and the next item in amber, the rest dim, each with its hours and its place. Built with the page (when the
/// festival service or the programme changes, never per frame). A pad reaches the button with the D-pad like any page button; in VR it
/// is the Journal panel's button.
/// </summary>
public static class FurconJournal
{
    /// <summary>Adds the travel button and the day's programme to the festival's card.</summary>
    /// <param name="line">Adds one line of text to the card (and to the page's list).</param>
    /// <param name="lines">The page's list of what it shows (checks read it), for the section heading.</param>
    public static void Add(VBoxContainer card, RunningFestival run, Action<string, Color> line, List<string> lines)
    {
        var svc = FurconService.Instance;
        var state = svc?.State ?? FurconState.Off;

        var travel = UiKit.Button($"Travel to {FurconBrand.Name}");
        string? why = TravelRefusal(run);
        travel.Disabled = why != null;
        travel.TooltipText = why ?? $"Jump to the hotel at {run.Site?.Name ?? "the site"}";
        travel.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        travel.Pressed += () => Travel(run);
        card.AddChild(travel);
        if (why != null) line(why, UiTheme.TextDim);

        card.AddChild(UiKit.Section("Programme today"));
        lines.Add("-- Programme today");
        bool halloween = state.On ? state.Halloween : OccasionManager.Instance?.IsActive(OccasionIds.Halloween) == true;
        if (halloween) line("Halloween edition: spooky variants of some items.", UiTheme.Amber);
        var now = state.Now.ToHashSet();
        var next = state.Next;
        foreach (var item in FurconProgramme.Day(run.Day, halloween))
        {
            bool on = now.Contains(item), coming = ReferenceEquals(item, next);
            string mark = on ? "now · " : coming ? "next · " : "";
            line($"{mark}{item.Hours} · {item.Title} · {FurconPlace.Title(item.Place)}", on ? UiTheme.Good : coming ? UiTheme.Amber : UiTheme.TextDim);
        }
        if (next != null && next.Day != run.Day) line($"Tomorrow {ProgrammeItem.Clock(next.From)}: {next.Title}", UiTheme.Amber);
        if (svc != null && state.On) AddMeets(card, svc, line, lines);
    }

    // what the open-a-meet form has picked (the page is rebuilt on a change; the form keeps its choices)
    private static int _theme, _place, _start;

    /// <summary>The meet board (#2342, phase 5): the open meets with Join / Leave, and the form to open one (a species or theme, a place, a start: fixed lists only) or cancel your own.</summary>
    private static void AddMeets(VBoxContainer card, FurconService svc, Action<string, Color> line, List<string> lines)
    {
        card.AddChild(UiKit.Section("Meets"));
        lines.Add("-- Meets");
        var board = svc.Meets;
        if (board.Count == 0) line("No meet is open. Open one below: others see it and join.", UiTheme.TextDim);
        for (int i = 0; i < board.Count; i++)
        {
            int id = board.Ids[i];
            bool mine = (board.Flags[i] & 1) != 0, joined = board.Joined(i);
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 12);
            var text = new Label { Text = $"{board.TitleOf(i)} · {MeetRules.Clock(board.Starts[i])} · {board.Names[i]} · {board.Counts[i]} going", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, AutowrapMode = TextServer.AutowrapMode.WordSmart };
            text.AddThemeFontSizeOverride("font_size", UiTheme.FontBody);
            text.AddThemeColorOverride("font_color", mine || joined ? UiTheme.Good : UiTheme.Text);
            row.AddChild(text);
            lines.Add($"{board.TitleOf(i)} {board.Counts[i]}");
            if (!mine)
            {
                var b = UiKit.Button(joined ? "Leave" : "Join");
                b.Pressed += () => svc.AskMeet(joined ? FurconService.MeetLeave : FurconService.MeetJoin, id);
                row.AddChild(b);
            }
            card.AddChild(row);
        }
        if (board.Mine >= 0)
        {
            var cancel = UiKit.Button("Cancel my meet");
            cancel.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
            cancel.Pressed += () => svc.AskMeet(FurconService.MeetCancel);
            card.AddChild(cancel);
            return;
        }
        if (board.Count >= MeetRules.MaxOpen) { line("The board is full: wait for a meet to end.", UiTheme.TextDim); return; }
        void Noop() { }
        UiKit.OptionRow(card, "Who or what", MeetRules.Themes, _theme, v => _theme = v, null, Noop);
        UiKit.OptionRow(card, "Where", MeetRules.Places.Select(FurconPlace.Title).ToArray(), _place, v => _place = v, null, Noop);
        UiKit.OptionRow(card, "When", MeetRules.StartHours.Select((_, k) => MeetRules.StartText(k)).ToArray(), _start, v => _start = v, null, Noop);
        var open = UiKit.Button("Open a meet", primary: true);
        open.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        open.Pressed += () => svc.AskMeet(FurconService.MeetOpen, _theme, _place, _start);
        card.AddChild(open);
    }

    /// <summary>Why the travel button is off, or null when it goes.</summary>
    public static string? TravelRefusal(RunningFestival run)
    {
        if (run.Site == null) return $"{FurconBrand.Name} is not held in this region.";
        if (!Permissions.CanTeleport) return "This server allows travel from station signs only: take the cable car up from Meiringen.";
        if (Teleporter.Instance == null) return "Nothing to travel with here.";
        return null;
    }

    /// <summary>The jump, to the station square in front of the hotel (the arch), as the phone's map does it.</summary>
    public static void Travel(RunningFestival run)
    {
        if (TravelRefusal(run) != null || run.Site is not { } site) return;
        GameShell.Instance?.Back();   // the Journal closes, the curtain plays
        Teleporter.Instance?.TeleportTo(FurconPlaces.SquareOf(site.Pos), FurconBrand.Name);
    }
}
