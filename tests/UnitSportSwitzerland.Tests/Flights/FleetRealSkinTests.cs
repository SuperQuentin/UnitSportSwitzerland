using Godot;
using UnitSport.Airports.Fleet;
using UnitSport.Avatar.Fleet;
using Xunit;

namespace UnitSport.Tests.Flights;

/// <summary>The realistic styles' smooth skin (#3351) goes round the same cabin, doors and ends as the other styles' model.</summary>
public class FleetRealSkinTests
{
    public static TheoryData<string> Types()
    {
        var all = new TheoryData<string>();
        foreach (var t in AircraftTypes.All) all.Add(t.Code);
        return all;
    }

    [Theory, MemberData(nameof(Types))]
    public void TheSkinIsRoundTheCabin(string code)
    {
        var k = new FleetShape(AircraftTypes.For(code)!);
        if (!k.T.Walkable) return;
        for (float z = k.Cabin.Rear; z <= k.Cabin.Front; z += 0.1f)
            for (float y = k.Floor + k.Lift(z); y < k.Cabin.Ceiling; y += 0.1f)
            {
                var (a, cy, b) = k.RealSection(z);
                float h = (y - cy) / b;
                Assert.True(a * Mathf.Sqrt(1f - h * h) >= k.InnerX(z, y) + 0.03f, $"{code}: the skin is in the cabin at {z:0.0}, {y:0.0}");
            }
    }

    [Theory, MemberData(nameof(Types))]
    public void ADoorsSillIsOnTheSkin(string code)
    {
        var k = new FleetShape(AircraftTypes.For(code)!);
        for (int i = 0; i < k.T.Doors.Length; i++)
        {
            var (z, side) = k.Door(i);
            var sill = k.Sill(i);
            var on = k.RealOut(z, side * Mathf.Acos(Mathf.Clamp(k.H[k.DoorFrom], -1f, 1f)));
            Assert.True(new Vector2(-on.X - sill.X, on.Y - sill.Y).Length() < 0.12f, $"{code} door {i}: {on} beside {sill}");
        }
    }

    [Theory, MemberData(nameof(Types))]
    public void TheNoseIsOneCurveInsideItsLength(string code)
    {
        var k = new FleetShape(AircraftTypes.For(code)!);
        float top = float.MinValue, wide = 0f;
        for (float d = 0f; d < 1.1f * k.NoseLength; d += 0.05f)
        {
            var (a, cy, b) = k.RealSection(k.NoseZ - d);
            float lift = k.Lift(k.NoseZ - d);
            Assert.True(cy + b - lift >= top - 0.004f && a >= wide - 0.004f, $"{code}: the nose narrows again at {d:0.00}");
            Assert.True(a <= k.HalfW + 0.001f && cy + b - lift <= k.TopY + 0.02f && cy - b - lift >= k.BellyY - 0.02f, $"{code}: the nose bulges at {d:0.00}");
            (top, wide) = (cy + b - lift, a);
        }
    }
}
