using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Phone;

/// <summary>
/// <c>--phonecheck</c> (#889), offline, <c>--world fixture</c>: the phone driven with real input
/// events. Up takes it out (the hands and the camera come to it), Right picks a quick action, Up
/// opens it until the screen covers the view and is shown full screen; a teleport then runs behind
/// it, and the phone folds away at the new place. Taken out folded, a teleport waits for the screen
/// first. Windowed, it saves <c>test_output/phone_*.png</c> and checks the camera's shots (headless draws no
/// frame to shoot, so those are skipped there). Read the <c>[phonecheck]</c> lines.
/// </summary>
public partial class PhoneProbe : Node
{
    public static bool Requested => CmdArgs.Has("--phonecheck");

    private readonly Func<FootPlayer?> _local;
    private int _failed;

    public PhoneProbe(Func<FootPlayer?> local)
    {
        _local = local;
        Name = "PhoneProbe";
    }

    public override void _Ready() => _ = Run();

    private async Task Wait(double seconds) => await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);

    private static void Log(string what) => GD.Print($"[phonecheck] {what}");

    private void Check(bool ok, string what)
    {
        Log($"{(ok ? "ok" : "FAIL")}: {what}");
        if (!ok) _failed++;
    }

    private async Task Run()
    {
        FootPlayer? me = null;
        for (int i = 0; i < 1800; i++)
        {
            me = _local();
            if (me != null && me.IsOnFloor()) break;
            if (me == null && i % 50 == 25) await Press(PlayerInput.ToggleMode, 0.05);
            await Wait(0.1);
        }
        var phone = PhoneController.Instance;
        if (me == null || phone == null) { Log("RESULT: FAIL no local player or no phone"); GetTree().Quit(1); return; }
        // windowed, a 16:9 view of 1280 x 720 (not the test profile's 640 x 360), so the screenshots can be read
        if (Rendered && !Platform.IsTouch) GetWindow().Size = CmdArgs.Has("--pfull") ? new Vector2I(1920, 1080) : new Vector2I(1280, 720);
        await Wait(1.0);
        Shot("phone_0_before.png");
        if (CmdArgs.Has("--mapshots"))
        {
            // just the Map app (a quick look at the picture while it is being tuned)
            await MapChecks(me, phone);
            Log(_failed == 0 ? "RESULT: ok" : $"RESULT: FAIL {_failed}");
            GetTree().Quit(_failed == 0 ? 0 : 1);
            return;
        }
        if (CmdArgs.Has("--holochecks"))
        {
            await HoloChecks(me, phone);
            Log(_failed == 0 ? "RESULT: ok" : $"RESULT: FAIL {_failed}");
            GetTree().Quit(_failed == 0 ? 0 : 1);
            return;
        }
        if (CmdArgs.Has("--holofilm")) { await HoloFilm(me, phone); Log("RESULT: ok"); GetTree().Quit(0); return; }
        if (CmdArgs.Has("--holoperf"))
        {
            await HoloPerf(me, phone);
            Log(_failed == 0 ? "RESULT: ok" : $"RESULT: FAIL {_failed}");
            GetTree().Quit(_failed == 0 ? 0 : 1);
            return;
        }
        if (CmdArgs.Has("--holoshots"))
        {
            await HoloShots(me, phone);
            Log(_failed == 0 ? "RESULT: ok" : $"RESULT: FAIL {_failed}");
            GetTree().Quit(_failed == 0 ? 0 : 1);
            return;
        }
        if (CmdArgs.Has("--shoulderchecks"))
        {
            if (me.PhoneInEyes) await EyesChecks(me, phone);
            else
            {
                await FramingChecks(me, phone);
                await ShoulderChecks(me, phone);
            }
            Log(_failed == 0 ? "RESULT: ok" : $"RESULT: FAIL {_failed}");
            GetTree().Quit(_failed == 0 ? 0 : 1);
            return;
        }
        if (CmdArgs.Has("--shouldershots"))
        {
            await ShoulderShots(me, phone);
            Log("RESULT: ok");
            GetTree().Quit(0);
            return;
        }
        if (CmdArgs.Has("--tripfilm")) { await TripFilm(me, phone); Log("RESULT: ok"); GetTree().Quit(0); return; }
        if (CmdArgs.Has("--tripchecks"))
        {
            await TripChecks(me, phone);
            Log(_failed == 0 ? "RESULT: ok" : $"RESULT: FAIL {_failed}");
            GetTree().Quit(_failed == 0 ? 0 : 1);
            return;
        }
        if (CmdArgs.Has("--eyeshots")) { await EyeShots(me, phone); Log("RESULT: ok"); GetTree().Quit(0); return; }
        if (CmdArgs.Has("--gloveshots")) { await GloveShots(me, phone); return; }
        if (CmdArgs.Has("--stickshots")) { await StickShots(me, phone); return; }
        if (CmdArgs.Has("--emoteshots")) { await EmoteShots(me, phone); return; }

        // the camera's own zoom (#1149, #1369): the plain wheel zooms whatever is held (Shift too: it is sprint),
        // in to the face, the hotbar left as it was; - back out
        await HolsterChecks(me);
        if (me.ZoomsView)
        {
            int inHand = me.HeldItemId;
            for (int i = 0; i < 12; i++) await Wheel(MouseButton.WheelUp, shift: true, 0.05);
            await Wait(0.8);
            Check(me.ViewZoom < 0.7f, $"wheel with Shift held zooms in to the face ({me.ViewZoom:F2} m)");
            Check(me.HeldItemId == inHand, $"and does not step the hotbar ({inHand} -> {me.HeldItemId})");
            Shot("phone_0b_zoom_back.png");
            me.LookYaw += Mathf.Pi;
            await Wait(0.6);
            Shot("phone_0c_zoom_face.png");
            if (me.PhoneInEyes)
            {
                // what another player sees of an open phone in these eyes: a soft glint of its wallpaper (#2178)
                me.ShowGlintForShot(0.8f);
                await Wait(0.4);
                Shot("fursuit_phone_eyes/glint.png");
                me.ShowGlintForShot(0f);
            }
            me.LookYaw -= Mathf.Pi;
            for (int i = 0; i < 9; i++) await Key(Godot.Key.Minus, 0.05);
            await Wait(0.8);
            Check(me.ViewZoom > 2.8f, $"- zooms back out ({me.ViewZoom:F2} m)");
        }
        else Log("skip (first person: the zoom is third person's)");

        // out of the pocket, folded: in both hands, the camera over the shoulder
        double pressed = GameClock.Now;
        await Press(PlayerInput.Phone, 0);
        Check(phone.IsOut, "the phone key takes the phone out");
        for (int i = 0; i < 100 && !phone.IsFolded; i++) await Wait(0.01);
        double drawn = GameClock.Now - pressed;
        Check(phone.IsFolded && drawn < 0.35, $"the first press ends folded in {drawn:F2} s (#1825)");
        Shot("phone_1_drawing.png");
        await Wait(0.8);
        Check(me.PhoneState == FootPlayer.PhoneFoldedState, $"folded in the hands (state {me.PhoneState})");
        Check(me.PhoneModel is { Visible: true }, "the phone is drawn in the hands");
        Check(me.DrawnArmPose == Avatar.ItemArmPose.Phone, $"arms in the phone pose ({me.DrawnArmPose})");
        Check(me.PhoneLook >= 1f, $"the camera has come over the shoulder ({me.PhoneLook:F2})");
        Shot("phone_2_folded.png");
        // the body walks while the phone is out (#1825): D carries it, the arrows pick (touch keeps the body still)
        var stood = me.GlobalPosition;
        await Key(Godot.Key.Right, 0.3);
        if (Platform.IsTouch) await Key(Godot.Key.D, 0.4);
        else await HoldShot(Godot.Key.D, 0.8, "phone_1825/folded_walking.png");
        float walkedFolded = me.GlobalPosition.DistanceTo(stood);
        Check(Platform.IsTouch ? walkedFolded < 0.05f : walkedFolded > 0.4f, $"D walks the body with the phone folded, the arrows pick ({walkedFolded:F2} m)");
        Check(me.PhoneState == FootPlayer.PhoneFoldedState, "and it stays folded while walking");
        Shot("phone_3_quick.png");
        Save(phone.Screens.Cover, "phone_3_cover.png");

        // open: the hinge, the camera onto the screen, then the full-screen picture
        pressed = GameClock.Now;
        await Press(PlayerInput.Phone, 0);
        for (int i = 0; i < 100 && !phone.IsCovering; i++) await Wait(0.01);
        double opened = GameClock.Now - pressed;
        Check(phone.IsCovering && opened < 0.75, $"the second press ends open in {opened:F2} s (#1825)");
        Shot("phone_4_opening.png");
        if (me.PhoneInEyes)
        {
            // a suit (#2178): the lens swings round and holds on the eye, the reflection large; a picture every 0.15 s
            for (int i = 0; i < 16; i++)
            {
                Shot($"fursuit_phone_eyes/open_{i:D2}.png");
                Log($"eyes {i}: fold {me.PhoneFold:F2} cover {me.PhoneCover:F2} backdrop {me.PhoneBackdropShown:F2}");
                await Wait(0.15);
            }
            // the mouse on the reflection: the eye's middle is the screen's middle, a point off the eye is nothing
            if (me.PhoneEyeCentre is { } centre && me.CameraOrNull is { } lens)
            {
                var uv = me.PhoneScreenPoint(lens.UnprojectPosition(centre), out _);
                Check(uv is { } onEye && onEye.DistanceTo(new Vector2(0.5f, 0.5f)) < 0.08f, $"the mouse on the near eye's middle is the screen's middle ({uv?.ToString() ?? "none"})");
                Check(me.PhoneScreenPoint(new Vector2(5f, 5f), out _) == null, "a point off the eye is not on the screen");
                Check(me.PhoneBackdropShown >= 1f && me.PhoneBackdrop == 0f, "held counts as covered, with no black sheet over the world");
            }
            phone.Open(PhoneScreens.Page.Contacts);
            await Wait(0.8);
            Shot("fursuit_phone_eyes/contacts.png");
            phone.Open(PhoneScreens.Page.Home);
            await Wait(0.5);
        }
        await Wait(1.0);
        Check(phone.IsCovering, "Up again opens it and the screen covers the view");
        Check(phone.Screens.Shown == PhoneScreens.Page.Home, $"the first time it opens on Home ({phone.Screens.Shown})");
        Check(me.PhoneState == FootPlayer.PhoneOpenState, $"open on the wire (state {me.PhoneState})");
        if (Platform.IsTouch) Check(me.PhoneCover > 0f, $"touch: Home is seen square on, enlarged ({me.PhoneCover:F2})");
        else if (me.PhoneInEyes) Check(me.PhoneCover >= 1f, $"in a suit the lens is held on the eye ({me.PhoneCover:F2})");
        else Check(me.PhoneCover == 0f, "home is seen in the hands, not square on");
        // the cursor over the screen's middle: the ray lands exactly there; the viewmodel has no arm and no finger (the cursor is the pointer)
        var mid = GetViewport().GetVisibleRect().Size / 2f;
        var atWindow = WindowAt(me, new Vector2(0.5f, 0.5f), false);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = atWindow, GlobalPosition = atWindow });
        await Wait(0.4);
        Check(Platform.IsTouch || me.PhoneInEyes || phone.CursorUv is { } cu && cu.DistanceTo(new Vector2(0.5f, 0.5f)) < 0.03f && (me.PhonePointTip == null) == !me.ZoomsView,
            $"the cursor on the screen's middle: the ray lands there; a finger on the in-world phone in third person, none on the viewmodel in first (cursor at {phone.CursorUv?.ToString() ?? "none"}, mouse {mid})");
        Log($"finger: tip {me.PhonePointTip}, built {me.DrawnPoint}, body {me.GlobalPosition}, phone {me.PhoneModel?.GlobalPosition}");
        Shot("phone_5_open.png");
        Save(phone.Screens.Inner, "phone_5_open_screen.png");
        await Key(Godot.Key.Down, 0.4);
        Shot("phone_5b_swipe.png");

        // the Activities app, its own page on the phone
        phone.Open(PhoneScreens.Page.Activities);
        await Wait(0.6);
        Check(phone.Screens.Shown == PhoneScreens.Page.Activities, "the Activities app opens on the phone");
        Shot("phone_5c_activities.png");
        Save(phone.Screens.Inner, "phone_5c_activities_screen.png");
        await Key(Godot.Key.Escape, 0.4);
        Check(phone.Screens.Shown == PhoneScreens.Page.Home, "Esc goes back from an app to home (#1253)");
        phone.Open(PhoneScreens.Page.Contacts);
        await Wait(0.4);
        await Key(Godot.Key.Backspace, 0.4);
        Check(phone.Screens.Shown == PhoneScreens.Page.Home, "Backspace goes back too (#1253)");
        phone.Open(PhoneScreens.Page.Training);
        await Wait(0.4);
        await Key(Godot.Key.Escape, 0.4);
        Check(phone.IsOut && phone.Screens.Shown == PhoneScreens.Page.Activities, "Esc from Training goes up to Activities, it does not fold the phone (#1253)");
        await Key(Godot.Key.Escape, 0.4);
        Check(phone.IsOut && phone.Screens.Shown == PhoneScreens.Page.Home, "and once more to the home screen (#1253)");
        Check(phone.Screens.HomeTileCount == 6, $"the home screen has six apps ({phone.Screens.HomeTileCount}); Menu and Training live in Activities (#1253)");
        await ContactsChecks(phone);
        phone.Open(PhoneScreens.Page.Contacts);
        await Wait(0.4);
        await Hold(Godot.Key.Escape, PhoneController.StowHoldSeconds + 0.6);
        for (int i = 0; i < 30 && phone.IsOut; i++) await Wait(0.1);
        Check(!phone.IsOut, "holding Esc puts the phone away from any page (#1253)");
        await Press(PlayerInput.Phone, 1.0);
        phone.Open(PhoneScreens.Page.Home);
        await Wait(0.6);

        // the map is in the hands like every app (#1825): no dolly square on, no black behind, the world visible
        phone.Open(PhoneScreens.Page.Map);
        await Wait(1.5);
        if (Platform.IsTouch) Check(me.PhoneCover >= 1f && me.PhoneBackdropShown >= 1f, $"touch: the map is seen square on ({me.PhoneCover:F2}, {me.PhoneBackdropShown:F2})");
        else Check(me.PhoneCover == 0f && me.PhoneBackdropShown == 0f, $"the map is in the hands, the world shows ({me.PhoneCover:F2}, {me.PhoneBackdropShown:F2})");
        Shot("phone_5d_map.png");
        Save(phone.Screens.Inner, "phone_5d_map_screen.png");
        if (phone.MapUp) phone.Map.OpenDrawer(typing: false);
        await Wait(0.4);
        Check(phone.MapRowCount > 0 || !phone.Screens.HasPlaces, $"the Map lists places without typing ({phone.MapRowCount} rows) (#1253)");
        if (phone.MapUp) phone.Map.CloseDrawer();
        await Key(Godot.Key.Escape, 1.0);

        // the camera app: raised before the face, the lens out of its back; Enter shoots into the album
        phone.Open(PhoneScreens.Page.Camera);
        await Wait(1.0);
        Check(me.PhoneState == FootPlayer.PhoneCameraState, $"the camera app raises it (state {me.PhoneState}, arms {me.DrawnArmPose})");
        if (me.PhoneModel is { } raised)
        {
            float tilt = Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(raised.GlobalBasis.Z.Normalized().Y, -1f, 1f)));
            Check(Mathf.Abs(tilt - Mathf.RadToDeg(me.LookPitch)) < 12f, $"raised level with the view, the horizon level ({tilt:F0}° against a {Mathf.RadToDeg(me.LookPitch):F0}° pitch)");
        }
        Shot("phone_8_camera.png");
        // open on the camera app the body walks (#1149): W held carries it forward, the phone still up
        var still = me.GlobalPosition;
        await Hold(Godot.Key.W, 1.0);
        await Wait(0.3);
        Check(me.GlobalPosition.DistanceTo(still) > 0.5f, $"W walks with the camera app open ({me.GlobalPosition.DistanceTo(still):F2} m)");
        Check(me.PhoneState == FootPlayer.PhoneCameraState, $"and the camera app stays up (state {me.PhoneState})");
        await Key(Godot.Key.Enter, 1.5);
        Shoots(phone.LastPhoto != null && Items.PhotoStore.Has(phone.LastPhoto), $"Enter takes a photo into the album ({phone.LastPhoto})");
        Save(phone.Screens.Inner, "phone_8_camera_screen.png");

        // a selfie, the foldable's way: F turns the open phone round, the main camera films the player, the cover shows it
        string? first = phone.LastPhoto;
        await Key(Godot.Key.F, 2.5);
        if (me.SuitHead() is { } sh)
        {
            // where the selfie lens stands against the head (a suit's): distance, height above its centre, and how far its view is off the centre
            var lensAt = phone.Screens.Lens.GlobalPosition;
            var toHead = sh.Centre - lensAt;
            float off = Mathf.RadToDeg((-phone.Screens.Lens.GlobalBasis.Z).AngleTo(toHead));
            Log($"selfie lens: {toHead.Length():F2} m from the head centre, {lensAt.Y - sh.Centre.Y:+0.00;-0.00} m above it, view {off:F1} deg off it, fov {phone.Screens.Lens.Fov:F0}, head radius {sh.Radius:F2}, arm blend {me.PhoneFold:F2}");
        }
        Check(me.PhoneState == FootPlayer.PhoneSelfieState, $"F turns the phone round for a selfie (state {me.PhoneState})");
        Shot("phone_9_selfie.png");
        await Key(Godot.Key.Enter, 1.5);
        Shoots(phone.LastPhoto != null && phone.LastPhoto != first, $"Enter takes the selfie ({phone.LastPhoto})");
        if (phone.LastPhoto is { } selfie && Items.PhotoStore.Meta(selfie)?.Source is { Length: > 0 } src && Image.LoadFromFile(src) is { } taken)
        {
            float shot = (float)taken.GetWidth() / taken.GetHeight(), cover = PhoneModel.CoverSize.X / PhoneModel.CoverSize.Y;
            Check(Mathf.Abs(shot - cover) < 0.03f, $"the selfie is cropped to what the cover showed ({taken.GetWidth()}x{taken.GetHeight()}, {shot:F2} against {cover:F2})");
        }
        Save(phone.Screens.Cover, "phone_9_selfie_cover.png");
        await Key(Godot.Key.F, 0.8);
        Check(me.PhoneState == FootPlayer.PhoneCameraState, "F turns it back");

        // the camera's own buttons (#1253): zoom chips with the current lens lit, a focusable shutter and Selfie
        Check(phone.Screens.ShutterButton.FocusMode == Control.FocusModeEnum.All, "the shutter button can take focus");
        Check(phone.Screens.LitChip == 0 && phone.Screens.Zoom == 1f, "the 1x chip is lit to start with");
        phone.CameraTap(phone.Screens.ZoomChipUv(2));
        await Wait(0.2);
        Check(phone.Screens.Zoom == 5f && phone.Screens.LitChip == 2, $"a tap on the 5x chip zooms to 5x and lights it ({phone.Screens.Zoom}x, chip {phone.Screens.LitChip})");
        await Key(Godot.Key.Down, 0.2);
        Check(phone.Screens.Zoom == 2f && phone.Screens.LitChip == 1, $"Down steps the zoom and moves the lit chip ({phone.Screens.Zoom}x, chip {phone.Screens.LitChip})");
        phone.CameraTap(phone.Screens.ZoomChipUv(0));
        await Wait(0.2);
        Check(phone.Screens.Zoom == 1f && phone.Screens.LitChip == 0, "the 1x chip puts it back");
        // a finger on the picture itself does not shoot
        string? beforeTap = phone.LastPhoto;
        await FingerTap(me, new Vector2(0.3f, 0.5f), cover: false);
        await Wait(1.0);
        Check(phone.LastPhoto == beforeTap && !phone.Selfie, "a tap on the glass does not shoot (touch)");
        phone.CameraTap(phone.Screens.SelfieUv());
        await Wait(0.8);
        Check(phone.Selfie, "the Selfie button turns the phone round");
        await Key(Godot.Key.F, 0.8);
        Check(!phone.Selfie, "and F turns it back");
        await Key(Godot.Key.Escape, 0.8);
        Check(me.PhoneState == FootPlayer.PhoneOpenState, "Esc goes back to the home screen");

        // the Photos app: the shots, one opened, set as the home screen with the keys
        phone.Open(PhoneScreens.Page.Photos);
        await Wait(0.6);
        Check(phone.Screens.Shown == PhoneScreens.Page.Photos, "the Photos app opens");
        Shot("phone_10_photos.png");
        Save(phone.Screens.Inner, "phone_10_photos_screen.png");
        // the selfie key means nothing outside the camera app
        await Key(Godot.Key.F, 0.3);
        await Key(Godot.Key.Tab, 0.3);
        Check(!phone.Selfie && phone.Screens.Shown == PhoneScreens.Page.Photos, "F and Tab are not a selfie outside the camera");
        if (Rendered)
        {
            int count = phone.Screens.GridCount;
            Check(count >= 2, $"the album has the shots ({count})");
            Pad(JoyButton.RightShoulder);
            await Wait(0.3);
            Check(phone.Screens.GridFocus == count - 1, $"RB pages the grid down ({phone.Screens.GridFocus} of {count})");
            Pad(JoyButton.LeftShoulder);
            await Wait(0.3);
            Check(phone.Screens.GridFocus == 0, $"LB pages it back up ({phone.Screens.GridFocus})");
            await Key(Godot.Key.Enter, 0.5);
            Check(phone.Screens.Shown == PhoneScreens.Page.Photo, "Enter opens the newest photo");
            string? newest = phone.Screens.PhotoShown;
            await Key(Godot.Key.Right, 0.3);
            Check(phone.Screens.PhotoShown != newest && phone.Screens.PhotoShown != null, "Right shows the next photo");
            await Key(Godot.Key.Left, 0.3);
            Check(phone.Screens.PhotoShown == newest, "Left shows the previous one");
            Pad(JoyButton.RightShoulder);
            await Wait(0.3);
            Check(phone.Screens.PhotoShown != newest, "RB is next in the viewer");
            Pad(JoyButton.LeftShoulder);
            await Wait(0.3);
            Check(phone.Screens.PhotoShown == newest && phone.Screens.Shown == PhoneScreens.Page.Photo, "LB is previous");
            await Key(Godot.Key.Down, 0.3);
            Shot("phone_11_photo.png");
            Save(phone.Screens.Inner, "phone_11_photo_screen.png");
            await Key(Godot.Key.Enter, 0.5);
            Check(phone.Wallpapers.Home == phone.LastPhoto, $"set as the home screen ({phone.Wallpapers.Home})");
            await Key(Godot.Key.Escape, 0.4);
        }
        else Log("skip (headless: no shot to open or set as a wallpaper)");
        await Key(Godot.Key.Escape, 0.6);
        Shot("phone_12_home_wallpaper.png");

        // Esc on the curtain cancels a travel that has not jumped yet
        var stay = me.Global;
        Teleporter.Instance?.TeleportTo(stay.Moved(500, 0), "probe cancelled");
        await Wait(0.1);
        Check(phone.Screens.Shown == PhoneScreens.Page.Travel, "the curtain is up while the jump waits (#1253)");
        await Key(Godot.Key.Escape, 2.5);
        var stayed = me.Global;
        Check(Math.Abs(stay.OffsetTo(stayed).East) < 2 && phone.IsOut && phone.Screens.Shown == PhoneScreens.Page.Home, "Esc on the curtain cancels the travel and stays on the phone (#1253)");

        await FoldedFirstChecks(me, phone);
        if (me.PhoneInEyes) await EyesChecks(me, phone);
        else
        {
            await FramingChecks(me, phone);
            await ShoulderChecks(me, phone);
        }
        await PhoneKeyChecks(me, phone);
        await WalkingChecks(me, phone);
        await FingerChecks(me, phone);

        // travel while open: behind the phone once the world is dark, and the phone folds away there
        var from = me.GlobalPosition;
        var at = me.Global;
        Teleporter.Instance?.TeleportTo(at.Moved(300, 40), "probe east");
        await Wait(0.1);
        Check(me.Global.OffsetTo(at).East is > -2 and < 2, "the jump is held while the curtain comes down (#1825)");
        for (int i = 0; i < 1500 && Math.Abs(me.Global.OffsetTo(at).East) < 20; i++) await Wait(0.02);
        Check(Math.Abs(me.Global.OffsetTo(at).East) >= 20 && phone.TripBlack >= 1f, $"and runs only once the picture is black ({phone.TripBlack:F2}) (#1825, #2400)");
        await Wait(0.3);
        Shot("phone_6_travelling.png");
        Check(phone.TripRunning && phone.TripBlack >= 1f, "still black while the ground there streams in");
        for (int i = 0; i < 300 && phone.TripRunning; i++) await Wait(0.1);
        var moved = me.Global;
        Check(!phone.IsOut, "back in the pocket after the travel");
        var (offE, offN, _) = at.Moved(300, 40).OffsetTo(moved);
        var (movedE, movedN, _) = at.OffsetTo(moved);
        Check(Math.Abs(offE) < 5 && Math.Abs(offN) < 5, $"moved to the place ({movedE:F0}, {movedN:F0})");
        Check(me.PhoneState == FootPlayer.PhonePocketState, "pocket on the wire");
        Shot("phone_7_arrived.png");
        _ = from;

        // a teleport asked while folded waits for the screen, then goes behind it
        await Wait(0.5);
        await Press(PlayerInput.Phone, 1.0);
        var before = me.Global;
        Teleporter.Instance?.TeleportTo(before.Moved(-250, 0), "probe back");
        await Wait(0.15);
        var held = me.Global;
        var (heldE, _, _) = before.OffsetTo(held);
        Check(Math.Abs(heldE) < 2, $"held until the screen covers the view ({heldE:F1} m)");
        for (int i = 0; i < 300 && phone.TripRunning; i++) await Wait(0.1);
        var back = me.Global;
        var (backOff, _, _) = before.Moved(-250, 0).OffsetTo(back);
        var (backE, _, _) = before.OffsetTo(back);
        Check(Math.Abs(backOff) < 5, $"then moved behind it ({backE:F0} m)");
        Check(!phone.IsOut, "and put away");

        await MapChecks(me, phone);
        await HoloChecks(me, phone);

        // Esc puts a folded phone away
        await Press(PlayerInput.Phone, 1.0);
        await Key(Godot.Key.Down, 1.0);
        Check(!phone.IsOut, "Down puts the folded phone away");

        Log(_failed == 0 ? "RESULT: ok" : $"RESULT: FAIL {_failed}");
        GetTree().Quit(_failed == 0 ? 0 : 1);
    }

    /// <summary>A key held for <paramref name="seconds"/>, a screenshot taken half way (the body walking), then let go.</summary>
    private async Task HoldShot(Key key, double seconds, string shot)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
        await Wait(seconds * 0.5);
        Shot(shot);
        await Wait(seconds * 0.5);
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
    }

    private static void Mouse(MouseButton button, bool down) =>
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = button, Pressed = down });

    /// <summary>
    /// Folded first, then the last app (#1825): the second press opens on the app last used this session, a digit on the
    /// cover runs its tile straight into that app.
    /// </summary>
    private async Task FoldedFirstChecks(FootPlayer me, PhoneController phone)
    {
        phone.Open(PhoneScreens.Page.Contacts);
        await Wait(0.6);
        Check(phone.LastApp == PhoneScreens.Page.Contacts, $"the last app is the Contacts ({phone.LastApp})");
        phone.PutAway();
        for (int i = 0; i < 60 && phone.IsOut; i++) await Wait(0.1);
        Check(!phone.IsOut, "put away");
        double t0 = GameClock.Now;
        await Press(PlayerInput.Phone, 0);
        for (int i = 0; i < 100 && !phone.IsFolded; i++) await Wait(0.01);
        double folded = GameClock.Now - t0;
        Check(phone.IsFolded && me.PhoneState == FootPlayer.PhoneFoldedState && folded < 0.35, $"the first press comes out folded ({folded:F2} s)");
        t0 = GameClock.Now;
        await Press(PlayerInput.Phone, 0);
        for (int i = 0; i < 100 && !phone.IsCovering; i++) await Wait(0.01);
        double opened = GameClock.Now - t0;
        Check(phone.IsCovering && phone.Screens.Shown == PhoneScreens.Page.Contacts && opened < 0.75, $"the second press opens on the last app, the Contacts ({phone.Screens.Shown}, {opened:F2} s)");
        await Key(Godot.Key.Escape, 0.3);
        await Key(Godot.Key.Escape, 0.8);
        Check(phone.IsFolded, "Esc on Home folds it again");
        // a digit on the cover runs its tile straight into that app (2 is the Map)
        await Key(Godot.Key.Key2, 0.8);
        Check(phone.IsCovering && phone.Screens.Shown == PhoneScreens.Page.Map, $"a digit on the cover opens its app straight away ({phone.Screens.Shown})");
        Check(phone.LastApp == PhoneScreens.Page.Map, "and it becomes the last app");
        phone.Screens.ShowPage(PhoneScreens.Page.Home);
        await Wait(0.3);
    }

    /// <summary>
    /// The phone key is a letter and a toggle (#1825): pocket, folded, open on the last app, away; from any page; typed in the search it
    /// types; Up no longer takes it out. Folded the mouse looks with no button and no cursor, open the cursor shows, folding captures again.
    /// </summary>
    private async Task PhoneKeyChecks(FootPlayer me, PhoneController phone)
    {
        if (Platform.IsTouch) { Log("skip (touch has its pill)"); return; }
        if (phone.IsOut) { phone.PutAway(); for (int i = 0; i < 60 && phone.IsOut; i++) await Wait(0.1); }
        await Wait(0.3);
        Check(!phone.IsOut && MouseCapture.Mode == Input.MouseModeEnum.Captured, "in the pocket the mouse is captured");
        await Key(Godot.Key.Up, 0.5);
        Check(!phone.IsOut, "Up no longer takes the phone out of the pocket");
        await Key(Godot.Key.Y, 0.6);
        Check(phone.IsFolded, "Y takes it out folded");
        // folded: the mouse stays captured and turns the view with no button held
        Check(MouseCapture.Mode == Input.MouseModeEnum.Captured, "folded the mouse stays captured (no cursor)");
        float yaw = me.LookYaw;
        Input.ParseInputEvent(new InputEventMouseMotion { Relative = new Vector2(120, 0) });
        await Wait(0.2);
        Check(Mathf.Abs(Mathf.AngleDifference(yaw, me.LookYaw)) > 0.1f, "and a mouse motion turns the view with no button held");
        await Key(Godot.Key.Y, 0.7);
        Check(phone.IsCovering, "Y again opens it");
        Check(MouseCapture.Mode == Input.MouseModeEnum.Visible, "open the cursor shows");
        phone.Open(PhoneScreens.Page.Contacts);
        await Wait(0.4);
        await Key(Godot.Key.Y, 0.2);
        for (int i = 0; i < 60 && phone.IsOut; i++) await Wait(0.1);
        Check(!phone.IsOut, "Y a third time, from a page other than Home, puts it away");
        Check(MouseCapture.Mode == Input.MouseModeEnum.Captured, "and the mouse is captured again");
        // folding captures again
        await Key(Godot.Key.Y, 0.6);
        await Key(Godot.Key.Y, 0.7);
        Check(phone.IsCovering && MouseCapture.Mode == Input.MouseModeEnum.Visible, "out and open again, the cursor shows");
        phone.Screens.ShowPage(PhoneScreens.Page.Home);
        await Key(Godot.Key.Escape, 0.8);
        Check(phone.IsFolded && MouseCapture.Mode == Input.MouseModeEnum.Captured, "folded again, the mouse is captured");
        // the letter typed in the Map's search types, and does not put the phone away
        await Key(Godot.Key.Up, 0.7);
        phone.Open(PhoneScreens.Page.Map);
        await Wait(0.6);
        phone.FocusSearch();
        await Wait(0.3);
        Input.ParseInputEvent(new InputEventKey { Keycode = Godot.Key.Y, PhysicalKeycode = Godot.Key.Y, Unicode = 'y', Pressed = true });
        Input.ParseInputEvent(new InputEventKey { Keycode = Godot.Key.Y, PhysicalKeycode = Godot.Key.Y, Unicode = 'y', Pressed = false });
        await Wait(0.4);
        Check(phone.IsCovering && phone.SearchText.EndsWith('y'), $"Y typed in the search types and keeps the phone open ({phone.SearchText})");
        phone.Screens.ShowPage(PhoneScreens.Page.Home);
        await Wait(0.3);
    }

    /// <summary>The screen's four corners through the lens: its box as shares of the view, and whether all are inside it.</summary>
    private (float W, float H, float Left, float Right, float Top, float Bottom, bool Inside) ProjectScreen(FootPlayer me, bool cover)
    {
        var size = GetViewport().GetVisibleRect().Size;
        var cam = me.CameraOrNull;
        if (cam == null) return (0, 0, 0, 0, 0, 0, false);
        bool inside = true;
        var pts = new List<Vector2>();
        foreach (var uv in new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) })
        {
            var world = me.PhoneScreenToWorld(uv, cover, 0f) ?? Vector3.Zero;
            var at = cam.UnprojectPosition(world);
            inside &= !cam.IsPositionBehind(world) && at.X >= 0 && at.Y >= 0 && at.X <= size.X && at.Y <= size.Y;
            pts.Add(at);
        }
        float minX = pts.Min(q => q.X), maxX = pts.Max(q => q.X), minY = pts.Min(q => q.Y), maxY = pts.Max(q => q.Y);
        return ((pts[1] - pts[0]).Length() / size.X, (pts[2] - pts[0]).Length() / size.Y, minX / size.X, maxX / size.X, minY / size.Y, maxY / size.Y, inside);
    }

    private static void FindAll<T>(Node root, List<T> into) where T : Node
    {
        foreach (var child in root.GetChildren())
        {
            if (child is T t) into.Add(t);
            FindAll(child, into);
        }
    }

    /// <summary>The mouse ray lands on what is under the cursor: aim at a point of the screen in window pixels, read where the phone says it is.</summary>
    private async Task RayCheck(FootPlayer me, PhoneController phone, bool cover, string what)
    {
        var uv = new Vector2(0.3f, 0.4f);
        var at = WindowAt(me, uv, cover);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
        await Wait(0.2);
        var got = phone.CursorUv ?? new Vector2(-9, -9);
        Check(got.DistanceTo(uv) < 0.02f, $"{what}: the cursor's ray lands on the screen point aimed at ({got} for {uv})");
    }

    /// <summary>
    /// The framing (#1825): the phone is a viewmodel in the lower right of the view and the gameplay camera is not touched. Run at 16:9
    /// (1280 x 720, the strict shares), 4:3 and 21:9 (inside the view, clamped by height).
    /// </summary>
    private async Task FramingChecks(FootPlayer me, PhoneController phone)
    {
        if (Platform.IsTouch) { Log("skip (touch is seen square on)"); return; }
        var window = GetWindow();
        var oldSize = window.Size;
        foreach (var (w, h, name) in new[] { (1280, 720, "16:9"), (1024, 768, "4:3"), (1680, 720, "21:9") })
        {
            window.Size = new Vector2I(w, h);
            await Wait(0.5);
            Log($"view {GetViewport().GetVisibleRect().Size} for the {name} window {window.Size}");
            await FramingBody(me, phone, name, strict: name == "16:9");
        }
        window.Size = oldSize;
        await Wait(0.3);
    }

    private async Task FramingBody(FootPlayer me, PhoneController phone, string name, bool strict)
    {
        // the gameplay camera is not touched: the same transform and field of view in the pocket and with the phone open
        if (phone.IsOut) { phone.PutAway(); for (int i = 0; i < 60 && phone.IsOut; i++) await Wait(0.1); }
        await Wait(1.5);
        var cam = me.CameraOrNull!;
        var before = cam.GlobalTransform;
        float fovBefore = cam.Fov;
        phone.Screens.ShowPage(PhoneScreens.Page.Home);
        phone.Open(PhoneScreens.Page.Home);
        await Wait(1.5);
        float moved = cam.GlobalTransform.Origin.DistanceTo(before.Origin);
        float turned = cam.GlobalTransform.Basis.GetRotationQuaternion().AngleTo(before.Basis.GetRotationQuaternion());
        // third person: the camera comes over the shoulder onto the in-world phone (ShoulderChecks); first person keeps the corner phone and the same camera
        bool shoulder = me.ZoomsView;
        if (!shoulder)
            Check(moved < 0.02f && turned < 0.01f && Mathf.Abs(cam.Fov - fovBefore) < 0.01f,
                $"{name}: the gameplay camera is the same with the phone open ({moved:F3} m, {Mathf.RadToDeg(turned):F2} degrees, fov {fovBefore:F1} to {cam.Fov:F1})");
        var view = GetViewport().GetVisibleRect().Size;
        var home = ProjectScreen(me, cover: false);
        Log($"{name} open Home: width {home.W:P0}, left {home.Left:P0}, right {home.Right:P0}, top {home.Top:P0}, bottom {home.Bottom:P0}");
        bool centreClear = !(home.Left <= 0.5f && home.Right >= 0.5f && home.Top <= 0.5f && home.Bottom >= 0.5f);
        if (shoulder) Check(home.Inside && home.W * view.X >= 250f, $"{name}: open over the shoulder the screen is wholly in view, {home.W * view.X:F0} px wide ({home.W:P0})");
        else Check(home.Inside && centreClear && (strict ? home.W is > 0.38f and < 0.47f && home.Left > 0.5f : home.W is > 0.30f and < 0.47f),
            $"{name}: open the screen is wholly in view at {home.W:P0} of the width, from {home.Left:P0}, the view's centre clear");
        var hud = new List<PromptBar>();
        FindAll(GetTree().Root, hud);
        if (!shoulder) Check(hud.Count == 0 || hud.All(b => b.GetChildCount() == 0 || b.GetChild(0) is not Control c || !c.IsVisibleInTree()), "open, the corner key list is hidden");
        await RayCheck(me, phone, false, name + " open");
        if (!shoulder) Shot("phone_1825/framing_open_home_" + name.Replace(':', 'x') + ".png");
        phone.Open(PhoneScreens.Page.Map);
        await Wait(0.8);
        var map = ProjectScreen(me, cover: false);
        Check(map.Inside && (shoulder || map.Left > 0.4f), $"{name}: open on the Map the screen is wholly in view ({map.W:P0}, from {map.Left:P0})");
        phone.Open(PhoneScreens.Page.Home);   // leaves the big map too, where there is one (#1826)
        await Wait(1.0);
        // a click through real window coordinates on the focused tile opens its app
        if (phone.Screens.FocusUv() is { } tile)
        {
            var at = WindowAt(me, tile, false);
            Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
            await Wait(0.15);
            foreach (bool down in new[] { true, false })
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = at, GlobalPosition = at });
            await Wait(0.4);
            Check(phone.Screens.Shown != PhoneScreens.Page.Home, $"{name}: a mouse click on a Home tile through real window coordinates opens it ({phone.Screens.Shown})");
            phone.Screens.ShowPage(PhoneScreens.Page.Home);
            await Wait(0.3);
        }
        // folded
        await Key(Godot.Key.Escape, 1.5);
        Check(phone.IsFolded, $"{name}: folded again for the framing");
        var cov = ProjectScreen(me, cover: true);
        Log($"{name} folded: width {cov.W:P0}, height {cov.H:P0}, left {cov.Left:P0}, right {cov.Right:P0}, top {cov.Top:P0}, bottom {cov.Bottom:P0}");
        Check(cov.Inside && (strict ? cov.W is > 0.13f and < 0.17f && cov.H is > 0.38f and < 0.52f : cov.W is > 0.11f and < 0.17f),
            $"{name}: folded the cover is wholly in view, {cov.W:P0} wide and {cov.H:P0} high");
        // clear of the key list and the hand chip
        var boxes = new List<Rect2>();
        var bars = new List<PromptBar>();
        FindAll(GetTree().Root, bars);
        foreach (var bar in bars)
            if (bar.GetChildCount() > 0 && bar.GetChild(0) is Control lines && lines.IsVisibleInTree() && lines.Size.X > 1) boxes.Add(lines.GetGlobalRect());
        var chips = new List<Items.HandChip>();
        FindAll(GetTree().Root, chips);
        foreach (var chip in chips) if (chip.IsVisibleInTree()) boxes.Add(chip.GetGlobalRect());
        var phoneBox = new Rect2(cov.Left * view.X, cov.Top * view.Y, (cov.Right - cov.Left) * view.X, (cov.Bottom - cov.Top) * view.Y);
        Check(!boxes.Any(r => r.Intersects(phoneBox)), $"{name}: folded, the cover does not overlap the key list or the hand chip ({boxes.Count} boxes)");
        // folded the mouse is the view's, so the ray is read straight off the lens
        var aim = new Vector2(0.3f, 0.4f);
        var hit = me.PhoneScreenPoint(GetViewport().GetScreenTransform().AffineInverse() * WindowAt(me, aim, true), out bool onCover);
        Check(onCover && hit is { } h && h.DistanceTo(aim) < 0.02f, $"{name}: folded, a window point lands on the cover point aimed at ({hit} for {aim})");
        Shot("phone_1825/framing_folded_" + name.Replace(':', 'x') + ".png");
        phone.Screens.ShowPage(PhoneScreens.Page.Home);
        await Wait(0.3);
    }

    /// <summary>The body walks in every state, a held right button turns the view, back and put away have their keys, typing stands the body.</summary>
    private async Task WalkingChecks(FootPlayer me, PhoneController phone)
    {
        if (!phone.IsCovering) { phone.Open(PhoneScreens.Page.Home); await Wait(0.8); }
        if (!Platform.IsTouch)
        {
            // open on Home: W walks, on the Map too, the phone stays open
            var from = me.GlobalPosition;
            await HoldShot(Godot.Key.W, 1.0, "phone_1825/open_home_walking.png");
            Check(me.GlobalPosition.DistanceTo(from) > 0.5f && me.PhoneState == FootPlayer.PhoneOpenState, $"open on Home, W walks the body ({me.GlobalPosition.DistanceTo(from):F2} m), the phone stays open");
            phone.Open(PhoneScreens.Page.Map);
            await Wait(0.6);
            from = me.GlobalPosition;
            await HoldShot(Godot.Key.S, 1.0, "phone_1825/open_map_walking.png");
            Check(me.GlobalPosition.DistanceTo(from) > 0.4f && phone.Screens.Shown == PhoneScreens.Page.Map, $"open on the Map, S walks the body ({me.GlobalPosition.DistanceTo(from):F2} m)");
            await Wait(0.2);

            // the held right button captures the mouse and turns the view; let go, the cursor is back
            phone.Open(PhoneScreens.Page.Contacts);
            await Wait(0.5);
            float yaw = me.LookYaw;
            Check(MouseCapture.Mode == Input.MouseModeEnum.Visible, "open, the cursor shows");
            Mouse(MouseButton.Right, true);
            await Wait(0.15);
            Check(MouseCapture.Mode == Input.MouseModeEnum.Captured, "the right button held captures the mouse");
            Input.ParseInputEvent(new InputEventMouseMotion { Relative = new Vector2(120, 0) });
            await Wait(0.2);
            float turned = Mathf.Abs(Mathf.AngleDifference(yaw, me.LookYaw));
            Check(turned > 0.1f, $"and turns the view ({Mathf.RadToDeg(turned):F0} degrees)");
            Check(phone.Screens.Shown == PhoneScreens.Page.Contacts, "the right button is not Back any more");
            Mouse(MouseButton.Right, false);
            await Wait(0.15);
            Check(MouseCapture.Mode == Input.MouseModeEnum.Visible, "let go, the cursor is back");
            Input.ParseInputEvent(new InputEventMouseMotion { Relative = new Vector2(120, 0) });
            await Wait(0.2);
            Check(Mathf.Abs(Mathf.AngleDifference(yaw, me.LookYaw)) - turned < 0.01f, "the mouse no longer turns the view once the cursor is back");
        }

        // back: Esc and Backspace (checked above), the mouse's fourth button
        phone.Open(PhoneScreens.Page.Contacts);
        await Wait(0.4);
        Mouse(MouseButton.Xbutton1, true);
        Mouse(MouseButton.Xbutton1, false);
        await Wait(0.4);
        Check(phone.Screens.Shown == PhoneScreens.Page.Home && phone.IsCovering, "the mouse's fourth button goes back");

        if (!Platform.IsTouch)
        {
            // typing in the Map's search: letters type, the body stands
            phone.Open(PhoneScreens.Page.Map);
            await Wait(0.6);
            phone.FocusSearch();
            await Wait(0.3);
            var from = me.GlobalPosition;
            foreach (var (key, ch) in new[] { (Godot.Key.W, 'w'), (Godot.Key.A, 'a'), (Godot.Key.S, 's'), (Godot.Key.D, 'd') })
            {
                Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = ch, Pressed = true });
                await Wait(0.3);
                Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = ch, Pressed = false });
            }
            Check(me.GlobalPosition.DistanceTo(from) < 0.1f, $"typing W A S D in the search does not walk the body ({me.GlobalPosition.DistanceTo(from):F2} m)");
            Check(phone.SearchText == "wasd", $"the letters were typed ({phone.SearchText})");
            await Key(Godot.Key.Escape, 0.4);
            phone.Screens.ShowPage(PhoneScreens.Page.Home);
            await Wait(0.3);
            from = me.GlobalPosition;
            await Hold(Godot.Key.W, 0.8);
            Check(me.GlobalPosition.DistanceTo(from) > 0.3f, "and the body walks again once the box is left");

            // a sprint start puts the phone away, as it holsters an item
            foreach (var k in new[] { Godot.Key.W, Godot.Key.Shift })
                Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = true });
            for (int i = 0; i < 40 && phone.IsOut; i++) await Wait(0.1);
            foreach (var k in new[] { Godot.Key.Shift, Godot.Key.W })
                Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = false });
            Check(!phone.IsOut, "a sprint start puts the phone away");
            await Wait(0.5);
            await Press(PlayerInput.Phone, 1.0);
            phone.Open(PhoneScreens.Page.Home);
            await Wait(0.8);
        }
    }

    /// <summary>
    /// <c>--phonecheck --gloveshots</c> (#2178, windowed, in a suit): the phone out, folded then open, with a camera of the probe's own
    /// standing in front of the player (the paw on its strap, the human hand on the phone), a close-up of the paw, and the phone put away
    /// with the paw back on; the player's own view too. Pictures in <c>test_output/fursuit_glove/</c>.
    /// </summary>
    private async Task GloveShots(FootPlayer me, PhoneController phone)
    {
        string tag = CmdArgs.Has("--view") && System.Array.IndexOf(OS.GetCmdlineUserArgs(), "first") >= 0 ? "first" : "third";
        void Look(Vector3 offset, float aimDown, string file)
        {
            var eye = me.CameraOrNull;
            var target = me.PhoneModel is { Visible: true } m ? m.GlobalPosition : me.GlobalPosition + Vector3.Up * 1.2f;
            var basis = me.GlobalBasis;
            var cam = new Camera3D { Fov = 40f };
            AddChild(cam);
            cam.GlobalPosition = target + basis * offset;
            cam.LookAt(target + Vector3.Down * aimDown, Vector3.Up);
            cam.MakeCurrent();
            _shotCam = cam;
            _shotEye = eye;
        }
        async Task Take(string file)
        {
            await Wait(0.25);
            Shot($"fursuit_glove/{tag}_{file}.png");
            if (_shotCam != null) { _shotCam.ClearCurrent(); _shotCam.QueueFree(); _shotCam = null; }
            _shotEye?.MakeCurrent();
        }
        Shot($"fursuit_glove/{tag}_0_paws_on_own_view.png");
        Look(new Vector3(0.9f, 0.25f, -1.5f), 0.12f, "");
        await Take("1_paws_on");
        await Press(PlayerInput.Phone, 0.3);
        await Wait(0.9);
        Shot($"fursuit_glove/{tag}_2_folded_own_view.png");
        Log($"paws off: left {me.GlovesOff.X:F2} right {me.GlovesOff.Y:F2}");
        Look(new Vector3(0.9f, 0.25f, -1.5f), 0.12f, "");
        await Take("3_folded");
        Look(new Vector3(0.45f, -0.05f, -0.65f), 0.14f, "");
        await Take("4_folded_closeup");
        Look(new Vector3(-0.7f, 0.1f, -0.7f), 0.1f, "");
        await Take("4b_folded_closeup_left");
        await Press(PlayerInput.Phone, 0.25);
        await Wait(1.6);
        Shot($"fursuit_glove/{tag}_5_open_own_view.png");
        Look(new Vector3(0.9f, 0.25f, -1.5f), 0.12f, "");
        await Take("6_open");
        Look(new Vector3(0.5f, -0.1f, -0.7f), 0.15f, "");
        await Take("7_open_closeup");
        await Hold(Godot.Key.Escape, PhoneController.StowHoldSeconds + 0.6);
        for (int i = 0; i < 30 && phone.IsOut; i++) await Wait(0.1);
        await Wait(0.8);
        Log($"away: paws off left {me.GlovesOff.X:F2} right {me.GlovesOff.Y:F2}");
        Look(new Vector3(0.9f, 0.25f, -1.5f), 0.0f, "");
        await Take("8_away_paws_on");
        Log(_failed == 0 ? "RESULT: ok" : $"RESULT: FAIL {_failed}");
        GetTree().Quit(0);
    }

    private Camera3D? _shotCam, _shotEye;
    private bool _frameHead;

    /// <summary>A camera of the probe's own at <paramref name="offset"/> (in the player's frame) from the phone, looking a little below it.</summary>
    private void OwnCamera(FootPlayer me, Vector3 offset, float aimDown, float fov = 40f)
    {
        _shotEye = me.CameraOrNull;
        var target = me.PhoneModel is { Visible: true } m ? m.GlobalPosition : me.GlobalPosition + Vector3.Up * 1.2f;
        // a suit on the stick: the head and the phone together, not the phone alone
        if (_frameHead && me.SuitHead() is { } suitHead) target = (target + suitHead.Centre) * 0.5f;
        var cam = new Camera3D { Fov = fov };
        AddChild(cam);
        cam.GlobalPosition = target + me.GlobalBasis * offset;
        cam.LookAt(target + Vector3.Down * aimDown, Vector3.Up);
        cam.MakeCurrent();
        _shotCam = cam;
    }

    private void DropOwnCamera()
    {
        if (_shotCam != null) { _shotCam.ClearCurrent(); _shotCam.QueueFree(); _shotCam = null; }
        _shotEye?.MakeCurrent();
    }

    /// <summary>
    /// <c>--phonecheck --stickshots</c> (#2178, windowed, in a suit): the camera app, then a selfie on the stick: pictures while it comes out and
    /// extends, the stick extended with the phone in its clamp seen from the front and side, the selfie taken (the lens is the phone), the stick
    /// going back and gone. Pictures in <c>test_output/fursuit_glove/selfie_stick/</c>; the numbers in <c>[phonecheck] stick</c> lines.
    /// </summary>
    /// <summary>Logs where the lens really is against the head: distance, the head's angular radius and the lens's vertical view.</summary>
    private void LensAt(FootPlayer me, PhoneController phone, string what)
    {
        if (me.SuitHead() is not { } head || phone.Screens.Lens is not { } lens) return;
        float d = head.Centre.DistanceTo(lens.GlobalPosition);
        Log($"lens {what}: progress {me.SelfieStickProgress:F2}, {d:F2} m from the head centre, head {Mathf.RadToDeg(Mathf.Asin(Mathf.Min(1f, head.Radius / d))):F1} deg of {lens.Fov / 2f:F1}, tip {me.SelfieStick?.TipLength:F2} m");
    }

    private async Task StickShots(FootPlayer me, PhoneController phone)
    {
        const string dir = "fursuit_glove/selfie_stick/";
        void Report(string what)
        {
            var s = me.SelfieStick;
            Log($"stick {what}: progress {me.SelfieStickProgress:F2}, shown {s?.Visible}, tip {s?.TipLength:F2} m, phone {me.PhoneModel?.GlobalPosition}, state {me.PhoneState}, paws {me.GlovesOff}");
        }
        await Press(PlayerInput.Phone, 0.3);
        phone.Open(PhoneScreens.Page.Camera);
        await Wait(1.2);
        Shot(dir + "0_camera_app.png");
        Report("before");
        await Key(Godot.Key.F, 0.0);
        _frameHead = true;
        foreach (float at in new[] { 0.12f, 0.12f, 0.12f, 0.12f })
        {
            await Wait(at);
            LensAt(me, phone, "extend");
            OwnCamera(me, new Vector3(2.0f, 0.3f, -2.4f), 0.0f, 50f);
            await Wait(0.06);
            Shot(dir + $"1_extending_{Time.GetTicksMsec() % 100000}.png");
            DropOwnCamera();
            Report("mid");
        }
        for (int i = 0; i < 40 && me.SelfieStickProgress < 1f; i++) { await Wait(0.1); LensAt(me, phone, "settling"); }
        await Wait(0.8);
        LensAt(me, phone, "done");
        Check(me.PhoneState == FootPlayer.PhoneSelfieState, $"F turns the phone round for a selfie (state {me.PhoneState})");
        Report("out");
        Check(me.SelfieStick is { Visible: true } && me.SelfieStickProgress >= 1f, "the stick is out and extended");
        if (me.SuitHead() is { } head && phone.Screens.Lens is { } lens)
        {
            var toHead = head.Centre - lens.GlobalPosition;
            Log($"stick lens: {toHead.Length():F2} m from the head centre, head radius {head.Radius:F2}, fov {lens.Fov:F0}, phone to lens {lens.GlobalPosition.DistanceTo(me.PhoneModel!.GlobalPosition):F2} m");
        }
        Shot(dir + "2_selfie_own_view.png");
        OwnCamera(me, new Vector3(2.0f, 0.3f, -2.4f), 0.0f, 50f);
        await Wait(0.3);
        Shot(dir + "3_third_front_right.png");
        DropOwnCamera();
        OwnCamera(me, new Vector3(-3.0f, 0.3f, -0.4f), 0.0f, 50f);
        await Wait(0.3);
        Shot(dir + "4_third_side.png");
        DropOwnCamera();
        OwnCamera(me, new Vector3(0.5f, 0.1f, -0.8f), 0.0f, 40f);
        await Wait(0.3);
        Shot(dir + "5_clamp_closeup.png");
        DropOwnCamera();
        Save(phone.Screens.Cover, dir + "6_selfie_cover.png");
        string? before = phone.LastPhoto;
        await Key(Godot.Key.Enter, 1.5);
        if (phone.LastPhoto is { } selfie && selfie != before && Items.PhotoStore.Meta(selfie)?.Source is { Length: > 0 } src && Image.LoadFromFile(src) is { } taken)
        {
            string path = ProjectSettings.GlobalizePath("res://test_output/" + dir + "7_selfie_photo.png");
            DirAccess.MakeDirRecursiveAbsolute(path.GetBaseDir());
            taken.SavePng(path);
            Log($"photo {path}");
        }
        else Log("no selfie photo");
        await Key(Godot.Key.F, 0.0);
        foreach (float at in new[] { 0.12f, 0.12f, 0.12f })
        {
            await Wait(at);
            OwnCamera(me, new Vector3(2.0f, 0.3f, -2.4f), 0.0f, 50f);
            await Wait(0.06);
            Shot(dir + $"8_retracting_{Time.GetTicksMsec() % 100000}.png");
            DropOwnCamera();
            Report("back");
        }
        await Wait(1.2);
        Report("after");
        Check(me.SelfieStick is not { Visible: true }, "the stick is hidden again");
        OwnCamera(me, new Vector3(2.0f, 0.3f, -2.4f), 0.0f, 50f);
        await Wait(0.3);
        Shot(dir + "9_stick_gone.png");
        DropOwnCamera();
        Log(_failed == 0 ? "RESULT: ok" : $"RESULT: FAIL {_failed}");
        GetTree().Quit(_failed == 0 ? 0 : 1);
    }

    /// <summary>
    /// <c>--phonecheck --emoteshots [dir]</c> (#2342, windowed, in a suit or not): the phone opened just after singing (own view and from in front), then
    /// emotes in a selfie with a face picked: each from in front, in the player's own view and as the picture taken. In <c>test_output/dance/</c> or the folder named.
    /// </summary>
    private async Task EmoteShots(FootPlayer me, PhoneController phone)
    {
        string dir = CmdArgs.Value("--emoteshots") is { Length: > 0 } to ? $"dance/{to}/" : "dance/";
        async Task From(Vector3 offset, string file)
        {
            OwnCamera(me, offset, 0.25f, 50f);
            await Wait(0.1);
            Shot(dir + file);
            DropOwnCamera();
            await Wait(0.1);
        }
        me.DanceId = FootPlayer.SingDanceId;
        await Wait(2);
        Shot(dir + "1_singing.png");
        await Press(PlayerInput.Phone, 0.1);
        await Wait(1.2);
        Shot(dir + "2_phone_after_song.png");
        await From(new Vector3(0.9f, 0.25f, -1.8f), "2_phone_after_song_front.png");
        phone.Open();
        await Wait(1.5);
        Shot(dir + "3_open_after_song.png");
        phone.Open(PhoneScreens.Page.Camera);
        await Wait(1.5);
        await Key(Godot.Key.F, 0.0);
        await Wait(2.5);
        foreach (var (emote, face) in new[] { ("Wave", Avatar.Face.FaceExpression.Proud), ("Floss", Avatar.Face.FaceExpression.Love), ("Griddy", Avatar.Face.FaceExpression.Wink), ("Cheer", Avatar.Face.FaceExpression.Joy), ("Fist pump", Avatar.Face.FaceExpression.Neutral) })
        {
            me.DanceId = FootPlayer.EmoteDanceBase + Avatar.HumanMeshBuilder.EmoteIndex(emote);
            me.SetHeldFace(face);
            await Wait(1.3);
            string name = $"4_{emote.Replace(' ', '_').ToLowerInvariant()}";
            await From(new Vector3(1.7f, 0.3f, -2.4f), name + "_front.png");
            await From(new Vector3(-1.4f, 0.2f, -1.9f), name + "_left.png");
            Shot(dir + name + "_own_view.png");
            string? before = phone.LastPhoto;
            await Key(Godot.Key.Enter, 1.5);
            Check(phone.LastPhoto != before && me.PhoneState == FootPlayer.PhoneSelfieState && me.DanceId != 0, $"{emote}: taken, the selfie still up and the emote on");
            if (phone.LastPhoto is { } shot && Items.PhotoStore.Meta(shot)?.Source is { Length: > 0 } src && Image.LoadFromFile(src) is { } taken)
                taken.SavePng(ProjectSettings.GlobalizePath("res://test_output/" + dir + name + "_photo.png"));
        }
        Log(_failed == 0 ? "RESULT: ok" : $"RESULT: FAIL {_failed}");
        GetTree().Quit(_failed == 0 ? 0 : 1);
    }

    /// <summary>The window pixels where uv (0..1) of the inner or cover screen is, as a parsed event wants them.</summary>
    private Vector2 WindowAt(FootPlayer me, Vector2 uv, bool cover)
    {
        // in a suit's eyes the screen is the reflection: where the eye shows that point
        if (!cover && me.PhoneInEyes && me.PhoneEyeWindowOf(uv) is { } inEye) return GetViewport().GetScreenTransform() * inEye;
        var world = me.PhoneScreenToWorld(uv, cover, 0f) ?? Vector3.Zero;
        var canvas = me.CameraOrNull?.UnprojectPosition(world) ?? Vector2.Zero;
        return GetViewport().GetScreenTransform() * canvas;
    }

    /// <summary>A finger (the mouse Godot emulates from a touch): down at uv, dragged <paramref name="move"/> millimetres, up.</summary>
    private async Task FingerTap(FootPlayer me, Vector2 uv, bool cover, Vector2 move = default)
    {
        float s = GetViewport().GetScreenTransform().X.Length();
        float mm = TouchControls.MeasureScreen(GetViewport(), GetViewport().GetVisibleRect().Size).PxPerMm * s;
        var from = WindowAt(me, uv, cover);
        void Send(InputEvent e) => Input.ParseInputEvent(e);
        Send(new InputEventMouseMotion { Device = (int)InputEvent.DeviceIdEmulation, Position = from, GlobalPosition = from });
        Send(new InputEventMouseButton { Device = (int)InputEvent.DeviceIdEmulation, ButtonIndex = MouseButton.Left, Pressed = true, Position = from, GlobalPosition = from });
        await Wait(0.05);
        foreach (float f in new[] { 0.5f, 1f })
        {
            var at = from + move * mm * f;
            Send(new InputEventMouseMotion { Device = (int)InputEvent.DeviceIdEmulation, Position = at, GlobalPosition = at, ButtonMask = MouseButtonMask.Left });
            await Wait(0.03);
        }
        var end = from + move * mm;
        Send(new InputEventMouseButton { Device = (int)InputEvent.DeviceIdEmulation, ButtonIndex = MouseButton.Left, Pressed = false, Position = end, GlobalPosition = end });
        await Wait(0.3);
    }

    private static void Pad(JoyButton button)
    {
        foreach (bool down in new[] { true, false })
            Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = button, Pressed = down });
    }

    /// <summary>A finger counts in millimetres (#1253): 2 mm of wobble is still a tap, 10 mm sideways is Back; Photo pages sideways.</summary>
    private async Task FingerChecks(FootPlayer me, PhoneController phone)
    {
        phone.Screens.ShowPage(PhoneScreens.Page.Home);
        await Wait(0.5);
        if (phone.Screens.FocusUv() is not { } tile) { Log("skip (no focused tile to touch)"); return; }
        await FingerTap(me, tile, cover: false, new Vector2(1.2f, 0.6f));
        Check(phone.Screens.Shown == PhoneScreens.Page.Map, $"a finger that wobbles 1.3 mm still taps the tile ({phone.Screens.Shown})");
        await FingerTap(me, new Vector2(0.5f, 0.5f), cover: false, new Vector2(6f, 0f));
        Check(phone.Screens.Shown == PhoneScreens.Page.Map, $"a 6 mm sideways stroke is not Back ({phone.Screens.Shown})");
        await FingerTap(me, new Vector2(0.5f, 0.5f), cover: false, new Vector2(12f, 0f));
        if (phone.MapUp)
        {
            // the pointer is the big map's (#1826): a swipe over it pans, Back is Esc, button 4 or the chevron
            Check(phone.Screens.Shown == PhoneScreens.Page.Map, $"over the big map a swipe pans it, it is not Back ({phone.Screens.Shown})");
            await Key(Godot.Key.Escape, 0.5);
        }
        else Check(phone.Screens.Shown == PhoneScreens.Page.Home, $"a 12 mm swipe right is Back ({phone.Screens.Shown})");
        if (!Rendered) return;
        phone.Screens.ShowPage(PhoneScreens.Page.Photos);
        await Wait(0.4);
        if (phone.Screens.GridCount < 2) return;
        await Key(Godot.Key.Enter, 0.4);
        string? first = phone.Screens.PhotoShown;
        await FingerTap(me, new Vector2(0.5f, 0.5f), cover: false, new Vector2(-12f, 0f));
        Check(phone.Screens.Shown == PhoneScreens.Page.Photo && phone.Screens.PhotoShown != first, "a swipe left in the viewer is the next photo, not Back");
        await FingerTap(me, new Vector2(0.5f, 0.5f), cover: false, new Vector2(12f, 0f));
        Check(phone.Screens.Shown == PhoneScreens.Page.Photo && phone.Screens.PhotoShown == first, "a swipe right is the previous one");
        phone.Screens.ShowPage(PhoneScreens.Page.Home);
        await Wait(0.3);
    }

    /// <summary>Headless draws no frame, so the camera has nothing to shoot: its checks run windowed only (as the Polaroid's).</summary>
    private static bool Rendered => DisplayServer.GetName() != "headless";

    private void Shoots(bool ok, string what)
    {
        if (Rendered) Check(ok, what);
        else Log($"skip (headless: no frame to shoot): {what}");
    }

    /// <summary>Contacts (#1253): one row per player, a sheet of four asks, Cancel first in a confirm, a result line that stays.</summary>
    private async Task ContactsChecks(PhoneController phone)
    {
        var screens = phone.Screens;
        var sent = new List<string>();
        void Sent(string c) => sent.Add(c);
        screens.CommandPicked += Sent;
        screens.TestPeople = new List<string> { "Anna", "Ben" };
        phone.Open(PhoneScreens.Page.Contacts);
        await Wait(0.4);
        Check(screens.ContactRowCount == 2, $"Contacts has one row per player ({screens.ContactRowCount})");
        Check(screens.ContactsFocus?.StartsWith("Anna") == true && screens.ContactsFocus.Contains("Online"), $"a row shows name and status ({screens.ContactsFocus})");
        await Key(Godot.Key.Enter, 0.3);
        Check(screens.ContactsSheetOpen && screens.ContactsFocus == "Go to", $"Enter opens the sheet on Go to ({screens.ContactsFocus})");
        await Key(Godot.Key.Down, 0.2); await Key(Godot.Key.Down, 0.2); await Key(Godot.Key.Down, 0.2);
        Check(screens.ContactsFocus == "Fight", $"the sheet has Go to, Bring here, Party invite, Fight ({screens.ContactsFocus})");
        await Key(Godot.Key.Enter, 0.3);
        Check(screens.ContactsConfirmOpen && screens.ContactsFocus == "Cancel" && sent.Count == 0, $"Fight asks first, Cancel focused, nothing sent ({screens.ContactsFocus}, {sent.Count} sent)");
        await Key(Godot.Key.Enter, 0.3);
        Check(screens.ContactsSheetOpen && !screens.ContactsConfirmOpen && sent.Count == 0, "Cancel goes back to the sheet, nothing sent");
        await Key(Godot.Key.Escape, 0.3);
        Check(!screens.ContactsSheetOpen && phone.Screens.Shown == PhoneScreens.Page.Contacts, "Esc closes the sheet, the list stays");
        await Key(Godot.Key.Enter, 0.3);
        await Key(Godot.Key.Down, 0.2); await Key(Godot.Key.Down, 0.2);
        await Key(Godot.Key.Enter, 0.3);
        Check(sent.Count == 1 && sent[0] == "/party invite Anna", $"Party invite sends the party command ({string.Join("|", sent)})");
        Check(screens.ContactsResult.StartsWith("Party invite · Anna"), $"the result line stays after the action ({screens.ContactsResult})");
        screens.OnResolved("party", "Anna", "declined");
        Check(screens.ContactsResult == "Party invite · Anna: Declined", $"Declined shows ({screens.ContactsResult})");
        screens.OnResolved("party", "Anna", "lapsed");
        Check(screens.ContactsResult.EndsWith("Timed out"), $"Timed out shows ({screens.ContactsResult})");
        screens.OnResolved("party", "Anna", "accepted");
        Check(screens.ContactsResult.EndsWith("Accepted"), $"Accepted shows ({screens.ContactsResult})");
        await Key(Godot.Key.Down, 0.2);
        await Key(Godot.Key.Enter, 0.3);
        await Key(Godot.Key.Down, 0.2);
        await Key(Godot.Key.Enter, 0.3);
        await Key(Godot.Key.Down, 0.2);
        await Key(Godot.Key.Enter, 0.3);
        Check(sent.Count == 2 && sent[1] == "/tphere Ben", $"Bring here confirmed sends /tphere ({string.Join("|", sent)})");
        await Key(Godot.Key.Escape, 0.3);
        Check(phone.Screens.Shown == PhoneScreens.Page.Home, "Esc on the list still goes home");
        screens.CommandPicked -= Sent;
        screens.TestPeople = null;
    }

    private async Task Press(string action, double after)
    {
        foreach (bool down in new[] { true, false })
            Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = down });
        await Wait(after);
    }

    private async Task Key(Key key, double after)
    {
        foreach (bool down in new[] { true, false })
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down });
        await Wait(after);
    }

    private async Task Hold(Key key, double seconds)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
        await Wait(seconds);
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
    }

    private async Task Wheel(MouseButton button, bool shift, double after, bool alt = false)
    {
        foreach (bool down in new[] { true, false })
            Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = button, Pressed = down, ShiftPressed = shift, AltPressed = alt });
        await Wait(after);
    }

    /// <summary>
    /// The hotbar's wheel and the holster (#1369): Alt + wheel steps the slot (the plain wheel, Shift or not, does not),
    /// the number of the slot in hand puts its item away and takes it out, the holster key does the same, Use draws
    /// and uses, and an item left alone for 8 s goes away by itself. A holstered hand reads as empty to the other peers.
    /// </summary>
    private async Task HolsterChecks(FootPlayer me)
    {
        if (Items.ItemController.Instance is not { } items) { Log("skip (no items)"); return; }
        var inv = items.Inventory;
        int slot = -1;
        for (int i = 0; i < Items.Inventory.HotbarSize && slot < 0; i++) if (!inv[i].IsEmpty) slot = i;
        if (slot < 0) { Log("skip (empty hotbar)"); return; }
        GameSettings.Current.AutoHolster = true;
        inv.Select(slot);
        await Wait(0.3);
        Check(me.HeldItemId != 0 && !inv.Holstered, $"slot {slot + 1} is in hand ({me.HeldItemId})");

        int before = inv.Selected;
        await Wheel(MouseButton.WheelDown, shift: false, 0.2);
        await Wheel(MouseButton.WheelDown, shift: true, 0.2);
        Check(inv.Selected == before, $"the plain wheel, Shift or not, does not step the hotbar ({before} -> {inv.Selected})");
        await Wheel(MouseButton.WheelDown, shift: false, 0.2, alt: true);
        Check(inv.Selected == (before + 1) % Items.Inventory.HotbarSize, $"Alt + wheel steps it ({before} -> {inv.Selected})");
        await Wheel(MouseButton.WheelUp, shift: false, 0.2, alt: true);
        Check(inv.Selected == before, $"Alt + wheel up steps back ({inv.Selected})");

        await Key(Godot.Key.Key1 + slot, 0.3);
        Check(inv.Holstered && me.HeldItemId == 0, $"the number of the slot in hand holsters it: the hand is empty ({me.HeldItemId})");
        await Key(Godot.Key.Key1 + slot, 0.3);
        Check(!inv.Holstered && me.HeldItemId != 0, $"and again draws it ({me.HeldItemId})");
        await Press(PlayerInput.Holster, 0.3);
        Check(inv.Holstered && me.HeldItemId == 0, "the holster key puts it away");
        items.ForceAim = true;
        await Wait(0.2);
        items.ForceAim = false;
        Check(!inv.Holstered, "Aim draws it");
        inv.SetHolstered(true);
        await Press(PlayerInput.UseItem, 0.1);
        Check(!inv.Holstered, "Use draws it (and uses it on the same press)");
        inv.SetHolstered(true);
        await Press(PlayerInput.NextItem, 0.3);
        Check(!inv.Holstered, "picking another slot draws");
        inv.Select(slot);
        await Wait(0.3);

        double t0 = GameClock.Now;
        while (!inv.Holstered && GameClock.Now - t0 < 12) await Wait(0.2);
        double idle = GameClock.Now - t0;
        Check(inv.Holstered && idle is > 7.0 and < 10.0, $"left alone, it is holstered after about 8 s ({idle:F1} s)");
        Check(me.HeldItemId == 0, "and replicated as an empty hand");
        // no item type is exempt: a hammer left alone goes away too
        var keep = inv[slot];
        int hamSlot = (slot + 1) % Items.Inventory.HotbarSize;
        var keepHam = inv[hamSlot];
        inv.Put(hamSlot, new Items.ItemStack(Items.ItemId.Hammer, 1));
        inv.Select(hamSlot);
        await Wait(0.3);
        t0 = GameClock.Now;
        while (!inv.Holstered && GameClock.Now - t0 < 12) await Wait(0.2);
        idle = GameClock.Now - t0;
        Check(inv.Holstered && idle is > 7.0 and < 10.0, $"a hammer (once exempt) is holstered after about 8 s too ({idle:F1} s)");

        // a new sprint start holsters at once; drawing on the run stays out; the next sprint holsters again
        inv.Select(hamSlot);
        await Wait(0.3);
        Check(!inv.Holstered, "hammer in hand before the sprint");
        Input.ActionPress(PlayerInput.MoveForward);
        Input.ActionPress(PlayerInput.Sprint);
        for (double w0 = GameClock.Now; !me.SprintIntent && GameClock.Now - w0 < 2;) await Wait(0.1);
        await Wait(0.3);
        Check(me.SprintIntent && inv.Holstered && me.HeldItemId == 0, "starting a sprint puts the item in the pocket");
        await Wait(0.5);
        Check(inv.Holstered, "and it is not drawn back by itself");
        await Press(PlayerInput.UseItem, 0.1);
        await Wait(0.5);
        Check(!inv.Holstered && me.SprintIntent, "Use draws it on the run, and it stays out while the sprint goes on");
        Input.ActionRelease(PlayerInput.Sprint);
        await Wait(0.3);
        Input.ActionPress(PlayerInput.Sprint);
        await Wait(0.4);
        Check(inv.Holstered, "a NEW sprint holsters again");
        Input.ActionRelease(PlayerInput.Sprint);
        Input.ActionRelease(PlayerInput.MoveForward);
        inv.Put(hamSlot, keepHam);
        inv.Put(slot, keep);

        GameSettings.Current.AutoHolster = false;
        inv.Select(slot);
        t0 = GameClock.Now;
        await Wait(9.5);
        Check(!inv.Holstered, "Auto holster off: it stays out");
        GameSettings.Current.AutoHolster = true;
        inv.Select(slot);
        await Wait(0.3);
    }

    /// <summary>One of the phone's screens as it is drawn, into test_output/ (windowed).</summary>
    private static void Save(SubViewport screen, string file)
    {
        if (DisplayServer.GetName() == "headless") return;
        string path = ProjectSettings.GlobalizePath("res://test_output/" + file);
        screen.GetTexture().GetImage().SavePng(path);
        Log($"screen {path}");
    }

    /// <summary>A screenshot into test_output/ when windowed (headless has no image).</summary>
    private void Shot(string file)
    {
        if (DisplayServer.GetName() == "headless") return;
        string path = ProjectSettings.GlobalizePath("res://test_output/" + file);
        DirAccess.MakeDirRecursiveAbsolute(path.GetBaseDir());
        GetViewport().GetTexture().GetImage().SavePng(path);
        Log($"screenshot {path}");
    }
}
