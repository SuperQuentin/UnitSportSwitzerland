using System;
using Godot;

namespace UnitSport.World;

/// <summary>
/// Walkers on a village lane's tarmac and the cars that meet them (#2620, <see cref="LaneWalkway"/>). The rule is in the cars'
/// step and the walkers' step, so it is the same in every traffic that has both: a client's own, and the server's region
/// sims once those run walkers (server traffic P4; until then a server sim has no walkers, and the rule does nothing there).
/// </summary>
public partial class Traffic
{
    /// <summary>
    /// The check's counts: cars that moved over to pass a lane walker, walkers that stepped aside for a car, the car-seconds
    /// cars stood waiting behind one, and the longest one car waited.
    /// </summary>
    public int LaneWalkPasses { get; private set; }
    public int LaneWalkAsides { get; private set; }
    public float LaneWalkWaitSeconds { get; private set; }
    public float LaneWalkLongestWait { get; private set; }
    /// <summary>Car-seconds side by side with a lane walker with under 0.15 m between the two bodies (the check fails on it).</summary>
    public float LaneWalkCloseSeconds { get; private set; }

    /// <summary>The walkers on a village lane's tarmac now (the check).</summary>
    public int LaneWalkersLive()
    {
        int n = 0;
        foreach (var w in _walkers) if (w.OnLaneWalk) n++;
        return n;
    }

    /// <summary>How many of <see cref="_crossers"/> are lane walkers: with none, the cars skip the rule.</summary>
    private int _crossersOnLane;

    /// <summary>
    /// A lane walker's tick (after its crossing rules): with a car coming at it within <see cref="LaneWalkway.AsideLook"/> m, from
    /// ahead or behind, or standing close by pointed at it, it steps over to the lane's edge and stands until that car has gone
    /// by. Returns the pace it may walk at.
    /// </summary>
    private float StepLaneWalker(SlowMover m, float want, float dt)
    {
        var lane = LaneGraph.LaneWalkOf(m.Route.Edge);
        m.OnLaneWalk = lane is not null;
        bool aside = lane is { Out: not 0 } && CarComingAt(m.Head, LaneWalkway.AsideLook);
        if (aside)
        {
            float outSide = m.Route.Forward ? lane!.Out : -lane!.Out;
            float to = outSide * LaneWalkway.AsideShift;
            m.Lateral = Mathf.MoveToward(m.Lateral, to, 1.2f * dt);
            want = 0f;
            m.Holding = true;
            if (!m.Aside) LaneWalkAsides++;
        }
        m.Aside = aside;
        return want;
    }

    /// <summary>
    /// A car within <paramref name="look"/> m of <paramref name="at"/> heading for it, or beside it until its tail is past (or
    /// standing within 8 m pointed at it), on its road.
    /// </summary>
    private bool CarComingAt(Vector3 at, float look)
    {
        // online, the server's cars as this client draws them (#2208): its own sim then has none
        if (TrafficNet.Instance?.View is { } view && view.CarComingAt(at, look)) return true;
        if (_byX.Count == 0) return false;
        _xKey.Head.X = at.X - look;
        int from = _byX.BinarySearch(_xKey, ByX);
        for (int o = from < 0 ? ~from : from; o < _byX.Count && _byX[o].Head.X <= at.X + look; o++)
        {
            var c = _byX[o];
            var d = at - c.Head;
            if (Mathf.Abs(d.Y) > 3f) continue;
            var dir = c.Route.At(0).Dir;
            float along = d.Dot(dir);
            var right = new Vector3(-dir.Z, 0f, dir.X).Normalized();
            // (until its tail is past: a car is about 4.5 m long behind its head)
            if (along < -6f || along > look || Mathf.Abs(d.Dot(right)) > 3.5f) continue;
            if (c.Speed > 0.3f || along < 8f) return true;
        }
        return false;
    }

    /// <summary>
    /// A car's lane walkers ahead (#2620): each one within <see cref="LaneWalkway.PassLook"/> m on its carriageway, either way, is
    /// passed with <see cref="LaneWalkway.PassGap"/> between them (<see cref="LaneWalkway.AsideGap"/> past one standing aside),
    /// the car moving over and slowing (<see cref="LaneWalkway.Approach"/>). Over the centreline only with no car coming the
    /// other way. Where there is no such room the car waits <see cref="LaneWalkway.WaitBack"/> m short of the walker, who steps aside.
    /// </summary>
    private void PassLaneWalkers(Vehicle car, Vector3 dir, Vector3 rightOf, LaneEdge edge, float keep, bool twoWay, float dt,
        ref float target, ref float wantPull, ref float maxPull)
    {
        bool passing = false, held = false;
        Vector3 passed = default;
        if (_crossersOnLane > 0)
        {
            float half = edge.Width * 0.5f, mine = keep + car.Pull;
            float hi = NarrowPass.MostRight(edge.Width);
            bool? oncoming = null;
            for (int o = CrosserFrom(car.Head.X - LaneWalkway.PassLook); o < _crossers.Count && _crossers[o].Pos.X <= car.Head.X + LaneWalkway.PassLook; o++)
            {
                var c = _crossers[o];
                if (!c.OnLane) continue;
                var d = c.Pos - car.Head;
                float along = d.Dot(dir), across = d.Dot(rightOf);
                // (until the car's tail is past it)
                if (along < -5f || along > LaneWalkway.PassLook || Mathf.Abs(d.Y) > 3f) continue;
                float walker = mine + across;
                if (Mathf.Abs(walker) > half + 1f) continue;   // not on this carriageway
                // side by side (its head past the walker, its tail not): the room between the bodies, for the check
                if (along < 0f && along > -4.5f && Mathf.Abs(across) - NarrowPass.HalfBody - c.Half < 0.15f) LaneWalkCloseSeconds += dt;
                oncoming ??= twoWay && OncomingNear(car, dir, rightOf, edge.Width);
                float lo = oncoming.Value ? Mathf.Min(keep, NarrowPass.HalfBody) : -hi;
                bool onRight = across > 0f;
                var (room, centre) = LaneWalkway.Pass(walker, onRight, c.Half, c.Aside, lo, hi);
                if (room)
                {
                    float pull = centre - keep;
                    if (onRight) wantPull = Mathf.Min(wantPull, pull);
                    else
                    {
                        wantPull = Mathf.Max(wantPull, pull);
                        maxPull = Mathf.Max(maxPull, pull);
                    }
                    if (along > -1f) target = Mathf.Min(target, LaneWalkway.Approach(along, c.Aside));
                    // not over yet and close: a crawl while it moves over (a car moves sideways only while it rolls)
                    bool over = onRight ? mine <= centre + 0.1f : mine >= centre - 0.1f;
                    if (!over && along > 0f && along < 10f) target = Mathf.Min(target, 1.2f);
                    if (!passing) passed = c.Pos;
                    passing = true;
                }
                else if (along > 0f)
                {
                    held = true;
                    target = Mathf.Min(target, StopWithin(along - CarFront - c.Half - LaneWalkway.WaitBack));
                }
            }
        }
        if (passing && !car.LanePassing)
        {
            LaneWalkPasses++;
            if (WalkerLog) LogLanePass(car, dir, passed);
        }
        car.LanePassing = passing;
        if (held && car.Speed < 0.5f)
        {
            car.LaneWait += dt;
            LaneWalkWaitSeconds += dt;
            LaneWalkLongestWait = Mathf.Max(LaneWalkLongestWait, car.LaneWait);
        }
        else car.LaneWait = 0f;
    }

    private double _lanePassLogAt = double.NegativeInfinity;

    /// <summary>
    /// <c>--walkerlog</c>: a car starting to pass a lane walker, at most every 2 s, in the world's frame (a picture of it is
    /// taken from these through <c>--shot-queue</c>): the walker's and the car's positions and the car's heading.
    /// </summary>
    private void LogLanePass(Vehicle car, Vector3 dir, Vector3 walker)
    {
        if (_now - _lanePassLogAt < 2.0) return;
        _lanePassLogAt = _now;
        var w = ToGlobal(walker);
        var c = ToGlobal(car.Head);
        float yaw = Mathf.RadToDeg(Mathf.Atan2(-dir.X, -dir.Z));
        GD.Print(FormattableString.Invariant($"[walkers] lane pass at {_now:0.0} s: walker {w.X:0.0},{w.Y:0.0},{w.Z:0.0}; car {c.X:0.0},{c.Y:0.0},{c.Z:0.0} heading {yaw:0}"));
    }

    /// <summary>A car coming the other way on this carriageway within <see cref="NarrowPass.Look"/> m ahead.</summary>
    private bool OncomingNear(Vehicle car, Vector3 dir, Vector3 rightOf, float width)
    {
        _xKey.Head.X = car.Head.X - NarrowPass.Look;
        int from = _byX.BinarySearch(_xKey, ByX);
        for (int o = from < 0 ? ~from : from; o < _byX.Count && _byX[o].Head.X <= car.Head.X + NarrowPass.Look; o++)
        {
            var other = _byX[o];
            if (other == car) continue;
            var d = other.Head - car.Head;
            float along = d.Dot(dir), side = d.Dot(rightOf);
            if (along > -6f && along < NarrowPass.Look && Mathf.Abs(d.Y) < 3f && side < 0.5f && side > -(width + 2f)
                && other.Route.At(0).Dir.Dot(dir) < -0.7f) return true;
        }
        return false;
    }
}
