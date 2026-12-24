using Godot;
using UnitSport.Core;

namespace UnitSport.Ui;

/// <summary>
/// Settings, in tabs: Video, Audio, Gameplay, Vehicles, Controls, Wheel, World, Performance, About. Every
/// control writes straight into <see cref="GameSettings.Current"/> and commits, so the world
/// re-applies itself live and the file is saved — there is no Apply button to forget. LB / RB
/// (or Q / E) change tab. One instance serves the title screen and the in-game pause menu.
/// </summary>
public partial class SettingsScreen : Screen
{
    private readonly List<Button> _tabs = new();
    private readonly List<Control> _pages = new();
    private int _current;

    public static SettingsScreen Create() => new() { Name = "Settings" };

    public override void _Ready()
    {
        var (body, _) = Framed("Settings", "Changes apply at once and are saved", new Vector2(960, 590));

        var tabRow = UiKit.HBox(4);
        body.AddChild(tabRow);
        var group = new ButtonGroup();
        var pages = new Control { SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
        body.AddChild(pages);

        var names = new List<string>();
        void Tab(string name, Action<VBoxContainer> fill)
        {
            names.Add(name);
            var b = new Button { Text = name, ToggleMode = true, ButtonGroup = group, FocusMode = FocusModeEnum.All, CustomMinimumSize = new Vector2(0, 36) };
            // the menu skin's tab (#1135): a slanted tab fills with the accent, a square one is underlined
            b.ThemeTypeVariation = Skins.SkinTheme.Tab;
            int index = _tabs.Count;
            b.Toggled += pressed => { if (pressed) Show(index); };
            tabRow.AddChild(b);
            _tabs.Add(b);

            var (scroll, rows) = UiKit.ScrollPage();
            scroll.SetAnchorsPreset(LayoutPreset.FullRect);
            scroll.Visible = false;
            pages.AddChild(scroll);
            _pages.Add(scroll);
            fill(rows);
        }

        var s = GameSettings.Current;

        Tab("Video", rows =>
        {
            if (!Platform.IsMobile) // a phone's window is the screen (#63)
            {
                UiKit.OptionRow(rows, "Window", new[] { "Windowed", "Borderless fullscreen", "Fullscreen" }, (int)s.WindowMode,
                    i => GameSettings.Current.WindowMode = (WindowMode)i, "F11 or Alt+Enter toggles it anywhere");
                SizeRow(rows, "Window size", WindowSizes(), s.WindowWidth, s.WindowHeight, "Keep current",
                    (w, h) => (GameSettings.Current.WindowWidth, GameSettings.Current.WindowHeight) = (w, h));
            }
            // a standalone headset's window draws no world (#1112): its picture is the VR rows' below
            if (!Platform.IsStandaloneVr)
            {
                ScaleRow(rows, "3D resolution", s.RenderScale, v => GameSettings.Current.RenderScale = v);
                AntiAliasingRow(rows, s.AntiAliasing);
            }
            int[] imag = { 256, 512, 1024 };
            UiKit.OptionRow(rows, "Concert screens", new[] { "Low (256x144)", "Medium (512x288)", "High (1024x576)" },
                Math.Max(0, Array.IndexOf(imag, s.ConcertScreenWidth)), i => GameSettings.Current.ConcertScreenWidth = imag[i],
                "The stadium screens' camera feed; higher is sharper and a little slower");
            UiKit.OptionRow(rows, "Concert screen effects", new[] { "Off", "Gentle", "Full" }, s.ConcertScreenFx,
                i => GameSettings.Current.ConcertScreenFx = i, "Video effects on the stadium screens: kaleidoscope, trails, glitch... Gentle keeps the soft ones");
            CinemaRow(rows, "Cinema video", s.CinemaVideo, q => GameSettings.Current.CinemaVideo = q);
            // Realistic+ needs Forward+ through a relaunch, which a phone cannot do (#63)
            var styles = Styles.StyleKit.MenuStyles.Where(v => Platform.CanSpawnProcesses || !Styles.StyleKit.NeedsForwardPlus(v)).ToArray();
            var styleOption = UiKit.OptionRow(rows, "Visual style", styles.Select(Styles.StyleKit.Label).ToArray(),
                Math.Max(0, Array.IndexOf(styles, s.VisualStyle)),
                i =>
                {
                    Styles.StyleKit.ChooseSetting(styles[i]);
                    if (Styles.StyleKit.NeedsForwardPlus(styles[i]) && !Styles.StyleKit.OnForwardPlus) AskForwardPlus(this, Shell);
                }, "Switches live; how the world looks, never what it does");
            for (int i = 0; i < styles.Length; i++)
                if (Styles.StyleKit.InDevelopment(styles[i]))
                {
                    styleOption.SetItemText(i, $"{Styles.StyleKit.Label(styles[i])} (in development)");
                    styleOption.SetItemDisabled(i, true);
                }
            if (!Platform.IsStandaloneVr) // the headset paces the frames
                UiKit.ToggleRow(rows, "VSync", s.VSync, on => GameSettings.Current.VSync = on);
            UiKit.ToggleRow(rows, "Distance fog", s.Fog, on => GameSettings.Current.Fog = on, "Off by default: the far horizon is the point");
            UiKit.ToggleRow(rows, "Sun rays", s.SunRays, on => GameSettings.Current.SunRays = on, "Light shafts when the sun is low behind ridges, trees and buildings");
            UiKit.SliderRow(rows, "Grass thickness", 0, 1, 0.1, s.GrassDensity, v => GameSettings.Current.GrassDensity = v,
                v => v <= 0 ? "off" : $"{v * 100:F0} %", "Realistic styles: grass blades, flowers and stones near you");
            UiKit.SliderRow(rows, "Grass distance", GameSettings.MinGrassReachM, GameSettings.MaxGrassReachM, 5, s.GrassReachM,
                v => GameSettings.Current.GrassReachM = (int)v, v => $"{v:F0} m");
            UiKit.ToggleRow(rows, "Speed lines", s.SpeedLines, on => GameSettings.Current.SpeedLines = on, "Streaks at the screen edge at speed");
            SkinRows(rows);
            if (Platform.CanSpawnProcesses) RealisticRows(rows);
            // VR is a relaunch with OpenXR (#63); a standalone headset is always in it (#1112)
            if (Platform.CanSpawnProcesses || Platform.IsStandaloneVr)
            {
                rows.AddChild(UiKit.Spacer(6));
                rows.AddChild(UiKit.Section("Virtual reality"));
                VrRow(rows);
            }
        });

        Tab("Audio", rows =>
        {
            UiKit.SliderRow(rows, "Master volume", 0, 1, 0.05, s.MasterVolume,
                v => GameSettings.Current.MasterVolume = (float)v, Percent);
            UiKit.SliderRow(rows, "Sound effects", 0, 1, 0.05, s.SfxVolume,
                v => GameSettings.Current.SfxVolume = (float)v, Percent);
            UiKit.SliderRow(rows, "Ambience", 0, 1, 0.05, s.AmbienceVolume,
                v => GameSettings.Current.AmbienceVolume = (float)v, Percent);
            UiKit.SliderRow(rows, "Music", 0, 1, 0.05, s.MusicVolume,
                v => GameSettings.Current.MusicVolume = (float)v, Percent);
            UiKit.OptionRow(rows, "Engine voice", new[] { "Realistic", "PS1 SPU", "NES 2A03", "C64 SID", "Genesis FM" }, (int)s.EngineVoice,
                i => GameSettings.Current.EngineVoice = (UnitSport.Audio.EngineVoice)i, "Which sound chip the engines are rendered as");
            UiKit.ToggleRow(rows, "Variometer", s.Variometer, on => GameSettings.Current.Variometer = on,
                "On a paraglider, parachute, wingsuit or pigeon: a beep that rises with the climb, a low tone in sink");
            UiKit.ToggleRow(rows, "Sound occlusion", s.SoundOcclusion, on => GameSettings.Current.SoundOcclusion = on,
                "Music muffled behind walls, traced with rays; off saves CPU in busy towns");
        });

        Tab("Gameplay", rows =>
        {
            UiKit.OptionRow(rows, "Movement", new[] { "Game (arcade)", "Simulation (real physics)" }, (int)s.RideProfile,
                i => GameSettings.Current.RideProfile = (RideProfile)i);
            UiKit.SliderRow(rows, "Rider weight", 40, 160, 1, s.RiderMass, v => GameSettings.Current.RiderMass = (float)v,
                v => $"{v:F0} kg", $"You in your kit; the Simulation road bike adds its own {Player.BicycleCatalog.Default.Mass:F1} kg");
            UiKit.SliderRow(rows, "Threshold power", 100, 450, 5, s.RiderCriticalPower, v => GameSettings.Current.RiderCriticalPower = (float)v,
                v => $"{v:F0} W", "What you hold for an hour (your FTP / 0.95); above it a Simulation sprint drains your reserve");
            UiKit.ToggleRow(rows, "Third-person view", s.ThirdPerson, on => GameSettings.Current.ThirdPerson = on,
                "Over the shoulder on foot, chase view mounted (V in game)");
            UiKit.ToggleRow(rows, "Emote window", s.FaceMirror, on => GameSettings.Current.FaceMirror = on,
                "In first person, a small window shows you while you make a face, emote or dance");
            UiKit.OptionRow(rows, "Hotbar", new[] { "Always", "Fade out", "Hidden" }, (int)s.Hotbar,
                i => GameSettings.Current.Hotbar = (HotbarMode)i,
                "Fade shows it a few seconds after a change; the item in hand stays in the bottom-right corner. Touch keeps it always");
            UiKit.ToggleRow(rows, "Auto holster", s.AutoHolster, on => GameSettings.Current.AutoHolster = on,
                "The item in hand is put away after 8 seconds of not using it (the key beside M holsters or draws it)");
            UiKit.OptionRow(rows, "Sight drift", new[] { "Light", "Off" }, s.SightDrift ? 0 : 1, i => GameSettings.Current.SightDrift = i == 0,
                "At a shooting range a gun new to you is out of adjustment and its sights shift a little with time; click them centred. Off: every gun always shoots centred and the sight keys do nothing; your clicks are kept for when you turn it on again");
            UiKit.ToggleRow(rows, "Speech bubbles", s.ChatBubbles, on => GameSettings.Current.ChatBubbles = on,
                "What players near you say in the chat, in a comic bubble over their head");
            // the chat itself: readable at any distance, and a place to get a nuisance out of the way
            rows.AddChild(UiKit.Spacer(6));
            rows.AddChild(UiKit.Section("Chat"));
            UiKit.SliderRow(rows, "Chat text size", 0.8, 1.6, 0.05, s.ChatFontScale,
                v => GameSettings.Current.ChatFontScale = (float)v,
                v => $"{v * 100:F0}%", "New lines only; the panel grows with them");
            UiKit.SliderRow(rows, "Chat background", 0.2, 1, 0.05, s.ChatOpacity,
                v => GameSettings.Current.ChatOpacity = (float)v, Percent,
                "How much of the world shows through the open chat panel");
            UiKit.ToggleRow(rows, "Chat timestamps", s.ChatTimestamps, on => GameSettings.Current.ChatTimestamps = on,
                "A dim time before each scrollback line");
            UiKit.ToggleRow(rows, "Show joins and leaves", s.ChatShowJoins, on => GameSettings.Current.ChatShowJoins = on,
                "Off keeps the conversation and the world's news, without the player ticker");
            UiKit.ToggleRow(rows, "Highlight @mentions", s.ChatMentions, on => GameSettings.Current.ChatMentions = on,
                "Paint your name amber wherever someone writes @you");
            var ignored = UiKit.ActionRow(rows, "Ignored players", s.ChatIgnore.Count == 0 ? "None" : $"Clear {s.ChatIgnore.Count}",
                () =>
                {
                    GameSettings.Current.ChatIgnore.Clear();
                    GameSettings.Current.Commit();
                }, "Ignored with /ignore <player>; this clears the list");
            ignored.Disabled = s.ChatIgnore.Count == 0;
            UiKit.SliderRow(rows, "Camera shake", 0, 1, 0.05, s.ScreenShake,
                v => GameSettings.Current.ScreenShake = (float)v, Percent);
            UiKit.ToggleRow(rows, "Impact frames", s.ImpactFrames, on => GameSettings.Current.ImpactFrames = on,
                "A brief flash and speed lines when a sword finisher or a full charge lands; turn off if flashes bother you (never shown in VR)");
            UiKit.OptionRow(rows, "Snowboard stance", new[] { "Regular (left foot forward)", "Goofy (right foot forward)" }, s.Goofy ? 1 : 0,
                i => GameSettings.Current.Goofy = i == 1, "Which foot leads on the board; riding switch swaps them for a while");
            UiKit.ToggleRow(rows, "Pigeon flies tail first", s.TailFirstPigeon, on => GameSettings.Current.TailFirstPigeon = on,
                "The backwards bird of old, kept as an option; drawing only, every pigeon on your screen");
            UiKit.SliderRow(rows, "Replay buffer", 0, 15, 1, s.ReplayMinutes, v => GameSettings.Current.ReplayMinutes = (int)v,
                v => v <= 0 ? "off" : $"{v:F0} min", "The last minutes of everyone in view, for the movie studio (F5 or Pause > Save clip)");
            UiKit.ToggleRow(rows, "Find servers on your network", s.LanDiscovery, on => GameSettings.Current.LanDiscovery = on,
                "Lists LAN servers on the Multiplayer screen");
            // the adventure's navigation (#1226)
            rows.AddChild(UiKit.Spacer(6));
            rows.AddChild(UiKit.Section("Adventure"));
            UiKit.ToggleRow(rows, "Compass", s.AdventureCompass, on => GameSettings.Current.AdventureCompass = on,
                "The strip at the top while exploring: north, what you track, your party, pins, places nearby");
            UiKit.OptionRow(rows, "Guiding wind", new[] { "On demand", "Always", "Arrow only", "Off" }, Math.Clamp(s.GuideWind, 0, 3),
                i => GameSettings.Current.GuideWind = i, InputHints.Format("A gust toward what you track: {guide}, or always while tracking"));
            UiKit.ToggleRow(rows, "High-contrast guide", s.GuideHighContrast, on => GameSettings.Current.GuideHighContrast = on,
                "An amber arrow on the ground instead of leaves");
            UiKit.OptionRow(rows, "Travel (your own world)", new[] { "Free: jump anywhere", "Network: the stations you reached" }, s.AdventureTravelNetwork ? 1 : 0,
                i => GameSettings.Current.AdventureTravelNetwork = i == 1, "Network: travel from a station sign to the points you unlocked, for the fare; the GA card travels from anywhere");
            // playing together (#1266)
            UiKit.ToggleRow(rows, "Together chip", s.TogetherChip, on => GameSettings.Current.TogetherChip = on,
                "Shows how many party friends are near (their bonus) beside the stamina ring");
            UiKit.ToggleRow(rows, "Fondue stirring guide", s.StirGuide, on => GameSettings.Current.StirGuide = on,
                "The faint figure-eight behind your trace while you stir a shared pot");
            UiKit.ToggleRow(rows, "Crevasses", s.Crevasses, on => GameSettings.Current.Crevasses = on,
                "Hidden crevasses on glaciers: a snow bridge may give way and drop you into the ice; roped to a friend, they hold you. A server's --crevasses off wins");
            // alcohol (#1271)
            rows.AddChild(UiKit.Spacer(6));
            rows.AddChild(UiKit.Section("Alcohol"));
            UiKit.OptionRow(rows, "Alcohol (your own world)", new[] { "Off: drinks carry no alcohol", "Mild: half the effects, no passing out", "Real: builds up and wears off" }, Math.Clamp(s.AlcoholMode, 0, 2),
                i => GameSettings.Current.AlcoholMode = i, "On a server, the server decides (--alcohol)");
            UiKit.ToggleRow(rows, "Alcohol view effects", s.AlcoholViewEffects, on => GameSettings.Current.AlcoholViewEffects = on,
                "The camera's sway and the blurred edges while drunk; off keeps the input lag. VR never sways, it narrows the view instead");
            // the first-run tutorial (#517): now if a world is up (it shows when the menus close), else in the next one
            Button replay = null!;
            replay = UiKit.ActionRow(rows, "Tutorial", "Play again", () =>
            {
                GameSettings.Current.TutorialDone = false;
                GameSettings.SaveOnly(nameof(GameSettings.TutorialDone), false);
                // and each ride's mini tutorial again
                GameSettings.Current.VehicleIntrosSeen.Clear();
                GameSettings.SaveOnly(nameof(GameSettings.VehicleIntrosSeen), new System.Text.Json.Nodes.JsonArray());
                if (Shell.InWorld) Shell.World?.StartTutorial();
                replay.Text = Shell.InWorld ? "Playing" : "In the next world";
                replay.Disabled = true;
            }, "Look, walk, travel, the map and the fly camera, then each ride's controls the first time");
            if (Tutorial.Current != null) { replay.Text = "Playing"; replay.Disabled = true; }
            // the first-run welcome (#1131): name, figure and account, again
            UiKit.ActionRow(rows, "Welcome", "Show again", () => Shell.Push(WelcomeScreen.Create()),
                "The first-launch pages: your name, your figure, your account");
        });


        Tab("Vehicles", rows =>
        {
            rows.AddChild(UiKit.Section("Wear"));
            UiKit.ToggleRow(rows, "Tyre wear (cars)", s.TyreWear, on => GameSettings.Current.TyreWear = on);
            UiKit.ToggleRow(rows, "Brake wear and fade (cars)", s.BrakeWear, on => GameSettings.Current.BrakeWear = on);
            UiKit.OptionRow(rows, "Truck gearbox", new[] { "Automatic", "Sequential", "Sequential + clutch", "H-pattern + splitter", "H-pattern (auto splitter)" },
                (int)s.HeavyGearbox, i => GameSettings.Current.HeavyGearbox = (Player.HeavyShift)i);
            UiKit.OptionRow(rows, "Car gearbox", new[] { "Automatic", "Sequential", "Manual (clutch)" },
                (int)s.CarGearbox, i => GameSettings.Current.CarGearbox = (Player.CarGearbox)i,
                "Sequential: shift up and down yourself, the clutch is automatic. Manual: the gates (1-6, R, N or a wheel's H-shifter) "
                + "and the clutch pedal; it grinds without the clutch and stalls when the clutch is dropped. "
                + "In either, the pad's shoulders shift instead of the trick and the boost");
            UiKit.OptionRow(rows, "Airliner handling", new[] { "Arcade", "Light sim" }, (int)s.Airliner,
                i => GameSettings.Current.Airliner = (Player.AirlinerHandling)i,
                "Arcade: protected, wings level on their own, ready to taxi. Light sim: engine start, autopilot, trim, fuel");
            UiKit.ToggleRow(rows, "Get in buses and ships from outside", s.BoardWalkableFromOutside, on => GameSettings.Current.BoardWalkableFromOutside = on,
                "On: E beside a bus, a coach or the steamer puts you at its wheel. Off: walk aboard and take the wheel inside");
            rows.AddChild(UiKit.Spacer(6));
            rows.AddChild(UiKit.Section("Cockpit"));
            UiKit.ToggleRow(rows, "Show your own body", s.CockpitBody, on => GameSettings.Current.CockpitBody = on, "V cycles it too");
            UiKit.ToggleRow(rows, "Working mirrors", s.CockpitMirrors, on => GameSettings.Current.CockpitMirrors = on);
            UiKit.ToggleRow(rows, "Speed and gear on the HUD too", s.CockpitHud, on => GameSettings.Current.CockpitHud = on);
            UiKit.ToggleRow(rows, "Head moves with g-forces", s.CockpitHeadMotion, on => GameSettings.Current.CockpitHeadMotion = on);
            UiKit.SliderRow(rows, "Field of view", 50, 100, 1, s.CockpitFov,
                v => GameSettings.Current.CockpitFov = (float)v, v => $"{v:F0}°");
            UiKit.SliderRow(rows, "Seat height", -0.1, 0.1, 0.01, s.SeatHeight,
                v => GameSettings.Current.SeatHeight = (float)v, v => $"{v * 100:+0;-0;0} cm");
            UiKit.SliderRow(rows, "Seat forward", -0.15, 0.15, 0.01, s.SeatForward,
                v => GameSettings.Current.SeatForward = (float)v, v => $"{v * 100:+0;-0;0} cm");
        });

        Tab("Controls", rows =>
        {
            UiKit.SliderRow(rows, "Stick look speed", 0.2, 3, 0.1, s.StickSensitivity,
                v => GameSettings.Current.StickSensitivity = (float)v, v => $"{v:F1}x");
            if (Platform.IsMobile)
            {
                // the on-screen controls (#1043)
                UiKit.SliderRow(rows, "Touch look speed", 0.3, 4, 0.1, s.TouchLookSpeed,
                    v => GameSettings.Current.TouchLookSpeed = (float)v, v => $"{v:F1}x");
                UiKit.SliderRow(rows, "Button size", 0.75, TouchLayout.MaxScale, 0.05, s.TouchScale,
                    v => GameSettings.Current.TouchScale = (float)v, v => $"{v * 100:F0} %");
                UiKit.SliderRow(rows, "Button opacity", 0.2, 1, 0.05, s.TouchOpacity,
                    v => GameSettings.Current.TouchOpacity = (float)v, v => $"{v * 100:F0} %");
                UiKit.ToggleRow(rows, "Left-handed", s.TouchLeftHanded, on => GameSettings.Current.TouchLeftHanded = on,
                    "The stick on the right, the buttons on the left");
                UiKit.ToggleRow(rows, "Run by pushing the stick past its ring", s.TouchRunPastRing,
                    on => GameSettings.Current.TouchRunPastRing = on, "Off: a Run button");
                UiKit.ToggleRow(rows, "Use items by tapping the world", s.TouchTapToUse,
                    on => GameSettings.Current.TouchTapToUse = on, "A short tap uses the item in hand; no Use button");
                UiKit.ActionRow(rows, "Touch layout", "Edit", () => TouchLayoutScreen.Open(this),
                    "Move, resize or hide each control, mode by mode (also More › Edit layout in game)");
            }
            UiKit.SliderRow(rows, "Stick deadzone", 0.05, 0.5, 0.01, s.StickDeadzone,
                v => GameSettings.Current.StickDeadzone = (float)v, v => $"{v * 100:F0} %");
            UiKit.ToggleRow(rows, "Invert look Y", s.InvertY, on => GameSettings.Current.InvertY = on);
            UiKit.ToggleRow(rows, "Level flight", s.LevelFlight, on => GameSettings.Current.LevelFlight = on,
                "Free fly moves flat, Space and Shift for height; off, forward follows the look");
            UiKit.ToggleRow(rows, "Creative flight through walls", s.CreativeNoclip, on => GameSettings.Current.CreativeNoclip = on,
                "Fly through the ground, walls and roofs in creative mode");
            UiKit.ToggleRow(rows, "Controller vibration", s.Vibration, on => GameSettings.Current.Vibration = on);
            UiKit.ActionRow(rows, "Every key and button", "Show controls", () => Shell.ShowControls(),
                InputHints.Format("As bound on your keyboard and pad ({help})"));
        });

        // a steering wheel and its pedals (#68): its own tab, it is a page of bindings
        if (!Platform.IsMobile) // SDL, desktop only (#63)
            Tab("Wheel", rows => rows.AddChild(new WheelPanel { Name = "WheelPanel" }));

        Tab("World", rows =>
        {
            rows.AddChild(UiKit.Section("Time and traffic"));
            UiKit.SliderRow(rows, "Start time", 0, 23.5, 0.5, s.StartHour,
                v => GameSettings.Current.StartHour = (float)v, Clock);
            UiKit.SliderRow(rows, "Day length", 0, 120, 1, s.DayLengthMinutes,
                v => GameSettings.Current.DayLengthMinutes = (float)v,
                v => v <= 0 ? "stopped" : $"{v:F0} min / day");
            // online the server's world clock decides (#452); a server hosted from here starts from these
            rows.AddChild(UiKit.Text("Solo, and a server you host. On someone else's server, its clock decides.",
                UiTheme.FontTiny, UiTheme.TextDim, wrap: true));
            UiKit.OptionRow(rows, "Airport flights", ["Real time", "Game time"], (int)s.FlightClock,
                i => GameSettings.Current.FlightClock = (Airports.Flights.FlightClockMode)i, "Flights of this moment in the real world, or of the game's time of day");
            UiKit.SliderRow(rows, "Traffic", 0, 150, 5, s.TrafficCars,
                v => GameSettings.Current.TrafficCars = (int)v, v => v <= 0 ? "off" : $"{v:F0} cars");
            UiKit.ToggleRow(rows, "Trains", s.Trains, on => GameSettings.Current.Trains = on);
            TrafficModeRows(rows, s);
            UiKit.ToggleRow(rows, "Generated terrain", s.GeneratedFill, on => GameSettings.Current.GeneratedFill = on,
                "Fills ground with no survey data, blended into the real tiles");
            rows.AddChild(UiKit.Spacer(6));
            rows.AddChild(UiKit.Section("Occasions"));
            OccasionRows(rows);
        });

        Tab("Performance", rows =>
        {
            if (Platform.IsMobile)
            {
                var phone = UiKit.Button("Use phone defaults");
                phone.Pressed += () =>
                {
                    GameSettings.Current.UsePhoneDefaults();
                    GameSettings.Current.Commit();
                    Shell.Back();               // reopened, so the rows show the new values
                    Shell.Push(Create());
                };
                rows.AddChild(phone);
            }
            UiKit.SliderRow(rows, "Render distance", GameSettings.MinRingsHere, GameSettings.MaxRings, 1,
                s.RenderDistanceRings, v => GameSettings.Current.RenderDistanceRings = (int)v, RingsText);
            // Very low on every device since #1216 (a standalone headset's, #1112): first, as in the VR row
            DetailPreset[] details = { DetailPreset.VeryLow, DetailPreset.Low, DetailPreset.Medium, DetailPreset.High };
            UiKit.OptionRow(rows, "Detail", new[] { "Very low", "Low", "Medium", "High" },
                Math.Max(0, Array.IndexOf(details, s.Detail)), i => GameSettings.Current.Detail = details[i],
                "Lower: far buildings become boxes and road markings stop nearer, fewer shadow cascades. "
                + "Very low also takes lighter shaders, sparse far trees and a coarse horizon");
            UiKit.SliderRow(rows, "Horizon", 0, GameSettings.MaxHorizonKm, 5, s.HorizonKm,
                v => GameSettings.Current.HorizonKm = (int)v, v => v <= 0 ? "off" : $"{v:F0} km");
            UiKit.SliderRow(rows, "Parallel tile builds", 0, GameSettings.MaxBuildsCap, 1, s.MaxConcurrentBuilds,
                v => GameSettings.Current.MaxConcurrentBuilds = (int)v,
                v => v <= 0 ? "auto" : $"{v:F0}", $"Auto is {System.Environment.ProcessorCount} with local terrain, 6 streaming");
            UiKit.SliderRow(rows, "Mesh commit budget", 1, 16, 1, s.CommitBudgetMs,
                v => GameSettings.Current.CommitBudgetMs = v, v => $"{v:F0} ms / frame");
            UiKit.OptionRow(rows, "Performance overlay (F3)", new[] { "Off", "FPS", "Detailed" }, (int)s.PerfOverlay,
                i => GameSettings.Current.PerfOverlay = (PerfOverlayMode)i);
            UiKit.ActionRow(rows, "Performance logs", "Open folder", PerfRecorder.OpenLogsFolder, "F4 records a session");
        });

        Tab("Data", DataRows);
        Tab("About", LicenseRows);
        _about = _tabs.Count - 1;

        Show(StartTab(names));
    }

    /// <summary>
    /// The densities of the traffic modes beyond cars and trains (#1060): a row each once its mode has landed
    /// (<see cref="World.Traffic.WalkersReady"/>, <see cref="World.Traffic.RidersReady"/>, <see cref="World.Traffic.TramsReady"/>,
    /// each in its mode's own file), here and on the solo screen.
    /// </summary>
    public static void TrafficModeRows(Container rows, GameSettings s)
    {
        if (World.Traffic.WalkersReady)
            UiKit.SliderRow(rows, "Pedestrians", 0, 300, 10, s.TrafficWalkers,
                v => GameSettings.Current.TrafficWalkers = (int)v, v => v <= 0 ? "off" : $"{v:F0}");
        if (World.Traffic.RidersReady)
            UiKit.SliderRow(rows, "Bikes", 0, 150, 5, s.TrafficRiders,
                v => GameSettings.Current.TrafficRiders = (int)v, v => v <= 0 ? "off" : $"{v:F0}");
        if (World.Traffic.TramsReady)
            UiKit.SliderRow(rows, "Trams", 0, 20, 1, s.Trams,
                v => GameSettings.Current.Trams = (int)v, v => v <= 0 ? "off" : $"{v:F0}");
    }

    /// <summary>"--settings wheel" opens on that tab, for screenshotting it.</summary>
    private static int StartTab(List<string> names)
    {
        return CmdArgs.Value("--settings") is { } tab
            ? Math.Max(0, names.FindIndex(n => n.Equals(tab, StringComparison.OrdinalIgnoreCase)))
            : 0;
    }

    private int _about;

    /// <summary>
    /// Copies the log Godot writes (<c>debug/file_logging</c>, on for every platform since #1040) to a
    /// file the player picks. The system dialog: on Android the document picker, which hands back a
    /// <c>content://</c> URI that <c>Godot.FileAccess</c> writes, with no permission.
    /// </summary>
    private void SaveLog()
    {
        string log = ProjectSettings.GetSetting("debug/file_logging/log_path", "user://logs/godot.log").AsString();
        string stamp = Time.GetDatetimeStringFromSystem(false, true).Replace(":", "").Replace(" ", "-");
        var dialog = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.SaveFile,
            Access = FileDialog.AccessEnum.Filesystem,
            Title = "Save log file",
            CurrentFile = $"unitsport-log-{stamp}.txt",
            UseNativeDialog = true,
            Size = new Vector2I(860, 580),
        };
        dialog.AddFilter("*.txt", "Text");
        dialog.FileSelected += path =>
        {
            byte[] bytes = Godot.FileAccess.GetFileAsBytes(log);
            using (var file = bytes.Length > 0 ? Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Write) : null)
            {
                if (file == null)
                    Modal.Inform(this, "Log not saved", bytes.Length == 0
                        ? $"There is no log at {log} yet."
                        : $"Could not write the file ({Godot.FileAccess.GetOpenError()}).");
                else
                {
                    file.StoreBuffer(bytes);
                    Modal.Inform(this, "Log saved", $"{bytes.Length / 1024} KB of log written.");
                }
            }
            dialog.QueueFree();
        };
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCentered();
    }

    /// <summary>The About tab, the licenses and data sources (<c>--licenses</c>, for screenshotting it).</summary>
    public void ShowLicenses() => Show(_about);

    /// <summary>
    /// Licenses and data sources: every entry of <see cref="Licenses.All"/> (what the game is built
    /// from and credits, the OpenStreetMap overlay's ODbL among them), then what Godot itself
    /// requires, its licence text and the components built into it.
    /// </summary>
    private void LicenseRows(VBoxContainer rows)
    {
        // the game's log, for a bug report from a phone (#1040): wherever the system picker points
        rows.AddChild(UiKit.Section("Diagnostics"));
        rows.AddChild(UiKit.Text("Save the game's log to send with a bug report: Downloads, Drive, wherever.",
            UiTheme.FontSmall, UiTheme.TextDim, wrap: true));
        var save = UiKit.Button("Save log file…");
        save.Pressed += SaveLog;
        rows.AddChild(save);

        foreach (var e in Licenses.All)
        {
            rows.AddChild(UiKit.Section(e.Name));
            rows.AddChild(UiKit.Text(e.Attribution, UiTheme.FontSmall, wrap: true));
            rows.AddChild(UiKit.Text($"{e.UsedFor}. Licence: {e.Licence}.", UiTheme.FontTiny, UiTheme.TextDim, wrap: true));
            // LinkButton only takes focus for screen readers by default; the pad needs it too
            var link = new LinkButton { Text = e.Url, Uri = e.Url, Underline = LinkButton.UnderlineMode.OnHover, FocusMode = FocusModeEnum.All };
            link.AddThemeFontSizeOverride("font_size", UiTheme.FontTiny);
            rows.AddChild(link);
        }

        rows.AddChild(UiKit.Section("Godot Engine licence text"));
        rows.AddChild(UiKit.Text(Engine.GetLicenseText(), UiTheme.FontTiny, UiTheme.TextDim, wrap: true));
        rows.AddChild(UiKit.Section("Third-party components in Godot Engine"));
        var parts = new List<string>();
        foreach (var info in Engine.GetCopyrightInfo())
        {
            var licences = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var part in info["parts"].AsGodotArray<Godot.Collections.Dictionary>())
                licences.Add(part["license"].AsString());
            parts.Add($"{info["name"].AsString()} ({string.Join(", ", licences)})");
        }
        rows.AddChild(UiKit.Text(string.Join("; ", parts), UiTheme.FontTiny, UiTheme.TextDim, wrap: true));
        rows.AddChild(UiKit.Text("Full texts: " + string.Join(", ", Engine.GetLicenseInfo().Keys.Select(k => k.AsString())),
            UiTheme.FontTiny, UiTheme.TextDim, wrap: true));
    }

    /// <summary>
    /// One row per occasion. "Off" hides its look (a server can lock it on); loot and the hunt
    /// follow the server whatever this says.
    /// </summary>
    internal static void OccasionRows(Container rows)
    {
        var s = GameSettings.Current;
        var occasions = (IEnumerable<Occasions.OccasionEntry>?)Occasions.OccasionManager.Instance?.Known
            ?? Occasions.OccasionConfig.Load();
        foreach (var entry in occasions)
        {
            string id = entry.Id;
            var current = s.OccasionPreferences.TryGetValue(id, out var p) ? p : Occasions.OccasionPreference.Auto;
            UiKit.OptionRow(rows, Occasions.OccasionRegistry.Get(id).Title,
                new[] { "Auto (calendar)", "Off", "Always" }, (int)current,
                i => GameSettings.Current.OccasionPreferences[id] = (Occasions.OccasionPreference)i);
        }
    }

    private void Show(int index)
    {
        _current = index;
        for (int i = 0; i < _pages.Count; i++) _pages[i].Visible = i == index;
        if (!_tabs[index].ButtonPressed) _tabs[index].SetPressedNoSignal(true);
    }

    public override void OnShown() => _tabs[_current].CallDeferred(Control.MethodName.GrabFocus);

    /// <summary>LB / RB and Q / E step through the tabs.</summary>
    public override void _UnhandledInput(InputEvent e)
    {
        if (!IsVisibleInTree() || !e.IsPressed() || e.IsEcho() || Modal.Current != null) return;
        int step = e switch
        {
            InputEventJoypadButton { ButtonIndex: JoyButton.LeftShoulder } => -1,
            InputEventJoypadButton { ButtonIndex: JoyButton.RightShoulder } => 1,
            InputEventKey { PhysicalKeycode: Key.Q } when GetViewport().GuiGetFocusOwner() is not LineEdit => -1,
            InputEventKey { PhysicalKeycode: Key.E } when GetViewport().GuiGetFocusOwner() is not LineEdit => 1,
            _ => 0,
        };
        if (step == 0) return;
        int next = (_current + step + _tabs.Count) % _tabs.Count;
        Show(next);
        _tabs[next].GrabFocus();
        GetViewport().SetInputAsHandled();
    }

    /// <summary>VR mode (#186): saved, and applied by starting the game again.</summary>
    /// <summary>
    /// The menus' look (#1135): Auto or a skin, Auto's day and night skins, Reduce motion. Every skin file found is
    /// listed; the next page takes the change (pages are built on every push).
    /// </summary>
    private static void SkinRows(VBoxContainer rows)
    {
        var s = GameSettings.Current;
        var skins = Skins.MenuSkin.All.Values.ToList();
        string[] names = skins.Select(k => k.Name).ToArray();
        int Index(string id) => Math.Max(0, skins.FindIndex(k => k.Id == id));
        rows.AddChild(UiKit.Spacer(6));
        rows.AddChild(UiKit.Section("Menus"));
        var look = new[] { "Auto: day and night" }.Concat(names).ToArray();
        int at = s.MenuSkin == Skins.SkinRules.Auto ? 0 : Index(s.MenuSkin) + 1;
        var day = UiKit.OptionRow(rows, "By day", names, Index(s.MenuSkinDay), i => GameSettings.Current.MenuSkinDay = skins[i].Id,
            "Auto's skin from 07:00 to 19:00 (the world's time in a world)");
        var night = UiKit.OptionRow(rows, "By night", names, Index(s.MenuSkinNight), i => GameSettings.Current.MenuSkinNight = skins[i].Id);
        var lookRow = UiKit.OptionRow(rows, "Menu look", look, at, i =>
        {
            GameSettings.Current.MenuSkin = i == 0 ? Skins.SkinRules.Auto : skins[i - 1].Id;
            day.Disabled = night.Disabled = i != 0;
        }, "A skin is a file in assets/skins (or user://skins): the next page shows a change");
        // the look first, its day and night under it
        lookRow.GetParent().GetParent().MoveChild(lookRow.GetParent(), day.GetParent().GetIndex());
        day.Disabled = night.Disabled = at != 0;
        UiKit.ToggleRow(rows, "Reduce motion", s.ReduceMotion, on => GameSettings.Current.ReduceMotion = on,
            "No tilts, pops or moving backgrounds in the menus");
    }

    private void VrRow(Container rows)
    {
        // a standalone headset (#1112) has no flat mode to go back to and no monitor
        if (!Platform.IsStandaloneVr)
        {
            CheckButton toggle = null!;
            toggle = UiKit.ToggleRow(rows, "VR mode", XR.XrSession.Active, on =>
            {
                if (on == XR.XrSession.Active) return;
                AskVr(this, Shell, on, () => toggle.SetPressedNoSignal(!on));
            }, "Meta Quest over Link (OpenXR). Changing it restarts the game");
            UiKit.OptionRow(rows, "Monitor view in VR", Enum.GetValues<XR.MonitorView>().Select(XR.XrMonitor.Label).ToArray(),
                (int)GameSettings.Current.VrMonitor, i => GameSettings.Current.VrMonitor = (XR.MonitorView)i,
                "What the computer screen shows while you play in the headset (F8 cycles it)");
        }
        // the headset's picture (#244, docs/notes/xr/air-link.md)
        int[] samples = { 0, 2, 4, 8 };
        UiKit.OptionRow(rows, "VR anti-aliasing", new[] { "Off", "MSAA 2x", "MSAA 4x", "MSAA 8x" },
            Math.Max(0, Array.IndexOf(samples, GameSettings.Current.VrMsaa)), i => GameSettings.Current.VrMsaa = samples[i],
            "Steady edges stream cleanly over Air Link");
        if (Platform.IsStandaloneVr)
        {
            // dynamic resolution (#1112): the 3D scaling below would cost a standalone headset its single pass
            float[] floors = { 0.5f, 0.6f, 0.7f, 0.75f, 0.8f, 0.9f, 1f };
            int floor = Array.FindIndex(floors, v => Math.Abs(v - GameSettings.Current.VrResolutionFloor) < 0.001f);
            UiKit.OptionRow(rows, "VR minimum resolution", floors.Select(v => v >= 1f ? "Full (no dynamic)" : $"{v * 100:F0} %").ToArray(),
                floor < 0 ? 3 : floor, i => GameSettings.Current.VrResolutionFloor = floors[i],
                "The picture shrinks toward this when the frame runs late, and grows back when it can");
        }
        else
        {
            float[] scales = { 0.5f, 0.625f, 0.75f, 0.875f, 1f, 1.25f, 1.5f };
            int scale = Array.FindIndex(scales, v => Math.Abs(v - GameSettings.Current.VrRenderScale) < 0.001f);
            UiKit.OptionRow(rows, "VR resolution", scales.Select(v => $"{v * 100:F0} %").ToArray(), scale < 0 ? 4 : scale,
                i => GameSettings.Current.VrRenderScale = scales[i], "Of the eye size the headset asks for. Lower it if the picture stutters");
        }
        UiKit.ToggleRow(rows, "VR foveated rendering", GameSettings.Current.VrFoveation, on => GameSettings.Current.VrFoveation = on,
            "Coarser shading towards the edge of each eye (GPUs with variable rate shading)");
        // frame pacing and triangles (#1036, docs/notes/xr/air-link.md)
        int[] rates = GameSettings.VrRefreshRates;
        UiKit.OptionRow(rows, "VR refresh rate", rates.Select(hz => $"{hz} Hz").ToArray(),
            Math.Max(0, Array.IndexOf(rates, GameSettings.Current.VrRefreshHz)), i => GameSettings.Current.VrRefreshHz = rates[i],
            Platform.IsStandaloneVr ? "72 Hz is what a Quest 2 holds; 60 flickers a little but buys time"
                : "72 Hz holds steady over Air Link; higher only if the frame keeps up");
        DetailPreset[] vrDetails = { DetailPreset.VeryLow, DetailPreset.Low, DetailPreset.Medium, DetailPreset.High };
        UiKit.OptionRow(rows, "VR terrain detail", new[] { "Very low", "Low", "Medium", "High" },
            Math.Max(0, Array.IndexOf(vrDetails, GameSettings.Current.VrDetail)), i => GameSettings.Current.VrDetail = vrDetails[i],
            "The headset's own Detail. Low draws a third of Medium's triangles, Very low a quarter of Low's");
        CinemaRow(rows, "VR cinema video", GameSettings.Current.VrCinemaVideo, q => GameSettings.Current.VrCinemaVideo = q);
        UiKit.ToggleRow(rows, "VR sharp cinema screen", GameSettings.Current.VrCinemaLayer, on => GameSettings.Current.VrCinemaLayer = on,
            "The film on a layer of its own, drawn at the headset's full resolution (2D films)");
        // comfort (#439, docs/notes/xr/rig.md)
        int[] snaps = { 0, 15, 30, 45 };
        UiKit.OptionRow(rows, "VR turning", new[] { "Smooth", "Snap 15°", "Snap 30°", "Snap 45°" },
            Math.Max(0, Array.IndexOf(snaps, GameSettings.Current.VrSnapDegrees)), i => GameSettings.Current.VrSnapDegrees = snaps[i],
            "The right stick on foot. Snapping is easier on the stomach");
        UiKit.OptionRow(rows, "VR walking", new[] { "Stick", "Teleport" }, GameSettings.Current.VrTeleport ? 1 : 0,
            i => GameSettings.Current.VrTeleport = i == 1, "Teleport: push the stick forward, aim the arc, let go. No faster than walking");
        float[] vignettes = { 0f, 0.5f, 1f };
        int vig = Array.FindIndex(vignettes, v => Math.Abs(v - GameSettings.Current.VrVignette) < 0.01f);
        UiKit.OptionRow(rows, "VR comfort vignette", new[] { "Off", "Light", "Full" }, vig < 0 ? 2 : vig,
            i => GameSettings.Current.VrVignette = vignettes[i], "Narrows the view while the world moves and you do not");
        UiKit.ToggleRow(rows, "VR left-handed", GameSettings.Current.VrLeftHanded, on => GameSettings.Current.VrLeftHanded = on,
            "Swap the hands: the right controller moves, the left one uses and turns");
    }

    /// <summary>
    /// Asks before restarting into VR or out of it, then saves the choice and relaunches. Shared
    /// by the Settings toggle and the title screen's entry.
    /// </summary>
    /// <summary>
    /// What streaming costs and keeps (#63), on every platform. Low data, the cache cap and its
    /// Clear work everywhere; the data saver and the metered warning need Android to tell.
    /// </summary>
    private void DataRows(VBoxContainer rows)
    {
        var s = GameSettings.Current;
        UiKit.OptionRow(rows, "Data use", new[] { "Standard", "Low data" }, (int)s.Data,
            i => GameSettings.Current.Data = (DataPreset)i,
            $"Low data streams full detail only round you: about {Core.StreamEstimate.ArrivalLowMb} MB on arrival instead of {Core.StreamEstimate.ArrivalMb}");
        if (Platform.IsMobile)
        {
            UiKit.ToggleRow(rows, "Low data with data saver", s.AutoLowData, on => GameSettings.Current.AutoLowData = on,
                "Follows the phone's data saver" + (GameSettings.DataSaverOn ? " (on now)" : ""));
            UiKit.ToggleRow(rows, "Ask on mobile data", s.WarnMetered, on => GameSettings.Current.WarnMetered = on,
                "Before joining over cellular or a hotspot");
        }
        UiKit.SliderRow(rows, "Tile cache size", 0.25, 8, 0.25, s.CacheGb,
            v => GameSettings.Current.CacheGb = (float)v, v => $"{v:0.##} GB");
        string dir = TerrainPaths.FindCacheDir();
        long cached = Terrain.NetworkChunkSource.MeasureCache(dir);
        UiKit.ActionRow(rows, "Downloaded tiles", "Clear", () =>
        {
            Terrain.NetworkChunkSource.ClearCache(dir);
            Shell.Back();               // reopened, so the sizes are the new ones
            Shell.Push(Create());
        }, $"{Mb(cached)} on this device · {Mb(Net.ChunkStreamer.SessionBytes)} streamed this session");
        NpcModelRow.AddTo(rows);   // hidden until the conversations are better (#2649, NpcModelHost.Offered)
    }

    private static string Mb(long bytes) => $"{bytes / (1024.0 * 1024):0} MB";

    internal static void AskVr(Control host, GameShell shell, bool on, Action? cancel = null)
    {
        string message = on
            ? "The game restarts with the headset. Put on the Quest with Link connected and Meta set as the OpenXR runtime."
            : "The game restarts on the screen.";
        if (shell.InWorld) message += " You will leave the current world.";
        Modal.Confirm(host, on ? "Play in VR?" : "Leave VR?", message, "Restart", () =>
        {
            GameSettings.Current.VrMode = on;
            GameSettings.Current.Commit();
            if (XR.XrSession.Relaunch(on, asked: true)) shell.Quit();
            else cancel?.Invoke();
        }, cancel);
    }

    /// <summary>
    /// Realistic+ chosen on the Mobile renderer: offers the restart onto Forward+. Declined, it
    /// draws as Realistic− until the next start, which relaunches (<see cref="Styles.RendererRelaunch"/>).
    /// </summary>
    private static void AskForwardPlus(Control host, GameShell shell)
    {
        string message = "Realistic+ needs the Forward+ renderer, which the game picks when it starts. "
            + "Until then it looks like Realistic−.";
        if (shell.InWorld) message += " You will leave the current world.";
        Modal.Confirm(host, "Restart for Realistic+?", message, "Restart", () =>
        {
            GameSettings.Current.Commit();
            if (Styles.RendererRelaunch.Relaunch()) shell.Quit();
        });
    }

    internal static string Percent(double v) => v <= 0 ? "off" : $"{v * 100:F0} %";
    internal static string Clock(double v) => $"{(int)v:00}:{(int)(v % 1 * 60):00}";

    private static string RingsText(double v)
    {
        int n = (int)v;
        return $"{n} km · {(2 * n + 1) * (2 * n + 1)} tiles";
    }

    /// <summary>
    /// 3D render scales, offered as the resolution they produce in the window as it is when the
    /// screen opens (<see cref="DisplaySettings.EffectiveScale"/>): 100% is native, or 1152x648 in
    /// PS1; above 100% supersamples.
    /// </summary>
    private static readonly float[] RenderScales = { 0.25f, 0.35f, 0.5f, 0.625f, 0.75f, 0.875f, 1f, 1.25f, 1.5f, 2f };

    private void ScaleRow(Container into, string name, float current, Action<float> set)
    {
        var scales = RenderScales.ToList();
        int index = scales.FindIndex(v => Math.Abs(v - current) < 0.001f);
        if (index < 0) { scales.Add(current); scales.Sort(); index = scales.IndexOf(current); }
        var window = GetTree().Root.Size;
        var labels = scales.Select(v =>
        {
            float e = DisplaySettings.EffectiveScale(v, window);
            return $"{Math.Round(window.X * e)} x {Math.Round(window.Y * e)}  ({v * 100:F0} %)";
        }).ToArray();
        string hint = Styles.StyleKit.Style == Styles.VisualStyle.Ps1
            ? "PS1 keeps its low resolution on any screen; lower is chunkier"
            : "100 % is the window's own resolution; lower is chunkier and faster";
        UiKit.OptionRow(into, name, labels, index, i => set(scales[i]), hint);
    }

    /// <summary>
    /// The main view's anti-aliasing (#768), greyed out while the style is PS1, which turns it off
    /// as it keeps its own low resolution (<see cref="DisplaySettings"/>); it follows a live style switch.
    /// </summary>
    /// <summary>A cinema video quality row (#1319): 480p, 720p, 1080p sources; a playing hall's decoder restarts on a change.</summary>
    private static void CinemaRow(Container into, string name, Interiors.CinemaVideo.Quality current, Action<Interiors.CinemaVideo.Quality> set) =>
        UiKit.OptionRow(into, name, new[] { "Low (480p)", "Medium (720p)", "High (1080p)" }, (int)current,
            i => set((Interiors.CinemaVideo.Quality)i), "A cinema's film decoded on this computer; higher is sharper and costs more CPU");

    /// <summary>Realistic+'s costly light, a row an effect (#2731); greyed out in the styles that have none of it.</summary>
    private static void RealisticRows(Container into)
    {
        var s = GameSettings.Current;
        string[] levels = { "Off", "Low", "High" };
        into.AddChild(UiKit.Spacer(6));
        into.AddChild(UiKit.Section("Realistic+ effects"));
        BaseButton[] rows =
        {
            UiKit.OptionRow(into, "Shadows", levels, (int)s.RealShadows, i => GameSettings.Current.RealShadows = (EffectLevel)i,
                "How far, how fine and how soft the sun's shadows are"),
            UiKit.OptionRow(into, "Contact shading", levels, (int)s.RealAmbient, i => GameSettings.Current.RealAmbient = (EffectLevel)i,
                "Shade in corners and under things; High also bounces light between near surfaces"),
            UiKit.OptionRow(into, "Bounced light", levels, (int)s.RealBounce, i => GameSettings.Current.RealBounce = (EffectLevel)i,
                "Sunlight thrown back by walls and ground through the whole street; the most costly effect"),
            UiKit.OptionRow(into, "Clouds", levels, (int)s.RealClouds, i => GameSettings.Current.RealClouds = (EffectLevel)i,
                "Low draws them in fewer steps"),
            UiKit.ToggleRow(into, "Reflections", s.RealReflections, on => GameSettings.Current.RealReflections = on,
                "Water and glass mirror what is on screen, not only the sky"),
            UiKit.ToggleRow(into, "Light in the air", s.RealAirLight, on => GameSettings.Current.RealAirLight = on,
                "The near air glows in the sun and darkens in shade"),
        };
        void Sync()
        {
            foreach (var row in rows) row.Disabled = Styles.StyleKit.Style != Styles.VisualStyle.RealisticHigh;
        }
        Sync();
        Styles.StyleKit.ChoiceChanged += Sync;
        GameSettings.Changed += Sync;   // the style row above
        into.TreeExiting += () =>
        {
            Styles.StyleKit.ChoiceChanged -= Sync;
            GameSettings.Changed -= Sync;
        };
    }

    private static void AntiAliasingRow(Container into, AntiAliasing current)
    {
        var option = UiKit.OptionRow(into, "Anti-aliasing", new[] { "Off", "FXAA", "MSAA 2x", "MSAA 4x", "MSAA 8x" },
            (int)current, i => GameSettings.Current.AntiAliasing = (AntiAliasing)i,
            "Smooths 3D edges; off in PS1, whose jagged edges are its look. MSAA is sharper, but distant ground sparkles");
        void Sync() => option.Disabled = Styles.StyleKit.Style == Styles.VisualStyle.Ps1;
        Sync();
        Styles.StyleKit.ChoiceChanged += Sync;
        option.TreeExiting += () => Styles.StyleKit.ChoiceChanged -= Sync;
    }

    /// <summary>Common window sizes that fit on the screen the window is on.</summary>
    private static Vector2I[] WindowSizes()
    {
        var screen = DisplayServer.ScreenGetSize(DisplayServer.WindowGetCurrentScreen());
        Vector2I[] all =
        {
            new(1152, 648), new(1280, 720), new(1366, 768), new(1600, 900),
            new(1920, 1080), new(2560, 1440), new(3840, 2160),
        };
        return all.Where(v => v.X <= screen.X && v.Y <= screen.Y).ToArray();
    }

    /// <summary>
    /// A dropdown of WxH sizes. A saved size that is not a preset (hand-edited file) is shown as
    /// its own entry rather than silently replaced.
    /// </summary>
    private static void SizeRow(Container into, string name, Vector2I[] presets, int w, int h,
        string none, Action<int, int> set)
    {
        var sizes = new List<Vector2I> { Vector2I.Zero };
        sizes.AddRange(presets);
        var current = new Vector2I(w, h);
        if (!sizes.Contains(current)) sizes.Add(current);
        var labels = sizes.Select(v => v == Vector2I.Zero ? none : $"{v.X} x {v.Y}").ToArray();
        UiKit.OptionRow(into, name, labels, sizes.IndexOf(current), i => set(sizes[i].X, sizes[i].Y));
    }
}
