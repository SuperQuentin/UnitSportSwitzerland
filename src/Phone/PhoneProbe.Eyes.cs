using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Phone;

/// <summary>
/// The phone in a suit's eye, a real reflection (#2400): the pictures and the checks. <c>--eyeshots</c> is the quick look (pictures in
/// <c>test_output/eye_reflection/</c>); the checks run in <c>--phonecheck --shoulderchecks</c> (<see cref="EyesChecks"/>).
/// </summary>
public partial class PhoneProbe
{
    private const string EyeDir = "eye_reflection/";

    private async Task OpenInEyes(FootPlayer me, PhoneController phone, PhoneScreens.Page page = PhoneScreens.Page.Home)
    {
        if (!phone.IsOut) await Press(PlayerInput.Phone, 0.7);
        phone.Open(page);
        for (int i = 0; i < 60 && !(me.PhoneEyesWanted && me.PhoneCover >= 1f); i++) await Wait(0.1);
        await Wait(0.6);
    }

    private void SaveEyeCam(string file, bool world = false)
    {
        if (DisplayServer.GetName() == "headless" || (world ? _eyeMe?.EyeWorldPort : me_EyePort()) is not { } port) return;
        string path = ProjectSettings.GlobalizePath("res://test_output/" + file);
        DirAccess.MakeDirRecursiveAbsolute(path.GetBaseDir());
        port.GetTexture().GetImage().SavePng(path);
        Log($"eye camera {path}");
    }

    private FootPlayer? _eyeMe;
    private SubViewport? me_EyePort() => _eyeMe?.EyePort;

    /// <summary>The window point of a row of the Contacts list (a point of the inner screen, 0..1 across and down), through the reflection.</summary>
    private static Vector2? EyeWindowOf(FootPlayer me, Vector2 uv) => me.PhoneEyeWindowOf(uv);

    /// <summary>Stills of a lid part of the way down over the held eye: the picture's middle column, darker or other at the top than it is at rest, still the same lower down.</summary>
    private async Task BlinkStills(string tag)
    {
        var rest = new Color[9];
        int saved = 0;
        for (int frame = 0; frame < 1500 && saved < 6; frame++)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var image = GetViewport().GetTexture().GetImage();
            int other = 0;
            for (int i = 0; i < rest.Length; i++)
            {
                var c = image.GetPixel(image.GetWidth() / 2, image.GetHeight() * (i + 1) / (rest.Length + 1));
                if (frame == 0) rest[i] = c;
                else if (Mathf.Abs(c.R - rest[i].R) + Mathf.Abs(c.G - rest[i].G) + Mathf.Abs(c.B - rest[i].B) > 0.25f) other++;
            }
            if (other < 2) continue;
            string path = ProjectSettings.GlobalizePath($"res://test_output/{EyeDir}{tag}_blink_{saved++}.png");
            image.SavePng(path);
            Log($"screenshot {path} ({other} of {rest.Length} points under the lid)");
        }
    }

    private async Task EyeShots(FootPlayer me, PhoneController phone)
    {
        _eyeMe = me;
        string tag = CmdArgs.Value("--tag") ?? "suit";
        // pose tuning from the command line (the reading pose's numbers, m)
        if (float.TryParse(CmdArgs.Value("--pdrop"), System.Globalization.CultureInfo.InvariantCulture, out float pd)) Avatar.HumanMeshBuilder.PhoneDownDrop = pd;
        if (float.TryParse(CmdArgs.Value("--preach"), System.Globalization.CultureInfo.InvariantCulture, out float pr)) Avatar.HumanMeshBuilder.PhoneDownReach = pr;
        if (float.TryParse(CmdArgs.Value("--pbow"), System.Globalization.CultureInfo.InvariantCulture, out float pb)) Avatar.HumanMeshBuilder.PhoneDownBow = pb;
        if (float.TryParse(CmdArgs.Value("--pnear"), System.Globalization.CultureInfo.InvariantCulture, out float pn)) FootPlayer.NearBefore = pn;
        if (float.TryParse(CmdArgs.Value("--pout"), System.Globalization.CultureInfo.InvariantCulture, out float po)) Avatar.HumanMeshBuilder.PhoneDownOut = po;
        if (float.TryParse(CmdArgs.Value("--plow"), System.Globalization.CultureInfo.InvariantCulture, out float pl)) Avatar.HumanMeshBuilder.PhoneDownLow = pl;
        if (float.TryParse(CmdArgs.Value("--pblur"), System.Globalization.CultureInfo.InvariantCulture, out float pbl)) FootPlayer.EyeBlur = pbl;
        if (float.TryParse(CmdArgs.Value("--pturn"), System.Globalization.CultureInfo.InvariantCulture, out float ptu)) FootPlayer.EyeNearTurn = ptu;
        if (int.TryParse(CmdArgs.Value("--pevery"), out int pev)) FootPlayer.EyeWorldEvery = Math.Max(1, pev);
        FootPlayer.LensTest = CmdArgs.Has("--plens0");
        if (float.TryParse(CmdArgs.Value("--pyaw"), System.Globalization.CultureInfo.InvariantCulture, out float pyaw)) { me.LookYaw = -Mathf.DegToRad(pyaw); await Wait(0.8); }
        if (!CmdArgs.Has("--pnoshots")) Shot($"{EyeDir}{tag}_direct.png");
        if (CmdArgs.Has("--pfilm"))
        {
            // for --clip: the phone opens, the cursor goes over the tiles and back, long enough for a blink, and the phone is put away
            await OpenInEyes(me, phone);
            var stops = new[] { new Vector2(0.5f, 0.45f), new Vector2(0.17f, 0.62f), new Vector2(0.5f, 0.62f), new Vector2(0.83f, 0.62f), new Vector2(0.83f, 0.86f), new Vector2(0.5f, 0.86f), new Vector2(0.17f, 0.86f) };
            for (int i = 1; i < 2 * stops.Length; i++)
                for (int k = 1; k <= 5; k++)
                {
                    var uv = stops[(i - 1) % stops.Length].Lerp(stops[i % stops.Length], k / 5f);
                    var to = WindowAt(me, uv, false);
                    Input.ParseInputEvent(new InputEventMouseMotion { Position = to, GlobalPosition = to });
                    await Wait(0.1);
                }
            await Press(PlayerInput.Phone, 1.0);
            return;
        }
        await OpenInEyes(me, phone);
        Log($"eyes: {me.EyeReport()}");
        if (me.CameraOrNull is { } cam0 && me.PhoneEyeCentre is { } ec) Log($"main camera: near {cam0.Near:F3} fov {cam0.Fov:F1} {(cam0.GlobalPosition - ec).Length() * 100f:F0} cm from the eye, forward dot {(-cam0.GlobalBasis.Z).Dot((ec - cam0.GlobalPosition).Normalized()):F3}");
        Shot($"{EyeDir}{tag}_home_standing.png");
        if (CmdArgs.Has("--pblink")) { await BlinkStills(tag); return; }
        SaveEyeCam($"{EyeDir}{tag}_eyecam.png");
        var (cshare, ctiles, cnote) = me.EyeCoverage();
        Log($"eye coverage: the arms hide {cshare:P1} of the screen ({cnote}), {ctiles} of 6 tile centres");
        var (corners, worst) = me.EyeCornerReport();
        Log($"eye corners: {corners} worst gap {worst:P1} (near layer {me.EyePort?.Size}, world {me.EyeWorldPort?.Size})");
        SaveEyeCam($"{EyeDir}{tag}_world.png", true);
        Save(phone.Screens.Inner, $"{EyeDir}{tag}_screen.png");
        // walking: the body goes on and the reflection with it
        Input.ParseInputEvent(new InputEventKey { Keycode = Godot.Key.W, PhysicalKeycode = Godot.Key.W, Pressed = true });
        await Wait(0.8);
        Shot($"{EyeDir}{tag}_home_walking.png");
        Input.ParseInputEvent(new InputEventKey { Keycode = Godot.Key.W, PhysicalKeycode = Godot.Key.W, Pressed = false });
        phone.Open(PhoneScreens.Page.Contacts);
        await Wait(0.8);
        var row = EyeWindowOf(me, new Vector2(0.5f, 0.42f));
        Log($"eyes: the Contacts row at {row?.ToString() ?? "none"}");
        if (row is { } at)
        {
            Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
            await Wait(0.5);
        }
        Shot($"{EyeDir}{tag}_contacts_cursor.png");
        if (CmdArgs.Has("--pcost"))
        {
            // the effect's cost: the whole frame with the eye cameras and the reflection as they are, against none, in blocks that alternate
            var settings = new (string Name, bool Off, int Every, float Scale, int Skip)[]
            {
                ("effect off", true, 1, 1f, 0),
                ("as it is", false, 1, 1f, 0),
                ("near layer every 2nd frame", false, 2, 1f, 0),
                ("near layer at 0.75", false, 1, 0.75f, 0),
                ("near layer not filmed", false, 1, 1f, 2),
                ("world not filmed", false, 1, 1f, 1),
            };
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            Engine.MaxFps = 0;
            var times = new List<double>[settings.Length];
            for (int i = 0; i < settings.Length; i++) times[i] = new();
            for (int round = 0; round < 5; round++)
                for (int k = 0; k < settings.Length; k++)
                {
                    var st = settings[k];
                    me.EyeCamForcedOff = st.Off;
                    FootPlayer.EyeSkip = st.Skip;
                    FootPlayer.EyeNearEvery = st.Every; FootPlayer.EyeNearScale = st.Scale;
                    await Wait(0.8);
                    for (int i = 0; i < 150; i++)
                    {
                        ulong t0 = Time.GetTicksUsec();
                        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                        times[k].Add((Time.GetTicksUsec() - t0) / 1000.0);
                    }
                }
            me.EyeCamForcedOff = false;
            FootPlayer.EyeSkip = 0;
            FootPlayer.EyeNearEvery = 1; FootPlayer.EyeNearScale = 1f;
            static double Median(List<double> v) { v.Sort(); return v.Count == 0 ? 0 : v[v.Count / 2]; }
            for (int k = 0; k < settings.Length; k++)
                Log($"eye cost ({times[k].Count} frames, {GetWindow().Size} window): {settings[k].Name}: median {Median(times[k]):F2} ms, mean {times[k].Average():F2} ms; over off {Median(times[k]) - Median(times[0]):+0.00;-0.00} median, {times[k].Average() - times[0].Average():+0.00;-0.00} mean");
        }
    }

    /// <summary>
    /// The real reflection (#2400), in a suit with the phone open on Home: the whole phone is inside the eye (its four corners), a click at a
    /// tile's drawn place hits that tile, the blink goes on and covers the reflection, the hands and phone breathe together.
    /// </summary>
    private async Task EyeReflectionChecks(FootPlayer me, PhoneController phone)
    {
        _eyeMe = me;
        await OpenInEyes(me, phone);
        phone.Screens.ShowPage(PhoneScreens.Page.Home);
        await Wait(0.5);
        Log($"eyes: {me.EyeReport()}");
        var view = GetViewport().GetVisibleRect();
        var (share, covTiles, covNote) = me.EyeCoverage();
        Check(share <= 0.05f && covTiles == 0, $"suit eye: the arms leave the screen free ({share:P1} hidden, limit 5 %; {covTiles} of 6 tile centres covered; {covNote})");
        // the picture of the hands and the phone: as fine as the window, its edges anti-aliased in its alpha, and no key colour in it (the screen
        // was once painted magenta there, and left a purple fringe)
        if (DisplayServer.GetName() != "headless" && me.EyePort is { } near && near.GetTexture().GetImage() is { } film)
        {
            int purple = 0, part = 0;
            for (int y = 0; y < film.GetHeight(); y++)
                for (int x = 0; x < film.GetWidth(); x++)
                {
                    var c = film.GetPixel(x, y);
                    if (Mathf.Min(c.R, c.B) - c.G > 0.05f) purple++;
                    if (c.A is > 0.1f and < 0.9f) part++;
                }
            Check(purple == 0, $"suit eye: no key colour in the picture of the hands and the phone ({purple} purple pixels of {film.GetSize()})");
            Check(part > 100 && film.GetHeight() >= GetWindow().Size.Y, $"suit eye: it is as fine as the window and its edges are smooth ({film.GetSize()} for {GetWindow().Size}, {part} part-covered pixels)");
        }
        foreach (var c in new[] { new Vector2(0.02f, 0.02f), new Vector2(0.98f, 0.02f), new Vector2(0.02f, 0.98f), new Vector2(0.98f, 0.98f) })
        {
            var w = me.PhoneEyeWindowOf(c);
            Check(w is { } p && view.HasPoint(p), $"suit eye: the screen's corner {c} is inside the eye and the window ({w?.ToString() ?? "no"})");
        }
        // a click at a tile's drawn place, through the reflection
        if (phone.Screens.FocusUv() is { } tile && me.PhoneEyeWindowOf(tile) != null)
        {
            var at = WindowAt(me, tile, false);   // an event is in the window's pixels: a test window is smaller than the canvas
            Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
            await Wait(0.2);
            foreach (bool down in new[] { true, false })
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = at, GlobalPosition = at });
            await Wait(0.5);
            Check(phone.Screens.Shown != PhoneScreens.Page.Home, $"suit eye: a click where a Home tile is drawn opens it ({phone.Screens.Shown})");
            phone.Screens.ShowPage(PhoneScreens.Page.Home);
            await Wait(0.4);
        }
        else Check(false, "suit eye: a Home tile has a place in the eye");
        // the blink: the pixel on the phone's middle goes to the lid and back within ~9 s, with the phone open
        if (DisplayServer.GetName() != "headless" && me.PhoneEyeWindowOf(new Vector2(0.5f, 0.5f)) != null)
        {
            var px = new List<Color>();
            var mid = WindowAt(me, new Vector2(0.5f, 0.5f), false);
            // every frame: shut is only the middle of a 0.14 s blink, one every 3 to 6 s
            for (double t0 = GameClock.Now; GameClock.Now - t0 < 25;)
            {
                px.Add(GetViewport().GetTexture().GetImage().GetPixelv(new Vector2I((int)mid.X, (int)mid.Y)));
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            // by colour, not brightness: a fox's lid is as bright as the wallpaper
            Color Middle() => new(px.Select(c => c.R).OrderBy(x => x).ElementAt(px.Count / 2), px.Select(c => c.G).OrderBy(x => x).ElementAt(px.Count / 2), px.Select(c => c.B).OrderBy(x => x).ElementAt(px.Count / 2));
            var usual = Middle();
            float Off(Color c) => Math.Max(Math.Abs(c.R - usual.R), Math.Max(Math.Abs(c.G - usual.G), Math.Abs(c.B - usual.B)));
            Log($"suit eye: the middle pixel is {usual} and differs by up to {px.Max(Off):F2}");
            int shut = px.Count(c => Off(c) > 0.12f);
            Check(shut >= 1 && shut < px.Count / 3, $"suit eye: the eye blinks with the phone open and the lid covers the reflection ({shut} of {px.Count} frames differ)");
        }
        // breathing: the phone rises and sinks, the hand with it (no sliding in the hand)
        async Task<(float Range, float Slide)> Sample(double seconds)
        {
            float lo = float.MaxValue, hi = float.MinValue, slideLo = float.MaxValue, slideHi = float.MinValue;
            for (double t = 0; t < seconds; t += 0.05)
            {
                if (me.PhoneAndHand() is { } ph)
                {
                    lo = Mathf.Min(lo, ph.Phone.Y); hi = Mathf.Max(hi, ph.Phone.Y);
                    float rel = (ph.Phone - ph.Hand).Length();
                    slideLo = Mathf.Min(slideLo, rel); slideHi = Mathf.Max(slideHi, rel);
                }
                await Wait(0.05);
            }
            return (hi - lo, slideHi - slideLo);
        }
        // the cursor off the phone first (the click above left it on the screen)
        Input.ParseInputEvent(new InputEventMouseMotion { Position = new Vector2(4f, 4f), GlobalPosition = new Vector2(4f, 4f) });
        await Wait(1.5);
        var free = await Sample(5.0);
        Log($"suit eye: breathing range {free.Range * 1000f:F1} mm, phone-to-hand distance varies {free.Slide * 1000f:F2} mm");
        Check(free.Range is > 0.0015f and < 0.008f, $"suit eye: the phone rises and sinks by a few millimetres ({free.Range * 1000f:F1} mm)");
        Check(free.Slide < 0.0008f, $"suit eye: and the phone does not slide in the hand ({free.Slide * 1000f:F2} mm)");
        var mouse = WindowAt(me, new Vector2(0.3f, 0.35f), false);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = mouse, GlobalPosition = mouse });
        await Wait(1.5);
        var calm = await Sample(5.0);
        Check(calm.Range < free.Range * 0.7f, $"suit eye: calmer while the cursor is on the screen ({calm.Range * 1000f:F1} mm against {free.Range * 1000f:F1})");
        var off = new Vector2(5f, 5f);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = off, GlobalPosition = off });
        GameSettings.Current.ReduceMotion = true;
        await Wait(1.5);
        var still = await Sample(3.0);
        GameSettings.Current.ReduceMotion = false;
        Check(still.Range < 0.0006f, $"suit eye: still with Reduce motion on ({still.Range * 1000f:F2} mm)");
    }
}
