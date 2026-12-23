using Godot;
using UnitSport.Audio.Cd.Lyrics;
using UnitSport.Avatar.Face;
using UnitSport.Concert;
using Xunit;

namespace UnitSport.Tests;

public class EmojiRulesTests
{
    [Fact]
    public void EachPoleOfEachAxisHasItsOwnGlyph()
    {
        var glyphs = new List<HeadGlyph>();
        for (int a = 0; a < LyricConfig.AxisNames.Length; a++)
        {
            glyphs.Add(EmojiRules.Glyph(a, true));
            glyphs.Add(EmojiRules.Glyph(a, false));
        }
        Assert.Equal(new[] { HeadGlyph.Joy, HeadGlyph.Sad, HeadGlyph.Heart, HeadGlyph.Angry, HeadGlyph.Star, HeadGlyph.Calm, HeadGlyph.Exclaim, HeadGlyph.Z }, glyphs);
        // the atlas rows other effects use keep their index
        Assert.Equal(10, (int)HeadGlyph.Line);
    }

    [Fact]
    public void RateFollowsStrengthEitherWayAndTheLevel()
    {
        Assert.Equal(0f, EmojiRules.Rate(0f, 1f));
        Assert.Equal(0f, EmojiRules.Rate(0.9f, 0f));
        Assert.Equal(EmojiRules.RatePerAxis, EmojiRules.Rate(-1f, 1f));
        Assert.Equal(EmojiRules.RatePerAxis * 0.25f, EmojiRules.Rate(0.5f, 0.5f), 4);
    }

    [Theory]
    [InlineData(-1f, 0f)]
    [InlineData(0.4f, 0.4f)]
    [InlineData(7f, 1f)]
    [InlineData(float.NaN, 1f)]
    public void TheCuesLevelIsKeptBetweenNoneAndFull(float cued, float kept) => Assert.Equal(kept, EmojiRules.Level(cued));

    [Fact]
    public void MostLeaveHeadsNearTheCameraNeverInItsFace()
    {
        // a line of people every metre from the camera out to 500 m
        var heads = new Vector3[500];
        for (int i = 0; i < heads.Length; i++) heads[i] = new Vector3(i, 0f, 0f);
        var rng = new Random(1);
        int near = 0, picks = 2000;
        for (int i = 0; i < picks; i++)
        {
            int at = EmojiRules.Pick(heads, Vector3.Zero, Vector3.Right, rng);
            Assert.True(at >= EmojiRules.MinRange);
            if (at <= EmojiRules.NearRange) near++;
        }
        Assert.InRange(near / (float)picks, 0.75f, 0.95f);
    }

    [Fact]
    public void TheyLeaveHeadsInView()
    {
        // as many people behind the camera as in front of it
        var heads = new Vector3[100];
        for (int i = 0; i < heads.Length; i++) heads[i] = new Vector3(i < 50 ? i + 3 : -(i - 47), 0f, 0f);
        var rng = new Random(3);
        for (int i = 0; i < 500; i++) Assert.True(heads[EmojiRules.Pick(heads, Vector3.Zero, Vector3.Right, rng)].X > 0f);
    }

    [Fact]
    public void FromFarAboveStillSomeoneAndNobodyWhereThereIsNone()
    {
        var rng = new Random(2);
        Assert.Equal(0, EmojiRules.Pick(new[] { Vector3.Zero }, new Vector3(0f, 300f, 0f), Vector3.Down, rng));
        Assert.Equal(-1, EmojiRules.Pick(new[] { Vector3.Zero }, Vector3.Zero, Vector3.Down, rng));
        Assert.Equal(-1, EmojiRules.Pick(Array.Empty<Vector3>(), Vector3.Zero, Vector3.Down, rng));
    }

    // ---- on the screens ----

    private static List<EmojiRules.ScreenEmoji> Slots(float[] axes, float level, float aspect = 1.7f, bool outer = false, int song = 7, int screen = 1) =>
        Enumerable.Range(0, 400).Select(k => EmojiRules.OnScreen(song, screen, k, axes, level, aspect, outer)).Where(e => e.Size > 0f).ToList();

    private static readonly float[] Full = { 1f, 0f, 0f, 0f }, Half = { 0.5f, 0f, 0f, 0f };

    [Fact]
    public void TheSameSlotGivesTheSameEmojiAndAnotherSongOrScreenAnother()
    {
        Assert.Equal(Slots(Half, 1f), Slots(Half, 1f));
        Assert.NotEqual(Slots(Half, 1f), Slots(Half, 1f, song: 8));
        Assert.NotEqual(Slots(Half, 1f), Slots(Half, 1f, screen: 2));
        for (int k = 0; k < 100; k++)
        {
            Assert.Equal(EmojiRules.ScreenBirth(7, 1, k, 1.7f), EmojiRules.ScreenBirth(7, 1, k, 1.7f));
            Assert.InRange(EmojiRules.ScreenBirth(7, 1, k, 1.7f) / EmojiRules.ScreenPeriod(1.7f), k, k + 0.61);
        }
    }

    [Fact]
    public void MoreRiseWithStrengthAndLevelNoneAtZeroOrNeutral()
    {
        Assert.Equal(400, Slots(Full, 1f).Count);
        Assert.InRange(Slots(Half, 1f).Count, 150, 250);
        Assert.True(Slots(Half, 0.4f).Count < Slots(Half, 1f).Count);
        Assert.Empty(Slots(Full, 0f));
        Assert.Empty(Slots(new[] { 0f, 0.01f, -0.01f, 0f }, 1f));
    }

    [Fact]
    public void TheGlyphIsDrawnFromTheAxesInProportion()
    {
        var mixed = Slots(new[] { 0.75f, -0.25f, 0f, 0f }, 1f);
        Assert.All(mixed, e => Assert.Contains(e.Glyph, new[] { HeadGlyph.Joy, HeadGlyph.Angry }));
        Assert.InRange(mixed.Count(e => e.Glyph == HeadGlyph.Joy) / (float)mixed.Count, 0.65f, 0.85f);
    }

    [Theory]
    [InlineData(1.0f)]
    [InlineData(1.7f)]
    [InlineData(2.4f)]
    public void EveryOneFitsTheWallAndKeepsToTheOuterThirdsWhenAsked(float aspect)
    {
        foreach (bool outer in new[] { false, true })
        {
            var all = Slots(Full, 1f, aspect, outer);
            foreach (var e in all)
            {
                Assert.InRange(e.Size, EmojiRules.ScreenMinSize, EmojiRules.ScreenMaxSize);
                float half = e.Size / 2 + EmojiRules.ScreenSway, x = MathF.Abs(e.X) * aspect;
                Assert.True(x + half <= aspect / 2 + 1e-4f);
                // too narrow a wall for a third to hold one: as far out as it goes
                if (outer) Assert.True(x - half >= MathF.Min(aspect / 6, aspect / 2 - 2 * half) - 1e-4f);
            }
            if (outer) Assert.True(all.Any(e => e.X < 0) && all.Any(e => e.X > 0));
        }
    }

    [Fact]
    public void AWiderWallHoldsMoreUpToTen()
    {
        Assert.InRange(EmojiRules.ScreenMax(11f / 6.5f), 3, 6);
        Assert.InRange(EmojiRules.ScreenMax(1f / 0.42f), 7, 10);
        Assert.Equal(10, EmojiRules.ScreenMax(8f));
    }
}
