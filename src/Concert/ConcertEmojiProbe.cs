using System.Globalization;
using System.Threading.Tasks;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Audio.Cd.Lyrics;
using UnitSport.Avatar.Face;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Concert;

/// <summary>
/// <c>--concertemojicheck</c> (#2552), offline, headless on the fixture (<c>--world fixture --at 2498751,1114890
/// --concert 13 --time 22</c>, a set with a centre wall and side screens): a synthetic song with a made-up lyric timeline plays for the crowd through
/// <c>CrowdSong</c> (no CD library is touched) and each of the eight poles must send up its own glyph; nothing between
/// the events, at level 0 or with no lyrics; a seek starts afresh; the operator's cue sets the level. Windowed on the
/// real tiles (<c>--chunks &lt;main&gt;/terrain_chunks</c>, <c>--style</c>), it pictures the crowd from the floor, a stand
/// and over the bowl, the beat window and the desk's fader (<c>test_output/concert/emoji_*.png</c>) and times the
/// frame with and without the emoji. The screens' emoji (<see cref="ConcertScreenEmoji"/>): each pole on every screen,
/// none when there should be none, the same wall on a second instance and after a seek, inside the wall, outer thirds on
/// the camera clip, pictures <c>screen_emoji_*.png</c> and their own frame cost. Their DMX is set from outside
/// (<c>TakeUniverse</c>), so the dimmer and the clip are the probe's, not the desk's.
/// </summary>
public partial class ConcertEmojiProbe : Node
{
    public static bool Requested => CmdArgs.Has("--concertemojicheck");

    private readonly Func<FootPlayer?> _local;
    private readonly string _style = CmdArgs.Value("--style") ?? "cartoon";
    private int _failed;
    private ConcertRig? _rig;
    private CdInfo? _song;
    private double _songT;
    private bool _frozen;
    // what the probe puts on the screens (dimmer, clip), over the desk; none: the desk has them
    private (float Dim, int Clip)? _screens;

    public ConcertEmojiProbe(Func<FootPlayer?> local)
    {
        _local = local;
        Name = "ConcertEmojiProbe";
        ProcessPriority = -100;   // before the rig: it reads the song's time this frame
    }

    public ConcertEmojiProbe() : this(() => null) { }

    // the song's time runs by the frames' own deltas, as the crowd's emoji count them
    public override void _Process(double delta)
    {
        if (_rig == null || _song == null || !IsInstanceValid(_rig)) return;
        if (!_frozen) _songT += Math.Min(delta, 0.1);
        _rig.CrowdSong = (_song, _songT);
        if (_screens is not { } show || _rig.Plan == null) return;
        var p = _rig.Patch;
        foreach (var f in p.Fixtures)
        {
            if (f.Type.Kind != FixtureKind.Screen) continue;
            p.Set01(f, Attr.Dimmer, show.Dim);
            p.Set(f, f.Type.Offset(Attr.Clip), (byte)(show.Clip * 32 + 4));
            p.Set01(f, Attr.ClipSpeed, 0.2f);
            p.Set01(f, Attr.Red, 0.05f); p.Set01(f, Attr.Green, 0.1f); p.Set01(f, Attr.Blue, 0.6f);
            p.Set01(f, Attr.Red2, 0.5f); p.Set01(f, Attr.Green2, 0.05f); p.Set01(f, Attr.Blue2, 0.4f);
        }
        for (int u = 0; u < p.Universes.Count; u++) _rig.TakeUniverse(u, p.Universes[u]);
    }

    private List<(long, EmojiRules.ScreenEmoji)>[] Walls() => _rig!.ScreenEmoji.Select(s => s.InAir()).ToArray();

    private static string Counts(List<(long, EmojiRules.ScreenEmoji)>[] walls) => string.Join("+", walls.Select(w => w.Count));

    private static bool Same(List<(long, EmojiRules.ScreenEmoji)>[] a, List<(long, EmojiRules.ScreenEmoji)>[] b) =>
        a.Length == b.Length && a.Zip(b).All(p => p.First.SequenceEqual(p.Second));

    /// <summary>The song held at <paramref name="t"/>, two frames for the rig to draw it.</summary>
    private async Task At(CdInfo song, double t)
    {
        _frozen = true;
        Play(song, t);
        await Wait(0.3);
    }

    private async Task CheckScreens(CdInfo song)
    {
        var screens = _rig!.ScreenEmoji;
        Check(screens.Any(s => s.Wall.X > 15f) && screens.Count(s => s.Wall.X < 15f) >= 2,
            $"a centre wall and side screens ({string.Join(", ", screens.Select(s => string.Create(CultureInfo.InvariantCulture, $"{s.Wall.X:F0}x{s.Wall.Y:F1}")))})");
        _screens = (1f, 0);

        for (int i = 0; i < 8; i++)
        {
            var glyph = EmojiRules.Glyph(i / 2, i % 2 == 0);
            await At(song, First + i * Step + 7.0);
            var walls = Walls();
            Check(walls.All(w => w.Count > 0 && w.All(e => e.Item2.Glyph == glyph)), $"screens, {glyph}: on every wall, nothing else ({Counts(walls)})");
        }

        // the layer is off altogether, except in a neutral stretch of a song with lyrics
        async Task None(CdInfo cd, double t, string why, bool hidden = true)
        {
            await At(cd, t);
            var walls = Walls();
            Check(walls.All(w => w.Count == 0) && (!hidden || screens.All(s => !s.Visible)), $"screens, {why}: none ({Counts(walls)})");
        }
        await None(song, -1, "between songs");
        await None(song, 6, "a neutral stretch", hidden: false);
        await None(Song(2552002, false), Mixed + 30, "a CD with no lyrics");
        _rig.EmojiLevel = 0f;
        await None(song, Mixed + 30, "level 0");
        _rig.EmojiLevel = 1f;
        _screens = (0.04f, 0);
        await None(song, Mixed + 30, "screens dimmed under 5 %");
        _screens = (1f, 0);

        await At(song, Mixed + 30);
        var there = Walls();
        var twins = screens.Select(s => new ConcertScreenEmoji(s.Screen, s.Wall)).ToArray();
        foreach (var (twin, s) in twins.Zip(screens))
        {
            _rig.AddChild(twin);
            twin.Drive(song, s.SongT, _rig.EmojiLevel, 1f, false);
        }
        var other = twins.Select(t => t.InAir()).ToArray();
        foreach (var twin in twins) twin.QueueFree();
        Check(there.All(w => w.Count > 0) && Same(there, other), $"screens: a second instance at the same song time shows the same ({Counts(there)} / {Counts(other)})");
        await At(song, Mixed + 70);
        var away = Walls();
        await At(song, Mixed + 30);
        Check(!Same(there, away) && Same(there, Walls()), $"screens: the same after a seek away and back ({Counts(there)})");

        _rig.EmojiLevel = 0.3f;
        await At(song, Mixed + 30);
        var few = Walls();
        _rig.EmojiLevel = 1f;
        Check(few.Sum(w => w.Count) < there.Sum(w => w.Count), $"screens: fewer at level 0.3 ({Counts(few)}) than at 1 ({Counts(there)})");

        foreach (bool camera in new[] { false, true })
        {
            _screens = (1f, camera ? LightDesk.CameraClip : 0);
            int n = 0, outside = 0, middle = 0;
            for (double t = Mixed + 10; t < Mixed + 90; t += 8)
            {
                await At(song, t);
                foreach (var (s, wall) in screens.Zip(Walls()))
                    foreach (var (_, e) in wall)
                    {
                        float aspect = s.Wall.X / s.Wall.Y, half = e.Size / 2 + EmojiRules.ScreenSway, x = MathF.Abs(e.X) * aspect;
                        n++;
                        if (x + half > aspect / 2 + 1e-4f || e.Size < EmojiRules.ScreenMinSize || e.Size > EmojiRules.ScreenMaxSize) outside++;
                        if (x - half < aspect / 6 - 1e-4f) middle++;
                    }
            }
            Check(n > 20 && outside == 0, $"screens, {(camera ? "camera clip" : "pixels")}: all inside the wall's width ({outside} of {n} out)");
            Check(camera ? middle == 0 : middle > 0, $"screens, {(camera ? "camera clip" : "pixels")}: {middle} of {n} reach into the middle third");
        }
        _screens = null;
        _frozen = false;
    }

    /// <summary>Wide from the floor and a stand with pixels, close on a side screen over the camera clip.</summary>
    private async Task PictureScreens(CdInfo song, Camera3D cam, Action<Vector3, Vector3> look, Vector3 front, Vector3 fwd, Vector3 side)
    {
        var screens = _rig!.ScreenEmoji;
        _screens = (1f, 0);
        float fov = cam.Fov;
        look(front + fwd * 34f + side * 4f + Vector3.Up * 3f, front + Vector3.Up * 8f);
        await At(song, Mixed + 30);
        await Wait(1.5);
        Shot($"screen_emoji_{_style}_wide.png");
        look(front + fwd * 75f + side * 20f + Vector3.Up * 30f, front + Vector3.Up * 8f);
        await Wait(1.0);
        Shot($"screen_emoji_{_style}_far.png");
        if (_style == "cartoon")
        {
            _screens = (1f, LightDesk.CameraClip);
            var wall = screens.First(s => s.Wall.X < 15f);
            var at = _rig.ToLocal(wall.GlobalPosition);
            var out_ = _rig.GlobalBasis.Inverse() * wall.GlobalBasis.Z;
            look(at + out_ * 11f + side * 1.5f, at);
            await At(song, Mixed + 46);
            await Wait(2.5);
            Shot("screen_emoji_cartoon_imag.png");
            _screens = (1f, 0);
        }

        // the screens' own cost: everything else on, their layer off and on by turns
        cam.Fov = fov;
        look(front + fwd * 34f + side * 4f + Vector3.Up * 3f, front + Vector3.Up * 8f);
        _frozen = false;
        var (gpu, cpu) = (new double[2], new double[2]);
        const int Rounds = 4;
        for (int round = 0; round < Rounds; round++)
            for (int k = 0; k < 2; k++)
            {
                _rig.ScreenEmojiOff = k == 0;
                Play(song, Mixed + 5 + round * 10);
                var (g, c) = await Measure();
                gpu[k] += g / Rounds;
                cpu[k] += c / Rounds;
            }
        _rig.ScreenEmojiOff = false;
        _screens = null;
        GD.Print(string.Create(CultureInfo.InvariantCulture,
            $"[concertemoji] perf screens {_style}, {screens.Count} walls, ms without/with their emoji: gpu {gpu[0]:F2}/{gpu[1]:F2}, render cpu {cpu[0]:F2}/{cpu[1]:F2}"));
    }

    private async Task Wait(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    private void Check(bool ok, FormattableString what)
    {
        GD.Print($"[concertemoji] {(ok ? "ok" : "FAIL")}: {FormattableString.Invariant(what)}");
        if (!ok) _failed++;
    }

    private void Play(CdInfo song, double t) => (_song, _songT) = (song, t);

    // one event a pole, 8 s each from 10 s, then joy, love and excitement at once
    private const float First = 10f, Step = 10f, Long = 8f, Mixed = 100f;

    private static CdInfo Song(int id, bool lyrics)
    {
        var events = new List<LyricEvent>();
        for (int i = 0; i < 8; i++)
            events.Add(new LyricEvent(First + i * Step, First + i * Step + Long, (byte)(i / 2), i % 2 == 0, 230));
        for (byte a = 0; a < 3; a++) events.Add(new LyricEvent(Mixed, Mixed + 90f, a, true, 200));
        return new CdInfo(id, "emojifixture", 200f, 120f, 0f, MusicStyle.Pop, 0.7f,
            Lyrics: lyrics ? new LyricTimeline { Events = events.ToArray() } : null);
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
        if (_rig?.Crowd is not { } crowd || _rig.Plan is not { } plan) { Finish("no concert with a crowd"); return; }
        var emoji = crowd.Emoji;

        // a camera looking back at the stage from the floor, on the audience's side
        var fwd = new Vector3(plan.Forward.X, 0f, plan.Forward.Y);
        var side = new Vector3(-fwd.Z, 0f, fwd.X);
        var front = plan.Round ? Vector3.Zero : new Vector3(plan.Origin.X, 0f, plan.Origin.Y);
        var cam = new Camera3D { Fov = 65f, Far = 2000f };
        _rig.AddChild(cam);
        void Look(Vector3 from, Vector3 at)
        {
            cam.Position = from;
            cam.LookAt(cam.GetParent<Node3D>().ToGlobal(at), Vector3.Up);
            cam.Current = true;
        }
        var floor = (From: front + fwd * 42f + side * 6f + Vector3.Up * 4f, At: front + Vector3.Up * 3f);
        var stand = (From: front + fwd * 45f + side * 42f + Vector3.Up * 13f, At: front + fwd * 14f + Vector3.Up * 2f);
        var bowl = (From: front + fwd * 75f + Vector3.Up * 40f, At: front + fwd * 12f);
        Look(floor.From, floor.At);

        var song = Song(2552001, true);
        Play(song, 2.0);
        await Wait(1.0);
        Check(emoji.InAir() == 0 && !emoji.Visible, $"at rest: nothing ({emoji.InAir()} in the air)");

        for (int i = 0; i < 8; i++)
        {
            var glyph = EmojiRules.Glyph(i / 2, i % 2 == 0);
            Play(song, First + i * Step + 0.5);
            await Wait(1.8);
            int n = emoji.InAir(glyph), all = emoji.InAir();
            Check(n >= 5 && n == all && emoji.Visible,
                $"{LyricConfig.AxisNames[i / 2]} {(i % 2 == 0 ? "+" : "-")}: {glyph} rises ({n} of {all} in the air)");
            Shot($"emoji_{_style}_pole_{glyph.ToString().ToLowerInvariant()}.png");
        }

        Play(song, Mixed + 5);
        await Wait(2.5);
        Check(emoji.InAir(HeadGlyph.Joy) > 0 && emoji.InAir(HeadGlyph.Heart) > 0 && emoji.InAir(HeadGlyph.Star) > 0
              && emoji.InAir() <= EmojiRules.Pool, $"three axes at once mix ({emoji.InAir()} in the air)");

        // a seek: what was in the air is gone at once
        int before = emoji.InAir();
        Play(song, 2.0);
        await Wait(0.2);
        Check(before > 10 && emoji.InAir() == 0 && !emoji.Visible, $"a seek out of the event starts afresh ({before} before, {emoji.InAir()} after)");

        _rig.EmojiLevel = 0f;
        Play(song, Mixed + 20);
        await Wait(1.0);
        Check(emoji.InAir() == 0 && !emoji.Visible, $"level 0: nothing ({emoji.InAir()})");
        _rig.EmojiLevel = 0.3f;
        await Wait(2.5);
        int few = emoji.InAir();
        _rig.EmojiLevel = 1f;
        await Wait(2.5);
        Check(few > 0 && emoji.InAir() > few * 2, $"the level sets how many ({few} at 0.3, {emoji.InAir()} at 1)");

        Play(Song(2552002, false), Mixed + 30);
        await Wait(1.0);
        Check(emoji.InAir() == 0 && !emoji.Visible, $"a CD with no lyrics: nothing ({emoji.InAir()})");

        await CheckScreens(song);

        if (DisplayServer.GetName() != "headless")
        {
            foreach (var (name, view) in new[] { ("floor", floor), ("stand", stand), ("bowl", bowl) })
            {
                Look(view.From, view.At);
                Play(song, Mixed + 5);
                await Wait(2.8);
                Shot($"emoji_{_style}_{name}.png");
            }
            await PictureScreens(song, cam, Look, front, fwd, side);
            Look(floor.From, floor.At);
            if (ConcertBeatDebug.Instance is { } debug)
            {
                debug.Command(new[] { "debug", "on" });
                Play(song, First + 1);
                await Wait(2.0);
                Shot($"emoji_{_style}_debug.png");
                Play(Song(2552002, false), First + 1);
                await Wait(0.6);
                Shot($"emoji_{_style}_debug_nolyrics.png");
                debug.Command(new[] { "debug", "off" });
            }
            // the frame with and without them, alternated so the show's own drift averages out
            foreach (var (name, view) in new[] { ("floor", floor), ("bowl", bowl) })
            {
                Look(view.From, view.At);
                var (gpu, cpu) = (new double[2], new double[2]);
                const int Rounds = 4;
                for (int round = 0; round < Rounds; round++)
                    for (int k = 0; k < 2; k++)
                    {
                        _rig.EmojiLevel = k;
                        Play(song, Mixed + 5 + round * 10);
                        var (g, c) = await Measure();
                        gpu[k] += g / Rounds;
                        cpu[k] += c / Rounds;
                    }
                _rig.EmojiLevel = 1f;
                GD.Print(string.Create(CultureInfo.InvariantCulture,
                    $"[concertemoji] perf {name} {_style}, {crowd.People} people, ms without/with emoji: gpu {gpu[0]:F2}/{gpu[1]:F2}, render cpu {cpu[0]:F2}/{cpu[1]:F2}"));
            }
        }

        // the operator's level, offline: hosting builds the set's rig, the cue reaches it
        _song = null;
        var svc = ConcertService.Instance!;
        svc.Command(1, "host 5", true, null);
        svc.Command(1, "cue emoji 0.3", true, null);
        ConcertRig? hosted = null;
        for (int i = 0; i < 200 && hosted == null; i++)
        {
            await Wait(0.1);
            hosted = ConcertRig.Live.Values.FirstOrDefault(r => IsInstanceValid(r) && MathF.Abs(r.EmojiLevel - 0.3f) < 0.01f);
        }
        Check(hosted != null && svc.EmojiOf(0) is 0.3f, $"'/concert cue emoji 0.3' sets the set's level ({svc.EmojiOf(0)})");
        svc.Command(1, "cue emoji 7", true, null);
        Check(svc.EmojiOf(0) is 1f, $"a level past 1 is 1 ({svc.EmojiOf(0)})");
        if (hosted != null && ConcertDeskUi.Instance is { } desk)
        {
            desk.Open(hosted, true);
            desk.SelectTab("lights");
            await Wait(0.6);
            var fader = desk.FindChild("emoji", true, false) as HSlider;
            Check(fader is { FocusMode: Control.FocusModeEnum.All }, $"the desk's Lights page has the fader, focusable for the pad");
            if (fader != null)
            {
                fader.Value = 0.5;
                await Wait(0.6);
                Check(svc.EmojiOf(0) is 0.5f, $"moving it sets the level ({svc.EmojiOf(0)})");
            }
            Shot($"emoji_{_style}_desk.png");
        }
        Finish(null);
    }

    public override void _Ready() => _ = Run();

    /// <summary>Mean GPU and render-thread CPU time of the viewport over 2 s, after 2.6 s: a full air of emoji.</summary>
    private async Task<(double Gpu, double Cpu)> Measure()
    {
        var vp = GetViewport().GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(vp, true);
        await Wait(2.6);
        double gpu = 0, cpu = 0, start = RealClock.Now;
        int n = 0;
        while (RealClock.Now - start < 2.0)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            gpu += RenderingServer.ViewportGetMeasuredRenderTimeGpu(vp);
            cpu += RenderingServer.ViewportGetMeasuredRenderTimeCpu(vp);
            n++;
        }
        return (gpu / Math.Max(1, n), cpu / Math.Max(1, n));
    }

    private void Finish(string? error)
    {
        _song = null;
        if (error != null) { GD.Print($"[concertemoji] RESULT: FAIL {error}"); GetTree().Quit(1); return; }
        GD.Print(_failed == 0 ? "[concertemoji] RESULT: ok" : $"[concertemoji] RESULT: FAIL {_failed} checks");
        GetTree().Quit(_failed == 0 ? 0 : 1);
    }

    private void Shot(string file)
    {
        if (DisplayServer.GetName() == "headless") return;
        string path = ProjectSettings.GlobalizePath("res://test_output/concert/" + file);
        DirAccess.MakeDirRecursiveAbsolute(path.GetBaseDir());
        GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print($"[concertemoji] screenshot {path}");
    }
}
