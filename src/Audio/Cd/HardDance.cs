using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace UnitSport.Audio.Cd;

/// <summary>
/// Hard electronic (#2130: hardstyle now; hard techno, DnB later): told from what every v2+ analysis
/// already stores, so a CD burnt before it gets the verdict at load, with no re-analysis. Judged per
/// section, since rap and hardstyle hybrids drop into a hardstyle kick and fall back into half-time rap:
/// the intro (to the first build) and each drop (to the next build, or the track's end) on its own.
/// <list type="bullet">
/// <item>the tempo, 143..165 BPM (or half of it, 71.5..82.5, where the grid locked on every other kick:
/// the kicks are then walked at the doubled tempo, <see cref="Tempo"/>);</item>
/// <item>a loud, distorted kick on every beat: in the section's stretches where the bass is in (outside the
/// builds), nearly every beat has a strong low onset and the frame between two beats a weak one (four on the
/// floor, <see cref="Section.FourFloor"/>, <see cref="Section.Crest"/>); and the kick's distortion reaches
/// into the snare band (1.5..5 kHz) on every beat, odd and even alike, where a clean kick under a clap on
/// two and four leaves the odd beats silent there (<see cref="Section.Grit"/>, the weaker half over the
/// stronger, counted by the parity of the real tempo's beats so a wrong downbeat cannot fool it);
/// at least <see cref="MinBeats"/> such beats;</item>
/// <item>the break, build, drop shape: the song is hard when at least one drop's section is.</item>
/// </list>
/// In a hard song the crowd's hard moves play only where <see cref="At"/> says so: a hard drop's section and
/// the break and build into it, and the intro when it is hard itself. Derived per peer from the same stored
/// block, so nothing about it goes over the network.
/// Known edge: fast DnB halved by the tempo pick, happy hardcore and hard techno at 150 can pass too;
/// all of them read as "hard" for now. Tuned on synthetic tracks (<c>--beatcheck</c>, <see cref="SelfCheck"/>).
/// </summary>
public static class HardDance
{
    public const float MinBpm = 143f, MaxBpm = 180f;
    private const float MinFourFloor = 0.8f, MinCrest = 1.5f, MinGrit = 0.45f, MinGritLevel = 0.2f;

    /// <summary>A section's beats with the bass in, at the real tempo, below which it is never hard.</summary>
    public const int MinBeats = 16;

    /// <summary>Sections the cache holds: the intro and 62 drops (a later drop is never hard).</summary>
    private const int MaxSections = 63;

    /// <summary>One section's measure: the intro (to the first build) or a drop (to the next build or the end).</summary>
    public readonly record struct Section(float Start, float End, bool Hard, float FourFloor, float Crest, float Grit, float GritLevel, int Beats)
    {
        public override string ToString() => string.Create(CultureInfo.InvariantCulture,
            $"{Start:F1}-{End:F1}s hard={Hard} fourfloor={FourFloor:F2} crest={Crest:F2} grit={Grit:F2}/{GritLevel:F2} beats={Beats}");
    }

    /// <summary>What the verdict was made of, for the logs and the check: <see cref="Sections"/>[0] the intro, [i + 1] drop i.</summary>
    public readonly record struct Verdict(bool Hard, float Tempo, int Drops, Section[]? Sections)
    {
        public override string ToString()
        {
            var sb = new StringBuilder(string.Create(CultureInfo.InvariantCulture, $"hard={Hard} tempo={Tempo:F0} drops={Drops}"));
            if (Sections != null)
                for (int i = 0; i < Sections.Length; i++) sb.Append(i == 0 ? " intro[" : $" drop{i}[").Append(Sections[i]).Append(']');
            return sb.ToString();
        }

        /// <summary>The sections' verdicts as the cache keeps them: bit 0 the intro, bit i + 1 drop i.</summary>
        public long Mask
        {
            get
            {
                long m = 0;
                if (Sections != null)
                    for (int i = 0; i < Sections.Length && i < MaxSections; i++) if (Sections[i].Hard) m |= 1L << i;
                return m;
            }
        }
    }

    /// <summary>The tempo the kicks are walked at: the CD's, doubled where the grid took every other kick.</summary>
    public static float Tempo(CdInfo cd) => cd.Bpm is >= MinBpm / 2f and <= MaxBpm / 2f ? cd.Bpm * 2f : cd.Bpm;

    /// <summary>Whether <paramref name="cd"/> is hard electronic (at least one hard drop); measured once per analysis block and kept.</summary>
    public static bool Is(CdInfo cd) => Mask(cd) >> 1 != 0;

    /// <summary>
    /// Whether the hard moves play <paramref name="t"/> s into <paramref name="cd"/>: in a hard drop's section and
    /// in the break and build into it (from its build's start), in the intro when it is hard itself; never in a
    /// song that is not hard. No allocation: the per-section verdict is kept with the block.
    /// </summary>
    public static bool At(CdInfo cd, double t)
    {
        long m = Mask(cd);
        if (m >> 1 == 0) return false;
        var a = cd.Analysis!;
        int s = 0;
        for (int i = 0; i < a.Drops.Length; i++)
        {
            if (t >= a.Drops[i]) { s = i + 1; continue; }
            if (t >= BuildStart(a, i)) s = i + 1;
            break;
        }
        return s < MaxSections && (m >> s & 1) != 0;
    }

    /// <summary>The kept per-section verdict (<see cref="CdAnalysis.HardCache"/>), measured on first use.</summary>
    private static long Mask(CdInfo cd)
    {
        if (cd.Analysis is not { } a) return 0;
        if (a.HardCache < 0) a.HardCache = Measure(cd).Mask;
        return a.HardCache;
    }

    public static Verdict Measure(CdInfo cd)
    {
        if (cd.Analysis is not { } a || cd.Style == MusicStyle.RatDance || cd.Bpm <= 0f) return default;
        byte[] e = a.EnvBytes(), b = a.BandBytes();
        int n = Math.Min(e.Length / 2, b.Length / 4);
        float tempo = Tempo(cd);
        var drops = a.Drops;
        if (n == 0) return new Verdict(false, tempo, drops.Length, Array.Empty<Section>());
        bool tempoOk = tempo is >= MinBpm and <= MaxBpm;
        // the kick grid at the real tempo: on a half-time grid the beat between two of its own is a kick, not the off-beat
        double per = 60.0 / tempo, end = n / (double)CdAnalysis.EnvRate;
        int count = Math.Min(drops.Length, MaxSections - 1);
        var sections = new Section[count + 1];
        sections[0] = Judge(a, e, b, n, cd.BeatOffset, per, 0.0, drops.Length > 0 ? BuildStart(a, 0) : end, tempoOk);
        bool hard = false;
        for (int i = 0; i < count; i++)
        {
            sections[i + 1] = Judge(a, e, b, n, cd.BeatOffset, per, drops[i], i + 1 < drops.Length ? BuildStart(a, i + 1) : end, tempoOk);
            hard |= sections[i + 1].Hard;
        }
        // a hard intro alone makes no hard song: a drop does
        if (!hard) sections[0] = sections[0] with { Hard = false };
        return new Verdict(hard, tempo, drops.Length, sections);
    }

    /// <summary>
    /// The whole song walked on a kick grid at <paramref name="tempo"/> (#2501): how much of it has a kick on every beat and how
    /// far the kicks stand out from between them. For judging a grid's octave (<c>--cdtable</c>), not part of the verdict.
    /// </summary>
    public static Section Walk(CdInfo cd, float tempo)
    {
        if (cd.Analysis is not { } a) return default;
        byte[] e = a.EnvBytes(), b = a.BandBytes();
        int n = Math.Min(e.Length / 2, b.Length / 4);
        return n == 0 ? default : Judge(a, e, b, n, cd.BeatOffset, 60.0 / tempo, 0.0, n / (double)CdAnalysis.EnvRate, true);
    }

    /// <summary>One section, <paramref name="t0"/>..<paramref name="t1"/> s, walked on the kick grid <paramref name="per"/>.</summary>
    private static Section Judge(CdAnalysis a, byte[] e, byte[] b, int n, double offset, double per, double t0, double t1, bool tempoOk)
    {
        int beats = 0, kicked = 0, evenN = 0, oddN = 0;
        double kOn = 0, kOff = 0, sEven = 0, sOdd = 0;
        int reach = (int)Math.Round(2 * per * CdAnalysis.EnvRate);
        // k counts the real tempo's beats from the grid's first, so its parity tells beats 1 and 3 from 2 and 4
        for (long k = Math.Max(0L, (long)Math.Ceiling((t0 - offset) / per)); ; k++)
        {
            double t = offset + k * per;
            if (t >= t1) break;
            int i = (int)Math.Round(t * CdAnalysis.EnvRate), io = (int)Math.Round((t + per / 2) * CdAnalysis.EnvRate);
            if (io + 1 >= n) break;
            // the bass in within two beats (at least 0.35 of the track's): a break is out, a half-time kick's gaps are not
            if (i < 1 || InBuild(a, t) || Peak(b, 4, 2, i, n, reach) < 90) continue;
            int on = Peak(e, 2, 1, i, n), off = Peak(e, 2, 1, io, n), sn = Peak(b, 4, 0, i, n);
            beats++;
            if (on >= 100) kicked++;
            kOn += on;
            kOff += off;
            if ((k & 1) == 0) { sEven += sn; evenN++; } else { sOdd += sn; oddN++; }
        }
        if (beats == 0) return new Section((float)t0, (float)t1, false, 0, 0, 0, 0, 0);
        float fourFloor = kicked / (float)beats;
        float crest = (float)(kOn / beats / Math.Max(kOff / beats, 12.0));
        float se = evenN == 0 ? 0f : (float)(sEven / evenN / 255.0), so = oddN == 0 ? 0f : (float)(sOdd / oddN / 255.0);
        float lo = Math.Min(se, so), hi = Math.Max(se, so);
        float grit = hi > 1e-3f ? lo / hi : 0f;
        bool hard = tempoOk && beats >= MinBeats && fourFloor >= MinFourFloor && crest >= MinCrest && grit >= MinGrit && lo >= MinGritLevel;
        return new Section((float)t0, (float)t1, hard, fourFloor, crest, grit, lo, beats);
    }

    /// <summary>Where the run-up to drop <paramref name="drop"/> starts: its build, or the drop itself without one.</summary>
    private static double BuildStart(CdAnalysis a, int drop) => drop < a.BuildStarts.Length ? a.BuildStarts[drop] : a.Drops[drop];

    /// <summary>
    /// How far into the run-up to the next drop <paramref name="t"/> is, for the crowd's crouch: 0 outside
    /// one, rising to 1 at the drop over its last 8 bars of the real tempo (or the whole build when shorter).
    /// The analysis' build reaches back over every bar the bass was out, so a melodic break and its build are
    /// one run: the crowd sways through the first part and crouches into the drop.
    /// </summary>
    public static float Crouch(CdInfo cd, double t)
    {
        if (cd.Analysis is not { Drops: { Length: > 0 } drops } a || cd.Bpm <= 0f) return 0f;
        double eight = 8 * 4 * 60.0 / Tempo(cd);
        for (int i = 0; i < drops.Length; i++)
        {
            if (t >= drops[i]) continue;
            double b0 = BuildStart(a, i);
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

    private static int Peak(byte[] x, int stride, int lane, int i, int n, int reach = 1)
    {
        int m = 0;
        for (int j = Math.Max(0, i - reach); j <= Math.Min(n - 1, i + reach); j++) m = Math.Max(m, x[stride * j + lane]);
        return m;
    }

    // ---- synthetic tracks: the self-check and the crowd's probe ------------------------------------------

    public const int Rate = 22050;

    /// <summary>The shape of a synthetic track, in bars: drive, then a break and a build with the bass out, then the drop.</summary>
    public const int DriveBars = 12, BreakBars = 8, BuildBars = 8, DropBars = 16;

    /// <summary>
    /// A synthetic track's part: a kick on every beat, distorted (<see cref="Hard"/>: a pitch-swept sine through
    /// tanh, a noisy click) or clean, under a clap on two and four and off-beat hats; <see cref="HalfTime"/>
    /// rap (a clean kick with a long tail on one, a clap on three, the hats on); a <see cref="Break"/> (a pad,
    /// no bass); a <see cref="Build"/> (a snare roll speeding up, a noise riser, no bass). A part after a build
    /// is a drop.
    /// </summary>
    public enum Part { Hard, Clean, HalfTime, Break, Build, Dnb }

    /// <summary>
    /// A synthetic track at <paramref name="bpm"/>: <see cref="DriveBars"/> of kick, a melodic break, a build,
    /// the drop (<see cref="DropBars"/>). <paramref name="distorted"/>: a hardstyle kick or a clean one;
    /// <paramref name="shaped"/> false leaves out the break and the build.
    /// </summary>
    public static float[] Synth(float bpm, bool distorted, bool shaped, uint seed, out float first, out float dropAt)
    {
        var k = distorted ? Part.Hard : Part.Clean;
        var x = Synth(bpm, shaped
            ? new[] { (k, DriveBars), (Part.Break, BreakBars), (Part.Build, BuildBars), (k, DropBars) }
            : new[] { (k, DriveBars), (k, DropBars) }, seed, out first, out var drops);
        dropAt = drops.Length > 0 ? drops[0] : float.MaxValue;
        return x;
    }

    /// <summary>A synthetic track at <paramref name="bpm"/> from its <paramref name="parts"/> (the last runs a bar on); <paramref name="drops"/> where each drop starts.</summary>
    public static float[] Synth(float bpm, (Part Kind, int Bars)[] parts, uint seed, out float first, out float[] drops)
    {
        first = 0.1f;
        float per = 60f / bpm, bar = 4f * per;
        var starts = new float[parts.Length];
        var dropList = new List<float>();
        int bars = 0;
        for (int p = 0; p < parts.Length; bars += parts[p].Bars, p++)
        {
            starts[p] = first + bars * bar;
            if (p > 0 && parts[p - 1].Kind == Part.Build && parts[p].Kind is not (Part.Break or Part.Build)) dropList.Add(starts[p]);
        }
        drops = dropList.ToArray();
        int PartAt(float t, float early)
        {
            int p = 0;
            while (p + 1 < parts.Length && t >= starts[p + 1] - early) p++;
            return p;
        }
        int total = (int)((first + (bars + 1) * bar) * Rate);
        var x = new float[total];
        uint s = seed * 2654435761u + 12345u;
        float Noise() { s ^= s << 13; s ^= s >> 17; s ^= s << 5; return (s & 0xFFFFFF) / (float)0x7FFFFF - 1f; }
        for (int i = 0; i < total; i++)
        {
            float t = i / (float)Rate;
            x[i] = 0.005f * Noise();
            int p = PartAt(t, 0f);
            if (parts[p].Kind == Part.Break)
                x[i] += 0.06f * (MathF.Sin(2f * MathF.PI * 220f * t) + MathF.Sin(2f * MathF.PI * 277f * t) + MathF.Sin(2f * MathF.PI * 330f * t));
            else if (parts[p].Kind == Part.Build)
            {
                float u = (t - starts[p]) / (parts[p].Bars * bar);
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
        void Kick(float t, bool distorted, float longer)
        {
            int s0 = (int)(t * Rate);
            double ph = 0;
            for (int k = 0; k < (int)(longer * 0.36f * per / 0.4f * Rate) && s0 + k < total; k++)
            {
                float tt = k / (float)Rate;
                if (distorted)
                {
                    ph += 2 * Math.PI * (50f + 200f * MathF.Exp(-tt / 0.03f)) / Rate;
                    x[s0 + k] += 0.5f * MathF.Tanh(6f * (float)Math.Sin(ph)) * MathF.Exp(-tt / 0.16f);
                }
                else x[s0 + k] += 0.8f * MathF.Sin(2f * MathF.PI * 60f * tt) * MathF.Exp(-tt / (0.12f * longer));
            }
        }
        int beat = 0;
        for (float t = first; t < total / (float)Rate - 0.5f; t += per, beat++)
        {
            int p = PartAt(t, 1e-3f);
            switch (parts[p].Kind)
            {
                case Part.Hard or Part.Clean:
                    bool distorted = parts[p].Kind == Part.Hard;
                    Kick(t, distorted, 1f);
                    if (distorted) Burst(t, 0.25f, 0.006f, false);
                    if (beat % 2 == 1) Burst(t, distorted ? 0.15f : 0.4f, 0.04f, false);   // the clap
                    Burst(t + per / 2f, 0.12f, 0.012f, true);                                // the off-beat hat
                    break;
                case Part.Dnb:
                    // two-step drum and bass at the real tempo: a kick on one and on the "and" of three, snares on two and four, hats on the eighths
                    int step = (int)MathF.Round((t - starts[p]) / per) % 4;
                    if (step == 0) Kick(t, false, 0.7f);
                    else if (step == 2) Kick(t + per / 2f, false, 0.7f);
                    else Burst(t, 0.4f, 0.02f, false);
                    Burst(t + per / 2f, 0.12f, 0.012f, true);
                    break;
                case Part.HalfTime:
                    int inPart = (int)MathF.Round((t - starts[p]) / per) % 4;
                    if (inPart == 0) Kick(t, false, 2f);                  // the kick and its tail on one
                    else if (inPart == 2) Burst(t, 0.4f, 0.04f, false);   // the clap on three
                    Burst(t + per / 2f, 0.12f, 0.012f, true);
                    break;
                case Part.Build:
                {
                    // the roll: quarters, eighths, then sixteenths, louder towards the drop
                    float u = (t - starts[p]) / (parts[p].Bars * bar);
                    int hits = u < 0.5f ? 1 : u < 0.75f ? 2 : 4;
                    for (int h = 0; h < hits; h++) Burst(t + h * per / hits, 0.15f + 0.25f * u, 0.03f, false);
                    break;
                }
            }
        }
        return x;
    }

    /// <summary>
    /// The rap and hardstyle hybrid of the self-check and the crowd's probe, at 160: a half-time intro, a build
    /// into a hardstyle drop, a build into a half-time drop; analysed on the half-time grid (80) the way a real
    /// one was burnt.
    /// </summary>
    public static readonly (Part Kind, int Bars)[] Hybrid =
    {
        (Part.HalfTime, 8), (Part.Break, 4), (Part.Build, 4), (Part.Hard, 16), (Part.Break, 4), (Part.Build, 4), (Part.HalfTime, 16),
    };

    public const float HybridBpm = 160f;

    /// <summary>
    /// <c>--beatcheck</c> case 9: a synthetic hardstyle track is hard; a 126 BPM house track, a clean kick
    /// under claps at 150 and a hardstyle kick without a break or a drop are not. Its crouch ramps into the drop.
    /// The rap and hardstyle hybrid on its half-time grid is hard in its hardstyle drop only, and the hard moves
    /// follow: on in that drop and the build into it, off in the intro, the half-time drop and its build.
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
            bool on = At(hardCd, 0.1 + 6 * bar) && At(hardCd, hardDrop - 4 * bar) && At(hardCd, hardDrop + 4 * bar);
            bool pass = early == 0f && mid is > 0.3f and < 0.7f && late > 0.9f && after == 0f && on;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[beatcheck] case9 crouch break={early:F2} build half={mid:F2} last beats={late:F2} after the drop={after:F2} hard moves in drive, build, drop={on} {(pass ? "ok" : "FAIL")}"));
            ok &= pass;
        }
        ok &= HybridCheck();
        ok &= HalfGridCheck();
        return ok;
    }

    /// <summary>The hybrid, analysed on its half-time grid as a CD (<see cref="Hybrid"/>), for the check and the probe.</summary>
    public static CdInfo HybridCd(int id, uint seed, out float[] drops)
    {
        float[] x = Synth(HybridBpm, Hybrid, seed, out float first, out drops);
        var (_, _, style, energy, an) = BeatAnalyzer.AnalyseFull(x, Rate, HybridBpm / 2f, first);
        return new CdInfo(id, "hybrid", x.Length / (float)Rate, HybridBpm / 2f, first, style, energy, Analysis: an);
    }

    private static bool HybridCheck()
    {
        var cd = HybridCd(1, 9, out float[] drops);
        var v = Measure(cd);
        var a = cd.Analysis;
        float bar = 4f * 60f / HybridBpm;
        bool found = a != null && a.Drops.Length == 2 && Math.Abs(a.Drops[0] - drops[0]) <= bar && Math.Abs(a.Drops[1] - drops[1]) <= bar;
        bool sections = v.Sections is { Length: 3 } s && !s[0].Hard && s[1].Hard && !s[2].Hard;
        bool moves = !At(cd, drops[0] - 12 * bar) && At(cd, drops[0] - 2 * bar) && At(cd, drops[0] + 8 * bar)
            && !At(cd, drops[1] - 2 * bar) && !At(cd, drops[1] + 8 * bar);
        bool pass = v.Hard && cd.Hard && found && sections && moves && Tempo(cd) == HybridBpm;
        string want = string.Join(",", Array.ConvertAll(drops, d => d.ToString("F2", CultureInfo.InvariantCulture)));
        Console.WriteLine($"[beatcheck] case9 hybrid bpm=80 (drops want {want}) {v} moves follow the sections={moves} (want hard, drop1 only) {(pass ? "ok" : "FAIL")}");
        return pass;
    }

    /// <summary>
    /// Grids at half the real tempo (#2501): a hardstyle at 170 analysed on an 85 grid (the library's own "i kissed a girl") is hard
    /// and walked at 170; a clean 85 bpm kick on the same grid, and a 174 two-step drum and bass on an 87 grid, are not: the
    /// kick walk at the doubled tempo is the test, the tempo window only lets it run.
    /// </summary>
    private static bool HalfGridCheck()
    {
        bool ok = true;
        foreach (var (name, real, grid, kind, want) in new[]
                 {
                     ("hardstyle170", 170f, 85f, Part.Hard, true), ("clean85", 85f, 85f, Part.Clean, false),
                     ("clean170", 170f, 85f, Part.Clean, false), ("dnb174", 174f, 87f, Part.Dnb, false),
                 })
        {
            float[] x = Synth(real, new[] { (kind, DriveBars), (Part.Break, BreakBars), (Part.Build, BuildBars), (kind, DropBars) }, 9, out float first, out _);
            var (_, _, style, energy, an) = BeatAnalyzer.AnalyseFull(x, Rate, grid, first);
            var cd = new CdInfo(1, name, x.Length / (float)Rate, grid, first, style, energy, Analysis: an);
            var v = Measure(cd);
            float tempo = Tempo(cd);
            bool pass = v.Hard == want && cd.Hard == want && (!want || tempo == grid * 2f);
            Console.WriteLine($"[beatcheck] case9 {name} on a {grid.ToString("F0", CultureInfo.InvariantCulture)} grid: {v} walked at {tempo.ToString("F0", CultureInfo.InvariantCulture)} (want hard={want}) {(pass ? "ok" : "FAIL")}");
            ok &= pass;
        }
        return ok;
    }
}
