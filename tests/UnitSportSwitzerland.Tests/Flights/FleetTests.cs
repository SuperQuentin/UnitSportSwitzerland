using System.Reflection;
using Godot;
using UnitSport.Airports.Fleet;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Passenger;
using UnitSport.Avatar;
using UnitSport.Avatar.Fleet;
using Xunit;

namespace UnitSport.Tests.Flights;

/// <summary>The airports' aircraft (#2637): which model a flown type gets, whether each row makes an aircraft that can stand and be boarded.</summary>
public class FleetTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly FlightPack[] Weeks = FlightLibrary.Recorded(Assembly.GetExecutingAssembly()).ToArray();

    public static TheoryData<string> Codes => [.. AircraftTypes.All.Select(t => t.Code)];

    private static AircraftType T(string code) => AircraftTypes.For(code)!;

    [Fact]
    public void Every_flown_type_has_a_model_no_larger_than_its_stand()
    {
        Assert.NotEmpty(Weeks);
        var flown = Weeks.SelectMany(w => w.Rows).SelectMany(r => r.Days.Select(d => d?.Type ?? r.Type).Append(r.Type)).Where(c => c.Length > 0).Distinct().ToArray();
        Assert.True(flown.Length > 20);
        var wrong = flown.Select(AircraftKind.Of).Where(k => AircraftTypes.For(k).Size > k.Size).Select(k => $"{k.Code} {k.Size} -> {AircraftTypes.For(k).Code}");
        Assert.Empty(wrong);
        // by name, not by the size of the stand alone
        Assert.Empty(flown.Where(c => AircraftKind.Known(c) && AircraftTypes.For(c) == null));
    }

    [Theory]
    [InlineData("E75S", "E75S"), InlineData("A20N", "A320"), InlineData("BCS1", "BCS3"), InlineData("B38M", "B738"), InlineData("AT76", "DH8D"), InlineData("B789", "A359"), InlineData("ZZZZ", "A320")]
    public void The_nearest_relative(string flown, string model) => Assert.Equal(model, AircraftTypes.For(AircraftKind.Of(flown)).Code);

    /// <summary>An open door's leaf lies along the skin, not in it, and leaves the doorway free (#424).</summary>
    [Fact]
    public void Open_doors_stay_clear_of_the_body()
    {
        foreach (var t in AircraftTypes.All.Where(t => t.Walkable))
        {
            var k = new FleetShape(t);
            for (int i = 0; i < t.Doors.Length; i++)
            {
                float turn = k.DoorOpen(i), gap = FleetShape.DoorGap(turn, t.DoorWidth, k.Door(i).Z, k.Levels[k.DoorFrom], k.Levels[k.DoorTo + 1], k.InnerX, k.SkinX);
                float left = t.DoorWidth * (1 + MathF.Cos(turn)) / 2;
                output.WriteLine($"{t.Code} door {i}: turn {turn:F2}, {gap * 100:F1} cm off the skin, {left * 100:F1} cm of the leaf before the doorway");
                Assert.True(gap >= FleetShape.DoorClear, $"{t.Code} door {i}: {gap * 100:F1} cm off the skin");
                Assert.True(left < 0.15f * t.DoorWidth, $"{t.Code} door {i}: {left * 100:F1} cm of the leaf before the doorway");
            }
        }
    }

    [Theory, MemberData(nameof(Codes))]
    public void A_row_makes_an_aircraft(string code)
    {
        var t = T(code);
        var k = new FleetShape(t);
        Assert.InRange(t.Tail, 0.2f * t.Length, 0.75f * t.Length);
        Assert.True(k.BarrelFront > k.RootLe * 0.2f && k.BarrelFront > k.BarrelRear + 0.2f * t.Length, "the constant part is long enough");
        Assert.True(k.RootTe > k.HullEnd && k.RootLe < k.NoseZ);
        // it stands on its wheels: the belly, the engines and the wing clear of the ground, the main wheels under the wing or the engine
        Assert.True(k.BellyY > 0.3f, $"belly at {k.BellyY}");
        foreach (var e in t.Engines)
        {
            Assert.True(e.Clearance > 0.4f);
            Assert.True(t.Mount == EngineMount.Tail || e.Out < k.TipX);
        }
        if (!t.Propellers) Assert.InRange(0f, k.Te(t.Track / 2) - 0.6f, k.Le(t.Track / 2));
        // the wing span is the row's
        Assert.InRange(2 * (k.TipX + (t.Tip == WingTip.Winglet ? 0.12f * t.TipHeight : 0f)), t.Span - 0.4f, t.Span + 0.1f);
        // engines under the wing hang ahead of it, not through it
        if (t.Mount == EngineMount.UnderWing)
            foreach (var e in t.Engines)
            {
                float under = k.WingUnderAt(e.Out, k.Le(e.Out) - 0.3f), top = e.Clearance + e.Diameter;
                Assert.True(top < under + 0.55f * e.Diameter, $"engine top {top:0.0}, wing {under:0.0}");
                Assert.InRange(k.Z(e.Inlet) - k.Le(e.Out), 0.35f * e.Length, 1.35f * e.Length);
            }
    }

    [Theory, MemberData(nameof(Codes))]
    public void Its_doors_are_in_its_side_at_the_sill(string code)
    {
        var t = T(code);
        var k = new FleetShape(t);
        Assert.Equal(1, t.Doors[0].Side);
        for (int i = 0; i < t.Doors.Length; i++)
        {
            var sill = k.Sill(i);
            // -X is the aircraft's left in the frame of a node
            Assert.Equal(t.Doors[i].Side, -Math.Sign(sill.X));
            Assert.InRange(Math.Abs(sill.X), 0.55f * k.HalfW, k.HalfW);
            Assert.InRange(-sill.Z, k.HullEnd, k.NoseZ);
        }
        var last = Enumerable.Range(0, t.Doors.Length).MaxBy(i => t.Doors[i].FromNose);
        Assert.Equal(t.Sill, k.Sill(0).Y, 0.02f);
        Assert.Equal(t.SillAft > 0 ? t.SillAft : t.Sill, k.Sill(last).Y, 0.05f);
        Assert.True(k.DoorTo > k.DoorFrom && k.WindowRow > k.DoorFrom);
        for (int i = 1; i < k.Levels.Length; i++) Assert.True(k.Levels[i] > k.Levels[i - 1]);
    }

    [Fact]
    public void Every_type_is_boarded_by_the_mobile_stairs_or_its_own()
    {
        // what AirstairsLayout.MinHeight and MaxHeight reach, the platform 4 cm over the sill
        foreach (var t in AircraftTypes.All)
            foreach (float sill in new[] { t.Sill, t.SillAft > 0 ? t.SillAft : t.Sill })
                Assert.True(t.OwnStairs || sill + 0.04f is >= 2.4f and <= 5.6f, $"{t.Code}: sill {sill}");
    }

    /// <summary>Air traffic opens doors 0 and 2 and brings stairs there: the first and the last on the left of all one can board.</summary>
    [Fact]
    public void Those_one_can_board_have_their_left_doors_where_the_stairs_come()
    {
        var boarded = AircraftTypes.All.Where(t => t.Walkable).ToList();
        Assert.NotEmpty(boarded);
        Assert.All(boarded, t => Assert.True(t.Doors.Length == 4 && t.Doors[0].Side == 1 && t.Doors[2].Side == 1 && t.Doors[0].FromNose < t.Length / 3 && t.Doors[2].FromNose > t.Length / 2 && !t.OwnStairs, t.Code));
    }

    [Fact]
    public void The_A320_is_the_one_players_walk_in()
    {
        var k = new FleetShape(T("A320"));
        Assert.Equal(A320Layout.NoseZ, k.NoseZ, 0.02f);
        Assert.Equal(A320Layout.TailZ, k.TailZ, 0.05f);
        Assert.Equal(A320Layout.FloorY, k.Floor, 0.01f);
        Assert.Equal(A320Layout.CentreY, k.CentreY, 0.03f);
        for (int i = 0; i < A320Layout.DoorCount; i++)
        {
            Assert.Equal(A320Layout.Door(i).Side, k.Door(i).Side);
            Assert.Equal(A320Layout.Door(i).Z, k.Door(i).Z, 0.05f);
        }
        Assert.Equal(A320Layout.WingRootLeadingZ, k.RootLe, 0.1f);
        Assert.Equal(A320Layout.WingTipLeadingZ, k.Le(A320Layout.WingTipX), 0.3f);
    }

    [Fact]
    public void Colours_go_by_the_airline_that_flies()
    {
        Assert.Equal("SWISS", AirlineSchemes.For("SWR").Title);
        Assert.Same(AirlineSchemes.Plain, AirlineSchemes.For("XXX"));
        foreach (var s in AirlineSchemes.All)
        {
            Assert.InRange(s.Fin.Length, 1, 3);
            Assert.InRange(s.Title.Length, 1, 24);
        }
        // the airlines of most of what the three airports see
        var by = Weeks.SelectMany(w => w.Rows).Select(r => r.Callsign.Length > 3 ? r.Callsign[..3] : "").ToArray();
        Assert.True(by.Count(AirlineSchemes.Known) > 0.8 * by.Length, $"{by.Count(AirlineSchemes.Known)} of {by.Length}");
    }

    /// <summary>The seats of a cabin are in it (#3275): none in the wall, in the aisle or beyond a door, and as many as its passengers' seat plan has.</summary>
    [Theory]
    [MemberData(nameof(Codes))]
    public void Seats_are_between_the_walls_and_the_aisle(string code)
    {
        var t = T(code);
        if (!t.Walkable) return;
        Assert.Equal(0f, t.SillAft);   // level, or its deck would slope
        var k = new FleetShape(t);
        var c = FleetCabin.Of(t);
        var plan = new SeatPlan(c.Rows, t.Abreast.Left, t.Abreast.Right);
        Assert.Equal(plan.Across, c.SeatX.Length);
        Assert.Equal(plan.Count, Enumerable.Range(SeatPlan.First, plan.Count).Select(plan.Name).Distinct().Count());
        float front = c.RowZ(0), rear = c.RowZ(c.Rows - 1) - 0.6f, wall = float.MaxValue;
        foreach (float x in c.SeatX)
        {
            Assert.True(Math.Abs(x - c.AisleX) - FleetCabin.SeatWidth / 2 >= c.AisleHalf - 0.001f, $"{code}: a seat at {x:F2} is in the aisle");
            // the cushion's and the back's outer edge, at every row's two ends
            foreach (float z in new[] { front, rear })
                foreach (float y in new[] { c.Floor + FleetCabin.SeatHeight, c.Floor + FleetCabin.BackHeight })
                    wall = Math.Min(wall, k.InnerX(z, y) - Math.Abs(x) - FleetCabin.SeatWidth / 2);
        }
        output.WriteLine($"{code}: {c.Rows} rows of {plan.Across}, {plan.Count} seats, {wall * 100:F0} cm to the wall, aisle at {c.AisleX:F2}");
        Assert.True(wall > -0.02f, $"{code}: a seat {-wall * 100:F0} cm in the wall");
        foreach (var d in t.Doors) Assert.True(k.Z(d.FromNose) - t.DoorWidth / 2 > front || k.Z(d.FromNose) + t.DoorWidth / 2 < rear, $"{code}: seats at a door");
        // the galleys leave the way into the aisle free
        Assert.True(Math.Abs(c.AisleX) + c.AisleHalf <= FleetCabin.BlockIn + 0.001f, code);
    }

    /// <summary>Nothing of the outside is in a cabin (#3097): the fin's root came down through the ceiling at the back.</summary>
    [Theory]
    [MemberData(nameof(Codes))]
    public void No_fin_wing_or_belly_is_in_the_cabin(string code)
    {
        var k = FleetShape.Of(T(code));
        if (!k.T.Walkable) return;
        Assert.True(k.Cabin.Ceiling > k.Floor + 1.8f && k.Cabin.Front > k.Cabin.Rear);
        Assert.True(k.InCabin(new Vector3(0f, k.Floor + 1f, 0f)));
        var inside = new Dictionary<string, (int Points, Vector3 One)>();
        foreach (var (name, loft) in k.Outside())
            foreach (var p in Filled(loft))
                if (k.InCabin(p)) inside[name] = (inside.GetValueOrDefault(name).Points + 1, p);
        foreach (var (name, (points, one)) in inside) output.WriteLine($"{code} {name}: {points} points in the cabin, one at {one}; ceiling {k.Cabin.Ceiling:F2}, {k.Cabin.Rear:F2}..{k.Cabin.Front:F2}");
        Assert.Empty(inside);
        // and what is left of the fin still begins under the skin there
        float foot = k.FinParts().First(f => f.Behind == float.MaxValue).From;
        for (float z = k.Cabin.Rear; z < k.FinFront(foot); z += 0.1f) Assert.True(k.SkinX(z, foot) > 0.2f, $"{code}: the fin's foot is out of the skin at {z:F1}");
    }

    /// <summary>Points all through a loft, no further than some 4 cm apart: from each ring's middle outwards, ring to ring.</summary>
    private static IEnumerable<Vector3> Filled(Vector3[][] loft)
    {
        for (int r = 0; r + 1 < loft.Length; r++)
        {
            Vector3 ma = loft[r].Aggregate((a, b) => a + b) / loft[r].Length, mb = loft[r + 1].Aggregate((a, b) => a + b) / loft[r + 1].Length;
            for (int i = 0; i < loft[r].Length; i++)
            {
                int j = (i + 1) % loft[r].Length;
                float along = Mathf.Max((loft[r][i] - loft[r][j]).Length(), (loft[r + 1][i] - loft[r + 1][j]).Length());
                float across = Mathf.Max((loft[r][i] - loft[r + 1][i]).Length(), (loft[r][j] - loft[r + 1][j]).Length());
                int na = Mathf.CeilToInt(along / 0.04f), nb = Mathf.Max(1, Mathf.CeilToInt(Mathf.Min(across, 4f) / 0.04f));
                for (int a = 0; a <= na; a++)
                    for (int b = 0; b <= nb; b++)
                        foreach (float far in new[] { 0.5f, 0.8f, 1f })
                        {
                            float u = (float)a / Mathf.Max(1, na), v = (float)b / nb;
                            yield return ma.Lerp(loft[r][i].Lerp(loft[r][j], u), far).Lerp(mb.Lerp(loft[r + 1][i].Lerp(loft[r + 1][j], u), far), v);
                        }
            }
        }
    }
}
