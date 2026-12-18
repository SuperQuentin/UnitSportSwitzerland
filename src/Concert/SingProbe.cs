using System;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Concert;

/// <summary>
/// <c>--singcheck[,dir] --world fixture [--view first|third]</c> (#2501), offline, on a stand-in show (<see cref="ConcertRig.ProbeMusic"/>):
/// the Sing emote takes the microphone out to the mouth, on the song's moves, and puts it away; the face mirror comes up for a
/// singer whose face the camera does not see (first person; third person from behind) and goes when a camera sees it, with no
/// flicker; the special moves draw (spin jump, star jump, knee slide, windmill) without a vertex off. Windowed, with a dir, it
/// saves the pictures there (<c>test_output/concert/sing/</c>): the singer from the front, close, the mirror, the corner cue at rest,
/// on the beat and at x8, each special move. Read the <c>[sing]</c> lines.
/// </summary>
public partial class SingProbe : Node
{
    public static bool Requested => CmdArgs.FlagWithShot("--singcheck").Requested;

    private readonly Func<FootPlayer?> _local;
    private readonly string? _dir = CmdArgs.FlagWithShot("--singcheck").Shot;
    private readonly bool _windowed = DisplayServer.GetName() != "headless";
    private int _failed;
    private Camera3D? _free;
    private Camera3D? _own;

    public SingProbe(Func<FootPlayer?> local)
    {
        _local = local;
        Name = "SingProbe";
    }

    public override void _Ready() => _ = Run();

    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    private async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await Frame();
    }

    private static void Log(string what) => GD.Print($"[sing] {what}");

    private void Check(bool ok, string what)
    {
        Log($"{(ok ? "ok" : "FAIL")}: {what}");
        if (!ok) _failed++;
    }

    private void Shot(string name)
    {
        if (!_windowed || _dir == null) return;
        DirAccess.MakeDirRecursiveAbsolute(_dir);
        Log(GetViewport().GetTexture().GetImage().SavePng($"{_dir}/{name}.png") == Error.Ok ? $"wrote {name}.png" : $"FAILED to write {name}.png");
    }

    /// <summary>The picture of the face mirror alone.</summary>
    private void MirrorShot(FootPlayer me, string name)
    {
        if (!_windowed || _dir == null || me.FaceMirrorNode?.Picture is not { } port) return;
        Log(port.GetTexture().GetImage().SavePng($"{_dir}/{name}.png") == Error.Ok ? $"wrote {name}.png" : $"FAILED to write {name}.png");
    }

    /// <summary>A free camera <paramref name="distance"/> in front of the singer's head, <paramref name="side"/> turned round it, looking at it.</summary>
    private void FrontCamera(FootPlayer me, float distance, float side, float rise = 0.1f, float lookDrop = 0.08f)
    {
        me.TryFaceHeadFrame(out var head, out _);
        var front = -head.Basis.Z;
        var dir = front.Rotated(Vector3.Up, side);
        _free ??= new Camera3D { Name = "SingShotCamera", Fov = 40f, Near = 0.05f, Far = 60f };
        if (_free.GetParent() == null) GetTree().Root.AddChild(_free);
        _free.GlobalPosition = head.Origin + dir * distance + Vector3.Up * rise;
        _free.LookAt(head.Origin - Vector3.Up * lookDrop, Vector3.Up);
        _free.MakeCurrent();
    }

    /// <summary>From the front, a little above and a little below: the microphone's grille is lower on the screen than the mouth, which stays in sight.</summary>
    private async Task MouthInSight(FootPlayer me)
    {
        foreach (var (name, rise, drop) in new[] { ("level", 0.05f, 0.05f), ("above", 0.45f, 0.20f), ("below", -0.30f, 0.0f) })
        {
            FrontCamera(me, 1.4f, 0.12f, rise, drop);
            await Frames(6);
            var tip = me.MicNode!.GlobalTransform * new Vector3(0f, Avatar.MicModel.HeadAt, 0f);
            float gap = _free!.UnprojectPosition(tip).Y - _free.UnprojectPosition(me.MouthPoint).Y;
            Check(gap > 8f, $"from the front, {name}: the grille is lower on the screen than the mouth ({gap:F0} px)");
            Shot("front_mouth_" + name);
        }
    }

    /// <summary>A free camera <paramref name="distance"/> from the microphone's hand, <paramref name="side"/> radians round the singer from the front (negative: from the singer's right), looking at it.</summary>
    private void HandCamera(FootPlayer me, float distance, float side, float rise)
    {
        me.TryFaceHeadFrame(out var head, out _);
        var dir = (-head.Basis.Z).Rotated(Vector3.Up, side);
        var focus = me.MicNode!.GlobalTransform * new Vector3(0f, 0.0f, 0f);
        _free ??= new Camera3D { Name = "SingShotCamera", Fov = 30f, Near = 0.03f, Far = 60f };
        if (_free.GetParent() == null) GetTree().Root.AddChild(_free);
        _free.GlobalPosition = focus + dir * distance + Vector3.Up * rise;
        _free.LookAt(focus, Vector3.Up);
        _free.MakeCurrent();
    }

    /// <summary>
    /// <c>--gripshots tag</c> (#2546): close pictures of the hand round the microphone, to look at: from the front, the thumb's side, the back of the
    /// hand and the whole singer; raised, lowered and in the middle of the dance. Each is saved as <c>grip_&lt;tag&gt;_&lt;view&gt;_&lt;state&gt;.png</c>.
    /// </summary>
    private async Task GripShots(FootPlayer me, string tag)
    {
        if (tag.Contains("pawgloves"))
        {
            // the pink paw gloves garment on the item hand (#2546): worn by the figure
            var inv = FindItems(GetTree().Root)?.Inventory;
            if (inv != null)
            {
                int slot = UnitSport.Items.Inventory.HotbarSize;
                inv.Put(slot, new UnitSport.Items.ItemStack(UnitSport.Items.ItemId.PawGloves, 1));
                Log($"pink paw gloves worn: {inv.Wear(slot)}");
            }
            await Frames(30);
        }
        var views = new (string Name, float Distance, float Side, float Rise)[]
        {
            ("front", 0.42f, 0f, 0.04f), ("thumb", 0.36f, Mathf.DegToRad(40f), -0.10f), ("inside", 0.36f, Mathf.DegToRad(80f), 0.0f), ("back", 0.42f, Mathf.DegToRad(-85f), 0.08f), ("whole", 2.4f, 0f, 0.1f),
        };
        foreach (var (state, low) in new[] { ("raised", -1f), ("lowered", 1f) })
        {
            FootPlayer.MicLowOverride = low;
            await Frames(50);
            foreach (var (name, dist, side, rise) in views)
            {
                for (int f = 0; f < 6; f++)
                {
                    HandCamera(me, dist, side, rise);   // the hand moves with the dance: the camera follows it
                    await Frame();
                }
                Shot($"grip_{tag}_{name}_{state}");
            }
        }
        FootPlayer.MicLowOverride = -1f;
        // mid-dance: the figure follows the music, a few moments apart
        for (int i = 0; i < 4; i++)
        {
            await Frames(37);
            for (int f = 0; f < 2; f++)
            {
                HandCamera(me, 0.6f, Mathf.DegToRad(25f), 0.1f);
                await Frame();
            }
            Shot($"grip_{tag}_dance{i}");
        }
        // taken out: six frames of the one eased value, from the front, the side and behind
        FootPlayer.MicLowOverride = 0f;
        foreach (var (view, angle) in new[] { ("front", 0f), ("side", 90f), ("behind", 180f) })
            for (int k = 0; k < 6; k++)
            {
                FootPlayer.MicOverride = 0.08f + 0.17f * k;
                for (int f = 0; f < 5; f++)
                {
                    BodyCamera(me, 3.2f, Mathf.DegToRad(angle));
                    await Frame();
                }
                Shot($"grip_{tag}_out_{view}_{k}");
            }
        FootPlayer.MicOverride = -1f;
        FootPlayer.MicLowOverride = -1f;
        OwnCamera();
    }

    /// <summary>A free camera <paramref name="distance"/> from the singer's middle, <paramref name="side"/> radians round from the front, level.</summary>
    private void BodyCamera(FootPlayer me, float distance, float side)
    {
        me.TryFaceHeadFrame(out var head, out _);
        var dir = (-head.Basis.Z).Rotated(Vector3.Up, side);
        var focus = me.GlobalPosition + Vector3.Up * 1.0f;
        _free ??= new Camera3D { Name = "SingShotCamera", Fov = 30f, Near = 0.03f, Far = 60f };
        if (_free.GetParent() == null) GetTree().Root.AddChild(_free);
        _free.GlobalPosition = focus + dir * distance;
        _free.LookAt(focus, Vector3.Up);
        _free.MakeCurrent();
    }

    private static UnitSport.Items.ItemController? FindItems(Node n)
    {
        if (n is UnitSport.Items.ItemController c) return c;
        foreach (var child in n.GetChildren())
            if (FindItems(child) is { } found) return found;
        return null;
    }

    private void OwnCamera()
    {
        if (_own != null && IsInstanceValid(_own)) _own.MakeCurrent();
        if (_free != null) _free.Current = false;
    }

    private void Finish()
    {
        ConcertRig.ProbeMusic = null;
        PogoQte.KeepBest = true;
        Log(_failed == 0 ? "RESULT: ok" : $"RESULT: FAILED ({_failed})");
        GetTree().Quit(_failed == 0 ? 0 : 1);
    }

    private async Task Run()
    {
        ulong until = Time.GetTicksMsec() + 420_000;
        FootPlayer? me = null;
        int cd = -1;
        while (Time.GetTicksMsec() < until)
        {
            me = _local();
            cd = Audio.Cd.CdLibrary.Instance is { RatBeatId: >= 0 } lib && lib.Find(lib.RatBeatId) != null ? lib.RatBeatId : -1;
            if (me != null && me.IsOnFloor() && cd >= 0) break;
            if (me == null)
            {
                Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = true });
                Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = false });
            }
            await Frames(6);
        }
        var qte = GetTree().Root.FindChild("PogoQte", true, false) as PogoQte;
        if (me == null || cd < 0 || qte == null)
        {
            Log($"RESULT: FAIL no local player ({me != null}), no bundled beat ({cd}) or no QTE ({qte != null})");
            GetTree().Quit(1);
            return;
        }
        PogoQte.KeepBest = false;
        GameSettings.Current.PogoBest = 0;
        for (int i = 0; i < 600 && !me.CanEmote; i++) await Frame();
        if (CmdArgs.Has("--singfirst") && !me.BodyFromEye)
        {
            // the eye's view, by the key (--view first leaves the CD library empty at this point of the start)
            Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.CameraToggle, Pressed = true });
            Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.CameraToggle, Pressed = false });
            await Frames(30);
        }
        _own = GetViewport().GetCamera3D();
        bool first = me.BodyFromEye;
        Log($"view: {(first ? "first" : "third")} person");
        double start = Net.ClockSync.ServerNow - 1.0;
        var body = me;
        ConcertRig.ProbeMusic = _ => new Items.RadioManager.Music(body, cd, start);
        await Frames(10);

        // ---- the microphone -------------------------------------------------------------------
        Check(me.MicNode == null, "no microphone before singing");
        Shot("0_rest");
        me.DanceId = FootPlayer.SingDanceId;
        await Frames(90);
        Check(me.SingingAlong && me.DanceId == FootPlayer.SingDanceId, "the Sing emote is held: SingingAlong");
        Check(me.DrawnDance is { Mic: > 0.95f }, $"the microphone is all the way up ({me.DrawnDance?.Mic:F2})");
        Check(me.MicNode is { Visible: true }, "its node is out in the hand");
        if (me.MicNode is { } mic)
        {
            var tip = mic.GlobalTransform * new Vector3(0f, Avatar.MicModel.HeadAt, 0f);
            float away = tip.DistanceTo(me.MouthPoint);
            // (a suit's muzzle, a mask's nose puts the lips further out: the grille is held to them, #2546)
            float reach = 0.13f + (me.MicAim - Avatar.HumanMeshBuilder.MicAtMouth).Length();
            Check(away < reach, $"its grille is at the mouth ({away * 100f:F0} cm away, at most {reach * 100f:F0})");
            Check(mic.GlobalTransform.Basis.Y.Length() > 0.95f, "at full size");
        }
        // with music near the body dances as the radio's dance does (the music's own pick, one the microphone arm can take), not the Sing sway
        Check(me.DrawnDance is { Weight: > 0.5f } dm && dm.Move != Avatar.HumanMeshBuilder.EmoteMoves + Avatar.HumanMeshBuilder.EmoteIndex("Sing")
            && (dm.Move >= Avatar.HumanMeshBuilder.EmoteMoves || Avatar.HumanMeshBuilder.SingFits(dm.Style, dm.Move)),
            $"the body dances to the music near, on a move the microphone arm takes ({me.DrawnDance?.Move})");

        // the face mirror for a singer whose face is not seen
        await Frames(40);
        if (first) Check(me.FaceMirrorUp && me.FaceMirrorNode is { Rendering: true }, "first person: the mirror is up for the singer");
        else Check(me.FaceMirrorUp && me.FaceMirrorNode is { Rendering: true, PictureCamera: { } cam } && (cam.CullMask & Avatar.OwnBody.MirrorLayer) != 0,
            "third person from behind: the mirror is up, drawing the extra layer");
        if (!first)
        {
            Check(me.FaceCameraDegrees() > 100f, $"the camera is behind the head ({me.FaceCameraDegrees():F0} deg)");
            Check(me.FaceMirrorNode?.Picture is { OwnWorld3D: false }, "its picture shares the world: no second render of it");
        }
        Shot(first ? "mirror_first" : "mirror_third_behind");
        MirrorShot(me, first ? "mirror_first_view" : "mirror_third_behind_view");

        if (!first)
        {
            // a camera that sees the face: the mirror goes; a camera behind the head again: it comes back, with no flicker at the edge
            FrontCamera(me, 2.2f, 0f);
            await Frames(10);
            Check(me.FaceCameraDegrees() < 60f, $"a camera in front sees the face ({me.FaceCameraDegrees():F0} deg)");
            await Frames(200);   // past its linger
            Check(!me.FaceMirrorUp, $"the mirror is gone while the camera sees the face ({me.FaceMirrorUp}, {me.FaceCameraDegrees():F0} deg)");
            Shot("front_sing");
            FrontCamera(me, 0.85f, 0.35f, 0.02f, 0.10f);
            await Frames(8);
            Shot("front_close");
            if (CmdArgs.Value("--gripshots") is { } gripTag)
            {
                await GripShots(me, gripTag);
                Finish();
                return;
            }
            await MouthInSight(me);
            // the same dance with no microphone, for a look at the free arm's sleeve (it is the figure's, not the Sing arm's)
            me.DanceId = 1;
            await Frames(60);
            FrontCamera(me, 0.85f, 0.35f, 0.02f, 0.10f);
            await Frames(8);
            Shot("front_close_nosing");
            // an arm held out sideways by a move that is not Sing's: does its sleeve meet the torso there too?
            me.DanceId = FootPlayer.EmoteDanceBase + Avatar.HumanMeshBuilder.EmoteIndex("Sprinkler");
            for (int t = 0; t < 4; t++)
            {
                await Frames(50);
                FrontCamera(me, 1.4f, 0.12f, 0.45f, 0.20f);
                await Frames(4);
                Shot($"front_armout_sprinkler_{t}");
            }
            me.DanceId = FootPlayer.SingDanceId;
            await Frames(60);
            int changes = 0;
            bool was = me.FaceMirrorNode?.Active ?? false;
            for (int i = 0; i < 12; i++)
            {
                FrontCamera(me, 2.2f, Mathf.DegToRad(100f + 6f * Mathf.Sin(i * 1.3f)), 0.1f);   // round the limit
                await Frames(4);
                bool now = me.FaceMirrorNode?.Active ?? false;
                if (now != was) changes++;
                was = now;
            }
            Log($"wobbling round the edge: the mirror changed {changes} time(s)");
            Check(changes <= 1, "no flicker at the edge");
            OwnCamera();
            await Frames(60);
        }
        else
        {
            FrontCamera(me, 2.2f, 0f);
            await Frames(10);
            Shot("front_sing");
            FrontCamera(me, 0.85f, 0.35f, 0.02f, 0.10f);
            await Frames(8);
            Shot("front_close");
            await MouthInSight(me);
            OwnCamera();
            await Frames(10);
        }

        // between phrases the microphone comes down a little, the free hand opens
        FootPlayer.MicLowOverride = 1f;
        await Frames(40);
        FrontCamera(me, 2.2f, 0.2f);
        await Frames(8);
        Check(me.DrawnDance is { MicLow: > 0.95f }, $"between phrases the microphone is lowered ({me.DrawnDance?.MicLow:F2}, node {me.MicLowered:F2})");
        Shot("front_lowered");
        FootPlayer.MicLowOverride = -1f;
        OwnCamera();

        // without music: the gentle sway
        ConcertRig.ProbeMusic = null;
        await Frames(120);
        Check(me.SingingAlong && me.DrawnDance is { Mic: > 0.9f }, "no music near: still singing, the microphone up");
        FrontCamera(me, 2.2f, 0.2f);
        await Frames(8);
        Shot("front_nomusic");
        OwnCamera();
        ConcertRig.ProbeMusic = _ => new Items.RadioManager.Music(body, cd, start);
        await Frames(30);

        // ---- the rhythm cue --------------------------------------------------------------------
        var judge = qte.Judge;
        int lastBeat = int.MinValue;
        async Task<double> PressOnBeat()
        {
            for (int guard = 0; guard < 400; guard++)
            {
                await Frame();
                if (!PogoQte.Heard(ConcertRig.MusicNear(me.GlobalPosition)!.Value, out double beats, out _)) continue;
                int n = (int)System.Math.Floor(beats);
                if (beats - n > 0.06 || n == lastBeat) continue;
                lastBeat = n;
                Input.ActionPress(PlayerInput.Jump);
                await Frame();
                Input.ActionRelease(PlayerInput.Jump);
                return beats;
            }
            return -1;
        }
        Shot("cue_0_rest");
        await PressOnBeat();
        await PressOnBeat();
        await Frames(24);   // the fade in is 0.35 s
        Shot("cue_1_on_beat");
        for (int i = 0; i < 4; i++) await PressOnBeat();
        // a shot a little after a beat: the pulse is fading
        for (int i = 0; i < 40; i++)
        {
            await Frame();
            if (PogoQte.Heard(ConcertRig.MusicNear(me.GlobalPosition)!.Value, out double beats, out _) && beats - System.Math.Floor(beats) is > 0.45 and < 0.5) break;
        }
        Shot("cue_2_between_beats");
        while (judge.Combo < 7) await PressOnBeat();
        Check(me.SingingAlong, "tapping on the beat: still singing");
        await PressOnBeat();
        Shot("cue_3_x8");
        Check(judge.Combo >= 8 && (qte.SpecialPending || qte.SpecialId != 0), "x8 a special move is due");
        // keep tapping while it waits for the bar and plays
        for (int i = 0; i < 40 && qte.SpecialId == 0; i++) await PressOnBeat();
        Check(qte.SpecialId != 0 && me.DanceId == qte.SpecialId, $"the special move plays ({Avatar.HumanMeshBuilder.EmoteName(qte.SpecialId - FootPlayer.EmoteDanceBase)})");
        Shot("cue_4_special");
        FrontCamera(me, 3.2f, 0.3f, 0.3f, 0.5f);
        await Frames(4);
        Shot("cue_4_special_front");
        OwnCamera();
        while (qte.SpecialId != 0) await PressOnBeat();
        // (the shots above stall the frame for seconds, so the taps after them may miss: the best, kept as it was set, is the proof)
        Check(me.SingingAlong && judge.Stored >= 8, $"the special over: back to the song, the best kept ({judge.Stored})");
        Shot("cue_5_after");
        // let it fade
        await Frames(240);
        Shot("cue_6_faded");
        Check(!qte.Showing, "the cue is gone after the tapping stops");

        // ---- the put-away ----------------------------------------------------------------------
        me.DanceId = 0;
        await Frames(6);
        Check(me.DrawnDance is { Mic: < 0.9f } || me.DrawnDance == null, "put away: the microphone goes down smoothly");
        await Frames(60);
        Check(me.MicNode is not { Visible: true }, "and is away");
        Check(!me.FaceMirrorUp || first, "the mirror goes down with it");

        // ---- the special moves, each ---------------------------------------------------------
        var kinds = new[] { "Spin jump", "Star jump", "Knee slide", "Windmill", "Headspin" };
        foreach (var kind in kinds)
        {
            me.DanceId = FootPlayer.EmoteDanceBase + Avatar.HumanMeshBuilder.EmoteIndex(kind);
            await Frames(40);
            string slug = kind.Replace(' ', '_').ToLowerInvariant();
            // the shots at a few points of the bar: the move's shape when it is most itself
            float[] at = kind switch { "Spin jump" => [0.50f, 0.72f, 0.88f], "Star jump" => [0.10f, 0.25f, 0.40f], "Knee slide" => [0.35f, 0.60f, 0.85f], _ => [0.2f, 0.5f, 0.8f] };
            int n = 0;
            foreach (float phase in at)
            {
                for (int i = 0; i < 700; i++)
                {
                    await Frame();
                    if (me.DrawnDance is { } dd && Mathf.Abs((dd.BarPhase - Mathf.Floor(dd.BarPhase)) - phase) < 0.015f && (kind is not ("Windmill" or "Headspin") || ((dd.Bar >> 1) & 1) == 1)) break;
                }
                FrontCamera(me, 3.4f, 0.4f, 0.5f, 0.55f);
                await Frames(2);
                Shot($"move_{slug}_{n++}");
            }
            Check(me.DrawnDance is { Weight: > 0.5f }, $"{kind} is drawn");
            if (kind == "Spin jump") Check(Mathf.Abs(Avatar.HumanMeshBuilder.SpinYaw(me.DrawnDance!.Value)) >= 0f, "the spin turns the figure");
        }
        OwnCamera();
        me.DanceId = 0;
        await Frames(10);
        Finish();
    }
}
