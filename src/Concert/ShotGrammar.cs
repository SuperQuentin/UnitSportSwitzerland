// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, ShotGrammarTests).

using System;
using System.Collections.Generic;
using UnitSport.Audio.Cd;

namespace UnitSport.Concert;

/// <summary>How a cut is filmed (#2597), on top of what it frames (<see cref="ShotKind"/>): the camera operator's technique.</summary>
public enum Technique : byte
{
    LockedOn, Pan, Tilt, WhipPan, ZoomIn, ZoomOut, CrashZoom, DollyZoom, Truck, Tracking, Push, Pull, Boomerang, Parallax, Pedestal, Arc,
    Orbit, Reveal, Drop, HighAngle, LowAngle, GroundLevel, Overhead, OverShoulder, Profile, Silhouette, Dutch, Roll, Handheld, Wandering,
    CentralFraming, Gesture, FourthWall, FirstPerson, Aerial, Fpv, Wide, UltraWide, Tableau,
}

/// <summary>
/// What one camera can do beyond its kind: <see cref="Push"/> can come much nearer its subject (a track that runs towards them),
/// <see cref="Side"/> can film them from the side, <see cref="High"/> stands or climbs well above them, <see cref="Low"/> gets under
/// their eyes, <see cref="WideLens"/> takes in the whole stage.
/// </summary>
public readonly record struct RigTraits(RigKind Kind, bool Push, bool Side, bool High, bool Low, bool WideLens);

/// <summary>
/// What a technique adds to a shot at a moment of its cut: the camera goes round its subject by <see cref="Arc"/> (rad), along its own
/// right by <see cref="Slide"/> (m), nearer by <see cref="Push"/> (a share of the distance) and up by <see cref="Height"/> (m); the view
/// is scaled by <see cref="View"/>, the lens rolls by <see cref="Roll"/> (rad) and aims off the subject by (<see cref="AimX"/>,
/// <see cref="AimY"/>), in view heights. <see cref="Whip"/> and <see cref="Crash"/> let its pan or zoom be quick.
/// </summary>
public record struct TechniqueMove(float Arc, float Slide, float Push, float Height, float View, float Roll, float AimX, float AimY, bool Whip, bool Crash)
{
    public static readonly TechniqueMove None = new(0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, false, false);
}

/// <summary>
/// Which technique a cut is filmed with (#2597), pure and the same on every peer: a table says what rig can really do each one, on what
/// it may be used, in which mood and how long a cut it needs, and a hash of the cut picks among those. Two cuts running never share a
/// technique (they are drawn from two halves of the table, by the cut's parity); the wild ones only in a chorus of a wild song or a peak,
/// one cut in eight at most; a tender song is slow and steady.
/// </summary>
public static class ShotGrammar
{
    [Flags]
    private enum On { Tight = 1, Full = 2, Stage = 4, Two = 8, Lead = Tight | Full, Any = Tight | Full | Stage | Two }

    [Flags]
    private enum Mood { Still = 1, Lively = 2, Wild = 4 }

    private static int K(params RigKind[] kinds)
    {
        int m = 0;
        foreach (var k in kinds) m |= 1 << (int)k;
        return m;
    }

    private static readonly int Heads = K(RigKind.Fixed, RigKind.Rail, RigKind.Wire, RigKind.Jib, RigKind.Steadicam, RigKind.Drone);
    private static readonly int Movers = K(RigKind.Rail, RigKind.Wire, RigKind.Jib, RigKind.Steadicam, RigKind.Drone);
    private static readonly int Free = K(RigKind.Wire, RigKind.Steadicam, RigKind.Drone);
    private static readonly int Cranes = K(RigKind.Wire, RigKind.Jib, RigKind.Drone);
    private static readonly int Rolls = K(RigKind.Wire, RigKind.Jib, RigKind.Steadicam, RigKind.Drone);

    private readonly record struct Row(Technique T, int Kinds, On On, Mood Moods, float MinBeats, Func<RigTraits, bool>? Needs = null);

    private const Mood Calm = Mood.Still | Mood.Lively, All = Mood.Still | Mood.Lively | Mood.Wild;

    /// <summary>The first two rows fit every head in any mood, one in each half: there is always something to do.</summary>
    private static readonly Row[] Table =
    {
        new(Technique.LockedOn, Heads, On.Any, All, 0f),
        new(Technique.Pan, Heads, On.Any, All, 4f),
        new(Technique.Tilt, Heads, On.Any, Calm, 4f),
        new(Technique.WhipPan, K(RigKind.Fixed, RigKind.Rail, RigKind.Steadicam), On.Any, Mood.Wild, 4f),
        new(Technique.ZoomIn, Heads, On.Any, All, 8f),
        new(Technique.ZoomOut, Heads, On.Lead | On.Stage, All, 8f),
        new(Technique.CrashZoom, K(RigKind.Fixed, RigKind.Rail), On.Lead, Mood.Wild, 4f),
        new(Technique.DollyZoom, Movers, On.Lead, Mood.Wild, 8f, r => r.Push),
        new(Technique.Truck, K(RigKind.Rail, RigKind.Wire, RigKind.Steadicam, RigKind.Drone), On.Any, Calm, 8f),
        new(Technique.Tracking, K(RigKind.Rail, RigKind.Wire, RigKind.Steadicam, RigKind.Drone), On.Lead | On.Two, All, 8f),
        new(Technique.Push, Movers, On.Any, All, 8f, r => r.Push),
        new(Technique.Pull, Movers, On.Lead | On.Stage, All, 8f, r => r.Push),
        new(Technique.Boomerang, K(RigKind.Rail, RigKind.Wire, RigKind.Jib, RigKind.Steadicam), On.Lead, Mood.Lively | Mood.Wild, 8f, r => r.Push),
        new(Technique.Parallax, K(RigKind.Rail, RigKind.Wire, RigKind.Jib, RigKind.Steadicam), On.Lead | On.Two, Calm, 8f),
        new(Technique.Pedestal, Cranes, On.Any, Calm, 8f),
        new(Technique.Arc, Rolls, On.Lead | On.Two, All, 8f),
        new(Technique.Orbit, Free, On.Full | On.Stage, Mood.Lively | Mood.Wild, 8f),
        new(Technique.Reveal, Movers, On.Lead | On.Stage, Calm, 8f),
        new(Technique.Drop, Cranes, On.Full | On.Stage, Mood.Lively | Mood.Wild, 4f),
        new(Technique.HighAngle, Heads, On.Any, All, 4f, r => r.High),
        new(Technique.LowAngle, Heads, On.Lead, All, 4f, r => r.Low),
        new(Technique.GroundLevel, K(RigKind.Jib, RigKind.Steadicam), On.Full, Mood.Lively | Mood.Wild, 4f),
        new(Technique.Overhead, Cranes, On.Full | On.Stage, All, 4f, r => r.High),
        new(Technique.OverShoulder, K(RigKind.Steadicam), On.Full, All, 8f),
        new(Technique.Profile, Heads, On.Full, Calm, 4f, r => r.Side),
        new(Technique.Silhouette, K(RigKind.Steadicam, RigKind.Wire), On.Full, Calm, 4f),
        new(Technique.Dutch, Rolls, On.Lead, Mood.Wild, 4f),
        new(Technique.Roll, Rolls, On.Lead | On.Stage, Mood.Wild, 4f),
        new(Technique.Handheld, K(RigKind.Steadicam, RigKind.Head), On.Any, Mood.Lively | Mood.Wild, 2f),
        new(Technique.Wandering, K(RigKind.Steadicam, RigKind.Drone), On.Any, Calm, 8f),
        new(Technique.CentralFraming, Heads, On.Lead | On.Stage, All, 0f),
        new(Technique.Gesture, K(RigKind.Fixed, RigKind.Rail, RigKind.Jib, RigKind.Steadicam), On.Tight, All, 4f),
        new(Technique.FourthWall, K(RigKind.Steadicam), On.Tight | On.Full, All, 4f),
        new(Technique.FirstPerson, K(RigKind.Head), On.Any, All, 0f),
        new(Technique.Aerial, K(RigKind.Drone), On.Stage, All, 4f),
        new(Technique.Fpv, K(RigKind.Drone), On.Stage, Mood.Lively | Mood.Wild, 8f),
        new(Technique.Wide, Heads, On.Stage, All, 0f, r => r.WideLens),
        new(Technique.UltraWide, K(RigKind.Fixed, RigKind.Wire, RigKind.Drone), On.Stage, All, 4f, r => r.WideLens),
        new(Technique.Tableau, K(RigKind.Fixed), On.Stage, Calm, 8f, r => r.WideLens),
    };

    /// <summary>One cut in this many may be a wild one.</summary>
    public const int WildEvery = 8;

    /// <summary>Whether a technique is one of the loud ones, kept for a peak or a wild chorus.</summary>
    public static bool IsWild(Technique t) => t is Technique.Dutch or Technique.Roll or Technique.WhipPan or Technique.CrashZoom or Technique.DollyZoom;

    /// <summary>
    /// Whether a shot of the lead filmed this way is meant not to show their face from the front, or not to keep it in the middle: the
    /// frontal and framing rules of a face or a bust do not apply to it (<c>--concertstagecheck</c>).
    /// </summary>
    public static bool Exempt(Technique t) => t is Technique.Profile or Technique.OverShoulder or Technique.Silhouette or Technique.Orbit
        or Technique.Reveal or Technique.Overhead or Technique.FirstPerson or Technique.WhipPan or Technique.Fpv;

    /// <summary>Whether this camera can do this at all, whatever the moment.</summary>
    public static bool Can(Technique t, RigTraits rig)
    {
        foreach (var row in Table)
            if (row.T == t) return (row.Kinds & 1 << (int)rig.Kind) != 0 && (row.Needs == null || row.Needs(rig));
        return false;
    }

    public static bool Suits(Technique t, ShotKind shot)
    {
        foreach (var row in Table)
            if (row.T == t) return (row.On & Subject(shot)) != 0;
        return false;
    }

    private static On Subject(ShotKind kind) => kind switch
    {
        ShotKind.Face or ShotKind.Bust => On.Tight, ShotKind.Full => On.Full, ShotKind.Guest or ShotKind.TwoShot or ShotKind.Pair or ShotKind.PairClose => On.Two, _ => On.Stage,
    };

    private static bool Tender(SongFeel feel) => feel is SongFeel.Tender or SongFeel.Dreamy or SongFeel.Melancholic or SongFeel.Calm;

    private static Mood MoodOf(ShowSection section, SongFeel feel)
    {
        if (Tender(feel)) return Mood.Still;
        if (section == ShowSection.Peak || section == ShowSection.Chorus && feel is SongFeel.Euphoric or SongFeel.Intense) return Mood.Wild;
        return section is ShowSection.Calm or ShowSection.WalkIn or ShowSection.Blackout ? Mood.Still : Mood.Lively;
    }

    private static uint Hash(int cut, uint seed, int salt)
    {
        uint h = (uint)cut * 2246822519u ^ seed * 0x27D4EB2Fu ^ (uint)salt * 0x165667B1u;
        h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
        return h;
    }

    /// <summary>Whether <paramref name="cut"/> is one of the few that may be wild: one of every <see cref="WildEvery"/>, never two running.</summary>
    private static bool WildCut(int cut, uint seed)
    {
        int block = (int)MathF.Floor(cut / (float)WildEvery);
        return cut - block * WildEvery == 1 + (int)(Hash(block, seed, 7) % (WildEvery - 2));
    }

    private static bool Fits(int i, On on, Mood mood, RigTraits rig, float beats, bool wild)
    {
        var row = Table[i];
        if ((row.Kinds & 1 << (int)rig.Kind) == 0 || (row.On & on) == 0 || (row.Moods & mood) == 0 || beats < row.MinBeats) return false;
        if (row.Needs != null && !row.Needs(rig)) return false;
        return wild || !IsWild(row.T);
    }

    /// <summary>
    /// The technique of <paramref name="cut"/>, filmed by a camera of <paramref name="rig"/>'s traits framing <paramref name="shot"/>, for
    /// <paramref name="beats"/> beats. Deterministic in its arguments.
    /// </summary>
    public static Technique Pick(int cut, uint seed, ShowSection section, SongFeel feel, ShotKind shot, RigTraits rig, float beats)
    {
        if (rig.Kind == RigKind.Head) return (cut & 1) == 0 || Tender(feel) ? Technique.FirstPerson : Technique.Handheld;
        var on = Subject(shot);
        var mood = MoodOf(section, feel);
        bool wild = mood == Mood.Wild && WildCut(cut, seed);
        int half = cut & 1;
        int n = 0;
        for (int i = half; i < Table.Length; i += 2)
            if (Fits(i, on, mood, rig, beats, wild)) n++;
        if (n == 0) return Table[half].T;
        // a cut that may be wild is, when its camera can: they are the rare ones
        if (wild)
        {
            int w = 0;
            for (int i = half; i < Table.Length; i += 2)
                if (IsWild(Table[i].T) && Fits(i, on, mood, rig, beats, true)) w++;
            if (w > 0)
            {
                int j = (int)(Hash(cut, seed, 1) % (uint)w);
                for (int i = half; i < Table.Length; i += 2)
                    if (IsWild(Table[i].T) && Fits(i, on, mood, rig, beats, true) && j-- == 0) return Table[i].T;
            }
        }
        int k = (int)(Hash(cut, seed, 2) % (uint)n);
        for (int i = half; i < Table.Length; i += 2)
            if (Fits(i, on, mood, rig, beats, wild) && k-- == 0) return Table[i].T;
        return Table[half].T;
    }

    /// <summary>All the techniques the table holds, for the tests.</summary>
    public static IEnumerable<Technique> Techniques()
    {
        foreach (var row in Table) yield return row.T;
    }

    /// <summary>
    /// The technique at <paramref name="p"/> (0..1) through its cut, the way it goes by <paramref name="side"/> (-1 or 1), on a shot
    /// framing <paramref name="shot"/>: what it adds to the shot's own placing. <paramref name="t"/> is the show clock, for a hand's sway.
    /// </summary>
    public static TechniqueMove At(Technique technique, float p, float side, ShotKind shot, double t)
    {
        p = Math.Clamp(p, 0f, 1f);
        float s = p * p * (3f - 2f * p), sweep = s - 0.5f;
        if (side == 0f) side = 1f;
        bool tight = shot is ShotKind.Face or ShotKind.Bust, stage = shot == ShotKind.Default;
        float Wave(double rate, float ph = 0f) => MathF.Sin((float)(t % 3600.0 * rate) + ph);
        var m = TechniqueMove.None;
        switch (technique)
        {
            case Technique.Pan: m.AimX = side * sweep * (tight ? 0.2f : stage ? 0.45f : 0.3f); break;
            case Technique.Tilt: m.AimY = sweep * (tight ? 0.24f : stage ? 0.4f : 0.3f); break;
            // away for a twelfth of the cut and back: at an eighth, a long cut's singer was out of the frame for over half a second
            case Technique.WhipPan: m.AimX = p < 0.08f ? side * (stage ? 0.9f : 1.6f) : 0f; m.Whip = true; break;
            case Technique.ZoomIn: m.View = Lerp(1.1f, 0.75f, s); break;
            case Technique.ZoomOut: m.View = Lerp(0.85f, 1.3f, s); break;
            case Technique.CrashZoom: m.View = p < 0.3f ? 1.8f : 0.8f; m.Crash = true; break;
            // nearer or further with the framing held: the view stays, so only the perspective moves
            case Technique.DollyZoom: m.Push = 0.4f * sweep; break;
            case Technique.Truck: m.Slide = side * sweep * (stage ? 8f : 2.4f); break;
            case Technique.Tracking: m.Slide = side * sweep * 0.4f; break;
            case Technique.Push: m.Push = 0.3f * s; m.View = 1f - 0.22f * s; break;
            case Technique.Pull: m.Push = -0.3f * s; m.View = 1f + 0.25f * s; break;
            case Technique.Boomerang: { float b = MathF.Sin(MathF.PI * p); m.Push = 0.25f * b; m.View = 1f - 0.2f * b; break; }
            case Technique.Parallax: m.Slide = side * sweep * (tight ? 1.4f : 2.2f); break;
            case Technique.Pedestal: m.Height = sweep * (stage ? 6f : 1.6f); break;
            case Technique.Arc: m.Arc = side * sweep * (tight ? 0.45f : 0.9f); break;
            case Technique.Orbit: m.Arc = side * sweep * 3.2f; break;
            // up onto them from below; a face or a bust comes in from the side, or it would open on a headless body
            case Technique.Reveal:
            {
                float open = MathF.Max(0f, 1f - p * 2.5f);
                if (tight) m.AimX = side * 0.5f * open * open;
                else m.AimY = -1.1f * open * open;
                m.Height = -0.8f * open;
                break;
            }
            case Technique.Drop: { float fall = MathF.Max(0f, 1f - p * 2f); m.Height = (stage ? 8f : 3.5f) * fall * fall; break; }
            case Technique.HighAngle: m.Height = stage ? 5f : 2.2f; break;
            case Technique.LowAngle: m.Height = -1.1f; break;
            case Technique.GroundLevel: m.Height = -2.2f; m.View = 1.15f; break;
            case Technique.Overhead: m.Height = stage ? 14f : 6f; m.Push = 0.6f; break;
            case Technique.OverShoulder: m.Arc = side * (MathF.PI - 0.45f); m.View = 1.5f; m.AimX = -side * 0.18f; break;
            case Technique.Profile: m.Arc = side * MathF.PI / 2f; break;
            case Technique.Silhouette: m.Arc = side * MathF.PI * 0.94f; m.Height = -0.5f; break;
            case Technique.Dutch: m.Roll = side * 0.21f; break;
            case Technique.Roll: m.Roll = side * sweep * 0.55f; break;
            case Technique.Handheld: m.AimX = 0.025f * (Wave(5.3) + 0.6f * Wave(8.9, 1f)); m.AimY = 0.02f * (Wave(6.7, 2f) + 0.5f * Wave(11.3)); m.Roll = 0.012f * Wave(3.1); break;
            case Technique.Wandering: m.AimX = 0.12f * Wave(0.7); m.AimY = 0.08f * Wave(0.9, 1.7f); m.Slide = 0.6f * Wave(0.4, 0.5f); break;
            // a little looser and lower, to take in the hands: the head stays in
            case Technique.Gesture: m.View = 1.1f; m.AimY = -0.1f; break;
            case Technique.Aerial: m.Height = 10f; m.View = 1.2f; break;
            case Technique.Fpv: m.Slide = side * sweep * 24f; m.Push = 0.3f * s; m.Roll = side * 0.25f * MathF.Sin(MathF.PI * p); break;
            case Technique.Wide: m.View = 1.15f; break;
            case Technique.UltraWide: m.View = 1.7f; break;
        }
        return m;
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
}
