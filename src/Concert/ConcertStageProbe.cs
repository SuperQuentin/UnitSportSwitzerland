using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Concert;

/// <summary>
/// <c>--concertstagecheck &lt;folder&gt;</c> (#2501), windowed, on the real tiles as <c>--concertdancecheck</c> (<c>--concert 5</c>, a pop end stage): the program
/// camera's pictures while the lead sings a real CD's sung part (read from a COPY of a library, <c>--stagecd 39</c>, held at one moment of it): the singer's
/// face, bust and full figure and a wide, with and without the key light (<see cref="LightDesk.NoKey"/>); then a scripted guest on the deck (a stand-in figure,
/// <see cref="ConcertGuest.Script"/> in place of the players) singing, shot at attention about 0, 0.3, 0.7 and 1 with the follow spot, the cameras and the lead's turn.
/// Pictures into <c>test_output/concert/stage/&lt;style&gt;_*.png</c>, the style from <c>--style</c>.
/// </summary>
public partial class ConcertStageProbe : Node
{
    public static bool Requested => CmdArgs.Has("--concertstagecheck");

    private readonly Func<FootPlayer?> _local;
    private ConcertRig? _rig;
    private string _style = "cartoon";

    public ConcertStageProbe(Func<FootPlayer?> local)
    {
        _local = local;
        Name = "ConcertStageProbe";
    }

    public override void _Ready() => _ = Run();

    private async Task Wait(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    private void Finish(string why)
    {
        GD.Print($"[concertstage] RESULT: {(why == "ok" ? "ok" : "FAIL " + why)}");
        GetTree().Quit(why == "ok" ? 0 : 1);
    }

    private async Task Run()
    {
        FootPlayer? me = null;
        for (int i = 0; i < 1200 && (me == null || !me.IsOnFloor()); i++)
        {
            me = _local();
            if (me == null && i % 50 == 25)
            {
                Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = true });
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = false });
            }
            await Wait(0.1);
        }
        for (int i = 0; i < 600 && _rig == null; i++)
        {
            _rig = ConcertRig.Live.Values.FirstOrDefault();
            await Wait(0.1);
        }
        if (_rig?.Plan is not { } plan) { Finish("no concert"); return; }
        _style = CmdArgs.Value("--style") ?? "cartoon";
        string dir = CmdArgs.Value("--concertstagecheck");
        int id = int.TryParse(CmdArgs.Value("--stagecd"), out int cdId) ? cdId : 39;
        if (CdInfo.FromJson(File.ReadAllText(Path.Combine(dir, id + ".json"))) is not { } cd) { Finish($"no CD {id}"); return; }
        var map = VocalMaps.For(cd);
        // a sung stretch of 10 s, at its widest-open mouth: a face that is singing
        double from = -1;
        for (double t = 15; t < cd.Duration - 12 && from < 0; t += 1)
            if (map.Share(t, t + 10) >= 0.95f) from = t;
        if (from < 0) { Finish($"CD {id} has no sung stretch of 10 s"); return; }
        double best = from, bestAp = -1;
        for (double t = from; t < from + 10; t += 0.05)
            if (CdAnalysisRuntime.SampleVocal(cd, t + CdAnalysisRuntime.LipLead, out float lv, out _, out _, out _, out float ap, out _) && lv > 0.3f && ap > bestAp) (best, bestAp) = (t, ap);
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"[concertstage] CD {id} \"{cd.Title}\", sung {from:F1}..{from + 10:F1} s (song share {map.SongShare:F2}), held at {best:F2} s, mood {SongMoodReader.At(cd, best).Feel}"));
        _rig.Music.Forced = (cd, best);
        _rig.CrowdSong = (cd, best);
        var cams = _rig.Cameras;
        ConcertCameras.ProgramWanted++;
        await Wait(3.0);

        // the singer: face, bust, full figure, wide; without the key light and with it
        foreach (bool noKey in new[] { true, false })
        {
            LightDesk.NoKey = noKey;
            string key = noKey ? "nokey" : "key";
            await Take(cams, new Shot(1, ShotKind.Face, 0f), $"{_style}_singer_face_{key}");
            await Take(cams, new Shot(5, ShotKind.Bust, 0f), $"{_style}_singer_bust_{key}");
            await Take(cams, new Shot(0, ShotKind.Full, 0f), $"{_style}_singer_full_{key}");
            await Take(cams, new Shot(7, ShotKind.Default, 0f), $"{_style}_singer_wide_{key}");
        }
        LightDesk.NoKey = false;

        // the guest: a stand-in figure on the deck, singing through the adapter's script
        float leadZ = plan.Round ? 0f : -plan.Event.Depth * 0.35f, gx = 1.8f, gz = leadZ + 2.4f;
        var feet = plan.StagePoint(gx, plan.Event.DeckHeight, gz);
        var ahead = plan.StagePoint(gx, plan.Event.DeckHeight, gz + 10f) - feet;
        var guest = _rig.Guest;
        // the guest is the local player, taken up onto the deck in the third person, singing (DanceId = the Sing emote): read as any player is
        me!.GlobalPosition = _rig.ToGlobal(feet) + Vector3.Up * 0.05f;
        me.Velocity = Vector3.Zero;
        me.LookYaw = Mathf.Atan2(-ahead.X, -ahead.Z);
        me.DebugThirdPerson(true);
        me.DanceId = 0;
        await Wait(1.0);
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"[concertstage] the player stands {me.GlobalPosition.DistanceTo(_rig.ToGlobal(feet)):F2} m from the guest's mark"));
        await Wait(0.5);
        await Take(cams, new Shot(1, ShotKind.TwoShot, 1f), $"{_style}_guest_a0.00_two");
        await Take(cams, new Shot(7, ShotKind.Default, 0f), $"{_style}_guest_a0.00_wide");
        me.DanceId = FootPlayer.SingDanceId;
        await Wait(0.5);
        Check(me.SingingAlong, "the player sings along (DanceId stays the Sing emote)");
        foreach (float want in new[] { 0.3f, 0.7f, 1f })
        {
            guest.Freeze = false;
            for (int i = 0; i < 400 && guest.Attention < want - 0.005f; i++) await Wait(0.05);
            // held there while the lead settles into the turn and the pictures are taken
            guest.Freeze = true;
            // wait for a stare (not a glance back to the crowd), then the turn's settling
            for (int i = 0; i < 200; i++)
            {
                var g0 = _rig.Cameras.Performers?.Gaze;
                if (g0 != null && (MathF.Abs(g0.Head) > 0.03f || MathF.Abs(g0.Eyes) > 0.1f)) break;
                await Wait(0.1);
            }
            await Wait(2.5);
            float a = guest.Attention;
            string tag = string.Create(CultureInfo.InvariantCulture, $"{_style}_guest_a{a:F2}");
            var gz2 = _rig.Cameras.Performers?.Gaze;
            GD.Print(string.Create(CultureInfo.InvariantCulture, $"[concertstage] attention {a:F2}: lead body {Mathf.RadToDeg(gz2?.Body ?? 0f):F0} deg, head {Mathf.RadToDeg(gz2?.Head ?? 0f):F0} deg, eyes {gz2?.Eyes ?? 0f:F2}, follow spot {_rig.Desk.GuestLevel:F2}"));
            await Take(cams, new Shot(1, want < 1f ? ShotKind.TwoShot : ShotKind.Guest, 1f), tag + (want < 1f ? "_two" : "_guest"));
            await Take(cams, new Shot(7, ShotKind.Default, 0f), tag + "_wide");
        }
        guest.Freeze = false;
        // the guest steps off: the attention lets go gradually
        me.DanceId = 0;
        me.GlobalPosition = _rig.ToGlobal(plan.StagePoint(0f, plan.Event.DeckHeight, leadZ + 30f));
        await Wait(1.0);
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"[concertstage] guest gone 1 s: attention {guest.Attention:F2}"));
        await Wait(8.0);
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"[concertstage] guest gone 9 s: attention {guest.Attention:F2}, lead body {Mathf.RadToDeg(_rig.Cameras.Performers?.Gaze.Body ?? 0f):F1} deg"));
        _rig.Cameras.Forced = null;
        Finish(_failed ? "a check failed" : "ok");
    }

    private void Check(bool ok, string what)
    {
        GD.Print($"[concertstage] {(ok ? "ok" : "FAIL")}: {what}");
        if (!ok) _failed = true;
    }

    private bool _failed;

    private async Task Take(ConcertCameras cams, Shot shot, string name)
    {
        cams.Forced = shot;
        await Wait(1.4);
        var image = cams.ProgramTexture.GetImage();
        string path = ProjectSettings.GlobalizePath($"res://test_output/concert/stage/{name}.png");
        DirAccess.MakeDirRecursiveAbsolute(path.GetBaseDir());
        image.SavePng(path);
        // how bright the middle of the picture is: a face to read, not a dark shape
        double sum = 0;
        int n = 0, w = image.GetWidth(), h = image.GetHeight();
        for (int y = h * 3 / 10; y < h * 7 / 10; y += 4)
            for (int x = w * 4 / 10; x < w * 6 / 10; x += 4) { var c = image.GetPixel(x, y); sum += 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B; n++; }
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"[concertstage] {name}.png cam {shot.Cam} {shot.Kind}, middle luma {sum / Math.Max(1, n):F3}, fov {cams.Rigs[shot.Cam].Fov:F1}"));
    }
}
