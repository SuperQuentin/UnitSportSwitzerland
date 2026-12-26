using UnitSport.Airports.Traffic;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The way of an aircraft with somebody aboard from one airport's climb to another's approach (#2935).</summary>
public class FlightPathTests
{
    private const double Cruise = 230, Ceiling = 10700;
    private static readonly FlightEnd OutOfGeneva = new(46.30, 6.25, 1500, 0.78, 118, 8, 0.12);
    private static readonly FlightEnd IntoZurich = new(47.32, 8.60, 1280, 5.76, 92, -4.7, 0.044);

    private static EcefPos Ecef(in FlightPose p) => Ellipsoid.Wgs84.ToEcef(p.Place);
    private static double Turn(double a, double b) => Math.Abs(Math.IEEERemainder(a - b, 2 * Math.PI));

    /// <summary>It begins and ends exactly as told, and between two moments it goes as far as its speed says, turns and climbs gently.</summary>
    private static void Flies(FlightPath path, FlightEnd from, FlightEnd to, double loops = 0)
    {
        var leg = path.Leg;
        foreach (var (at, end) in new[] { (path.At(leg.Start), from), (path.At(leg.End), to) })
        {
            Assert.InRange(Ecef(at).DistanceTo(Ellipsoid.Wgs84.ToEcef(new Geodetic(end.Lat, end.Lon, end.H))), 0, 0.01);
            Assert.InRange(Turn(at.Heading, end.Heading), 0, 1e-5);
            Assert.InRange(Math.Abs(at.Speed - end.Speed), 0, 1.5);
            Assert.InRange(Math.Abs(at.Climb - end.Climb), 0, 0.01);
            Assert.Equal(end.Pitch, at.Pitch, 6);
        }
        double step = 0.5;
        var last = path.At(leg.Start);
        for (double t = leg.Start + step; t <= leg.End; t += step)
        {
            var p = path.At(t);
            double went = Ecef(p).DistanceTo(Ecef(last)), should = Math.Sqrt(Math.Pow((p.Speed + last.Speed) / 2, 2) + Math.Pow((p.Climb + last.Climb) / 2, 2)) * step;
            Assert.True(Math.Abs(went - should) < should * 0.008 + 0.02, $"{went:0.00} m instead of {should:0.00} at {t - leg.Start:0.0} s of {leg.End - leg.Start:0}");
            Assert.True(Turn(p.Heading, last.Heading) < 0.03 || Math.Abs(p.Lat) > 80, $"turns {Turn(p.Heading, last.Heading):0.000} rad at once at {t - leg.Start:0} s");
            Assert.True(Math.Abs(p.Bank - last.Bank) < 0.06 && Math.Abs(p.Bank) < 0.75, $"bank {last.Bank:0.00} to {p.Bank:0.00} at {t - leg.Start:0} s");
            Assert.True(Math.Abs(p.Pitch - last.Pitch) < 0.02 && Math.Abs(p.Climb - last.Climb) < 2, $"pitch {last.Pitch:0.000} to {p.Pitch:0.000}, climb {last.Climb:0.0} to {p.Climb:0.0} at {t - leg.Start:0} s");
            last = p;
        }
    }

    [Fact]
    public void GenevaToZurichTakesHalfAnHourAndEndsOnTheApproach()
    {
        var path = FlightPath.Find(OutOfGeneva, IntoZurich, 1000, 0, Cruise, Ceiling);
        Flies(path, OutOfGeneva, IntoZurich);
        Assert.InRange((path.Leg.End - path.Leg.Start) / 60, 14, 35);
        Assert.InRange(path.Length / 1000, 205, 260);
        Assert.InRange(path.Cruise, 5000, Ceiling);
    }

    [Theory]
    [InlineData(47.46, 8.55, 1)]
    [InlineData(43.66, 7.21, 2)]     // Nice, over the Alps
    [InlineData(40.64, -73.78, 3)]   // New York
    [InlineData(-33.95, 151.18, 4)]  // Sydney
    [InlineData(1.36, 103.99, 5)]    // Singapore
    [InlineData(64.13, -21.94, 6)]   // Keflavik
    [InlineData(46.55, 6.62, 7)]     // so near that it has to go round
    public void AnyPlaceOnEarthIsReachedFromAnyHeading(double lat, double lon, int seed)
    {
        var rng = new Random(seed);
        for (int i = 0; i < 6; i++)
        {
            var from = OutOfGeneva with { Heading = rng.NextDouble() * 6.28 };
            var to = IntoZurich with { Lat = lat, Lon = lon, Heading = rng.NextDouble() * 6.28 - 3 };
            var path = FlightPath.Find(from, to, 5e8, 0, Cruise, Ceiling);
            Flies(path, from, to);
        }
    }

    [Fact]
    public void ALaterSlotIsFlownSlowerAndThenInCircles()
    {
        double soonest = FlightPath.Soonest(OutOfGeneva, IntoZurich, 1000, Cruise, Ceiling);
        foreach (double later in new[] { 60, 300, 900, 1800, 3600 })
        {
            var path = FlightPath.Find(OutOfGeneva, IntoZurich, 1000, soonest + later, Cruise, Ceiling);
            Assert.Equal(soonest + later, path.Leg.End, 6);
            Flies(path, OutOfGeneva, IntoZurich);
            Assert.True(path.CruiseSpeed > 85, $"{path.CruiseSpeed:0} m/s with {path.Leg.Loops} circles");
            if (later != 900) Assert.Equal(later > 1000, path.Leg.Loops > 0);
        }
    }

    [Fact]
    public void AnotherWayFromTheMiddleOfAFlightGoesOnWhereItIs()
    {
        var path = FlightPath.Find(OutOfGeneva, IntoZurich, 0, 0, Cruise, Ceiling);
        // on the climb, high up, and in the last turn
        foreach (double part in new[] { 0.02, 0.4, 0.7, 0.93 })
        {
            double at = path.Leg.End * part;
            var here = path.EndAt(at);
            var other = IntoZurich with { Lat = 47.60, Lon = 8.45, Heading = 2.4 };
            Flies(FlightPath.Find(here, other, at, 0, Cruise, Ceiling), here, other);
        }
    }

    [Fact]
    public void AMountainInTheWayIsFlownRound()
    {
        // a wall right behind the first turn
        double? Ground(double lat, double lon) => lat < 46.27 && lon > 6.0 ? 4000 : 400;
        var from = OutOfGeneva with { Heading = 0 };
        var to = IntoZurich with { Lat = 45.6, Lon = 5.0 };
        var blind = FlightPath.Find(from, to, 0, 0, Cruise, Ceiling);
        var seeing = FlightPath.Find(from, to, 0, 0, Cruise, Ceiling, Ground);
        Flies(seeing, from, to);
        Assert.True(seeing.Clears(Ground) >= Math.Max(0, blind.Clears(Ground)));
    }

    [Fact]
    public void EveryPeerWorksOutTheSameFromWhatItIsTold()
    {
        var path = FlightPath.Find(OutOfGeneva, IntoZurich, 1.8e9 + 0.123, 0, Cruise, Ceiling);
        var told = System.Text.Json.JsonSerializer.Deserialize<FlightLeg>(System.Text.Json.JsonSerializer.Serialize(path.Leg))!;
        var other = FlightPath.Of(told)!;
        for (double t = path.Leg.Start; t < path.Leg.End + 60; t += 77.7) Assert.Equal(path.At(t), other.At(t));
    }

    [Fact]
    public void AfterItsEndItGoesStraightOn()
    {
        var path = FlightPath.Find(OutOfGeneva, IntoZurich, 0, 0, Cruise, Ceiling);
        var (a, b) = (path.At(path.Leg.End), path.At(path.Leg.End + 10));
        Assert.InRange(Ecef(a).DistanceTo(Ecef(b)), 900, 940);
        Assert.InRange(Turn(a.Heading, b.Heading), 0, 0.01);
    }
}
