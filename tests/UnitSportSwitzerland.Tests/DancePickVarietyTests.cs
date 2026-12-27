using UnitSport.Avatar;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The dance pick by tempo, feel and history (src/Avatar/DancePick.cs, linked in, #2501).</summary>
public class DancePickVarietyTests
{
    private const int Rock = 1;
    // a style of eight moves: 3 calm, 2 middle, 3 big; and the tempo each is authored for
    private static readonly byte[] Energy = { 0, 0, 0, 1, 1, 2, 2, 2 };
    private static readonly DanceTempo.Range[] Tempo =
    {
        new(60, 100), new(60, 110), new(60, 130), new(70, 200), new(90, 140), new(100, 200), new(110, 200), new(90, 170),
    };

    /// <summary>A song whose sections change every few slots, each with its own kind and feel.</summary>
    private readonly struct Song : IDanceSlots
    {
        private readonly float _bpm;
        private readonly int _feel, _sectionSlots;
        public Song(float bpm, int feel, int sectionSlots = 1000) { _bpm = bpm; _feel = feel; _sectionSlots = sectionSlots; }
        public DanceSlotMusic Slot(int slot) => new(1, slot / _sectionSlots, true, _bpm, _feel);
    }

    private static int Move(int slot, uint seed, in Song song, bool crowd = false) =>
        DancePick.Pick(slot, Rock, seed, crowd, song.Slot(slot), song, Energy, Tempo, breaks: false).Index;

    [Fact]
    public void A_dancer_never_repeats_either_of_its_last_two_moves()
    {
        foreach (var song in new[] { new Song(120, 0), new Song(75, 3), new Song(160, 2, 7) })
            for (uint seed = 1; seed < 40; seed++)
            {
                int m1 = -1, m2 = -1;
                for (int slot = 0; slot < 300; slot++)
                {
                    int m = Move(slot, seed, song);
                    Assert.True(m != m1 && m != m2, $"seed {seed} slot {slot}: {m} after {m1}, {m2}");
                    m2 = m1; m1 = m;
                }
            }
    }

    [Fact]
    public void A_late_joiner_works_out_the_same_pick_from_the_slot_alone()
    {
        var song = new Song(124, 1, 9);
        var forward = new int[200];
        for (int slot = 0; slot < 200; slot++) forward[slot] = Move(slot, 77u, song);
        for (int slot = 199; slot >= 0; slot--) Assert.Equal(forward[slot], Move(slot, 77u, song));
    }

    [Fact]
    public void A_section_that_starts_part_way_into_a_slot_is_a_new_move_too()
    {
        // now has another section than the slot began with: the pick is not the move the slot began with
        var song = new Song(120, 0);
        for (int slot = 1; slot < 100; slot++)
        {
            var start = song.Slot(slot);
            var later = start with { SectionIndex = 7, SectionKind = 2 };
            int first = Move(slot, 5u, song);
            int second = DancePick.Pick(slot, Rock, 5u, false, later, song, Energy, Tempo, breaks: false).Index;
            Assert.NotEqual(first, second);
        }
    }

    [Fact]
    public void The_pick_keeps_to_the_moves_that_fit_the_tempo_at_x1_when_enough_do()
    {
        var song = new Song(150, 0);   // 5 of the 8 fit at 150 as they are
        var seen = new HashSet<int>();
        for (uint seed = 1; seed < 50; seed++)
            for (int slot = 0; slot < 100; slot++) seen.Add(Move(slot, seed, song));
        foreach (int i in seen) Assert.True(Tempo[i].Has(150), $"move {i} at 150 bpm");
        Assert.True(seen.Count >= 4);
    }

    [Fact]
    public void With_too_few_that_fit_at_x1_the_ones_that_fit_at_half_or_double_time_join()
    {
        var song = new Song(190, 0);   // at 190: only 3, 5, 6 fit as they are... and 190/2 = 95 brings 0..2 and 4 in
        var seen = new HashSet<int>();
        for (uint seed = 1; seed < 60; seed++)
            for (int slot = 0; slot < 100; slot++) seen.Add(Move(slot, seed, song));
        foreach (int i in seen) Assert.True(DanceTempo.Fits(190, Tempo[i]), $"move {i}");
        var slow = new Song(60, 0);   // 60: moves 0, 1, 2, 3 fit as they are (4 >= MinAtOne)
        seen.Clear();
        for (uint seed = 1; seed < 60; seed++)
            for (int slot = 0; slot < 100; slot++) seen.Add(Move(slot, seed, slow));
        foreach (int i in seen) Assert.True(Tempo[i].Has(60), $"move {i}");
    }

    [Fact]
    public void A_feel_weights_the_moves_by_their_energy()
    {
        // a groove allows every move: a tender song takes the calm ones far more often than a euphoric one
        int Calm(int feel)
        {
            int n = 0;
            var song = new Song(100, feel);
            for (uint seed = 1; seed < 60; seed++)
                for (int slot = 0; slot < 100; slot++) if (Energy[Move(slot, seed, song)] == 0) n++;
            return n;
        }
        int tender = Calm(3), neutral = Calm(0), euphoric = Calm(2);
        Assert.True(tender > neutral && neutral > euphoric, $"tender {tender}, neutral {neutral}, euphoric {euphoric}");
    }

    [Fact]
    public void Nothing_changes_for_a_song_with_no_tempo_and_no_feel()
    {
        // the old pick: k-th among those the section allows
        for (uint own = 0; own < 500; own++)
        {
            int calm = DancePick.TableIndex(own, 0, Energy);
            Assert.True(Energy[calm] <= 1);
            int k = (int)(own % 5u);   // five calm or middle moves
            int expect = -1;
            for (int i = 0, n = 0; i < Energy.Length; i++) if (Energy[i] <= 1 && n++ == k) { expect = i; break; }
            Assert.Equal(expect, calm);
        }
    }
}
