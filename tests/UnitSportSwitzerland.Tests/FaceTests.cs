using UnitSport.Avatar.Face;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The procedural faces' data (#657, src/Avatar/Face, linked in): the genome's packing the shader decodes, the presets, the expressions.</summary>
public class FaceTests
{
    // the face band's second UV is two float32s: whole numbers are exact only below 2^24
    private const int Exact = 1 << 24;

    public static IEnumerable<object[]> Genomes()
    {
        for (int i = 0; i < FaceGenome.PresetCount; i++) yield return new object[] { FaceGenome.Preset(i).WithSeed(i * 37) };
        for (uint s = 0; s < 64; s++) yield return new object[] { FaceGenome.ForSeed(s * 2654435761u, (int)(s % 4)) };
    }

    [Theory]
    [MemberData(nameof(Genomes))]
    public void Code_round_trips_and_fits_a_float(FaceGenome g)
    {
        var (low, high) = g.Code;
        Assert.InRange(low, 0, Exact - 1);
        Assert.InRange(high, 0, Exact - 1);
        Assert.Equal((float)low, (double)low);
        Assert.Equal(g, FaceGenome.FromCode(low, high));
    }

    [Fact]
    public void Makeup_round_trips_in_every_combination_and_fits_a_float()
    {
        foreach (var shadow in Enum.GetValues<Eyeshadow>())
        foreach (var tint in Enum.GetValues<ShadowColour>())
        foreach (var lips in Enum.GetValues<Lipstick>())
        {
            var g = FaceGenome.Preset(1) with { Shadow = shadow, ShadowTint = tint, Lips = lips };
            var (low, high) = g.Code;
            Assert.InRange(high, 0, Exact - 1);
            Assert.Equal(g, FaceGenome.FromCode(low, high));
        }
    }

    [Fact]
    public void Codes_from_before_the_makeup_decode_unchanged()
    {
        // #2556: the makeup took high bits 17-22, which were always 0. The anime preset's code as packed
        // before the makeup (computed by hand from the old layout) still decodes to the same face, bare.
        var anime = FaceGenome.FromCode(8470189, 20488);
        Assert.Equal(FaceGenome.Preset(0), anime);
        Assert.Equal((8470189, 20488), FaceGenome.Preset(0).Code);
        Assert.Equal(Eyeshadow.None, anime.Shadow);
        Assert.Equal(Lipstick.None, anime.Lips);
        // no preset before the diva wears makeup, and its high bits stay below the new ones
        for (int i = 0; i < FaceGenome.PresetCount - 1; i++)
        {
            Assert.True(FaceGenome.Preset(i).Code.High < 1 << 17, FaceGenome.PresetName(i));
            Assert.Equal(Eyeshadow.None, FaceGenome.Preset(i).Shadow);
        }
        for (uint seed = 0; seed < 64; seed++) Assert.True(FaceGenome.ForSeed(seed).Code.High < 1 << 17);
    }

    [Fact]
    public void The_diva_wears_a_heavy_wing_and_dark_lips()
    {
        Assert.Equal("diva", FaceGenome.PresetName(22));
        var g = FaceGenome.Preset(22);
        Assert.Equal(Eyeshadow.Wing, g.Shadow);
        Assert.Equal(ShadowColour.Black, g.ShadowTint);
        Assert.Equal(Lipstick.Dark, g.Lips);
        Assert.True(FaceGenome.PresetCount <= UnitSport.Avatar.AppearanceCode.Faces);
    }

    [Fact]
    public void The_stage_expressions_open_the_mouth_and_move_the_brows()
    {
        var scream = FaceExpressions.Of(FaceExpression.Scream);
        Assert.Equal(1f, scream.Jaw);
        Assert.Equal(FaceMouth.Roar, scream.MouthKind);
        Assert.True(scream.Brow > 0.5f);
        var belt = FaceExpressions.Of(FaceExpression.Belt);
        Assert.Equal(FaceMouth.Belt, belt.MouthKind);
        Assert.Equal(FaceEyes.Half, belt.Special);
        Assert.True(belt.Brow > 0f && belt.Smile < 0f);   // raised with a frown: the inner ends lift
        var snarl = FaceExpressions.Of(FaceExpression.Snarl);
        Assert.Equal(FaceMouth.Snarl, snarl.MouthKind);
        Assert.True(snarl.Brow < -0.5f);
    }

    [Fact]
    public void The_calm_face_is_held_like_the_rest_and_keeps_blinking()
    {
        var calm = FaceExpressions.Of(FaceExpression.Calm);
        // no special eyes and no drawn mouth: the shader's blink and glances go on, the lids only lowered
        Assert.Equal(FaceEyes.Normal, calm.Special);
        Assert.Equal(FaceMouth.Auto, calm.MouthKind);
        Assert.InRange(calm.OpenL, 0.4f, 0.8f);
        Assert.Equal(calm.OpenL, calm.OpenR);
        Assert.True(calm.Smile > 0f && calm.Jaw == 0f && calm.Blush > 0f);
        Assert.Equal(FaceExpression.Calm, HeldFaces.Clamp((int)FaceExpression.Calm));
        Assert.Contains(FaceExpression.Calm, HeldFaces.Pages[0]);
        Assert.Equal(HeadFx.None, HeldFaces.HeadFxOf(FaceExpression.Calm));
        Assert.Equal(HeldFaces.LifeSeconds, HeldFaces.LifeOf(FaceExpression.Calm));
    }

    [Fact]
    public void Steps_out_of_range_are_clamped_not_spilled()
    {
        var g = FaceGenome.Preset(0) with { EyeSize = 9, Iris = -2, MouthWidth = 4 };
        var back = FaceGenome.FromCode(g.Code.Low, g.Code.High);
        Assert.Equal(3, back.EyeSize);
        Assert.Equal(0, back.Iris);
        Assert.Equal(3, back.MouthWidth);
        // and nothing else moved
        Assert.Equal(g.Eyes, back.Eyes);
        Assert.Equal(g.Lashes, back.Lashes);
        Assert.Equal(g.Brow, back.Brow);
    }

    [Fact]
    public void Presets_fit_the_replicated_bits_and_keep_the_old_names()
    {
        // Appearance.Face: 4 bits, 5 since #880 (UnitSport.Avatar.AppearanceCode.Faces)
        Assert.InRange(FaceGenome.PresetCount, 8, UnitSport.Avatar.AppearanceCode.Faces);
        // Appearance.Face is saved and replicated: the #394 faces keep their index
        string[] old = { "anime", "calm", "sharp", "cute", "freckles", "stern", "grin", "stubble" };
        for (int i = 0; i < old.Length; i++) Assert.Equal(old[i], FaceGenome.PresetName(i));
        Assert.Equal(FaceGenome.PresetName(1), FaceGenome.PresetName(1 + FaceGenome.PresetCount));
        var codes = Enumerable.Range(0, FaceGenome.PresetCount).Select(i => FaceGenome.Preset(i).Code).ToHashSet();
        Assert.Equal(FaceGenome.PresetCount, codes.Count);
    }

    [Fact]
    public void Alien_eyes_ride_the_high_half_and_leave_the_old_shapes_alone()
    {
        // #880: EyeShape.Alien (8) needs a 4th bit, the high half's bit 16; shapes 0-7 keep it 0
        var alien = FaceGenome.Preset(16);
        Assert.Equal(EyeShape.Alien, alien.Eyes);
        Assert.Equal("visitor", FaceGenome.PresetName(16));
        var (low, high) = alien.Code;
        Assert.Equal(0, low & 7);
        Assert.Equal(1, high >> 16 & 1);
        Assert.Equal(alien, FaceGenome.FromCode(low, high));
        for (int i = 0; i < 16; i++) Assert.Equal(0, FaceGenome.Preset(i).Code.High >> 16);
    }

    [Fact]
    public void Figures_are_drawn_on_a_finer_grid_than_the_atlas()
    {
        for (int i = 0; i < FaceGenome.PresetCount; i++) Assert.Equal(32, FaceGenome.Preset(i).Pixels);
    }

    [Fact]
    public void Seeded_faces_are_the_same_everywhere_and_vary()
    {
        Assert.Equal(FaceGenome.ForSeed(1234), FaceGenome.ForSeed(1234));
        var many = Enumerable.Range(0, 200).Select(s => FaceGenome.ForSeed((uint)s) with { Seed = 0 }).ToHashSet();
        Assert.True(many.Count > 150, $"only {many.Count} distinct faces from 200 seeds");
        Assert.Equal(8, Enumerable.Range(0, 400).Select(s => FaceGenome.ForSeed((uint)s).Eyes).Distinct().Count());
    }

    [Fact]
    public void Expressions_stay_in_the_shaders_ranges()
    {
        foreach (var e in Enum.GetValues<FaceExpression>())
        {
            var s = FaceExpressions.Of(e);
            Assert.InRange(s.OpenL, 0f, 1f);
            Assert.InRange(s.OpenR, 0f, 1f);
            Assert.InRange(s.Jaw, 0f, 1f);
            Assert.InRange(s.Blush, 0f, 1f);
            Assert.InRange(s.Squint, 0f, 1f);
            foreach (float v in new[] { s.Smile, s.Wide, s.Brow, s.GazeX, s.GazeY }) Assert.InRange(v, -1f, 1f);
        }
        Assert.Equal(FaceEyes.Normal, FaceExpressions.Of(FaceExpression.Neutral).Special);
        Assert.Equal(FaceEyes.Cross, FaceExpressions.Of(FaceExpression.Out).Special);
        Assert.Equal(FaceEyes.Cross, FaceExpressions.Of(FaceExpression.KnockedOut).Special);
    }

    [Fact]
    public void Lerp_ends_on_its_ends()
    {
        var a = FaceExpressions.Of(FaceExpression.Neutral);
        var b = FaceExpressions.Of(FaceExpression.Love);
        Assert.Equal(a, FaceState.Lerp(a, b, 0f));
        Assert.Equal(b, FaceState.Lerp(a, b, 1f));
        Assert.Equal(0.4f, FaceState.Lerp(a, b, 0.5f).Smile, 4);
    }

    [Fact]
    public void Every_expression_differs_from_neutral()
    {
        var neutral = FaceExpressions.Of(FaceExpression.Neutral);
        foreach (var e in Enum.GetValues<FaceExpression>())
        {
            if (e == FaceExpression.Neutral) continue;
            Assert.NotEqual(neutral, FaceExpressions.Of(e));
            var s = FaceExpressions.Of(e);
            Assert.InRange(s.BrowSkew, -1f, 1f);
            Assert.True(Enum.IsDefined(s.MouthKind), $"{e}: mouth {s.MouthKind}");
        }
    }

    [Fact]
    public void Lerp_switches_the_new_fields_halfway()
    {
        var a = FaceExpressions.Of(FaceExpression.Neutral);
        var b = FaceExpressions.Of(FaceExpression.Smug);
        var early = FaceState.Lerp(a, b, 0.4f);
        var late = FaceState.Lerp(a, b, 0.6f);
        Assert.Equal(FaceMouth.Auto, early.MouthKind);
        Assert.Equal(FaceMouth.Smirk, late.MouthKind);
        Assert.Equal(0.35f, FaceState.Lerp(a, b, 0.5f).BrowSkew, 4);
        var c = FaceExpressions.Of(FaceExpression.Embarrassed);
        Assert.Equal(FaceFx.None, FaceState.Lerp(a, c, 0.49f).Fx);
        Assert.Equal(FaceFx.FullBlush | FaceFx.Sweat, FaceState.Lerp(a, c, 0.51f).Fx);
        Assert.Equal((float)FaceMouth.Wavy, c.Extra.Item1);
        Assert.Equal(3f, c.Extra.Item2);
        Assert.Equal(0f, c.Extra.Item4);
    }

    [Fact]
    public void The_shader_numbers_stay_put()
    {
        // the shader reads these numbers and FaceExpression will be replicated (#2168): append only
        Assert.Equal(5, (int)FaceEyes.Wink);
        Assert.Equal(6, (int)FaceEyes.Sparkle);
        Assert.Equal(17, (int)FaceEyes.Big);
        Assert.Equal(1, (int)FaceMouth.Laugh);
        Assert.Equal(14, (int)FaceMouth.O);
        Assert.Equal(256, (int)FaceFx.NoBrows);
        Assert.Equal(14, (int)FaceExpression.Out);
        Assert.Equal(15, (int)FaceExpression.Laughing);
        Assert.Equal(32, (int)FaceExpression.KnockedOut);
        Assert.Equal(40, (int)FaceExpression.Proud);
        Assert.Equal(41, (int)FaceExpression.Scream);
        Assert.Equal(43, (int)FaceExpression.Snarl);
        Assert.Equal(44, (int)FaceExpression.Calm);
        Assert.Equal(14, (int)FaceMouth.O);
        Assert.Equal(15, (int)FaceMouth.Roar);
        Assert.Equal(17, (int)FaceMouth.Snarl);
    }

    [Fact]
    public void Every_emote_shows_something_and_none_shows_nothing()
    {
        Assert.Equal(FaceExpression.Neutral, FaceExpressions.ForEmote(-1));
        // the catalog has 30 emotes (HumanMeshBuilder.EmoteTable); more fall to the dance cycle
        for (int i = 0; i < 40; i++) Assert.NotEqual(FaceExpression.Neutral, FaceExpressions.ForEmote(i));
    }

    [Fact]
    public void A_dance_keeps_eyes_that_blink()
    {
        // #802: special eyes replace the shader's blink and glances; a dance lasts minutes
        for (int i = FaceExpressions.FirstDanceEmote; i < 40; i++)
        {
            if (i == 29) continue;   // the rat dance's hearts, on purpose
            Assert.Equal(FaceEyes.Normal, FaceExpressions.Of(FaceExpressions.ForEmote(i)).Special);
            Assert.True(FaceExpressions.FollowsMusic(i));
        }
        Assert.False(FaceExpressions.FollowsMusic(1));    // cheer: a gesture
        Assert.False(FaceExpressions.FollowsMusic(29));
    }
}
