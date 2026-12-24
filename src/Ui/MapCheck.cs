using Godot;
using UnitSport.Core;
using UnitSport.Map;
using UnitSport.Terrain.Format;

namespace UnitSport.Ui;

/// <summary>
/// <c>godot --headless --path . -- --mapcheck</c>: opens the map screen and drives it the way a
/// player would — search a town and jump to it, draw a rectangle, paint and erase with the brush,
/// zoom, then leave — asserting after each step that the selection and the view really changed.
/// Non-zero exit on the first step that fails.
///
/// <para>
/// It runs headless, so the relief picture never finishes drawing and is not what is being checked.
/// What is: that the screen builds against the embedded country map with no data folder, that the
/// selection tools do what their buttons say, and that the page leaves cleanly.
/// </para>
/// <para>
/// <c>--mapdownload E0,N0,E1,N1</c> (km, with <c>--data</c> and <c>--chunks</c> on scratch folders) downloads and builds that
/// rectangle for real instead, in the game's own process (#2680), and wants its tiles ready at the end. By hand only: minutes,
/// and gigabytes on a machine without the sources.
/// </para>
/// </summary>
public partial class MapCheck : Node
{
    private readonly GameShell _shell;
    private int _step;
    private double _wait;
    private bool _acted;
    private int _selectedAfterRect;

    public MapCheck(GameShell shell)
    {
        _shell = shell;
        Name = "MapCheck";
    }

    public static bool Requested() => CmdArgs.Has("--mapcheck");

    /// <summary>In a window: the landing map as it opens, <c>test_output/map_landing.png</c>.</summary>
    private void LandingPicture()
    {
        if (DisplayServer.GetName() != "headless") GetViewport().GetTexture().GetImage().SavePng("res://test_output/map_landing.png");
    }

    private MapScreen? Map => _shell.Top as MapScreen;
    private Selection? Picked => Map?.Picked;

    private readonly int[]? _download = CmdArgs.Value("--mapdownload")?.Split(',')
        .Select(v => int.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();

    private (Action Act, Func<bool> Ok, double Timeout, string Name)[] Steps => _download is { Length: 4 } d ? DownloadSteps(d) : ScreenSteps;

    private (Action, Func<bool>, double, string)[] DownloadSteps(int[] d) =>
    [
        (() => { }, () => _shell.Top is TitleScreen, 5, "title at boot"),
        (() => _shell.Push(MapScreen.Create()), () => Map != null && Picked != null, 20, "the map opens"),
        (() => Map!.SelectRect(new TileId(d[0], d[1]), new TileId(d[2], d[3])), () => Picked!.Count > 0, 2, "the rectangle is selected"),
        (() => Map!.Download(), () => Terrain.DownloadJob.CurrentProgress is { Running: false }, 5400, "the download ends"),
        (() => { }, () => Terrain.DownloadJob.CurrentProgress is { Finished: true, Error: null }, 1, "and it finished"),
        (() => { }, () => Map!.ReadyCount >= Picked!.Count, 5, "the screen calls every tile of it ready"),
    ];

    private (Action Act, Func<bool> Ok, double Timeout, string Name)[] ScreenSteps => new (Action, Func<bool>, double, string)[]
    {
        (() => { }, () => _shell.Top is TitleScreen, 5, "title at boot"),
        (() => _shell.Push(MapScreen.Create()), () => Map != null && Picked != null, 5,
            "the map opens on the embedded country map"),

        // the country map itself: without these the rest could pass on an empty map
        (() => { }, () => Map!.Country.TileCount > 40_000, 1,
            "the country map has the whole country in it"),
        (() => { }, () => Map!.Country.Cantons.Count == 26, 1, "26 cantons"),
        (() => { }, () => Map!.Country.Search("Zermatt", 3).Count > 0, 1, "the place search finds Zermatt"),

        (() => Map!.SearchAndJump("Zermatt"), () => Map!.Canvas.ViewCentre.E is > 2_600_000 and < 2_640_000, 2,
            "picking a search result moves the view to it"),
        (() => { }, () => Map!.Canvas.Landing is { E: > 2_600_000 and < 2_640_000 } && Map.MarkerText.Contains("Zermatt"), 2,
            "and puts the marker on it, named in words"),
        (() => { }, () => Map!.Canvas.CurrentTool == MapCanvas.Tool.Move, 1,
            "the map opens on the Move tool: a drag moves it, nothing is selected by accident"),
        (() => Map!.SelectAroundMarker(3), () => Picked!.Count is > 20 and < 40, 2,
            "Small selects about 3 km around the marker"),
        (() => Map!.ClearSelection(), () => Picked!.Count == 0, 2, "and clear empties it"),

        (() => Map!.SelectRect(new TileId(2620, 1090), new TileId(2629, 1099)),
            () => Picked!.Count == 100, 2, "a 10x10 rectangle selects 100 tiles"),
        (() => _selectedAfterRect = Picked!.Count, () => true, 1, "remember it"),

        (() => Map!.Paint(new TileId(2640, 1100)), () => Picked!.Count == _selectedAfterRect + 1, 2,
            "the brush adds one tile"),
        (() => Map!.Paint(new TileId(2640, 1100), erase: true), () => Picked!.Count == _selectedAfterRect, 2,
            "erase takes it away again"),

        (() => Map!.Canvas.Zoom(+3), () => Map!.Canvas.Scale > 2, 1, "zooming in changes the scale"),
        (() => _scale = Map!.Canvas.Scale, () => true, 1, "remember the scale"),
        (() => ZoomButton(1).EmitSignal(BaseButton.SignalName.Pressed), () => Map!.Canvas.Scale < _scale, 1,
            "the on-map - zooms out (VR has no wheel)"),
        (() => ZoomButton(0).EmitSignal(BaseButton.SignalName.Pressed), () => Map!.Canvas.Scale == _scale, 1,
            "and + zooms back in"),

        // the VR panel's pointer (XR/XrUi) sends motion with no Relative: a trigger drag must still pan,
        // and a trigger click must still place the marker
        (() => { _marked = Map!.Canvas.Landing!.Value; _centre = Map.Canvas.ViewCentre; VrDrag(new(200, 200), new(320, 200)); },
            () => Map!.Canvas.ViewCentre.E < _centre.E - 1 && Map.Canvas.Landing!.Value == _marked, 1,
            "a pointer drag without Relative pans the map and leaves the marker"),
        (() => VrDrag(new(240, 180), new(240, 180)), () => Map!.Canvas.Landing!.Value != _marked, 1,
            "a pointer click puts the marker down"),

        (() => Map!.ClearSelection(), () => Picked!.Count == 0, 2, "clear empties the selection"),
        (Esc, () => _shell.Top is TitleScreen, 2, "Esc goes back to the title"),

        // the landing role: the same screen, with a marker and a confirmation (#515 phase 5)
        (() => _shell.Push(MapScreen.CreateLanding((SpawnPoint.DefaultLv95E, SpawnPoint.DefaultLv95N),
                landing => _landed = landing)),
            () => Map?.Canvas.Landing != null, 5, "the landing map opens with a marker"),
        // someone new on a map with the story's first place (#2659) starts there; everyone else where it was asked for, Riddes
        (() => GD.Print($"[mapcheck] the story's start {(Map!.StoryStart is { } s ? $"{s.E:F0}/{s.N:F0}" : "is not on this map")}, first suggestion {Map.FirstSuggestion}"),
            () => Math.Abs(Map!.Canvas.Landing!.Value.E - (Map.StoryStart?.E ?? SpawnPoint.DefaultLv95E)) < 1, 1,
            "the marker is on the story's start, or where it was asked for"),
        (LandingPicture, () => Map!.StoryStart == null ? Map.FirstSuggestion == "Riddes" : Map.FirstSuggestion.StartsWith("Betten Talstation", StringComparison.Ordinal), 1,
            "and that place is the first suggestion"),
        (() => Map!.MoveLanding(2_600_000, 1_200_000), () => Math.Abs(Map!.Canvas.Landing!.Value.E - 2_600_000) < 1, 2,
            "the marker moves"),
        (() => { }, () => !Map!.AdvancedOpen, 1, "the draw tools wait under Advanced when picking"),
        (() => Map!.ConfirmLanding(), () => _landed is { } l && Math.Abs(l.E - 2_600_000) < 1, 2,
            "confirming reports where to land"),
        (() => _shell.Back(), () => _shell.Top is TitleScreen, 2, "back to the title"),

        // Host a game's start point (#799): the same picker, for the server's players
        (() => _shell.Push(MapScreen.CreateServerSpawn((2_620_000, 1_100_000), at => _spawned = at)),
            () => Map?.Canvas.Landing is { E: > 2_619_999 and < 2_620_001 }, 5, "the start point picker opens on its marker"),
        (() => Map!.MoveLanding(2_583_400, 1_113_300), () => true, 1, "move it"),
        (() => Map!.ConfirmLanding(), () => _spawned is { } s && Math.Abs(s.E - 2_583_400) < 1, 2,
            "confirming reports the server's start point"),
        (() => { }, () => MapScreen.PlaceNear(2_583_400, 1_113_300).Contains("Riddes"), 1,
            "the Host dialog names the start point in words"),

        // the plumbing the chosen landing actually travels down, asserted rather than assumed
        (() => { }, () => SpawnPoint.ParseTarget(new WorldLaunch { Landing = (2_600_000, 1_200_000) })
                is var (e, n) && Math.Abs(e - 2_600_000) < 1 && Math.Abs(n - 1_200_000) < 1, 1,
            "a launch carrying a landing spawns there"),
        (() => { }, () => SpawnPoint.ParseTarget(new WorldLaunch()) is var (e, _)
                && Math.Abs(e - SpawnPoint.DefaultLv95E) < 1, 1,
            "a launch with no landing still spawns at Riddes"),
    };

    private (double E, double N)? _landed;
    private int _scale;
    private (double E, double N) _marked, _centre;

    private Button ZoomButton(int i) => (Button)Map!.Canvas.ZoomButtons!.GetChild(i);

    /// <summary>A press, a move and a release as XR/XrUi sends them: positions only, Relative left at zero.</summary>
    private void VrDrag(Vector2 from, Vector2 to)
    {
        var canvas = Map!.Canvas;
        canvas._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = from });
        if (to != from) canvas._GuiInput(new InputEventMouseMotion { Position = to });
        canvas._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = to });
    }
    private (double E, double N)? _spawned;

    public override void _Process(double delta)
    {
        var steps = Steps;
        if (_step >= steps.Length) return;
        var (act, ok, timeout, name) = steps[_step];
        if (!_acted)
        {
            try
            {
                act();
            }
            catch (Exception e)
            {
                GD.Print($"[mapcheck] FAIL {name}: {e.GetType().Name}: {e.Message}");
                GD.Print("[mapcheck] RESULT: FAILED");
                GetTree().Quit(1);
                _step = steps.Length;
                return;
            }
            _acted = true;
            _wait = 0;
            return;
        }

        _wait += delta;
        if (ok())
        {
            GD.Print($"[mapcheck] ok   {name} ({_wait:F1} s)");
            _acted = false;
            if (++_step == steps.Length)
            {
                GD.Print("[mapcheck] RESULT: ok");
                GetTree().Quit(0);
            }
        }
        else if (_wait > timeout)
        {
            GD.Print($"[mapcheck] FAIL {name} (top={_shell.Top?.Name ?? "none"}, selected={Picked?.Count ?? -1})");
            GD.Print("[mapcheck] RESULT: FAILED");
            GetTree().Quit(1);
            _step = steps.Length;
        }
    }

    private static void Esc()
    {
        foreach (bool down in new[] { true, false })
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = down });
    }
}
