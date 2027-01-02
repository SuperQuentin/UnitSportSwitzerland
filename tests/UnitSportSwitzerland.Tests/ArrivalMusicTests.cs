using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Adventure.Places;
using UnitSport.Audio;
using UnitSport.Audio.Arrival;
using UnitSport.Core;
using UnitSport.Terrain.Format;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests;

/// <summary>When the arrival music may start (#3295).</summary>
public class ArrivalTriggerTests
{
    private static GlobalPos Spot(double east, double alt) => GlobalPos.FromLv95(2_600_000 + east, 1_200_000, alt);

    /// <summary>Walks east at <paramref name="speed"/> m/s, climbing <paramref name="climb"/> per metre; true if it was ever ready.</summary>
    private static bool Walk(ArrivalTrigger t, ref (double Time, double E, double Alt) at, double metres, double climb = 0,
        bool counts = true, double speed = 3)
    {
        bool ready = false;
        for (double d = 0; d < metres; d += speed)
        {
            at = (at.Time + 1, at.E + speed, at.Alt + climb * speed);
            ready |= t.Step(new ArrivalSample(at.Time, Spot(at.E, at.Alt), counts));
        }
        return ready;
    }

    [Fact]
    public void A_climb_is_an_effort()
    {
        var t = new ArrivalTrigger();
        var at = (0.0, 0.0, 500.0);
        Assert.False(Walk(t, ref at, 600, 0.2));   // 120 m up
        Assert.True(Walk(t, ref at, 200, 0.2));
    }

    [Fact]
    public void A_long_way_is_an_effort_and_a_short_bumpy_one_is_not()
    {
        var t = new ArrivalTrigger();
        var at = (0.0, 0.0, 500.0);
        bool ready = false;
        for (int i = 0; i < 100; i++) ready |= Walk(t, ref at, 6, i % 2 == 0 ? 0.3 : -0.3);   // 600 m of bumps under 2 m
        Assert.False(ready);
        Assert.Equal(0, t.Climbed);
        Assert.True(Walk(t, ref at, 1000));
    }

    [Fact]
    public void Once_in_the_cooldown()
    {
        var t = new ArrivalTrigger();
        var at = (0.0, 0.0, 500.0);
        Assert.True(Walk(t, ref at, 1600));
        t.Played(at.Item1);
        Assert.False(Walk(t, ref at, 1800));   // 10 minutes
        Assert.True(Walk(t, ref at, 600));     // past 12
    }

    [Fact]
    public void A_teleport_starts_the_effort_again()
    {
        var t = new ArrivalTrigger();
        var at = (0.0, 0.0, 500.0);
        Walk(t, ref at, 1400);
        at = (at.Item1, at.Item2 + 5000, at.Item3);
        Assert.False(Walk(t, ref at, 200));
        Assert.True(t.Covered < 250);
        t.Reset();   // the teleporter's own word
        Assert.False(Walk(t, ref at, 100));
    }

    [Fact]
    public void Vehicles_and_lifts_do_not_count()
    {
        var t = new ArrivalTrigger();
        var at = (0.0, 0.0, 500.0);
        Walk(t, ref at, 1000);
        Assert.False(Walk(t, ref at, 3000, 0.1, counts: false, speed: 20));
        Assert.Equal(0, t.Climbed);
        Assert.Equal(0, t.Covered);
        Assert.False(Walk(t, ref at, 300));
    }

    [Fact]
    public void A_crest_opens_the_view_and_a_slope_or_a_flat_does_not()
    {
        (double, double) east = (1, 0);
        double Hill(double e, double n, double at) => Height(e + at, n) - Height(at, 0);
        static double Height(double e, double n)
        {
            double r = Math.Sqrt(e * e + n * n);
            return r < 500 ? 85 * (1 + Math.Cos(Math.PI * r / 500)) : 0;
        }
        Assert.True(ArrivalView.Opens((e, n) => Hill(e, n, 0), east));        // the top
        Assert.False(ArrivalView.Opens((e, n) => Hill(e, n, 0), east, (_, _) => true));  // in a forest or a street
        Assert.True(ArrivalView.Opens((e, n) => Hill(e, n, 0), east, (_, north) => north > 0.7)); // one side walled
        Assert.False(ArrivalView.Opens((e, n) => Hill(e, n, -250), east));    // halfway up
        Assert.False(ArrivalView.Opens((e, n) => Hill(e, n, 250), east));     // halfway down
        Assert.False(ArrivalView.Opens((_, _) => 0, east));                    // flat
        Assert.False(ArrivalView.Opens((e, _) => Math.Sin(e / 20) * 3, east)); // bumps
        Assert.False(ArrivalView.Opens((_, _) => null, east));                 // nothing loaded
    }

    [Fact]
    public void A_pass_or_a_viewpoint_is_an_arrival_and_names_the_title()
    {
        static Poi Of(PoiKind kind, string name, PoiFlags flags) =>
            new(new PoiRecord { Kind = kind, Name = name, Flags = flags, E = 2_600_000, N = 1_200_000, Elevation = 2106, Canton = "VS" });
        var pass = Of(PoiKind.Pass, "Col du Test", PoiFlags.Named);
        var chapel = Of(PoiKind.Chapel, "A Chapel", PoiFlags.Named);
        Assert.True(ArrivalPlaces.IsArrival(pass, Spot(30, 2100)));
        Assert.False(ArrivalPlaces.IsArrival(pass, Spot(300, 2100)));
        Assert.False(ArrivalPlaces.IsArrival(chapel, Spot(0, 2106)));
        Assert.True(ArrivalPlaces.IsArrival(Of(PoiKind.LookoutTower, "A Tower", PoiFlags.Named), Spot(20, 2106)));
        var found = ArrivalPlaces.Nearest(new[] { chapel, pass }, Spot(100, 2100));
        Assert.Same(pass, found);
        Assert.Equal(("Col du Test", AtlasFacts.Num(2106) + " m"), ArrivalPlaces.Title(found, 2100));
        Assert.Equal(("", "640 m"), ArrivalPlaces.Title(null, 640.2));
    }

    [Fact]
    public void A_view_below_a_summit_ahead_is_not_the_arrival()
    {
        static Poi Peak(string name, PoiKind kind, double east, float elevation, PoiFlags flags = PoiFlags.Named) =>
            new(new PoiRecord { Kind = kind, Name = name, Flags = flags, E = 2_600_000 + east, N = 1_200_000, Elevation = (short)elevation, Canton = "VS" });
        var summit = Peak("Summit", PoiKind.Peak, 500, 2344);
        var at = Spot(0, 2292);
        Assert.True(ArrivalPlaces.StillBelow(new[] { summit }, at, (1, 0)));
        Assert.False(ArrivalPlaces.StillBelow(new[] { summit }, at, (-1, 0)));            // behind
        Assert.False(ArrivalPlaces.StillBelow(new[] { summit }, Spot(0, 2340), (1, 0)));  // as good as up
        Assert.False(ArrivalPlaces.StillBelow(new[] { Peak("Far", PoiKind.Peak, 1600, 2600) }, at, (1, 0)));
        // beside the summit, the station's viewpoint is nearer: the summit still names the title
        var station = Peak("Station", PoiKind.CableCarStation, 20, 2348, PoiFlags.Viewpoint);
        var near = Peak("Near", PoiKind.Peak, 30, 2344);
        Assert.Same(near, ArrivalPlaces.Nearest(new[] { station, near }, Spot(0, 2340)));
        Assert.Same(near, ArrivalPlaces.Nearest(new[] { near, station }, Spot(0, 2340)));
    }

    [Fact]
    public void The_piece_follows_the_height_and_the_hour()
    {
        Assert.Same(ArrivalPieces.Col, ArrivalPieces.Choose(10, 1500));
        Assert.Same(ArrivalPieces.Vesper, ArrivalPieces.Choose(19, 1500));
        Assert.Same(ArrivalPieces.Firn, ArrivalPieces.Choose(19, 2800));
    }
}

/// <summary>The pieces (#3295): nobody here hears them, so they are judged by numbers.</summary>
public class ArrivalPiecesTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Ids => ArrivalPieces.All.Select(p => new object[] { p.Id });

    private static ArrivalPiece Of(string id) => ArrivalPieces.All.Single(p => p.Id == id);

    [Theory]
    [MemberData(nameof(Ids))]
    public void Written_in_key_in_whole_bars(string id)
    {
        var p = Of(id);
        Assert.InRange(ArrivalPieces.Seconds(p), 60, 90);
        foreach (var bar in p.Bars)
        {
            var chord = ArrivalPieces.Chord(bar.Chord);
            Assert.All(chord, n => Assert.Contains(n % 12, p.Key));
            var melody = ArrivalPieces.Melody(bar.Melody);
            if (melody.Count == 0) continue;
            Assert.Equal(p.BeatsPerBar, melody.Sum(m => m.Beats), 3);
            Assert.All(melody.Where(m => m.Note >= 0), m => Assert.Contains(m.Note % 12, p.Key));
            // each bar opens on a note of its chord
            if (melody[0].Note >= 0) Assert.Contains(melody[0].Note % 12, chord.Select(n => n % 12));
        }
        Assert.Equal("", p.Bars[0].Melody);   // strings and harp first
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Sounds_clean(string id)
    {
        var p = Of(id);
        var (left, right) = ArrivalPieces.Render(p);
        var mono = new float[left.Length];
        double peak = 0, sum = 0, mean = 0;
        for (int i = 0; i < left.Length; i++)
        {
            Assert.True(float.IsFinite(left[i]) && float.IsFinite(right[i]));
            peak = Math.Max(peak, Math.Max(Math.Abs(left[i]), Math.Abs(right[i])));
            mono[i] = (left[i] + right[i]) * 0.5f;
            sum += mono[i] * mono[i];
            mean += mono[i];
        }
        double rms = Math.Sqrt(sum / mono.Length), dc = mean / mono.Length;

        // the power spectrum, averaged over windows
        const int size = 4096;
        var power = new double[size / 2];
        for (int at = 0; at + size <= mono.Length; at += size)
        {
            float[] re = new float[size], im = new float[size];
            for (int i = 0; i < size; i++) re[i] = mono[at + i] * (0.5f - 0.5f * MathF.Cos(MathF.Tau * i / size));
            Fft.Forward(re, im);
            for (int k = 0; k < size / 2; k++) power[k] += re[k] * re[k] + im[k] * im[k];
        }
        double Hz(int k) => k * (double)ArrivalPieces.Rate / size;
        double total = power.Sum();
        double Share(double from, double to) => power.Where((_, k) => Hz(k) >= from && Hz(k) < to).Sum() / total;
        double centroid = power.Select((v, k) => v * Hz(k)).Sum() / total;
        double Level(double fromS, double toS)
        {
            int a = (int)(fromS * ArrivalPieces.Rate), b = Math.Min(mono.Length, (int)(toS * ArrivalPieces.Rate));
            double s = 0;
            for (int i = a; i < b; i++) s += mono[i] * mono[i];
            return Math.Sqrt(s / (b - a));
        }
        double length = mono.Length / (double)ArrivalPieces.Rate, start = Level(0, 0.2), end = Level(length - 0.2, length);
        output.WriteLine(FormattableString.Invariant(
            $"{p.Title}: {length:F1} s, peak {peak:F3}, rms {rms:F3}, dc {dc:F5}, centroid {centroid:F0} Hz, <60 {Share(0, 60):P2}, 60-250 {Share(60, 250):P1}, 250-2k {Share(250, 2000):P1}, 2-4k {Share(2000, 4000):P2}, >4k {Share(4000, 11025):P2}, first 0.2 s {start:F4}, last {end:F4}"));
        Assert.InRange(peak, 0.5, 0.8001);
        Assert.InRange(rms, 0.05, 0.25);
        Assert.InRange(dc, -0.002, 0.002);
        Assert.InRange(centroid, 150, 1200);
        Assert.InRange(Share(0, 60), 0, 0.02);
        Assert.InRange(Share(250, 2000), 0.3, 0.95);
        Assert.InRange(Share(4000, 11025), 0, 0.05);
        Assert.True(start < 0.02, $"a soft start ({start})");
        Assert.True(end < 0.01, $"ends in silence ({end})");
    }
}
