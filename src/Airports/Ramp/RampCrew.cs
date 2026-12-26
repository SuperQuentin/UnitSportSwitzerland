using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Fleet;
using UnitSport.Avatar.Fleet;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>What somebody on the ramp does. <see cref="Seat"/>, <see cref="Operate"/> and <see cref="Trolley"/> are on a vehicle.</summary>
public enum RampAct : byte { Stand, Walk, Seat, Operate, Trolley, Work, Load, Low, Reach, Beckon, Cross, Headset }

/// <summary>From when somebody is somewhere and does something; he walks from one place to the next.</summary>
public readonly record struct RampMark(double T, Vector2 At, float Facing, RampAct Act);

/// <summary>Where somebody is, over the ground the stand is on.</summary>
public readonly record struct RampManPose(Vector2 At, float Up, float Facing, RampAct Act, float Speed, float Gone);

/// <summary>Somebody of the crew (#2818): on a vehicle's seat, or on foot from mark to mark.</summary>
public sealed class RampMan
{
    public required int Who { get; init; }
    /// <summary>Whose seat, stand or plate he has when he is not on foot.</summary>
    public RampCar? Car { get; init; }
    /// <summary>The vehicle he came with, whose clock he goes by (<see cref="RampLive"/>); null: he is on foot from the start.</summary>
    public RampCar? By { get => Car ?? _by; init => _by = value; }
    private readonly RampCar? _by;
    /// <summary>He speaks with the pilots and goes along with the aircraft when it is pushed.</summary>
    public bool Speaks { get; init; }
    /// <summary>His place on it: right, ahead; and what he does there.</summary>
    public Vector2 Seat { get; init; }
    public RampAct Aboard { get; init; }
    /// <summary>On foot between the first and the last mark; without a car he is not there else.</summary>
    public readonly List<List<RampMark>> Walks = [];

    public const float Pace = 1.4f;
    /// <summary>A trolley's round on the plate, s.</summary>
    private const double Round = 72;

    /// <summary>Null: not to be seen (inside, or gone).</summary>
    /// <param name="car">Where his vehicle is then, for whoever knows it already.</param>
    public RampManPose? At(double t, RampPose? car = null)
    {
        foreach (var w in Walks)
        {
            if (w.Count == 0 || t < w[0].T || t > w[^1].T) continue;
            int i = w.Count - 1;
            while (i > 0 && w[i].T > t) i--;
            if (i == w.Count - 1) return new(w[i].At, 0, w[i].Facing, w[i].Act, 0, 0);
            var (a, b) = (w[i], w[i + 1]);
            var d = b.At - a.At;
            float far = d.Length();
            if (far < 0.01f) return new(a.At, 0, a.Facing, a.Act, 0, 0);
            float k = (float)((t - a.T) / (b.T - a.T));
            return new(a.At + d * k, 0, Terminal.PlanMath.Atan2(d.X, d.Y), RampAct.Walk, far / (float)(b.T - a.T), far * k);
        }
        if (Car == null || Car.Away(t)) return null;
        var pose = car ?? Car.At(t).Pose;
        if (Aboard != RampAct.Trolley) return new(pose.Move(Seat.Y, Seat.X).At, 0, pose.Heading, Aboard, 0, 0);
        // out of the box, over the plate and into the aircraft, and back
        if (Car.Standing(t) is not { } s || t < s.Job.Work || t > s.Job.Done) return null;
        double at = (t - s.Job.Work) % Round;
        const float from = 4.0f, to = 7.0f;
        float walk = (to - from) / 1.1f;
        if (at < walk) return new(pose.Move(from + (float)at * 1.1f, Seat.X).At, 1, pose.Heading, RampAct.Walk, 1.1f, (float)at * 1.1f);
        if (at >= Round / 2 && at < Round / 2 + walk) { float g = (float)(at - Round / 2) * 1.1f; return new(pose.Move(to - g, Seat.X).At, 1, RampPose.Wrap(pose.Heading + MathF.PI), RampAct.Walk, 1.1f, g); }
        return null;
    }
}

/// <summary>What is put down round the aircraft, and when.</summary>
public enum RampThing : byte { NoseChocks, MainChocks, Cone, Hose, Cable }

/// <param name="From">A hose's end at its vehicle; else where it lies: right, up, ahead of the main wheels.</param>
/// <param name="To">A hose's end at the aircraft.</param>
public readonly record struct RampProp(RampThing Thing, Vector3 From, Vector3 To, double Since, double Until)
{
    /// <summary>The vehicle it belongs to, whose clock it goes by; null: those on foot put it down.</summary>
    public RampCar? By { get; init; }
}

/// <summary>
/// The people of a turnaround and what they put down (#2818), worked out from its vehicles' times: two who chock and cone the aircraft and
/// send it off, one of them its marshaller where there is no bridge; the loaders on their tractors' second seats; whoever serves a vehicle
/// at his hoses. The same on every peer.
/// </summary>
public sealed class RampCrew
{
    public readonly List<RampMan> Men = [];
    public readonly List<RampProp> Props = [];
    /// <summary>Where the one who speaks with the pilots stands: right and ahead of the main wheels.</summary>
    public Vector2 Speaks { get; private set; }
    private readonly RampTurn _turn;
    private readonly RampStay _stay;
    private readonly AircraftType _type;
    private readonly FleetShape _shape;
    private float Nose => _shape.NoseZ;
    private readonly RampWalker _walker;

    public static RampCrew Of(RampTurn turn) => new(turn);

    private RampCrew(RampTurn turn)
    {
        (_turn, _stay, _type, _shape) = (turn, turn.Stay, turn.Layout.Type, turn.Layout.Body.Shape);
        _walker = new RampWalker(turn);
        for (int i = 0; i < turn.Cars.Count; i++) Of(turn.Cars[i], 20 + i * 2);
        Ground(1);
        Ground(-1);
    }

    // ---- walking -------------------------------------------------------------------------------------

    /// <summary>Marks one after the other: on the clock, or as soon as he gets there.</summary>
    private sealed class Steps
    {
        private readonly RampWalker _walker;
        public readonly List<RampMark> Marks = [];
        private float _facing;
        public double T => Marks[^1].T;
        public Steps(RampWalker walker, double t, Vector2 at, float facing, RampAct act = RampAct.Stand) { _walker = walker; _facing = facing; Marks.Add(new(t, at, facing, act)); }
        public Steps Go(Vector2 to, float pace = RampMan.Pace)
        {
            if (Marks[^1].At.DistanceTo(to) < 0.05f) return this;
            // he lets whoever drives by pass first
            var way = _walker.Find(Marks[^1].At, to, T);
            for (int i = 0; i < 12 && _walker.Meets(Marks[^1].At, way, T); i++)
            {
                Do(RampAct.Stand, _facing, 3);
                way = _walker.Find(Marks[^1].At, to, T);
            }
            foreach (var p in way)
            {
                float far = Marks[^1].At.DistanceTo(p);
                if (far > 0.01f) Marks.Add(new(T + far / pace, p, _facing, RampAct.Stand));
            }
            return this;
        }
        /// <summary>Does something here, for a time.</summary>
        public Steps Do(RampAct act, float facing, double seconds)
        {
            var a = Marks[^1];
            _facing = facing;
            Marks[^1] = a with { Act = act, Facing = facing };
            Marks.Add(new(a.T + Math.Max(0, seconds), a.At, facing, RampAct.Stand));
            return this;
        }
        public Steps Until(RampAct act, float facing, double t) => Do(act, facing, t - T);
    }

    private static float Toward(Vector2 from, Vector2 to) => Terminal.PlanMath.Atan2(to.X - from.X, to.Y - from.Y);

    // ---- with the vehicles ----------------------------------------------------------------------------

    private void Of(RampCar car, int who)
    {
        var size = RampKit.Of(car.Vehicle);
        switch (car.Vehicle)
        {
            case RampVehicle.BagTrain or RampVehicle.ContainerTrain:
                Men.Add(new RampMan { Who = who, Car = car, Seat = new(-0.36f, 0.34f), Aboard = RampAct.Seat });
                var mate = new RampMan { Who = who + 1, Car = car, Seat = new(0.36f, 0.34f), Aboard = RampAct.Seat };
                foreach (var leg in car.Legs) if (Loads(leg) is { } w) mate.Walks.Add(w);
                Men.Add(mate);
                break;
            case RampVehicle.BeltLoader:
                Men.Add(new RampMan { Who = who, Car = car, Seat = new(-(size.Width / 2 - 0.24f), 1.6f), Aboard = RampAct.Seat });
                break;
            case RampVehicle.ContainerLoader:
                Men.Add(new RampMan { Who = who, Car = car, Seat = new(-1.59f, 4.2f), Aboard = RampAct.Operate });
                break;
            case RampVehicle.Catering:
                Men.Add(new RampMan { Who = who, Car = car, Seat = new(0.2f, 0), Aboard = RampAct.Trolley });
                break;
            case RampVehicle.Tug: break;   // its driver is behind his glass
            default:
                var man = new RampMan { Who = who, By = car };
                foreach (var leg in car.Legs) if (leg is { Job: { } j, Stop: { } s }) Serves(man, car, leg, j, s);
                if (man.Walks.Count > 0) Men.Add(man);
                break;
        }
    }

    /// <summary>From the tractor's second seat along its carts to the foot of the belt, and back when all is loaded.</summary>
    private List<RampMark>? Loads(RampLeg leg)
    {
        if (leg is not { Job: { } j, Stop: { } s }) return null;
        var hold = _turn.Layout.For(j.Task == RampTask.TrainForward ? RampTask.HoldForward : RampTask.HoldAft);
        if (hold == null) return null;
        var foot = hold.Pose.Move(-hold.Size.Rear).At - s.Pose.At;
        float along = foot.Dot(s.Pose.Ahead), side = MathF.Sign(foot.Dot(s.Pose.Right));
        // beside the belt, on the side of the tractor
        float off = s.Size.WidthMost / 2 + 0.45f;
        var down = s.Pose.Move(0.5f, side * off).At;
        var spot = s.Pose.Move(MathF.Min(along + hold.Size.Width / 2 + 0.5f, 0.3f), side * off).At;
        double back = j.To - 6 - spot.DistanceTo(down) / RampMan.Pace;
        if (back < leg.To + 20) return null;
        var act = s.Vehicle == RampVehicle.BagTrain ? RampAct.Load : RampAct.Work;
        float face = RampPose.Wrap(s.Pose.Heading + MathF.PI);
        var w = new Steps(_walker, leg.To + 2, down, s.Pose.Heading).Go(spot);
        w.Until(RampAct.Stand, face, Math.Max(w.T, j.Work));
        w.Until(act, face, Math.Max(w.T, Math.Min(j.Done, back)));
        if (w.T < back) w.Until(RampAct.Stand, face, back);
        return w.Go(down).Marks;
    }

    /// <summary>Down from the cab, along the vehicle to its tail, to what it is joined to and to its panel; back when it is done.</summary>
    private void Serves(RampMan man, RampCar car, RampLeg leg, RampJob j, RampStop s)
    {
        var z = s.Size;
        // left of it, where the driver gets out; right of it when there is no room
        float side = -(z.Width / 2 + 0.45f);
        Vector2 P(float ahead) => s.Pose.Move(ahead, side).At;
        int Free() => (_walker.Room(P(z.Front - 1.3f), true) ? 1 : 0) + (_walker.Room(P(-z.Rear + 0.7f), true) ? 2 : 0);
        int left = Free();
        side = -side;
        if (Free() <= left) side = -side;
        Vector2 door = P(z.Front - 1.3f), panel = P(-z.Rear + 0.7f);
        float at = RampPose.Wrap(s.Pose.Heading - MathF.Sign(side) * MathF.PI / 2);
        var point = new Vector2(s.Point.X, s.Point.Z);
        double walk = door.DistanceTo(panel) / RampMan.Pace, last = j.To - 4 - walk;
        if (last < leg.To + 4 + walk) return;
        if (s.Task == RampTask.Clean) { man.Walks.Add(new Steps(_walker, leg.To + 3, door, at).Until(RampAct.Stand, RampPose.Wrap(at + MathF.PI), j.To - 3).Marks); return; }
        var w = new Steps(_walker, leg.To + 3, door, at).Go(panel);
        var tail = s.Pose.Move(-z.Rear - 0.3f, side * 0.55f).At;
        bool near = tail.DistanceTo(point) < 6;
        void Join(double by)
        {
            if (!near) return;
            // as near under it as he comes without his head in the aircraft
            var to = _walker.Beside(point, (tail - point).Normalized());
            if (to.DistanceTo(point) > 4) to = tail;
            w.Go(to).Do(RampAct.Reach, Toward(to, point + new Vector2(0, 0.01f)), by).Go(panel);
        }
        Join(7);
        double work = Math.Max(w.T, last - (near ? 14 : 0));
        if (w.T < work) w.Until(RampAct.Work, at, work);
        Join(5);
        if (w.T < last) w.Until(RampAct.Stand, at, last);
        man.Walks.Add(w.Go(door).Marks);
        // the hose or the cable as long as he works
        double since = Math.Min(j.Work, leg.To + 12 + walk), until = Math.Max(since, last - 4);
        if (s.Task is RampTask.Fuel or RampTask.Power or RampTask.Waste or RampTask.Water)
        {
            var from = s.Pose.Move(-z.Rear - 0.05f, side * 0.3f).At;
            Props.Add(new(s.Task == RampTask.Power ? RampThing.Cable : RampThing.Hose, new Vector3(from.X, 0.95f, from.Y), s.Point, since, until) { By = car });
        }
    }

    // ---- on foot --------------------------------------------------------------------------------------

    /// <summary>Seconds before on blocks that the two on foot come out, and before off blocks when the aircraft was there all along.</summary>
    public const double Before = 150, Early = 40 * 60;

    /// <summary>Beside the main wheels under the wing, where nobody drives: he waits there.</summary>
    private Vector2 Gear(int side) => new(side * (_type.Track / 2 + 1.35f), 0.4f);
    private Vector2 Tip(int side) => new(side * (_type.Span / 2 - 0.4f), _shape.TipTe - 0.9f);

    /// <summary>One each side: he waits for the aircraft, chocks its wheels, sets a cone at the wing's tip; takes it all away and sees it off.</summary>
    private void Ground(int side)
    {
        bool marshals = side < 0 && !_turn.Layout.Stand.Bridge;
        var body = _turn.Layout.Body;
        var before = marshals ? new Vector2(0, Nose + 14) : new Vector2(side * 3.6f, Nose + 8);
        // where the wing or the belly is lower than a man he works from beside it
        Vector2 nose = _walker.Beside(new(side * 0.95f, _type.Wheelbase + 0.6f), new(side, 0), false), gear = _walker.Beside(Gear(side), new(0, -1)), tip = Tip(side);
        var out_ = _walker.Beside(new(tip.X, tip.Y - 0.6f), new(0, -1));
        float south = MathF.PI, inward = -side * MathF.PI / 2;
        double hurry = RampTimes.Hurry(_stay);
        Vector2 home = Home(before);
        var man = new RampMan { Who = side > 0 ? 1 : 2, Speaks = side > 0 };
        double noseOn = double.NaN, mainOn = double.NaN, coneOn = double.NaN, noseOff = double.PositiveInfinity, mainOff = double.PositiveInfinity, coneOff = double.PositiveInfinity;
        double? off = _turn.OffAt;

        Steps? w = null;
        if (_stay.In)
        {
            w = new Steps(_walker, -Before, home, south).Go(before);
            if (marshals) { w.Until(RampAct.Stand, south, -45); w.Until(RampAct.Beckon, south, -5); w.Until(RampAct.Cross, south, 6); }
            w.Until(RampAct.Stand, south, 26);
            if (side > 0) { w.Go(nose).Do(RampAct.Low, inward, 7); noseOn = w.T - 2; }
            w.Go(gear).Do(RampAct.Low, inward, 7);
            mainOn = w.T - 2;
            w.Go(out_).Do(RampAct.Low, 0, 2);
            coneOn = w.T - 1;
            w.Go(gear);
        }
        else (noseOn, mainOn, coneOn) = (double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity);

        double away = off is { } g ? g - Math.Max(120, 276 * hurry) : double.PositiveInfinity;
        // when nothing is done for hours he goes home and comes back
        bool leaves = _stay.In && (off is not { } h || h > 180 * 60);
        if (leaves)
        {
            w!.Until(RampAct.Stand, inward, 47 * 60).Go(before).Go(home);
            man.Walks.Add(w.Marks);
            w = null;
        }
        if (off is { } end)
        {
            if (w == null) w = new Steps(_walker, end - Early, home, south).Go(before).Go(gear);
            w.Until(RampAct.Stand, inward, Math.Max(w.T, away));
            w.Go(out_).Do(RampAct.Low, 0, 2);
            coneOff = w.T - 1;
            w.Go(gear).Do(RampAct.Low, inward, 5);
            mainOff = w.T - 3;
            if (side > 0) { w.Go(nose).Do(RampAct.Low, inward, 5); noseOff = w.T - 3; }
            // the right one speaks with the pilots, the other watches the wing
            var last = side > 0 ? new Vector2(2.9f, Nose - 0.8f) : new Vector2(-(_shape.HalfW + 4), Nose - 1.5f);
            last = _walker.Beside(last, new(0, 1), false);
            w.Go(last).Until(side > 0 ? RampAct.Headset : RampAct.Stand, side > 0 ? -MathF.PI / 2 : south, Math.Max(w.T, end));
            if (side > 0) Speaks = last;
            // when it has gone
            else w.Until(RampAct.Stand, south, w.T + 25).Go(home);
        }
        if (w != null) man.Walks.Add(w.Marks);
        Men.Add(man);

        if (side > 0) Props.Add(new(RampThing.NoseChocks, new Vector3(0, 0, _type.Wheelbase), default, noseOn, noseOff));
        Props.Add(new(RampThing.MainChocks, new Vector3(side * _type.Track / 2, 0, 0), default, mainOn, mainOff));
        Props.Add(new(RampThing.Cone, new Vector3(tip.X, 0, tip.Y), default, coneOn, coneOff));
    }

    /// <summary>Beside the waiting vehicle, or at the wall, from which a straight way leads to a place; the place itself when there is none.</summary>
    private Vector2 Home(Vector2 to)
    {
        var slots = _turn.Cars.Where(c => c.Gate == null).Select(c => RampSlot.BoxAt(c.Vehicle, c.Slot)).ToList();
        foreach (var c in _turn.Cars.Where(c => c.Gate == null).OrderBy(c => MathF.Round(c.Slot.At.DistanceTo(to), 2)))
        {
            var z = RampKit.Of(c.Vehicle);
            foreach (int side in new[] { -1, 1 })
            {
                var from = c.Slot.Move(z.Front - 1.3f, side * (z.Width / 2 + 0.5f)).At;
                var d = to - from;
                float far = d.Length();
                if (far is < 1 or > 70) continue;
                var line = new RampBox((from + to) / 2, d / far, far / 2, 0.3f);
                if (slots.All(s => !s.Touches(line, 0))) return from;
            }
        }
        // out of the nearest building one walks from without going through the aircraft or another building's corner
        foreach (var wall in _turn.Walls.OrderBy(w => MathF.Round(w.DistanceTo(to), 2)))
        {
            float far = wall.DistanceTo(to);
            if (far > 70) break;
            if (far < 2) continue;
            var line = new RampBox((wall + to) / 2, (to - wall) / far, far / 2, 0.3f);
            if (_turn.Layout.Body.Hit(line, 1.9f, 0, 0) == null) return wall;
        }
        return to;
    }
}

/// <summary>Where the tug is while it pushes (#2818): its bar lies along the nose wheel, so it stands the way the nose wheel rolls.</summary>
public static class RampPush
{
    /// <summary>
    /// The tug's place before an aircraft at <paramref name="aircraft"/> (its main wheels) whose nose wheel is turned by
    /// <paramref name="wheel"/>, radians to the right.
    /// </summary>
    public static RampPose Tug(AircraftType type, float towbar, in RampPose aircraft, float wheel)
    {
        var nose = aircraft.Move(type.Wheelbase);
        var ahead = new RampPose(nose.At, RampPose.Wrap(aircraft.Heading + wheel));
        return ahead.Move(towbar + RampKit.Of(RampVehicle.Tug).Front).Flipped();
    }

    /// <summary>How the nose wheel stands when the main wheels drive a bend, 1/m to the right.</summary>
    public static float Wheel(AircraftType type, float bend) => Terminal.PlanMath.Atan2(type.Wheelbase * bend, 1);
}
