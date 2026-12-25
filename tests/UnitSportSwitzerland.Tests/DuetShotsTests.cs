using UnitSport.Concert;
using Xunit;

namespace UnitSport.Tests;

public class DuetShotsTests
{
    // rigs 0..5: 0-3 see both, 4 is a person's, 5 is a wide
    private static readonly bool[] Fit = { true, true, true, true, true, false };
    private static ShotRigs Rigs() => new()
    {
        Count = 6, MinView = new float[6], Operated = new[] { false, false, false, false, true, false }, Wide = new[] { false, false, false, false, false, true },
    };

    private static StageDuet Duet(params double[] drops)
    {
        var bars = new ShowSection[64];
        Array.Fill(bars, ShowSection.Groove);
        return new StageDuet(new StageSong(120f, bars, new float[64], drops, false, false, 77u));
    }

    private static Shot? Pick(StageDuet duet, int cut, int beats, bool[]? whole = null) =>
        DuetShots.Pick(cut, 5u, cut * beats, (cut + 1) * beats, duet, Rigs(), whole ?? Fit, whole ?? Fit);

    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    public void EveryCutOfADropShowsBothAndTheJumpHasNoCut(int beats)
    {
        var duet = Duet(64, 160);
        for (int k = 0; k < 2; k++)
        {
            var d = duet.DropAt(k);
            var cams = new List<(double From, int Cam)>();
            for (int cut = (int)(d.From / beats); cut * beats < d.To; cut++)
            {
                var shot = Pick(duet, cut, beats);
                Assert.Equal(ShotKind.Pair, shot!.Value.Kind);
                cams.Add((cut * beats, shot.Value.Cam));
            }
            // one camera until the jump is down
            Assert.Single(cams.Where(c => c.From < d.At + 2).Select(c => c.Cam).Distinct());
        }
    }

    [Fact]
    public void TheMixBetweenDropsAndGlancesCloseIn()
    {
        var duet = Duet();
        var kinds = new List<string>();
        for (int cut = 0; cut < 2000; cut++)
        {
            var shot = DuetShots.Pick(cut, 5u, cut % 32 * 8, (cut % 32 + 1) * 8, duet, Rigs(), Fit, Fit);
            bool glance = StageDuet.GlanceIn(cut % 32 * 8, (cut % 32 + 1) * 8);
            Assert.Equal(cut % 2 == 1, glance);
            if (glance) Assert.Equal(ShotKind.PairClose, shot!.Value.Kind);
            else kinds.Add(shot?.Kind.ToString() ?? "lead");
        }
        float Share(string k) => kinds.Count(x => x == k) / (float)kinds.Count;
        Assert.InRange(Share("Pair"), 0.2f, 0.4f);
        Assert.InRange(Share("Guest"), 0.14f, 0.26f);
        Assert.InRange(Share("lead"), 0.33f, 0.47f);
        Assert.InRange(Share("Default"), 0.05f, 0.15f);
    }

    [Fact]
    public void TheSameForEveryReaderAndNeverAPersonsCamera()
    {
        var duet = Duet(64);
        for (int cut = 0; cut < 200; cut++)
        {
            var shot = Pick(duet, cut, 8);
            Assert.Equal(shot, Pick(Duet(64), cut, 8));
            if (shot is { } s) Assert.NotEqual(4, s.Cam);
        }
    }

    [Fact]
    public void WithNoRigForTwoItIsAWideNeverACrop()
    {
        var duet = Duet(64);
        var none = new bool[6];
        for (int cut = 0; cut < 64; cut++)
        {
            var shot = Pick(duet, cut, 8, none);
            if (shot is { } s) Assert.Equal((ShotKind.Default, 5), (s.Kind, s.Cam));
        }
        Assert.Equal(ShotKind.Default, Pick(duet, 8, 8, none)!.Value.Kind);   // the drop's own cut
    }

    [Fact]
    public void ADropWhoseJumpIsStillToComeTakesTheCut()
    {
        var duet = Duet(64, 84);
        Assert.Equal(1, duet.DropOver(80, 88));
        Assert.Equal(0, duet.DropOver(60, 68));
        Assert.Equal(-1, duet.DropOver(0, 32));
    }
}
