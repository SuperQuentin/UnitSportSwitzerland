using System;
using System.Linq;
using UnitSport.Terrain.Format;
using UnitSport.World.Ropeways;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// Ski lifts (#912): the per-tile pieces joined into one line bottom first, the carriers looping up
/// and down evenly spaced from the clock alone, and the next one to board.
/// </summary>
public class RopewayTests
{
    // a chairlift climbing north 600 m over 1.2 km, cut by tile seams at N 1000 and N 2000;
    // the middle piece was digitised top first
    private static RopewayJoin.Piece P(RopewayKind k, params double[] p) => new(k, p);
    private static readonly RopewayJoin.Piece[] Pieces =
    [
        P(RopewayKind.Chair, 500, 800, 1500, 500, 1000, 1600),
        P(RopewayKind.Chair, 500, 2000, 2100, 500, 1500, 1850, 500, 1000, 1600),
        P(RopewayKind.Chair, 500, 2000, 2100, 500.2, 2000.3, 2100, 500, 2000.1, 2100),  // a scrap at the seam
        P(RopewayKind.TBar, 3000, 3000, 1800, 3000, 3400, 1950),
    ];

    /// <summary>The map's line runs through the middle of the pylons, a cable on each side of it (#3383), at a bend too.</summary>
    [Theory]
    [InlineData("cable_car", 80)]
    [InlineData("gondola", 8)]
    [InlineData("chair_lift", 6)]
    [InlineData("t-bar", 2)]
    public void A_lift_drawn_as_one_line_has_it_in_its_middle(string type, int seats)
    {
        double[] e = [2600000, 2600300, 2600500], n = [1130000, 1130400, 1131000];
        var line = new RopewayLine(type == "chair_lift" ? RopewayKind.Chair : type == "t-bar" ? RopewayKind.TBar : RopewayKind.Gondola, e, n, [1500, 1600, 1800]);
        long key = line.Key;
        line.Apply(new RopewayInfo(e[0], n[0], e[^1], n[^1], type, 0, seats, null, "") { Ground0 = 1495, Ground1 = 1795 });
        Assert.Equal((key, key), (line.Key, 2600000L * 10_000_000 + 1130000));
        Assert.Equal((e[0], n[0]), line.Drawn(0));
        Assert.Equal((e[^1], n[^1]), line.Drawn(^1));
        for (float s = 0; s <= line.Length; s += 7)
        {
            var (x, y, _, de, dn) = line.At(s);
            // on the right of the nearest of the map's two pieces by half the track distance
            double off = Enumerable.Range(0, 2).Select(i =>
            {
                double ue = e[i + 1] - e[i], un = n[i + 1] - n[i], d = double.Hypot(ue, un), t = Math.Clamp(((x - e[i]) * ue + (y - n[i]) * un) / (d * d), 0, 1);
                return (Gap: double.Hypot(x - e[i] - ue * t, y - n[i] - un * t), Right: (x - e[i]) * un - (y - n[i]) * ue);
            }).Where(o => o.Right > 0).Min(o => o.Gap);
            Assert.InRange(off, line.Side / 2 - 0.02, line.Side / 2 + 0.02 + (Math.Abs(s - line.Arc[1]) < line.Side ? line.Side * 0.05 : 0));
        }
        // told twice it does not move twice
        var first = line.Point(0);
        line.Apply(new RopewayInfo(e[0], n[0], e[^1], n[^1], type, 0, seats, null, "") { Ground0 = 1495, Ground1 = 1795 });
        Assert.Equal(first, line.Point(0));
    }

    [Fact]
    public void Both_cables_drawn_and_a_goods_rope_stay_where_the_map_has_them()
    {
        var twin = Assert.Single(RopewayJoin.Join([P(RopewayKind.Gondola, 100, 0, 1500, 100, 900, 1900), P(RopewayKind.Gondola, 86, 0, 1500, 86, 900, 1900)]));
        Assert.Equal((100.0, 0.0), twin.Point(0));
        Assert.Equal(14, twin.Side, 0.01f);
        var goods = Assert.Single(RopewayJoin.Join([P(RopewayKind.RopeTow, 100, 0, 1500, 100, 900, 1900)]));
        Assert.True(goods.Goods);
        Assert.Equal((100.0, 0.0), goods.Point(0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_line_shortened_before_a_building_keeps_its_name(bool fromTheTop)
    {
        RopewayLine Line() => new(RopewayKind.TBar, [2600000, 2600000, 2600000], [1130000, 1130010, 1130300], [1500, 1505, 1590]);
        var (whole, line) = (Line(), Line());
        line.Apply(fromTheTop
            ? new RopewayInfo(2600000, 1130300, 2600000, 1130000, "t-bar", 0, 2, null, "") { Back1 = 12, Back0 = 3 }
            : new RopewayInfo(2600000, 1130000, 2600000, 1130300, "t-bar", 0, 2, null, "") { Back0 = 12, Back1 = 3 });
        Assert.Equal(whole.Key, line.Key);
        Assert.Equal(whole.Id, line.Id);
        Assert.Equal(285, line.Length, 2);
        Assert.Equal(1130012, line.At(0).N, 3);
        Assert.Equal(1130297, line.At(line.Length).N, 3);
        Assert.Equal(line.N.Length, line.Alt.Length);
        Assert.Equal(line.N.Length, line.Arc.Length);
    }

    [Fact]
    public void Pieces_across_tile_seams_join_into_one_line_bottom_first()
    {
        var lines = RopewayJoin.Join(Pieces);
        var chair = lines.Single(l => l.Kind == RopewayKind.Chair);
        Assert.Equal(1500f, chair.Alt[0]);
        Assert.Equal(2100f, chair.Alt[^1]);
        Assert.InRange(chair.Length, 1199f, 1202f);   // the seam scrap may ride along: a metre at most
        Assert.Equal(500L * 10_000_000L + 800L, chair.Key);
        var tbar = lines.Single(l => l.Kind == RopewayKind.TBar);
        Assert.Equal(400f, tbar.Length, 1);
    }

    [Fact]
    public void A_line_drawn_top_first_still_starts_at_the_bottom_station()
    {
        var line = new RopewayLine(RopewayKind.Gondola, [0, 0], [1000, 0], [2500, 1200]);
        Assert.Equal(1200f, line.Alt[0]);
        Assert.Equal(0, line.N[0]);
        var (_, n, alt, de, dn) = line.At(250);
        Assert.Equal(250, n, 3);
        // a quarter of the way up a straight cable, less what the station's level stretch and the cable's own weight take
        Assert.InRange(alt, 1525f - 7 - 0.03f * 1000, 1525f - 7);
        Assert.Equal(0f, de, 4);
        Assert.Equal(1f, dn, 4);
    }

    [Fact]
    public void The_cable_is_level_in_the_stations_and_hangs_between_its_pylons()
    {
        var line = new RopewayLine(RopewayKind.Gondola, [0, 0, 0], [0, 400, 1000], [1000, 1100, 1300]);
        for (float s = 0; s <= line.Level; s += 0.5f)
        {
            Assert.Equal(1000f, line.At(s).Alt, 3);
            Assert.Equal(1300f, line.At(line.Length - s).Alt, 3);
        }
        Assert.Equal(1100f, line.At(400).Alt, 2);     // over the pylon, where the map has it
        Assert.InRange(line.At(700).Alt, 1200 - 0.03f * 600, 1199);
        float last = 1000;
        for (float s = 0; s < 1000; s += 0.5f)
        {
            float now = line.At(s).Alt;
            Assert.InRange(Math.Abs(now - last), 0, 0.5f);
            last = now;
        }
    }

    [Fact]
    public void Carriers_loop_evenly_spaced_and_every_peer_puts_them_in_the_same_place()
    {
        var line = RopewayJoin.Join(Pieces).Single(l => l.Kind == RopewayKind.Chair);
        int n = RopewayMotion.Count(line);
        Assert.InRange(n, 100, 120);   // 2.4 km of loop, a chair every ~22 m
        var at = Enumerable.Range(0, n).Select(i => RopewayMotion.Loop(line, i, 1234.5)).OrderBy(s => s).ToArray();
        // a chair every 22 m on the cable, closer together where they go slowly in the stations
        for (int i = 1; i < n; i++)
            if (at[i - 1] > 40 && at[i] < line.Length - 40) Assert.InRange(at[i] - at[i - 1], 21.5f, 22.5f);
        Assert.Equal(RopewayMotion.Loop(line, 7, 99.25), RopewayMotion.Loop(line, 7, 99.25));
        double mid = line.Profile.TimeAt(600);
        Assert.Equal(2 * line.Speed, RopewayMotion.Loop(line, 0, mid + 2) - RopewayMotion.Loop(line, 0, mid), 2);
    }

    [Fact]
    public void Up_the_line_then_back_down_it_beside_the_way_up()
    {
        var line = new RopewayLine(RopewayKind.Chair, [0, 0], [0, 1000], [1000, 1400]);
        var up = RopewayMotion.Place(line, 0, line.Profile.TimeAt(100));
        Assert.True(up.Up);
        Assert.Equal(100, up.N, 2);
        Assert.Equal(1f, up.DirN, 4);
        var down = RopewayMotion.Place(line, 0, line.Profile.TimeAt(1900 + line.Profile.Turn));   // 100 m from the bottom, on the way down
        Assert.False(down.Up);
        Assert.Equal(100, down.N, 2);
        Assert.Equal(-1f, down.DirN, 4);
        Assert.True(Math.Abs(down.E - up.E) > 2, "the down side runs beside the up side");
    }

    [Fact]
    public void The_next_carrier_comes_within_one_spacing()
    {
        var line = new RopewayLine(RopewayKind.TBar, [0, 0], [0, 600], [1000, 1150]);
        for (double t = 0; t < 30; t += 0.7)
        {
            var (carrier, wait) = RopewayMotion.Next(line, t);
            Assert.InRange(wait, 0, line.Spacing / line.Speed + 0.01);
            var (s, _, _) = RopewayMotion.Carrier(line, carrier, t + wait + 0.01);
            Assert.True(s < 0.2f, $"carrier {carrier} at {s}");
        }
    }

    [Fact]
    public void A_gondola_drawn_as_its_two_cables_is_one_lift_with_its_return_side()
    {
        var up = new RopewayJoin.Piece(RopewayKind.Gondola, [0, 0, 1000, 0, 1500, 1600]);
        var down = new RopewayJoin.Piece(RopewayKind.Gondola, [14, 0, 1000, 14, 1500, 1600]);
        var other = new RopewayJoin.Piece(RopewayKind.Gondola, [500, 0, 1000, 500, 900, 1400]);
        var lines = RopewayJoin.Join([up, down, other]);
        Assert.Equal(2, lines.Count);
        Assert.Equal(14f, lines.Single(l => l.E[0] < 100).Side, 1);
    }

    [Fact]
    public void Two_lifts_side_by_side_that_osm_names_apart_stay_two()
    {
        var info = new RopewayInfoIndex
        {
            Ropeways =
            [
                new RopewayInfo(0, 0, 0, 1000, "gondola", 6, 4, null, "Médran 2"),
                new RopewayInfo(14, 0, 14, 1000, "gondola", 6, 10, null, "Médran 4"),
            ],
        };
        var lines = RopewayJoin.Join(
        [
            new RopewayJoin.Piece(RopewayKind.Gondola, [0, 0, 1000, 0, 1000, 1500]),
            new RopewayJoin.Piece(RopewayKind.Gondola, [14, 0, 1000, 14, 1000, 1500]),
        ], info: info);
        Assert.Equal(2, lines.Count);
        Assert.Contains(lines, l => l.Name == "Médran 2");
        Assert.Contains(lines, l => l.Name == "Médran 4");
    }

    /// <summary>Betten and Bettmeralp's lifts, where the main story sends people (#2659): the map's ends, bottom first.</summary>
    private static readonly (double E0, double N0, double E1, double N1, RopewayKind Kind)[] Story =
    [
        (2649120, 1135760, 2647654, 1137394, RopewayKind.CableCar),
        (2649099, 1135753, 2648434, 1136161, RopewayKind.CableCar),
        (2648416, 1136188, 2647641, 1137387, RopewayKind.CableCar),
        (2648129, 1138069, 2649096, 1140089, RopewayKind.Gondola),
    ];

    [Fact]
    public void The_storys_lifts_are_known_on_a_map_without_the_file()
    {
        var pieces = Story.Select(s => P(RopewayKind.Gondola, s.E0, s.N0, 830, s.E1, s.N1, 1950)).ToArray();
        var lines = RopewayJoin.Join(pieces, info: KnownLifts.With(null));
        Assert.Equal(4, lines.Count);
        foreach (var (line, story) in lines.OrderBy(l => l.E[0]).Zip(Story.OrderBy(s => s.E0)))
        {
            Assert.Equal(story.Kind, line.Kind);
            Assert.NotEmpty(line.Name);
            Assert.True(line.Grounded(false) && line.Grounded(true), $"{line.Name}: its ground");
        }
    }

    [Fact]
    public void A_maps_own_lift_is_added_when_it_is_not_known()
    {
        var first = KnownLifts.All[0];
        var both = KnownLifts.With(new RopewayInfoIndex
        {
            Ropeways = [first with { E0 = first.E0 + 3, Name = "the map's" }, new RopewayInfo(0, 0, 0, 800, "gondola", 2, 6, null, "another")],
        });
        Assert.Equal(KnownLifts.All.Count + 1, both.Ropeways.Count);
        Assert.Equal("another", both.Ropeways[^1].Name);
    }

    [Fact]
    public void Every_known_lift_has_ground_under_it_and_no_drag_lift_has_a_hall()
    {
        Assert.InRange(KnownLifts.All.Count, 1200, 2000);
        // a hall all round the end is the station, though the map has a roof over it too
        Assert.True(KnownLifts.All.Single(l => l.Name == "Fiesch-Fiescheralp").Closed0);
        // so is the station building a cable car ends beside, and both its cabins are served
        foreach (string name in new[] { "Luftseilbahn Wasserauen-Ebenalp", "Birg - Schilthorn", "Luftseilbahn Bernina-Diavolezza", "Murtèl-Corvatsch" })
            Assert.True(KnownLifts.All.Single(l => l.Name == name) is { Closed0: true, Closed1: true, Only: null }, name);
        // Alpmatten's two T-bars run 5 m apart: the control cabin of one keeps off the other's loading place
        Assert.True(KnownLifts.All.Single(l => l.Name == "Alpmatten II").Booth0 > 0);
        // a chairlift whose chairs would turn inside a building is in it; no drag lift is
        Assert.True(KnownLifts.All.Single(l => l.Name == "Bettmeralp-Schönbiel").Closed0);
        // it turns before the wall instead, 15 m at most, and a shed that goes is named by a place in it
        Assert.All(KnownLifts.All.SelectMany(l => new[] { (l.Type, Closed: l.Closed0, Back: l.Back0, Down: l.Down0), (l.Type, Closed: l.Closed1, Back: l.Back1, Down: l.Down1) }), end =>
        {
            bool drag = end.Type is not ("chair_lift" or "gondola" or "mixed_lift" or "cable_car");
            Assert.False(drag && end.Closed == true);
            // a drag lift or an open chairlift before a building; the others where two end in one place
            Assert.True(end.Back is null or > 0 and <= 24);
            Assert.True(end.Down is null || end.Closed != true && end.Down.Length % 2 == 0);
        });
        // but not two sheds on an open frame, nor the building the game takes down at Betten
        Assert.True(KnownLifts.All.Single(l => l.Name == "Urdenbahn") is { Closed0: not true, Closed1: not true });
        Assert.True(KnownLifts.All.Single(l => l.Name == "Betten - Bettmeralp") is { Closed0: not true, Only: null });
        foreach (var lift in KnownLifts.All)
        {
            Assert.True(lift is { Ground0: > 150 and < 4000, Ground1: > 150 and < 4000 }, lift.Name);
            if (lift.Closed0 == true || lift.Closed1 == true) Assert.Contains(lift.Type, new[] { "cable_car", "gondola", "mixed_lift", "chair_lift" });
        }
    }

    [Fact]
    public void Osm_gives_the_type_the_speed_the_seats_and_the_name()
    {
        var info = new RopewayInfoIndex
        {
            Ropeways =
            [
                new RopewayInfo(0, 1500, 0, 0, "cable_car", 5, 80, null, "Médran"),
                new RopewayInfo(1000, 0, 1000, 1200, "chair_lift", 0, 2, false, "Les Moulins"),
            ],
        };
        var lines = RopewayJoin.Join(
        [
            new RopewayJoin.Piece(RopewayKind.Gondola, [0, 0, 1000, 0, 1500, 1600]),
            new RopewayJoin.Piece(RopewayKind.Chair, [1000, 0, 1000, 1000, 1200, 1300]),
        ], info: info);
        var car = lines.Single(l => l.Name == "Médran");
        Assert.Equal(RopewayKind.CableCar, car.Kind);
        Assert.Equal(300, car.Profile.RideTime, 1);      // 1.5 km in 5 minutes, speeding up and braking included
        Assert.InRange(car.Speed, 5.1f, 5.4f);
        Assert.Equal(80, car.Seats);
        var chair = lines.Single(l => l.Name == "Les Moulins");
        Assert.Equal(2.3f, chair.Speed);                  // fixed grip
        Assert.Equal(2, chair.Seats);
        Assert.False(chair.Detachable);
        Assert.Equal(2.3, chair.Profile.StationSpeed, 3);
    }

    [Fact]
    public void A_cable_cars_two_cabins_pass_each_other_and_wait_at_the_stations()
    {
        var info = new RopewayInfoIndex { Ropeways = [new RopewayInfo(0, 0, 0, 800, "cable_car", 2, 60, null, "")] };
        var line = RopewayJoin.Join([new RopewayJoin.Piece(RopewayKind.Gondola, [0, 0, 1000, 0, 800, 1500])], info: info).Single();
        Assert.True(line.Shuttle);
        Assert.Equal(2, RopewayMotion.Count(line));
        double travel = line.Profile.RideTime;
        for (double t = 0; t < 600; t += 3.3)
        {
            var a = RopewayMotion.Carrier(line, 0, t);
            var b = RopewayMotion.Carrier(line, 1, t);
            Assert.False(a.OnSide);
            Assert.True(b.OnSide);
            Assert.Equal(line.Length, a.S + b.S, 1);      // where one is, the other is mirrored
        }
        var (cabin, wait) = RopewayMotion.Next(line, 17);
        Assert.InRange(wait, 0, 2 * (travel + RopewayMotion.Dwell));
        var leaving = RopewayMotion.Carrier(line, cabin, 17 + wait + 0.5);
        Assert.True(leaving.Up && leaving.S < 10);
    }

    [Fact]
    public void A_mast_out_of_the_station_holds_the_lowered_cable_up()
    {
        RopewayLine Line(float? mast)
        {
            var line = new RopewayLine(RopewayKind.Chair, [0, 0, 0], [0, 300, 600], [1008, 1040, 1080]);
            line.Apply(new RopewayInfo(0, 0, 0, 600, "chair_lift", 0, 4, true, "") { Ground0 = 1000, Ground1 = 1070, Mast0 = mast });
            return line;
        }
        var (plain, held) = (Line(null), Line(1011));
        Assert.Equal(plain.Key, held.Key);
        Assert.Equal(1000 + held.StationCable, held.Rail(0), 3);
        Assert.Equal(1011, held.At(RopewayCable.MastAt).Alt, 2);
        Assert.True(held.Rail(24) > plain.Rail(24) + 1);
        Assert.Equal(plain.At(400).Alt, held.At(400).Alt, 3);   // past the next support nothing changes
        Assert.Equal((0.0, 0.0), held.Drawn(0));
    }
}
