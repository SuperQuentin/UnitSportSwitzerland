using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace UnitSport.World.Ropeways;

/// <summary>
/// A place in a station's own frame (<see cref="LiftStationPlan"/>): metres to the right of the way up the line, metres up
/// the line and metres above the station's ground, and the flat way one faces there (a unit vector in the same axes).
/// </summary>
public readonly record struct LiftSpot(float Right, float Up, float Y, float FaceRight, float FaceUp)
{
    /// <summary>This place moved in the frame's axes, facing the same way.</summary>
    public LiftSpot Moved(float right, float up, float y = 0) => this with { Right = Right + right, Up = Up + up, Y = Y + y };
}

/// <summary>A rectangle along the frame's axes, m.</summary>
public readonly record struct LiftRect(float Right0, float Up0, float Right1, float Up1)
{
    public float Width => Right1 - Right0;
    public float Depth => Up1 - Up0;
    public (float Right, float Up) Centre => ((Right0 + Right1) / 2, (Up0 + Up1) / 2);

    public bool Contains(float right, float up, float slack = 0) =>
        right >= Right0 - slack && right <= Right1 + slack && up >= Up0 - slack && up <= Up1 + slack;

    public bool Overlaps(in LiftRect o) => Right0 < o.Right1 && o.Right0 < Right1 && Up0 < o.Up1 && o.Up0 < Up1;

    public LiftRect Grown(float by) => new(Right0 - by, Up0 - by, Right1 + by, Up1 + by);

    public LiftRect Over(in LiftRect o) =>
        new(Math.Min(Right0, o.Right0), Math.Min(Up0, o.Up0), Math.Max(Right1, o.Right1), Math.Max(Up1, o.Up1));

    /// <summary>The rectangle between two opposite corners, whichever they are.</summary>
    public static LiftRect Between(float rightA, float upA, float rightB, float upB) =>
        new(Math.Min(rightA, rightB), Math.Min(upA, upB), Math.Max(rightA, rightB), Math.Max(upA, upB));
}

/// <summary>
/// Where a carrier takes people or lets them go: when it is <paramref name="Q"/> m round (<see cref="LiftProfile"/>), or
/// within <paramref name="Reach"/> m of there.
/// </summary>
/// <param name="Q">Metres round, what <see cref="RopewayMotion.NextAt"/> takes.</param>
/// <param name="Reach">How far before and after <paramref name="Q"/> it can still be done, m.</param>
/// <param name="SecondTrack">A cable car's second cabin (carrier 1), on the track to the left. Its Q is its own.</param>
/// <param name="Carrier">The carrier's middle there, on the floor, facing the way it goes (a cable car: up the line).</param>
/// <param name="Seats">
/// A chair's or a bar's places from left to right as its riders face: their feet as they sit down or stand up. Empty for a cabin.
/// </param>
/// <param name="Stand">Where one stands to step in, or lands stepping out, facing the carrier; for a chair, its middle seat.</param>
public sealed record LiftBerth(double Q, float Reach, bool SecondTrack, LiftSpot Carrier, IReadOnlyList<LiftSpot> Seats, LiftSpot Stand);

/// <summary>
/// The lane people wait in, from its <paramref name="Head"/> (the front, facing the carriers) back to the pass gates.
/// </summary>
/// <param name="Abreast">People side by side in a row.</param>
/// <param name="RowGap">From one row to the next, m (skis need more than shoes).</param>
public sealed record LiftQueue(LiftSpot Head, float Length, float Width, int Abreast, float RowGap)
{
    public int Places => Abreast * Math.Max(1, (int)(Length / RowGap));

    /// <summary>The place of the <paramref name="i"/>-th in the queue (0 at the front), facing the front.</summary>
    public LiftSpot At(int i)
    {
        int row = i / Abreast;
        float across = (i % Abreast + 0.5f) * Width / Abreast - Width / 2;
        return Back(row * RowGap, across);
    }

    /// <summary>The place <paramref name="back"/> m behind the front and <paramref name="across"/> m to the right of the middle.</summary>
    public LiftSpot Back(float back, float across = 0) =>
        Head.Moved(-Head.FaceRight * back + Head.FaceUp * across, -Head.FaceUp * back - Head.FaceRight * across);

    /// <summary>The ground it covers.</summary>
    public LiftRect Area
    {
        get
        {
            LiftSpot a = Back(0, -Width / 2), b = Back(Length, Width / 2);
            return LiftRect.Between(a.Right, a.Up, b.Right, b.Up);
        }
    }
}

/// <summary>
/// The control cabin. <paramref name="Door"/> stands outside it, facing in; <paramref name="Desk"/> inside, facing the carriers.
/// </summary>
public sealed record LiftBooth(LiftRect Area, float Height, LiftSpot Door, LiftSpot Desk);

/// <summary>The way off past the top of a chairlift or a drag lift: a gentle slope straight ahead of the unloading place, or to one side past it.</summary>
/// <param name="Start">Its upper edge's middle, facing down it.</param>
/// <param name="Drop">How much lower its end is, m.</param>
public sealed record LiftExit(LiftSpot Start, float Length, float Width, float Drop)
{
    public LiftSpot End => Start.Moved(Start.FaceRight * Length, Start.FaceUp * Length, -Drop);

    public LiftRect Area => LiftRect.Between(Start.Right - Start.FaceUp * Width / 2, Start.Up - Start.FaceRight * Width / 2, End.Right + Start.FaceUp * Width / 2, End.Up + Start.FaceRight * Width / 2);
}

/// <summary>
/// One end of a lift as people use it (#3383, docs/plans/ropeways-real.md): what the station's mesh and collision are built
/// from, and what gates, prompts, bots, queues and staff read. Pure, from the line alone, so every peer has the same one
/// with nothing sent; <see cref="Of"/> keeps it with the line.
/// <list type="bullet">
/// <item><b>The frame</b>, the same at both ends: the origin is under the end of the way up's cable, on the station's
/// ground; <c>Up</c> is up the line, <c>Right</c> to the right of that, so the return side (or a cable car's second track)
/// is at <c>Right = -Side</c>. In Godot's axes <c>(x, y, z) = (Right, Y, -Up)</c>.</item>
/// <item><b>The line</b> leaves towards +Up at the bottom and -Up at the top. <see cref="Past"/> is the other way, where the
/// bull wheel's far side, the queue and the way out of a cabin station are.</item>
/// <item><b>Heights</b> come from the carriers: the floor is where a seat is at the right height, or a cabin's floor level with it.</item>
/// <item><b>Carriers turn to the left</b> at both ends, so the outside, where a gondola is boarded, is always on their right.</item>
/// </list>
/// </summary>
public sealed class LiftStationPlan
{
    /// <summary>Between two seats, m: the bench's places as the riders are drawn.</summary>
    public const float SeatPitch = 0.6f;
    /// <summary>A cabin station's floor above its ground, m.</summary>
    public const float CabinFloor = 0.2f;
    /// <summary>A person's half width, m: how far from a passing carrier one stands.</summary>
    private const float Body = 0.45f;

    public RopewayLine Line { get; }
    public bool Top { get; }
    /// <summary>Which way along Up the station lies from the end: -1 at the bottom, 1 at the top.</summary>
    public int Past => Top ? 1 : -1;

    /// <summary>How far above the ground people walk, m: 0 on the snow of a chair or a drag lift.</summary>
    public float Floor { get; }
    /// <summary>The cable above the ground at the end, m.</summary>
    public float Cable { get; }
    /// <summary>The station's ground, m above sea level. From the map's cable where the ground is not known (<see cref="RopewayLine.Grounded"/>).</summary>
    public float GroundAlt { get; }

    /// <summary>What a carrier sweeps to either side of its way, m.</summary>
    public float HalfWidth { get; }
    /// <summary>How far a cable car's cabin reaches past the end and up the line as it stands there, m.</summary>
    public float Reach { get; }
    /// <summary>The level part, its corners in order round it (anticlockwise seen from above).</summary>
    public IReadOnlyList<LiftSpot> Platform { get; }
    /// <summary>Whether that part is built: a drag lift's people stand on the snow as it lies.</summary>
    public bool Graded => Line.Kind is not (RopewayKind.TBar or RopewayKind.RopeTow);
    /// <summary>The box round <see cref="Platform"/>.</summary>
    public LiftRect Bounds { get; }
    /// <summary>The carriers' own strip of a cabin station, at the ground's height, lower than the floor; null when they pass over the floor.</summary>
    public LiftRect? Lane { get; }

    /// <summary>Where people get on: none at the top of a chairlift or a drag lift.</summary>
    public IReadOnlyList<LiftBerth> Loading { get; }
    /// <summary>Where they get off: none at the bottom of one.</summary>
    public IReadOnlyList<LiftBerth> Unloading { get; }
    /// <summary>
    /// A chairlift's boarding gates, one per seat in the same order as <see cref="LiftBerth.Seats"/>: where its rider waits,
    /// just outside the leaf, facing in. The ways from gate to seat never cross.
    /// </summary>
    public IReadOnlyList<LiftSpot> Gates { get; }
    /// <summary>A loading carpet, moving up the line under the loading place; null without one.</summary>
    public LiftRect? Carpet { get; }
    /// <summary>The carpet's speed, m/s: half the chair's, which so comes at them half as fast.</summary>
    public float CarpetSpeed { get; }

    /// <summary>
    /// Where people wait. Usually out to the right of a chairlift's gates, straight back from a cabin's platform; where the ground falls away
    /// there or a neighbour's walls stand (<see cref="RopewayLine.Turn"/>): 1 back along the way from behind the gates, or out to the side of
    /// a cabin's platform; 2 from up the line, or on the platform's other side. Its places are at the platform's height: the ground's is
    /// <see cref="Walks"/>'.
    /// </summary>
    public LiftQueue? Queue { get; }
    /// <summary>The pass gates at the back of the queue, facing into it.</summary>
    public IReadOnlyList<LiftSpot> PassGates { get; }
    /// <summary>The control cabin, at the first of its places where no neighbour's walls or another lift's people are (<see cref="RopewayLine.Booth"/>).</summary>
    public LiftBooth Booth { get; }
    /// <summary>The building round a closed station (R6); null in the open, and where people cannot get in.</summary>
    public LiftHall? Hall { get; }
    /// <summary>Where it may stand, the usual place first: all see the carriers, not all are free of the queue wherever that is.</summary>
    public IReadOnlyList<LiftBooth> BoothPlaces { get; }
    public LiftExit? Exit { get; }
    /// <summary>Where one who got off has left the station, facing away from it; null where nobody gets off.</summary>
    public LiftSpot? WayOut { get; }
    /// <summary>The boards: their middle, facing whoever reads them.</summary>
    public IReadOnlyList<LiftSpot> Boards { get; }
    /// <summary>A closed station's board over its first door, outside, above the door's small roof: its middle, in the plan's own height. Null at an open one.</summary>
    public LiftSpot? DoorBoard { get; }

    /// <summary>The bull wheel's middle, at the cable's height, and its radius; radius 0 on a cable car, which has none here.</summary>
    public LiftSpot Wheel { get; }
    public float WheelRadius { get; }

    private static readonly ConditionalWeakTable<LiftProfile, LiftStationPlan[]> Kept = new();

    /// <summary>A line's station: the same object as long as the line is (a line told more by OSM gets new ones).</summary>
    public static LiftStationPlan Of(RopewayLine line, bool top) =>
        Kept.GetValue(line.Profile, _ => [new LiftStationPlan(line, false), new LiftStationPlan(line, true)])[top ? 1 : 0];

    public LiftStationPlan(RopewayLine line, bool top)
    {
        Line = line;
        Top = top;
        var p = line.Profile;
        int past = Past, on = -past;
        float side = line.Side, length = line.Length;
        bool chair = line.Kind == RopewayKind.Chair, cabin = line.Cabin;
        int seats = line.Kind switch
        {
            RopewayKind.Chair => Math.Clamp(line.Seats, 1, 8),
            RopewayKind.TBar => Math.Clamp(line.Seats, 1, 2),
            RopewayKind.RopeTow => 1,
            _ => 0,
        };

        // ---- heights: a rider's feet hang 0.5 m below the seat; a cabin's floor is level with the station's
        Floor = cabin ? CabinFloor : 0f;
        Cable = line.StationCable;
        GroundAlt = line.At(top ? length : 0).Alt - Cable;

        // ---- the carriers
        HalfWidth = line.Kind switch
        {
            RopewayKind.Chair => seats * SeatPitch / 2 + 0.1f,
            RopewayKind.Gondola => 0.95f,
            RopewayKind.CableCar => line.Small ? 1.1f : 2.1f,
            RopewayKind.TBar => 0.5f,
            _ => 0.2f,
        };
        float half = HalfWidth, radius = line.Shuttle ? 0 : side / 2;
        WheelRadius = radius;
        Wheel = new LiftSpot(-side / 2, 0, Cable, 0, on);
        float outside = half + Body;                       // from the cable to a person beside it
        Reach = line.Small ? 1.5f : 2.2f;
        float far = line.Shuttle ? Reach : radius + half;   // how far past the end the carriers reach

        var loading = new List<LiftBerth>();
        var unloading = new List<LiftBerth>();
        var gates = new List<LiftSpot>();
        var pass = new List<LiftSpot>();
        var boards = new List<LiftSpot>();
        Loading = loading; Unloading = unloading; Gates = gates; PassGates = pass; Boards = boards;

        if (cabin)
        {
            const float walk = 3f;   // the platform's width beside the carriers
            if (line.Shuttle)
            {
                double q = top ? length : 0;
                foreach (bool second in new[] { false, true })
                {
                    if (line.Only is { } only && only != (second ? 1 : 0)) continue;   // that cabin runs shut
                    // from outside the tracks, or both from the platform between them
                    float x = second ? -side : 0, out_ = second != line.Island ? -1 : 1;
                    var berth = new LiftBerth(q, 0.1f, second, new LiftSpot(x, 0, Floor, 0, 1), [],
                        new LiftSpot(x + out_ * outside, 0, Floor, -out_, 0));
                    loading.Add(berth);
                    unloading.Add(berth);
                }
            }
            else
            {
                float slow = (float)p.Platform, at = slow / 2, reach = Math.Max(0.2f, slow / 2 - 0.5f);
                // a neighbour's walls may leave one side alone to get on and off at
                LiftBerth Berth(bool usual, double upQ, double downQ)
                {
                    bool up = line.Served(top) is { } only ? only == 0 : usual;
                    return new LiftBerth(up ? upQ : downQ, reach, false, new LiftSpot(up ? 0 : -side, on * at, Floor, 0, up ? 1 : -1), [],
                        new LiftSpot(up ? outside : -side - outside, on * at, Floor, up ? -1 : 1, 0));
                }
                if (top)
                {
                    unloading.Add(Berth(true, length - at, length + p.Turn + at));
                    loading.Add(Berth(false, length - at, length + p.Turn + at));
                }
                else
                {
                    unloading.Add(Berth(false, at, p.Round - p.Turn - at));
                    loading.Add(Berth(true, at, p.Round - p.Turn - at));
                }
            }
            float reachOn = line.Shuttle ? Reach : (float)p.Platform;
            Lane = LiftRect.Between(-side - half - 0.1f, past * (far + 0.1f), half + 0.1f, on * reachOn);
            float edge = past * (far + walk);
            Bounds = LiftRect.Between(-side - half - walk, edge, half + walk, on * reachOn);

            float? asked = line.Long(top);
            if (line.Served(top) is { } track)
            {
                // beside the one track people reach, in and out next to each other from its outer side: nothing lies behind the end
                float x = track == 0 ? 0 : -side, away = track == 0 ? 1 : -1, outer = x + away * (half + walk);
                Bounds = LiftRect.Between(x + away * (half + 0.1f), past * (far + 0.1f), outer, on * reachOn);
                Queue = new LiftQueue(new LiftSpot(outer, past * 1.2f, 0, -away, 0), Math.Min(5, asked ?? 5), 1.6f, 2, 1.1f);
                WayOut = new LiftSpot(outer + away * 1.5f, on * 1.1f, 0, away, 0);
                BoothPlaces =
                [
                    MakeBooth(outer - away * 1.3f, past * (far + 1.4f), 0, on),
                    MakeBooth(outer + away * 0.2f, on * (reachOn + 1.4f), 0, past),   // on the platform's other end, outside the portal's posts
                    MakeBooth(outer + away * 0.2f, past * (far + 1.4f), 0, on),
                    MakeBooth(outer - away * 1.3f, on * (reachOn + 1.4f), 0, past),   // where all that is taken: round a post
                ];
                boards.Add(Queue.Back(Queue.Length).Moved(0, 0, 2.7f) with { FaceRight = away });
                boards.Add(new LiftSpot(outer, on * 1.1f, Floor + 2.7f, -away, 0));
            }
            else if (line.Shuttle && line.Island)
            {
                // one platform between the tracks, in and out behind it side by side; the booth behind the first cabin
                edge = past * (far + 1.6f);
                float middle = -side / 2, way = (side / 2 - half - 0.1f) / 2;
                Bounds = LiftRect.Between(-side + half + 0.1f, edge, -half - 0.1f, on * reachOn);
                float room = line.Room(top) is { } free ? Math.Clamp(free - far - 1.6f, 2f, 8f) : 8f;
                Queue = new LiftQueue(new LiftSpot(middle + way, edge, 0, 0, on), room, 1.6f, 2, 1.1f);
                WayOut = new LiftSpot(middle - way, edge + past * 1.5f, 0, 0, past);
                BoothPlaces = [MakeBooth(0.2f, past * (far + 1.55f), 0, on), MakeBooth(-side - 0.2f, past * (far + 1.55f), 0, on)];
                boards.Add(Queue.Back(Queue.Length).Moved(0, 0, 2.7f) with { FaceUp = past });
                boards.Add(new LiftSpot(middle - way, edge, Floor + 2.7f, 0, on));
            }
            else
            {
                // in on the side they load at, out on the side they get off at, the booth between, all behind the wheel
                float right = half + walk / 2, left = -side - right;
                float inX = top && !line.Shuttle ? left : right, outX = top && !line.Shuttle ? right : left;
                if (line.Turn(top) == 2) (inX, outX) = (outX, inX);   // round behind the carriers from the other side
                float queue = asked ?? 8;
                // turned out to the side, at the platform's back corner (a cable car's clear of the portal's post there)
                Queue = line.Turn(top) == 1
                    ? new LiftQueue(new LiftSpot(inX > -side / 2 ? Bounds.Right1 : Bounds.Right0, edge - past * (line.Shuttle ? 2.05f : 1.3f), 0, inX > -side / 2 ? -1 : 1, 0), queue, 2.1f, 3, 1.1f)
                    : new LiftQueue(new LiftSpot(inX, edge, 0, 0, on), queue, 2.1f, 3, 1.1f);
                WayOut = new LiftSpot(outX, edge + past * 1.5f, 0, 0, past);
                BoothPlaces =
                [
                    MakeBooth(-side / 2, edge + past * 1.3f, 0, on),
                    MakeBooth(Bounds.Right0 - 1.3f, 0, 1, 0), MakeBooth(Bounds.Right1 + 1.3f, 0, -1, 0),   // beside the platform
                ];
                boards.Add(Facing(Queue.Back(Queue.Length)));
                boards.Add(new LiftSpot(outX, edge, Floor + 2.7f, 0, on));
            }
        }
        else
        {
            float at = Math.Min(2.5f, length / 4);
            float x0 = -(seats - 1) * SeatPitch / 2;
            LiftBerth Berth(double q, float up, float reach)
            {
                var places = new LiftSpot[seats];
                for (int i = 0; i < seats; i++) places[i] = new LiftSpot(x0 + i * SeatPitch, up, 0, 0, 1);
                var middle = new LiftSpot(0, up, 0, 0, 1);
                return new LiftBerth(q, reach, false, middle, places, middle);
            }
            LiftRect area;
            if (!top)
            {
                loading.Add(Berth(at, at, 0.5f));
                float gateX = half + Body + 0.35f, back = 0;
                if (chair)
                {
                    // the farthest seat's gate is the foremost, so nobody walks across anybody
                    for (int i = 0; i < seats; i++) gates.Add(new LiftSpot(gateX, at - i * SeatPitch, 0, -1, 0));
                    back = (seats - 1) * SeatPitch;
                    if (seats >= 6 || !line.Detachable && line.Speed >= 2.2f)
                    {
                        Carpet = new LiftRect(-half, Math.Max(0, at - 2.2f), half, at + 0.4f);
                        CarpetSpeed = (float)p.StationSpeed / 2;
                    }
                }
                int abreast = chair ? Math.Max(2, seats) : seats;
                if (line.Turn(false) > 0) abreast = Math.Min(3, abreast);   // along the carriers' way, on a platform no wider for it than need be
                float width = abreast * SeatPitch + 0.4f, beside = gateX - 0.25f + width / 2, queue = line.Long(false) ?? 9;
                Queue = line.Turn(false) switch
                {
                    // from behind the gates, or from up the line, along the carriers' way
                    1 => new LiftQueue(new LiftSpot(beside, at - back - 0.8f, 0, 0, 1), queue, width, abreast, 1.9f),
                    2 => new LiftQueue(new LiftSpot(beside, at + 0.8f, 0, 0, -1), queue, width, abreast, 1.9f),
                    _ => new LiftQueue(new LiftSpot(gateX + (chair ? 1.1f : 0), at - back / 2, 0, -1, 0), queue, width, abreast, 1.9f),
                };
                // level where one waits at a gate, sits down and is carried off: the queue goes over the ground
                area = new LiftRect(-half - 0.3f, at - back - 0.8f, line.Turn(false) > 0 ? beside + width / 2 + 0.2f : gateX + 0.6f, at + (chair ? 1.6f : 0.8f));
                boards.Add(Facing(Queue.Back(Queue.Length)));
            }
            else
            {
                unloading.Add(Berth(length - at, -at, 0.5f));
                // over the wheel's far side the ground is still level: the slope starts once clear of the turning carriers
                float wide = 2 * half + 2, ahead = far + 0.3f, run = line.Long(true) ?? 9;
                // straight on, or where the hill falls away there or something stands in it, off to the right (1) or the left (2)
                int turn = line.Turn(true);
                if (turn == 0) area = new LiftRect(-wide / 2, -at - 1f, wide / 2, ahead);
                else area = new LiftRect(-wide / 2, -at - 1f, wide / 2, ahead + 4.4f);
                Exit = turn == 0
                    ? new LiftExit(new LiftSpot(0, ahead, 0, 0, 1), run, wide, 1.1f)
                    : new LiftExit(new LiftSpot(turn == 1 ? wide / 2 : -wide / 2, ahead + 2.2f, 0, turn == 1 ? 1 : -1, 0), run, 4f, 1.1f);
                WayOut = Exit.End;
                boards.Add(new LiftSpot(half + 1.6f, ahead, 2.7f, 0, -1));
            }
            float across = -side - half - 2.1f;
            BoothPlaces =
            [
                MakeBooth(across, on * at, 1, 0),   // on the far side from the riders, looking at them across the line
                // behind the wheel; at the top, where they leave that way, beside them
                top ? MakeBooth(half + 2.3f, on * at, -1, 0) : MakeBooth(-side / 2, past * (far + 1.5f), 0, on),
                MakeBooth(across, past * (far + 1.5f), 1, 0),
                top ? MakeBooth(across, on * (at + 5), 1, 0) : MakeBooth(half + 2.3f, at + 3.3f, -1, 0),
            ];
            Bounds = area;
        }

        Booth = BoothPlaces[Math.Clamp(line.Booth(top), 0, BoothPlaces.Count - 1)];
        if (line.Hall(top) is { } walls)
        {
            var room = walls.Grown(-LiftHall.Thick - LiftHall.Clear);
            // the queue as long as there is room to walk round its end
            if (Queue is { } long_)
            {
                var back = long_.Back(1) is var one ? (Right: one.Right - long_.Head.Right, Up: one.Up - long_.Head.Up) : default;
                float free = back.Right != 0 ? back.Right > 0 ? room.Right1 - long_.Head.Right : long_.Head.Right - room.Right0 : back.Up > 0 ? room.Up1 - long_.Head.Up : long_.Head.Up - room.Up0;
                Queue = long_ with { Length = Math.Clamp(free - LiftHall.RoundIt, LiftHall.ShortQueue, Math.Max(LiftHall.ShortQueue, long_.Length)) };
                boards[0] = Facing(Queue.Back(Queue.Length));
            }
            // the first place it fits at that leaves a way in behind the carriers
            LiftBooth? fits = null;
            foreach (var place in BoothPlaces)
            {
                var a = place.Area;
                if (a.Right0 < room.Right0 || a.Right1 > room.Right1 || a.Up0 < room.Up0 || a.Up1 > room.Up1 || Queue is { } q && q.Area.Overlaps(a)) continue;
                Booth = place;
                Hall = new LiftHall(this, walls, line.Doors(top));
                if (Hall.Doors.Count > 0 && Hall.Leads(this, Hall.Doors[0])) { fits = place; break; }
                fits ??= place;
            }
            if (fits != null) Booth = fits;
            Hall = new LiftHall(this, walls, line.Doors(top));
            // out through the door farthest from the queue
            if (Hall.Doors.Count > 0)
            {
                var tail = Queue is { } t ? t.Back(t.Length) : default;
                LiftSpot best = Hall.Doors[0].Sill;
                foreach (var d in Hall.Doors)
                    if (Away(d.Sill) > Away(best)) best = d.Sill;
                WayOut = best.Moved(best.FaceRight * 1.5f, best.FaceUp * 1.5f);
                if (Exit is { } on_)
                {
                    Exit = on_ with { Start = Hall.Doors[0].Sill, Width = Hall.Doors[0].Width };
                    WayOut = Exit.End;
                }
                var front = Hall.Doors[0].Sill;
                DoorBoard = front.Moved(front.FaceRight * 0.12f, front.FaceUp * 0.12f) with { Y = Floor + LiftHall.DoorHigh + 0.75f };
                float Away(LiftSpot d) => Math.Abs(d.Right - tail.Right) + Math.Abs(d.Up - tail.Up);
            }
        }
        // inside, only the boards that have room there
        if (Hall is { } within) boards.RemoveAll(b => !Holds(within.Inside, b, (Queue is { } q ? Math.Max(q.Width + 0.4f, LiftBoardWide) : LiftBoardWide) / 2 + 0.2f));
        if (Queue != null && !top)
        {
            int lanes = Math.Max(1, (int)(Queue.Width / 1f));
            for (int i = 0; i < lanes; i++) pass.Add(Queue.Back(Queue.Length, (i + 0.5f) * Queue.Width / lanes - Queue.Width / 2));
        }
        var b = Bounds;
        Platform =
        [
            new LiftSpot(b.Right0, b.Up0, Floor, 0, 1), new LiftSpot(b.Right1, b.Up0, Floor, 0, 1),
            new LiftSpot(b.Right1, b.Up1, Floor, 0, 1), new LiftSpot(b.Right0, b.Up1, Floor, 0, 1),
        ];
    }

    /// <summary>A board over the back of a queue, read by those who come to it.</summary>
    private static LiftSpot Facing(LiftSpot back) => back.Moved(0, 0, 2.7f) with { FaceRight = -back.FaceRight, FaceUp = -back.FaceUp };

    /// <summary>
    /// The ways on foot off the platform, over the ground as it is there: the queue's first when there is one, then the way out or the exit.
    /// </summary>
    /// <param name="ground">The terrain at a place of the frame (right, up), m above the station's ground.</param>
    public List<LiftWalk> Walks(Func<float, float, float> ground)
    {
        var walks = new List<LiftWalk>();
        if (Hall is { } hall)
        {
            // from each door's sill
            foreach (var door in hall.Doors)
                walks.Add(Exit is { } off && off.Start == door.Sill ? new LiftWalk(door.Sill, door.Width, off.Length, ground, LiftWalk.Snow) : new LiftWalk(door.Sill, door.Width, 1.5f, ground));
            return walks;
        }
        var b = Bounds;
        // from the platform's edge outwards, wherever in it the way begins
        float? slope = Graded ? null : 0;
        void Way(LiftSpot from, float faceRight, float faceUp, float width, float lane, float gentle)
        {
            float gap = faceRight != 0 ? faceRight > 0 ? b.Right1 - from.Right : from.Right - b.Right0 : faceUp > 0 ? b.Up1 - from.Up : from.Up - b.Up0;
            var edge = new LiftSpot(from.Right + faceRight * gap, from.Up + faceUp * gap, Floor, faceRight, faceUp);
            walks.Add(new LiftWalk(edge, width, Math.Max(1, lane - gap), ground, slope ?? gentle));
        }
        if (Queue is { } q) Way(q.Head, -q.Head.FaceRight, -q.Head.FaceUp, q.Width, q.Length, LiftWalk.Gentle);
        if (Exit is { } exit) Way(exit.Start, exit.Start.FaceRight, exit.Start.FaceUp, exit.Width, exit.Length, LiftWalk.Snow);
        else if (WayOut is { } way) Way(way, way.FaceRight, way.FaceUp, 1.6f, 1.5f, LiftWalk.Gentle);
        return walks;
    }

    /// <summary>What stays free between a cabin's side and a post's face where people get on, m (R6), and from there to the post's middle.</summary>
    public const float FreeBeside = 1.2f, PostHalf = 0.33f, Passing = FreeBeside + PostHalf;

    /// <summary>A cable car's portal over both tracks: its columns stand at these two places across the line and these two along it.</summary>
    public (float X0, float X1, float Back, float Front) Portal
    {
        get
        {
            int past = Past, on = -past;
            float side = Line.Side, half = HalfWidth;
            // with no room outside the tracks nor behind them it stands close beside the cabins, on the line's side
            if (Line.Island) return (-side - half - 0.6f, half + 0.6f, on * 0.5f, on * 4.5f);
            // nor before the platform's outer side where the people of the one cabin come from
            // (on their own side it stands off the cabin by a person's room)
            if (Line.Only is { } track) return (-side - half - (track == 1 ? Passing : 0.6f), half + (track == 0 ? Passing : 0.6f), on * 2.9f, on * 6f);
            return (-side - half - 2.6f, half + 2.6f, past * 4.6f, on * 1.8f);
        }
    }

    /// <summary>The control cabin's floor: on the ground as it is there, a little over the highest of it, m.</summary>
    public float BoothFloor(Func<float, float, float> ground)
    {
        if (Hall != null) return Floor + 0.06f;
        float high = float.MinValue;
        for (int i = 0; i <= 2; i++)
            for (int k = 0; k <= 2; k++) high = Math.Max(high, ground(Booth.Area.Right0 + Booth.Area.Width * i / 2, Booth.Area.Up0 + Booth.Area.Depth * k / 2));
        return Math.Clamp(high, -4f, 1f) + 0.06f;
    }

    /// <summary>The height one stands at on a place of the frame: the platform, a way's deck or the ground.</summary>
    public float Height(IReadOnlyList<LiftWalk> walks, LiftSpot at, Func<float, float, float> ground)
    {
        if (Booth.Area.Contains(at.Right, at.Up)) return BoothFloor(ground);
        if (Hall is { } way && way.Doors.Any(d => d.Passage > 0 && LiftHall.Way(d).Contains(at.Right, at.Up))) return Floor;
        if (Hall is { } hall && hall.Area.Contains(at.Right, at.Up)) return hall.Strips(this).Exists(s => s.Contains(at.Right, at.Up)) ? 0 : Floor;
        // (a platform between two tracks lies within the strip's rectangle)
        if (Graded && Bounds.Contains(at.Right, at.Up)) return Lane is { } lane && !Line.Island && lane.Contains(at.Right, at.Up) ? 0 : Floor;
        foreach (var w in walks)
            if (w.Area.Contains(at.Right, at.Up)) return w.Height((at.Right - w.Start.Right) * w.Start.FaceRight + (at.Up - w.Start.Up) * w.Start.FaceUp);
        return ground(at.Right, at.Up);
    }

    /// <summary>A board's width without its posts, m (<c>LiftBoardMeshes.BoardWidth</c>).</summary>
    private const float LiftBoardWide = 2.6f;

    private static bool Holds(in LiftRect room, LiftSpot board, float half) =>
        room.Contains(board.Right + board.FaceUp * half, board.Up - board.FaceRight * half) && room.Contains(board.Right - board.FaceUp * half, board.Up + board.FaceRight * half);

    /// <summary>A control cabin round a middle, its desk facing the carriers and its door on the opposite side.</summary>
    private static LiftBooth MakeBooth(float right, float up, float faceRight, float faceUp)
    {
        const float half = 1.2f;
        var middle = new LiftSpot(right, up, 0, faceRight, faceUp);
        return new LiftBooth(new LiftRect(right - half, up - half, right + half, up + half), 2.5f,
            middle.Moved(-faceRight * (half + 0.5f), -faceUp * (half + 0.5f)), middle.Moved(faceRight * 0.4f, faceUp * 0.4f));
    }

    /// <summary>
    /// The carriers' way through the station: the cable's place <paramref name="q"/> m round, facing the way it goes there
    /// (on a cable car, the first track, facing up). True to <see cref="RopewayMotion.Place"/> as far as the line is straight.
    /// </summary>
    public LiftSpot Way(double q)
    {
        var p = Line.Profile;
        double end = Top ? p.Length : 0;
        if (Line.Shuttle) return new LiftSpot(0, (float)((q <= p.Length ? q : 2 * p.Length - q) - end), Cable, 0, 1);
        q %= p.Round;
        if (q < 0) q += p.Round;
        if (q <= p.Length) return new LiftSpot(0, (float)(q - end), Cable, 0, 1);
        bool atTop = q < p.Length + p.Turn;
        if (!atTop && q <= p.Round - p.Turn) return new LiftSpot(-Line.Side, (float)(2 * p.Length + p.Turn - q - end), Cable, 0, -1);
        double a = Math.PI * (atTop ? q - p.Length : q - 2 * p.Length - p.Turn) / p.Turn;
        double sign = atTop ? 1 : -1, cos = Math.Cos(a) * sign, sin = Math.Sin(a) * sign, r = Line.Side / 2.0;
        return new LiftSpot((float)(-r * (1 - cos)), (float)(r * sin + (atTop ? p.Length : 0) - end), Cable, (float)-sin, (float)cos);
    }

    /// <summary>A place of the station in LV95 with its altitude, and the flat way it faces (unit east, north).</summary>
    public (double E, double N, double Alt, float DirE, float DirN) InWorld(in LiftSpot s)
    {
        var (e, n, _, de, dn) = Line.At(Top ? Line.Length : 0);
        return (e + de * s.Up + dn * s.Right, n + dn * s.Up - de * s.Right, GroundAlt + s.Y,
            de * s.FaceUp + dn * s.FaceRight, dn * s.FaceUp - de * s.FaceRight);
    }

    /// <summary>An LV95 place in the station's frame: metres right and up.</summary>
    public (float Right, float Up) FromWorld(double e, double n)
    {
        var (e0, n0, _, de, dn) = Line.At(Top ? Line.Length : 0);
        double east = e - e0, north = n - n0;
        return ((float)(east * dn - north * de), (float)(east * de + north * dn));
    }
}
