using System;
using System.Linq;
using UnitSport.Terrain.Format;
using UnitSport.World.Ropeways;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>When a lift is heard (#3383): its doors, bell and pylons, in step with the carriers one sees.</summary>
public class LiftCuesTests
{
    private static RopewayLine Line(RopewayKind kind)
    {
        bool cable = kind == RopewayKind.CableCar;
        var line = new RopewayLine(cable ? RopewayKind.Gondola : kind, [0, 0, 0, 0], [0, 300, 700, 1200], [1000, 1100, 1200, 1400]);
        if (cable) line.Apply(new RopewayInfo(0, 0, 0, 1200, "cable_car", 0, 0, null, ""));
        return line;
    }

    [Theory]
    [InlineData(RopewayKind.Gondola)]
    [InlineData(RopewayKind.CableCar)]
    public void A_door_is_heard_as_it_starts_to_move(RopewayKind kind)
    {
        var line = Line(kind);
        var doors = LiftCues.Of(line).Where(c => c.Sound is LiftSound.DoorsOpen or LiftSound.DoorsShut).ToArray();
        Assert.Equal(4, doors.Length);
        foreach (var cue in doors)
        {
            float before = line.Profile.Doors(cue.T - 0.05), after = line.Profile.Doors(cue.T + 0.3);
            if (cue.Sound == LiftSound.DoorsOpen) Assert.True(before < 0.05f && after is > 0.1f and < 0.5f, $"{cue}: {before} {after}");
            else Assert.True(before > 0.95f && after is < 0.9f and > 0.5f, $"{cue}: {before} {after}");
        }
    }

    [Theory]
    [InlineData(RopewayKind.Chair)]
    [InlineData(RopewayKind.Gondola)]
    [InlineData(RopewayKind.CableCar)]
    public void A_pylon_rattles_when_a_carrier_is_at_it(RopewayKind kind)
    {
        var line = Line(kind);
        var cues = LiftCues.Of(line).Where(c => c.Sound == LiftSound.Sheaves).ToArray();
        Assert.Equal(4, cues.Length);
        foreach (var cue in cues)
        {
            var (s, side, _) = RopewayMotion.Carrier(line, 0, cue.T);
            Assert.Equal(cue.S, s, 1);
            if (!line.Shuttle) Assert.Equal(cue.OnSide, side);
        }
    }

    [Fact]
    public void A_cable_cars_bell_rings_just_before_it_leaves()
    {
        var line = Line(RopewayKind.CableCar);
        var bells = LiftCues.Of(line).Where(c => c.Sound == LiftSound.Bell).ToArray();
        Assert.Equal(2, bells.Length);
        foreach (var bell in bells)
        {
            Assert.Equal(0f, RopewayMotion.Speed(line, 0, bell.T), 3);
            Assert.True(RopewayMotion.Speed(line, 0, bell.T + LiftCues.BellBefore + 1) > 0);
        }
    }

    [Fact]
    public void Each_carrier_is_heard_once_and_a_stopped_lift_not_at_all()
    {
        var line = Line(RopewayKind.Chair);
        var cue = LiftCues.Of(line)[0];
        double t = 1000, interval = line.Profile.Interval;
        Assert.Equal(7, LiftCues.Count(line, cue, t + 7 * interval) - LiftCues.Count(line, cue, t));
        Assert.Equal(LiftCues.Count(line, cue, t), LiftCues.Count(line, cue, t));
    }
}
