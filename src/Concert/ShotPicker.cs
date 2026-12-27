// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, SingAlongTests).

using System;
using UnitSport.Audio.Cd;

namespace UnitSport.Concert;

/// <summary>What a camera frames (#2501). <see cref="Default"/> is the rig's own framing; the rest are on the singer or a guest.</summary>
public enum ShotKind : byte { Default, Face, Bust, Full, Guest, TwoShot, Pair, PairClose }

/// <summary>A shot of the program: which camera, what it frames, and the side (-1..1) its slow move drifts to.</summary>
public readonly record struct Shot(int Cam, ShotKind Kind, float Side)
{
    /// <summary>Whether it is a close shot of the lead.</summary>
    public bool OnLead => Kind is ShotKind.Face or ShotKind.Bust or ShotKind.Full;

    /// <summary>How tall a view the shot keeps at its subject, m; 0 for the rig's own framing.</summary>
    public float View => Kind switch
    {
        ShotKind.Face => 0.55f, ShotKind.Bust => 1.25f, ShotKind.Full => 2.5f, ShotKind.Guest => 1.6f, ShotKind.TwoShot => 3.4f,
        ShotKind.Pair => DuetShots.WholeView, ShotKind.PairClose => DuetShots.CloseView, _ => 0f,
    };
}

/// <summary>What the director knows of the rigs: how many, which a person works, which are wides, how close each can frame the lead.</summary>
public sealed class ShotRigs
{
    public int Count;
    /// <summary>The smallest view, m, the camera can keep at the lead with its tightest lens; infinity when it cannot film them (a wide, the crowd).</summary>
    public float[] MinView = Array.Empty<float>();
    /// <summary>A crew member operates it: a person's camera is never taken over (#2501).</summary>
    public bool[] Operated = Array.Empty<bool>();
    /// <summary>A wide: it breathes in a calm verse, never at a chorus or a peak.</summary>
    public bool[] Wide = Array.Empty<bool>();
    /// <summary>The camera can film the lead's face from the front (within about 35 degrees of the way they face): a face or a bust is taken only with such a camera. Empty: all can.</summary>
    public bool[] Frontal = Array.Empty<bool>();
    /// <summary>The camera can film the lead's whole figure from within about 70 degrees of the way they face. Empty: all can.</summary>
    public bool[] FullOk = Array.Empty<bool>();
    /// <summary>The camera looks out at the crowd: the director takes it only on a crowd event. Empty: none does.</summary>
    public bool[] Crowd = Array.Empty<bool>();

    public bool AtCrowd(int i) => Crowd.Length != 0 && Crowd[i];
    /// <summary>
    /// How far off the lead's face, rad, each rig would see them through the cut being picked, by their plan (<see cref="Sees"/>): three a rig, for a
    /// face, a bust and a full figure; infinity when it cannot take that framing from there (too far for its lens, no room for its operator). Empty: all can.
    /// </summary>
    public float[] Off = Array.Empty<float>();

    /// <summary>The furthest off the face a face or a bust is taken from, and a full figure, rad.</summary>
    public const float CloseOff = 40f * MathF.PI / 180f, FullOff = 60f * MathF.PI / 180f;

    public float OffOf(int i, ShotKind kind) => Off.Length == 0 ? 0f : Off[i * 3 + (int)kind - (int)ShotKind.Face];

    /// <summary>Whether rig <paramref name="i"/> will see the lead's face in a shot of them through this cut.</summary>
    public bool Sees(int i, ShotKind kind) => OffOf(i, kind) <= (kind == ShotKind.Full ? FullOff : CloseOff);

    public bool CanFace(int i) => Frontal.Length == 0 || Frontal[i];
    public bool CanFull(int i) => FullOk.Length == 0 || FullOk[i];
}

/// <summary>
/// The auto-director's choice of shot (#2501), pure and the same on every peer: a function of the cut's number, the show's seed and what the
/// song is doing there. While the lead sings (<see cref="IsSingerLed"/>) nearly every cut is on them, closer when the mood is tender and
/// wider when it is wild, each cut on the other half of the cameras from the one before (so a shot never follows itself), with a wide
/// now and then for air; a guest on the stage takes a share of the cuts that grows with the attention they have (never more than half).
/// A song with little or no vocal, and the instrumental parts of one, go round the cameras on the show (<see cref="Legacy"/>). A camera
/// that looks out at the crowd is taken only when something happens there (<see cref="CrowdCut"/>). A camera somebody
/// operates keeps its cuts (<see cref="CrewCut"/>) and is never reframed.
/// </summary>
public static class ShotPicker
{
    /// <summary>A song needs at least this much sung to be led by its singer.</summary>
    public const float MinSongShare = 0.2f;
    /// <summary>...and a cut this much of it sung.</summary>
    public const float MinCutShare = 0.5f;
    /// <summary>The most of the cuts a guest takes, at full attention.</summary>
    public const float MaxGuestShare = 0.5f;
    /// <summary>One cut in this many is a wide for air while the lead sings.</summary>
    public const float WideShare = 0.12f;

    /// <summary>Whether a cut is led by the singer: the song is sung enough and the cut mostly sung.</summary>
    public static bool IsSingerLed(float songShare, float cutShare) => songShare >= MinSongShare && cutShare >= MinCutShare;

    /// <summary>Bars a cut lasts: the old rota by section (calm 8, groove 4, chorus 2, peak 1), longer and steadier for a tender song, faster for an intense one when sung.</summary>
    public static int Bars(ShowSection s, SongFeel feel, bool singerLed)
    {
        int bars = s switch { ShowSection.Calm => 8, ShowSection.Groove => 4, ShowSection.Chorus => 2, ShowSection.Peak => 1, _ => 8 };
        if (!singerLed) return bars;
        // a close shot of a face wants a few seconds; calm and tender hold longest, a wild song cuts quickest
        return feel switch
        {
            SongFeel.Tender or SongFeel.Dreamy or SongFeel.Melancholic or SongFeel.Calm => s switch { ShowSection.Calm => 8, ShowSection.Groove => 4, ShowSection.Chorus => 4, _ => 2 },
            SongFeel.Euphoric or SongFeel.Intense => s switch { ShowSection.Calm => 4, ShowSection.Groove => 2, _ => 1 },
            _ => s switch { ShowSection.Calm => 4, ShowSection.Groove => 4, _ => 2 },
        };
    }

    private static uint Hash(int cut, uint seed, int salt)
    {
        uint h = (uint)cut * 2654435761u ^ seed * 0x9E3779B1u ^ (uint)salt * 0x85EBCA6Bu;
        h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
        return h;
    }

    private static float Frac(uint h) => (h & 0xFFFFFF) / 16777216f;

    /// <summary>The camera a crew member's cut goes to: <paramref name="pick"/> of the operated ones, or -1 when nobody operates any.</summary>
    private static int Operated(ShotRigs rigs, uint pick)
    {
        int n = 0;
        for (int i = 0; i < rigs.Count; i++) if (rigs.Operated[i]) n++;
        if (n == 0) return -1;
        int k = (int)(pick % (uint)n);
        for (int i = 0; i < rigs.Count; i++)
            if (rigs.Operated[i] && k-- == 0) return i;
        return -1;
    }

    /// <summary>Whether a cut is the crew's: every other cut in the old rota, one in four while the singer leads (the singer needs the screen).</summary>
    public static bool CrewCut(int cut, bool singerLed) => singerLed ? (cut & 3) == 0 : (cut & 1) == 0;

    /// <summary>
    /// The rota of the cuts the singer does not lead (#885): a hashed camera of the cut among those on the show (never one looking
    /// out at the crowd, #3058), from the other half of them than the cut before (so a shot never follows itself), the wides kept
    /// out of a chorus and a peak, every other cut on a camera somebody operates.
    /// </summary>
    public static int Legacy(int cut, uint seed, ShowSection section, ShotRigs rigs)
    {
        if ((cut & 1) == 0 && Operated(rigs, Hash(cut, seed, 10)) is >= 0 and var op) return op;
        bool noWide = section is ShowSection.Chorus or ShowSection.Peak;
        uint pick = Hash(cut, seed, 11);
        // nothing on this half: the other one, then a wide after all
        for (int pass = 0; pass < 3; pass++)
        {
            int n = 0;
            for (int i = 0; i < rigs.Count; i++) if (OnShow(rigs, i, cut & 1, pass, noWide)) n++;
            if (n == 0) continue;
            int k = (int)(pick % (uint)n);
            for (int i = 0; i < rigs.Count; i++)
                if (OnShow(rigs, i, cut & 1, pass, noWide) && k-- == 0) return i;
        }
        return 0;
    }

    private static bool OnShow(ShotRigs rigs, int i, int parity, int pass, bool noWide) =>
        !rigs.AtCrowd(i) && (pass > 0 || (i & 1) == parity) && (pass > 1 || !noWide || !rigs.Wide[i]);

    /// <summary>A crowd camera is on for this many bars at the most.</summary>
    public const int CrowdBars = 2;

    /// <summary>
    /// Which of the cuts with a crowd event a crowd camera takes: those whose hash is under both neighbours', so one in three,
    /// and never two cuts running.
    /// </summary>
    public static bool CrowdCut(int cut, uint seed) => Hash(cut, seed, 12) < Hash(cut - 1, seed, 12) && Hash(cut, seed, 12) < Hash(cut + 1, seed, 12);

    /// <summary>Whether a drop at beat <paramref name="drop"/> lands in the cut over <paramref name="from"/>..<paramref name="to"/>, a beat early counted with it, its last beat left to the next.</summary>
    public static bool DropLands(double drop, double from, double to) => drop >= from - 1.0 && drop < to - 1.0;

    /// <summary>Whether the lead is playing to the crowd there (not to a lens).</summary>
    public static bool PlaysToCrowd(in StageState s) =>
        s.Move is StageMove.MicToCrowd or StageMove.LeanToCrowd or StageMove.CrouchToCrowd && s.ToCamera <= 0.5f;

    /// <summary>
    /// The shot of <paramref name="cut"/>. <paramref name="guest"/> is a guest's attention 0..1 (0 none). Deterministic in its arguments.
    /// <paramref name="crowdEvent"/>: something happens in the crowd during this cut, so a camera looking there may take it.
    /// </summary>
    public static Shot Pick(int cut, uint seed, ShowSection section, bool singerLed, SongFeel feel, float guest, ShotRigs rigs, bool crowdEvent = false)
    {
        bool toCrowd = crowdEvent && CrowdCut(cut, seed);
        if (!singerLed)
        {
            bool crew = (cut & 1) == 0 && Operated(rigs, Hash(cut, seed, 10)) >= 0;
            if (toCrowd && !crew && CrowdCam(rigs, Hash(cut, seed, 13)) is >= 0 and var out0) return new Shot(out0, ShotKind.Default, 0f);
            return new Shot(Legacy(cut, seed, section, rigs), ShotKind.Default, 0f);
        }
        if (CrewCut(cut, true) && Operated(rigs, Hash(cut, seed, 1)) is >= 0 and var op) return new Shot(op, ShotKind.Default, 0f);

        float side = Frac(Hash(cut, seed, 2)) < 0.5f ? -1f : 1f;
        int parity = cut & 1;
        guest = Math.Clamp(guest, 0f, 1f);
        // a guest on the stage takes a share of the cuts, growing with their attention
        if (guest > 0.05f && Frac(Hash(cut, seed, 3)) < MaxGuestShare * guest)
        {
            var kind = Frac(Hash(cut, seed, 4)) < 0.5f ? ShotKind.Guest : ShotKind.TwoShot;
            int cam = Cam(rigs, parity, Hash(cut, seed, 5), kind == ShotKind.Guest ? 1.6f : 3.4f, wide: false, front: true, full: false, ShotKind.Default);
            if (cam >= 0) return new Shot(cam, kind, side);
        }
        if (toCrowd && CrowdCam(rigs, Hash(cut, seed, 13)) is >= 0 and var out1) return new Shot(out1, ShotKind.Default, side);
        // a wide now and then for air: the band, the lights
        if (Frac(Hash(cut, seed, 6)) < WideShare)
        {
            int cam = Cam(rigs, parity, Hash(cut, seed, 7), 0f, wide: true, front: false, full: false, ShotKind.Default);
            if (cam >= 0) return new Shot(cam, ShotKind.Default, side);
        }
        // the singer: the closeness by the mood, then a camera that can take that from the front; none: a looser shot, never a side-on face
        float r = Frac(Hash(cut, seed, 9));
        var (face, bust) = feel switch
        {
            SongFeel.Tender or SongFeel.Dreamy or SongFeel.Melancholic or SongFeel.Calm => (0.45f, 0.85f),
            SongFeel.Euphoric or SongFeel.Intense => (0.25f, 0.6f),
            _ => (0.3f, 0.7f),
        };
        var k = r < face ? ShotKind.Face : r < bust ? ShotKind.Bust : ShotKind.Full;
        for (; ; k++)
        {
            var shot = new Shot(0, k, side);
            int c = Cam(rigs, parity, Hash(cut, seed, 8), shot.View, wide: false, front: k != ShotKind.Full, full: k == ShotKind.Full, k);
            if (c >= 0) return shot with { Cam = c };
            if (k == ShotKind.Full) break;
        }
        // no camera can see the face as it should: the one that sees it best, a full figure from no further round than a profile; else a wide for
        // this cut (never a close shot of the back of a head)
        int best = -1;
        for (int i = 0; i < rigs.Count; i++)
            if (!rigs.Operated[i] && rigs.MinView[i] < float.PositiveInfinity && rigs.OffOf(i, ShotKind.Full) <= LastOff
                && (best < 0 || rigs.OffOf(i, ShotKind.Full) < rigs.OffOf(best, ShotKind.Full))) best = i;
        if (best >= 0) return new Shot(best, ShotKind.Full, side);
        int air = Cam(rigs, parity, Hash(cut, seed, 7), 0f, wide: true, front: false, full: false, ShotKind.Default);
        return new Shot(air >= 0 ? air : Legacy(cut, seed, section, rigs), ShotKind.Default, side);
    }

    /// <summary>One of the free cameras that look out at the crowd; -1 when there is none.</summary>
    private static int CrowdCam(ShotRigs rigs, uint pick)
    {
        int n = 0;
        for (int i = 0; i < rigs.Count; i++) if (rigs.AtCrowd(i) && !rigs.Operated[i]) n++;
        if (n == 0) return -1;
        int k = (int)(pick % (uint)n);
        for (int i = 0; i < rigs.Count; i++)
            if (rigs.AtCrowd(i) && !rigs.Operated[i] && k-- == 0) return i;
        return -1;
    }

    /// <summary>The furthest off the face a full figure is still taken from when no rig does better, rad.</summary>
    private const float LastOff = 70f * MathF.PI / 180f;

    /// <summary>
    /// A camera on the half of the rigs <paramref name="parity"/> (so the cut after is on the other half), one that is not operated, that
    /// can frame the lead within <paramref name="view"/> metres (or, for <paramref name="wide"/>, a wide); -1 when there is none.
    /// </summary>
    private static int Cam(ShotRigs rigs, int parity, uint pick, float view, bool wide, bool front, bool full, ShotKind kind)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            int n = 0;
            for (int i = 0; i < rigs.Count; i++) if (Fits(rigs, i, parity, pass, view, wide, front, full, kind)) n++;
            if (n == 0) continue;
            int k = (int)(pick % (uint)n);
            for (int i = 0; i < rigs.Count; i++)
                if (Fits(rigs, i, parity, pass, view, wide, front, full, kind) && k-- == 0) return i;
        }
        return -1;
    }

    private static bool Fits(ShotRigs rigs, int i, int parity, int pass, float view, bool wide, bool front, bool full, ShotKind kind) =>
        !rigs.Operated[i] && (pass == 1 || (i & 1) == parity) && (wide ? rigs.Wide[i] : rigs.MinView[i] <= view && (!front || rigs.CanFace(i)) && (!full || rigs.CanFull(i))
            && (kind == ShotKind.Default || rigs.Sees(i, kind)));
}
