using System;

namespace UnitSport.Avatar;

/// <summary>What a dancer does in one move slot (#728).</summary>
public enum DanceSlotKind : byte
{
    /// <summary>A move of the style's table, <see cref="DancePick.Index"/>.</summary>
    Table,
    /// <summary>Everyone near the music jumps on every beat together (#261).</summary>
    CrowdPogo,
    /// <summary>Everyone near the music winds up and jumps on beat four together (#261).</summary>
    CrowdJump,
    /// <summary>The first half of a break set: toprock, down to the floor, the six-step.</summary>
    BreakDown,
    /// <summary>The second half of a break set with a windmill, then the freeze and back up.</summary>
    BreakWindmill,
    /// <summary>The second half of a break set with a headspin, then the freeze and back up.</summary>
    BreakHeadspin,
}

/// <summary>
/// The music where one move slot starts (#728): the CD's section there, its number, and whether
/// that section still runs for two whole slots (a break set never straddles a section change).
/// Kinds as <c>Audio.Cd.SectionKind</c>: 0 calm, 1 groove, 2 peak, 3 chorus.
/// </summary>
/// <param name="Bpm">The tempo the dancers move at in this slot (#2501): the CD's, doubled where a hard drop's grid took every other kick; 0 unknown.</param>
/// <param name="Feel">The section's <c>SongFeel</c> number (#2501): 0 neutral, 1 joyful, 2 euphoric, 3 tender, 4 melancholic, 5 intense, 6 dreamy, 7 calm.</param>
public readonly record struct DanceSlotMusic(int SectionKind, int SectionIndex, bool FitsTwoSlots, float Bpm = 0f, int Feel = 0);

/// <summary>The music at the start of any slot of a song (#2501): what the no-repeat history reads for the slots before this one.</summary>
public interface IDanceSlots
{
    DanceSlotMusic Slot(int slot);
}

/// <summary>
/// Which move a dancer does in a move slot (#728), from hashes only, so every peer works out the
/// same pick for the same dancer on the same bar with nothing on the wire. Pure C# (tier 0 tests:
/// <c>DancePickTests</c>).
///
/// <list type="bullet">
/// <item>One slot in three is a crowd move when two or more dance to the same music (#261): the
/// same hash with no dancer in it, so they all land on it together.</item>
/// <item>Otherwise each dancer picks from the style's table, weighted by the section: a calm part
/// keeps to the calm and middle moves, a peak or chorus to the middle and big ones.</item>
/// <item>A new section is a new pick (the hash has its number in it), so moves change with the music.</item>
/// <item>Breakdance is rare: only for a style that breaks, in a peak or chorus long enough for a
/// whole set (two slots), one eligible slot in <see cref="BreakOdds"/> per dancer. The slot after
/// a set's first half is always its second half.</item>
/// </list>
/// </summary>
public static class DancePick
{
    /// <summary>One eligible slot in this many starts a break set, per dancer.</summary>
    public const uint BreakOdds = 5;

    /// <summary>Styles that break (by <c>MusicStyle</c> number): Electronic and HipHop.</summary>
    public static bool StyleBreaks(int style) => style is 2 or 3;

    /// <summary>
    /// The pick for <paramref name="slot"/>. <paramref name="now"/>, <paramref name="prev"/> and
    /// <paramref name="prev2"/> describe the music at the start of this slot and the two before
    /// (a set's second half looks back one slot, and that one back another).
    /// <paramref name="energy"/> grades the style's table moves: 0 calm, 1 middle, 2 big. No tempo, no
    /// feel and no memory of the moves before: the plain form.
    /// </summary>
    public static (DanceSlotKind Kind, int Index) Pick(int slot, int style, uint seed, bool crowd,
        in DanceSlotMusic now, in DanceSlotMusic prev, in DanceSlotMusic prev2, ReadOnlySpan<byte> energy) =>
        Pick(slot, style, seed, crowd, now, prev, prev2, energy, default, -1, -1, -1);

    /// <summary>
    /// The pick with the song's tempo, feel and history (#2501). <paramref name="tempo"/> is each table move's bpm range:
    /// the moves that fit <see cref="DanceSlotMusic.Bpm"/> at x1 when there are enough of them, else those that fit at half or
    /// double time. The feel weights the moves by energy. And a dancer never repeats either of its last two table moves while
    /// another is left: they come from the same hashes (the slot, the section and the dancer) walked from the song's start
    /// (<paramref name="slots"/> says the music of each slot), so a late joiner works out the same, with nothing stored.
    /// Crowd and break slots do not count (they are everyone's, or a set). <paramref name="breaks"/> false is for the stage's
    /// artists, who do not break.
    /// </summary>
    public static (DanceSlotKind Kind, int Index) Pick<TSlots>(int slot, int style, uint seed, bool crowd, in DanceSlotMusic now,
        in TSlots slots, ReadOnlySpan<byte> energy, ReadOnlySpan<DanceTempo.Range> tempo, bool breaks = true) where TSlots : struct, IDanceSlots
    {
        var prev = slots.Slot(slot - 1);
        var prev2 = slots.Slot(slot - 2);
        // the table moves of the slots before, as the dancer picks them (crowd and break slots aside): never the last two again
        int m1 = -1, m2 = -1;
        int from = slot - slot % ChainMax;
        for (int s = Math.Max(from, 0); s < slot; s++)
        {
            var music = slots.Slot(s);
            int m = TableIndex(Own(s, style, seed, music), music, energy, tempo, m1, m2, -1);
            m2 = m1;
            m1 = m;
        }
        // a section that began part way into this slot is a new move: not the one the slot began with either
        var start = slots.Slot(slot);
        int first = start.SectionIndex == now.SectionIndex ? -1 : TableIndex(Own(slot, style, seed, start), start, energy, tempo, m1, m2, -1);
        return Pick(slot, style, seed, crowd, now, prev, prev2, energy, tempo, m1, m2, first, breaks);
    }

    /// <summary>Slots back that the no-repeat history is walked from at most (a show's whole night is not walked, only this stretch of it).</summary>
    private const int ChainMax = 512;

    private static (DanceSlotKind Kind, int Index) Pick(int slot, int style, uint seed, bool crowd, in DanceSlotMusic now,
        in DanceSlotMusic prev, in DanceSlotMusic prev2, ReadOnlySpan<byte> energy, ReadOnlySpan<DanceTempo.Range> tempo,
        int m1, int m2, int m3, bool breaks = true)
    {
        if (breaks && StartsBreak(slot - 1, style, seed, crowd, prev, prev2))
            return ((Own(slot - 1, style, seed, prev) >> 5 & 1u) == 0u ? DanceSlotKind.BreakWindmill : DanceSlotKind.BreakHeadspin, 0);
        uint shared = Shared(slot, style, now);
        if (crowd && shared % 3u == 1u)
            return ((shared >> 8) % 2u == 0u ? DanceSlotKind.CrowdJump : DanceSlotKind.CrowdPogo, 0);
        if (breaks && StartsBreak(slot, style, seed, crowd, now, prev)) return (DanceSlotKind.BreakDown, 0);
        return (DanceSlotKind.Table, TableIndex(Own(slot, style, seed, now), now, energy, tempo, m1, m2, m3));
    }

    /// <summary>A break set starts in this slot: its own pick says so, and the slot before did not want one too.</summary>
    private static bool StartsBreak(int slot, int style, uint seed, bool crowd, in DanceSlotMusic now, in DanceSlotMusic prev) =>
        WantsBreak(slot, style, seed, crowd, now) && !WantsBreak(slot - 1, style, seed, crowd, prev);

    private static bool WantsBreak(int slot, int style, uint seed, bool crowd, in DanceSlotMusic m) =>
        StyleBreaks(style) && m.SectionKind >= 2 && m.FitsTwoSlots
        && !(crowd && Shared(slot, style, m) % 3u == 1u)
        && Own(slot, style, seed, m) % BreakOdds == 0u;

    /// <summary>
    /// The k-th move (k from the hash) among those the section allows: calm parts no big moves,
    /// peaks and choruses no calm ones, a groove anything; all of them when the filter leaves none.
    /// </summary>
    public static int TableIndex(uint own, int sectionKind, ReadOnlySpan<byte> energy) =>
        TableIndex(own, new DanceSlotMusic(sectionKind, 0, false), energy, default, -1, -1, -1);

    /// <summary>
    /// <see cref="TableIndex(uint, int, ReadOnlySpan{byte})"/> with the song's tempo and feel (#2501): the section's filter, then
    /// the moves that fit the tempo (at x1 when <see cref="DanceTempo.MinAtOne"/> do, else at x0.5 or x2), then not the
    /// <paramref name="avoid1"/>, <paramref name="avoid2"/> and <paramref name="avoid3"/> moves (given up last-first when
    /// nothing else is left), each move drawn with the weight the feel gives its energy.
    /// </summary>
    public static int TableIndex(uint own, in DanceSlotMusic m, ReadOnlySpan<byte> energy, ReadOnlySpan<DanceTempo.Range> tempo,
        int avoid1, int avoid2, int avoid3)
    {
        int n = energy.Length;
        if (n == 0) return 0;
        bool timed = m.Bpm > 0f && tempo.Length == n;
        int one = 0, any = 0;
        if (timed)
            for (int i = 0; i < n; i++)
            {
                if (!Allowed(energy[i], m.SectionKind)) continue;
                if (DanceTempo.FitsAtOne(m.Bpm, tempo[i])) one++;
                if (DanceTempo.Fits(m.Bpm, tempo[i])) any++;
            }
        int tier = !timed ? 0 : one >= DanceTempo.MinAtOne ? 1 : any > 0 ? 2 : 0;
        for (int keep = 3; keep >= 0; keep--)
        {
            int total = 0;
            for (int i = 0; i < n; i++) total += Weight(i, keep, tier, m, energy, tempo, avoid1, avoid2, avoid3);
            if (total == 0) continue;
            int k = (int)(own % (uint)total);
            for (int i = 0; i < n; i++)
            {
                k -= Weight(i, keep, tier, m, energy, tempo, avoid1, avoid2, avoid3);
                if (k < 0) return i;
            }
        }
        return (int)(own % (uint)n);
    }

    private static int Weight(int i, int keep, int tier, in DanceSlotMusic m, ReadOnlySpan<byte> energy, ReadOnlySpan<DanceTempo.Range> tempo,
        int avoid1, int avoid2, int avoid3)
    {
        if (!Allowed(energy[i], m.SectionKind)) return 0;
        if (tier == 1 && !DanceTempo.FitsAtOne(m.Bpm, tempo[i])) return 0;
        if (tier == 2 && !DanceTempo.Fits(m.Bpm, tempo[i])) return 0;
        // the last moves out first: avoid3 (this slot's own first move), then avoid2, then avoid1
        if (i == avoid1 && keep >= 3 || i == avoid2 && keep >= 2 || i == avoid3 && keep >= 1) return 0;
        return FeelWeight(m.Feel, energy[i]);
    }

    /// <summary>
    /// How much a feel (<c>SongFeel</c>: 0 neutral, 1 joyful, 2 euphoric, 3 tender, 4 melancholic, 5 intense, 6 dreamy, 7 calm) wants a
    /// move of this energy (0 calm, 1 middle, 2 big): the happy ones the lively moves, the soft ones the gentle ones.
    /// </summary>
    public static int FeelWeight(int feel, byte energy) => (feel, energy) switch
    {
        (1, 0) => 2, (1, 1) => 3, (1, _) => 3,
        (2, 0) => 1, (2, 1) => 2, (2, _) => 4,
        (3, 0) => 4, (3, 1) => 3, (3, _) => 1,
        (4, 0) => 5, (4, 1) => 2, (4, _) => 1,
        (5, 0) => 1, (5, 1) => 3, (5, _) => 5,
        (6 or 7, 0) => 5, (6 or 7, 1) => 3, (6 or 7, _) => 1,
        _ => 1,
    };

    private static bool Allowed(byte energy, int sectionKind) => sectionKind switch
    {
        0 => energy <= 1,
        2 or 3 => energy >= 1,
        _ => true,
    };

    /// <summary>The slot's hash with no dancer in it: the same for everyone at this music.</summary>
    private static uint Shared(int slot, int style, in DanceSlotMusic m) =>
        Hash((uint)slot * 2654435761u ^ (uint)style * 40503u ^ (uint)m.SectionIndex * 2246822519u);

    private static uint Own(int slot, int style, uint seed, in DanceSlotMusic m) => Hash(Shared(slot, style, m) ^ seed);

    public static uint Hash(uint h)
    {
        h ^= h >> 13; h *= 0x5bd1e995u; h ^= h >> 15;
        return h;
    }
}
