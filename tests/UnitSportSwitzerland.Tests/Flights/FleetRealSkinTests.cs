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
                var (a, cy, up, down) = k.RealSection(z);
                float h = Mathf.Clamp((y - cy) / (y > cy ? up : down), -1f, 1f);
                Assert.True(a * Mathf.Sqrt(1f - h * h) >= k.InnerX(z, y) + 0.03f, $"{code}: the skin is in the cabin at {z:0.0}, {y:0.0}");
            }
    }

    [Theory, MemberData(nameof(Types))]
    public void TheCrownIsRaisedALittleOnly(string code)
    {
        var k = new FleetShape(AircraftTypes.For(code)!);
        float most = 0f, where = 0f;
        for (float d = 0.2f; d < k.NoseLength; d += 0.05f)
        {
            var (_, cy, up, _) = k.RealSection(k.NoseZ - d);
            float more = cy + up - k.Lift(k.NoseZ - d) - (k.CentreY + k.HalfH * k.Nose.At(k.Nose.Top, d / k.NoseScale));
            if (more > most) (most, where) = (more, d);
        }
        Assert.True(most < (k.T.Walkable ? 0.25f : 0.001f), $"{code}: the crown is {most:0.00} m over the photo's, {where:0.0} m behind the nose");
    }

    [Theory, MemberData(nameof(Types))]
    public void ADoorsInsideIsInTheSkin(string code)
    {
        var k = new FleetShape(AircraftTypes.For(code)!);
        if (!k.T.Walkable) return;
        for (int i = 0; i < k.T.Doors.Length; i++)
            for (float z = k.Door(i).Z - k.T.DoorWidth / 2; z <= k.Door(i).Z + k.T.DoorWidth / 2; z += 0.1f)
                for (int row = k.DoorFrom; row <= k.DoorTo + 1; row++)
                {
                    var on = k.In(z, k.H[row], 1);
                    var (a, cy, up, down) = k.RealSection(z);
                    float h = Mathf.Clamp((on.Y - cy) / (on.Y > cy ? up : down), -1f, 1f), skin = a * Mathf.Sqrt(1f - h * h);
                    Assert.True(on.X < skin, $"{code} door {i}: its inside at {z:0.0}, {on.Y:0.00} is {on.X:0.00} out, the skin {skin:0.00}");
                }
    }

    [Theory, MemberData(nameof(Types))]
    public void ADoorsSillIsOnTheSkin(string code)
    {
        var k = new FleetShape(AircraftTypes.For(code)!);
        for (int i = 0; i < k.T.Doors.Length; i++)
        {
            var (z, side) = k.Door(i);
            // at the tail the hull rises, in the other styles' model too
            var sill = i < 2 ? k.Sill(i) : k.Out(z, k.H[k.DoorFrom], (int)-side);
            var on = k.RealOut(z, side * Mathf.Acos(Mathf.Clamp(k.H[k.DoorFrom], -1f, 1f)));
            // the wide ones nobody walks in are wider there than the other styles' model: a bridge's end goes a little into them, never short of them
            float further = Mathf.Abs(on.X) - Mathf.Abs(sill.X), most = k.T.Walkable ? 0.12f : 0.32f;
            Assert.True(Mathf.Abs(on.Y - sill.Y) < 0.12f && further > -0.12f && further < most && on.X * sill.X < 0f, $"{code} door {i}: {on} beside {sill}");
        }
    }

    [Theory, MemberData(nameof(Types))]
    public void TheNoseIsOneCurveInsideItsLength(string code)
    {
        var k = new FleetShape(AircraftTypes.For(code)!);
        float top = float.MinValue, wide = 0f;
        for (float d = 0f; d < 1.1f * k.NoseLength; d += 0.05f)
        {
            var (a, cy, up, down) = k.RealSection(k.NoseZ - d);
            float lift = k.Lift(k.NoseZ - d);
            Assert.True(cy + up - lift >= top - 0.004f && a >= wide - 0.004f, $"{code}: the nose narrows again at {d:0.00}");
            Assert.True(a <= k.HalfW + 0.001f && cy + up - lift <= k.TopY + 0.02f && cy - down - lift >= k.BellyY - 0.02f, $"{code}: the nose bulges at {d:0.00}");
            (top, wide) = (cy + up - lift, a);
        }
    }
}
