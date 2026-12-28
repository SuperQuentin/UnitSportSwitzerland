using Godot;
using UnitSport.Airports.Guards;
using UnitSport.Airports.Passenger;
using UnitSport.Airports.Terminal;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The airport's guards (#2935): when they come, and that every meeting ends by itself, whatever the player does.</summary>
public class GuardTests
{
    private static GuardSubject At(PassengerPlace p, bool armed = false, bool pass = false, bool boarded = false, bool crew = false, bool inside = true) => new(p, inside, armed, pass, boarded, crew);

    [Fact]
    public void WhyAGuardComes()
    {
        Assert.Equal(GuardReason.None, GuardRules.Reason(At(PassengerPlace.Landside)));
        Assert.Equal(GuardReason.Weapon, GuardRules.Reason(At(PassengerPlace.Landside, armed: true)));
        Assert.Equal(GuardReason.None, GuardRules.Reason(At(PassengerPlace.Landside, armed: true, inside: false)));   // in the street
        Assert.Equal(GuardReason.NoPass, GuardRules.Reason(At(PassengerPlace.Airside)));
        Assert.Equal(GuardReason.None, GuardRules.Reason(At(PassengerPlace.Airside, pass: true)));
        Assert.Equal(GuardReason.Weapon, GuardRules.Reason(At(PassengerPlace.Airside, armed: true, pass: true)));
        Assert.Equal(GuardReason.Apron, GuardRules.Reason(At(PassengerPlace.Apron, pass: true)));
        Assert.Equal(GuardReason.None, GuardRules.Reason(At(PassengerPlace.Apron, pass: true, boarded: true)));
        Assert.Equal(GuardReason.None, GuardRules.Reason(At(PassengerPlace.Apron, crew: true)));
        foreach (var p in new[] { PassengerPlace.Unknown, PassengerPlace.Away, PassengerPlace.Aboard }) Assert.Equal(GuardReason.None, GuardRules.Reason(At(p, armed: true)));
    }

    /// <summary>A guard on a straight floor: ways are straight, the street is at x = 40.</summary>
    private sealed class Meeting
    {
        public readonly List<GuardLine> Said = [];
        public readonly Guard Guard;
        public Vector3 Player = new(20, 0, 0);
        public double Seconds;
        private bool? _asked;

        public Meeting(GuardReason why) => Guard = new Guard(why, [new(0, 0, 0), new(20, 0, 0)]) { Ask = o => _asked = o, Says = Said.Add };

        /// <summary>Until it is over, five minutes at most.</summary>
        public void Run(Func<Meeting, GuardReason> now, double until = 300)
        {
            const double dt = 0.1;
            for (; Seconds < until && Guard.Act != GuardAct.Gone; Seconds += dt)
            {
                Guard.Step(dt, now(this), Player);
                if (_asked is { } o) { _asked = null; Guard.Take([Guard.At, o ? new(40, 0, 0) : Player]); }
            }
        }
    }

    [Fact]
    public void AWeaponPutAwayIsThanksAndOff()
    {
        var m = new Meeting(GuardReason.Weapon);
        m.Run(x => x.Said.Count > 0 && x.Seconds > 10 ? GuardReason.None : GuardReason.Weapon);
        Assert.Equal([GuardLine.Weapon, GuardLine.Thanks], m.Said);
        Assert.False(m.Guard.GaveUp);
        Assert.Equal(GuardAct.Gone, m.Guard.Act);
    }

    [Fact]
    public void WhoFollowsIsLedToTheStreet()
    {
        var m = new Meeting(GuardReason.NoPass);
        m.Run(x =>
        {
            if (x.Guard.Act == GuardAct.Leads && x.Player.DistanceTo(x.Guard.At) > 2) x.Player = x.Player.MoveToward(x.Guard.At, 0.3f);
            return x.Player.X > 36 ? GuardReason.None : GuardReason.NoPass;
        });
        Assert.Equal([GuardLine.NoPass, GuardLine.Follow, GuardLine.Out], m.Said);
        Assert.False(m.Guard.GaveUp);
    }

    [Fact]
    public void WhoStaysIsToldAgainAndThenLeftAlone()
    {
        var m = new Meeting(GuardReason.NoPass);
        m.Run(_ => GuardReason.NoPass);
        Assert.True(m.Guard.GaveUp);
        Assert.Equal(GuardAct.Gone, m.Guard.Act);
        Assert.Equal(2, m.Said.Count(l => l == GuardLine.NoPass));
        Assert.Equal(GuardLine.GiveUp, m.Said[^1]);
        Assert.InRange(m.Seconds, 20, 120);
    }

    [Fact]
    public void WhoRunsIsNotChasedForEver()
    {
        var m = new Meeting(GuardReason.Weapon);
        m.Run(x => { x.Player += new Vector3(0, 0, 0.5f); return GuardReason.Weapon; });
        Assert.Equal(GuardAct.Gone, m.Guard.Act);
        Assert.InRange(m.Seconds, 10, 100);
    }

    [Fact]
    public void ThereIsAWayFromTheGuardsToAGateAndFromItToTheStreet()
    {
        var plan = PlannedTerminals.Airport("LSGG").Terminals.First(t => t.Plan != null && t.Plan.Anchors.Exists(a => a.Kind == AnchorKind.Lane)).Plan!;
        var walk = new TerminalWalk(plan, lifts: false);
        var gate = plan.Doors[plan.Gates[0].Door];
        var at = gate.At - gate.Out * 1.1f;
        var there = new Vector3(at.X, plan.Levels[gate.Level].Y, at.Y);
        Assert.Equal(PassengerPlace.Airside, PassengerRules.PlaceIn(plan, gate.Level, at));

        var coming = GuardRules.Coming(plan, walk, gate.Level, there, outside: false);
        Assert.InRange(GuardRules.Length(coming), 5, GuardRules.ComesFromM + 1);
        Assert.True(coming[^1].DistanceTo(there) < 2);
        var way = GuardRules.Out(plan, walk, gate.Level, there, outside: false);
        Assert.True(way.Count > 2);
        Assert.Equal(PassengerPlace.Landside, PassengerRules.PlaceIn(plan, 0, new Vector2(way[^1].X, way[^1].Z)));
    }

    [Fact]
    public void RightBehindSecurityOneIsLedBackThroughTheArch()
    {
        var plan = PlannedTerminals.Airport("LSGG").Terminals.First(t => t.Plan != null && t.Plan.Anchors.Exists(a => a.Kind == AnchorKind.Lane)).Plan!;
        var walk = new TerminalWalk(plan, lifts: false);
        var lane = plan.Anchors.First(a => a.Kind == AnchorKind.Lane);
        var at = lane.Frame.Out(new Vector2(TerminalFootprint.ArchX(lane), 4));
        var way = GuardRules.Out(plan, walk, lane.Level, new Vector3(at.X, plan.Levels[lane.Level].Y, at.Y), outside: false);
        Assert.True(way.Count > 2);
        float sum = GuardRules.ToLandside(plan, way);
        Assert.True(sum < 25, $"{sum:F0} m: {string.Join(" ", way.Take(12))}, arch {lane.At}");
    }

    [Fact]
    public void OnTheApronAGuardComesOutByADoorAndLeadsInAgain()
    {
        var plan = PlannedTerminals.Airport("CYXU").Terminals.Select(t => t.Plan).First(p => p != null && p.Anchors.Exists(a => a.Kind == AnchorKind.Lane)
            && p.Doors.Exists(d => d is { To: TerminalDoor.Outside, Level: 0, Kind: DoorKind.Apron or DoorKind.Gate }))!;
        var walk = new TerminalWalk(plan, lifts: false);
        var door = plan.Doors.First(d => d is { To: TerminalDoor.Outside, Level: 0, Kind: DoorKind.Apron or DoorKind.Gate });
        var at = door.At + door.Out * 25;
        var there = new Vector3(at.X, 0, at.Y);
        Assert.True(GuardRules.Seen(plan, walk, [], 0, at, outside: true));
        Assert.Equal(3, GuardRules.Coming(plan, walk, 0, there, outside: true).Count);
        Assert.True(GuardRules.Out(plan, walk, 0, there, outside: true).Count > 4);
    }

    [Fact]
    public void StaffSeesWhoStandsBeforeThemAndNobodyBehindAWall()
    {
        var plan = PlannedTerminals.Airport("LSGG").Terminals.First(t => t.Plan != null && t.Plan.Anchors.Exists(a => a.Kind == AnchorKind.Lane)).Plan!;
        var walk = new TerminalWalk(plan, lifts: false);
        var eyes = GuardRules.Eyes(plan, null).ToList();
        var desk = eyes.First(a => a.Kind != AnchorKind.Lane);
        Assert.True(GuardRules.Seen(plan, walk, eyes, desk.Level, desk.Frame.Out(new Vector2(0, desk.D / 2 + 3)), outside: false));
        // through the back walls of the rooms, where the hall goes on behind them
        int walls = 0;
        foreach (var room in plan.Zones.Where(z => z.Room != null && !z.Patch && z.Parent >= 0))
        {
            var p = room.Frame.Out(new Vector2(0, room.Room!.Value.Z0 - 1.5f));
            if (walk.ZoneOf(room.Level, p) != room.Parent || walk.ZoneOf(room.Level, room.Middle) != room.Id) continue;
            walls++;
            Assert.False(walk.Sees(room.Level, room.Middle, p));
        }
        Assert.True(walls > 0);
    }
}
