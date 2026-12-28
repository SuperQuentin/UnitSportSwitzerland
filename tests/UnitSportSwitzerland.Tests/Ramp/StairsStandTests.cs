using System.Linq;
using Godot;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.Fleet;
using UnitSport.Airports.Ramp;
using UnitSport.Airports.Traffic;
using UnitSport.Avatar.Fleet;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests.Ramp;

/// <summary>Where stairs stand at an aircraft no bridge reaches (#3154).</summary>
public class StairsStandTests(ITestOutputHelper log)
{
    [Fact]
    public void EveryTypeHasItsOwnStepsOrTheAirportsStairsAtTwoDoors()
    {
        foreach (var t in AircraftTypes.All)
        {
            var doors = RampLayout.StairsDoors(t);
            if (t.OwnStairs) { Assert.Empty(doors); continue; }
            Assert.Equal(2, doors.Length);
            Assert.Equal(0, doors[0]);
            Assert.Equal(t.Doors.Where(d => d.Side > 0).Max(d => d.FromNose), t.Doors[doors[1]].FromNose);
            var kept = RampLayout.Of(t, new RampStand(false, false)).People;
            foreach (int d in doors)
            {
                // (the platform's range, 2.4 to 5.6 m, a hand over the sill)
                Assert.InRange(FleetShape.Of(t).Sill(d).Y + 0.04f, 2.4f, 5.6f);
                Assert.Contains(kept, k => k.At.DistanceTo(RampLayout.StairsRoom(t, d).At) < 0.01f);
            }
        }
    }

    /// <summary>A bridge that cannot reach the aircraft waits at the building, often where the front stairs would stand: there are none then.</summary>
    [Theory, Trait("Reads", "Repo")]
    [InlineData("LSGG")]
    [InlineData("LSZH")]
    [InlineData("CYXU")]
    public void FrontStairsStandClearOfABridgeThatWaits(string code)
    {
        var site = code == "LSGG" ? PlannedTerminals.OwnSite(code) : RampTests.Site(code);
        var bridges = SiteBridges.Of(site);
        int all = 0, hit = 0;
        foreach (var b in bridges.ByStand.Values)
            foreach (var t in AircraftTypes.All.Where(t => !t.OwnStairs && (int)t.Size <= (int)b.Stand.Size))
            {
                var frame = AirFrame.For(t);
                if (bridges.Seconds(b.Stand.Id, frame) != null) continue;
                all++;
                double h = b.Stand.Heading * System.Math.PI / 180, x0 = b.Stand.At.X - System.Math.Sin(h) * frame.Wheelbase, y0 = b.Stand.At.Y - System.Math.Cos(h) * frame.Wheelbase;
                var room = RampLayout.StairsRoom(t, 0);
                bool touches = false;
                for (float s = 0; s <= b.Bridge.Parked.Length; s += 0.5f)
                {
                    var p = b.OnSite(b.Bridge.Rotunda + b.Bridge.Parked.Along * s);
                    double dx = p.X - x0, dy = p.Y - y0;
                    var at = new Vector2((float)(dx * System.Math.Cos(h) - dy * System.Math.Sin(h)), (float)(dx * System.Math.Sin(h) + dy * System.Math.Cos(h)));
                    touches |= room.Touches(new RampBox(at, Vector2.Down, 1.6f, 1.6f), 0);
                }
                Assert.True(!touches || !bridges.RoomForStairs(b.Stand.Id, frame), $"{b.Stand.Id}: {t.Code}'s stairs in the bridge");
                if (bridges.RoomForStairs(b.Stand.Id, frame)) continue;
                hit++;
            }
        log.WriteLine($"{code}: {bridges.ByStand.Count} bridges, {all} pairs of stand and type out of reach, {hit} with the bridge in the way");
    }
}
