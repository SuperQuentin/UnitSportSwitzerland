using UnitSport.Airports.Bridges;
using UnitSport.Airports.Traffic;
using Xunit;

namespace UnitSportSwitzerland.Tests.Traffic;

public class AircraftTrackTests
{
    private static AircraftSample S(double t, float x, float v, TrafficLook look = TrafficLook.None) => new(t, x, 0, 0, v, 0, 0, 0, 0, 0, look, 0.3f, 2);

    [Fact]
    public void Between_two_samples_place_and_speed_are_kept()
    {
        var t = new AircraftTrack();
        // from 10 m/s, braking at 2 m/s²: 0.5 s later 4.75 m on, at 9 m/s
        t.Add(S(100, 0, 10));
        t.Add(S(100.5, 4.75f, 9));
        var m = t.At(100.25);
        Assert.Equal(10 * 0.25 - 0.0625, m.X, 3);
        Assert.Equal(9.5, m.Vx, 3);
        Assert.Equal(4.75, t.At(100.5).X, 3);
    }

    [Fact]
    public void A_heading_turns_the_short_way()
    {
        var t = new AircraftTrack();
        t.Add(S(0, 0, 0) with { Heading = 3.1f });
        t.Add(S(1, 0, 0) with { Heading = -3.1f });
        Assert.True(Math.Abs(t.At(0.5).Heading) > 3.1);
    }

    [Fact]
    public void With_no_news_it_goes_on_a_little_and_then_stands()
    {
        var t = new AircraftTrack();
        t.Add(S(0, 0, 10));
        Assert.Equal(10, t.At(1).X, 3);
        Assert.Equal(t.At(3).X, t.At(30).X, 3);
    }

    [Fact]
    public void One_that_stood_does_not_creep_toward_the_next_sample()
    {
        var t = new AircraftTrack();
        t.Add(S(0, 0, 0));
        t.Add(S(60, 0.5f, 1));
        Assert.Equal(0, t.At(50).X);
        Assert.Equal(0.5, t.At(60).X, 3);
    }

    [Fact]
    public void One_at_rest_is_so_until_something_new_is_said()
    {
        var t = new AircraftTrack();
        Assert.False(t.Rests(0));
        t.Add(S(0, 0, 10));
        Assert.False(t.Rests(1));
        t = new AircraftTrack();
        t.Add(S(10, 5, 0));
        Assert.False(t.Rests(9));
        Assert.True(t.Rests(10));
        int said = t.Changes;
        // the same again is nothing new, its lamps or its moving off are
        t.Add(S(13, 5, 0));
        Assert.True(t.Rests(14));
        Assert.Equal(said, t.Changes);
        t.Add(S(16, 5, 0, TrafficLook.Beacon));
        Assert.False(t.Rests(14));
        Assert.NotEqual(said, t.Changes);
        Assert.True(t.At(17) is { X: 5, Look: TrafficLook.Beacon } && t.Rests(17));
        said = t.Changes;
        t.Add(S(30, 6, 1, TrafficLook.Beacon));
        Assert.False(t.Rests(18));
        Assert.NotEqual(said, t.Changes);
        // one that comes to its stand rests once it is there, though it is never told of again
        t = new AircraftTrack();
        t.Add(S(10, 5, 2));
        t.Add(S(11, 6, 0));
        t.At(10.5);
        Assert.False(t.Rests(10.5));
        t.At(12);
        Assert.True(t.Rests(12));
    }

    [Fact]
    public void Samples_that_come_late_or_twice_are_put_in_order()
    {
        var t = new AircraftTrack();
        t.Add(S(0, 0, 10));
        t.Add(S(1, 10, 10));
        t.Add(S(0.5, 5, 10));
        t.Add(S(0.5, 5, 10));
        Assert.Equal(2.5, t.At(0.25).X, 3);
        Assert.Equal(7.5, t.At(0.75).X, 3);
    }

    [Fact]
    public void The_wire_keeps_what_is_drawn()
    {
        var s = new AircraftSample(1_800_000_000.25, -14321.5f, 812.25f, 640.5f, -71.3f, 22.1f, -3.4f, -2.9f, 0.13f, -0.4f, TrafficLook.GearDown | TrafficLook.Airborne, 0.5f, 5);
        var list = new List<(ushort, AircraftSample)> { (7, s), (60000, s with { T = s.T + 1.5, X = 3 }) };
        var got = new List<(ushort Number, AircraftSample S)>();
        Assert.True(AircraftWire.Read(AircraftWire.Write(3, 9, list, 0, 2), out byte airport, out byte epoch, got));
        Assert.Equal((3, 9, 2), (airport, epoch, got.Count));
        Assert.Equal(60000, got[1].Number);
        Assert.Equal(s.T + 1.5, got[1].S.T, 6);
        var r = got[0].S;
        Assert.Equal(s.T, r.T);
        Assert.Equal((s.X, s.Y, s.H, s.Look, s.Flaps), (r.X, r.Y, r.H, r.Look, r.Flaps));
        Assert.True(Math.Abs(s.Vx - r.Vx) < 0.003 && Math.Abs(s.Heading - r.Heading) < 1e-4 && Math.Abs(s.Pitch - r.Pitch) < 1e-4 && Math.Abs(s.Spool - r.Spool) < 0.003);
        Assert.False(AircraftWire.Read(new byte[5], out _, out _, got));
        Assert.False(AircraftWire.Read(AircraftWire.Write(3, 9, list, 0, 2).AsSpan(0, 40), out _, out _, got));
    }

    [Fact]
    public void Cards_are_read_back()
    {
        AircraftCard[] cards = [new(1, "A20N", "SWR", "SWR12A"), new(2, "CRJ2", "", "XYZ\t7", new BridgeOrder(1815991234.25, true)), new(3, "A320", "", "", new BridgeOrder(12.5, false))];
        // A server on a French machine writes what every client can read (#3139).
        var before = System.Globalization.CultureInfo.CurrentCulture;
        string text;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("fr-FR");
            text = AircraftWire.WriteCards(cards);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
        var got = AircraftWire.ReadCards(text);
        Assert.Equal(cards[0], got[0]);
        Assert.Equal(cards[1] with { Callsign = "XYZ 7" }, got[1]);
        Assert.Equal(cards.Select(c => c.Bridge), got.Select(c => c.Bridge));
    }
}
