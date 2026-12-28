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
            // touching the crown and seen: the centre at most its own width inside the surface, and never out past it
            // (on the underside, where the surface slopes, the fruit's top is at or inside the crown)
            float inner = Surface(p.Y, a) - 2 * w;
            float outer = p.Y >= Cy - Ry * 0.35f ? Surface(p.Y, a) : Surface(p.Y + h, a);
            Assert.True(r >= inner - 0.01f && r <= outer + 0.01f, $"fruit at {p}: {r:F2} m out, the crown {inner + 2 * w:F2} m");
        }
    }

    [Fact]
    public void The_fruit_spread_round_the_tree()
    {
        var spots = VillagePieces.FruitSpots(3);
        var sectors = spots.Select(p => (int)Math.Floor((Mathf.Atan2(p.Z, p.X) + Mathf.Pi) / (Mathf.Tau / 8)) % 8).Distinct().Count();
        Assert.Equal(8, sectors);
    }
}
