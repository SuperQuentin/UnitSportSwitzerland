using Godot;
using UnitSport.Avatar;
using UnitSport.World.Ropeways;

namespace UnitSport.Player;

/// <summary>
/// Getting on and off chairlifts and drag lifts (#3383, docs/notes/world/ski-lifts.md), on foot, skis or a snowboard. Whoever
/// stands on the loading line is picked up by the next carrier, with no key, on the free place nearest to them, which the
/// server gives (<see cref="RopewayService.AskSeat"/>). Interact at the station walks there by itself: to the gate, through
/// it when it opens, to the loading line (interact again gives that up). At the unloading line the rider is stood up and
/// goes off past the bull wheel; moving the stick takes over. Nothing here ever hurts or throws anybody. The times and places
/// are <see cref="LiftBoarding"/>'s, the same on every peer; only the place taken is replicated (<see cref="LiftSeat"/>).
/// </summary>
public partial class FootPlayer
{
    /// <summary>The place on <see cref="LiftCarrier"/>: its seat from the left, its side of the bar. Replicated.</summary>
    [Export] public int LiftSeat { get; set; }

    /// <summary>A place asked for: on which carrier, and once answered which place (-1: that carrier is full).</summary>
    private (RopewayLine? Line, int Carrier, int Place, bool Answered, double Asked) _liftClaim;
    private RopewayLine? _liftNear;
    private float _liftLook;
    private bool _liftGo;
    private int _liftMark;
    private float _liftPace;
    /// <summary>Where the body was from its place on the carrier when it was taken, and when: it settles from there.</summary>
    private (Vector3 Gap, float Turn, double At) _liftGap;
    private RopewayLine? _liftOff;
    private double _liftOffFor;
    /// <summary>Out of a closed station at the top: to the right and up the line from its end, m; null at an open one.</summary>
    private (float Right, float Up)? _liftOut;
    /// <summary>Where the body stood when it asked to be taken to the lift, east and north.</summary>
    private (double E, double N) _liftFrom;

    /// <summary>Walking to a chair or a bar by itself, or waiting at the gate for one.</summary>
    public bool LiftQueuing => _lift != null && LiftLine == 0;

    /// <summary>On the way off at the top.</summary>
    public bool LiftLeaving => _liftOff != null;

    // ---- places ----

    /// <summary>One end of a lift in the world: the end of its line, the way up it, and to its right.</summary>
    private static (Vector3 End, Vector3 Up, Vector3 Right) LiftEnd(RopewayLine line, bool top, Core.WorldOrigin origin)
    {
        var (e, n, alt, de, dn) = line.At(top ? line.Length : 0f);
        return (origin.ToWorld(e, n, alt), new Vector3(de, 0, -dn), new Vector3(dn, 0, de));
    }

    /// <summary>Where the body stands at a lift's bottom end: metres up the line, and to its right.</summary>
    private (float Along, float Across) AtLift(RopewayLine line, Core.WorldOrigin origin)
    {
        var (end, up, right) = LiftEnd(line, false, origin);
        var d = GlobalPosition - end;
        return (d.Dot(up), d.Dot(right));
    }

    // ---- standing on the loading line ----

    /// <summary>
    /// Every physics step of a player who is free to be picked up: the carpet's push, the place asked for, the chair. True
    /// when it was taken this step. A bot asks with <see cref="TryLift"/> instead, so that the server loads no lift for
    /// bots that only pass by.
    /// </summary>
    private bool LoadOntoLift(float dt)
    {
        if (Npc && _liftClaim.Line == null) return false;
        if (Indoors || Downed || Swim.Active || CreativeFlying || InDuel || _ride != null && _ride is not SnowRide)
        {
            LeaveLiftSeat();
            return false;
        }
        _liftLook -= dt;
        if (_liftLook <= 0)
        {
            _liftLook = 0.25f;
            _liftNear = RopewayService.Instance?.StationNear(GlobalPosition);
        }
        if (_liftNear is not { } line || !LiftBoarding.Loads(line) || !RopewayService.IsOpen(line) || Terrain?.Origin is not { } origin)
        {
            LeaveLiftSeat();
            return false;
        }
        var at = LiftLoading.Of(line);
        var (along, across) = AtLift(line, origin);
        if (IsOnFloor() && LiftBoarding.OnCarpet(at, along, across))
        {
            var (_, up, _) = LiftEnd(line, false, origin);
            MoveAndCollide(up * (at.Belt * RopewayService.RateOf(line) * dt));
        }
        if (!LiftBoarding.OnLoadingLine(line, at, along, across) || Core.MathX.FlatLength(Velocity) > LiftBoarding.FastestLoading)
        {
            LeaveLiftSeat();
            return false;
        }
        if (WaitForCarrier(line, along, across)) return Carried();
        return StandOnMark(line, across, origin, dt);
    }

    /// <summary>
    /// With a place on the carrier that comes, a rider who stands still is on that place's mark until it is there: stepped over to it when
    /// the server gave another than the one they stood at, and not shoved off the loading line by whoever walks up to the place beside
    /// them. The stick takes over. True while it holds the body.
    /// </summary>
    private bool StandOnMark(RopewayLine line, float across, Core.WorldOrigin origin, float dt)
    {
        if (_liftClaim is not { Answered: true, Place: >= 0 } || !IsOnFloor() || OwnMove > 0.3f
            || Core.MathX.FlatLength(Velocity) > 1f || RopewayService.RateOf(line) <= 0) return false;
        var (_, _, right) = LiftEnd(line, false, origin);
        float to = LiftBoarding.Across(line, _liftClaim.Place) - across, step = Mathf.Clamp(to, -LiftBoarding.Walk * dt, LiftBoarding.Walk * dt);
        GlobalPosition += right * step;
        Velocity = Vector3.Zero;
        _motion.Speed = Mathf.Abs(step) / dt;
        return true;
    }

    /// <summary>How far this body wishes to walk by itself: the stick, a bot's wish.</summary>
    private float OwnMove => WalkControls?.Invoke().Wish.Length() ?? (Npc ? 0f : Core.PlayerInput.Move.Length());

    /// <summary>On the loading line: asks for a place on the carrier that comes next, and sits down on it as it comes. True when it did.</summary>
    private bool WaitForCarrier(RopewayLine line, float along, float across)
    {
        double time = RopewayService.TimeOf(line);
        var (next, wait) = RopewayMotion.NextAt(line, LiftBoarding.TakesAt(line, along), time);
        if (_liftClaim.Line == line)
        {
            bool here = LiftBoarding.Takes(line, _liftClaim.Carrier, along, time);
            if (here && _liftClaim is { Answered: true, Place: >= 0 })
            {
                TakeCarrier(line, _liftClaim.Carrier, _liftClaim.Place);
                return true;
            }
            // full, or the server was still loading the line: asked again now and then while it comes
            if ((here || _liftClaim.Carrier == next) && !(_liftClaim is { Answered: true, Place: < 0 } && time - _liftClaim.Asked > 1)) return false;
        }
        if (wait <= LiftBoarding.ClaimAhead) AskLiftSeat(line, next, LiftBoarding.PlaceAt(line, across));
        return false;
    }

    private void AskLiftSeat(RopewayLine line, int carrier, int place)
    {
        _liftClaim = (line, carrier, -1, false, RopewayService.TimeOf(line));
        RopewayService.Instance?.AskSeat(this, line, carrier, place);
    }

    /// <summary>The server's answer: the place this body has on a carrier, -1 for none.</summary>
    public void OnLiftSeat(int line, int carrier, int place)
    {
        if (_liftClaim.Line?.Id != line || _liftClaim.Carrier != carrier) return;
        _liftClaim = _liftClaim with { Place = place, Answered = true };
    }

    /// <summary>Gives back the place asked for or sat on, if any.</summary>
    private void LeaveLiftSeat()
    {
        if (_liftClaim.Line == null) return;
        _liftClaim = default;
        RopewayService.Instance?.LeaveSeat(this);
    }

    private void TakeCarrier(RopewayLine line, int carrier, int place)
    {
        _lift = line;
        LiftCarrier = carrier;
        LiftSeat = place;
        LiftLine = line.Id;
        _liftArriving = false;
        _motion.Speed = 0f;
        ShowWhileCarried = true;
        CarriedPose = 0;
        if (Terrain?.Origin is { } origin) TakenFrom(line, origin);
        Carrier = LiftFrame;
        if (!Npc) Core.PlayerInput.Rumble(0.2f, 0.3f, 0.12f);
    }

    // ---- settling onto the seat ----

    /// <summary>Remembers where the body is from its place on the carrier, on every peer: it is not snatched there, it settles.</summary>
    private void TakenFrom(RopewayLine line, Core.WorldOrigin origin)
    {
        var pose = LiftPose(line, LiftCarrier, origin);
        var gap = GlobalPosition - pose.At;
        // a copy that joined with its rider half way up has no such moment
        _liftGap = gap.LengthSquared() < 9f ? (gap, Core.MathX.WrapAngle(Rotation.Y - pose.Yaw), RopewayService.Sim) : default;
    }

    private (Vector3 At, float Yaw, Vector3 Velocity, bool Aboard) Settled(RopewayLine line, (Vector3 At, float Yaw, Vector3 Velocity, bool Aboard) pose)
    {
        if (!LiftBoarding.Loads(line)) return pose;
        float left = LiftBoarding.Settling(RopewayService.Sim - _liftGap.At);
        return left < 0.001f ? pose : pose with { At = pose.At + _liftGap.Gap * left, Yaw = pose.Yaw + _liftGap.Turn * left };
    }

    // ---- interact: there by itself ----

    private void QueueForLift(RopewayLine line)
    {
        if (Terrain?.Origin is not { } origin) return;
        var (along, across) = AtLift(line, origin);
        _lift = line;
        _liftFrom = origin.ToLv95(GlobalPosition);
        var at = LiftLoading.Of(line);
        // whoever is past the gates already goes straight on
        _liftGo = at.Inside(along, across);
        _liftMark = _liftGo ? LiftBoarding.PlaceAt(line, across) : FreeWait(line, at, origin, at.WaitAt(along, across));
        _liftPace = 0;
        ShowWhileCarried = true;
        CarriedPose = 0;
        Carrier = QueueFrame;
    }

    /// <summary>The waiting spot nearest to the wanted one where nobody stands yet; the wanted one when there is none.</summary>
    private int FreeWait(RopewayLine line, LiftLoading at, Core.WorldOrigin origin, int wanted)
    {
        // (nor where the lift's own people wait for that carrier)
        int taken = (int)RopewayService.CrowdOn(line, LiftBoarding.Served(line, at, RopewayService.TimeOf(line)).Carrier);
        foreach (var other in InTree)
        {
            if (other == this) continue;
            var (along, across) = other.AtLift(line, origin);
            for (int i = 0; i < at.Waits.Length; i++)
                if (Mathf.Abs(at.Waits[i].Up - along) < 0.3f && Mathf.Abs(at.Waits[i].Right - across) < 0.4f) taken |= 1 << i;
        }
        int free = LiftBoarding.NearestFree(wanted, at.Waits.Length, taken);
        return free < 0 ? wanted : free;
    }

    /// <summary>The place nearest to the wanted one on whose mark nobody stands; the wanted one when there is none.</summary>
    private int FreeMark(RopewayLine line, LiftLoading at, Core.WorldOrigin origin, int wanted)
    {
        int taken = (int)RopewayService.CrowdOn(line, LiftBoarding.Served(line, at, RopewayService.TimeOf(line)).Carrier);
        foreach (var other in InTree)
        {
            if (other == this || other.LiftLine != 0) continue;
            var (along, across) = other.AtLift(line, origin);
            if (LiftBoarding.OnLoadingLine(line, at, along, across)) taken |= 1 << LiftBoarding.PlaceAt(line, across);
        }
        int free = LiftBoarding.NearestFree(wanted, LiftBoarding.Places(line), taken);
        return free < 0 ? wanted : free;
    }

    /// <summary>Seconds until the carrier this body waits for is there.</summary>
    private double LiftQueueWait(RopewayLine line)
    {
        double time = RopewayService.TimeOf(line), rate = System.Math.Max(0.1, RopewayService.RateOf(line));
        var at = LiftLoading.Of(line);
        return System.Math.Max(0.1, (_liftGo ? RopewayMotion.NextAt(line, LiftBoarding.TakesAt(line, at.Load), time) : LiftBoarding.Served(line, at, time)).Wait) / rate;
    }

    /// <summary>The body's way to the loading line, on its simulator: to the gate, through it as it opens, onto the carrier.</summary>
    private (Vector3 At, float Yaw, Vector3 Velocity)? QueueFrame()
    {
        if (_lift is not { } line || Terrain?.Origin is not { } origin) return null;
        if (!RopewayService.IsOpen(line) || Ragdolled || Downed) Callable.From(LeaveLiftQueue).CallDeferred();
        var at = LiftLoading.Of(line);
        var (end, up, right) = LiftEnd(line, false, origin);
        var (along, across) = AtLift(line, origin);
        float dt = (float)GetPhysicsProcessDeltaTime(), goal = _liftGo ? at.Load : at.Waits[_liftMark].Up;
        float mark = _liftGo ? LiftBoarding.Across(line, _liftMark) : at.Waits[_liftMark].Right;
        double time = RopewayService.TimeOf(line);
        if (!_liftGo && Mathf.Abs(along - goal) < 0.15f && Mathf.Abs(across - mark) < 0.15f)
        {
            // at the gate: a place first, then through
            var (carrier, _) = LiftBoarding.Served(line, at, time);
            if (LiftBoarding.Gates(line, at, time, true) > 0.8f)
            {
                // a server still loading the line says no: asked again while the gate is open
                bool refused = _liftClaim is { Answered: true, Place: < 0 } && time - _liftClaim.Asked > 0.4;
                if (_liftClaim.Line != line || _liftClaim.Carrier != carrier || refused) AskLiftSeat(line, carrier, FreeMark(line, at, origin, _liftMark));
                if (_liftClaim is { Answered: true, Place: >= 0 })
                {
                    _liftMark = _liftClaim.Place;
                    _liftGo = true;
                }
            }
        }
        else if (_liftGo && LiftBoarding.OnLoadingLine(line, at, along, across) && Mathf.Abs(across - mark) < 0.3f)
        {
            if (WaitForCarrier(line, along, across)) return LiftFrame();
            if (_liftClaim is { Answered: true, Place: >= 0 }) mark = LiftBoarding.Across(line, _liftMark = _liftClaim.Place);
        }
        var way = up * (goal - along) + right * (mark - across);
        float left = way.Length();
        // there in time for the carrier
        float pace = _liftGo ? Mathf.Clamp(left / Mathf.Max(0.1f, (float)LiftQueueWait(line) - 0.5f), LiftBoarding.Walk, LiftBoarding.Hurry)
            // from outside a closed building it is far, and through its wall
            : line.Closed(false) ? Mathf.Clamp(left / 3, LiftBoarding.Walk, 6f) : LiftBoarding.Walk;
        _liftPace = Mathf.MoveToward(_liftPace, left < 0.02f ? 0 : pace, 5f * dt);
        float step = Mathf.Min(left, _liftPace * dt);
        var to = GlobalPosition + (left > 1e-4f ? way / left * step : Vector3.Zero);
        to.Y = LiftFloor(to, line.Closed(false), dt);
        // turned the way it goes, then as its waiting spot faces and up the line on the mark
        var wait = at.Waits[_liftMark];
        var face = left > 0.4f ? way : _liftGo ? up : right * wait.FaceRight + up * wait.FaceUp;
        float yaw = Mathf.Atan2(-face.X, -face.Z);
        _motion.Speed = step / dt;
        return (to, Mathf.LerpAngle(Rotation.Y, yaw, Core.MathX.Damp(8f, dt)), left > 1e-4f ? way / left * (step / dt) : Vector3.Zero);
    }

    /// <summary>
    /// The height a body moved by the station goes on at: the floor's, eased. In a <paramref name="closed"/> building of the map, which is solid
    /// from outside only, its low roof is no floor: the ground is.
    /// </summary>
    private float LiftFloor(Vector3 at, bool closed, float dt)
    {
        float floor = GroundUnder(at, SelfExclude);
        if (closed && Terrain != null && Terrain.TryGetHeight(at, out float ground) && Mathf.Abs(floor - ground) > 1f) floor = ground;
        return Mathf.Lerp(at.Y, floor, Core.MathX.Damp(12f, dt));
    }

    private readonly Core.RayQuery _roofRay = new();

    /// <summary>Whether a building stands over a spot (from above, the side its roof is solid from).</summary>
    public bool UnderRoof(Vector3 at)
    {
        if (Terrain == null || !Terrain.TryGetHeight(at, out float ground)) return false;
        return _roofRay.Cast(GetWorld3D().DirectSpaceState, at with { Y = ground + 60 }, at with { Y = ground + 1.8f }, CollisionMask & ~World.TreeColliders.Layer, SelfExclude).Count > 0;
    }

    private (RopewayLine? Line, double At) _liftWall = (null, double.NegativeInfinity);

    /// <summary>
    /// The lift in the closed building this body stands beside, since nobody gets nearer to it: its wall is within 3 m on the straight way
    /// there. Never at a door or a vehicle, whose E this is not. Looked for four times a second.
    /// </summary>
    private RopewayLine? LiftBehindWall()
    {
        if (Core.GameClock.Now - _liftWall.At < 0.25) return _liftWall.Line;
        _liftWall = (null, Core.GameClock.Now);
        if (Indoors || RopewayService.Instance?.ClosedNear(GlobalPosition) is not { } line || Terrain?.Origin is not { } origin) return null;
        if (!Npc && (UnitSport.Vehicles.VehicleReach.Current != null || Interiors.InteriorManager.Instance?.OutsideDoorInReach(this) != null)) return null;
        var from = GlobalPosition + Vector3.Up;
        var to = LiftEnd(line, false, origin).End - from;
        to = (to with { Y = 0 }).Normalized() * 3;
        if (_roofRay.Cast(GetWorld3D().DirectSpaceState, from, from + to, CollisionMask & ~World.TreeColliders.Layer, SelfExclude).Count > 0) _liftWall.Line = line;
        return _liftWall.Line;
    }

    /// <summary>The way out of a closed station at the top (#3459 gives them halls): the nearest place with no building over it nor a step beside it.</summary>
    private (float Right, float Up)? WayOutOf(RopewayLine line, Core.WorldOrigin origin)
    {
        var (end, up, right) = LiftEnd(line, true, origin);
        float ahead = LiftLoading.Of(line).Exit - line.Length;
        if (Terrain == null || !Terrain.TryGetHeight(end + up * ahead, out float level)) return null;
        return LiftBoarding.WayOut(ahead, 60, (r, u) =>
        {
            var at = end + right * r + up * u;
            // no cliff: not much steeper than the slope beside a station
            float way = Mathf.Sqrt(r * r + (u - ahead) * (u - ahead));
            return Terrain.TryGetHeight(at, out float g) && Mathf.Abs(g - level) < 1.5f + 0.6f * way
                && !UnderRoof(at) && !UnderRoof(at + right) && !UnderRoof(at - right) && !UnderRoof(at + up) && !UnderRoof(at - up);
        });
    }

    /// <summary>Gives up waiting, where it stands; inside a closed station, back where it came from.</summary>
    private void LeaveLiftQueue()
    {
        if (!LiftQueuing) return;
        if (_lift is { } line && line.Closed(false) && Terrain?.Origin is { } origin && UnderRoof(GlobalPosition))
        {
            var back = origin.ToWorld(_liftFrom.E, _liftFrom.N, 0);
            if (Terrain.TryGetHeight(back, out float ground)) GlobalPosition = back with { Y = ground + 0.1f };
        }
        ClearLift();
        LeaveLiftSeat();
        LetDown(Vector3.Zero, Rotation.Y);
    }

    private void LetDown(Vector3 velocity, float yaw)
    {
        if (_ride is SnowRide) ReleaseRiding(GlobalPosition, velocity, yaw);
        else Release(GlobalPosition, velocity);
    }

    // ---- off at the top ----

    /// <summary>At the unloading line: stood up, and on the way off.</summary>
    private void StepOffLift()
    {
        if (_lift is not { } line) return;
        _liftPace = RopewayMotion.Speed(line, LiftCarrier, RopewayService.TimeOf(line)) * RopewayService.RateOf(line);
        ClearLift();
        LeaveLiftSeat();
        _liftOff = line;
        _liftOffFor = 0;
        _liftOut = line.Closed(true) && Terrain?.Origin is { } origin ? WayOutOf(line, origin) : null;
        Carrier = OffFrame;
    }

    /// <summary>Straight on past the bull wheel and down to the ground, until the end of the way off or the rider's own first move.</summary>
    private (Vector3 At, float Yaw, Vector3 Velocity)? OffFrame()
    {
        if (_liftOff is not { } line || Terrain?.Origin is not { } origin) { _liftOff = null; return null; }
        float dt = (float)GetPhysicsProcessDeltaTime();
        _liftOffFor += dt;
        var (end, up, right) = LiftEnd(line, true, origin);
        if (_liftOut is { } spot) return WayOutFrame(end + right * spot.Right + up * spot.Up, dt);
        _liftPace = Mathf.MoveToward(_liftPace, _ride is SnowRide ? 2.6f : LiftBoarding.Walk, 2f * dt);
        var to = GlobalPosition + up * (_liftPace * dt);
        to.Y = LiftFloor(to, line.Closed(true), dt);
        float yaw = Mathf.Atan2(-up.X, -up.Z);
        bool own = _liftOffFor > 0.6 && OwnMove > 0.3f;
        if (own || _liftOffFor > 12 || (to - end).Dot(up) >= LiftLoading.Of(line).Exit - line.Length) Callable.From(OffLift).CallDeferred();
        _motion.Speed = _liftPace;
        return (to, yaw, up * _liftPace);
    }

    /// <summary>Through the walls of a closed station to a place outside, a little faster the farther it is; the stick waits until then.</summary>
    private (Vector3 At, float Yaw, Vector3 Velocity)? WayOutFrame(Vector3 spot, float dt)
    {
        var way = (spot - GlobalPosition) with { Y = 0 };
        float left = way.Length();
        if (left < 0.1f || _liftOffFor > 30) Callable.From(OffLift).CallDeferred();
        _liftPace = Mathf.MoveToward(_liftPace, Mathf.Clamp(left / 3, LiftBoarding.Walk, 6f), 3f * dt);
        float step = Mathf.Min(left, _liftPace * dt);
        var along = left > 1e-3f ? way / left : -GlobalTransform.Basis.Z;
        var to = GlobalPosition + along * step;
        to.Y = LiftFloor(to, true, dt);
        _motion.Speed = _liftPace;
        return (to, Mathf.LerpAngle(Rotation.Y, Mathf.Atan2(-along.X, -along.Z), Core.MathX.Damp(8f, dt)), along * _liftPace);
    }

    private void OffLift()
    {
        if (_liftOff == null) return;
        _liftOff = null;
        LetDown(-GlobalTransform.Basis.Z with { Y = 0 } * _liftPace, Rotation.Y);
    }

    /// <summary>Off any lift wherever it is, with nothing else done to the body: a respawn, a teleport.</summary>
    private void DropLift()
    {
        LeaveLiftSeat();
        if (_lift == null && _liftOff == null) return;
        ClearLift();
        _liftOff = null;
        Carrier = null;
        if (_carried) Uncarry();
    }

    // ---- drawn ----

    /// <summary>The rider on a chair, on every peer: legs hanging and hands in the lap, then feet on the rest and both fists on the bar.</summary>
    private void DrawLiftSeat(float bar)
    {
        bool holds = bar > 0.98f, skis = SnowRide.Is(RideKindId), board = RideKindId == (int)RideKind.Snowboard;
        // first person: no head of your own in front of the lens
        bool head = !(IsMultiplayerAuthority() && !_thirdPerson && !Npc);
        var want = (skis, holds, head, OutfitBits, AppearanceBits, (string?)FursuitCode, HumanMeshBuilder.FigureDetail);
        if (!LiftSeated || _liftSeatFor != want)
        {
            if (!LiftSeated)
            {
                _liftSeat = new SkinnedFigure { Name = "LiftSeat", MaterialOverride = HumanMeshBuilder.FigureMaterial(), Position = LiftBoardingMeshes.HipInBody };
                AddChild(_liftSeat);
                _liftSkis = null;
            }
            _liftSeat!.Show(new FigureLook(FigurePalette(RiderIndex()), Helmet: head && skis, Hat: head && !skis ? Hat : Headwear.None, Head: head, Grip: holds ? GripId.LapBar : GripId.None));
            if (skis != (_liftSkis != null))
            {
                _liftSkis?.QueueFree();
                _liftSkis = skis ? SnowRig.Gear(SkiPalette.ForRider(RiderIndex()), board) : null;
                if (_liftSkis != null) _liftSeat.AddChild(_liftSkis);
            }
            _liftSeatFor = want;
            _liftSeatBar = -1;
        }
        if (Mathf.IsEqualApprox(bar, _liftSeatBar)) return;
        _liftSeatBar = bar;
        float reach = Mathf.Clamp((bar - 0.55f) / 0.45f, 0f, 1f);
        HumanMeshBuilder.PoseChairlift(_liftSeat!, reach, board ? DragStance.Board : skis ? DragStance.Skis : DragStance.Walk);
        if (_liftSkis != null) _liftSkis.Transform = HumanMeshBuilder.ChairliftGear(reach, board);
    }

    /// <summary>
    /// The rider of a drag lift, on every peer: the bar behind the thighs, the near hand closed round its stem. On skis or a board the feet stay on
    /// the snow; on foot it walks, its steps told by the way made.
    /// </summary>
    private void DrawDragRider(RopewayLine line)
    {
        double time = RopewayService.TimeOf(line);
        float lean = LiftBoarding.Lean(line, LiftLoading.Of(line), LiftCarrier, time), stem = -LiftBoarding.Across(line, LiftSeat);
        bool holds = lean > 0.98f, snow = SnowRide.Is(RideKindId), board = RideKindId == (int)RideKind.Snowboard;
        bool head = !(IsMultiplayerAuthority() && !_thirdPerson && !Npc);
        var want = (snow, holds, head, OutfitBits, AppearanceBits, (string?)FursuitCode, HumanMeshBuilder.FigureDetail);
        if (!LiftSeated || _liftSeatFor != want)
        {
            if (!LiftSeated)
            {
                _liftSeat = new SkinnedFigure { Name = "LiftSeat", MaterialOverride = HumanMeshBuilder.FigureMaterial() };
                AddChild(_liftSeat);
                _liftSkis = null;
            }
            _liftSeat!.Show(new FigureLook(FigurePalette(RiderIndex()), Helmet: head && snow, Hat: head && !snow ? Hat : Headwear.None, Head: head, Grip: holds ? HumanMeshBuilder.DragGrip(stem) : GripId.None));
            if (snow && _liftSkis == null)
            {
                _liftSkis = SnowRig.Gear(SkiPalette.ForRider(RiderIndex()), board);
                _liftSeat.AddChild(_liftSkis);
            }
            _liftSeatFor = want;
        }
        // the snow's rise under the feet
        var ahead = -GlobalBasis.Z * 0.6f;
        float slope = Terrain != null && Terrain.TryGetHeight(GlobalPosition + ahead, out float over) && Terrain.TryGetHeight(GlobalPosition - ahead, out float under)
            ? Mathf.Clamp((over - under) / 1.2f, -0.7f, 0.7f) : 0;
        float moving = RopewayMotion.Speed(line, LiftCarrier, time) * RopewayService.RateOf(line);
        float walked = Mathf.PosMod(RopewayMotion.Loop(line, LiftCarrier, time) / HumanMeshBuilder.DragStride, 1);
        HumanMeshBuilder.PoseDragLift(_liftSeat!, board ? DragStance.Board : snow ? DragStance.Skis : DragStance.Walk, stem, lean, walked, moving, slope);
        if (_liftSkis != null) LiftBoardingMeshes.PlaceOnSnow(_liftSkis, board, slope);
    }
}
