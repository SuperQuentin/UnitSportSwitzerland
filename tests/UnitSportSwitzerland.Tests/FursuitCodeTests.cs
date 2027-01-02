using UnitSport.Avatar;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The fursuit's versioned byte code (src/Avatar/FursuitCode.cs, linked in): saved, replicated, shared (#2178).</summary>
public class FursuitCodeTests
{
    private static Fursuit Sample() => new Fursuit
    {
        Head = FursuitHead.Toonie, Ears = FursuitEars.Cat, Muzzle = FursuitMuzzle.Fox, Tail = FursuitTail.Fox,
        Tufts = FursuitTufts.Cheeks, Paws = FursuitPaws.Round, Legs = FursuitLegs.Digitigrade, Build = FursuitBuild.Chubby,
        EyeShape = 3, EyeColour = 5, Main = new(255, 100, 0), Secondary = new(1, 2, 3), Accent = new(9, 8, 7), Pads = new(0, 0, 255),
    }.WithTune(Fursuit.Tune.HeadSize, 200).WithTune(Fursuit.Tune.Belly, 7)
     .WithLayers([new(FursuitRegion.Tail, FursuitPattern.Stripes, new(10, 20, 30), 15, 7, true),
                  new(FursuitRegion.Muzzle, FursuitPattern.Solid, new(255, 255, 255), 0, 0, false)]);

    [Fact]
    public void Round_trips_through_the_string_and_the_bytes()
    {
        var s = Sample();
        var back = Fursuit.Decode(s.Encode());
        Assert.NotNull(back);
        Assert.Equal(s, back);
        Assert.Equal(s.Encode(), back!.Encode());
        Assert.Equal(FursuitHead.Toonie, back.Head);
        Assert.Equal(FursuitLegs.Digitigrade, back.Legs);
        Assert.Equal(new Rgb(255, 100, 0), back.Main);
        Assert.Equal(200, back.HeadSize);
        Assert.Equal(7, back.Belly);
        Assert.Equal(128, back.PawSize);
        Assert.Equal(2, back.Layers.Count);
        Assert.Equal(new PaintLayer(FursuitRegion.Tail, FursuitPattern.Stripes, new(10, 20, 30), 15, 7, true), back.Layers[0]);
        Assert.Equal(s, Fursuit.FromBytes(s.ToBytes()));
    }

    [Fact]
    public void The_string_is_url_safe_without_padding()
    {
        for (int i = 0; i < 64; i++)
        {
            var code = new Fursuit { Main = new((byte)(i * 4), (byte)(255 - i), (byte)(i * 9)) }.Encode();
            Assert.DoesNotContain('+', code);
            Assert.DoesNotContain('/', code);
            Assert.DoesNotContain('=', code);
            Assert.NotNull(Fursuit.Decode(code));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_is_no_suit(string? code) => Assert.Null(Fursuit.Decode(code));

    [Fact]
    public void Version_zero_is_no_suit()
    {
        var b = Sample().ToBytes();
        b[0] = 0;
        Assert.Null(Fursuit.FromBytes(b));
    }

    [Fact]
    public void Unknown_trailing_bytes_are_skipped()
    {
        var s = Sample();
        var longer = s.ToBytes().Concat(new byte[] { 1, 2, 3, 4, 5, 6, 7 }).ToArray();
        longer[0] = 2; // a later version
        var back = Fursuit.FromBytes(longer);
        Assert.Equal(s, back);
    }

    [Theory]
    [InlineData("!!!not base64!!!")]
    [InlineData("AQ")]
    [InlineData("AQIDBAUG")]
    public void Garbage_is_rejected_without_throwing(string code) => Assert.Null(Fursuit.Decode(code));

    [Fact]
    public void Short_bytes_are_rejected()
    {
        Assert.Null(Fursuit.FromBytes([]));
        Assert.Null(Fursuit.FromBytes(new byte[35].Select(_ => (byte)1).ToArray()));
    }

    [Fact]
    public void Enum_values_out_of_range_clamp_to_zero()
    {
        var b = Sample().ToBytes();
        for (int i = 1; i <= 8; i++) b[i] = 250;
        var s = Fursuit.FromBytes(b)!;
        Assert.Equal(FursuitHead.Kemono, s.Head);
        Assert.Equal(FursuitEars.None, s.Ears);
        Assert.Equal(FursuitLegs.Plantigrade, s.Legs);
        Assert.Equal(FursuitBuild.Standard, s.Build);
        b[36] = 250; b[37] = 250;
        Assert.Equal(FursuitRegion.WholeBody, Fursuit.FromBytes(b)!.Layers[0].Region);
        Assert.Equal(FursuitPattern.Solid, Fursuit.FromBytes(b)!.Layers[0].Pattern);
    }

    [Fact]
    public void The_marmot_parts_round_trip_and_the_next_value_is_the_first_part()
    {
        var s = new Fursuit { Ears = FursuitEars.Marmot, Muzzle = FursuitMuzzle.Marmot, Tail = FursuitTail.Marmot };
        var back = Fursuit.Decode(s.Encode())!;
        Assert.Equal((FursuitEars.Marmot, FursuitMuzzle.Marmot, FursuitTail.Marmot), (back.Ears, back.Muzzle, back.Tail));

        // the parts' numbers are on the wire: what was appended keeps its place, one past it is a newer peer's
        var b = s.ToBytes();
        Assert.Equal(new byte[] { 15, 11, 10 }, b[2..5]);
        for (int i = 2; i < 5; i++) b[i]++;
        var newer = Fursuit.FromBytes(b)!;
        Assert.Equal((FursuitEars.None, FursuitMuzzle.Short, FursuitTail.None), (newer.Ears, newer.Muzzle, newer.Tail));
    }

    [Fact]
    public void The_round_build_and_the_chin_region_round_trip_and_the_next_value_is_the_first()
    {
        var s = new Fursuit { Build = FursuitBuild.Round }.WithLayers([new(FursuitRegion.Chin, FursuitPattern.Solid, new(1, 2, 3), 0, 0, true)]);
        var back = Fursuit.Decode(s.Encode())!;
        Assert.Equal((FursuitBuild.Round, FursuitRegion.Chin), (back.Build, back.Layers[0].Region));
        var b = s.ToBytes();
        Assert.Equal((4, 19), (b[8], b[36]));
        b[8]++;
        b[36]++;
        var newer = Fursuit.FromBytes(b)!;
        Assert.Equal((FursuitBuild.Standard, FursuitRegion.WholeBody), (newer.Build, newer.Layers[0].Region));
    }

    [Fact]
    public void Layers_are_clamped_to_eight()
    {
        var many = Enumerable.Range(0, 12).Select(i => new PaintLayer(FursuitRegion.Back, FursuitPattern.Spots, new((byte)i, 0, 0), 3, 1, false));
        var s = new Fursuit().WithLayers(many);
        Assert.Equal(8, s.Layers.Count);
        Assert.Equal(8, Fursuit.Decode(s.Encode())!.Layers.Count);

        // a code that claims more layers than it holds, or than 8
        var b = s.ToBytes();
        b[35] = 200;
        Assert.Equal(8, Fursuit.FromBytes(b)!.Layers.Count);
        Assert.Equal(3, Fursuit.FromBytes(b.Take(36 + 3 * 6 + 2).ToArray())!.Layers.Count);
    }

    [Fact]
    public void Size_and_offset_are_packed_in_their_bits()
    {
        var s = new Fursuit().WithLayers([new(FursuitRegion.Belly, FursuitPattern.Hearts, new(1, 2, 3), 99, 99, false)]);
        var l = Fursuit.Decode(s.Encode())!.Layers[0];
        Assert.Equal(99 & 15, l.Size);
        Assert.Equal(99 & 7, l.Offset);
    }

    [Fact]
    public void Equality_and_hash_are_by_value()
    {
        var a = Sample();
        var b = Fursuit.Decode(a.Encode())!;
        Assert.NotSame(a, b);
        Assert.True(a.Equals(b));
        Assert.True(a == b || a.Equals(b));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a, a.WithTune(Fursuit.Tune.Belly, 8));
        Assert.NotEqual(a, new Fursuit());
        Assert.False(a.Equals(null));
        var set = new HashSet<Fursuit> { a };
        Assert.Contains(b, set);
    }

    [Fact]
    public void Tune_factor_is_one_at_neutral()
    {
        var s = new Fursuit();
        Assert.Equal(1f, s.Factor(Fursuit.Tune.HeadSize));
        Assert.True(s.WithTune(Fursuit.Tune.HeadSize, 255).Factor(Fursuit.Tune.HeadSize) > 1.3f);
        Assert.True(s.WithTune(Fursuit.Tune.HeadSize, 0).Factor(Fursuit.Tune.HeadSize) < 0.7f);
    }
}
