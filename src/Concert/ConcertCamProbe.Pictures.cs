using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Core;

namespace UnitSport.Concert;

/// <summary>
/// <c>--concertcamshots &lt;folder of a CD library's copy&gt; [--stagecd N]</c> (#2597), windowed, on the real tiles as
/// <c>--concertcamcheck</c>: the camera work photographed on a real song, into <c>test_output/2597/joined/&lt;style&gt;_*.png</c>: the lead
/// playing to a Steadicam (from the crowd and through its lens), the operator waiting and walking to a mark, a phrase from the front of
/// house, each technique, a drop on the screens. The HUD is hidden and a fill light is put on the lead (<c>--fill energy</c>, 0 none), so
/// these are not the show's own light. <c>--sets lens,walk,phrase,sheet,drop,clip</c> picks (<c>sight</c>: a check that the program is never
/// nearly black, <c>--from</c>/<c>--to</c> beats, the whole song by default); <c>--camperf seconds</c> instead times the
/// frames of the show as it runs (<c>--fx off|full</c>).
/// </summary>
public partial class ConcertCamProbe
{
    private ConcertRig _show = null!;
    private CdInfo? _cd;
    private double _from, _at;
    private SpotLight3D? _fill;
    private float _energy;
    /// <summary>The camera whose operator the fill light is on, -1: the lead.</summary>
    private int _fillOn = -1;
    private string _dir = "", _style = "cartoon";

    private double SongT => _from + (Net.ClockSync.ServerNow - _at);
    private double Per => 60.0 / _cd!.Bpm;
    private double First => _cd!.BeatOffset + (_cd.Analysis?.Downbeat ?? 0) * Per;
    private double Beat => (SongT - First) / Per;
    private void Seek(double t) { _from = t; _at = Net.ClockSync.ServerNow; }
    private void SeekBeat(double b) => Seek(First + b * Per);

    public override void _Process(double delta)
    {
        if (_cd == null || _show == null) return;
        _show.Music.Forced = (_cd, SongT);
        _show.CrowdSong = (_cd, SongT);
        if (_fill == null) return;
        var cams = _show.Cameras;
        if (cams.Performers?.Lead is not { HasHead: true } lead) return;
        var at = _fillOn >= 0 ? cams.Rigs[_fillOn].Position : cams.GlobalTransform.AffineInverse() * (lead.GlobalTransform * lead.HeadPose.Origin);
        _fill.Transform = new Transform3D(Basis.Identity, at + Front * 5f + Vector3.Up * 2f).LookingAt(at - Vector3.Up * 0.4f, Vector3.Up);
    }

    private Vector3 Front => (_show.Plan!.StagePoint(0, 0, 1) - _show.Plan.StagePoint(0, 0, 0)).Normalized();

    private async Task Next() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    private async Task Drawn() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    private async Task Until(double beat) { while (Beat < beat) await Next(); }

    private async Task Save(Texture2D from, string name)
    {
        await Drawn();
        from.GetImage().SavePng($"{_dir}/{_style}_{name}.png");
        GD.Print($"[concertcam] picture {_style}_{name}.png at beat {Beat:F1}: {Lead()}");
    }

    private string Lead()
    {
        var cams = _show.Cameras;
        if (cams.Performers is not { } p) return "no lead";
        var s = p.LeadState;
        string lens = p.LensAt is { } l ? $"lens {l.DistanceTo(cams.LeadAt):F1} m off" : "no lens";
        return $"stage ({s.X:F1}, {s.Z:F1}) speed {s.Speed:F1} move {s.Move} toCamera {s.ToCamera:F2} {lens}, gaze body {Mathf.RadToDeg(p.Gaze.Body):F0} head {Mathf.RadToDeg(p.Gaze.Head):F0}, " +
            $"cam {cams.OnAir + 1} {cams.OnAirShot.Kind} {cams.OnAirTechnique}, fx {_show.ScreenEffectNow.Effect} {_show.ScreenEffectNow.Strength:F2}, {_show.Desk.Section}";
    }

    private async Task Pictures(ConcertRig rig)
    {
        _show = rig;
        var cams = rig.Cameras;
        _style = CmdArgs.Value("--style") ?? "cartoon";
        _dir = ProjectSettings.GlobalizePath("res://test_output/2597/joined");
        DirAccess.MakeDirRecursiveAbsolute(_dir);
        string folder = CmdArgs.Value("--concertcamshots")!;
        _cd = CdInfo.FromJson(File.ReadAllText(Path.Combine(folder, (CmdArgs.Value("--stagecd") ?? "39") + ".json")));
        if (_cd == null) { Finish("no CD in " + folder); return; }
        CdLibrary.Instance?.AddForCheck(_cd);
        rig.ForceLive = true;
        GetWindow().Size = new Vector2I(1280, 720);
        GetViewport().Scaling3DScale = 1f;
        GetViewport().Msaa3D = Viewport.Msaa.Msaa4X;
        foreach (var layer in GetTree().Root.FindChildren("*", nameof(CanvasLayer), true, false).OfType<CanvasLayer>()) layer.Visible = false;
        float energy = _energy = CmdArgs.Value("--fill") is { } f ? f.ToFloat() : 2.5f;
        if (energy > 0f) cams.AddChild(_fill = new SpotLight3D { Name = "PictureFill", SpotRange = 14f, SpotAngle = 18f, LightEnergy = energy, LightColor = new Color(1f, 0.93f, 0.85f) });
        ConcertCameras.ProgramWanted++;
        Seek(20);
        await Wait(4.0);
        if (CmdArgs.Value("--camperf") is { } seconds) { await Perf(seconds.ToFloat()); return; }
        var sets = (CmdArgs.Value("--sets") ?? "lens,walk,phrase,sheet,drop").Split(',');
        var eye = new Camera3D { Name = "ProbeEye", Far = 3000f, Fov = 45f };
        cams.AddChild(eye);
        cams.ForcedSnaps = false;
        if (sets.Contains("lens")) await LensSet(cams, eye);
        if (sets.Contains("walk")) await WalkSet(cams, eye);
        if (sets.Contains("phrase")) await PhraseSet(cams, eye);
        if (sets.Contains("sheet")) await SheetSet(cams);
        if (sets.Contains("drop")) await DropSet(cams, eye);
        if (sets.Contains("clip")) await ClipSet(cams);
        if (sets.Contains("sight")) await SightSet(cams);
        if (sets.Contains("random")) await RandomSet(cams);
        ConcertCameras.ProgramWanted--;
        Finish(null);
    }

    private static void Look(Camera3D eye, Vector3 from, Vector3 at, float fov)
    {
        eye.Transform = new Transform3D(Basis.Identity, from).LookingAt(at, Vector3.Up);
        eye.Fov = fov;
        eye.MakeCurrent();
    }

    /// <summary>The plan of the song playing, under a catch-up walk too.</summary>
    private IStageBlocking? Planned => _show.Cameras.Performers?.Blocking is var b && b is StageCatchUp walk ? walk.Plan : b;

    private int Beats => (int)((_cd!.Duration - First) / Per) - 8;

    /// <summary>
    /// The lead playing to a Steadicam, as the director runs it (it knows the cuts ahead, so the operator is there): each of the plan's
    /// lens windows is logged (whether a Steadicam was on air, whether it was the lead's lens, how far they turned), and the first three
    /// in which they turn to it are photographed from the crowd's side and through that lens.
    /// </summary>
    private async Task LensSet(ConcertCameras cams, Camera3D eye)
    {
        var plan = Planned!;
        cams.Forced = null;
        SeekBeat(20);
        int shots = 0, window = 0;
        bool open = false, steadicam = false, lensed = false;
        float turned = 0f;
        double begun = 0;
        var p = cams.Performers!;
        while (Beat < Beats && shots < 3)
        {
            await Next();
            bool on = plan.At(Beat).ToCamera > 0.9f;
            if (on && !open) (open, begun, steadicam, lensed, turned) = (true, Beat, false, false, 0f);
            if (!on && open)
            {
                open = false;
                GD.Print($"[concertcam] lens window {++window} (beats {begun:F0}..{Beat:F0}): Steadicam on air {steadicam}, a lens in front {lensed}, turned at most {turned:F0} deg");
            }
            if (!on) continue;
            bool mine = cams.Rigs[cams.OnAir].Kind == RigKind.Steadicam;
            steadicam |= mine;
            lensed |= p.LensAt != null;
            turned = MathF.Max(turned, Mathf.RadToDeg(MathF.Abs(p.Gaze.Body) + MathF.Abs(p.Gaze.Head)));
            // the turn has had time to come round
            // photographed once the lead's face has come round to the lens
            if (!mine || p.LensAt == null || _lastShot > begun - 1 || !cams.Read(out var facing) || facing.AngleDeg > 40f) continue;
            _lastShot = Beat;
            shots++;
            await Save(cams.ProgramTexture, $"lens{shots}_through");
            var r = cams.Rigs[cams.OnAir];
            var lead = cams.LeadAt;
            var mid = lead.Lerp(r.Position, 0.5f);
            var across = ((r.Position - lead) with { Y = 0 }).Normalized().Cross(Vector3.Up);
            if (across.Dot(Front) < 0f) across = -across;
            Look(eye, mid + across * 4.2f + Front * 1.5f + Vector3.Up * 0.5f, mid - Vector3.Up * 0.3f, 40f);
            await Next();
            await Save(GetViewport().GetTexture(), $"lens{shots}_crowd");
        }
    }

    private double _lastShot = double.NegativeInfinity;

    /// <summary>The second operator waiting low in the corner, then walking to the mark of a cut.</summary>
    private async Task WalkSet(ConcertCameras cams, Camera3D eye)
    {
        SeekBeat(40);
        // the washes up and the fill on the operator: a black figure on a dark deck is otherwise a shape
        _show.Desk.HeldSection = ShowSection.Chorus;
        _fillOn = 11;
        if (_fill != null) _fill.LightEnergy = _energy * 3f;
        cams.ForcedTechnique = Technique.LockedOn;
        cams.Forced = new Shot(7, ShotKind.Default, 0f);
        await Wait(9.0);
        var r = cams.Rigs[11];
        var corner = r.Position;
        var view = corner + Front * 4.5f + Vector3.Up * 0.7f;
        Look(eye, view, corner - Vector3.Up * 0.2f, 40f);
        await Wait(0.3);
        await Save(GetViewport().GetTexture(), "walk_0_waiting");
        cams.Forced = new Shot(11, ShotKind.Bust, -1f);
        for (int i = 1; i <= 6; i++)
        {
            // the eye follows from where it stood: the deck's front
            var at = cams.Rigs[11].Position;
            Look(eye, at + Front * 4.5f + Vector3.Up * 0.7f, at - Vector3.Up * 0.2f, 40f);
            await Wait(0.75);
            await Save(GetViewport().GetTexture(), $"walk_{i}");
        }
        _fillOn = -1;
        if (_fill != null) _fill.LightEnergy = _energy;
        _show.Desk.HeldSection = null;
    }

    /// <summary>Eight looks from the front of house over the 8 bars in which the singer goes furthest across.</summary>
    private async Task PhraseSet(ConcertCameras cams, Camera3D eye)
    {
        var plan = Planned!;
        double best = 16;
        float most = 0f, middle = 0f;
        for (int bar = 4; bar * 4 + 32 < Beats; bar++)
        {
            var xs = Enumerable.Range(0, 33).Select(k => plan.At(bar * 4 + k).X).ToArray();
            float range = xs.Max() - xs.Min();
            if (range > most) { most = range; best = bar * 4; middle = (xs.Max() + xs.Min()) / 2f; }
        }
        GD.Print($"[concertcam] phrase: beats {best}..{best + 32}, {most:F1} m across");
        // long enough before for the walk that catches up with the plan after a seek to be over
        SeekBeat(best - 60);
        cams.Forced = new Shot(7, ShotKind.Default, 0f);
        var stage = _show.Plan!;
        _show.Desk.HeldSection = ShowSection.Chorus;
        var centre = stage.StagePoint(middle, stage.Event.DeckHeight + 1.2f, plan.At(best + 16).Z);
        var from = centre + Front * 18f + Vector3.Up * 2.2f;
        float fov = Mathf.RadToDeg(2f * MathF.Atan((most + 6f) / 2f / 18f * 9f / 16f));
        for (int i = 0; i < 8; i++)
        {
            await Until(best + i * 4);
            Look(eye, from, centre, Math.Max(18f, fov));
            await Next();
            await Save(GetViewport().GetTexture(), $"phrase_{i}");
            if (cams.Performers?.Lead is { } lead)
                GD.Print($"[concertcam] phrase: the lead on screen at {eye.UnprojectPosition(lead.GlobalPosition + Vector3.Up)}");
        }
        _show.Desk.HeldSection = null;
    }

    /// <summary>One program picture a technique, the lead's head in the frame.</summary>
    private async Task SheetSet(ConcertCameras cams)
    {
        (int Cam, ShotKind Kind, Technique T)[] wanted =
        {
            (1, ShotKind.Bust, Technique.LockedOn), (1, ShotKind.Face, Technique.CentralFraming), (5, ShotKind.Bust, Technique.FourthWall),
            (1, ShotKind.Bust, Technique.Profile), (5, ShotKind.Bust, Technique.OverShoulder), (5, ShotKind.Full, Technique.Orbit),
            (5, ShotKind.Full, Technique.Silhouette), (11, ShotKind.Full, Technique.LowAngle), (5, ShotKind.Bust, Technique.Handheld),
            (5, ShotKind.Bust, Technique.Dutch), (0, ShotKind.Bust, Technique.Gesture), (0, ShotKind.Bust, Technique.ZoomIn),
            (2, ShotKind.Full, Technique.Push), (1, ShotKind.Bust, Technique.Tracking), (1, ShotKind.Full, Technique.Truck),
            (2, ShotKind.Bust, Technique.Parallax), (4, ShotKind.Bust, Technique.Arc), (4, ShotKind.Full, Technique.Pedestal),
            (4, ShotKind.Full, Technique.GroundLevel), (3, ShotKind.Full, Technique.Overhead), (3, ShotKind.Bust, Technique.HighAngle),
            (10, ShotKind.Default, Technique.FirstPerson), (9, ShotKind.Default, Technique.Aerial), (7, ShotKind.Default, Technique.Wide),
        };
        string only = CmdArgs.Value("--only") ?? "";
        SeekBeat(40);
        await Wait(2.0);
        foreach (var (cam, kind, technique) in wanted)
        {
            if (only.Length > 0 && !only.Split('+').Contains(technique.ToString())) continue;
            cams.ForcedTechnique = technique;
            cams.Forced = new Shot(cam, kind, 1f);
            await Wait(technique is Technique.OverShoulder or Technique.Silhouette or Technique.Orbit ? 4.5 : 2.6);
            // until the lead's head is well inside the frame (a walking operator, a camera still travelling)
            for (int tries = 0; tries < 40 && !HeadFramed(cams); tries++) await Wait(0.25);
            await Save(cams.ProgramTexture, $"tech_{technique}");
            if (!HeadFramed(cams) && kind != ShotKind.Default) GD.Print($"[concertcam] {technique}: the head is not well in the frame");
        }
    }

    /// <summary>The program as the director runs it at 16 moments of the song, one at random in each sixteenth of it.</summary>
    private async Task RandomSet(ConcertCameras cams)
    {
        cams.Forced = null;
        var rng = new Random(2597);
        SeekBeat(0);
        await Wait(3.0);
        for (int i = 0; i < 16; i++)
        {
            await Until(Beats * (i + rng.NextDouble()) / 16.0);
            var shot = cams.OnAirShot;
            GD.Print($"[concertcam] moment {i:D2}: {CameraRig.Names[shot.Cam]} {shot.Kind} {cams.OnAirTechnique}");
            await Save(cams.ProgramTexture, $"random_{i:D2}");
        }
    }

    /// <summary>The lead's head well inside the picture on air, hat and all, nobody across it and not a dot.</summary>
    private static bool HeadFramed(ConcertCameras cams) =>
        cams.Read(out var r) && !r.Covered && MathF.Abs(r.NdcX) < 0.6f && r.NdcY > -0.7f && r.NdcY + r.LeadSize * 2.5f < 0.95f && r.LeadSize > 0.05f;

    /// <summary>The stage from the crowd on the song's drop, the effect the show picks on its side screens.</summary>
    private async Task DropSet(ConcertCameras cams, Camera3D eye)
    {
        float drop = _cd!.Analysis?.Drops is { Length: > 0 } d ? d[0] : 60f;
        SeekBeat(Math.Round((drop - First) / Per) - 6);
        cams.Forced = null;
        var stage = _show.Plan!;
        // far enough out to take in every screen, then close under one of the side ones
        var screens = stage.Patch.Fixtures.Where(f => f.Group == RigGroup.Screens).ToArray();
        var at = stage.StagePoint(0, stage.Event.DeckHeight + 3f, 0);
        var across = Front.Cross(Vector3.Up);
        float half = screens.Max(f => MathF.Abs((f.Position - at).Dot(across)) + f.ScreenSize.X / 2f) + 3f;
        var side = screens.OrderByDescending(f => MathF.Abs((f.Position - at).Dot(across))).First();
        double start = Math.Round((drop - First) / Per);
        for (int i = 0; i < 4; i++)
        {
            await Until(start + 2 + i * 4);
            Look(eye, at + Front * (half / 0.87f) + Vector3.Up * 1f, at, 52f);
            await Next();
            await Save(GetViewport().GetTexture(), $"drop_{i}");
            Look(eye, side.Position + side.Home * (side.ScreenSize.X * 1.5f) - Vector3.Up * 2f, side.Position - Vector3.Up * 1f, 45f);
            await Next();
            await Save(GetViewport().GetTexture(), $"drop_{i}_screen");
            GD.Print($"[concertcam] drop: screens in the show {_show.Event.Screens}");
        }
    }

    /// <summary>16 s of the program feed as the director runs it, filmed (<see cref="ClipRecorder"/>).</summary>
    private async Task ClipSet(ConcertCameras cams)
    {
        cams.Forced = null;
        cams.ForcedSnaps = true;
        SeekBeat(88);
        await Wait(3.0);
        var layer = new CanvasLayer { Layer = 120 };
        var view = new TextureRect { Texture = cams.ProgramTexture, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize };
        view.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(view);
        AddChild(layer);
        await Wait(0.3);
        GD.Print($"[concertcam] clip: {ClipRecorder.Film(GetTree(), "concert-program") ?? "no clip"}");
        double end = Net.ClockSync.ServerNow + 16;
        var seen = new List<string>();
        while (Net.ClockSync.ServerNow < end)
        {
            await Next();
            string cut = $"cam {cams.OnAir + 1} {cams.OnAirShot.Kind} {cams.OnAirTechnique}";
            if (seen.Count == 0 || seen[^1] != cut) seen.Add(cut);
        }
        ClipRecorder.Cut();
        GD.Print($"[concertcam] clip cuts: {string.Join(" | ", seen)}");
        while (ClipRecorder.Busy) await Next();
        layer.QueueFree();
    }

    /// <summary>The frames of the show as it runs, the director live: their times, and how many took over 100 ms.</summary>
    private async Task Perf(float seconds)
    {
        Core.GameSettings.Current.ConcertScreenFx = (int)(CmdArgs.Value("--fx") == "off" ? ScreenFxLevel.Off : ScreenFxLevel.Full);
        var cams = _show.Cameras;
        cams.Forced = null;
        SeekBeat(88);
        await Wait(8.0);
        SeekBeat(88);
        var times = new List<double>();
        var effects = new HashSet<ScreenEffect>();
        ulong last = Time.GetTicksUsec(), end = last + (ulong)(seconds * 1e6);
        GD.Print("[concertcam] perf: timing begins");
        while (Time.GetTicksUsec() < end)
        {
            await Next();
            ulong now = Time.GetTicksUsec();
            times.Add((now - last) / 1000.0);
            last = now;
            effects.Add(_show.ScreenEffectNow.Effect);
        }
        times.Sort();
        GD.Print($"[concertcam] perf: fx {CmdArgs.Value("--fx") ?? "full"}, {times.Count} frames in {seconds:F0} s: mean {times.Average():F2} ms, median {times[times.Count / 2]:F2}, " +
            $"p95 {times[times.Count * 95 / 100]:F2}, p99 {times[times.Count * 99 / 100]:F2}, max {times[^1]:F0}, over 100 ms {times.Count(t => t > 100)}; effects seen {string.Join(" ", effects)}");
        ConcertCameras.ProgramWanted--;
        Finish(null);
    }

    /// <summary>How far over the deck an artist's lower ankle may be (a jump), and under it (the catwalk, 0.6 m down), m.</summary>
    private const float MostFeet = 0.75f, LeastFeet = 0.65f;

    /// <summary>A program picture's mean brightness under this is nearly black (a lens against something).</summary>
    private const float NearlyBlack = 0.02f;

    /// <summary>
    /// The program as the director runs it, sampled once a beat over <c>--from</c>..<c>--to</c> (the whole song): outside the Blackout
    /// sections no picture is nearly black (something right in front of a long lens: a moving head on the deck), and no auto camera
    /// sees its own body.
    /// </summary>
    private async Task SightSet(ConcertCameras cams)
    {
        cams.Forced = null;
        cams.ForcedSnaps = true;
        double from = CmdArgs.Value("--from")?.ToFloat() ?? 0f, to = CmdArgs.Value("--to")?.ToFloat() ?? Beats;
        SeekBeat(from);
        await Wait(3.0);
        int samples = 0, black = 0;
        // --headless draws nothing: all but the brightness is still checked (with --fixed-fps 60, always at 60 steps a second)
        bool drawn = DisplayServer.GetName() != "headless";
        var own = new SortedSet<int>();
        // every frame: how long a face or a bust stays without its head, and how high anybody's feet are over the deck
        double last = Net.ClockSync.ServerNow, lost = 0, worst = 0, total = 0;
        int spells = 0, floating = 0;
        float highest = 0f, lowest = 0f;
        string worstWhat = "";
        var deck = _show.Plan!.StagePoint(0, _show.Event.DeckHeight, 0).Y;
        // nobody's foot in a safe zone (#2597), stage frame; --zonedump writes what everybody walked, for a plot
        var zones = _show.Plan.SafeZones;
        var origin = _show.Plan.StagePoint(0, 0, 0);
        Vector3 ex = _show.Plan.StagePoint(1, 0, 0) - origin, ez = _show.Plan.StagePoint(0, 0, 1) - origin;
        int inside = 0, checkedFeet = 0, operatorFrames = 0;
        float deepest = float.MaxValue;
        // and no operator's foot past a side of the deck: how far out, m
        int over = 0;
        float furthest = 0f;
        string furthestWhat = "";
        void OnTheDeck(string who, Vector3 ankle)
        {
            var d = ankle - origin;
            var e = _show.Event;
            float x = d.Dot(ex), z = d.Dot(ez), hw = e.Width / 2f;
            float back = e.Layout == StageLayout.Center ? -hw : -e.Depth, front = e.Layout == StageLayout.Center ? hw : 0f;
            float @out = MathF.Max(MathF.Abs(x) - hw, MathF.Max(back - z, z - front));
            if (@out <= 0f) return;
            over++;
            if (@out > furthest) (furthest, furthestWhat) = (@out, FormattableString.Invariant($"{who} at beat {Beat:F1}: x {x:F2}, z {z:F2}"));
        }
        string deepestWhat = "";
        var told = new HashSet<string>();
        var dump = CmdArgs.Value("--zonedump") is { } path ? new System.Text.StringBuilder() : null;
        if (dump != null)
        {
            var e = _show.Event;
            dump.AppendLine(FormattableString.Invariant($"stage {e.Width} {e.Depth} {(int)e.Layout}"));
            foreach (var z in zones) dump.AppendLine(FormattableString.Invariant($"zone {z.X} {z.Z} {z.X1} {z.Z1} {z.R} {z.Kind}"));
        }
        void Feet(string who, Vector3 ankle)
        {
            var d = ankle - origin;
            float x = d.Dot(ex), z = d.Dot(ez);
            checkedFeet++;
            foreach (var s in zones)
            {
                float off = s.Off(x, z);
                if (off < deepest) (deepest, deepestWhat) = (off, FormattableString.Invariant($"{who} at beat {Beat:F1}: {off + s.R:F2} m from {s.Kind} {s.Fixture} (zone {s.R:F1} m)"));
                if (off >= 0f) continue;
                inside++;
                if (told.Add($"{who} {s.Fixture}"))
                    GD.Print(FormattableString.Invariant($"[concertcam] {who} in the zone of {s.Kind} {s.Fixture} at beat {Beat:F1}: {off + s.R:F2} m from it, zone {s.R:F1} m"));
                break;
            }
        }
        void Track(string who, Vector3 l, Vector3 r)
        {
            Feet(who, l);
            Feet(who, r);
            var d = (l + r) / 2f - origin;
            dump?.AppendLine(FormattableString.Invariant($"track {who.Replace(' ', '_')} {d.Dot(ex):F2} {d.Dot(ez):F2}"));
        }
        // and no operator's body into anybody: between their middles, m. A stand-in player crosses operator 1's place every 20 s and stands by there
        const float Apart = 0.45f;
        const double Every = 20.0;
        var who = new List<(string Name, Vector3 At)>();
        var operators = new List<(string Name, Vector3 At)>();
        int close = 0, pairs = 0, standFrames = 0;
        float nearest = float.MaxValue;
        string nearestWhat = "";
        double standSince = -Every;
        Vector3 standFrom = default, standTo = default;
        float standNear = float.MaxValue;
        void StandIn()
        {
            double t = Net.ClockSync.ServerNow - standSince;
            if (t >= Every)
            {
                if (operators.Count == 0) return;
                var spot = operators[0].At;
                spot.Y = deck;
                // from 4 m off, straight through where they are now, to stand a step past it
                var from = spot - ex * 4f;
                // nobody walks in out of thin air: it waits while an operator stands where it would appear
                foreach (var (_, at) in operators)
                    if (new Vector2(at.X - from.X, at.Z - from.Z).Length() < 1.5f) return;
                (standSince, t) = (Net.ClockSync.ServerNow, 0.0);
                standFrom = from;
                standTo = spot + ex * 0.5f;
            }
            cams.StandIn = standFrom.Lerp(standTo, (float)Math.Clamp(t * 1.2 / (standTo - standFrom).Length(), 0.0, 1.0));
        }
        void Spacing()
        {
            if (cams.StandIn is { } stand) who.Add(("the stand-in player", stand));
            for (int i = 0; i < operators.Count; i++)
                for (int k = 0; k < who.Count + i; k++)
                {
                    var (name, at) = k < who.Count ? who[k] : operators[k - who.Count];
                    var d = operators[i].At - at;
                    float apart = MathF.Sqrt(d.X * d.X + d.Z * d.Z);
                    pairs++;
                    if (name == "the stand-in player") { standFrames++; standNear = MathF.Min(standNear, apart); }
                    if (apart < nearest) (nearest, nearestWhat) = (apart, FormattableString.Invariant($"{operators[i].Name} and {name} at beat {Beat:F1}"));
                    if (apart >= Apart) continue;
                    close++;
                    if (told.Add($"{operators[i].Name} near {name}"))
                        GD.Print(FormattableString.Invariant($"[concertcam] {operators[i].Name} {apart:F2} m from {name} at beat {Beat:F1}"));
                }
        }
        // who a shot of the lead has widened for (#2597), by how much deeper or nearer than the lead they stand along the lens's axis
        var gaps = new int[5];
        int leadFrames = 0, widened = 0, easing = 0, offDepth = 0, forOperator = 0, starts = 0, restarts = 0;
        float worstGap = 0f;
        string worstGapWhat = "";
        var cutShot = default(Shot);
        bool taken = false, takenInCut = false;
        void Pairs()
        {
            var shot = cams.OnAirShot;
            var r = cams.Rigs[cams.OnAir];
            if (shot != cutShot) (cutShot, taken, takenInCut) = (shot, false, false);
            if (!shot.OnLead || r.Operator != 0) return;
            leadFrames++;
            bool now = r.PairTaken != null;
            if (now && !taken) { starts++; if (takenInCut) restarts++; takenInCut = true; }
            taken = now;
            if (r.ShotPair > 0f) widened++;
            if (r.PairTaken is not { } who) { if (r.ShotPair > 0f) easing++; return; }
            float gap = MathF.Abs(r.PairGap);
            gaps[gap <= 0.5f ? 0 : gap <= 1.5f ? 1 : gap <= 2f ? 2 : gap <= 3f ? 3 : 4]++;
            // the limits of somebody already taken in: 2 m and a third of the lead's depth
            if (gap > 2.001f || gap > 0.3301f * r.PairLeadDepth)
            {
                offDepth++;
                if (gap > worstGap) (worstGap, worstGapWhat) = (gap, FormattableString.Invariant($"beat {Beat:F1}, {r.Name} {shot.Kind}, lead {r.PairLeadDepth:F1} m deep, them {r.PairGap:+0.0;-0.0} m"));
            }
            foreach (var (_, at) in operators)
                if (new Vector2(at.X - who.X, at.Z - who.Z).Length() < 0.2f) { forOperator++; break; }
        }
        async Task Watch(double until)
        {
            while (Beat < until)
            {
                await Next();
                double now = Net.ClockSync.ServerNow, dt = now - last;
                last = now;
                if (cams.HeadLost() is { } what)
                {
                    lost += dt;
                    total += dt;
                    if (lost > 0.5 && lost - dt <= 0.5)
                    {
                        spells++;
                        var r = cams.Rigs[cams.OnAir];
                        GD.Print($"[concertcam] head {what} over 0.5 s at beat {Beat:F1}: {r.Name} {cams.OnAirShot.Kind} {cams.OnAirTechnique}");
                    }
                    if (lost > worst) (worst, worstWhat) = (lost, $"{what} at beat {Beat:F1}, {cams.Rigs[cams.OnAir].Name} {cams.OnAirTechnique}");
                }
                else lost = 0;
                who.Clear();
                operators.Clear();
                foreach (var (op, l, r) in cams.OperatorAnkles())
                {
                    operators.Add(($"operator {op + 1}", (l + r) / 2f));
                    operatorFrames++;
                    OnTheDeck($"operator {op + 1}", l);
                    OnTheDeck($"operator {op + 1}", r);
                    Track($"operator {op + 1}", l, r);
                }
                StandIn();
                Pairs();
                if (cams.Performers is not { } p) continue;
                for (int i = 0; i < p.Count; i++)
                {
                    var (l, r) = p.Ankles(i);
                    Track($"artist {i}", l, r);
                    who.Add(($"artist {i}", (l + r) / 2f));
                    // the lower ankle: the one that carries them
                    float low = MathF.Min(l.Y, r.Y) - (float)deck;
                    if (low > highest && low > MostFeet)
                        GD.Print($"[concertcam] artist {i} {low:F2} m over the deck at beat {Beat:F1}: L {l}, R {r}");
                    highest = MathF.Max(highest, low);
                    lowest = MathF.Min(lowest, low);
                    if (low > MostFeet || low < -LeastFeet) floating++;
                }
                Spacing();
            }
        }
        for (double next = Math.Ceiling(Beat); next < to; next++)
        {
            await Watch(next);
            float luma = 1f;
            if (drawn)
            {
                await Drawn();
                var img = cams.ProgramTexture.GetImage();
                img.Resize(64, 36, Image.Interpolation.Bilinear);
                luma = 0f;
                for (int y = 0; y < 36; y++)
                    for (int x = 0; x < 64; x++) luma += img.GetPixel(x, y).Luminance;
                luma /= 64 * 36;
            }
            for (int i = 0; i < cams.Rigs.Count; i++)
                if (cams.SeesOwnKit(i) && own.Add(i + 1))
                    GD.Print($"[concertcam] camera {i + 1} sees itself at beat {Beat:F1}: on air {cams.OnAir == i}, fov {cams.Rigs[i].Fov:F1}, at {cams.Rigs[i].Position}, s {cams.Rigs[i].S:F2} boom {cams.Rigs[i].Boom:F2}, yaw {cams.Rigs[i].Yaw:F2} pitch {cams.Rigs[i].Pitch:F2}, lead at {cams.LeadAt}");
            if (_show.Desk.Section == ShowSection.Blackout) continue;
            samples++;
            if (luma >= NearlyBlack) continue;
            black++;
            var r = cams.Rigs[cams.OnAir];
            GD.Print($"[concertcam] nearly black at beat {Beat:F1}: mean {luma:F3}, fov {r.Fov:F1}, lead {r.Position.DistanceTo(cams.LeadAt):F1} m off, {Lead()}");
        }
        Check(spells == 0, $"no face or bust is without its head for over 0.5 s: {spells} spells, {total:F1} s in all, the longest {worst:F2} s ({worstWhat})");
        Check(floating == 0, $"everybody's carrying ankle stays between -{LeastFeet:F2} and {MostFeet:F2} m of the deck: {lowest:F2}..{highest:F2}, {floating} artist frames out");
        cams.StandIn = null;
        GD.Print(FormattableString.Invariant($"[concertcam] widening: {leadFrames} frames of shots on the lead, {widened} widened ({easing} easing out); taken in by depth gap 0-0.5: {gaps[0]}, 0.5-1.5: {gaps[1]}, 1.5-2: {gaps[2]}, 2-3: {gaps[3]}, over 3 m: {gaps[4]}; {starts} starts, {restarts} of them again within a cut"));
        Check(offDepth == 0 && forOperator == 0, $"no frame is widened for somebody off the lead's depth or for an operator: {offDepth} off depth, {forOperator} for an operator, the worst {worstGap:F1} m ({worstGapWhat})");
        Check(pairs > 0 && standFrames > 0 && close == 0,
            $"no operator comes within {Apart:F2} m of anybody: {close} of {pairs} pairs of frames nearer, the nearest {nearest:F2} m ({nearestWhat}); of the stand-in player {standNear:F2} m");
        if (dump != null) System.IO.File.WriteAllText(CmdArgs.Value("--zonedump")!, dump.ToString());
        Check(zones.Length > 0 && checkedFeet > 0 && operatorFrames > 0 && inside == 0,
            $"no artist's or operator's foot enters one of the {zones.Length} safe zones: {inside} of {checkedFeet} ankle frames in, nearest {deepestWhat}");
        Check(operatorFrames > 0 && over == 0, $"no operator's foot is past an edge of the deck: {over} ankle frames out, the furthest {furthest:F2} m ({furthestWhat})");
        if (!drawn) GD.Print("[concertcam] headless: whether the program is nearly black is not checked");
        else Check(samples > 0 && black == 0, $"the program is nearly black in {black} of {samples} samples outside Blackout");
        Check(own.Count == 0, $"no camera sees its own body ({string.Join(", ", own)})");
    }

}
