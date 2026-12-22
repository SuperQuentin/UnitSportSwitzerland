using System.Threading.Tasks;
using Godot;
using UnitSport.Avatar.Face;
using UnitSport.Core;

namespace UnitSport.Player;

/// <summary>
/// <c>--ownbodycheck[,dir] --world flat</c> (#833): in first person the player's own figure is still
/// the third-person one, built and posed, only kept out of the eye's cameras, so it casts its shadow
/// and the mirrors show it. Headless it checks the setup: the figure and its hand exist, it is on
/// <see cref="Avatar.OwnBody.Layer"/>, the eye's camera leaves that layer out, and a shot still
/// leaves from the eye. In a window it also measures the pictures: the screen with the figure
/// against without it (its shadow on the ground, nothing else), and a wall mirror's view the same
/// way (the figure in the glass). With a dir, the pictures are written there. Last, in a car's
/// cockpit: the head, and in a bare cockpit the whole driver, on the own-body layer the same way.
/// </summary>
public partial class OwnBodyCheck : Node3D
{
    public static bool Requested => CmdArgs.FlagWithShot("--ownbodycheck").Requested;

    /// <summary>Pixels that must change, in a picture, for the figure or its shadow to count as drawn.</summary>
    private const float MinChanged = 0.002f;
    /// <summary>Frames to let a change reach the picture: a mirror renders every other frame.</summary>
    private const int Settle = 12;

    private readonly string? _dir = CmdArgs.FlagWithShot("--ownbodycheck").Shot;
    private readonly bool _windowed = DisplayServer.GetName() != "headless";
    private FootPlayer? _player;
    private Interiors.WallMirror? _mirror;
    private Image? _with;
    private int _step, _wait;
    private int _failures;

    public OwnBodyCheck()
    {
        // first person for this run only: the player's view is taken from it as it is made
        GameSettings.Current.ThirdPerson = false;
        GameSettings.Current.FaceMirror = true;
    }

    private void Check(bool ok, string what)
    {
        if (!ok) _failures++;
        GD.Print($"[ownbody] {(ok ? "ok  " : "FAIL")} {what}");
    }

    public override void _Process(double delta)
    {
        if (_frameEnd is { } end) Callable.From(end).CallDeferred();
        if (_wait > 0) { _wait--; return; }
        switch (_step++)
        {
            case 0:
                Spawn();
                _wait = 30;
                break;
            case 1:
                CheckSetup();
                if (!_windowed) { _step = 6; _wait = 0; return; }
                ShadowView();
                _wait = Settle;
                break;
            case 2:
                _with = Picture();
                Save(_with, "screen_with.png");
                Body().Visible = false;
                _wait = Settle;
                break;
            case 3:
            {
                var without = Picture();
                Save(without, "screen_without.png");
                Check(Changed(_with!, without) >= MinChanged,
                    $"its shadow is on the ground: {Changed(_with!, without):P2} of the screen changes with the figure");
                Body().Visible = true;
                MirrorView();
                _wait = Settle;
                break;
            }
            case 4:
                _with = MirrorPicture();
                if (_with != null) Save(_with, "mirror_with.png");
                Body().Visible = false;
                _wait = Settle;
                break;
            case 5:
            {
                var without = MirrorPicture();
                if (without != null) Save(without, "mirror_without.png");
                Check(_with != null && without != null && Changed(_with, without) >= MinChanged,
                    $"the mirror shows it: {(_with != null && without != null ? Changed(_with, without) : 0f):P2} of the glass changes with the figure");
                Body().Visible = true;
                break;
            }
            case 6:
                // the face mirror (#2495), then the cockpit
                _wait = int.MaxValue;
                _ = MirrorPhase();
                break;
            case 30:
                // the cockpit with your body first, whatever the saved setting says (it is restored at the end)
                _savedCockpitBody = GameSettings.Current.CockpitBody;
                GameSettings.Current.CockpitBody = true;
                Check(_player!.SetRide((RideKind)CarCatalog.First), "mounted a car, in its cockpit with your body");
                _wait = Settle;
                break;
            case 31:
                CheckCockpit(bare: false);
                Check(!_player!.FaceMirrorUp, "riding sends the face mirror away, though a face is still held");
                // the cockpit without your body: V's third step
                GameSettings.Current.CockpitBody = false;
                _wait = Settle;
                break;
            case 32:
                CheckCockpit(bare: true);
                Finish();
                break;
        }
    }

    /// <summary>
    /// In the seat's eye the head is still drawn, on the own-body layer with its shadow twin; so is the
    /// whole driver in a bare cockpit, while with a body the arms and legs are for the eye too.
    /// </summary>
    private void CheckCockpit(bool bare)
    {
        string view = bare ? "bare cockpit" : "cockpit";
        // not by name: the rig is added while the walker it replaces is still queued, so it is not "Body"
        Node? rig = null;
        foreach (var child in _player!.GetChildren())
            if (child is Avatar.CarRig) rig = child;
        var head = rig?.FindChild("DriverHead", true, false) as MeshInstance3D;
        var driver = rig?.FindChild("Driver", true, false) as MeshInstance3D;
        Check(_player.InCockpit && head != null && driver != null, $"{view}: the driver's head and body are on the rig");
        if (head == null || driver == null) return;
        Check(head.Visible && head.Layers == Avatar.OwnBody.Layer && TwinCasts(head),
            $"{view}: the head is drawn for the mirrors only, its shadow cast by its twin (layers {head.Layers:X})");
        uint want = bare ? Avatar.OwnBody.Layer : Avatar.OwnBody.World;
        Check(driver.Visible && driver.Layers == want && TwinCasts(driver) == bare,
            $"{view}: the body is {(bare ? "drawn for the mirrors only" : "seen by the eye")} (layers {driver.Layers:X})");
    }

    // a skinned figure's twin (#1202) moves by the figure's bones, or its shadow would stand at rest
    private static bool TwinCasts(MeshInstance3D figure) =>
        figure.GetNodeOrNull<MeshInstance3D>("Shadow") is { Visible: true, Layers: Avatar.OwnBody.World } twin
        && twin.CastShadow == GeometryInstance3D.ShadowCastingSetting.ShadowsOnly && twin.Mesh == figure.Mesh
        && (figure is not Avatar.SkinnedFigure skinned
            || twin is Avatar.SkinnedFigure { Following: { } leader } && leader == (skinned.Following ?? skinned));

    private void Spawn()
    {
        // in a fursuit (#2178): its big head, ears, tufts and muzzle are the figure's own mesh, so they leave the eye with it
        _player = new FootPlayer { Name = "Probe", FursuitCode = CmdArgs.Has("--nosuit") ? "" : Avatar.Fursuits.Presets[^1].Suit.Encode() };
        AddChild(_player);
        _player.GlobalPosition = new Vector3(0, TestWorld.GroundY + 0.05f, 0);
        _player.DebugLaunch(_player.GlobalPosition, Vector3.Zero);
    }

    private MeshInstance3D Body() => _player!.GetNode<MeshInstance3D>("Body");

    private void CheckSetup()
    {
        var p = _player!;
        Check(p.IsFirstPerson, "the player is in first person");
        var body = p.GetNodeOrNull<MeshInstance3D>("Body");
        Check(body != null, "first person still builds the on-foot figure");
        if (body == null) return;
        Check(CmdArgs.Has("--nosuit") || body is Avatar.SkinnedFigure { Skin.Look.Palette.Fursuit: not null }, "the figure wears the fursuit: head, ears, tufts, muzzle and tail are its one mesh");
        Check(p.BodyFromEye && body.Layers == Avatar.OwnBody.Layer, $"the figure is on the own-body layer only (layers {body.Layers:X})");
        // Godot casts no shadow from a layer the camera culls: a shadow-only twin on the world's layer does
        Check(TwinCasts(body), "a shadow-only twin of the figure, on the world's layer, casts its shadow");
        // by a doorway the figure is copied across (DoorwayGhosts); a copy of the twin is drawn, and the portal showed the head
        var ghosted = new List<MeshInstance3D>();
        Interiors.DoorwayGhosts.Collect(p, ghosted);
        Check(ghosted.Contains(body) && !ghosted.Any(m => m.CastShadow == GeometryInstance3D.ShadowCastingSetting.ShadowsOnly),
            "a doorway's ghost copies the figure, never its shadow-only twin");
        Check((p.Camera.CullMask & Avatar.OwnBody.Layer) == 0, "the eye's camera leaves the own-body layer out");
        Check((Interiors.WallMirror.Cull & Avatar.OwnBody.Layer) != 0, "a wall mirror draws the own-body layer");
        Check(p.HandLocal != null, "the figure is posed: its hand is placed");
        var aim = -p.Camera.GlobalBasis.Z;
        var muzzle = Items.ItemEvents.MuzzleOf(p, aim);
        float off = (muzzle - p.Camera.GlobalPosition).Cross(aim).Length();
        Check(off < 0.25f, $"a first-person shot leaves from the eye, not the hand ({off:F2} m off the line of sight)");
    }

    /// <summary>The sun behind, the view down along its light: the figure's shadow lies ahead.</summary>
    private void ShadowView()
    {
        if (GetParent().GetNodeOrNull<DirectionalLight3D>("Sun") is { } sun) sun.ShadowEnabled = true;
        var light = -(GetParent().GetNodeOrNull<DirectionalLight3D>("Sun")?.GlobalBasis.Z ?? new Vector3(0, -1, -1));
        _player!.LookYaw = Mathf.Atan2(-light.X, -light.Z);
        _player.LookPitch = -0.9f;
    }

    /// <summary>A wall mirror 1.2 m ahead at its washbasin height, facing the player, who looks at it.</summary>
    private void MirrorView()
    {
        var p = _player!;
        p.LookYaw = 0f;
        p.LookPitch = -0.1f;
        _mirror = new Interiors.WallMirror { Name = "Mirror" };
        AddChild(_mirror);
        _mirror.GlobalPosition = p.GlobalPosition + new Vector3(0, 1.45f, -1.2f);
    }

    private Image Picture() => GetViewport().GetTexture().GetImage();

    private Image? MirrorPicture() => _mirror?.GetNodeOrNull<SubViewport>("View")?.GetTexture().GetImage();

    /// <summary>The share of pixels whose brightness differs by more than a PS1 dither step.</summary>
    private static float Changed(Image a, Image b)
    {
        if (a.GetSize() != b.GetSize()) return 1f;
        int changed = 0, w = a.GetWidth(), h = a.GetHeight();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (Mathf.Abs(a.GetPixel(x, y).Luminance - b.GetPixel(x, y).Luminance) > 0.06f) changed++;
        return changed / (float)(w * h);
    }

    private void Save(Image image, string name)
    {
        if (_dir == null) return;
        DirAccess.MakeDirRecursiveAbsolute(_dir);
        string path = $"{_dir}/{name}";
        GD.Print(image.SavePng(path) == Error.Ok ? $"[ownbody] wrote {path}" : $"[ownbody] FAILED to write {path}");
    }

    private bool? _savedCockpitBody;

    // --- the face mirror (#2495) ---------------------------------------------------------------

    /// <summary>Run once every node has had its frame, while set.</summary>
    private Action? _frameEnd;

    private async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    /// <summary>The whole screen into <c>--ownbodycheck,dir</c> dir, and the mirror's own picture beside it.</summary>
    private void MirrorShot(string name)
    {
        if (!_windowed) return;
        Save(Picture(), $"{name}.png");
        if (_player?.FaceMirrorNode?.Picture is { } port && port.GetTexture().GetImage() is { } image)
            Save(image, $"{name}_view.png");
    }

    private async Task MirrorPhase()
    {
        try { await MirrorChecks(); }
        catch (Exception e) { Check(false, $"face mirror check threw {e.GetType().Name}: {e.Message}"); }
        _wait = 0;
        _step = 30;
    }

    private async Task MirrorChecks()
    {
        var p = _player!;
        _mirror?.QueueFree();   // the glass of the earlier checks is not in the pictures
        _mirror = null;
        Check(!p.FaceMirrorUp && p.FaceMirrorNode == null, "no face mirror before a face is picked: not even built");
        MirrorShot("1_rest");

        // a pick in first person: it slides up, the face and its effects drawn for it only
        var love = FaceExpression.InLove;
        Check(p.SetHeldFace(love), "a face is picked (In love)");
        await Frames(10);
        var mirror = p.FaceMirrorNode;
        Check(mirror is { Active: true, Position: > 0f and < 1f }, $"it slides up from the bottom (position {mirror?.Position:F2} after 10 frames)");
        MirrorShot("2_slide_in");
        await Frames(40);
        mirror = p.FaceMirrorNode!;
        Check(mirror.Position == 1f && mirror.Rendering, $"fully up and rendering (position {mirror.Position:F2})");
        Check(mirror.PictureCamera is { CullMask: Avatar.OwnBody.Layer | Avatar.OwnBody.MirrorLayer }, $"its camera draws the own-body layers only (cull mask {mirror.PictureCamera?.CullMask:X})");
        Check(mirror.Picture is { OwnWorld3D: false }, "it shares the player's world: no second render of it");
        Check((p.Camera.CullMask & Avatar.OwnBody.Layer) == 0, "the eye's camera still leaves the own-body layer out");
        Check(p.HeadFxShown == HeldFaces.HeadFxOf(love) && p.HeadFxShown != HeadFx.None, $"the hearts are over the head for the mirror ({p.HeadFxShown})");
        var fx = p.FindChild("HeadFx", true, false) as Node3D;
        Check(fx != null && AllOnLayer(fx, Avatar.OwnBody.Layer) && NoShadow(fx), "the effects are on the own-body layer, so the eye never sees them, and cast no shadow");
        Check(mirror.LookTarget.DistanceTo(mirror.PictureCamera!.GlobalPosition) < 0.01f, "the face looks at the mirror's lens");
        var rect = mirror.Rect;
        var canvas = GetViewport().GetVisibleRect();
        Check(rect.Position.X >= 0 && rect.Position.Y >= 0 && rect.End.X <= canvas.Size.X && rect.End.Y <= canvas.Size.Y
            && rect.Position.X < canvas.Size.X / 3, $"it sits at the bottom left, inside the screen ({rect})");
        MirrorShot("3_up_inlove");
        if (_windowed)
            foreach (var next in new[] { FaceExpression.Furious, FaceExpression.Crying, FaceExpression.Sleepy, FaceExpression.Shocked, FaceExpression.Cold, FaceExpression.Happy })
            {
                p.SetHeldFace(next);
                await Frames(40);
                MirrorShot($"3_up_{next.ToString().ToLowerInvariant()}");
            }
        await WalkStill(p, mirror);
        await BodyViews(p, mirror);
        p.SetHeldFace(love);
        await Frames(10);

        // the setting off: away at once, no effects drawn for it; on again, back
        GameSettings.Current.FaceMirror = false;
        await Frames(3);
        Check(!mirror.Active && !mirror.Rendering && p.HeadFxShown == HeadFx.None, "the setting off, a held face shows no window and renders nothing");
        GameSettings.Current.FaceMirror = true;
        await Frames(40);
        Check(mirror.Position == 1f && mirror.Rendering, "the setting on again, it is back");

        // the HUD hidden (a shot, a photo): nothing renders
        mirror.Visible = false;
        await Frames(3);
        Check(!mirror.Rendering, "a hidden HUD stops the picture rendering");
        mirror.Visible = true;
        await Frames(3);
        Check(mirror.Rendering, "and it renders again when shown");

        // the face let go: the window lingers, then slides down, and is away with its picture off
        p.SetHeldFace(FaceExpression.Neutral);
        await Frames((int)(FaceMirrorWindow.LingerSeconds * 60) - 20);
        Check(mirror.Position == 1f && mirror.Rendering, "the face over, it lingers");
        await Frames(20 + 9);
        Check(mirror.Position is > 0f and < 1f, $"then slides down (position {mirror.Position:F2})");
        MirrorShot("4_slide_out");
        // a new pick brings it back from where it is
        float low = mirror.Position;
        p.SetHeldFace(FaceExpression.Wink);
        await Frames(2);
        Check(mirror.Position >= low, $"a new pick during the slide out turns it back up, no jump ({low:F2} to {mirror.Position:F2})");
        await Frames(40);
        Check(mirror.Position == 1f, "and it is up again");
        p.SetHeldFace(FaceExpression.Neutral);
        await Frames((int)((FaceMirrorWindow.LingerSeconds + FaceMirrorWindow.SlideOutSeconds) * 60) + 10);
        Check(!mirror.Active && mirror.Position == 0f && !mirror.Rendering, "gone: the window away and its picture not rendering");
        Check(mirror.Picture!.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled, "its viewport is disabled when hidden");
        MirrorShot("5_gone");
        await Frames(30);
        Check(p.HeadFxShown == HeadFx.None, "and no effects over the head");

        // third person: never
        Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.CameraToggle, Pressed = true });
        Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.CameraToggle, Pressed = false });
        await Frames(30);
        Check(!p.IsFirstPerson, "third person");
        p.SetHeldFace(love);
        await Frames(60);
        Check(!p.FaceMirrorUp && !mirror.Active && !mirror.Rendering, "in third person the window never shows and its picture is not rendered");
        Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.CameraToggle, Pressed = true });
        Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.CameraToggle, Pressed = false });
        await Frames(30);
        Check(p.IsFirstPerson && p.BodyFromEye, "back in first person");
        Check(p.FaceMirrorUp, "the held face is still held: the mirror is back");
        // leaving first person sends it away at once
        p.SetHeldFace(FaceExpression.Joy);
        await Frames(40);
        Check(mirror.Position == 1f, "up once more, before the ride");
    }

    /// <summary>Walking, the head stays where it is in the picture: its middle and a point at its side, as each frame ends, everything posed (a draw signal never comes headless).</summary>
    private async Task WalkStill(FootPlayer p, FaceMirror mirror)
    {
        p.SetHeldFace(FaceExpression.Happy);
        await Frames(120);   // the effects of the face before are gone and the view has eased back in
        var from = p.GlobalPosition;
        Vector2 min = Vector2.Inf, max = -Vector2.Inf;
        float spread = 0f, side0 = 0f, headMin = float.MaxValue, headMax = float.MinValue;
        bool first = true;
        void Measure()
        {
            if (!p.TryFaceHeadFrame(out var head, out _) || mirror.PictureCamera is not { } cam) return;
            var at = cam.UnprojectPosition(head.Origin);
            float side = cam.UnprojectPosition(head * new Vector3(0.1f, 0f, 0f)).DistanceTo(at);
            if (first) side0 = side;
            first = false;
            spread = Mathf.Max(spread, Mathf.Abs(side - side0));
            min = min.Min(at);
            max = max.Max(at);
            float y = head.Origin.Y - p.GlobalPosition.Y;
            (headMin, headMax) = (Mathf.Min(headMin, y), Mathf.Max(headMax, y));
        }
        Input.ActionPress(PlayerInput.MoveForward);
        _frameEnd = Measure;
        for (int i = 0; i < 4; i++)
        {
            await Frames(25);
            MirrorShot($"6_walk_{i}");
        }
        _frameEnd = null;
        Input.ActionRelease(PlayerInput.MoveForward);
        float walked = p.GlobalPosition.DistanceTo(from), moved = first ? float.MaxValue : (max - min).Length();
        Check(walked > 1f && headMax - headMin > 0.005f && moved < 1f && spread < 0.5f,
            $"walking {walked:F1} m, the head bobbing {(headMax - headMin) * 100f:F1} cm, the face stays still in the mirror (moved {moved:F2} px, grew {spread:F2} px)");
        await Frames(20);
    }

    /// <summary>Emotes and dances open it too, further out: a gesture from the waist up with the hands in the picture, a dance to the feet; a face picked meanwhile is close up.</summary>
    private async Task BodyViews(FootPlayer p, FaceMirror mirror)
    {
        p.SetHeldFace(FaceExpression.Neutral);
        await Frames((int)((FaceMirrorWindow.LingerSeconds + FaceMirrorWindow.SlideOutSeconds) * 60) + 10);
        Check(!mirror.Active, "no face and no emote: away");
        // wave, cheer, air guitar; floss, YMCA, windmill
        foreach (int emote in new[] { 0, 1, 8, 10, 12, 37 })
        {
            p.DanceId = FootPlayer.EmoteDanceBase + emote;
            await Frames(90);
            bool dance = emote >= FaceExpressions.FirstDanceEmote;
            string name = Avatar.HumanMeshBuilder.EmoteName(emote);
            Check(mirror.Position == 1f && mirror.Rendering && mirror.Showing == (dance ? FaceMirror.Subject.Dance : FaceMirror.Subject.Gesture), $"{name} in first person is in the mirror ({mirror.Showing})");
            p.TryBodyFrame(out var body, out float top);
            var size = (Vector2)mirror.Picture!.Size;
            var feet = mirror.PictureCamera!.UnprojectPosition(body.Origin);
            var crown = mirror.PictureCamera.UnprojectPosition(body * new Vector3(0f, top, 0f));
            Check(crown.Y > 0f && crown.Y < size.Y && feet.Y < size.Y == dance, $"{name}: {(dance ? "head to feet" : "from the waist up")} (head {crown.Y:F0}, feet {feet.Y:F0} of {size.Y:F0} px)");
            MirrorShot($"7_{name.ToLowerInvariant().Replace(' ', '_')}");
        }
        p.SetHeldFace(FaceExpression.Furious);
        await Frames(60);
        Check(mirror.Showing == FaceMirror.Subject.Face, "a face picked while dancing is close up");
        MirrorShot("7_face_while_dancing");
        p.SetHeldFace(FaceExpression.Neutral);
        await Frames(60);
        Check(mirror.Showing == FaceMirror.Subject.Dance, "and the dance is back after it");
        p.DanceId = 0;
        await Frames(30);
        Check(mirror is { Position: 1f, Showing: FaceMirror.Subject.Dance }, "the dance over, it lingers on the body");
    }

    private static bool AllOnLayer(Node n, uint layer)
    {
        if (n is VisualInstance3D v && v.Layers != layer) return false;
        for (int i = 0; i < n.GetChildCount(); i++) if (!AllOnLayer(n.GetChild(i), layer)) return false;
        return true;
    }

    private static bool NoShadow(Node n)
    {
        if (n is GeometryInstance3D g && g.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off) return false;
        for (int i = 0; i < n.GetChildCount(); i++) if (!NoShadow(n.GetChild(i))) return false;
        return true;
    }

    private void Finish()
    {
        if (_savedCockpitBody is { } saved) GameSettings.Current.CockpitBody = saved;
        GD.Print(_failures == 0 ? "[ownbody] RESULT: ok" : $"[ownbody] RESULT: FAILED ({_failures})");
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }
}
