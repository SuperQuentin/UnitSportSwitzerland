using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Audio;
using UnitSport.Core;
using UnitSport.Terrain;

namespace UnitSport.World.Ropeways;

/// <summary>
/// What the lifts round the ears sound like (#3383): the drive's hum in the nearest stations, sheaves rattling as a carrier
/// passes a pylon, cabin doors, a cable car's departure bell. All of it follows the lift's own time (<see cref="LiftCues"/>),
/// so a stopped lift is silent. Which lifts are near is looked at four times a second; nothing is allocated between.
/// docs/notes/world/ski-lifts.md.
/// </summary>
public partial class LiftSounds : Node3D
{
    private static AudioStreamWav? _drive, _gate;
    private static SfxBank? _sheaves, _doorsOpen, _doorsShut;

    /// <summary>The drive: a big electric motor and its gear, and the tyres that carry the carriers through the station.</summary>
    public static AudioStreamWav Drive => _drive ??= Dsp.Loop(4f, 33831, (rng, n) =>
    {
        var tyres = Dsp.BandPass(Dsp.Noise(rng, n), Dsp.Coef(120f), Dsp.Coef(600f));
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Dsp.Rate;
            // whole cycles over the loop's 4 s
            float hum = Mathf.Sin(Mathf.Tau * 50f * t) + 0.6f * Mathf.Sin(Mathf.Tau * 100f * t) + 0.25f * Mathf.Sin(Mathf.Tau * 150.25f * t);
            float gear = 0.12f * Mathf.Sin(Mathf.Tau * 412f * t + 0.6f * Mathf.Sin(Mathf.Tau * 6f * t));
            s[i] = hum * (0.9f + 0.1f * Mathf.Sin(Mathf.Tau * 0.75f * t)) + gear + tyres[i] * (0.7f + 0.3f * Mathf.Sin(Mathf.Tau * 2.5f * t));
        }
        return s;
    });

    /// <summary>A carrier's grip running over a pylon's row of sheaves: a run of dull knocks, and the steel ringing.</summary>
    public static SfxBank Sheaves => _sheaves ??= SfxBank.Build("lift sheaves", 5, 1.1f, 33832, (rng, n) =>
    {
        float ring = 310f + 60f * (float)rng.NextDouble(), gap = 0.085f + 0.02f * (float)rng.NextDouble();
        int wheels = 6 + rng.Next(3);
        var grit = Dsp.BandPass(Dsp.Noise(rng, n), Dsp.Coef(500f), Dsp.Coef(2600f));
        var s = new float[n];
        for (int w = 0; w < wheels; w++)
        {
            float at = 0.02f + w * gap * (1f + 0.08f * (float)rng.NextDouble()), hit = 0.7f + 0.3f * (float)rng.NextDouble();
            for (int i = (int)(at * Dsp.Rate); i < n; i++)
            {
                float t = i / (float)Dsp.Rate - at;
                float body = Mathf.Exp(-t * 38f), tail = Mathf.Exp(-t * 9f);
                if (tail < 0.002f) break;
                s[i] += hit * (body * Mathf.Sin(Mathf.Tau * 128f * t) + 0.55f * body * grit[i]
                    + 0.16f * tail * Mathf.Sin(Mathf.Tau * ring * t) + 0.09f * tail * Mathf.Sin(Mathf.Tau * ring * 2.71f * t));
            }
        }
        return s;
    });

    /// <summary>A cabin's two leaves running apart on their rail, and the stop.</summary>
    public static SfxBank DoorsOpen => _doorsOpen ??= SfxBank.Build("lift doors open", 3, 1.5f, 33833, (rng, n) => Doors(rng, n, 1.15f, 0.5f));

    /// <summary>The leaves meeting: a longer run and the clunk of the lock.</summary>
    public static SfxBank DoorsShut => _doorsShut ??= SfxBank.Build("lift doors shut", 3, 1.7f, 33834, (rng, n) => Doors(rng, n, 1.3f, 1f));

    private static float[] Doors(Random rng, int n, float run, float clunk)
    {
        var slide = Dsp.BandPass(Dsp.Noise(rng, n), Dsp.Coef(350f), Dsp.Coef(1800f));
        float knock = 95f + 25f * (float)rng.NextDouble();
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Dsp.Rate;
            if (t < run) s[i] = slide[i] * 0.5f * Mathf.Min(1f, t * 9f) * (0.7f + 0.3f * Mathf.Sin(Mathf.Tau * 13f * t));
            float after = t - run;
            if (after > 0) s[i] += clunk * Mathf.Exp(-after * 30f) * (Mathf.Sin(Mathf.Tau * knock * after) + 0.4f * slide[i]);
        }
        return s;
    }

    /// <summary>A pass gate that has read a pass: one short clean beep.</summary>
    public static AudioStreamWav GateBeep => _gate ??= Dsp.OneShot(0.22f, 33835, (_, n) =>
    {
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Dsp.Rate;
            s[i] = Mathf.Min(1f, t * 300f) * Mathf.Min(1f, Mathf.Max(0f, 0.16f - t) * 80f)
                * (Mathf.Sin(Mathf.Tau * 2093f * t) + 0.2f * Mathf.Sin(Mathf.Tau * 4186f * t));
        }
        return s;
    });

    // ---- the node ---------------------------------------------------------------------------------

    /// <summary>How far a drive is heard, and a cue, m; how many drives hum at once, how many cues.</summary>
    private const float DriveRange = 90f, CueRange = 160f;
    private const int Drives = 2, Voices = 5, MostLines = 6;

    private struct Heard
    {
        public RopewayLine Line;
        public LiftCue[] Cues;
        public long[] Done;
        public bool Fresh;
    }

    private readonly RopewayService _service;
    private readonly IWorldGround _ground;
    private readonly AudioStreamPlayer3D[] _hums = new AudioStreamPlayer3D[Drives];
    private readonly (RopewayLine? Line, bool Top)[] _humOf = new (RopewayLine?, bool)[Drives];
    private readonly Vector2[] _shown = new Vector2[Drives];
    private readonly AudioStreamPlayer3D[] _voices = new AudioStreamPlayer3D[Voices];
    private readonly Heard[] _heard = new Heard[MostLines];
    private readonly Random _rng = new(3383);
    private int _count, _voice;
    private double _sincePoll = 1;

    public LiftSounds(RopewayService service, IWorldGround ground)
    {
        Name = "LiftSounds";
        (_service, _ground) = (service, ground);
    }

    public LiftSounds() : this(null!, null!) { }

    public override void _Ready()
    {
        for (int i = 0; i < Drives; i++)
            AddChild(_hums[i] = new AudioStreamPlayer3D { Stream = Drive, UnitSize = 5f, MaxDistance = DriveRange, VolumeDb = -80f, Bus = SfxBus.Name });
        for (int i = 0; i < Voices; i++)
            AddChild(_voices[i] = new AudioStreamPlayer3D { UnitSize = 9f, MaxDistance = CueRange, Bus = SfxBus.Name });
    }

    public override void _Process(double delta)
    {
        if (_ground.Origin is not { } origin || GetViewport()?.GetCamera3D() is not { } camera) return;
        var ear = camera.GlobalPosition;
        _sincePoll += delta;
        if (_sincePoll >= 0.25)
        {
            _sincePoll = 0;
            Poll(origin, ear);
        }
        for (int i = 0; i < Drives; i++)
            Hum(i, _humOf[i].Line is { } line ? RopewayService.RateOf(line) : 0);
        for (int l = 0; l < _count; l++)
        {
            ref var h = ref _heard[l];
            double time = RopewayService.TimeOf(h.Line);
            for (int c = 0; c < h.Cues.Length; c++)
            {
                long done = LiftCues.Count(h.Line, h.Cues[c], time);
                bool now = !h.Fresh && done == h.Done[c] + 1;
                h.Done[c] = done;
                if (now) Play(h.Line, h.Cues[c], origin, ear, time);
            }
            h.Fresh = false;
        }
    }

    /// <summary>The lines with something to hear within reach, and the two nearest stations.</summary>
    private void Poll(WorldOrigin origin, Vector3 ear)
    {
        var (e, n) = origin.ToLv95(ear);
        int count = 0;
        double first = double.MaxValue, second = double.MaxValue;
        (RopewayLine? Line, bool Top) a = default, b = default;
        foreach (var line in _service.Near(e, n))
        {
            if (!Within(line, e, n, CueRange)) continue;
            foreach (bool top in (ReadOnlySpan<bool>)[false, true])
            {
                var (le, ln, alt, _, _) = line.At(top ? line.Length : 0);
                double d = (origin.ToWorld(le, ln, alt) - ear).Length();
                if (d > DriveRange) continue;
                if (d < first) (second, b, first, a) = (first, a, d, (line, top));
                else if (d < second) (second, b) = (d, (line, top));
            }
            if (count == MostLines) continue;
            // kept where it was heard already: its counts go on
            int at = -1;
            for (int i = count; i < _count; i++) if (ReferenceEquals(_heard[i].Line, line)) at = i;
            if (at >= 0) (_heard[count], _heard[at]) = (_heard[at], _heard[count]);
            else
            {
                if (_count > count && _count < MostLines) _heard[_count++] = _heard[count];
                var cues = LiftCues.Of(line);
                _heard[count] = new Heard { Line = line, Cues = cues, Done = new long[cues.Length], Fresh = true };
            }
            count++;
        }
        _count = count;
        // a station that keeps its place among the two keeps its player, so no hum jumps
        if (Same(_humOf[1], a) || Same(_humOf[0], b)) (a, b) = (b, a);
        Place(0, a, origin);
        Place(1, b, origin);
    }

    private static bool Same((RopewayLine? Line, bool Top) x, (RopewayLine? Line, bool Top) y) =>
        x.Line != null && ReferenceEquals(x.Line, y.Line) && x.Top == y.Top;

    private void Place(int i, (RopewayLine? Line, bool Top) at, WorldOrigin origin)
    {
        _humOf[i] = at;
        if (at.Line is not { } line) return;
        var (e, n, alt, _, _) = line.At(at.Top ? line.Length : 0);
        _hums[i].GlobalPosition = origin.ToWorld(e, n, alt);
    }

    private void Hum(int i, float rate)
    {
        var p = _hums[i];
        if (rate < 0.02f)
        {
            if (p.Playing) p.Stop();
            _shown[i] = Vector2.Zero;
            return;
        }
        if (!p.Playing) p.Play();
        var want = new Vector2(Mathf.Sqrt(rate), 0.5f + 0.5f * rate);
        if (Mathf.Abs(want.X - _shown[i].X) < 0.01f && Mathf.Abs(want.Y - _shown[i].Y) < 0.01f) return;
        _shown[i] = want;
        p.VolumeDb = Mathf.LinearToDb(want.X) - 6f;
        p.PitchScale = want.Y;
    }

    private void Play(RopewayLine line, in LiftCue cue, WorldOrigin origin, Vector3 ear, double time)
    {
        var (e, n, alt, de, dn) = line.At(cue.S);
        // a cable car's track is the cabin's, whichever way it goes: the one that is there now
        bool side = line.Shuttle ? Math.Abs(RopewayMotion.Carrier(line, 1, time).S - cue.S) < Math.Abs(RopewayMotion.Carrier(line, 0, time).S - cue.S) : cue.OnSide;
        if (side) { e -= dn * line.Side; n += de * line.Side; }
        var at = origin.ToWorld(e, n, cue.Sound == LiftSound.Sheaves ? alt : alt - line.Hang / 2);
        if (at.DistanceSquaredTo(ear) > CueRange * CueRange) return;
        var voice = _voices[_voice];
        _voice = (_voice + 1) % Voices;
        if (cue.Sound == LiftSound.Bell)
        {
            voice.Stream = Adventure.Navigation.NavSounds.RopewayBell;
            voice.PitchScale = 1;
            voice.VolumeDb = -8;
        }
        else
        {
            var bank = cue.Sound switch { LiftSound.DoorsOpen => DoorsOpen, LiftSound.DoorsShut => DoorsShut, _ => Sheaves };
            var (stream, pitch, db) = bank.Pick(_rng);
            voice.Stream = stream;
            voice.PitchScale = pitch;
            voice.VolumeDb = db - 7;
        }
        voice.GlobalPosition = at;
        voice.Play();
    }

    /// <summary>Whether the line passes within <paramref name="reach"/> m, flat, or a little further.</summary>
    private static bool Within(RopewayLine line, double e, double n, double reach)
    {
        // at places half the reach apart: the nearest point is at most a quarter of it from one
        double step = reach / 2, least = reach * reach * (1 + 1 / 16.0);
        for (double s = 0; ; s += step)
        {
            var (le, ln, _, _, _) = line.At((float)Math.Min(s, line.Length));
            if (Core.GlobalPos.HorizontalDistanceSquared(le, ln, e, n) < least) return true;
            if (s >= line.Length) return false;
        }
    }
}
