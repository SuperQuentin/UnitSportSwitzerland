using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.Phone;

/// <summary>
/// The Map app's hologram (#1827) on a screen: up from the flat map with H, the phone flat and the camera onto it in about
/// 0.3 s, turned by a drag and by the pad's stick, zoomed by the wheel, all with no mesh built; its markers where the flat
/// map puts them; a click picks a spot, the card's Travel goes there through the curtain. <c>--holochecks</c> alone,
/// <c>--holoshots</c> for the pictures (<c>test_output/hologram/</c>); the full <c>--phonecheck</c> runs the checks after the Map's.
/// </summary>
public partial class PhoneProbe
{
    private async Task<bool> UntilAsync(System.Func<bool> done, double seconds)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            if (done()) return true;
            await Wait(0.05);
        }
        return done();
    }

    /// <summary>Out, open on the Map, the hologram up and built; false when it could not come up (logged).</summary>
    private async Task<bool> HoloUp(FootPlayer me, PhoneController phone)
    {
        if (phone.IsOut) { phone.PutAway(); await UntilAsync(() => !phone.IsOut, 6); }
        await Press(PlayerInput.Phone, 0.6);
        await Press(PlayerInput.Phone, 0.8);
        phone.Open(PhoneScreens.Page.Map);
        await Wait(1.0);
        if (!phone.HoloUp) await Press(PlayerInput.MapHologram, 0);
        bool built = await UntilAsync(() => phone.Hologram.Builds > 0 && !phone.Hologram.Building, 30);
        return phone.HoloUp && built;
    }

    private async Task HoloChecks(FootPlayer me, PhoneController phone)
    {
        Log("-- the Map's hologram (#1827)");
        // a trip just made (the Map's own check travels last) lands first: the phone is put away on arrival
        await UntilAsync(() => !phone.TripRunning && me.IsOnFloor(), 30);
        await Wait(1.0);
        if (phone.IsOut) { phone.PutAway(); await UntilAsync(() => !phone.IsOut, 6); }
        await Press(PlayerInput.Phone, 0.6);
        await Press(PlayerInput.Phone, 0.8);
        phone.Open(PhoneScreens.Page.Map);
        await Wait(1.0);
        var holo = phone.Hologram;
        if (Platform.IsTouch)
        {
            // touch: the glass's Hologram button
            phone.ToggleHologram();
            await Wait(0.6);
            Check(phone.HoloUp, "touch: the glass's Hologram button puts the hologram over the phone");
        }
        else
        {
            Check(phone.MapUp, "the Map opens on the flat map");
            double asked = GameClock.Now;
            await Press(PlayerInput.MapHologram, 0);
            await UntilAsync(() => me.PhoneHolo >= 0.999f, 2);
            double took = GameClock.Now - asked;
            Check(phone.HoloUp && !phone.MapUp, "H swaps the flat map for the hologram");
            Check(took is > 0.15 and < 0.5, $"the phone lies flat and the camera comes onto it in about 0.3 s ({took:F2} s)");
        }
        bool built = await UntilAsync(() => holo.Builds > 0 && !holo.Building, 30);
        Check(built, $"its relief is built ({holo.Builds} build(s), band {holo.Band})");
        Check(holo.Shown && holo.Visible, "the hologram is shown");
        if (!built) { phone.PutAway(); return; }
        await Wait(0.5);
        Check(holo.Revealed >= 0.999f, $"the scan lines have built it up ({holo.Revealed:F2})");
        if (me.CameraOrNull is { } cam && !XR.XrSession.Active)
        {
            var toHolo = holo.GlobalPosition - cam.GlobalPosition;
            float down = Mathf.RadToDeg(Mathf.Asin(-toHolo.Normalized().Y));
            Check((down is > 25f and < 75f) && toHolo.Length() < 1.6f, $"the camera looks down onto it from over the shoulder ({down:F0}° down, {toHolo.Length():F2} m)");
            Check(!cam.IsPositionBehind(holo.GlobalPosition), "with the relief in the picture");
            Check(me.PhoneViewmodel is not { Visible: true }, "the corner phone is not drawn (the phone is in the hands, flat)");
        }
        Shot("hologram/check_open.png");

        // turning and zooming within the band move nodes: no mesh is built
        int builds = holo.Builds;
        float yaw = holo.Yaw;
        if (!Platform.IsTouch)
        {
            var view = GetViewport().GetVisibleRect().Size;
            var from = new Vector2(view.X * 0.45f, view.Y * 0.55f);
            MoveTo(from);
            MouseAt(from, MouseButton.Left, true);
            for (int i = 1; i <= 10; i++)
            {
                MoveTo(from + new Vector2(i * 20, 0), new Vector2(20, 0), MouseButtonMask.Left);
                await Wait(0.02);
            }
            MouseAt(from + new Vector2(200, 0), MouseButton.Left, false);
            await Wait(0.2);
            Check(Mathf.Abs(Mathf.AngleDifference(yaw, holo.Yaw)) > 0.3f, $"a drag turns it ({Mathf.RadToDeg(yaw):F0}° -> {Mathf.RadToDeg(holo.Yaw):F0}°)");
            Check(holo.Selected == null, "and picks nothing");
            // the pad's right stick turns it too, and does not turn the view
            yaw = holo.Yaw;
            float look = me.LookYaw;
            Input.ParseInputEvent(new InputEventJoypadMotion { Axis = JoyAxis.RightX, AxisValue = 1f });
            await Wait(0.4);
            Input.ParseInputEvent(new InputEventJoypadMotion { Axis = JoyAxis.RightX, AxisValue = 0f });
            await Wait(0.1);
            Check(Mathf.Abs(Mathf.AngleDifference(yaw, holo.Yaw)) > 0.2f, $"the pad's right stick turns it ({Mathf.RadToDeg(Mathf.AngleDifference(yaw, holo.Yaw)):F0}°)");
            Check(Mathf.Abs(Mathf.AngleDifference(look, me.LookYaw)) < 0.02f, "and not the view");
            int band = holo.Band;
            float z = holo.ZoomLevel;
            await Wheel(MouseButton.WheelUp, shift: false, 0.6);
            Check(holo.ZoomLevel > z + 0.3f, $"the wheel zooms in ({z:F2} -> {holo.ZoomLevel:F2})");
            if (holo.Band == band) Check(holo.Builds == builds && !holo.Building, $"turning and zooming in the band built no mesh ({builds} -> {holo.Builds})");
            else Log($"the wheel crossed into band {holo.Band}: a build is expected there");
            await Wheel(MouseButton.WheelDown, shift: false, 0.6);
        }
        Shot("hologram/check_turned.png");

        // markers stand where the flat map puts their places (the same projection, centred on the hologram's centre)
        await Wait(0.4);
        var flat = new EarthMapView { Size = new Vector2(1000, 1000) };
        flat.SetCentre(holo.Centre.LatDeg, holo.Centre.LonDeg);
        int seen = 0;
        double worst = 0;
        void Compare(PhoneHologram.Marker m)
        {
            if (holo.MarkerOffset(m) is not { } got) return;
            var px = flat.ToScreen(m.At) - flat.Size / 2;
            double fx = px.X / flat.Ppm, fy = -px.Y / flat.Ppm;
            double off = System.Math.Sqrt((got.X - fx) * (got.X - fx) + (got.Y - fy) * (got.Y - fy));
            worst = System.Math.Max(worst, off);
            seen++;
        }
        Compare(holo.MeMarker);
        foreach (var m in holo.MarkerNodes) Compare(m);
        double tol = System.Math.Max(holo.ShownHalfM * 0.005, 5);
        Check(seen > 0 && worst <= tol, $"{seen} marker(s) stand where the flat map puts them (worst {worst:F1} m, tolerance {tol:F0} m)");

        // a click on the relief picks a spot; its card offers Travel
        var target = me.Global.Moved(holo.ShownHalfM * 0.3, holo.ShownHalfM * 0.25);
        if (!Platform.IsTouch && holo.WorldOf(target) is { } on && me.CameraOrNull is { } lens && !lens.IsPositionBehind(on))
        {
            var w = GetViewport().GetScreenTransform() * lens.UnprojectPosition(on);
            MoveTo(w);
            await Wait(0.1);
            MouseAt(w, MouseButton.Left, true);
            MouseAt(w, MouseButton.Left, false);
            await Wait(0.5);
            Check(holo.Selected is { } sel && holo.CardShown, $"a click on the relief picks a place and shows its card ({holo.Selected?.Title})");
            if (holo.Selected is { } picked)
            {
                double miss = picked.At.HorizontalDistanceTo(target);
                Check(picked.Place != null || miss < holo.ShownHalfM * 0.04, $"where the click was ({miss:F0} m off, a place within reach is taken instead)");
            }
            Shot("hologram/check_picked.png");
            await Key(Godot.Key.Escape, 0.4);
            Check(holo.Selected == null && phone.HoloUp, "Esc closes the card first, the hologram stays");
            MouseAt(w, MouseButton.Left, true);
            MouseAt(w, MouseButton.Left, false);
            await Wait(0.5);
        }
        else Log("skip click: the spot is not on the disc");
        if (holo.Selected is { } go && Permissions.CanTeleport)
        {
            var from = me.Global;
            holo.TravelSelected();
            await Wait(0.2);
            Check(phone.TripRunning && phone.Screens.Shown == PhoneScreens.Page.Travel, "Travel on the card goes behind the curtain");
            Check(!holo.Shown, "the hologram gives way to it");
            await UntilAsync(() => !phone.IsOut, 40);
            Check(!phone.IsOut, "and the phone goes back in the pocket once there");
            double there = me.Global.HorizontalDistanceTo(go.At), moved = me.Global.HorizontalDistanceTo(from);
            Check(there < 60 && moved > 100, $"the player is at the picked place ({there:F0} m from it, {moved:F0} m travelled)");
            await Wait(0.5);
            Check(me.PhoneHolo <= 0.001f && !PlayerInput.StickLookTaken, "the view and the stick are the game's again");
        }
        else
        {
            // Esc: the flat map, then Home
            await Key(Godot.Key.Escape, 0.5);
            Check(!phone.HoloUp && phone.MapUp, "Esc leaves the hologram for the flat map");
            phone.PutAway();
            await UntilAsync(() => !phone.IsOut, 6);
        }
    }

    /// <summary>The pictures for the owner (#1827), in <c>test_output/hologram/</c>: the hologram from over the shoulder, zoomed in on the local ground, the factors.</summary>
    private async Task HoloShots(FootPlayer me, PhoneController phone)
    {
        string tag = CmdArgs.Value("--holotag") ?? Styles.StyleKit.Applied.ToString().ToLowerInvariant();
        if (!await HoloUp(me, phone)) { Log("FAIL: the hologram did not come up"); _failed++; return; }
        var holo = phone.Hologram;
        await Wait(1.5);
        Shot($"hologram/{tag}_open.png");
        holo.TurnBy(0.6f);
        await Wait(0.8);
        Shot($"hologram/{tag}_turned.png");
        if (CmdArgs.Has("--holofactors"))
        {
            // the Alps a band in (about 50 km across): the factors side by side
            holo.SetZoom(1.6f);
            await UntilAsync(() => !holo.Building, 30);
            await Wait(1.0);
            foreach (float f in new[] { 1f, 3f, 6f })
            {
                PhoneHologram.VerticalFactor = f;
                holo.Rebuild();
                await UntilAsync(() => !holo.Building, 30);
                await Wait(0.8);
                Shot($"hologram/factor_x{f:0}.png");
            }
            PhoneHologram.VerticalFactor = HologramRelief.DefaultVerticalFactor;
            holo.Rebuild();
            await UntilAsync(() => !holo.Building, 30);
        }
        // the second-closest band (about 11 km across): the terrain tiles' heights too
        for (int i = 0; i < 8 && holo.Band < PhoneHologram.Bands - 2; i++)
        {
            holo.ZoomBy(1);
            await Wait(0.5);
        }
        await UntilAsync(() => !holo.Building, 30);
        await Wait(1.2);
        Log($"band {holo.Band}: {2 * holo.ShownHalfM:F0} m across, {holo.Relief?.FineNodes ?? 0} node(s) of the terrain tiles");
        Shot($"hologram/{tag}_band3.png");
        // in to the local ground (the client's own heights blended in from the band of a few km)
        for (int i = 0; i < 8 && holo.Band < PhoneHologram.Bands - 1; i++)
        {
            holo.ZoomBy(1);
            await Wait(0.5);
        }
        await UntilAsync(() => !holo.Building, 30);
        await Wait(1.2);
        Log($"zoomed in: band {holo.Band}, {2 * holo.ShownHalfM:F0} m across, {holo.Relief?.LocalNodes ?? 0} local node(s)");
        Check(holo.Relief is { LocalNodes: > 0 }, "zoomed in, the client's own ground is blended in");
        Shot($"hologram/{tag}_local.png");
        // a spot picked, its card
        if (holo.PickAtCentre() is { } p) holo.Select(p);
        await Wait(0.6);
        Shot($"hologram/{tag}_picked.png");
        holo.Select(null);
        phone.PutAway();
        await UntilAsync(() => !phone.IsOut, 6);
    }

    /// <summary>
    /// The clip (#1827, <c>tools/record-clip.sh</c>): the flat map, H, a drag that turns it, the wheel in, a click on a place,
    /// its card's Travel, the curtain and the arrival. About 14 s from the Map's opening.
    /// </summary>
    private async Task HoloFilm(FootPlayer me, PhoneController phone)
    {
        // the recorder starts a fixed time after boot and the game quits with the probe: a lead and a tail for it
        await Wait(6.0);
        if (phone.IsOut) { phone.PutAway(); await UntilAsync(() => !phone.IsOut, 6); }
        await Press(PlayerInput.Phone, 0.6);
        await Press(PlayerInput.Phone, 0.8);
        phone.Open(PhoneScreens.Page.Map);
        Log("film: the flat map");
        await Wait(1.5);
        await Press(PlayerInput.MapHologram, 0);
        var holo = phone.Hologram;
        await UntilAsync(() => holo.Builds > 0 && !holo.Building, 30);
        await Wait(1.5);
        var view = GetViewport().GetVisibleRect().Size;
        var from = GetViewport().GetScreenTransform() * new Vector2(view.X * 0.35f, view.Y * 0.62f);
        MoveTo(from);
        MouseAt(from, MouseButton.Left, true);
        for (int i = 1; i <= 40; i++)
        {
            MoveTo(from + new Vector2(i * 9, 0), new Vector2(9, 0), MouseButtonMask.Left);
            await Wait(0.04);
        }
        MouseAt(from + new Vector2(360, 0), MouseButton.Left, false);
        await Wait(0.6);
        // in to the closest band: the terrain tiles' own ridges and gullies
        for (int i = 0; i < 14 && holo.Band < PhoneHologram.Bands - 1; i++) await Wheel(MouseButton.WheelUp, shift: false, 0.35);
        await UntilAsync(() => !holo.Building, 20);
        await Wait(2.5);
        // a place on the disc, a little ahead: the nearest to a fifth of the span north-east of you
        var target = me.Global.Moved(holo.ShownHalfM * 0.35, holo.ShownHalfM * 0.3);
        if (holo.WorldOf(target) is { } on && me.CameraOrNull is { } lens)
        {
            var w = GetViewport().GetScreenTransform() * lens.UnprojectPosition(on);
            for (int i = 1; i <= 10; i++)
            {
                MoveTo(from.Lerp(w, i / 10f));
                await Wait(0.03);
            }
            MouseAt(w, MouseButton.Left, true);
            MouseAt(w, MouseButton.Left, false);
            await Wait(1.6);
            Log($"film: picked {holo.Selected?.Title}");
            if (holo.Selected != null && Permissions.CanTeleport) holo.TravelSelected();
        }
        await UntilAsync(() => !phone.IsOut, 40);
        await Wait(5.0);
        Log("film: there");
    }

    /// <summary>
    /// The frame cost (#1827), three states in turn, 4 rounds of 5 s each (the first 1.3 s after a switch left out): the
    /// hologram up, the same view with the hologram hidden, and the flat map; the mean frame time and 95th percentile of each.
    /// </summary>
    private async Task HoloPerf(FootPlayer me, PhoneController phone)
    {
        if (!await HoloUp(me, phone)) { Log("FAIL: the hologram did not come up"); _failed++; return; }
        var holo = phone.Hologram;
        // three states in turn, 4 rounds of 5 s each: the hologram up; the same view with the hologram hidden (its own cost);
        // the flat map (the gameplay camera under it)
        var times = new[] { new System.Collections.Generic.List<double>(), new System.Collections.Generic.List<double>(), new System.Collections.Generic.List<double>() };
        for (int round = 0; round < 12; round++)
        {
            int state = round % 3;
            bool wantHolo = state != 2;
            if (phone.HoloUp != wantHolo) phone.ToggleHologram();
            await Wait(1.0);
            holo.Visible = state == 0 || state == 2 && holo.Visible;
            if (state == 1) holo.Visible = false;
            await Wait(0.3);
            var into = times[state];
            ulong last = Time.GetTicksUsec();
            double until = GameClock.Now + 5.0;
            while (GameClock.Now < until)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                ulong now = Time.GetTicksUsec();
                into.Add((now - last) / 1000.0);
                last = now;
            }
            if (state == 1) holo.Visible = true;
        }
        static (double Mean, double P95) Stats(System.Collections.Generic.List<double> ms)
        {
            ms.Sort();
            double sum = 0;
            foreach (double v in ms) sum += v;
            return (sum / ms.Count, ms[(int)(ms.Count * 0.95)]);
        }
        var (onMean, onP95) = Stats(times[0]);
        var (hidMean, hidP95) = Stats(times[1]);
        var (flatMean, flatP95) = Stats(times[2]);
        var size = GetWindow().Size;
        Log(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"perf {size.X}x{size.Y}: hologram {onMean:F2} ms mean / {onP95:F2} p95 ({times[0].Count} frames); same view, hologram hidden {hidMean:F2} / {hidP95:F2} ({times[1].Count}); flat map {flatMean:F2} / {flatP95:F2} ({times[2].Count}); the hologram's own cost {onMean - hidMean:+0.00;-0.00} ms"));
        phone.PutAway();
        await UntilAsync(() => !phone.IsOut, 6);
    }
}
