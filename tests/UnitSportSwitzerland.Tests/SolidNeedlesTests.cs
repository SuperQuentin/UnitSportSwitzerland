using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>A loaded solid's needle (#3465): dropped, the body lowered onto where its tip was seated; nothing else changes.</summary>
public class SolidNeedlesTests
{
    /// <summary>A box in tile terms (y up) from <paramref name="y0"/>, its walls cut into strips, plus whatever <paramref name="extra"/> adds.</summary>
    private static Building Solid(float y0, float h, Action<List<float>>? extra = null, float slope = 0)
    {
        var t = new List<float>();
        void Tri(params float[] p) => t.AddRange(p);
        float Y(float x) => y0 + slope * x;
        for (int i = 0; i < 20; i++)
        {
            float a = i * 2f, b = a + 2f;
            foreach (float z in new[] { 0f, 30f })
            {
                Tri(a, Y(a), z, b, Y(b), z, b, Y(b) + h, z);
                Tri(a, Y(a), z, b, Y(b) + h, z, a, Y(a) + h, z);
            }
        }
        Tri(0, Y(0) + h, 0, 40, Y(40) + h, 0, 40, Y(40) + h, 30);
        Tri(0, Y(0) + h, 0, 40, Y(40) + h, 30, 0, Y(0) + h, 30);
        extra?.Invoke(t);
        var arr = t.ToArray();
        float lo = float.MaxValue, hi = float.MinValue;
        for (int k = 1; k < arr.Length; k += 3) { lo = MathF.Min(lo, arr[k]); hi = MathF.Max(hi, arr[k]); }
        return new Building { Kind = BuildingKind.Commercial, Egid = 1015850, MinY = lo, MaxY = hi, Triangles = arr };
    }

    /// <summary>What the leaf holds of the Meyrin tower: seated on its needle's tip at 480, the body 160 m up.</summary>
    private static void Needle(List<float> t)
    {
        for (float y = 640; y > 480; y -= 53.3f)
        {
            float lo = MathF.Max(480, y - 53.3f);
            t.AddRange([5, y, 5, 5, lo, 5, 5.02f, lo, 5]);
            t.AddRange([5, y, 5, 5.02f, lo, 5, 5.02f, y, 5]);
        }
    }

    [Fact]
    public void The_tower_comes_down_onto_its_ground_without_its_needle()
    {
        var hung = Solid(640, 33, Needle);
        var b = SolidNeedles.Trim(hung);
        Assert.NotSame(hung, b);
        Assert.Equal(480, b.MinY, 2);
        Assert.Equal(513, b.MaxY, 2);
        Assert.Equal(Solid(640, 33).TriangleCount, b.TriangleCount);
        Assert.Equal(hung.Egid, b.Egid);
    }

    [Fact]
    public void A_building_without_a_needle_is_the_same_object()
    {
        var plain = Solid(400, 60);
        Assert.Same(plain, SolidNeedles.Trim(plain));
        // on a steep slope its walls reach 40 m lower at one end: no needle, they are wide
        var slope = Solid(400, 20, slope: 1f);
        Assert.Same(slope, SolidNeedles.Trim(slope));
    }

    [Fact]
    public void A_narrow_tall_pilaster_standing_on_the_ground_stays()
    {
        var b = Solid(400, 80, t =>
        {
            t.AddRange([10, 400, 0, 10.3f, 400, 0, 10.3f, 480, 0]);
            t.AddRange([10, 400, 0, 10.3f, 480, 0, 10, 480, 0]);
        });
        Assert.Same(b, SolidNeedles.Trim(b));
    }
}
