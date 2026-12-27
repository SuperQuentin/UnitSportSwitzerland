using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Godot;
using UnitSport.Airports.Fleet;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Ramp;
using UnitSport.Terrain.Format.Airports;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests.Ramp;

/// <summary>The turnaround of an aircraft (#2818): every type's places, ways and crews clear of the aircraft and of one another.</summary>
public class RampTests(ITestOutputHelper log)
{
    private static readonly RampStand Bridge = new(true, true), Remote = new(false, false);
    public static TheoryData<string> Types()
    {
        var d = new TheoryData<string>();
        foreach (var t in AircraftTypes.All) d.Add(t.Code);
        return d;
    }

    /// <summary>One of each kind for what takes seconds a type; all of them with <c>RAMP_ALL=1</c>.</summary>
    public static TheoryData<string> Kinds()
    {
        if (System.Environment.GetEnvironmentVariable("RAMP_ALL") == "1") return Types();
        var d = new TheoryData<string>();
        foreach (string code in new[] { "SF34", "DH8D", "CRJ9", "E195", "A320", "B763", "B77W", "A388" }) d.Add(code);
        return d;
    }

    private static AircraftType Type(string code) => AircraftTypes.All.First(t => t.Code == code);
    private static RampStay Stay(AircraftType t, double? minutes, bool arrives = true, bool cargo = false) => RampStay.Of(t, minutes, arrives, cargo);
    private static readonly Dictionary<(AircraftCode, RampStand), RampYard> Yards = new();
    private static RampYard Yard(AircraftType t, RampStand s)
    {
        var key = ((AircraftCode)(int)t.Size, s);
        lock (Yards) return Yards.TryGetValue(key, out var y) ? y : Yards[key] = RampYard.Empty(key.Item1, s);
    }
    internal static AirportSite Site(string icao)
    {
        using var gz = new GZipStream(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "fixtures", "airports", $"airport_site_{icao}.json.gz")), CompressionMode.Decompress);
        using var text = new StreamReader(gz);
        return UnitSport.Airports.Terminal.TerminalFit.Settle(AirportSite.FromJson(text.ReadToEnd()));
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string, RampStand, RampStay), RampTurn> Turns = new();
    private static RampTurn Turn(AircraftType t, RampStand s, RampStay stay) => Turns.GetOrAdd((t.Code, s, stay), _ => RampTurn.Of(Yard(t, s), RampLayout.Of(t, s), stay));

    /// <summary>One at a stand without a bridge.</summary>
    internal static RampTurn AtStairs(string type) { var s = new RampStand(false, false); return Turn(Type(type), s, RampStay.Of(Type(type), 45)); }

    [Theory, MemberData(nameof(Types))]
    public void EveryTaskHasAPlaceClearOfTheAircraft(string code)
    {
        var t = Type(code);
        foreach (var stand in new[] { Bridge, Remote })
        {
            var l = RampLayout.Of(t, stand);
            // the small propeller aircraft has its engine at the galley and its water at the door
            string[] without = code == "SF34" ? ["CaterFront", "Water"] : [];
            Assert.Equal(without, l.Without.Select(w => w.Split(':')[0]));
            foreach (var s in l.Stops)
            {
                bool loader = s.Vehicle is RampVehicle.BeltLoader or RampVehicle.ContainerLoader;
                foreach (var b in s.Boxes())
                {
                    Assert.True(l.Body.Hit(b, s.Size.Height, 0.05f, 0.05f, !loader) == null, $"{s.Task} in {l.Body.Hit(b, s.Size.Height, 0.05f, 0.05f, !loader)}");
                    Assert.DoesNotContain(l.People, p => p.Touches(b, 0));
                }
            }
        }
    }

    [Theory, MemberData(nameof(Kinds))]
    public void NothingTouchesAnythingInATurnaround(string code)
    {
        var t = Type(code);
        foreach (var stand in new[] { Bridge, Remote })
            foreach (double minutes in new[] { 35.0, 90 })
            {
                var turn = Turn(t, stand, Stay(t, minutes));
                log.WriteLine($"{code} {stand} {minutes}: {string.Join("; ", turn.Left)}");
                Assert.True(turn.Left.Count <= (minutes > 60 ? 0 : 4), $"{stand} {minutes}: {string.Join("; ", turn.Left)}");
                Clear(turn, $"{code} {stand} {minutes}");
            }
    }

    internal static void Clear(RampTurn turn, string what)
    {
        var (a, b) = (new List<RampBox>(), new List<RampBox>());
        double off = turn.Stay.Off is { } o ? turn.Stay.In ? o : 0 : double.PositiveInfinity;
        for (double s = turn.Begins - 5; s < turn.Ends + 5; s += 0.7)
            for (int i = 0; i < turn.Cars.Count; i++)
            {
                var c = turn.Cars[i];
                a.Clear();
                c.Boxes(s, a);
                bool loader = c.Vehicle is RampVehicle.BeltLoader or RampVehicle.ContainerLoader;
                if (s > 0 && s < off || !turn.Stay.In)
                    foreach (var x in a) Assert.True(turn.Layout.Body.Hit(x, RampKit.Of(c.Vehicle).Height, 0, 0, !loader) == null, $"{what}: {c.Vehicle} in the {turn.Layout.Body.Hit(x, RampKit.Of(c.Vehicle).Height, 0, 0, !loader)?.Part} at {s:0}");
                for (int k = i + 1; k < turn.Cars.Count; k++)
                {
                    b.Clear();
                    turn.Cars[k].Boxes(s, b);
                    foreach (var x in a) foreach (var y in b) Assert.False(x.Touches(y, 0), $"{what}: {c.Vehicle}{i} in {turn.Cars[k].Vehicle}{k} at {s:0.0}: {x.At} {y.At}, slots {c.Slot.At} {turn.Cars[k].Slot.At}");
                }
            }
    }

    [Theory, MemberData(nameof(Kinds))]
    public void TheCrewKeepsOutOfVehiclesAndAircraft(string code)
    {
        var t = Type(code);
        foreach (var stand in new[] { Bridge, Remote })
        {
            var turn = Turn(t, stand, Stay(t, 90));
            var crew = RampCrew.Of(turn);
            Assert.True(crew.Men.Count >= 5);
            var boxes = new List<RampBox>();
            foreach (var m in crew.Men)
            {
                int inside = 0;
                Vector2? was = null;
                double before = 0;
                for (double s = -160; s < turn.Ends; s += 0.5)
                {
                    if (m.At(s) is not { } p) { was = null; continue; }
                    // on foot nobody jumps
                    if (was is { } w && s - before < 0.6 && p.Act is not (RampAct.Seat or RampAct.Operate or RampAct.Trolley) && p.Up == 0) Assert.True(p.At.DistanceTo(w) < 2.2f, $"{code} man {m.Who} jumps at {s}: {w} {p.At}");
                    if (p.Up == 0 && p.Act is not (RampAct.Seat or RampAct.Operate or RampAct.Trolley))
                    {
                        (was, before) = (p.At, s);
                        var me = new RampBox(new RampPose(p.At, 0), 0.2f, 0.2f, 0.4f);
                        bool hit = s > 0 && s < turn.Stay.Off && turn.Layout.Body.Hit(me, 1.7f, 0, 0) != null;
                        foreach (var c in turn.Cars) { boxes.Clear(); c.Boxes(s, boxes); hit |= boxes.Any(b => b.Touches(me, 0)); }
                        if (hit) inside++;
                    }
                    else was = null;
                }
                Assert.True(inside <= 16, $"{code} {stand}: man {m.Who} is {inside / 2.0} s inside something");
            }
        }
    }

    [Fact]
    public void TheOrderIsTheManuals()
    {
        foreach (var code in new[] { "A320", "B77W" })
        {
            var t = Type(code);
            var turn = Turn(t, Remote, Stay(t, 90));
            var jobs = turn.Cars.SelectMany(c => c.Legs).Where(l => l.Job != null).Select(l => l.Job!.Value).ToList();
            double First(RampTask k) => jobs.Where(j => j.Task == k).Min(j => j.From);
            double Last(RampTask k) => jobs.Where(j => j.Task == k).Max(j => j.To);
            Assert.InRange(First(RampTask.Power), 30, 240);
            Assert.True(First(RampTask.HoldAft) < First(RampTask.TrainAft));
            Assert.True(First(RampTask.Waste) < First(RampTask.Water));
            // nobody is still there when it is pushed
            foreach (var j in jobs) if (j.Task != RampTask.Push) Assert.True(j.To <= turn.Stay.Off, $"{code} {j}");
            Assert.True(Last(RampTask.Fuel) < First(RampTask.Push) + 600);
            // the wheels are chocked soon after it stands and free before it goes
            foreach (var p in RampCrew.Of(turn).Props.Where(p => p.Thing is RampThing.MainChocks or RampThing.NoseChocks))
            {
                Assert.InRange(p.Since, 25, 90);
                Assert.InRange(p.Until, 88 * 60 - 300, 90 * 60 - 5);
            }
        }
    }

    /// <summary>Whoever has a belt, a deck, a box or a basket has it up at the aircraft and working there, and nowhere else (#3006: the de-icers only stood there).</summary>
    [Fact]
    public void WhateverMovesWorksAtTheAircraft()
    {
        // said here once more, not taken from what is tested; the galley truck's box is all it moves
        RampVehicle[] working = [RampVehicle.BeltLoader, RampVehicle.ContainerLoader, RampVehicle.Deicer], raising = [.. working, RampVehicle.Catering];
        var seen = new HashSet<RampVehicle>();
        foreach (var code in new[] { "A320", "A333" })
        {
            var t = Type(code);
            var turn = Turn(t, Remote, Stay(t, 100) with { Ice = t.Size > UnitSport.Airports.Flights.StandSize.C ? 660 : 420 });
            var loads = RampDoing.Loads(turn);
            foreach (var c in turn.Cars.Where(c => c.Legs.Exists(l => l.Job != null)))
            {
                int up = 0, works = 0;
                var full = new HashSet<int>();
                for (int k = -900; k < 6600; k++)
                {
                    var d = RampDoing.Of(c, k, loads);
                    if (d.Up > 0 || d.Works) Assert.True(c.Standing(k) != null && d.Lift > 0, $"{code} {c.Vehicle} at {k}");
                    if (d.Up >= 1) up++;
                    if (d.Works) works++;
                    full.Add(d.Full);
                }
                log.WriteLine($"{code} {c.Vehicle}: up for {up} s, works for {works}, {full.Count - 1} carts");
                Assert.True(raising.Contains(c.Vehicle) == up > 60, $"{code} {c.Vehicle} is up for {up} s");
                Assert.True(working.Contains(c.Vehicle) == works > 60, $"{code} {c.Vehicle} works for {works} s");
                if (RampKit.Of(c.Vehicle).Carts > 0) Assert.True(full.Count > 1, $"{code} {c.Vehicle} is never loaded");
                seen.Add(c.Vehicle);
            }
        }
        foreach (var v in Enum.GetValues<RampVehicle>())
        {
            Assert.Equal(raising.Contains(v), RampDoing.Raises(v));
            if (raising.Contains(v)) Assert.Contains(v, seen);
        }
    }

    /// <summary>De-iced last, with everybody but the tug gone from it, and off blocks as without.</summary>
    [Fact]
    public void AnAircraftIsDeicedBeforeItGoes()
    {
        foreach (var code in new[] { "DH8D", "A320", "A333" })
        {
            var t = Type(code);
            bool wide = t.Size > UnitSport.Airports.Flights.StandSize.C;
            var stay = Stay(t, 100) with { Ice = wide ? 660 : 420 };
            foreach (var stand in new[] { Bridge, Remote })
            {
                var turn = Turn(t, stand, stay);
                var jobs = turn.Cars.SelectMany(c => c.Legs).Where(l => l.Job != null).Select(l => l.Job!.Value).ToList();
                log.WriteLine($"{code} {stand}: {string.Join("; ", turn.Left)}; {string.Join(", ", jobs.Where(j => j.Task >= RampTask.IceLeft).Select(j => $"{j.Task} {j.From:0}-{j.To:0}"))}");
                Clear(turn, $"{code} {stand} iced");
                Assert.Equal(wide ? 4 : 2, turn.Layout.Ice.Count);
                var ice = jobs.Where(j => j.Task >= RampTask.IceLeft).ToList();
                Assert.Equal(turn.Layout.Ice.Count, ice.Count);
                foreach (var j in ice)
                {
                    Assert.InRange(j.To, 100 * 60 - stay.Ice, 100 * 60 - 30);
                    Assert.True(j.To - j.From > stay.Ice * 0.4, $"{code} {j.Task} for {j.To - j.From:0} s");
                }
                double first = ice.Min(j => j.From);
                foreach (var j in jobs.Where(j => j.Task is not (RampTask.Push or >= RampTask.IceLeft))) Assert.True(j.To < first + 60, $"{code} {j.Task} is there until {j.To:0}, the de-icers from {first:0}");
                Assert.Contains(jobs, j => j.Task == RampTask.Push && Math.Abs(j.To - 6000) < 1);
                // the whole wing in reach
                foreach (var s in turn.Layout.Ice) Assert.True(s.Pose.At.DistanceTo(new Vector2(MathF.Sign(s.Pose.At.X) * t.Span / 2, turn.Layout.Body.Shape.TipTe)) < RampLayout.IceReach + 6, $"{code} {s.Task}");
            }
        }
    }

    [Fact]
    public void EveryStayIsPlanned()
    {
        foreach (var code in new[] { "DH8D", "A320", "A333" })
        {
            var t = Type(code);
            foreach (var (stay, what) in new[] { (Stay(t, 20), "short"), (Stay(t, 400), "long"), (Stay(t, null), "stays"), (Stay(t, 0, false), "leaves"), (Stay(t, 120, true, true), "cargo") })
            {
                var turn = Turn(t, Remote, stay);
                Clear(turn, $"{code} {what}");
                Assert.NotEmpty(turn.Cars.SelectMany(c => c.Legs));
                Assert.Equal(stay.Off != null, turn.Cars.Any(c => c.Legs.Any(l => l.Job?.Task == RampTask.Push)));
                var crew = RampCrew.Of(turn);
                foreach (var m in crew.Men) foreach (var w in m.Walks) for (int i = 1; i < w.Count; i++) Assert.True(w[i].T >= w[i - 1].T, $"{code} {what} man {m.Who}");
            }
        }
    }

    [Fact]
    public void TwicePlannedIsTheSame()
    {
        var t = Type("A320");
        string Told()
        {
            var turn = RampTurn.Of(RampYard.Empty(AircraftCode.C, Bridge), RampLayout.Of(t, Bridge), Stay(t, 60));
            return string.Join("|", turn.Cars.SelectMany(c => c.Legs).Select(l => $"{l.From:R} {l.Way.Seconds:R} {l.Way.End}")) + string.Join("|", RampCrew.Of(turn).Men.SelectMany(m => m.Walks).SelectMany(w => w).Select(m => $"{m.T:R} {m.At}"));
        }
        Assert.Equal(Told(), Told());
    }

    [Fact]
    public void ATurnLastsUntilTheAircraftGoes()
    {
        var t = Type("A320");
        foreach (var stand in new[] { Bridge, Remote })
        {
            var turn = Turn(t, stand, Stay(t, 50));
            Assert.True(turn.Ends >= 50 * 60, $"it ends at {turn.Ends:0}");
            // the tug on the nose wheel, and somebody with the pilots
            Assert.Contains(turn.Cars, c => c.Vehicle == RampVehicle.Tug && c.Standing(50 * 60 - 20) != null);
            Assert.Contains(RampCrew.Of(turn).Men, m => m.At(50 * 60 - 20)?.Act == RampAct.Headset);
            Assert.True(turn.Begins <= -RampCrew.Before);
        }
    }

    [Fact]
    public void TheTugFollowsTheNoseWheel()
    {
        var t = Type("A320");
        var straight = RampPush.Tug(t, 5, new RampPose(Vector2.Zero, 0), 0);
        Assert.Equal(0, straight.At.X, 3);
        Assert.Equal(t.Wheelbase + 5 + RampKit.Of(RampVehicle.Tug).Front, straight.At.Y, 3);
        // the wheel to the right: the tug stands to the right of the nose
        Assert.True(RampPush.Tug(t, 5, new RampPose(Vector2.Zero, 0), RampPush.Wheel(t, 0.02f)).At.X > 1);
    }
}

/// <summary>The same on the aprons of real airports; a class of its own, so that it runs beside the others.</summary>
public class RampAirportTests(ITestOutputHelper log)
{
    private static readonly RampStand Remote = new(false, false);

    [Theory, InlineData("LSGG"), InlineData("LSZH"), InlineData("CYXU")]
    public void RealAirportsHaveRoomForTheRamp(string icao)
    {
        var site = RampTests.Site(icao);
        // a corner of the airport: the whole of a large one is the lab's
        var first = site.Stands.Where(s => s.Use is ApronUse.Passenger).MinBy(s => s.Id, StringComparer.Ordinal)!;
        site.Stands = [.. site.Stands.OrderBy(s => s.At.DistanceTo(first.At)).ThenBy(s => s.Id, StringComparer.Ordinal).Take(8)];
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var yards = RampYard.Of(site, s => Remote);
        log.WriteLine($"{icao}: {yards.Count} yards in {watch.ElapsedMilliseconds} ms");
        Assert.NotEmpty(yards);
        int want = 0, have = 0, tasks = 0, left = 0, hits = 0;
        foreach (var y in yards)
        {
            want += RampYard.Fleet(y.Stand.Size, Remote).Count;
            have += y.Slots.Count;
        }
        foreach (var y in yards.Where((_, i) => i % Math.Max(1, yards.Count / 3) == 0))
        {
            var t = RampYard.Largest(y.Stand.Size);
            var turn = RampTurn.Of(y, y.Layout(t, Remote), RampStay.Of(t, 90));
            int done = turn.Cars.SelectMany(c => c.Legs).Count(l => l.Job != null);
            (tasks, left) = (tasks + done + turn.Left.Count, left + turn.Left.Count);
            try { RampTests.Clear(turn, icao); } catch (Xunit.Sdk.XunitException e) { hits++; log.WriteLine($"{y.Stand.Id}: {e.Message.Split('\n')[0]}"); }
            log.WriteLine($"{y.Stand.Id} {y.Stand.Size} {t.Code}: {y.Slots.Count} slots, {done} jobs; {string.Join("; ", turn.Left)}");
        }
        log.WriteLine($"{icao}: {have} of {want} vehicles have a place, {left} of {tasks} jobs left, {watch.ElapsedMilliseconds} ms");
        Assert.Equal(0, hits);
        Assert.True(have > want * 0.9, $"{have} of {want}");
        Assert.True(left < tasks * 0.2, $"{left} of {tasks}");
    }
}
