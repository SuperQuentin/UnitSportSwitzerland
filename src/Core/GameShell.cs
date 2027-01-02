using Godot;
using UnitSport.Net;
using UnitSport.Ui;

namespace UnitSport.Core;

/// <summary>
/// The client application around the world (<c>docs/notes/ui/screens.md</c>): the title screen
/// and its pages, the loading screen, the in-game pause menu, hosting a server from the menu,
/// and leaving a world to come back here.
///
/// <para>
/// The world is not built until a mode is picked: until then only the menus and a small 3D
/// backdrop (<see cref="TitleDiorama"/>) exist. Picking a mode adds a <see cref="ClientWorld"/>
/// next to this node as <c>/root/Main/World</c> — the path every RPC routes by — and leaving
/// frees it again. A run that names a session on its command line (<c>--connect</c>,
/// <c>--gpx</c>, any probe) boots straight into the world with the shell in
/// <see cref="Direct"/> mode: no title, no loading screen, the pause menu as usual.
/// </para>
///
/// <para>
/// Owns what must outlive worlds: window and render-scale settings
/// (<see cref="DisplaySettings"/>), the input map, the controls overlay, the server book.
/// </para>
/// </summary>
public partial class GameShell : Node
{
    /// <summary>The world was booted from the command line; there was no title screen.</summary>
    public bool Direct { get; init; }

    public static GameShell? Instance { get; private set; }

    public ServerBook Book { get; private set; } = null!;

    private enum State { Title, Starting, Loading, InWorld, Leaving }

    private State _state;
    private CanvasLayer _menuLayer = null!;
    private Control _menuRoot = null!;
    private LoadingScreen _loading = null!;
    private ControlsHelp _help = null!;
    private TitleDiorama? _diorama;
    private readonly List<Screen> _stack = new();
    private readonly List<Screen> _retiring = new();   // springy pages still fading out, no longer on the stack
    private static readonly StringName FadeKey = "shell_page_fade";

    /// <summary>True while the menu layer is shown (a page up, or one still fading out).</summary>
    internal bool MenuLayerUp => _menuLayer.Visible;
    private ClientWorld? _world;
    private WorldLaunch? _launch;
    private HostedServer? _hosted;
    /// <summary>The test world the hosted server plays (#999), null for the open world.</summary>
    private WorldChoice? _hostedWorld;
    /// <summary>A join to start again once the world is torn down: the server plays another world (#999).</summary>
    private WorldLaunch? _rejoin;
    /// <summary>Counts Host calls, so a build finishing after a cancel and a new Host starts nothing (#999).</summary>
    private int _hostCalls;
    private ServerQuery? _hostProbe;
    private double _hostWait, _sinceHostProbe;
    private string? _error;
    private string _returnTo = "title";

    /// <summary>The process id of the server hosted from the menu, or -1.</summary>
    public int HostedPid => _hosted?.Pid ?? -1;

    /// <summary>Hosting a server from this client, and it is still running.</summary>
    public bool Hosting => _hosted?.Running == true;

    /// <summary>The name joined with: <c>--name</c> for this run, else the saved one.</summary>
    public string PlayerName
    {
        get
        {
            string cli = PlayerRegistry.ParseRequestedName();
            return cli.Length > 0 ? cli : GameSettings.Current.PlayerName;
        }
    }

    /// <summary>A menu, the loading screen or a modal owns the screen: the world must not act on input.</summary>
    public bool MenuOpen => _stack.Count > 0 || _state is State.Starting or State.Loading or State.Leaving || Modal.Current != null;

    /// <summary>
    /// True for a run that should open on the title screen: no flag that names a session, a
    /// probe or a tool. The list is of the harmless ones, so a new probe flag never lands on the
    /// title by accident — anything unknown boots straight into the world, as before.
    /// </summary>
    private bool _meteredAsked;

    /// <summary>
    /// On a touch screen one canvas unit is this many millimetres (#2173): a 15-unit body text is 2.25 mm tall (14 dp), and
    /// the theme's touch margins make every button 50 units, 7.5 mm, at any density. A desktop <c>--mobile</c> run counts the
    /// window as a <see cref="TouchLayout.PhoneHeightMm"/> tall phone, as the touch overlay does.
    /// </summary>
    public const float TouchUnitMm = 0.15f;

    /// <summary>The root's content scale on a touch screen: pixels per canvas unit, from the screen's density (the stretch is off).</summary>
    public static float TouchScaleFor(Window root)
    {
        float dpi = OS.HasFeature("mobile") ? DisplayServer.ScreenGetDpi() : 0;
        float pxPerMm = dpi >= 100 ? dpi / 25.4f : Mathf.Max(1, root.Size.Y) / TouchLayout.PhoneHeightMm;
        return Mathf.Clamp(pxPerMm * TouchUnitMm, 1f, 4f);
    }

    /// <summary>The menus' root inside the display's safe area (a phone's cut-out and system bars); a desktop run has none.</summary>
    private void ApplySafeInsets()
    {
        var root = GetTree().Root;
        var area = DisplayServer.GetDisplaySafeArea();
        var win = (Vector2)DisplayServer.WindowGetSize();
        float k = Mathf.Max(0.01f, root.ContentScaleFactor);
        bool known = OS.HasFeature("mobile") && area.Size.X > 0 && area.Size.Y > 0;
        var lt = known ? (Vector2)area.Position / k : Vector2.Zero;
        var rb = known ? (win - (Vector2)area.End) / k : Vector2.Zero;
        _menuRoot.OffsetLeft = Mathf.Max(0, lt.X);
        _menuRoot.OffsetTop = Mathf.Max(0, lt.Y);
        _menuRoot.OffsetRight = -Mathf.Max(0, rb.X);
        _menuRoot.OffsetBottom = -Mathf.Max(0, rb.Y);
    }

    public static bool UseTitle(string[] args)
    {
        string[] harmless =
        {
            "--name", "--chunks", "--landings", "--cache", "--title", "--nocapture", "--rings", "--horizon", "--fog", "--grass", "--detail", "--data",
            "--generated", "--generated-roads", "--no-fill-roads", "--earthbare", "--builds", "--commit", "--profile", "--vsync", "--bgfps", "--perf", "--view", "--shoulder", "--voice", "--time", "--daylength",
            // (not --at: a spawn point on the command line means "put me there", straight into the world, the user;
            // PlayAt sends that run through the loading screen, #1296)
            "--traffic", "--streetlights", "--mirrors", "--tyrewear", "--brakewear", "--gearbox", "--airliner", "--perflog",
            "--origin", "--curvature", "--frame", "--style", "--classicpeople", "--tree-lod", "--tree-near", "--systems", "--world", "--appearance", "--fursuit", "--fursuitscroll",
            "--menu", "--fakeversion", "--updatefeed", "--updateaccept", "--packfeed", "--settings", "--licenses", "--controls", "--tutorial",
            "--multiplayer", "--solo", "--map", "--menuskin", "--character", "--account", "--welcome", "--welcomecheck", "--landing", "--uishot", "--menucheck", "--mapcheck", "--mapdownload", "--leavecheck",
            "--leave-restart", "--mobile", "--quest", "--autostart", "--wheellock", "--fakewheel", "--ffblog", "--vr", "--xrsim", "--xrload", "--xrstats", "--vrhz", "--vrdetail", "--vrmsaa", "--vrscale", "--vrfoveation", "--shadows", "--rendercensus", "--hidenodes", "--hidetoggle", "--xrhole", "--xrhandlog", "--xrpopup", "--soakcheck", "--replayminutes", "--perflevel", "--foveation", "--nosky", "--overdraw", "--hideui", "--plainterrain", "--litterrain", "--terrainvariant", "--vrmult", "--vrfloor", "--verticallod", "--noverticallod", "--buildingrings", "--vrmonitor", "--xrheadshot", "--xrwrist", "--xrprofile", "--xrcab", "--xrhands", "--xrring", "--xrspace",
            "--bubblecheck", "--motioncheck", "--worldpickcheck", "--consolelinkcheck", "--fakeprotocol",
            // the game's own restarts: without them a restart from the settings skipped the title for a world (#2940)
            Styles.RendererRelaunch.Flag, XR.XrSession.AskedFlag,
        };
        foreach (string a in args)
            if (a.StartsWith("--") && Array.IndexOf(harmless, a) < 0) return false;
        return true;
    }

    /// <summary>
    /// A play launch at a spawn point (#1296): <c>--at</c> (or <c>--enter</c>, #1244) and otherwise only what <see cref="UseTitle"/> lets
    /// through. It skips the title but not the loading screen: Explore at that point, as from the menus (on
    /// foot on open ground, frames for the screen to draw). A probe or a tool naming its own flags stays
    /// <see cref="Direct"/>.
    /// </summary>
    public static bool PlayAt(string[] args) =>
        (args.Contains("--at") || args.Contains("--enter"))
        && UseTitle(args.Where(a => a is not ("--at" or "--enter" or "--patronhour") && !a.StartsWith("--playtest", StringComparison.Ordinal)).ToArray());
    // (a playtest at a spawn point, #1292: the suite's own flags do not make it a tool run; without --at a playtest
    // still boots straight into its fixture course, so they stay off the harmless list)

    /// <summary>A person plays: the title, a spawn point or a server to join, no probe's or tool's flag.</summary>
    private static bool Played(string[] args) => PlayAt(args) || UseTitle(args.Where(a => a != "--connect").ToArray());

    public override void _Ready()
    {
        Instance = this;
        // a phone: fingers, not a pointer, so every menu a size up (#63; the canvas shrinks to match,
        // and the touch overlay lays out on what is left)
        if (Platform.IsTouch)
        {
            var root = GetTree().Root;
            root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
            root.ContentScaleFactor = TouchScaleFor(root);
            root.SizeChanged += () => root.ContentScaleFactor = TouchScaleFor(root);
        }
        Audio.SfxBus.Ensure();
        PlayerInput.Install(GetParent());
        // VR (#186) before any menu or camera exists, so the title is in the headset too
        bool vr = XR.XrSession.TryStart(GetParent());
        RenderCensus.Install(this);
        AddChild(new DisplaySettings { Name = "Display" });
        AddChild(new DataWatch { Name = "DataWatch" });
        // a played game without the focus is slowed (#3115): never a test's window, a probe or a tool
        if (!GameSettings.TestRun && DisplayServer.GetName() != "headless" && Played(CmdArgs.All))
            AddChild(new FrameCap { Name = "FrameCap" });

        // F1 over everything, menus included (layer 42)
        _help = ControlsHelp.Create();
        AddChild(_help);

        _menuLayer = new CanvasLayer { Name = "Menus", Layer = 40, Visible = false };
        AddChild(_menuLayer);
        _menuRoot = new Control { Name = "Root", Theme = UiTheme.Get(), MouseFilter = Control.MouseFilterEnum.Ignore };
        _menuRoot.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _menuLayer.AddChild(_menuRoot);
        if (Platform.IsTouch)
        {
            // the notch and the gesture bar are not the menus' ground (#2173)
            ApplySafeInsets();
            GetTree().Root.SizeChanged += ApplySafeInsets;
        }

        _loading = new LoadingScreen();
        _loading.CancelRequested += CancelLoading;
        AddChild(_loading);

        Book = ServerBook.Load();

        // "VR mode" saved on, launched from the desktop: start again with OpenXR (once: the
        // relaunch carries --vr, and a run with --vr never relaunches)
        if (!Direct && !vr && GameSettings.Current.VrMode && !CmdArgs.Has("--vr") && !CmdArgs.Has("--xrsim")
            && DisplayServer.GetName() != "headless" && Platform.CanSpawnProcesses && XR.XrSession.Relaunch(true))
        {
            Quit();
            return;
        }
        // Realistic+ picked and not yet kept (#2940): this start is its trial, or finds out how the last one ended
        if (!Direct && !vr && Styles.TrialRun.AtStart(this, () => _state is State.Title or State.InWorld, () => InWorld, Quit))
        {
            Quit();
            return;
        }
        // a saved Realistic+ wants Forward+, which Godot only picks at startup (once, likewise)
        if (!Direct && !vr && Styles.RendererRelaunch.Wanted && Styles.RendererRelaunch.Relaunch())
        {
            Quit();
            return;
        }
        // the realistic styles' textures (#3299), before the title or a world draws: mounted when stored, else asked for
        RealisticPackPrompt.AtStart(this, () => _state is State.Title or State.InWorld);
        if (!Direct)
        {
            ShowTitle();
            // started for VR, but no headset answered: back on the screen, VR mode saved off. Said
            // only when the player just chose VR (#244); a launch that followed the saved setting
            // with the headset unplugged stays quiet
            if (CmdArgs.Has("--vr") && !vr)
            {
                GameSettings.Current.VrMode = false;
                GameSettings.Current.Commit();
                if (CmdArgs.Has(XR.XrSession.AskedFlag))
                    Callable.From(() => Modal.Inform(_menuRoot, "No VR headset",
                        "OpenXR did not start. Connect the headset with Quest Link (Meta set as the OpenXR runtime), "
                        + "then turn VR mode on again in Settings. Playing on the screen for now.", null)).CallDeferred();
            }
            if (CmdArgs.Has("--settings")) OpenSettings();
            // "--licenses": Settings on its About tab, the licenses and data sources (#118), for screenshotting it
            else if (CmdArgs.Has("--licenses"))
            {
                var settings = SettingsScreen.Create();
                Push(settings);
                Callable.From(settings.ShowLicenses).CallDeferred();
            }
            else if (CmdArgs.Has("--multiplayer")) Push(MultiplayerScreen.Create());
            else if (CmdArgs.Has("--solo")) Push(SoloScreen.Create());
            else if (CmdArgs.Has("--map")) Push(Ui.MapScreen.Create());
            // "--character": the figure editor (#1127), for screenshotting it
            else if (CmdArgs.Has("--character")) Push(CharacterScreen.Create());
            // "--account": the Account page (#1209), for screenshotting it
            else if (CmdArgs.Has("--account")) Push(AccountScreen.Create());
            else if (CmdArgs.Has("--landing")) LaunchVia(new WorldLaunch { Mode = GameMode.Explore });
            // "--autostart": straight into Explore through the loading screen, for screenshotting
            // it (and, with --menu, the pause menu once in)
            if (CmdArgs.Has("--autostart")) Callable.From(() => Launch(new WorldLaunch { Mode = GameMode.Explore })).CallDeferred();
            // "--at E,N" on a play launch (#1296): the same, at that point
            // "--enter <venue>" (#1244) too: its building is the landing, and the player goes inside once on foot
            else if (PlayAt(CmdArgs.All) && (SpawnPoint.ParseLv95("--at") ?? Interiors.InteriorManager.EnterLv95()) is { } at)
                Callable.From(() => Launch(new WorldLaunch { Mode = GameMode.Explore, Landing = at, World = WorldChoice.FromArgs() })).CallDeferred();
            // a .gpx opened with the game (#1029): straight into its replay
            GpxOpenWith.Register();
            if ((GpxOpenWith.FromArgs() ?? AndroidBridge.OpenedFile()) is { } opened) Callable.From(() => OpenGpx(opened)).CallDeferred();
            // the website's Join button (#1220): straight onto that server
            JoinLink.Register();
            if (JoinLink.FromArgs() is { } endpoint) Callable.From(() => Join(endpoint)).CallDeferred();
        }
        if (CmdArgs.Has("--controls")) GetTree().CreateTimer(1.5).Timeout += () => _help.Open();
        if (UiShot() is { } shot) GetTree().CreateTimer(shot.Seconds).Timeout += () => SaveShot(shot.Path);
        if (MenuCheck.Requested()) AddChild(new MenuCheck(this));
        if (MotionCheck.Requested()) AddChild(new MotionCheck());
        if (WelcomeCheck.Requested()) AddChild(new WelcomeCheck(this));
        if (Ui.MapCheck.Requested()) AddChild(new Ui.MapCheck(this));
        if (LeaveCheck.Requested()) AddChild(new LeaveCheck(this));
        if (WorldPickCheck.Requested()) AddChild(new WorldPickCheck(this));
        if (ConsoleLinkCheck.Requested()) AddChild(new ConsoleLinkCheck(this));
    }

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
        _hosted?.Stop();
        // the one place that blocks: nothing is drawn any more, and a server left behind that does not end would hold its port
        HostedServer.Ending.Wait();
        _hostProbe?.Dispose();
    }

    public override void _Notification(int what)
    {
        // closing the window while hosting must not leave the server behind: asked now, waited for in _ExitTree
        if (what == NotificationWMCloseRequest) _hosted?.Stop();
        // Android's Back (button or edge swipe) is the phone's Esc (#1023): it closes what is open,
        // or pauses. It never quits (application/config/quit_on_go_back=false); Quit is in the pause menu
        else if (what == NotificationWMGoBackRequest) PressEscape();
        // Android: "Open with" while the game runs comes back as a resume with a new intent
        else if (what == NotificationApplicationResumed && !Direct && AndroidBridge.OpenedFile() is { } opened) OpenGpx(opened);
    }

    private static void PressEscape()
    {
        foreach (bool down in new[] { true, false })
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = down });
    }

    private string? _pendingGpx;

    /// <summary>
    /// A .gpx opened with the game from outside (#1029, <see cref="GpxOpenWith"/>): its replay starts at
    /// once, after leaving a world in progress. An Android URI is copied into the GPX folder first.
    /// </summary>
    public void OpenGpx(string source)
    {
        string? path = source.Contains("://") ? Ui.GpxPicker.Import(source) : source;
        if (path == null)
        {
            Modal.Inform(_menuRoot, "Not a GPX track", "The file opened with UnitSport is not a GPX track, or could not be read.");
            return;
        }
        GD.Print($"[gpx] opened with the game: {path}");
        var recent = GameSettings.Current.RecentGpx;
        recent.Remove(path);
        recent.Insert(0, path);
        while (recent.Count > 10) recent.RemoveAt(recent.Count - 1);
        GameSettings.Current.Save();
        if (_state is State.Loading or State.InWorld or State.Leaving)
        {
            _pendingGpx = path;
            LeaveWorld(null);
            return;
        }
        Launch(new WorldLaunch { Mode = GameMode.GpxReplay, GpxPaths = new[] { path } });
    }

    /// <summary>
    /// A world the command line built (<see cref="Direct"/>), or one this shell is about to add:
    /// wires its menu requests and failures to the menus here.
    /// </summary>
    public void Attach(ClientWorld world)
    {
        _world = world;
        _launch = world.Launch;
        world.MenuOpen = () => MenuOpen;
        world.PauseRequested += OpenPause;
        world.MovieStudioRequested += OpenMovieStudio;
        world.Disconnected += OnDisconnected;
        if (Direct)
        {
            _state = State.InWorld;
            // "--tutorial" with a probe that rides something (--ride car:0,8,out.png): the ride's intro card
            if (CmdArgs.Has("--tutorial")) Callable.From(world.StartVehicleIntros).CallDeferred();
            // "--moviestudio <s> [t] [--moviesong <file>] [--moviekeys]": after s seconds of play, the movie
            // studio over it (#638), at movie time t, a song added (#656), camera keys set (#669), for screenshotting it
            if (CmdArgs.Double("--moviestudio", 1) is { } studioAt)
                GetTree().CreateTimer(studioAt).Timeout += () =>
                {
                    Movie.MovieSession.SaveClip(quiet: true);
                    OpenPause();
                    var studio = Movie.MovieStudio.Create(world, CmdArgs.Double("--moviestudio", 2));
                    Push(studio);
                    if (CmdArgs.Value("--moviesong") is { } song) studio.Import(song);
                    if (CmdArgs.Has("--moviekeys")) Callable.From(studio.ScreenshotKeys).CallDeferred();
                    if (CmdArgs.Double("--movieexport", 1) is { } exportSeconds)
                        GetTree().CreateTimer(1.0, processAlways: true).Timeout += () => studio.ExportForCheck(exportSeconds);
                    if (CmdArgs.Has("--movieeditcheck")) GetTree().CreateTimer(1.0, processAlways: true).Timeout += studio.EditCheck;
                    if (CmdArgs.Has("--moviewipe")) GetTree().CreateTimer(0.5, processAlways: true).Timeout += studio.ScreenshotWipe;
                    if (CmdArgs.Has("--movieshots")) GetTree().CreateTimer(0.5, processAlways: true).Timeout += studio.ScreenshotShots;
                };
            // "--movierecord <a> <b>": Record / Stop (#775) from a to b seconds of play, then the saved file
            // read back: one actor clip, a world clip and the game's sound expected, RESULT printed
            if (CmdArgs.Double("--movierecord", 1) is { } recordAt && CmdArgs.Double("--movierecord", 2) is { } stopAt)
            {
                double hourAtStart = double.NaN;
                int playersAtStart = 0;
                GetTree().CreateTimer(recordAt).Timeout += () =>
                {
                    hourAtStart = UnitSport.World.DayNight.Instance?.Hour ?? double.NaN;
                    // a command-line launch on the real map starts in the fly camera: no body to record
                    playersAtStart = Player.PlayerSnapshot.Of(GetTree()).Count(x => !x.Player.Puppet);
                    Movie.MovieSession.ToggleRecording();
                };
                GetTree().CreateTimer(stopAt).Timeout += Movie.MovieSession.ToggleRecording;
                // stopping hands the session to its spool's worker (#782): the file is read once it is saved
                Movie.MovieSession.RecordingSaved += newest =>
                {
                    var p = newest != null && Movie.MovieSession.Load(newest) == null ? Movie.MovieSession.Project : null;
                    int actors = p?.Clips.Count(c => !c.Audio && !c.World) ?? 0, worlds = p?.Clips.Count(c => c.World) ?? 0;
                    int sounds = p?.Clips.Count(c => c.Audio) ?? 0;
                    double span = stopAt - recordAt, length = p?.Duration ?? 0;
                    // the sky: the hour the recording began at, kept with it
                    var env = p?.Worlds.FirstOrDefault()?.Entities.FirstOrDefault(e => e.IsEnvironment);
                    double recordedHour = env?.EnvironmentAt(0).Hour ?? double.NaN;
                    bool sky = double.IsNaN(hourAtStart) || Math.Abs(recordedHour - hourAtStart) < 0.05;
                    // with --moviespool shorter than the span it came in pieces: each player still one clip, one world, one sound
                    bool joined = actors <= Math.Max(1, playersAtStart);
                    bool ok = actors >= Math.Min(1, playersAtStart) && joined && worlds == 1 && sounds == 1 && Math.Abs(length - span) < 1.0 && sky;
                    GD.Print($"[movierecord] \"{newest}\": {actors} actor clips ({playersAtStart} players), {worlds} world, {sounds} sound, {length:F1} s of {span:F1} s, "
                        + $"the hour {recordedHour:F3} recorded at {hourAtStart:F3} {(sky ? "ok" : "WRONG")}");
                    GD.Print(ok ? "[movierecord] RESULT: ok" : "[movierecord] RESULT: FAILED");
                    GetTree().Quit(ok ? 0 : 1);
                };
            }
            // "--menu" / "--settings" open the pause menu over the world, for screenshotting it
            if (CmdArgs.Has("--menu") || CmdArgs.Has("--settings"))
                Callable.From(() =>
                {
                    OpenPause();
                    if (CmdArgs.Has("--settings")) OpenSettings();
                }).CallDeferred();
        }
    }

    /// <summary>"--settings [tab]", for screenshots; "--settings realistic" the realistic styles' page over it.</summary>
    private void OpenSettings()
    {
        Push(SettingsScreen.Create());
        if (CmdArgs.Value("--settings") == "realistic") Push(RealisticScreen.Create());
    }

    // ---- screens --------------------------------------------------------------------------------

    public Screen? Top => _stack.Count > 0 ? _stack[^1] : null;
    public bool InWorld => _state == State.InWorld;
    public ClientWorld? World => _world;

    public void Push(Screen screen)
    {
        if (Top is { } top)
        {
            top.OnHidden();
            top.Visible = false;
        }
        screen.Shell = this;
        _menuRoot.AddChild(screen);
        _stack.Add(screen);
        Reveal(screen);
        screen.OnShown();
        UpdateMenuState();
    }

    /// <summary>Esc / B / the back arrow: pops the top page, if it lets itself be popped.</summary>
    public void Back()
    {
        if (Modal.Current != null || Top is not { } top || !top.OnBack()) return;
        _stack.RemoveAt(_stack.Count - 1);
        top.OnHidden();
        if (top.Springy && top.IsInsideTree()) Retire(top);
        else top.QueueFree();
        if (Top is { } under)
        {
            under.Visible = true;
            Reveal(under);
            under.OnShown();
        }
        UpdateMenuState();
    }

    /// <summary>
    /// A springy page leaves the stack at once (so keys and the pointer belong to what is under it, or to the game) and
    /// only its picture takes <see cref="UiMotion.CloseSeconds"/>: it stops catching the mouse, the menu layer stays up
    /// until it is gone, then it is freed.
    /// </summary>
    private void Retire(Screen page)
    {
        _retiring.Add(page);
        InertTree(page);
        bool done = false;
        // however the page ends (its fade, ClearStack, the world or the shell freed), it leaves the list once
        void Done()
        {
            if (done) return;
            done = true;
            _retiring.Remove(page);
            if (IsInstanceValid(_menuLayer) && !_menuLayer.IsQueuedForDeletion()) _menuLayer.Visible = _stack.Count > 0 || _retiring.Count > 0;
        }
        page.TreeExiting += Done;
        var target = page.MotionTarget;
        if (target != page) FadePage(page, 0f, UiMotion.CloseSeconds);
        UiMotion.Close(target, () =>
        {
            Done();
            if (IsInstanceValid(page)) page.QueueFree();
        });
    }

    /// <summary>A plain alpha tween on a page whose panel scales on its own (<see cref="Screen.MotionTarget"/>): the dim and the shade fade, never scale.</summary>
    private static void FadePage(Screen page, float to, float seconds)
    {
        if (page.HasMeta(FadeKey) && page.GetMeta(FadeKey).As<Tween>() is { } old && IsInstanceValid(old)) old.Kill();
        if (!page.IsInsideTree()) { page.Modulate = new Color(1, 1, 1, to); return; }
        var tw = page.CreateTween().SetIgnoreTimeScale(true);
        page.SetMeta(FadeKey, tw);
        tw.TweenProperty(page, "modulate:a", to, UiMotion.Reduced ? UiMotion.ReducedSeconds : seconds);
    }

    private static void InertTree(Node n)
    {
        if (n is Control c) c.MouseFilter = Control.MouseFilterEnum.Ignore;
        foreach (var child in n.GetChildren()) InertTree(child);
    }

    /// <summary>Every page closed at once: straight back into the game (the movie editor's "Back to game").</summary>
    public void CloseAll() => ClearStack();

    private void ClearStack()
    {
        Modal.Current?.CloseModal();
        foreach (var s in _stack) { s.OnHidden(); s.QueueFree(); }
        _stack.Clear();
        foreach (var r in _retiring.ToArray()) r.QueueFree();
        _retiring.Clear();
        UpdateMenuState();
    }

    /// <summary>Fade in and settle up from a few pixels lower; a springy page (<see cref="Screen.Springy"/>) opens with <see cref="UiMotion"/>.</summary>
    private void Reveal(Screen c)
    {
        if (c.Springy)
        {
            var target = c.MotionTarget;
            if (target != c) { c.Modulate = new Color(1, 1, 1, 0); FadePage(c, 1f, UiMotion.OpenSeconds); }
            UiMotion.Open(target);
            return;
        }
        c.Modulate = new Color(1, 1, 1, 0);
        c.Position = new Vector2(0, 12);
        var tw = c.CreateTween().SetIgnoreTimeScale(true).SetParallel().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tw.TweenProperty(c, "modulate:a", 1f, 0.18f);
        tw.TweenProperty(c, "position:y", 0f, 0.22f);
    }

    /// <summary>The menus own the pointer and the movement keys while any page is up.</summary>
    private void UpdateMenuState()
    {
        bool open = _stack.Count > 0;
        _menuLayer.Visible = open || _retiring.Count > 0;
        UiFocus.Set(this, open);
        if (open) MouseCapture.Mode = Input.MouseModeEnum.Visible;
        else if (_state == State.InWorld) _world?.ResumeControl();
    }

    public void ShowControls() => _help.Open();

    public void Quit()
    {
        Styles.TrialRun.WorldLeft();
        _hosted?.Stop();
        GetTree().Quit();
    }

    /// <summary>The last failure (unreachable, kicked, server closed), handed to the Multiplayer screen once.</summary>
    public string? TakeError()
    {
        string? e = _error;
        _error = null;
        return e;
    }

    private string? _refusedEndpoint;

    /// <summary>The server that just refused this game's version, handed to the Multiplayer screen once (#1088).</summary>
    public string? TakeRefusedEndpoint()
    {
        string? e = _refusedEndpoint;
        _refusedEndpoint = null;
        return e;
    }

    private void ShowTitle()
    {
        _state = State.Title;
        if (_diorama == null)
        {
            _diorama = TitleDiorama.Create();
            AddChild(_diorama);
        }
        ClearStack();
        Push(TitleScreen.Create());
        // the first-run welcome (#1131): once, over the title, on the first title of the session
        if (!_welcomeShown && WelcomeScreen.Wanted())
        {
            _welcomeShown = true;
            GD.Print("[welcome] first run: the welcome opens over the title");
            Push(WelcomeScreen.Create());
        }
        MouseCapture.Mode = Input.MouseModeEnum.Visible;
    }

    private static bool _welcomeShown;

    public override void _UnhandledInput(InputEvent e)
    {
        if (_stack.Count == 0 || !e.IsPressed() || e.IsEcho()) return;
        if (!e.IsActionPressed(PlayerInput.Menu) && !e.IsActionPressed("ui_cancel")) return;
        // consumed even when the page refuses to close (the title): see menu-refuses-close-still-consume
        GetViewport().SetInputAsHandled();
        Back();
    }

    // ---- sessions -------------------------------------------------------------------------------

    /// <summary>
    /// Shows the map so the player picks where to start, then launches (#515). The marker starts
    /// where they started last, else Riddes. Skipped when the launch already names a landing (the
    /// map has just been through), for a GPX replay (the track says where to be), online (the
    /// server says where everyone starts, <c>Net/Arrival</c>, #799), and for any command-line run,
    /// which must still boot straight into the world.
    /// </summary>
    public void LaunchVia(WorldLaunch launch)
    {
        if (launch.Landing != null || launch.FromCommandLine || Direct
            || launch.Mode is GameMode.GpxReplay or GameMode.Multiplayer)
        {
            Launch(launch);
            return;
        }

        var settings = GameSettings.Current;
        var start = settings.LastLanding is { Lv95: var (lastE, lastN, _) }
            ? (lastE, lastN)
            : (SpawnPoint.DefaultLv95E, SpawnPoint.DefaultLv95N);

        Push(Ui.MapScreen.CreateLanding(start, landing =>
        {
            GameSettings.Current.LastLanding = GlobalPos.FromLv95(landing.E, landing.N, 0);
            GameSettings.Current.Save();
            Launch(launch with { Landing = landing });
        }));
    }

    /// <summary>Builds a world for <paramref name="launch"/> behind the loading screen.</summary>
    public void Launch(WorldLaunch launch)
    {
        if (_state is State.Loading or State.InWorld or State.Leaving) return;
        _launch = launch;
        _refusedEndpoint = null;
        if (!launch.Hosted)
            _returnTo = launch.Mode == GameMode.Multiplayer ? "multiplayer" : "solo";

        ClearStack();
        if (_state != State.Starting) _loading.Begin(Where(launch));
        _state = State.Loading;
        Styles.TrialRun.WorldLoading();
        _diorama?.QueueFree();
        _diorama = null;

        var world = new ClientWorld { Name = "World", Launch = launch };
        Attach(world);
        // a frame later, so the loading screen is drawn before the first heavy step
        Callable.From(() => GetParent().AddChild(world)).CallDeferred();
    }

    /// <param name="world">The server's test world, from its status reply (#999); null: the open world, or unknown.</param>
    public void Join(string endpoint, string? serverName = null, WorldChoice? world = null)
    {
        // a metered connection (#63): say what streaming costs before it starts, once per session
        if (GameSettings.Current.WarnMetered && DataWatch.Metered && !GameSettings.Current.LowDataActive && !_meteredAsked)
        {
            _meteredAsked = true;
            Modal.Choose(_menuRoot, "Metered connection",
                "You are on mobile data or a hotspot. The world streams from the server: about "
                + $"{StreamEstimate.ArrivalMb} MB on arrival, and more as you travel. Low data streams "
                + $"only the nearest tiles (about {StreamEstimate.ArrivalLowMb} MB on arrival).",
                ("Use Low data", () => { GameSettings.Current.Data = DataPreset.Low; GameSettings.Current.Commit(); Join(endpoint, serverName, world); }),
                ("Join anyway", () => Join(endpoint, serverName, world)),
                ("Never ask", () => { GameSettings.Current.WarnMetered = false; GameSettings.Current.Commit(); Join(endpoint, serverName, world); }));
            return;
        }
        GameSettings.Current.LastHost = endpoint;
        GameSettings.Current.Save();
        LaunchVia(new WorldLaunch
        {
            Mode = GameMode.Multiplayer,
            Endpoint = endpoint,
            PlayerName = PlayerName,
            ServerName = serverName,
            World = world is { IsOpen: false } ? world : null,
        });
    }

    /// <summary>"Host a game": starts the server process, then joins it once it answers.</summary>
    /// <param name="spawn">Where every player starts on it (#799), LV95 metres.</param>
    /// <param name="teleport">Players who are not admins may teleport.</param>
    /// <param name="world">A test world to serve (#999); null: the open world.</param>
    public void Host(string name, int port, bool lanVisible, (double E, double N)? spawn = null, bool teleport = true, WorldChoice? world = null)
    {
        if (_state != State.Title) return;
        _hostedWorld = world is { IsOpen: false } ? world : null;
        if (_hostedWorld is { Prepared: false } unbuilt)
        {
            // the traffic lights region is built here first (#999): the server would spend its start on it
            _returnTo = "multiplayer";
            _state = State.Starting;
            ClearStack();
            _loading.Begin($"Hosting {name}");
            _loading.Report("Starting your server", 0.01f, WorldChoice.PreparingDetail);
            PrepareThenHost(unbuilt, ++_hostCalls, name, port, lanVisible, spawn, teleport);
            return;
        }
        _hosted = new HostedServer(name, port);
        if (_hosted.Start(lanVisible, spawn, teleport, _hostedWorld) is { } err)
        {
            _hosted = null;
            Modal.Inform(_menuRoot, "Could not host", err);
            return;
        }
        WaitForHosted(name);
    }

    private async void PrepareThenHost(WorldChoice world, int call, string name, int port, bool lanVisible, (double E, double N)? spawn, bool teleport)
    {
        string? err = await System.Threading.Tasks.Task.Run(world.Prepare);
        if (call != _hostCalls || _state != State.Starting || _hosted != null) return;   // cancelled while it built
        if (err == null)
        {
            _hosted = new HostedServer(name, port);
            if ((err = _hosted.Start(lanVisible, spawn, teleport, world)) == null)
            {
                WaitForHosted(name);
                return;
            }
        }
        ReturnWithError(err);
    }

    /// <summary>The server process runs: the loading screen waits until it answers (<see cref="PollHost"/>).</summary>
    private void WaitForHosted(string name)
    {
        _returnTo = "multiplayer";
        if (_state != State.Starting)
        {
            _state = State.Starting;
            ClearStack();
            _loading.Begin($"Hosting {name}");
        }
        _loading.Report("Starting your server", 0.02f, "");
        _hostProbe = new ServerQuery();
        _hostProbe.Start();
        _hostWait = 0;
        _sinceHostProbe = 1;
    }

    private void PollHost(double delta)
    {
        if (_hosted == null || _hostProbe == null) return;
        _hostWait += delta;
        string endpoint = $"127.0.0.1:{_hosted.Port}";
        if (!_hosted.Running)
        {
            ReturnWithError(_hosted.Why());
            return;
        }
        if ((_sinceHostProbe += delta) >= 0.25)
        {
            _sinceHostProbe = 0;
            _hostProbe.Probe(endpoint);
        }
        _hostProbe.Poll();
        if (_hostProbe.Probed(endpoint) != null)
        {
            _hostProbe.Dispose();
            _hostProbe = null;
            // The server is up: join it. Where the host starts is the server's, as for everyone
            // (the start point was picked in the Host dialog, #799).
            LaunchVia(new WorldLaunch
            {
                Mode = GameMode.Multiplayer,
                Endpoint = endpoint,
                PlayerName = PlayerName,
                Hosted = true,
                HostToken = _hosted.HostToken,
                World = _hostedWorld,
                ServerName = _hosted.Name,
            });
            return;
        }
        if (_hostWait > 90)
        {
            ReturnWithError("The server did not start within 90 seconds. See logs/hosted-server.log.");
            return;
        }
        _loading.Report("Starting your server", (float)Math.Min(0.12, _hostWait / 240), $"Reading the map · {(int)_hostWait} s");
    }

    public override void _Process(double delta)
    {
        switch (_state)
        {
            case State.Starting:
                PollHost(delta);
                break;
            case State.Loading when _world != null && IsInstanceValid(_world):
                _loading.Report(StageText(_world.Stage), Overall(_world), _world.LoadDetail);
                if (_world.Stage == LoadStage.Ready) FinishLoading();
                else if (_world.Stage == LoadStage.Failed && _world.ServerPlays is { } other && _launch is { Mode: GameMode.Multiplayer, Hosted: false } joined)
                {
                    // the server plays another world than the list said (#999): join again in that one
                    _rejoin = joined with { World = other.IsOpen ? null : other };
                    LeaveWorld(null);
                }
                else if (_world.Stage == LoadStage.Failed)
                {
                    // another game version: the Multiplayer screen offers that server's console (#1088)
                    _refusedEndpoint = _world.RefusedForVersion && _launch is { Mode: GameMode.Multiplayer, Hosted: false } refused ? refused.Endpoint : null;
                    LeaveWorld(_world.Failure ?? "The world could not be started.");
                }
                break;
        }
    }

    /// <summary>When hosting, the server's own start was the first stretch of the bar.</summary>
    private float Overall(ClientWorld w) => _launch?.Hosted == true ? 0.12f + 0.88f * w.LoadFraction : w.LoadFraction;

    private void FinishLoading()
    {
        _state = State.InWorld;
        _loading.Finish();
        UpdateMenuState();
        if (_launch is { Mode: GameMode.Multiplayer, Hosted: false } l)
            Book.NotePlayed(l.Endpoint, l.ServerName);
        if (CmdArgs.Has("--menu")) Callable.From(OpenPause).CallDeferred();
        else if (Tutorial.Wanted(fromMenus: true)) _world?.StartTutorial();
        _world?.StartVehicleIntros();
        GD.Print($"[shell] in world: {_launch?.Mode}");
    }

    private void CancelLoading()
    {
        if (_state == State.Starting) ReturnWithError(null);
        else if (_state == State.Loading) LeaveWorld(null);
    }

    /// <summary>F5 (#779): the last minutes into the movie editor, which opens full screen. A pad and VR use Pause > Movie studio.</summary>
    private void OpenMovieStudio()
    {
        if (_state != State.InWorld || _stack.Count > 0 || _world == null) return;
        Movie.MovieSession.SaveClip(quiet: true);
        Push(Movie.MovieStudio.Create(_world));
    }

    private void OpenPause()
    {
        if (_state != State.InWorld || _stack.Count > 0) return;
        Push(PauseScreen.Create());
    }

    private void OnDisconnected(string reason)
    {
        // a command-line session keeps the old behaviour (a chat line, stay in the world): the
        // probes that drop a server under a client rely on it
        if (_launch?.FromCommandLine == true) return;
        if (_state is State.InWorld or State.Loading) LeaveWorld(reason);
    }

    private void ReturnWithError(string? error)
    {
        _hosted?.Abandon();
        _hosted = null;
        _hostProbe?.Dispose();
        _hostProbe = null;
        _loading.Close();
        _error = error;
        ShowTitle();
        Push(MultiplayerScreen.Create());
    }

    /// <summary>
    /// Leaves the world for the title screen: disconnects, stops a hosted server, frees the
    /// world and resets the static state it left behind (<see cref="WorldStatics"/>). With an
    /// error, the screen the session was started from comes back with it shown.
    /// </summary>
    public void LeaveWorld(string? error)
    {
        if (_state is State.Leaving or State.Title) return;
        _state = State.Leaving;
        Styles.TrialRun.WorldLeft();
        ClearStack();
        _loading.Begin("Back to the menu");
        _loading.Report("Leaving", 1, "");
        _error = error;
        Teardown();
    }

    private async void Teardown()
    {
        // The "Leaving" screen draws first (#807): the frees below hold the main thread, and run in
        // the same frame as the click they left the last world frame frozen on screen, menu gone.
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        string from = _returnTo;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        long removeMs = 0;
        try
        {
            var peer = Multiplayer.MultiplayerPeer;
            if (peer != null && peer is not OfflineMultiplayerPeer) peer.Close();
            Multiplayer.MultiplayerPeer = new OfflineMultiplayerPeer();
            Net.NetLink.Invalidate();
            _hosted?.Stop();
            _hosted = null;

            if (_world != null && IsInstanceValid(_world))
            {
                // removed first so its _ExitTree runs now and the
                // name "World" is free for the next session; a sibling renamed "World2" would break RPC paths
                long before = clock.ElapsedMilliseconds;
                // the tile workers wind down on their own: the engine lives on (ChunkManager.ReleaseWorkers)
                _world.Chunks?.ReleaseWorkers();
                _world.GetParent()?.RemoveChild(_world);
                removeMs = clock.ElapsedMilliseconds - before;
                _world.QueueFree();
            }
            _world = null;
            WorldStatics.Reset();
        }
        catch (Exception e)
        {
            GD.PushError($"[shell] leaving the world failed ({e.Message}); restarting instead");
            HardRestart();
            return;
        }
        // a hosted server saves before it ends, into the user:// the next world reads: the "Leaving" screen stays up meanwhile (#2679)
        if (!HostedServer.Ending.IsCompleted) _loading.Report("Saving your server's world", 1, "");
        while (!HostedServer.Ending.IsCompleted) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print($"[shell] teardown {clock.ElapsedMilliseconds} ms (world out of the tree {removeMs} ms)");
        if (CmdArgs.Has("--leave-restart")) { HardRestart(); return; }

        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (_rejoin is { } again)
        {
            // straight on behind the loading screen, no title in between
            _rejoin = null;
            _state = State.Title;
            GD.Print($"[shell] joining {again.Endpoint} again in world {again.World?.Id ?? WorldChoice.OpenId}");
            Launch(again);
            return;
        }
        if (_pendingGpx is { } track)
        {
            // a .gpx opened with the game mid-session (#1029): its replay, as straight on
            _pendingGpx = null;
            _state = State.Title;
            Launch(new WorldLaunch { Mode = GameMode.GpxReplay, GpxPaths = new[] { track } });
            return;
        }
        _loading.Close();
        ShowTitle();
        // a deliberate leave lands on the title; a failure goes back to where the session was
        // started from, with the reason shown there
        if (_error != null)
        {
            if (from == "solo") Modal.Inform(_menuRoot, "Could not start", TakeError()!);
            else Push(MultiplayerScreen.Create());
        }
        GD.Print("[shell] back at the title");
    }

    /// <summary>The way out if a world cannot be torn down in place: start the game again.</summary>
    private void HardRestart()
    {
        // without Realistic+'s flag: the engine's own arguments, the renderer with them, are not in its list, so the new game restarts onto Forward+ itself
        var args = CmdArgs.All.Where(a => a != "--leave-restart" && a != Styles.RendererRelaunch.Flag).ToArray();
        OS.SetRestartOnExit(true, OS.GetCmdlineArgs().TakeWhile(a => a != "--").Concat(args.Length > 0 ? new[] { "--" }.Concat(args) : Array.Empty<string>()).ToArray());
        GetTree().Quit();
    }

    /// <summary>What the pause menu says the session is.</summary>
    public string SessionLine()
    {
        if (_launch == null) return "";
        return _launch.Mode switch
        {
            GameMode.Explore => "Exploring offline",
            GameMode.GpxReplay => "GPX replay",
            _ => (Hosting ? "Hosting " : "On ") + (_launch.ServerName ?? _launch.Endpoint)
                 + (_world?.Players is int n && n > 0 ? $"  ·  {n} online" : ""),
        };
    }

    private static string Where(WorldLaunch l) => l.Mode switch
    {
        GameMode.Explore => "Explore",
        GameMode.GpxReplay => l.GpxPaths.Count > 1 ? $"GPX race · {l.GpxPaths.Count} tracks" : "GPX replay",
        _ => l.Hosted ? $"Hosting {l.ServerName}" : $"Joining {l.ServerName ?? l.Endpoint}",
    };

    private static string StageText(LoadStage s) => s switch
    {
        LoadStage.ReadingMap => "Reading the map",
        LoadStage.BuildingWorld => "Building the world",
        LoadStage.Connecting => "Connecting",
        LoadStage.SyncingTerrain => "Syncing the terrain",
        LoadStage.WaitingForPlayer => "Waiting for your player",
        LoadStage.PlacingYou => "Finding solid ground",
        LoadStage.BuildingTerrain => "Building the terrain around you",
        LoadStage.DrawingHorizon => "Raising the mountains",
        LoadStage.Ready => "Ready",
        _ => "Something went wrong",
    };

    // ---- screenshots of the menus -------------------------------------------------------------

    /// <summary>"--uishot &lt;png&gt; [seconds]": saves the screen after a few seconds and quits.</summary>
    private static (string Path, double Seconds)? UiShot()
    {
        if (CmdArgs.Value("--uishot") is not { } path) return null;
        double seconds = CmdArgs.Double("--uishot", 2) ?? 0;   // a missing or unreadable delay is 3 s
        return (path, seconds <= 0 ? 3 : seconds);
    }

    private void SaveShot(string path)
    {
        var img = GetViewport().GetTexture().GetImage();
        var err = img.SavePng(path);
        GD.Print($"[uishot] {path}: {err}");
        GetTree().Quit(err == Error.Ok ? 0 : 1);
    }
}
