using Godot;
using UnitSport.Core;
using UnitSport.Ui;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The convention's part of the Journal's Festival tab (#2342): at its head "Travel to FursPaws" (the jump the phone's map makes,
/// <see cref="Teleporter"/>, where this server allows free travel; otherwise the button is off and says why), then "Find your way" (<see cref="FurconTrack"/>); under the day table today's programme,
/// what runs now in green and the next item in amber, the rest dim, each with its hours and its place. Built with the page (when the
/// festival service or the programme changes, never per frame). A pad reaches the button with the D-pad like any page button; in VR it
/// is the Journal panel's button.
/// </summary>
public static class FurconJournal
{
    /// <summary>Adds the travel button and "Find your way" at the head of the festival's card, where they show without scrolling.</summary>
    /// <param name="line">Adds one line of text to the card (and to the page's list).</param>
    /// <param name="lines">The page's list of what it shows (checks read it), for the section heading.</param>
    public static void AddWay(VBoxContainer card, RunningFestival run, Action<string, Color> line, List<string> lines)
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
        if (svc != null && state.On && FurconTrack.Instance is { } track) AddWays(card, travel, state, track, lines);
    }

    /// <summary>Adds the day's programme and the meets to the festival's card, under its day table.</summary>
    public static void Add(VBoxContainer card, RunningFestival run, Action<string, Color> line, List<string> lines)
    {
        var svc = FurconService.Instance;
        var state = svc?.State ?? FurconState.Off;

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
            line($"{mark}{item.Hours} · {item.Title} · {item.Where}", on ? UiTheme.Good : coming ? UiTheme.Amber : UiTheme.TextDim);
        }
        if (next != null && next.Day != run.Day) line($"Tomorrow {ProgrammeItem.Clock(next.From)}: {next.Title}", UiTheme.Amber);
        if (svc != null && state.On) AddMeets(card, svc, line, lines);
    }

    private static int _way;

    /// <summary>"Find your way": the marker to where the event on now is held, and to any place picked from the list; the same button stops it.</summary>
    private static void AddWays(VBoxContainer card, Button travel, FurconState state, FurconTrack track, List<string> lines)
    {
        card.AddChild(UiKit.Section("Find your way"));
        lines.Add("-- Find your way");
        string? on = state.Headline?.Place;
        string what = state.Headline is { } h ? $"On now: {h.Title}, {FurconPlace.Title(h.Place)}" : "On now: nothing";
        lines.Add(what);
        var now = UiKit.ActionRow(card, what, "Track", () => { }, on == null ? "The next item is in the programme below" : "An amber marker on the compass and in the world");
        var pick = UiKit.OptionRow(card, "A place", FurconTrack.Offered.Select(FurconTrack.Title).ToArray(), _way, _ => { }, null, () => { });
        var go = UiKit.Button("Track");
        pick.GetParent().AddChild(go);
        now.Name = "TrackNow";
        go.Name = "TrackPlace";
        pick.Name = "TrackPick";
        now.CustomMinimumSize = go.CustomMinimumSize = new Vector2(130, 38);   // "Track" and "Stop tracking" in one width: nothing moves
        // the D-pad's way down and up: the two ends of the rows are far apart, and the nearest control would skip the first button
        now.Ready += () =>
        {
            travel.FocusNeighborBottom = travel.GetPathTo(now);
            now.FocusNeighborTop = now.GetPathTo(travel);
            now.FocusNeighborBottom = now.GetPathTo(go);
            go.FocusNeighborTop = go.GetPathTo(now);
            pick.FocusNeighborTop = pick.GetPathTo(now);
        };
        void Show()
        {
            now.Disabled = on == null;
            now.Text = on != null && track.Place == on ? "Stop tracking" : "Track";
            go.Text = track.Place == FurconTrack.Offered[_way] ? "Stop tracking" : "Track";
        }
        void Toggle(string place)
        {
            if (track.Place == place) track.Stop("Tracking stopped."); else track.Follow(place);
            Show();
        }
        now.Pressed += () => { if (on != null) Toggle(on); };
        go.Pressed += () => Toggle(FurconTrack.Offered[_way]);
        pick.ItemSelected += i => { _way = (int)i; Show(); };
        Show();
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
