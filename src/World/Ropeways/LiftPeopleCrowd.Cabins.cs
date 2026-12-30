using System;
using System.Collections.Generic;

namespace UnitSport.World.Ropeways;

/// <summary>A place of the crowd's in a cabin, in the cabin's own frame (<see cref="CabinShape"/>), the door on the right: the flat way one faces, and whether one sits on a bench.</summary>
public readonly record struct CabinPlace(float X, float Z, float FaceX, float FaceZ, bool Sits);

/// <summary>Somebody of the crowd in a cabin (#3383): where on its floor, in the cabin's frame, m; on the way to their place, there, or on the way out.</summary>
public readonly record struct LiftInside(ulong Id, int Carrier, float X, float Z, float FaceX, float FaceZ, bool Sits, float Gone, float Speed);

/// <summary>
/// The crowd of gondolas and cable cars (#3383, R8). From the queue's front one after the other along the platform and through the door as the
/// cabin comes by, to their places at its two ends: the middle before the door stays free, and half of every cabin. At the top out again, the
/// nearest to the door first, and out of the station on foot. Skis are off in a cabin.
/// </summary>
public sealed partial class LiftPeopleCrowd
{
    /// <summary>How fast one walks in a cabin, m/s, and how far outside its side the way through its door begins, m.</summary>
    private const float PaceIn = 0.9f, Step = 0.3f;
    /// <summary>A cable car's last rider is at its door this long before it leaves, and the first gets off this long after it arrived, s.</summary>
    private const double LastIn = 5, FirstOut = 2.5;
    /// <summary>The most a cable car's people come before it leaves, s.</summary>
    private const double SpreadFor = 240;
    /// <summary>How near a portal's column nobody waits, m from its middle.</summary>
    private const float Column = 0.6f;

    private sealed class CabinTrips
    {
        public required CabinShape Shape;
        public required CabinPlace[] Places;
        /// <summary>From one rider to the next at the door, s.</summary>
        public double Apart;
        /// <summary>Where the carrier is as the trip leaves: s on its way round.</summary>
        public double Phase;
        /// <summary>From a trip's leaving until its first rider is at the door at the top, s.</summary>
        public double Off;
        /// <summary>For each track of a cable car (a gondola has one) and lane of the queue the way from the lane's front to the door, without its end.</summary>
        public LiftSpot[][][] To = [];
        /// <summary>And the way from where one gets off out of the top station.</summary>
        public LiftFootway?[] Out = [];
        /// <summary>Whether the crowd gets to a track's cabin and out of it: in some halls a wall or a post leaves no way to the second one.</summary>
        public bool Reaches(int track) => Out[track] != null;
        /// <summary>How long a cable car's people take to gather, s; 0 on a gondola.</summary>
        public double Spread;
    }

    private readonly CabinTrips? _cabin;

    /// <summary>
    /// The places the crowd takes in a cabin, the door on its right, the farthest from it first: on a gondola's benches, else on its feet at both
    /// ends. Nobody before the door, and always fewer than fit in.
    /// </summary>
    public static CabinPlace[] CabinPlaces(in CabinShape shape)
    {
        float inX = shape.HalfWidth - CabinShape.Wall, inZ = shape.HalfLength - CabinShape.Wall;
        if (shape.Bench > 0)
        {
            // three on one bench, the fourth across from them in the corner away from the door
            float z = inZ - 0.2f, x = inX - 0.3f;
            return [new(-x, z, 0, -1, true), new(-x, -z, 0, 1, true), new(0, z, 0, -1, true), new(x, z, 0, -1, true)];
        }
        var places = new List<CabinPlace>();
        float back = inZ - 0.3f, side = inX - 0.35f;
        int row = Math.Max(2, (int)(2 * side / 0.6f) + 1);
        for (int i = 0; i < row; i++)
            foreach (int end in (ReadOnlySpan<int>)[1, -1])
                places.Add(new(-side + 2 * side * i / (row - 1), end * back, 0, end, false));
        // in a large one a second row, facing in, away from the door and the poles
        float second = back - 0.7f;
        if (second > shape.DoorHalf + 0.25f)
            foreach (int end in (ReadOnlySpan<int>)[1, -1]) places.Insert(2, new(-side, end * second, 1, 0, false));
        return [.. places];
    }

    /// <summary>How many of the crowd a cabin takes: half of what it is for, and never all of its places.</summary>
    private static int CabinMost(RopewayKind kind, int seats, int places) => Math.Min(Most(kind, seats), places);

    private CabinTrips Cabins(LiftProfile p, out double first, out double lead, out int riders)
    {
        var shape = CabinShape.Of(_line, 0) with { DoorSide = 1 };
        var places = CabinPlaces(shape);
        riders = CabinMost(_line.Kind, Seats, places.Length);
        if (!_line.Shuttle) riders = Math.Min(riders, Math.Max(2, QueuePlaces / 2));
        var to = new CabinTrips { Shape = shape, Places = places };
        if (_line.Shuttle)
        {
            to.Apart = 1;
            first = -LastIn;
            to.Off = p.RideTime + FirstOut - first;
        }
        else
        {
            // round the moment its cabin is before the place where one steps in
            to.Apart = Math.Clamp((_interval - 2.6) / riders, 0.5, 0.9);
            double span = (riders - 1) * to.Apart / 2;
            first = p.TimeAt(_plan.Loading[0].Q) + span;
            double off = p.TimeAt(_top.Unloading[0].Q) - span - first;
            to.Off = off < 0 ? off + p.Period : off;
        }
        to.Phase = first;
        lead = 0;
        if (_plan.Queue is not { } queue) return to;
        int tracks = _line.Shuttle ? 2 : 1;
        (to.To, to.Out) = (new LiftSpot[tracks][][], new LiftFootway?[tracks]);
        float longest = 0;
        // a queue out to the side has a portal's column before one of its lanes: that one stays empty
        if (_line.Shuttle)
        {
            var (x0, x1, back, front) = _plan.Portal;
            _lanes = Array.FindAll(_lanes, lane =>
            {
                var head = queue.At(lane);
                foreach (float x in (ReadOnlySpan<float>)[x0, x1])
                    foreach (float up in (ReadOnlySpan<float>)[back, front])
                        if (new LiftRect(x, up, x, up).Grown(Column).Contains(head.Right, head.Up)) return false;
                return true;
            });
            if (_lanes.Length == 0) { riders = 0; return to; }
        }
        if (_line.Shuttle) riders = Math.Min(riders, QueuePlaces);
        for (int track = 0; track < tracks; track++)
        {
            to.To[track] = new LiftSpot[_lanes.Length][];
            if (_line.Only is { } only && only != track) continue;
            if (LiftPeopleWays.Out(_top, Berth(_top.Unloading, track).Stand, Off) is not { } leaves) continue;
            to.Out[track] = leaves;
            for (int lane = 0; lane < _lanes.Length; lane++)
            {
                if (LiftPeopleWays.Find(_plan, queue.At(_lanes[lane]), Berth(_plan.Loading, track).Stand) is not { } way) { to.Out[track] = null; break; }
                to.To[track][lane] = [.. way.GetRange(0, way.Count - 1)];
                longest = Math.Max(longest, new LiftFootway(way).Length);
            }
        }
        if (Array.TrueForAll(to.Out, o => o == null)) riders = 0;
        lead = Math.Max(0, riders - 1) * to.Apart + (longest + (riders - 1) / _lanes.Length * queue.RowGap) / Pace + 0.7;
        return to;
    }

    /// <summary>Where one gets on or off a track's cabin.</summary>
    private static LiftBerth Berth(IReadOnlyList<LiftBerth> berths, int track)
    {
        foreach (var b in berths)
            if (b.SecondTrack == (track == 1)) return b;
        return berths[0];
    }

    private int TrackOf(long trip) => _line.Shuttle ? CarrierOf(trip) : 0;

    /// <summary>Which of a cabin's riders is at the door when, on the way in, s before the trip leaves.</summary>
    private double InAt(int rider, int riders) => (riders - 1 - rider) * _cabin!.Apart;

    /// <summary>And on the way out, s after it: the last in is the first out.</summary>
    private double OutAt(int rider, int riders) => _cabin!.Off + (riders - 1 - rider) * _cabin.Apart;

    /// <summary>A trip's place for a rider: now at one end, now at the other. In the cabin's own frame, whichever side its door is on.</summary>
    private CabinPlace PlaceIn(long trip, int rider, int door)
    {
        var at = _cabin!.Places[rider];
        int end = (Mix(trip, 97) & 1) == 0 ? 1 : -1;
        return at with { X = at.X * door, FaceX = at.FaceX * door, Z = at.Z * end, FaceZ = at.FaceZ * end };
    }

    /// <summary>Before a cabin's door in a station's frame, <paramref name="since"/> s after its trip left.</summary>
    private LiftSpot DoorAt(LiftStationPlan plan, long trip, double since)
    {
        int carrier = CarrierOf(trip);
        var at = _line.Shuttle
            ? new LiftSpot(carrier == 1 ? -_line.Side : 0, 0, 0, 0, 1)
            : plan.Way(_line.Profile.Where(_cabin!.Phase + since).Q);
        float x = CabinShape.Of(_line, carrier).DoorSide * (_cabin!.Shape.HalfWidth + Step);
        return at.Moved(at.FaceUp * x, -at.FaceRight * x) with { Y = 0 };
    }

    /// <summary>A trip's riders past the queue's front: there until it is their turn, then along the platform to the door.</summary>
    private void LoadCabin(long trip, double time, in LiftHours hours, in LiftGap gap, List<LiftPerson> to)
    {
        int riders = RidersOf(trip, hours, gap);
        for (int i = 0; i < riders; i++)
        {
            double at = InAt(i, riders), left = Leaves(trip) - at - time;
            if (left <= 0) continue;   // aboard
            var front = Front(trip, i);
            var by = _cabin!.To[TrackOf(trip)][Lane(trip, i)];
            var door = DoorAt(_plan, trip, -at);
            float far = 0;
            var from = front;
            foreach (var p in by)
            {
                far += Apart(from, p);
                from = p;
            }
            far += Apart(from, door);
            float togo = (float)(left * Pace);
            if (togo >= far) { to.Add(new LiftPerson(IdOf(trip, i), front, LiftAct.Load, 0, 0)); continue; }
            to.Add(new LiftPerson(IdOf(trip, i), Along(front, by, door, far - togo), LiftAct.Load, far - togo, Pace));
        }
    }

    /// <summary>Where a rider stands as their trip leaves the queue.</summary>
    private LiftSpot Front(long trip, int rider) => Waits(Lane(trip, rider), rider / _lanes.Length);

    private static LiftSpot Along(LiftSpot from, LiftSpot[] by, in LiftSpot to, float d)
    {
        foreach (var p in by)
        {
            float far = Apart(from, p);
            if (d < far) return Between(from, p, d / far);
            d -= far;
            from = p;
        }
        float last = Apart(from, to);
        return Between(from, to, last < 0.01f ? 1 : Math.Min(d / last, 0.999f));
    }

    /// <summary>Whoever of the crowd is in a cabin now.</summary>
    public void Inside(in LiftHours hours, List<LiftInside> to)
    {
        to.Clear();
        if (_cabin is not { } cabin || Riders == 0) return;
        double time = hours.Lift, span = (Riders - 1) * cabin.Apart;
        for (long trip = Trip(time + span) + 1; Leaves(trip) + cabin.Off + span > time; trip--)
        {
            int riders = RidersOf(trip, hours);
            if (riders == 0) continue;
            int carrier = CarrierOf(trip), door = CabinShape.Of(_line, carrier).DoorSide;
            for (int i = 0; i < riders; i++)
            {
                double since = time - Leaves(trip) + InAt(i, riders), left = Leaves(trip) + OutAt(i, riders) - time;
                if (since < 0 || left <= 0) continue;
                var place = PlaceIn(trip, i, door);
                // from the door across to where they stand, then along to it: nobody through anybody
                float doorX = door * (cabin.Shape.HalfWidth + Step), across = Math.Abs(place.X - doorX), far = across + Math.Abs(place.Z);
                float gone = Math.Min((float)since * PaceIn, far), togo = Math.Min((float)left * PaceIn, far);
                bool goes = togo < far, walks = goes || gone < far;
                float d = goes ? togo : gone;
                if (!walks) { to.Add(new LiftInside(IdOf(trip, i), carrier, place.X, place.Z, place.FaceX, place.FaceZ, place.Sits, 0, 0)); continue; }
                int back = goes ? -1 : 1;
                if (d < across) to.Add(new LiftInside(IdOf(trip, i), carrier, doorX + Math.Sign(place.X - doorX) * d, 0, back * Math.Sign(place.X - doorX), 0, false, gone + far - togo, PaceIn));
                else to.Add(new LiftInside(IdOf(trip, i), carrier, place.X, Math.Sign(place.Z) * (d - across), 0, back * Math.Sign(place.Z), false, gone + far - togo, PaceIn));
            }
        }
    }

    /// <summary>Whoever got out of a cabin at the top a moment ago, in the top station's frame; by the seconds that went by, as <see cref="Leaving"/>.</summary>
    private void LeavingCabin(in LiftHours hours, List<LiftPerson> to)
    {
        if (_cabin is not { } cabin || Riders == 0) return;
        double time = hours.Lift, longest = 0;
        foreach (var way in cabin.Out)
            if (way != null) longest = Math.Max(longest, (way.Length + 5) / Pace);
        for (long trip = Trip(time - cabin.Off) + 1, last = trip - 60; trip > last; trip--)
        {
            double first = Leaves(trip) + cabin.Off;
            if (first > time) continue;
            if (hours.Sim - hours.Course.SimAt(first) > longest + Riders * cabin.Apart) return;
            int riders = RidersOf(trip, hours);
            for (int i = 0; i < riders; i++)
            {
                double at = Leaves(trip) + OutAt(i, riders);
                if (at > time) continue;
                float gone = (float)(hours.Sim - hours.Course.SimAt(at)) * Pace;
                if (cabin.Out[TrackOf(trip)] is { } off && OutOn(off, DoorAt(_top, trip, OutAt(i, riders)), gone, 0) is { } spot) to.Add(new LiftPerson(IdOf(trip, i), spot, LiftAct.Off, gone, Pace));
            }
        }
    }

    /// <summary>On the way out from where one got off, who sat beside each other (<paramref name="beside"/> -1 to 1) a little apart; null once well away.</summary>
    private static LiftSpot? OutOn(LiftFootway off, in LiftSpot from, float gone, int beside)
    {
        // onto the way where it is nearest, a step on
        float skip = off.Nearest(from) + 0.4f;
        float aside = beside * 0.1f;
        var on = off.At(skip, aside);
        float first = Apart(from, on);
        if (gone < first) return Between(from, on, gone / first);
        float d = gone - first + skip;
        return d > off.Length ? null : off.At(d, aside);
    }
}
