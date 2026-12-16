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

    /// <summary>A phone trip in stills every 0.2 s (the In, Black and Out of #2400) and the black's numbers: the black rises slowly, the jump runs only at full black, it comes out the same and nothing stays black.</summary>
    private async Task TripStills(FootPlayer me, PhoneController phone, string tag)
    {
        phone.Open(PhoneScreens.Page.Home);
        await Wait(1.0);
        var at = me.Global;
        var start = Time.GetTicksMsec();
        Teleporter.Instance?.TeleportTo(at.Moved(300, 40), "probe east");
        float blackAtJump = -1f;
        float maxBlack = 0f, firstBlack = -1f;
        double tIn = -1, tOut = -1;
        bool jumped = false;
        for (int i = 0; i < 90; i++)
        {
            await Wait(0.2);
            Shot($"{EyeDir}{tag}_trip_{i:D2}.png");
            float b = phone.TripBlack;
            maxBlack = Mathf.Max(maxBlack, b);
            double now = (Time.GetTicksMsec() - start) / 1000.0;
            if (firstBlack < 0 && b > 0.01f) firstBlack = (float)now;
            if (!jumped && Math.Abs(me.Global.OffsetTo(at).East) >= 20) { jumped = true; blackAtJump = b; tIn = now; }
            if (jumped && !phone.TripRunning && b <= 0.001f) { tOut = now; break; }
        }
        Log($"trip {tag}: black starts {firstBlack:F1} s, jump at {tIn:F1} s with black {blackAtJump:F2}, back to the view at {tOut:F1} s, max black {maxBlack:F2}, black now {phone.TripBlack:F2}, phone out {phone.IsOut}");
        Check(jumped && blackAtJump >= 0.99f, $"trip {tag}: the jump runs only at full black ({blackAtJump:F2})");
        Check(tOut > 0 && phone.TripBlack <= 0.001f && !phone.IsOut, $"trip {tag}: it ends in the normal view, no phone in hand, nothing left black ({phone.TripBlack:F2})");
    }

    private async Task EyeShots(FootPlayer me, PhoneController phone)
    {
        _eyeMe = me;
        string tag = CmdArgs.Value("--tag") ?? "suit";
        if (CmdArgs.Has("--ptriponly")) { await TripStills(me, phone, tag); return; }
        // pose tuning from the command line (the reading pose's numbers, m)
        if (float.TryParse(CmdArgs.Value("--pdrop"), System.Globalization.CultureInfo.InvariantCulture, out float pd)) Avatar.HumanMeshBuilder.PhoneDownDrop = pd;
        if (float.TryParse(CmdArgs.Value("--preach"), System.Globalization.CultureInfo.InvariantCulture, out float pr)) Avatar.HumanMeshBuilder.PhoneDownReach = pr;
        if (float.TryParse(CmdArgs.Value("--pbow"), System.Globalization.CultureInfo.InvariantCulture, out float pb)) Avatar.HumanMeshBuilder.PhoneDownBow = pb;
        if (float.TryParse(CmdArgs.Value("--pnear"), System.Globalization.CultureInfo.InvariantCulture, out float pn)) FootPlayer.NearBefore = pn;
        if (float.TryParse(CmdArgs.Value("--pout"), System.Globalization.CultureInfo.InvariantCulture, out float po)) Avatar.HumanMeshBuilder.PhoneDownOut = po;
        if (float.TryParse(CmdArgs.Value("--plow"), System.Globalization.CultureInfo.InvariantCulture, out float pl)) Avatar.HumanMeshBuilder.PhoneDownLow = pl;
        if (int.TryParse(CmdArgs.Value("--pevery"), out int pev)) FootPlayer.EyeWorldEvery = Math.Max(1, pev);
        FootPlayer.LensTest = CmdArgs.Has("--plens0");
        if (float.TryParse(CmdArgs.Value("--pyaw"), System.Globalization.CultureInfo.InvariantCulture, out float pyaw)) { me.LookYaw = -Mathf.DegToRad(pyaw); await Wait(0.8); }
        if (!CmdArgs.Has("--pnoshots")) Shot($"{EyeDir}{tag}_direct.png");
        await OpenInEyes(me, phone);
        Log($"eyes: {me.EyeReport()}");
        if (me.CameraOrNull is { } cam0 && me.PhoneEyeCentre is { } ec) Log($"main camera: near {cam0.Near:F3} fov {cam0.Fov:F1} {(cam0.GlobalPosition - ec).Length() * 100f:F0} cm from the eye, forward dot {(-cam0.GlobalBasis.Z).Dot((ec - cam0.GlobalPosition).Normalized()):F3}");
        Shot($"{EyeDir}{tag}_home_standing.png");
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
        if (CmdArgs.Has("--ptrip")) await TripStills(me, phone, tag);
        if (CmdArgs.Has("--pcost"))
        {
            // the eye cameras' cost: with them forced off and on, alternating blocks, the median of every frame; and each viewport's CPU and GPU render time
            // each setting of the world camera against the effect off, in blocks that alternate (size px, far m, field degrees, every n frames)
            var settings = new (string Name, int Px, float Far, float Fov, int Every, int Skip)[]
            {
                ("effect off", 512, 4000f, 140f, 4, 4),
                ("512 px, far 4000, 140 deg, every 2nd frame", 512, 4000f, 140f, 2, 0),
                ("no world camera (near layer + shader only)", 512, 4000f, 140f, 2, 1),
                ("shader only (nothing filmed)", 512, 4000f, 140f, 2, 3),
                ("512 px, every 4th frame", 512, 4000f, 140f, 4, 0),
                ("512 px, every 6th frame", 512, 4000f, 140f, 6, 0),
                ("512 px, every 6th frame, far 1500", 512, 1500f, 140f, 6, 0),
                ("384 px, every 6th frame", 384, 4000f, 140f, 6, 0),
                ("512 px, every 8th frame", 512, 4000f, 140f, 8, 0),
            };
            var times = new List<double>[settings.Length];
            for (int i = 0; i < settings.Length; i++) times[i] = new();
            for (int round = 0; round < 3; round++)
                for (int k = 0; k < settings.Length; k++)
                {
                    var st = settings[k];
                    me.EyeCamForcedOff = st.Skip == 4;
                    FootPlayer.EyeSkip = st.Skip is 1 or 3 ? st.Skip : 0;
                    FootPlayer.EyeWorldPixels = st.Px; FootPlayer.EyeFarCap = st.Far; FootPlayer.EyeWorldFov = st.Fov; FootPlayer.EyeWorldEvery = st.Every;
                    await Wait(0.8);
                    for (int i = 0; i < 100; i++)
                    {
                        ulong t0 = Time.GetTicksUsec();
                        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                        times[k].Add((Time.GetTicksUsec() - t0) / 1000.0);
                    }
                }
            me.EyeCamForcedOff = false;
            FootPlayer.EyeSkip = 0; FootPlayer.EyeWorldPixels = 512; FootPlayer.EyeFarCap = 4000f; FootPlayer.EyeWorldFov = 140f; FootPlayer.EyeWorldEvery = 4;
            static double Median(List<double> v) { v.Sort(); return v.Count == 0 ? 0 : v[v.Count / 2]; }
            double off = Median(times[0]), offMean = times[0].Average();
            for (int k = 1; k < settings.Length; k++)
                Log($"eye cameras cost (median of {times[k].Count} frames, {GetViewport().GetVisibleRect().Size} window, effect off {off:F2} ms): {settings[k].Name}: {Median(times[k]) - off:+0.00;-0.00} ms median, {times[k].Average() - offMean:+0.00;-0.00} ms mean");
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
        foreach (var c in new[] { new Vector2(0.02f, 0.02f), new Vector2(0.98f, 0.02f), new Vector2(0.02f, 0.98f), new Vector2(0.98f, 0.98f) })
        {
            var w = me.PhoneEyeWindowOf(c);
            Check(w is { } p && view.HasPoint(p), $"suit eye: the screen's corner {c} is inside the eye and the window ({w?.ToString() ?? "no"})");
        }
        // a click at a tile's drawn place, through the reflection
        if (phone.Screens.FocusUv() is { } tile && me.PhoneEyeWindowOf(tile) is { } at)
        {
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
        if (DisplayServer.GetName() != "headless" && me.PhoneEyeWindowOf(new Vector2(0.5f, 0.5f)) is { } mid)
        {
            var px = new List<Color>();
            for (int i = 0; i < 320; i++)
            {
                px.Add(GetViewport().GetTexture().GetImage().GetPixelv(new Vector2I((int)mid.X, (int)mid.Y)));
                await Wait(0.045);
            }
            var lum = px.Select(c => c.R * 0.3f + c.G * 0.6f + c.B * 0.1f).OrderBy(x => x).ToList();
            float median = lum[lum.Count / 2];
            Log($"suit eye: the middle pixel's brightness ranges {lum[0]:F2} to {lum[^1]:F2}, median {median:F2}");
            int shut = px.Count(c => Mathf.Abs(c.R * 0.3f + c.G * 0.6f + c.B * 0.1f - median) > 0.12f);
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
        var mouse = me.PhoneEyeWindowOf(new Vector2(0.3f, 0.35f)) ?? default;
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
