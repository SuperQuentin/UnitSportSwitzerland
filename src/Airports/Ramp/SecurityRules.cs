using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Airfield;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>Why the security car comes to somebody who drives on the airfield.</summary>
public enum DriveReason : byte { None, Apron, Runway }

/// <summary>What is said to them. Added at the end only: on the wire.</summary>
public enum SecurityLine : byte { Apron, Runway, Again, Follow, Wait, Thanks, ThanksAgain, Out, GiveUp, GiveUpAgain, Tower, TowerOff }

/// <summary>
/// Driving on an airport's field without right (#3264): soft in every case, as with the guards on foot. A car comes, says it, leads the way out, and leaves alone who
/// does not follow. Nobody is ever stopped, moved or shut in.
/// </summary>
public static class SecurityRules
{
    /// <summary>So far staff sees a vehicle by day, m: from the tower, from the stands and the fire station; at night so much of it.</summary>
    public const float TowerM = 1600, StaffM = 220, NightShare = 0.55f;
    /// <summary>It is looked at so long before anybody calls, s; one who is known at once, one in an airport's vehicle on a runway gets a word by radio first.</summary>
    public const double NoticeSeconds = 4, NoticeAgain = 1.5;
    /// <summary>After the car has gone: quiet for so long; when it gave up; when that was not the first time, s.</summary>
    public const double Quiet = 45, QuietGivenUp = 240, QuietAgain = 60;
    /// <summary>So long an airport remembers somebody, s.</summary>
    public const double Remembers = 1800;
    /// <summary>Off the pavement so long, away from the runways: they have gone, s.</summary>
    public const double OffFor = 10;

    /// <param name="belongs">In one of the airport's own vehicles.</param>
    /// <param name="called">Something burns or comes in with trouble: those who help may go anywhere.</param>
    public static DriveReason Reason(bool paved, bool runway, bool belongs, bool called) =>
        !paved ? DriveReason.None : belongs ? runway && !called ? DriveReason.Runway : DriveReason.None : runway ? DriveReason.Runway : DriveReason.Apron;

    /// <summary>Whether staff sees a vehicle at a place of the airport's plane. The far ends of a field without a tower see nobody.</summary>
    public static bool Seen(AirportSite site, AirfieldPlan plan, Vector2 at, bool night)
    {
        var p = new SitePoint(at.X, at.Y);
        double share = night ? NightShare : 1;
        foreach (var t in plan.Towers) if (t.At.DistanceTo(p) < TowerM * share) return true;
        foreach (var f in plan.FireStations) if (f.At.DistanceTo(p) < StaffM * share) return true;
        foreach (var s in site.Stands) if (s.At.DistanceTo(p) < StaffM * share) return true;
        return false;
    }

    /// <summary>On a runway's own pavement, or so near that an aircraft could not use it.</summary>
    public static SiteRunway? RunwayAt(AirportSite site, Vector2 at)
    {
        var p = new SitePoint(at.X, at.Y);
        foreach (var r in site.Runways) if (SiteGeometry.Project(p, r.A.At, r.B.At).At.DistanceTo(p) < r.Width / 2 + 8) return r;
        return null;
    }

    public static string Say(SecurityLine l) => l switch
    {
        SecurityLine.Apron => "Hello! You can't drive here, this is for aircraft.",
        SecurityLine.Runway => "Get off the runway, please! Aircraft land here.",
        SecurityLine.Again => "You again! I have told you: no driving on the airfield.",
        SecurityLine.Follow => "Follow me, I'll show you the way out.",
        SecurityLine.Wait => "This way, please. Stay behind me.",
        SecurityLine.Thanks => "Thank you. Have a good day!",
        SecurityLine.ThanksAgain => "Good. And please stay out this time.",
        SecurityLine.Out => "That is the way out. Drive safely!",
        SecurityLine.GiveUp => "Well, I have told you. Mind the aircraft, and find your own way out.",
        SecurityLine.GiveUpAgain => "I have told the tower about you. I'll be back.",
        SecurityLine.Tower => "Vehicle on the runway, leave it now. It is not yours without a clearance.",
        _ => "Thank you. Stay off it, please.",
    };

    /// <summary>By the airport's radio, not by the driver of the security car.</summary>
    public static bool ByRadio(SecurityLine l) => l is SecurityLine.Tower or SecurityLine.TowerOff;

    // ---- the ways, on a worker -------------------------------------------------------------------------

    private static readonly RampSize Car = RampKit.Of(RampVehicle.SecurityCar);

    /// <summary>To a place beside somebody, looking the way they do where that may be; null where none is near.</summary>
    public static RampWay? Beside(ServiceRoads roads, RampPose from, RampPose them)
    {
        var tries = new List<(float Worth, RampPose At)>();
        foreach (float far in new[] { 11f, 16, 26, 45 })
            for (int k = 0; k < 12; k++)
            {
                var at = new RampPose(them.At, RampPose.Wrap(k * MathF.Tau / 12)).Move(far).At;
                if (!roads.Paved(at, ServiceReach.Runway)) continue;
                for (int h = 0; h < 4; h++)
                {
                    float turn = RampPose.Wrap(them.Heading + h * MathF.PI / 2);
                    var p = new RampPose(at, turn);
                    // not before their bonnet, and never on a runway when they are beside it
                    float worth = far + h % 2 * 4 + (h == 2 ? 6 : 0) + (at - them.At).Dot(them.Ahead) * 0.6f + (RunwayAt(roads.Site, at) != null ? 30 : 0) + at.DistanceTo(from.At) * 0.05f;
                    if (OffRoad.Free(roads, Car, p)) tries.Add((worth, p));
                }
            }
        foreach (var (_, to) in tries.OrderBy(t => t.Worth).ThenBy(t => t.At.At.X).ThenBy(t => t.At.At.Y).ThenBy(t => t.At.Heading).Take(10))
            if (roads.Way(Car, from, to, 2, 3, ServiceReach.Runway, hurry: true, Car.Speed) is { } way) return way;
        return null;
    }

    /// <summary>The way out: to the pavement's edge by which they came in, or by the terminal's kerb when nobody saw that. It stops where it can drive
    /// home from: it only goes forwards.</summary>
    public static RampWay? Out(ServiceRoads roads, RampPose from, Vector2? cameIn, RampPose post)
    {
        RampWay? stuck = null;
        // a corner one does not turn round in: not another place in the same one
        var corners = new List<Vector2>();
        var goals = new List<Vector2>();
        if (cameIn is { } c) goals.Add(c);
        goals.AddRange(roads.Site.Landside.Kerbs.Where(k => k.Line.Count > 0).Select(k => k.Line[k.Line.Count / 2]).Select(p => new Vector2((float)p.X, (float)p.Y)).OrderBy(p => p.DistanceSquaredTo(from.At)));
        foreach (var goal in goals.Take(3))
        {
            // the pavement nearest to it that is no runway: a ring at a time
            int tried = 0;
            for (float r = 0; r <= 400 && tried < 30; r += 8)
                for (int k = 0; k < (r == 0 ? 1 : 16) && tried < 30; k++)
                {
                    var at = goal + new Vector2(MathF.Sin(k * MathF.Tau / 16), MathF.Cos(k * MathF.Tau / 16)) * r;
                    if (!roads.Paved(at) || RunwayAt(roads.Site, at) != null || corners.Exists(c => c.DistanceTo(at) < 25)) continue;
                    var d = goal - at;
                    // it stops looking out there, or along the edge, or turned round already
                    float heading = d.LengthSquared() > 1 ? PlanMath.Atan2(d.X, d.Y) : from.Heading;
                    bool any = false, got = false;
                    foreach (float turn in new[] { 0, MathF.PI / 2, -MathF.PI / 2, MathF.PI })
                    {
                        var to = new RampPose(at, RampPose.Wrap(heading + turn));
                        if (!OffRoad.Free(roads, Car, to)) continue;
                        any = true;
                        if (roads.Way(Car, from, to, 2, 3, ServiceReach.Runway) is not { } way) continue;
                        if (Home(roads, to, post) != null) return way;
                        (stuck, got) = (stuck ?? way, true);
                    }
                    if (got) corners.Add(at);
                    if (any) tried++;
                }
        }
        return stuck;
    }

    /// <summary>Into its place from behind, as straight as its row was found to have room for (<see cref="RampRows"/>).</summary>
    public static RampWay? Home(ServiceRoads roads, RampPose from, RampPose post)
    {
        foreach (float straight in new[] { Car.Front + Car.Rear, (Car.Front + Car.Rear) * 0.6f })
            if (roads.Way(Car, from, post, 2, straight, ServiceReach.Runway) is { } way) return way;
        return null;
    }
}
