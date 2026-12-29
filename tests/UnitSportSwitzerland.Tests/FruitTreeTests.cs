using Godot;
using UnitSport.Terrain.Village;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The village fruit tree's fruit (#3232): of a natural size, many, and on the crown's surface, never floating beside it
/// (Gy's two 16 cm plums stood 0.2 m off the crown's flats). The crown here is worked out from <c>Geo.Blob</c>'s rings, not
/// from the code that places the fruit.
/// </summary>
public sealed class FruitTreeTests
{
    // FruitTree's crown: Blob at (0, 2.7, 0), radii 1.7 / 1.3, six sides; its rings at -0.35 ry (0.95 R) and +0.45 ry (0.85 R)
    private const float Cy = 2.7f, R = 1.7f, Ry = 1.3f;
    private const int Sides = 6;

    /// <summary>How far out the crown's surface is at height <paramref name="y"/> in the direction <paramref name="a"/>, m.</summary>
    private static float Surface(float y, float a)
    {
        float yLow = Cy - Ry * 0.35f, yUp = Cy + Ry * 0.45f, yBottom = Cy - Ry;
        float corner = y >= yLow
            ? R * Mathf.Lerp(0.95f, 0.85f, (y - yLow) / (yUp - yLow))
            : R * 0.95f * Math.Clamp((y - yBottom) / (yLow - yBottom), 0f, 1f);
        float seg = Mathf.Tau / Sides;
        float off = Mathf.PosMod(a, seg) - seg * 0.5f;
        return corner * Mathf.Cos(seg * 0.5f) / Mathf.Cos(off);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Fruit_hangs_on_the_crown_at_a_natural_size(int variant)
    {
        var (w, h) = VillagePieces.FruitSize(variant);
        Assert.InRange(2 * w, 0.04f, 0.10f);   // a plum to an apple, never a block
        Assert.InRange(2 * h, 0.04f, 0.11f);

        var spots = VillagePieces.FruitSpots(variant);
        Assert.True(spots.Count >= 18, $"{spots.Count} fruit");
        foreach (var p in spots)
        {
            float r = new Vector2(p.X, p.Z).Length(), a = Mathf.Atan2(p.Z, p.X);
            Assert.InRange(p.Y, Cy - Ry, Cy + Ry * 0.45f);   // the side band or the underside, not the top
            // on the crown: the centre within half its width of the surface, outside it so the fruit shows, never out past
            // touching (on the underside, where the surface slopes, measured at the fruit's top)
            float inner = Surface(p.Y, a);
            float outer = (p.Y >= Cy - Ry * 0.35f ? Surface(p.Y, a) : Surface(p.Y + h, a)) + w * 0.5f;
            Assert.True(r >= inner - 0.01f && r <= outer + 0.01f, $"fruit at {p}: {r:F2} m out, the crown {inner:F2} m");
        }
    }

    /// <summary>
    /// No fruit quad lies within z-fight reach of the crown (the zfight check's new plum and pear trees, 6-7 mm): on the side
    /// band, a cross quad within 20° of a flat's facing clears that flat's plane, leaning in between the rings, by more than
    /// <see cref="UnitSport.Core.ZFight.MaxGap"/> at all four corners.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Fruit_quads_along_a_flat_stay_out_of_zfight_reach(int variant)
    {
        var (w, h) = VillagePieces.FruitSize(variant);
        float yLow = Cy - Ry * 0.35f, yUp = Cy + Ry * 0.45f, seg = Mathf.Tau / Sides, half = Mathf.Cos(seg * 0.5f);
        float dLow = 0.95f * R * half, dUp = 0.85f * R * half, lean = (dLow - dUp) / (yUp - yLow);
        int checkedQuads = 0;
        foreach (var p in VillagePieces.FruitSpots(variant))
        {
            if (p.Y < yLow) continue; // the underside slopes across both quads
            float a = Mathf.Atan2(p.Z, p.X), mid = (Mathf.Floor(Mathf.PosMod(a, Mathf.Tau) / seg) + 0.5f) * seg;
            var n = new Vector3(Mathf.Cos(mid), 0, Mathf.Sin(mid));
            // Geo.Cross: one quad across X (facing Z), one across Z (facing X)
            foreach (var (facing, across) in new[] { (Vector3.Back, Vector3.Right), (Vector3.Right, Vector3.Back) })
            {
                if (Math.Abs(facing.Dot(n)) < Mathf.Cos(Mathf.DegToRad(20))) continue;
                checkedQuads++;
                foreach (var c in new[] { p - across * w - Vector3.Up * h, p + across * w - Vector3.Up * h, p - across * w + Vector3.Up * h, p + across * w + Vector3.Up * h })
                {
                    float gap = (c.Dot(n) + lean * (c.Y - yLow) - dLow) / MathF.Sqrt(1 + lean * lean);
                    Assert.True(gap > UnitSport.Core.ZFight.MaxGap, $"variant {variant}: fruit at {p}, corner {c} {gap * 1000:F1} mm off its flat");
                }
            }
        }
        Assert.True(checkedQuads > 0, "no quad lay along a flat: the test checked nothing");
    }

    [Fact]
    public void The_fruit_spread_round_the_tree()
    {
        var spots = VillagePieces.FruitSpots(3);
        var sectors = spots.Select(p => (int)Math.Floor((Mathf.Atan2(p.Z, p.X) + Mathf.Pi) / (Mathf.Tau / 8)) % 8).Distinct().Count();
        Assert.Equal(8, sectors);
    }
}
