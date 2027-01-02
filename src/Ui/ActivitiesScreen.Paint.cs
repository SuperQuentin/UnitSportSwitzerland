using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.PaintArena;

namespace UnitSport.Ui;

/// <summary>
/// The Paint arena tab (#2408 phase 2, step 14), the Versteckis tab's sibling: the matches on the server with a Join each, the open
/// form, and inside a match its roster by team (a team is its shape and its name as well as its colour), Start for the opener, a team
/// switch in the lobby and Leave. Everything goes out as <c>/paint …</c>, the server's one path. Every control is a plain focusable
/// button: keyboard, pad focus and the VR panel's pointer all reach it.
/// </summary>
public partial class ActivitiesScreen
{
    private Label _pnHeader = null!, _pnSub = null!;
    private VBoxContainer _pnRoster = null!, _pnGames = null!, _pnRight = null!;
    private PaintManager? _pnBound;
    private string _pnShown = "";

    private Control BuildPaint()
    {
        var (root, left, right) = Columns();
        _pnHeader = UiKit.Text("", UiTheme.FontHeading, UiTheme.Text, bold: true);
        left.AddChild(_pnHeader);
        _pnSub = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim, wrap: true);
        left.AddChild(_pnSub);
        left.AddChild(UiKit.Spacer(6));
        _pnRoster = UiKit.VBox(4);
        left.AddChild(_pnRoster);
        left.AddChild(UiKit.Spacer(6));
        left.AddChild(UiKit.Section("Matches on this server"));
        _pnGames = UiKit.VBox(4);
        left.AddChild(_pnGames);
        _pnRight = UiKit.VBox(6);
        right.AddChild(_pnRight);
        return root;
    }

    private void UnbindPaint()
    {
        if (_pnBound != null) _pnBound.StateChanged -= OnPaintState;
        _pnBound = null;
    }

    private void OnPaintState()
    {
        _pnShown = "";
        Soon();
    }

    /// <summary>A team's mark: a triangle for A, a disc for B, in the team's colour with a light edge, so it reads without the colour.</summary>
    private sealed partial class PaintBadge : Control
    {
        private readonly PaintTeam _team;

        public PaintBadge(PaintTeam team)
        {
            _team = team;
            CustomMinimumSize = new Vector2(22, 22);
            MouseFilter = MouseFilterEnum.Ignore;
        }

        public override void _Draw()
        {
            var colour = PaintMeshes.TeamColour(_team);
            var edge = new Color(1, 1, 1, 0.9f);
            var c = Size / 2f;
            if (_team == PaintTeam.B)
            {
                DrawCircle(c, 9f, edge);
                DrawCircle(c, 7f, colour);
            }
            else
            {
                DrawColoredPolygon(new[] { new Vector2(c.X, c.Y - 10f), new Vector2(c.X + 10f, c.Y + 8f), new Vector2(c.X - 10f, c.Y + 8f) }, edge);
                DrawColoredPolygon(new[] { new Vector2(c.X, c.Y - 6.5f), new Vector2(c.X + 7.5f, c.Y + 6f), new Vector2(c.X - 7.5f, c.Y + 6f) }, colour);
            }
        }
    }

    private static readonly string[] BotChoices = { "Off", "Easy", "Normal", "Hard" };

    private static string PaintTeamName(PaintTeam t) => t == PaintTeam.B ? "Team B · blue discs" : "Team A · orange triangles";

    private void RefreshPaint()
    {
        var pm = PaintManager.Instance;
        if (pm != _pnBound)
        {
            UnbindPaint();
            _pnBound = pm;
            if (pm != null) pm.StateChanged += OnPaintState;
            _pnShown = "";
        }
        var mine = pm?.Mine;
        double now = ClockSync.SimNow;
        (_pnHeader.Text, _pnSub.Text) = mine == null
            ? ("Paint arena", "Two teams of up to four cover an arena in their colour. Dive into your own paint to turn into a marmot: fast, hidden, refilling.")
            : mine.Phase switch
            {
                PaintPhase.Lobby => ($"Lobby · match #{mine.Id}", $"{mine.HumanCount} joined, at least {mine.Needed} to start"
                    + (mine.HumanCount >= mine.MinPlayers ? $" · starts by itself in {Math.Max(0, mine.LobbyEnds - now):0} s" : "")),
                PaintPhase.Countdown => ($"Starting · match #{mine.Id}", $"Starts in {Math.Max(0, mine.PlayingAt - now):0} s"),
                PaintPhase.Playing => ($"Playing · match #{mine.Id}", $"{Math.Max(0, mine.EndsAt - now):0} s left."),
                PaintPhase.Reveal => ($"Reveal · match #{mine.Id}", "The paint is counted."),
                _ => ($"Results · match #{mine.Id}", $"Back to the lobby in {Math.Max(0, mine.ResultsEnds - now):0} s."),
            };
        string shape = $"{Permissions.Online}|{pm?.Enabled}|{mine?.Id}|{mine?.Phase}|{mine?.Opener}|"
            + string.Join(",", (mine?.Members ?? new()).Select(m => $"{m.Name}:{m.Team}:{m.Present}:{m.Bot}")) + $"|{mine?.Bots}|{mine?.Skill}|"
            + "|" + string.Join(",", (pm?.Games ?? Array.Empty<PaintMatchState>()).Select(g => $"{g.Id}:{g.Phase}:{g.PresentCount}"));
        if (shape == _pnShown) return;
        _pnShown = shape;

        Clear(_pnRoster);
        if (mine != null)
        {
            foreach (var team in new[] { PaintTeam.A, PaintTeam.B })
            {
                var head = UiKit.HBox(8);
                head.AddChild(new PaintBadge(team));
                head.AddChild(UiKit.Text($"{PaintTeamName(team)}  ({mine.Count(team)}/{PaintRules.MaxPerTeam})", UiTheme.FontBody, UiTheme.Text, bold: true));
                _pnRoster.AddChild(head);
                foreach (var m in mine.Present.Where(m => m.Team == team))
                {
                    var row = UiKit.HBox(8);
                    row.AddChild(UiKit.Spacer(0, 30));
                    row.AddChild(UiKit.Text((m.Peer == pm!.Me ? $"{m.Name}  (you)" : m.Bot ? $"{m.Name}  [bot]" : m.Name) + (m.Peer == mine.Opener ? "  ·  opener" : ""), UiTheme.FontBody,
                        m.Peer == pm.Me ? UiTheme.Text : UiTheme.TextDim));
                    _pnRoster.AddChild(row);
                }
                if (mine.Count(team) == 0) _pnRoster.AddChild(UiKit.Text("Nobody yet.", UiTheme.FontSmall, UiTheme.TextFaint));
            }
            var actions = UiKit.HBox(8);
            if (mine.Phase == PaintPhase.Lobby && mine.Opener == pm!.Me)
            {
                var start = UiKit.Button("Start", primary: true);
                start.Pressed += () => Run("/paint start");
                actions.AddChild(start);
            }
            if (mine.Phase == PaintPhase.Lobby && pm!.MyEntry is { } me)
            {
                var other = me.Team == PaintTeam.A ? PaintTeam.B : PaintTeam.A;
                var swap = UiKit.Button($"Move to team {other}");
                swap.Pressed += () => Run($"/paint team {(other == PaintTeam.A ? "a" : "b")}");
                actions.AddChild(swap);
            }
            var leave = UiKit.Button(mine.Phase == PaintPhase.Lobby ? "Leave the lobby" : "Leave the match");
            leave.Pressed += mine.Phase == PaintPhase.Lobby ? () => Run("/paint leave")
                : () => Modal.Confirm(this, "Leave the match?", "Your team plays on without you.", "Leave", () => Run("/paint leave"), danger: true);
            actions.AddChild(leave);
            _pnRoster.AddChild(actions);
        }

        Clear(_pnGames);
        foreach (var g in pm?.Games ?? Array.Empty<PaintMatchState>())
        {
            var (row, _) = ListRow($"Match #{g.Id}", $"{g.Phase.ToString().ToLowerInvariant()} · {g.PresentCount} players ({g.Count(PaintTeam.A)} : {g.Count(PaintTeam.B)})");
            if (g.Phase is PaintPhase.Lobby or PaintPhase.Countdown && mine == null)
            {
                var join = UiKit.Button("Join", primary: true);
                int id = g.Id;
                join.Pressed += () => Run($"/paint join {id}");
                row.AddChild(join);
            }
            _pnGames.AddChild(row);
        }
        if (_pnGames.GetChildCount() == 0) _pnGames.AddChild(UiKit.Text("No match yet.", UiTheme.FontSmall, UiTheme.TextFaint));

        Clear(_pnRight);
        if (!Permissions.Online)
        {
            _pnRight.AddChild(UiKit.Section("Play"));
            _pnRight.AddChild(UiKit.Text("The paint arena is a team game: host a game from the main menu (Multiplayer › Host), or join one.", UiTheme.FontSmall, UiTheme.TextDim, wrap: true));
            return;
        }
        if (pm?.Enabled != true)
        {
            _pnRight.AddChild(UiKit.Section("Switched off"));
            _pnRight.AddChild(UiKit.Text("This server does not run the paint arena yet. The match is still being built: a test server starts it with --paintmatch.", UiTheme.FontSmall, UiTheme.TextDim, wrap: true));
            return;
        }
        if (mine != null)
        {
            if (mine.Phase == PaintPhase.Lobby)
            {
                _pnRight.AddChild(UiKit.Section("Bots"));
                if (mine.Opener == pm.Me || Permissions.IsAdmin)
                    UiKit.OptionRow(_pnRight, "Fill to 4 v 4", BotChoices, mine.Bots ? 1 + (int)mine.Skill : 0,
                        i => Run($"/paint bots {BotChoices[i].ToLowerInvariant()}"), "Bots take the empty places", commit: () => { });
                else
                    _pnRight.AddChild(UiKit.Text(mine.Bots ? $"Bots fill the empty places ({mine.Skill.ToString().ToLowerInvariant()})." : "No bots: players only.",
                        UiTheme.FontSmall, UiTheme.TextDim, wrap: true));
            }
            _pnRight.AddChild(UiKit.Section("How a match goes"));
            _pnRight.AddChild(UiKit.Text("Lobby, a 5 s countdown, 3 minutes of play, the reveal and the results, then the lobby again for a rematch. "
                + "The opener starts it, or it starts by itself at eight players or when the lobby time is up. Up to four a team; friends in your party share a team. "
                + "With bots on, one player can start: they fill the teams, and give their place to whoever joins.",
                UiTheme.FontSmall, UiTheme.TextDim, wrap: true));
            return;
        }
        _pnRight.AddChild(UiKit.Section("Open a match"));
        _pnRight.AddChild(UiKit.Text("Opens a lobby on the Dorfplatz arena. Your party and players within 1.5 km are invited; others can join from the list.", UiTheme.FontSmall, UiTheme.TextDim, wrap: true));
        var open = UiKit.Button("Open a match", primary: true);
        open.Pressed += () => Run("/paint open");
        _pnRight.AddChild(open);
        _pnRight.AddChild(UiKit.Text("One to eight players: bots fill the empty places unless the opener turns them off. At the countdown everyone who joined is moved to the arena, and back afterwards.", UiTheme.FontTiny, UiTheme.TextFaint, wrap: true));
    }
}
