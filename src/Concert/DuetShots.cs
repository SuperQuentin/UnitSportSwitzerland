// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, DuetShotsTests).

namespace UnitSport.Concert;

/// <summary>
/// The director's cuts while the lead dances a duet (#2888), pure and the same on every peer, from the cut's beats and the choreography
/// (<see cref="StageDuet"/>): on a drop's sequence always the two of them, one camera held through the turn and the jump and another for
/// the bounce; a cut that holds a glance from the waist up; else a mix of the two of them, the partner alone, the lead's own shots and a
/// wide. A two-shot is only taken by a rig that sees both level and clear (<c>whole</c>, <c>close</c>); a person's camera is never taken.
/// </summary>
public static class DuetShots
{
    /// <summary>
    /// How tall a view a two-shot keeps, m: over a drop's sequence (feet to raised hands at the top of the jump fill over three
    /// quarters of it), with both whole otherwise, and from the waist up.
    /// </summary>
    public const float DropView = 2.65f, WholeView = 2.25f, CloseView = 1.7f;
    /// <summary>The <see cref="Shot.Side"/> of a two-shot on a drop's sequence: the tighter lens.</summary>
    public const float OnDrop = 1f;
    /// <summary>The shares of the cuts with no drop and no glance: the two of them, the partner alone, the lead; the rest a wide.</summary>
    public const float WholeShare = 0.3f, PartnerShare = 0.2f, LeadShare = 0.4f;

    private static uint Hash(int a, uint seed, int salt)
    {
        uint h = (uint)a * 2654435761u ^ seed * 0x9E3779B1u ^ (uint)salt * 0x85EBCA6Bu;
        h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
        return h;
    }

    /// <summary>One of the rigs <paramref name="fit"/>, not operated, on the half <paramref name="parity"/> if it has any (0, 1; -1 either); -1 none.</summary>
    private static int One(ShotRigs rigs, bool[] fit, uint pick, int parity)
    {
        for (int pass = parity < 0 ? 1 : 0; pass < 2; pass++)
        {
            int n = 0;
            for (int i = 0; i < rigs.Count; i++) if (fit[i] && !rigs.Operated[i] && (pass == 1 || (i & 1) == parity)) n++;
            if (n == 0) continue;
            int k = (int)(pick % (uint)n);
            for (int i = 0; i < rigs.Count; i++)
                if (fit[i] && !rigs.Operated[i] && (pass == 1 || (i & 1) == parity) && k-- == 0) return i;
        }
        return -1;
    }

    /// <summary>
    /// The shot of the cut over the duet's beats <paramref name="from"/>..<paramref name="to"/>; null when it is the lead's, for
    /// <see cref="ShotPicker"/> to choose.
    /// </summary>
    public static Shot? Pick(int cut, uint seed, double from, double to, StageDuet duet, ShotRigs rigs, bool[] whole, bool[] close)
    {
        Shot? Wide(uint pick) => One(rigs, rigs.Wide, pick, cut & 1) is >= 0 and var w ? new Shot(w, ShotKind.Default, 0f) : null;
        Shot? Of(bool[] fit, ShotKind kind, uint pick, int parity) => One(rigs, fit, pick, parity) is >= 0 and var c ? new Shot(c, kind, 0f) : null;

        if (duet.DropOver(from, to) is >= 0 and var k)
        {
            // the drop's own camera, held whatever the cuts do until the jump is down; another for the bounce
            int take = from < duet.DropAt(k).At + 2 ? 0 : 1;
            return Of(whole, ShotKind.Pair, Hash(k, seed, 11 + take), -1) is { } drop ? drop with { Side = OnDrop } : Wide(Hash(k, seed, 13));
        }
        uint h = Hash(cut, seed, 14);
        if (StageDuet.GlanceIn(from, to))
            return Of(close, ShotKind.PairClose, h, cut & 1) ?? Of(whole, ShotKind.Pair, h, cut & 1) ?? Wide(h);
        float r = (Hash(cut, seed, 15) & 0xFFFFFF) / 16777216f;
        if (r < WholeShare) return Of(whole, ShotKind.Pair, h, cut & 1) ?? Wide(h);
        if (r < WholeShare + PartnerShare) return Of(close, ShotKind.Guest, h, cut & 1);
        return r < WholeShare + PartnerShare + LeadShare ? null : Wide(h);
    }
}
