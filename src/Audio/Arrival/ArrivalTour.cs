using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Adventure.Places;
using UnitSport.Core;
using UnitSport.Audio.Cd;
using UnitSport.Items;
using UnitSport.Terrain.Format;

namespace UnitSport.Audio.Arrival;

/// <summary>
/// <c>--arrivalmusiccheck --arrivaltour &lt;file&gt;</c> on real tiles (#3295): walks each route of the file and says where
/// the music started, with a picture, and the game's own sound around it as WAVs in test_output/arrivalmusic/.
/// A line: <c>label;startE;startN;goalE;goalN[;rec][;radio]</c>, LV95; <c>#</c> comments. Not a pass or fail check:
/// a person reads what it prints.
/// </summary>
public partial class ArrivalCheck
{
    private const double StepM = 15, StepS = 0.5, BeyondM = 300;

    private AudioEffectCapture? _capture;
    private List<Vector2>? _sound;

    public override void _Process(double delta)
    {
        if (_capture == null) return;
        int n = _capture.GetFramesAvailable();
        if (n <= 0) return;
        var frames = _capture.GetBuffer(n);
        _sound?.AddRange(frames);
    }

    private async Task Tour(ArrivalMusic music, string file)
    {
        _capture = new AudioEffectCapture { BufferLength = 4f };
        AudioServer.AddBusEffect(0, _capture);
        var near = new List<Poi>();
        foreach (string line in System.IO.File.ReadAllLines(file))
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var f = line.Split(';');
            double N(int i) => double.Parse(f[i], CultureInfo.InvariantCulture);
            string label = f[0];
            var start = GlobalPos.FromLv95(N(1), N(2), 0);
            var goal = GlobalPos.FromLv95(N(3), N(4), 0);
            var (east, north, _) = start.OffsetTo(goal);
            double length = Math.Sqrt(east * east + north * north);
            (double e, double n) = (east / length, north / length);
            bool rec = f.Contains("rec"), radio = f.Contains("radio");

            _sound = null;
            _teleporter!.TeleportTo(N(1), N(2), label, (e, n));
            await Seconds(3);
            if (!await Until(() => Me is { } m && m.IsOnFloor() && m.Down == 0, 90))
            {
                GD.Print($"{Log} {label}: the body never stood at the start");
                continue;
            }
            await Seconds(6);
            music.Trigger.ForgetCooldown();
            music.Trigger.Reset();
            int before = music.Started;
            bool fired = false;
            double openFrom = -1, openTo = -1;
            var origin = Me!.Global;
            if (rec) _sound = new List<Vector2>();
            int unloaded = 0, steps = 0, generated = 0;
            double goalAlt = 0;
            for (double s = 0; s <= length + BeyondM; s += StepM)
            {
                if (!Move(origin, e * s, n * s)) unloaded++;
                steps++;
                if (!Real()) generated++;
                await Seconds(StepS);
                if (s <= length) goalAlt = Me!.Global.Alt;
                if (Opens(e, n))
                {
                    if (openFrom < 0) openFrom = s;
                    openTo = s;
                }
                if (fired || music.Started == before) continue;
                fired = true;
                var at = Me!.Global;
                PoiCatalogueHost.Current.Near(at, ArrivalPlaces.SearchM + 100, near);
                GD.Print(FormattableString.Invariant(
                    $"{Log} {label}: STARTED at {s:F0} of {length:F0} m, {at.HorizontalDistanceTo(goal):F0} m from the goal, alt {at.Alt:F0}, title \"{music.TitleText}\", ground {(Real() ? "real" : "GENERATED")}, near: {Names(near, at)}"));
                await Until(() => music.Sounding, 60);
                await Seconds(2);
                GD.Print($"{Log} shot {Shot(label)}");
                // the words wait for a stamp toast to leave; then a picture with them
                await Until(() => StampToast.Instance is not { Busy: true }, 20);
                await Seconds(2);
                GD.Print($"{Log} shot {Shot(label + "_title")}");
                await Eyes(label, e, n);
                if (!rec) continue;
                int started = _sound!.Count;
                if (radio) await RadioDuring(music, label);
                else await Until(() => !music.Sounding && music.Current == null, 120);
                await Seconds(4);
                Save(label, _sound!, started);
                _sound = null;
            }
            var end = Me!.Global;
            PoiCatalogueHost.Current.Near(end, 400, near);
            GD.Print(FormattableString.Invariant(
                $"{Log} {label}: {(fired ? "done" : "NOT STARTED")}, climbed {music.Trigger.Climbed:F0} m, covered {music.Trigger.Covered:F0} m, alt at the goal {goalAlt:F0}, view open between {openFrom:F0} and {openTo:F0} m of {length:F0}, unloaded steps {unloaded}, on generated ground {generated} of {steps}; places within 400 m of the end: {Names(near, end)}"));
            music.Teleported();
        }
        if (System.IO.File.ReadAllText(file).Contains(";rec")) await Levels(music);
        await Finish(0);
    }

    /// <summary>The body to <paramref name="east"/>, <paramref name="north"/> metres from <paramref name="from"/>, on the ground; false: not loaded there.</summary>
    private bool Move(GlobalPos from, double east, double north)
    {
        var me = Me!;
        var (e, n, _) = from.OffsetTo(me.Global);
        var at = me.GlobalPosition + me.Origin!.Frame.WorldOfEnu(me.Global, new Vector3((float)(east - e), 0, (float)-(north - n)));
        me.Velocity = Vector3.Zero;
        if (_ground(at) is not { } ground) return false;
        me.GlobalPosition = new Vector3(at.X, ground + 0.4f, at.Z);
        return true;
    }

    /// <summary>Whether the leaf under the body is surveyed data, not the generated fill.</summary>
    private bool Real()
    {
        var earth = GetTree().Root.FindChildren("*", "Node3D", true, false).OfType<Terrain.Earth.EarthWorld>().FirstOrDefault();
        if (earth == null) return false;
        var g = Me!.Global.Geodetic;
        return earth.Leaves.IsReal(Terrain.Leaves.LeafFrames.LeafAt(g.LatDeg, g.LonDeg));
    }

    /// <summary>A picture from the body's eyes the way it goes: the chase camera may sit in a crown.</summary>
    private async Task Eyes(string label, double e, double n)
    {
        var me = Me!;
        var before = GetViewport().GetCamera3D();
        var eyes = new Camera3D { Fov = 75, Far = 20000 };
        AddSibling(eyes);
        var eye = me.GlobalPosition + Vector3.Up * 1.6f;
        eyes.LookAtFromPosition(eye, eye + me.Origin!.Frame.WorldOfEnu(me.Global, new Vector3((float)e, 0, (float)-n)));
        me.Visible = false;
        eyes.MakeCurrent();
        await Seconds(1.5);
        GD.Print($"{Log} shot {Shot(label + "_eyes")}");
        me.Visible = true;
        before?.MakeCurrent();
        eyes.QueueFree();
    }

    private bool Opens(double e, double n)
    {
        var me = Me!;
        var at = me.Global;
        var feet = me.GlobalPosition;
        return ArrivalView.Opens((east, north) =>
            _ground(feet + me.Origin!.Frame.WorldOfEnu(at, new Vector3((float)east, 0, (float)-north))) is { } h ? h - feet.Y : null, (e, n));
    }

    private static string Names(List<Poi> near, GlobalPos at) => near.Count == 0 ? "none" : string.Join(", ",
        near.OrderBy(p => p.Pos.HorizontalDistanceSquaredTo(at)).Where(p => p.Kind is not (PoiKind.BusStop or PoiKind.RailStation)).Take(6)
            .Select(p => FormattableString.Invariant($"{p.Kind} {p.Name} {p.Pos.HorizontalDistanceTo(at):F0} m ({p.Elevation:F0})")));

    /// <summary>A real radio set down 3 m away 20 s into the piece: the piece has to give way.</summary>
    private async Task RadioDuring(ArrivalMusic music, string label)
    {
        await Seconds(20);
        if (await Radio3m() is not { } on) return;
        int at = _sound!.Count;
        bool gave = await Until(() => !music.Sounding, 8);
        GD.Print($"{Log} {label}: a radio starts during the piece: it {(gave ? "gave way" : "PLAYED ON")} ({(_sound!.Count - at) / AudioServer.GetMixRate():F1} s)");
        await Seconds(10);
        RadioManager.Instance!.Stop(on);
    }

    private async Task<RadioBody?> Radio3m()
    {
        if (RadioManager.Instance is not { } radios || !await Until(() => CdLibrary.Instance is { RatBeatId: >= 0 }, 60)
            || CdLibrary.Instance!.Find(CdLibrary.Instance.RatBeatId) is not { } cd) return null;
        var me = Me!;
        var where = me.GlobalPosition + -me.GlobalBasis.Z * 3f;
        radios.Throw(new RadioState("", 0, radios.Origin.ToGlobal(where), 0f, Vector3.Zero, Settled: true));
        await Seconds(1);
        var body = radios.GetChildren().OfType<RadioBody>().OrderBy(r => r.GlobalPosition.DistanceSquaredTo(where)).FirstOrDefault();
        if (body == null) return null;
        radios.Play(body, cd.Id, cd.Duration);
        await Until(() => body.Speaker is { Playing: true }, 10);
        return body;
    }

    /// <summary>The same spot's ambience alone, a radio alone and each piece's level as the game mixes it, in numbers.</summary>
    private async Task Levels(ArrivalMusic music)
    {
        GameSettings.Current.ArrivalMusic = false;
        await Seconds(5);
        _sound = new List<Vector2>();
        await Seconds(20);
        Save("levels_ambience", _sound, 0);
        _sound = new List<Vector2>();
        if (await Radio3m() is { } on)
        {
            _sound.Clear();
            await Seconds(30);
            Save("levels_radio", _sound, 0);
            _sound = null;
            RadioManager.Instance!.Stop(on);
        }
        GameSettings.Current.ArrivalMusic = true;
    }

    /// <summary>Writes the sound to a WAV and prints its numbers, then those of each second round the start and the end.</summary>
    private void Save(string label, List<Vector2> sound, int started)
    {
        if (sound.Count == 0)
        {
            GD.Print($"{Log} {label}: no sound captured");
            return;
        }
        int rate = (int)AudioServer.GetMixRate();
        var left = new float[sound.Count];
        var right = new float[sound.Count];
        for (int i = 0; i < sound.Count; i++) (left[i], right[i]) = (sound[i].X, sound[i].Y);
        string dir = ProjectSettings.GlobalizePath("res://test_output/arrivalmusic");
        System.IO.Directory.CreateDirectory(dir);
        string path = System.IO.Path.Combine(dir, $"real_{label}.wav");
        var pcm = ArrivalPieces.Pcm(left, right);
        ArrivalPieces.WriteWav(path, pcm, rate);
        static double Db(double v) => v <= 1e-9 ? -180 : 20 * Math.Log10(v);
        double peak = sound.Max(v => Math.Max(Math.Abs(v.X), Math.Abs(v.Y)));
        int clipped = sound.Count(v => Math.Abs(v.X) >= 0.999f || Math.Abs(v.Y) >= 0.999f);
        double Rms(int from, int to)
        {
            double sum = 0;
            for (int i = from; i < to; i++) sum += (sound[i].X * sound[i].X + sound[i].Y * sound[i].Y) * 0.5;
            return Math.Sqrt(sum / Math.Max(1, to - from));
        }
        GD.Print(FormattableString.Invariant(
            $"{Log} {label}: {sound.Count / (double)rate:F1} s, peak {Db(peak):F1} dBFS, rms {Db(Rms(0, sound.Count)):F1} dBFS, {clipped} clipped, music from {started / (double)rate:F1} s, {path}"));
        var seconds = new List<string>();
        for (int i = 0; i + rate <= sound.Count; i += rate) seconds.Add(Db(Rms(i, i + rate)).ToString("F0", CultureInfo.InvariantCulture));
        GD.Print($"{Log} {label}: rms per second {string.Join(' ', seconds)}");
    }
}
