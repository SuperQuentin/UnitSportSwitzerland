using Godot;
using UnitSport.Terrain;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>A door among its wall's windows (#3267): centred on one, and none left cut in half beside its frame.</summary>
public class DoorWindowsTests
{
    // a 16 m wall of five 3.2 m columns, windows without shutters
    private static readonly DoorWindows.Columns Wall = new(10f, 3.2f, 5, 0.30f, 0.70f);

    [Fact]
    public void A_door_goes_to_the_nearest_windows_axis()
    {
        var places = DoorWindows.Places([Wall], 14.0f, 1.0f, 4f);
        Assert.Equal(14.8f, places[0], 3);      // the second column's middle
        Assert.Equal(11.6f, places[1], 3);
        Assert.All(places, p => Assert.True(MathF.Abs(p - 14f) <= 4f));
        Assert.Empty(DoorWindows.Places([], 14f, 1f, 4f));
    }

    [Fact]
    public void A_wide_door_takes_a_pier_only_where_it_touches_no_window()
    {
        // 1.92 m of wall between two windows: 1.6 m and its frame fit, 2 m do not
        Assert.Equal(13.2f, DoorWindows.Places([Wall], 13.3f, 1.6f, 4f)[0], 3);
        Assert.Equal(14.8f, DoorWindows.Places([Wall], 13.3f, 2.0f, 4f)[0], 3);
        // folded shutters leave no such pier
        Assert.Equal(14.8f, DoorWindows.Places([Wall with { Lo = 0.1f, Hi = 0.9f }], 13.3f, 1.6f, 4f)[0], 3);
    }

    // a door 1 m wide and 2.1 m high, its middle at u, on a storey 3 m high
    private static DoorWindows.InGrid Door(float u, float width = 1f)
    {
        float f = width / 2 + DoorWindows.Jamb, o = width / 2 + DoorWindows.Jamb / 2;
        return new(u - f, u + f, 0f, 2.22f / 3, u - o, u + o, 2.16f / 3);
    }

    private static bool Hidden(List<(float U0, float U1, float V0, float V1)> patches, DoorWindows.InGrid d, float u, float v) =>
        u > d.U0 && u < d.U1 && v < d.V1 || patches.Any(p => u >= p.U0 && u <= p.U1 && v >= p.V0 && v <= p.V1);

    [Fact]
    public void No_window_the_frame_touches_is_left_cut()
    {
        for (float width = 0.9f; width < 4f; width += 0.35f)
            for (float at = 1.7f; at < 14.3f; at += 0.05f)
            {
                var d = Door(at, width);
                var patches = DoorWindows.Patches(d, 3.2f, 0.30f, 0.70f, (float.MinValue, float.MaxValue));
                for (int c = 0; c < 5; c++)
                {
                    var seen = new List<bool>();
                    for (int i = 0; i <= 8; i++)
                        for (int j = 0; j <= 4; j++)
                            seen.Add(!Hidden(patches, d, (c + 0.30f + 0.05f * i) * 3.2f, 0.32f + 0.11f * j));
                    Assert.True(seen.All(s => s) || !seen.Any(s => s), $"a {width} m door at {at}: window {c} shows in part");
                }
                // and the door's own opening stays free
                Assert.DoesNotContain(patches, p => p.U0 < at && p.U1 > at && p.V0 < 2.1f / 3);
            }
    }

    [Fact]
    public void A_patch_stops_at_another_shops_glass()
    {
        var patches = DoorWindows.Patches(Door(4.8f), 3.2f, 0.30f, 0.70f, (3.7f, float.MaxValue));
        Assert.NotEmpty(patches);
        Assert.All(patches, p => Assert.True(p.U0 >= 3.7f));
    }

    [Fact]
    public void A_wall_triangle_is_cut_to_the_patch_and_keeps_its_grid()
    {
        (Vector3, Vector2) At(float u, float v) => (new Vector3(u / 1.1f, v * 3f, 7f), new Vector2(u, v));
        float area = 0;
        foreach (var (b, c) in new[] { (At(6.4f, 0f), At(6.4f, 2f)), (At(6.4f, 2f), At(0f, 2f)) })
        {
            var poly = DoorWindows.Clip(At(0f, 0f), b, c, (3.2f, 4.2f, 0.02f, 0.98f));
            foreach (var (p, uv) in poly)
            {
                Assert.InRange(uv.X, 3.2f - 1e-4f, 4.2f + 1e-4f);
                Assert.True(p.DistanceTo(new Vector3(uv.X / 1.1f, uv.Y * 3f, 7f)) < 1e-3f);
            }
            for (int k = 1; k + 1 < poly.Count; k++) area += (poly[k].P - poly[0].P).Cross(poly[k + 1].P - poly[0].P).Length() / 2;
        }
        Assert.Equal(1f / 1.1f * 0.96f * 3f, area, 2);
    }
}
