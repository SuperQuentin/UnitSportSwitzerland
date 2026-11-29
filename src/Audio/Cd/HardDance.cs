using System;
using System.Globalization;

namespace UnitSport.Audio.Cd;

/// <summary>
/// Hard electronic (#2130: hardstyle now; hard techno, DnB later): told from what every v2+ analysis
/// already stores, so a CD burnt before it gets the verdict at load, with no re-analysis. Three tests:
/// <list type="bullet">
/// <item>the tempo, 143..165 BPM (or half of it, 71.5..82.5, where the grid locked on every other kick);</item>
/// <item>a loud, distorted kick on every beat: in the stretches where the bass is in (outside the builds),
/// nearly every beat has a strong low onset and the frame between two beats a weak one (four on the
/// floor, <see cref="Verdict.FourFloor"/>, <see cref="Verdict.Crest"/>); and the kick's distortion reaches
/// into the snare band (1.5..5 kHz) on every beat, odd and even alike, where a clean kick under a clap on
/// two and four leaves the odd beats silent there (<see cref="Verdict.Grit"/>, the weaker half over the
/// stronger, counted by beat parity so a wrong downbeat cannot fool it);</item>
/// <item>the break, build, drop shape: at least one drop.</item>
/// </list>
/// Known edge: fast DnB halved by the tempo pick, happy hardcore and hard techno at 150 can pass too;
/// all of them read as "hard" for now. Tuned on synthetic tracks (<c>--beatcheck</c>, <see cref="SelfCheck"/>).
/// </summary>
public static class HardDance
{
    public const float MinBpm = 143f, MaxBpm = 165f;
    private const float MinFourFloor = 0.8f, MinCrest = 1.8f, MinGrit = 0.45f, MinGritLevel = 0.2f;
    private const int MinBeats = 32;

    /// <summary>What the verdict was made of, for the logs and the check.</summary>
    public readonly record struct Verdict(bool Hard, float Tempo, float FourFloor, float Crest, float Grit, float GritLevel, int Beats, int Drops)
    {
        public override string ToString() => string.Create(CultureInfo.InvariantCulture,
            $"hard={Hard} tempo={Tempo:F0} fourfloor={FourFloor:F2} crest={Crest:F1} grit={Grit:F2}/{GritLevel:F2} beats={Beats} drops={Drops}");
    }

    /// <summary>Whether <paramref name="cd"/> is hard electronic; measured once per analysis block and kept.</summary>
    public static bool Is(CdInfo cd)
    {
        if (cd.Analysis is not { } a) return false;
        if (a.HardCache < 0) a.HardCache = Measure(cd).Hard ? 1 : 0;
        return a.HardCache == 1;
    }

    public static Verdict Measure(CdInfo cd)
    {
        if (cd.Analysis is not { } a || cd.Style == MusicStyle.RatDance || cd.Bpm <= 0f) return default;
        byte[] e = a.EnvBytes(), b = a.BandBytes();
        int n = Math.Min(e.Length / 2, b.Length / 4);
        float tempo = cd.Bpm is >= MinBpm / 2f and <= MaxBpm / 2f ? cd.Bpm * 2f : cd.Bpm;
        if (n == 0) return new Verdict(false, tempo, 0, 0, 0, 0, 0, a.Drops.Length);
        double per = 60.0 / cd.Bpm;
        int beats = 0, kicked = 0, evenN = 0, oddN = 0;
        double kOn = 0, kOff = 0, sEven = 0, sOdd = 0;
        for (int k = 0; ; k++)
        {
            double t = cd.BeatOffset + k * per;
            int i = (int)Math.Round(t * CdAnalysis.EnvRate), io = (int)Math.Round((t + per / 2) * CdAnalysis.EnvRate);
            if (io + 1 >= n) break;
            if (i < 1 || InBuild(a, t) || b[4 * i + 2] < 90) continue;   // the bass in: at least 0.35 of the track's
            int on = Peak(e, 2, 1, i, n), off = Peak(e, 2, 1, io, n), sn = Peak(b, 4, 0, i, n);
            beats++;
            if (on >= 100) kicked++;
            kOn += on;
            kOff += off;
            if ((k & 1) == 0) { sEven += sn; evenN++; } else { sOdd += sn; oddN++; }
        }
        if (beats == 0 || evenN == 0 || oddN == 0) return new Verdict(false, tempo, 0, 0, 0, 0, beats, a.Drops.Length);
        float fourFloor = kicked / (float)beats;
        float crest = (float)(kOn / beats / Math.Max(kOff / beats, 12.0));
        float se = (float)(sEven / evenN / 255.0), so = (float)(sOdd / oddN / 255.0);
        float lo = Math.Min(se, so), hi = Math.Max(se, so);
        float grit = hi > 1e-3f ? lo / hi : 0f;
        bool hard = tempo is >= MinBpm and <= MaxBpm && beats >= MinBeats && a.Drops.Length >= 1
            && fourFloor >= MinFourFloor && crest >= MinCrest && grit >= MinGrit && lo >= MinGritLevel;
        return new Verdict(hard, tempo, fourFloor, crest, grit, lo, beats, a.Drops.Length);
    }

    /// <summary>
    /// How far into the run-up to the next drop <paramref name="t"/> is, for the crowd's crouch: 0 outside
    /// one, rising to 1 at the drop over its last 8 bars (or the whole build when shorter). The analysis'
    /// build reaches back over every bar the bass was out, so a melodic break and its build are one run:
    /// the crowd sways through the first part and crouches into the drop.
    /// </summary>
    public static float Crouch(CdInfo cd, double t)
    {
        if (cd.Analysis is not { Drops: { Length: > 0 } drops } a || cd.Bpm <= 0f) return 0f;
        double eight = 8 * 4 * 60.0 / cd.Bpm;
        for (int i = 0; i < drops.Length; i++)
        {
            if (t >= drops[i]) continue;
            double b0 = i < a.BuildStarts.Length ? a.BuildStarts[i] : drops[i];
            if (t < b0) return 0f;
            double len = Math.Min(eight, drops[i] - b0);
            return len <= 0 ? 0f : (float)Math.Clamp(1.0 - (drops[i] - t) / len, 0.0, 1.0);
        }
        return 0f;
    }

    private static bool InBuild(CdAnalysis a, double t)
    {
        for (int i = 0; i < a.Drops.Length; i++)
            if (t < a.Drops[i]) return i < a.BuildStarts.Length && t >= a.BuildStarts[i];
        return false;
    }

    private static int Peak(byte[] x, int stride, int lane, int i, int n)
    {
        int m = 0;
        for (int j = Math.Max(0, i - 1); j <= Math.Min(n - 1, i + 1); j++) m = Math.Max(m, x[stride * j + lane]);
        return m;
    }

    // ---- synthetic tracks: the self-check and the crowd's probe ------------------------------------------

    public const int Rate = 22050;

    /// <summary>The shape of a synthetic track, in bars: drive, then a break and a build with the bass out, then the drop.</summary>
    public const int DriveBars = 12, BreakBars = 8, BuildBars = 8, DropBars = 16;

    /// <summary>
    /// A synthetic track at <paramref name="bpm"/>: <see cref="DriveBars"/> of kick, clap on two and four and
    /// off-beat hats, a melodic break (a pad, no bass), a build (a snare roll speeding up, a noise riser),
    /// the drop (all back). <paramref name="distorted"/>: a hardstyle kick (a pitch-swept sine through
    /// tanh, a noisy click) or a clean one; <paramref name="shaped"/> false leaves out the break and the build.
    /// </summary>
    public static float[] Synth(float bpm, bool distorted, bool shaped, uint seed, out float first, out float dropAt)
    {
        first = 0.1f;
        float per = 60f / bpm, bar = 4f * per;
        int bars = shaped ? DriveBars + BreakBars + BuildBars + DropBars : DriveBars + DropBars;
        float breakAt = shaped ? first + DriveBars * bar : float.MaxValue;
        float buildAt = shaped ? breakAt + BreakBars * bar : float.MaxValue;
        dropAt = shaped ? buildAt + BuildBars * bar : float.MaxValue;
        int total = (int)((first + (bars + 1) * bar) * Rate);
        var x = new float[total];
        uint s = seed * 2654435761u + 12345u;
        float Noise() { s ^= s << 13; s ^= s >> 17; s ^= s << 5; return (s & 0xFFFFFF) / (float)0x7FFFFF - 1f; }
        for (int i = 0; i < total; i++)
        {
            float t = i / (float)Rate;
            x[i] = 0.005f * Noise();
            if (t >= breakAt && t < buildAt)
                x[i] += 0.06f * (MathF.Sin(2f * MathF.PI * 220f * t) + MathF.Sin(2f * MathF.PI * 277f * t) + MathF.Sin(2f * MathF.PI * 330f * t));
            else if (t >= buildAt && t < dropAt)
            {
                float u = (t - buildAt) / (dropAt - buildAt);
                x[i] += 0.03f * (MathF.Sin(2f * MathF.PI * 330f * t) + MathF.Sin(2f * MathF.PI * 440f * t)) + 0.06f * u * Noise();
            }
        }
        void Burst(float t, float amp, float tau, bool treble)
        {
            int s0 = (int)(t * Rate);
            float prev = 0f;
            for (int k = 0; k < (int)(5f * tau * Rate) && s0 + k < total; k++)
            {
                float r = Noise();
                x[s0 + k] += amp * (treble ? r - prev : r) * MathF.Exp(-(k / (float)Rate) / tau);
                prev = r;
            }
        }
        int beat = 0;
        for (float t = first; t < total / (float)Rate - 0.5f; t += per, beat++)
        {
            bool quiet = t >= breakAt - 1e-3f && t < dropAt - 1e-3f;
            if (!quiet)
            {
                int s0 = (int)(t * Rate);
                double ph = 0;
                for (int k = 0; k < (int)(0.36f * per / 0.4f * Rate) && s0 + k < total; k++)
                {
                    float tt = k / (float)Rate;
                    if (distorted)
                    {
                        ph += 2 * Math.PI * (50f + 200f * MathF.Exp(-tt / 0.03f)) / Rate;
                        x[s0 + k] += 0.5f * MathF.Tanh(6f * (float)Math.Sin(ph)) * MathF.Exp(-tt / 0.16f);
                    }
                    else x[s0 + k] += 0.8f * MathF.Sin(2f * MathF.PI * 60f * tt) * MathF.Exp(-tt / 0.12f);
                }
                if (distorted) Burst(t, 0.25f, 0.006f, false);
                if (beat % 2 == 1) Burst(t, distorted ? 0.15f : 0.4f, 0.04f, false);   // the clap
                Burst(t + per / 2f, 0.12f, 0.012f, true);                                // the off-beat hat
            }
            else if (t >= buildAt - 1e-3f)
            {
                // the roll: quarters, eighths, then sixteenths, louder towards the drop
                float u = (t - buildAt) / (dropAt - buildAt);
                int hits = u < 0.5f ? 1 : u < 0.75f ? 2 : 4;
                for (int h = 0; h < hits; h++) Burst(t + h * per / hits, 0.15f + 0.25f * u, 0.03f, false);
            }
        }
        return x;
    }

    /// <summary>
    /// <c>--beatcheck</c> case 9: a synthetic hardstyle track is hard; a 126 BPM house track, a clean kick
    /// under claps at 150 and a hardstyle kick without a break or a drop are not. Its crouch ramps into the drop.
    /// </summary>
    public static bool SelfCheck()
    {
        bool ok = true;
        CdInfo? hardCd = null;
        float hardDrop = 0f;
        foreach (var (name, bpm, distorted, shaped, want) in new[]
                 {
                     ("hardstyle", 150f, true, true, true), ("house", 126f, false, true, false),
                     ("clean150", 150f, false, true, false), ("nodrop150", 150f, true, false, false),
                 })
        {
            float[] x = Synth(bpm, distorted, shaped, 9, out float first, out float dropAt);
            // the hardstyle track finds its own tempo; the others are read on their known grid, so the
            // kick and the shape are what is tested (the tempo pick halves a clean kick under claps)
            var (gotBpm, off, style, energy, an) = want ? BeatAnalyzer.AnalyseFull(x, Rate) : BeatAnalyzer.AnalyseFull(x, Rate, bpm, first);
            if (!want) (gotBpm, off) = (bpm, first);   // the CD carries the grid its block was laid on
            var cd = new CdInfo(1, name, x.Length / (float)Rate, gotBpm, off, style, energy, Analysis: an);
            var v = Measure(cd);
            bool pass = v.Hard == want && Is(cd) == want && cd.Hard == want;
            if (want) { hardCd = cd; hardDrop = dropAt; }
            Console.WriteLine($"[beatcheck] case9 {name} bpm={gotBpm.ToString("F1", CultureInfo.InvariantCulture)} {v} (want hard={want}) {(pass ? "ok" : "FAIL")}");
            ok &= pass;
        }
        if (hardCd != null)
        {
            float bar = 4f * 60f / hardCd.Bpm;
            float early = Crouch(hardCd, hardDrop - (BreakBars + BuildBars - 1) * bar), mid = Crouch(hardCd, hardDrop - 4 * bar),
                late = Crouch(hardCd, hardDrop - 0.5f * bar), after = Crouch(hardCd, hardDrop + bar);
            bool pass = early == 0f && mid is > 0.3f and < 0.7f && late > 0.9f && after == 0f;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[beatcheck] case9 crouch break={early:F2} build half={mid:F2} last beats={late:F2} after the drop={after:F2} {(pass ? "ok" : "FAIL")}"));
            ok &= pass;
        }
        return ok;
    }
}
