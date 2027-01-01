using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Fleet;
using UnitSport.Airports.Flights;
using UnitSport.Avatar.Fleet;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>What is done to an aircraft on its stand, by a vehicle that comes for it.</summary>
public enum RampTask : byte { Power, HoldForward, HoldAft, TrainForward, TrainAft, CaterFront, CaterRear, Fuel, Waste, Water, Clean, Push,
    // de-icing (#2818, part 2): behind either wing, for wide ones before it too
    IceLeft, IceRight, IceFrontLeft, IceFrontRight }

/// <summary>A hold's door: its middle, + ahead of the main wheels; its side, + right; its sill over the ground.</summary>
/// <param name="Containers">Loaded by a container loader; else over a belt.</param>
public readonly record struct RampHold(RampTask Task, float Y, int Side, float Sill, bool Containers);

/// <summary>Where a vehicle stands for its task.</summary>
/// <param name="Gear">1: it drives up to it forwards and backs away; −1: it backs in and drives off; 0: it drives through (a train).</param>
/// <param name="Point">What it serves, on the aircraft: the door's sill, the coupling, the panel.</param>
public sealed record RampStop(RampTask Task, RampVehicle Vehicle, RampPose Pose, int Gear, Vector3 Point)
{
    public RampSize Size => RampKit.Of(Vehicle);

    /// <summary>What it takes up there, its carts too.</summary>
    public IEnumerable<RampBox> Boxes()
    {
        var s = Size;
        yield return new RampBox(Pose, s.Rear, s.Front, s.Width);
        for (int i = 0; i < s.Carts; i++) yield return new RampBox(Pose.Move(-s.CartAt(i)), s.CartLength / 2, s.CartLength / 2, s.CartWidth);
    }
}

/// <summary>What the stand gives: a bridge at the front left door, fuel from pits in the ground.</summary>
public readonly record struct RampStand(bool Bridge, bool Hydrant);

/// <summary>
/// Where everything stands round an aircraft of a type (#2818): by rules from its row, checked against the makers' ramp drawings.
/// Right of the aircraft the holds, the galleys and the fuel; left of it the people, the water and the cleaners. A place is the first of a
/// row of likely ones that is clear of the aircraft and of all that stands there at the same time; a task with none is not done.
/// </summary>
public sealed class RampLayout
{
    public readonly AircraftType Type;
    public readonly RampStand Stand;
    public readonly RampBody Body;
    public readonly List<RampHold> Holds;
    public readonly List<RampStop> Stops = [];
    /// <summary>Kept for the people: the bridge's side, or the stairs at the left doors.</summary>
    public readonly List<RampBox> People = [];
    /// <summary>Kept between two vehicles that stand, and between one and the aircraft.</summary>
    public const float Gap = 0.35f, Skin = 0.15f;

    /// <summary>Tasks with no place, and what was in the way of the likeliest.</summary>
    public readonly List<string> Without = [];

    /// <summary>Where the de-icers stand. They come when all others but the tug have gone, so these places are not kept from anybody.</summary>
    public readonly List<RampStop> Ice = [];

    public RampStop? For(RampTask t) => (t >= RampTask.IceLeft ? Ice : Stops).FirstOrDefault(s => s.Task == t);

    // The places of the holds' doors, as shares of the stretch they lie in: the A320's.
    private const float FrontShare = 0.47f, AftShare = 0.32f;

    private static readonly Dictionary<(string, RampStand), RampLayout> Made = new();
    /// <summary>Any thread.</summary>
    public static RampLayout Of(AircraftType t, RampStand stand)
    {
        if (t.OwnStairs) stand = stand with { Bridge = false };
        lock (Made) return Made.TryGetValue((t.Code, stand), out var l) ? l : Made[(t.Code, stand)] = new RampLayout(t, stand, null);
    }

    /// <summary>The same on a stand's own ground (from the main wheels): what has a place there beside the neighbours and the buildings.</summary>
    public static RampLayout On(AircraftType t, RampStand stand, RampGround ground) => new(t, t.OwnStairs ? stand with { Bridge = false } : stand, ground);

    private readonly RampGround? _ground;

    private RampLayout(AircraftType t, RampStand stand, RampGround? ground)
    {
        (Type, Stand, Body, _ground) = (t, stand, RampBody.Of(t), ground);
        Holds = HoldsOf(t);
        KeepForPeople();
        foreach (var h in Holds) Loader(h);
        Galleys();
        foreach (var h in Holds) Train(h);
        Fuel();
        if (!stand.Bridge) Power();
        Tug();
        Waste();
        Water();
        Van();
        Deicers();
    }

    private float Side(float y) => Body.Shape.Section(y).A;
    /// <summary>The widest the fuselage is along a stretch.</summary>
    private float SideMost(float y, float half) => MathF.Max(Side(y), MathF.Max(Side(MathF.Min(y + half, Body.Shape.NoseZ)), Side(y - half)));

    // ---- the holds ------------------------------------------------------------------------------------

    private static List<RampHold> HoldsOf(AircraftType t)
    {
        var s = RampBody.Of(t).Shape;
        var right = t.Doors.Where(d => d.Side < 0).Select(d => s.Z(d.FromNose)).OrderByDescending(z => z).ToList();
        var holds = new List<RampHold>();
        float Low(float z) => s.BellyY + s.Lift(z) + 0.05f;
        if (t.Mount != EngineMount.UnderWing)
        {
            // no hold under the floor: one behind the cabin, its door on the left
            float z = s.RootTe - AftShare * (s.RootTe - s.TailZ);
            foreach (var d in t.Doors) if (d.Side > 0 && MathF.Abs(s.Z(d.FromNose) - z) < 2.2f) z = s.Z(d.FromNose) - 2.2f;
            if (t.Mount == EngineMount.Tail) z = MathF.Max(z, s.Z(t.Engines[0].Inlet) + 0.5f);
            holds.Add(new(RampTask.HoldAft, z, -1, t.Sill - 0.1f, false));
            return holds;
        }
        bool wide = t.Size > StandSize.C;
        // forward: between the first door and the next, or the wing
        float next = right.Count > 1 && right[1] > s.RootLe ? right[1] : s.RootLe;
        float front = float.Lerp(right[0], next, next > s.RootLe ? 0.5f : FrontShare);
        holds.Add(new(RampTask.HoldForward, front, 1, Low(front), wide));
        // aft: in the longest stretch between the wing and the doors behind it
        float from = s.RootTe, a = from, b = right[^1];
        float best = -1;
        foreach (float z in right.Where(z => z < s.RootTe))
        {
            if (from - z > best) (best, a, b) = (from - z, from, z);
            from = z;
        }
        float aft = float.Lerp(a, b, AftShare);
        holds.Add(new(RampTask.HoldAft, aft, 1, Low(aft), wide));
        return holds;
    }

    // ---- places ---------------------------------------------------------------------------------------

    /// <summary>Trains, fuel and galleys out of one another's way too; where that cannot be, one waits for the other.</summary>
    private bool _apart;

    /// <summary>Whether two are ever there at once: the water waits for the waste, the lorry at a galley for the carts beside it.</summary>
    private bool Together(RampTask a, RampTask b)
    {
        bool Is(RampTask x, RampTask y) => a == x && b == y || a == y && b == x;
        return !(Is(RampTask.Water, RampTask.Waste) || !_apart && (Is(RampTask.TrainForward, RampTask.CaterFront) || Is(RampTask.TrainAft, RampTask.CaterRear)
        || Is(RampTask.TrainForward, RampTask.Fuel) || Is(RampTask.TrainAft, RampTask.Fuel)));
    }

    /// <summary>What it needs to come and go: straight behind one that drove in, before one that backed in, both ways for a train.</summary>
    private static IEnumerable<RampBox> Runs(RampStop s)
    {
        var z = s.Size;
        const float room = 6;
        if (s.Gear >= 0) yield return new RampBox(s.Pose.Move(-z.Tail - room / 2), room / 2, room / 2, z.WidthMost);
        if (s.Gear == 0) yield return new RampBox(s.Pose.Move(z.Front + 2), 2, 2, z.WidthMost);
        if (s.Gear < 0) yield return new RampBox(s.Pose.Move(z.Front + room * 0.75f), room * 0.75f, room * 0.75f, z.WidthMost);
    }

    /// <summary>Null when it can stand there and come and go; else what is in the way.</summary>
    private string? Blocked(RampStop stop)
    {
        bool loader = stop.Vehicle is RampVehicle.BeltLoader or RampVehicle.ContainerLoader;
        var others = Stops.Where(o => Together(o.Task, stop.Task)).ToList();
        foreach (var box in stop.Boxes())
        {
            if (Body.Hit(box, stop.Size.Height, Skin, fuselage: !loader) is { } hit) return hit.Part.ToString();
            if (_ground?.Clear(box, 0.3f) == false) return "the ground";
            foreach (var p in People) if (p.Touches(box, Gap)) return "people";
            foreach (var o in others)
            {
                foreach (var b in o.Boxes()) if (b.Touches(box, Gap)) return o.Task.ToString();
                // a loader is there before its train and leaves after it
                if (Pair(o.Task) != Pair(stop.Task) || Pair(o.Task) == 0)
                    foreach (var r in Runs(o)) if (r.Touches(box, 0.1f)) return $"the way to {o.Task}";
            }
        }
        foreach (var run in Runs(stop))
        {
            // (the tug comes from the side, where there is a building before the nose)
            if (stop.Task == RampTask.Push) continue;
            if (Body.Hit(run, stop.Size.Height, 0.05f, 0.2f) is { } hit) return $"{hit.Part} on its way";
            if (_ground?.Clear(run, 0.3f) == false) return "the ground on its way";
            foreach (var p in People) if (p.Touches(run, 0.1f)) return "people on its way";
            foreach (var o in others)
                if (Pair(o.Task) != Pair(stop.Task) || Pair(o.Task) == 0)
                    foreach (var b in o.Boxes()) if (b.Touches(run, 0.1f)) return $"{o.Task} on its way";
        }
        return null;
    }

    /// <summary>A loader and its train have the same, others 0.</summary>
    public static int Pair(RampTask t) => t switch
    {
        RampTask.HoldForward or RampTask.TrainForward => 1,
        RampTask.HoldAft or RampTask.TrainAft => 2,
        _ => 0,
    };

    private bool Put(IEnumerable<RampStop> likely)
    {
        string? why = null;
        RampTask task = default;
        var all = likely.ToList();
        foreach (bool apart in new[] { true, false })
        {
            _apart = apart;
            foreach (var s in all)
            {
                if (Blocked(s) is not { } b) { Stops.Add(s); return true; }
                (why, task) = (why ?? b, s.Task);
            }
        }
        Without.Add($"{task}: {why}");
        return false;
    }

    private void KeepForPeople()
    {
        var s = Body.Shape;
        if (Stand.Bridge) People.Add(RampBox.Between(-45, -s.HalfW - 0.3f, s.RootLe + 0.5f, s.NoseZ + 8));
        for (int i = 0; i < Type.Doors.Length; i++)
        {
            var d = Type.Doors[i];
            if (d.Side < 0 || i > 0 && (Stand.Bridge || Type.OwnStairs)) continue;
            Keep(StairsRoom(Type, i));
        }
        // nor is anything put where one would come out of the doors nobody boards by (#3275)
        if (!Stand.Bridge) foreach (float exit in Type.Exits) Keep(StairsRoom(Type, exit));
        void Keep(RampBox box)
        {
            // no stairs to a door over the wing
            if (Type.OwnStairs || !Body.Boxes.Any(b => b.Part != BodyPart.Fuselage && b.Box.Touches(box, 0.1f))) People.Add(box);
        }
    }

    /// <summary>What stairs at a left door take up, from the main wheels: its own, or the airport's.</summary>
    public static RampBox StairsRoom(AircraftType t, int door) => StairsRoom(t, t.Doors[door].FromNose);

    private static RampBox StairsRoom(AircraftType t, float fromNose)
    {
        var s = FleetShape.Of(t);
        float z = s.Z(fromNose), side = s.Section(z).A;
        return RampBox.Between(-side - (t.OwnStairs ? 4f : 9.6f), -side, z - 1.35f, z + 1.35f);
    }

    /// <summary>The doors the airport's stairs stand at where no bridge does (#3154): the first on the left, and the last of those with room before or behind the wing.</summary>
    public static int[] StairsDoors(AircraftType t) => DoorsWithStairs.GetOrAdd(t.Code, static (_, t) => Free(t), t);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int[]> DoorsWithStairs = new(StringComparer.Ordinal);

    private static int[] Free(AircraftType t)
    {
        if (t.OwnStairs) return [];
        var body = RampBody.Of(t);
        var free = Enumerable.Range(0, t.Doors.Length).Where(i => t.Doors[i].Side > 0 && StairsRoom(t, i) is var box
            && !body.Boxes.Any(b => b.Part != BodyPart.Fuselage && b.Box.Touches(box, 0.1f))).ToList();
        return free.Count == 0 ? [] : free.Count == 1 ? [free[0]] : [free[0], free[^1]];
    }

    private void Loader(RampHold h)
    {
        var size = RampKit.Of(h.Containers ? RampVehicle.ContainerLoader : RampVehicle.BeltLoader);
        float side = SideMost(h.Y, size.Width / 2), front = side + (h.Containers ? 0.05f : -0.7f);
        // square to the aircraft; askew, its foot further back, where a wing is in the way
        Put(from turn in new[] { 0f, 0.15f, 0.3f, 0.45f, 0.6f, -0.2f }
            from off in new[] { 0f, 0.2f, -0.2f, 0.4f, -0.4f }
            select new RampStop(h.Task, size.Kind, new RampPose(new Vector2(h.Side * front, h.Y + off), h.Side * (turn - MathF.PI / 2)).Move(-size.Front), 1, new Vector3(h.Side * side, h.Sill, h.Y)));
    }

    private void Galleys()
    {
        var right = Type.Doors.Where(d => d.Side < 0).ToList();
        void At(RampTask task, TypeDoor d)
        {
            var size = RampKit.Of(RampVehicle.Catering);
            float z = Body.Shape.Z(d.FromNose), side = SideMost(z, size.Width / 2) + 0.3f;
            Put([new RampStop(task, size.Kind, new RampPose(new Vector2(side + size.Front, z), -MathF.PI / 2), 1, new Vector3(Side(z), Type.Sill + Body.Shape.Lift(z), z))]);
        }
        At(RampTask.CaterFront, right[0]);
        if (right.Count > 1) At(RampTask.CaterRear, right[^1]);
    }

    private void Train(RampHold h)
    {
        var task = h.Task switch { RampTask.HoldForward => RampTask.TrainForward, _ => RampTask.TrainAft };
        var size = RampKit.Of(h.Containers ? RampVehicle.ContainerTrain : RampVehicle.BagTrain);
        if (For(h.Task) is not { } belt) return;
        float side = SideMost(h.Y, 1.5f);
        IEnumerable<RampStop> Likely()
        {
            // along the aircraft, for it comes and goes forwards with its carts behind: past the forward hold toward the wing and out before it,
            // past the others from behind; the first cart at the belt, so that it can turn away at once
            float[] turns = h.Task == RampTask.HoldForward ? [MathF.PI, 0] : [0, MathF.PI, MathF.PI + 0.3f, MathF.PI + 0.5f];
            for (int back = 0; back < 5; back++)
                foreach (float turn in turns)
                    for (int cart = 0; cart < size.Carts; cart++)
                    {
                        var end = belt.Pose.Move(-belt.Size.Rear);
                        // the outermost corner of a belt that stands askew
                        float x = h.Side * end.At.X + belt.Size.Width / 2 * MathF.Abs(end.Ahead.Y) + (MathF.Abs(MathF.Cos(turn)) * size.CartWidth + MathF.Abs(MathF.Sin(turn)) * size.CartLength) / 2 + Gap + 0.05f + back * 0.5f;
                        var spot = new Vector2(h.Side * x, end.At.Y);
                        var p = new RampPose(spot, h.Side * turn).Move(size.CartAt(cart));
                        yield return new RampStop(task, size.Kind, p, 0, new Vector3(h.Side * side, h.Sill, h.Y));
                    }
        }
        Put(Likely());
    }

    private void Fuel()
    {
        var s = Body.Shape;
        var size = RampKit.Of(Stand.Hydrant ? RampVehicle.Dispenser : RampVehicle.Refueller);
        // the coupling: under the leading edge, outboard of the inner engine (the A320's is 9.83 m out); of a tail-engined one at the wing's root
        var e = Type.Engines[0];
        float x = Type.Mount == EngineMount.Tail ? s.HalfW + 2.2f : e.Out + (Type.Propellers ? Type.Propeller / 2 + 1.6f : e.Diameter / 2 + 3f);
        x = MathF.Min(x, s.RootX + 0.75f * (s.TipX - s.RootX));
        float y = s.Le(x) - 0.25f * (s.Le(x) - s.Te(x));
        var point = new Vector3(x, s.WingUnderAt(x, y), y);
        IEnumerable<RampStop> Likely()
        {
            foreach (float off in new[] { 0f, 1.5f, 3f, 5f, 7f, 9f, 12f })
                foreach (float turn in new[] { 0.35f, 0.2f, 0f, 0.6f, 0.9f, 1.3f })
                    foreach (float aside in new[] { 0f, 0.8f, -0.8f, 1.6f, -1.4f, 3f, 5f })
                        yield return new RampStop(RampTask.Fuel, size.Kind, new RampPose(new Vector2(x + aside, y + off), turn).Move(size.Rear + 0.3f), -1, point);
            // from behind the wing when the front is taken
            for (float off = 1; off < 12; off += 2)
                foreach (float turn in new[] { 2.6f, MathF.PI, 2.2f, 1.8f })
                    foreach (float aside in new[] { 0f, 1.5f, 3f, 5f, 8f })
                        yield return new RampStop(RampTask.Fuel, size.Kind, new RampPose(new Vector2(x + aside, s.Te(x) - off), turn).Move(size.Rear + 0.3f), -1, point);
        }
        Put(Likely());
    }

    private void Power()
    {
        var s = Body.Shape;
        var size = RampKit.Of(RampVehicle.Gpu);
        var point = new Vector3(0, MathF.Max(0.6f, s.BellyY), s.NoseZ - 0.5f * Type.NoseGear);
        Put(from off in new[] { 0f, 1f, 2f, 3f }
            from turn in new[] { 0.8f, 1.0f, 0.6f, 1.3f, MathF.PI / 2 }
            from aside in new[] { 1.8f, 2.6f, 3.4f, 4.4f }
            select new RampStop(RampTask.Power, size.Kind, new RampPose(new Vector2(aside, s.NoseZ - 0.9f + off), turn).Move(size.Rear), -1, point));
    }

    /// <summary>From the nose wheel to the tug's bumper, m: the bar's length; a tug that holds the wheel itself where a building leaves no room for one.</summary>
    public float Towbar { get; private set; }
    public const float NoBar = 0.6f;

    private void Tug()
    {
        var size = RampKit.Of(RampVehicle.Tug);
        float[] bars = [Type.NoseGear + 0.8f, NoBar];
        Put(bars.Select(b => new RampStop(RampTask.Push, size.Kind, new RampPose(new Vector2(0, Type.Wheelbase + b + size.Front), MathF.PI), 1, new Vector3(0, 0.4f, Type.Wheelbase))));
        Towbar = For(RampTask.Push) is { } s ? s.Pose.At.Y - size.Front - Type.Wheelbase : bars[0];
    }

    /// <summary>The panels' place, as far back as the A320's (31.3 of 37.57 m).</summary>
    private float Panel => Body.Shape.Z(0.833f * Type.Length);

    private void Waste()
    {
        var size = RampKit.Of(RampVehicle.Lavatory);
        float y = Panel;
        var point = new Vector3(0.8f * Side(y), Body.Shape.Section(y).Cy - Body.Shape.Section(y).B * 0.6f, y);
        IEnumerable<RampStop> Likely()
        {
            // under the tail from behind, as far in as it rises above the vehicle; else from the side
            for (float off = -0.5f; off < 7; off += 0.5f)
                yield return new RampStop(RampTask.Waste, size.Kind, new RampPose(new Vector2(0, y - off), MathF.PI).Move(size.Rear), -1, point);
            foreach (var p in FromSide(size, y)) yield return new RampStop(RampTask.Waste, size.Kind, p, -1, point);
        }
        Put(Likely());
    }

    private IEnumerable<RampPose> FromSide(RampSize size, float y)
    {
        foreach (float turn in new[] { MathF.PI / 2, 1.9f, 1.3f, 2.3f })
            foreach (float off in new[] { 0f, 1f, 2f, 3f, 4f, 5f, 6f, -1f, -2f, -3f, -4f })
                foreach (float out_ in new[] { 0.6f, 1.5f, 3f })
                    yield return new RampPose(new Vector2(-SideMost(y + off, 1.2f) - out_, y + off), -turn).Move(size.Rear);
    }

    private void Water()
    {
        var size = RampKit.Of(RampVehicle.Water);
        float y = Panel;
        var point = new Vector3(-0.3f * Side(y), Body.Shape.Section(y).Cy - Body.Shape.Section(y).B * 0.9f, y);
        Put(FromSide(size, y).Select(p => new RampStop(RampTask.Water, size.Kind, p, -1, point)));
    }

    /// <summary>How far a de-icer's nozzle reaches from the lorry, m (published: 21).</summary>
    public const float IceReach = 20;

    private void Deicers()
    {
        var s = Body.Shape;
        var size = RampKit.Of(RampVehicle.Deicer);
        bool Free(RampStop stop)
        {
            foreach (var box in stop.Boxes().Concat(Runs(stop)))
            {
                if (Body.Hit(box, stop.Size.Height, 0.6f) != null || _ground?.Clear(box, 0.3f) == false) return false;
                // the bridge stays, or the stairs' place
                foreach (var p in People) if (p.Touches(box, Gap)) return false;
                if (For(RampTask.Push) is { } tug) foreach (var b in tug.Boxes()) if (b.Touches(box, 1)) return false;
                foreach (var o in Ice) foreach (var b in o.Boxes()) if (b.Touches(box, 1)) return false;
            }
            return true;
        }
        void At(RampTask task, int side, bool front)
        {
            float x = s.RootX + (s.TipX - s.RootX) * 0.42f;
            foreach (float off in new[] { 2.5f, 4f, 6f, 8.5f, 11f })
                foreach (float out_ in new[] { 0f, 3f, -2f, 6f, 9f })
                    foreach (float turn in new[] { 0f, 0.5f, 1f, MathF.PI / 2 })
                    {
                        float at = x + out_, y = front ? s.Le(at) + off : s.Te(at) - off;
                        // nose to the wing, turned outwards when it must
                        var p = new RampPose(new Vector2(side * at, y), RampPose.Wrap(front ? side * (MathF.PI + turn) : -side * turn)).Move(-size.Front);
                        var stop = new RampStop(task, size.Kind, p, 1, new Vector3(side * x, s.WingUnderAt(x, (s.Le(x) + s.Te(x)) / 2) + 1, (s.Le(x) + s.Te(x)) / 2));
                        if (!Free(stop)) continue;
                        Ice.Add(stop);
                        return;
                    }
        }
        At(RampTask.IceLeft, -1, false);
        At(RampTask.IceRight, 1, false);
        if (Type.Size <= StandSize.C) return;
        At(RampTask.IceFrontLeft, -1, true);
        At(RampTask.IceFrontRight, 1, true);
    }

    private void Van()
    {
        var s = Body.Shape;
        var size = RampKit.Of(RampVehicle.CrewVan);
        IEnumerable<RampStop> Likely()
        {
            for (float y = s.TipTe - 3; y > s.TailZ - 12; y -= 1.5f)
                for (float x = s.HalfW + 9; x < s.HalfW + 22; x += 2)
                    yield return new RampStop(RampTask.Clean, size.Kind, new RampPose(new Vector2(-x, y), -MathF.PI / 2), -1, new Vector3(-Side(0), Type.Sill, s.Z(Type.Doors[0].FromNose)));
        }
        Put(Likely());
    }
}
