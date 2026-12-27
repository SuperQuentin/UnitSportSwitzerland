using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Avatar;
using UnitSport.Vehicles;

namespace UnitSport.Player;

/// <summary>
/// The walk aboard over the network (#2135, #2105 B8 for a player's train): A stops its FLIRT with the doors open; B, beside a
/// door, walks up its step into the first car; A shuts the doors and runs at 80 km/h; B walks through the gangway into the
/// second car and sits in its first aisle seat (asked of the server's <see cref="World.TransitService"/>, the train on no
/// line). A sees B's copy aboard its train in the car B says, all along, and seated within 0.3 m of where B's own peer puts it.
/// Then A parks with B seated: B stays in its seat, now the parked train's (its <c>DeckOn</c> moved), and is the driven
/// train's again when A gets back in.
/// </summary>
public partial class TrainNetProbe
{
    /// <summary>The limit beside the fixture's loop here: the main's, so the walk runs at 80 km/h (#2135).</summary>
    private const float AboardKmh = 160f;

    private async Task AboardA(FootPlayer me)
    {
        if (me.Vehicle is not Train train || me.TrainState is not { Dynamics: var dyn } || me.Visual is not TrainVisual)
        {
            Fail("A has no train to walk aboard");
            return;
        }
        TrainVisual? Vis() => me.Visual as TrainVisual;
        me.RideControls = () => new RideInput(0f, 0f, 0f, false);
        Expect(await Until(() => Mathf.Abs(dyn.Speed) < 0.05f, 30), "A stands");
        Expect(me.TrainDoors() && await Until(() => train.Doors >= 1f, 6), "A's doors open at a stand");
        // the contract seen from a client: its train is the service's, on no line, its doors as A works them
        Expect(await Until(() => World.TransitService.Instance?.RecordOf(me.Name) is { Kind: World.TransitKind.Train, Line: "", Doors: World.TransitDwell.Phase.Open }, 10),
            $"A's train has a transit record from the server: a train on no line, doors open ({World.TransitService.Instance?.RecordOf(me.Name)})");
        Say("doors open");
        if (!await Heard("B", "aboard", 60)) { Fail("B never walked aboard"); return; }

        // off at 80 km/h with B standing in the first car
        me.TrainDoors();
        await Until(() => train.Doors <= 0f, 6);
        me.RideControls = TrainDriver.Controls(me, 87f);
        Expect(await Until(() => dyn.Speed >= 78f / 3.6f, 90), $"A runs at 80 km/h ({dyn.Speed * 3.6f:F0})");
        Say("running");

        // B's copy, every frame while it walks: aboard this train, drawn inside the car its DeckSection names
        int samples = 0, outside = 0, offDeck = 0;
        string? seated = null;
        float slowest = float.MaxValue;
        await UntilLate(() =>
        {
            slowest = Mathf.Min(slowest, dyn.Speed * 3.6f);
            if (Copy() is { } b && Vis() is { } vis && RideOfTrain(me) is { } ride)
            {
                samples++;
                if (b.DeckOn != me.Name) offDeck++;
                else if (ride.Decks.FirstOrDefault(d => d.Section == b.DeckSection) is { } deck && b.DeckSection < vis.Rigs.Length
                    && !deck.Contains(vis.Rigs[b.DeckSection].GlobalTransform.Orthonormalized().AffineInverse() * b.GlobalPosition, 0.3f))
                    outside++;
            }
            seated = _heard.FirstOrDefault(l => l.Contains("TN B seated "));
            return seated != null;
        }, 60);
        Expect(seated != null, "B walked through the gangway and sat down");
        Expect(samples > 60 && offDeck == 0 && outside == 0,
            $"A saw B aboard its train all along the walk, in the car B was in ({samples} frames, {offDeck} off the deck, {outside} outside its car)");
        Expect(slowest >= 75f, $"A ran at 80 km/h all along ({slowest:F0} km/h at the slowest)");
        if (seated == null) return;
        // "seated <seat> <car> <x> <y> <z>": where B's own peer puts it, in that car's frame
        var parts = seated[(seated.IndexOf("TN B seated ", StringComparison.Ordinal) + 12)..].Trim().Split(' ');
        int seat = int.Parse(parts[0], CultureInfo.InvariantCulture), car = int.Parse(parts[1], CultureInfo.InvariantCulture);
        var said = new Vector3(Float(parts[2]), Float(parts[3]), Float(parts[4]));
        float worst = 0f, worstSeat = 0f;
        int seen = 0;
        bool poseOk = true;
        double until = Core.GameClock.Now + 3.0;
        await UntilLate(() =>
        {
            if (Copy() is { } b && Vis() is { } vis && car < vis.Rigs.Length)
            {
                var frame = vis.Rigs[car].GlobalTransform.Orthonormalized();
                worst = Mathf.Max(worst, b.GlobalPosition.DistanceTo(frame * said));
                worstSeat = Mathf.Max(worstSeat, FootPlayer.SeatBodySpot(me, seat) is { } spot ? spot.DistanceTo(b.GlobalPosition) : 99f);
                poseOk &= b.DeckOn == me.Name && b.DeckSection == car && b.PoseKind == FootPlayer.PoseSit;
                seen++;
            }
            return Core.GameClock.Now > until;
        }, 5);
        Expect(seen > 30 && poseOk && worst < 0.3f && worstSeat < 0.3f && car == 1,
            $"A sees B seated in car {car + 1}, seat {seat}, at {dyn.Speed * 3.6f:F0} km/h: {worst * 100f:F1} cm from where B's peer puts it, "
            + $"{worstSeat * 100f:F1} cm from the seat ({seen} frames, seated and aboard every one: {poseOk})");
        Expect(await Until(() => World.TransitService.Instance?.RecordOf(me.Name)?.Taken(seat) == true, 5), $"the server's record holds seat {seat} as taken");
        Say("saw you seated");

        // stopped and parked with B seated; then back in
        me.RideControls = () => new RideInput(0f, 1f, 0f, true);
        await Until(() => Mathf.Abs(dyn.Speed) < 0.05f, 90);
        me.RideControls = () => new RideInput(0f, 0f, 0f, false);
        me.ExitVehicle();
        Expect(await Until(() => me.Ride == RideKind.OnFoot && Parked() is { TrainOnTrack: true }, 10), "A parked with B seated");
        Say("parked again");
        Expect(await Heard("B", "seated in the parked train", 20), "B stayed seated in the parked train");
        Expect(me.TryGetIn() && await Until(() => me.TrainState is { Path: not null } && Parked() == null, 10), "A is back in the cab");
        Say("back in again");
        Expect(await Heard("B", "seated in the driven train", 20), "B is seated in the driven train again");
    }

    private static Rideable? RideOfTrain(FootPlayer driver) => driver.Vehicle;

    /// <summary>
    /// <see cref="ChatProbe.Until"/> read at the end of each frame, after every body's <c>_Process</c> (a walker carried, a copy
    /// drawn on its deck): read before them, a copy stood where the last frame put it on cars this frame's physics had moved
    /// on (3 m at 80 km/h on a loaded machine), and a walker's section and its place in it were a frame apart.
    /// </summary>
    private async Task<bool> UntilLate(Func<bool> condition, double seconds)
    {
        bool done = false;
        var late = new LateTick { ProcessPriority = 1000, Tick = () => done |= condition() };
        AddChild(late);
        double end = Core.GameClock.Now + seconds;
        while (!done && Core.GameClock.Now <= end) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        late.QueueFree();
        return done;
    }

    /// <summary>A node whose <c>_Process</c> runs a callback, late in the frame (its priority).</summary>
    private sealed partial class LateTick : Node
    {
        public Action? Tick;
        public override void _Process(double delta) => Tick?.Invoke();
    }

    private async Task AboardB(FootPlayer me)
    {
        if (!await Heard("A", "doors open", 90)) { Fail("A never opened its doors"); return; }
        if (Copy() is not { } a || a.Visual is not TrainVisual) { Fail("no copy of A's train here"); return; }
        TrainVisual? Vis() => Copy()?.Visual as TrainVisual;
        Expect(await Until(() => a.Anim.Y > 0.99f, 10), "A's copy's doors are open here");
        var vis = Vis()!;
        if (TrainCheck.AboardCars(vis) is not { } cars) { Fail("A's train has no gangway"); return; }
        var (from, to) = cars;
        var layout = TrainInterior.Of(vis.Places[from].Vehicle)!;
        var door = TrainCheck.BoardingDoor(vis, from);
        // beside the door on the ballast, then up its step
        me.DebugLaunch(vis.Rigs[from].GlobalTransform * TrainCheck.CarLocal(vis, from, -(layout.Half + 2.4f), 0.8f, door.At), Vector3.Zero);
        await Until(() => me.IsOnFloor(), 4);
        var vestibule = TrainCheck.CarLocal(vis, from, 0f, layout.Floor + 0.05f, door.At);
        me.WalkControls = TrainCheck.WalkTo(me, Vis, from, vestibule);
        double nextLog = 0;
        bool aboard = await Until(() =>
        {
            if (Core.GameClock.Now >= nextLog && Vis() is { } v)
            {
                // where the walk is, in the car's frame, and whether this peer has the train's deck to walk on
                nextLog = Core.GameClock.Now + 1.0;
                var local = v.Rigs[from].GlobalTransform.Orthonormalized().AffineInverse() * me.GlobalPosition;
                GD.Print(string.Create(CultureInfo.InvariantCulture,
                    $"{Log} walking in: at {local} in car {from + 1} (aim {vestibule}), floor {me.IsOnFloor()}, decks {me.Decks.SetsBuilt}, "
                    + $"its deck {me.Decks.HasDeckOf(a)}, aboard '{me.DeckOn}', {me.WalkState}"));
            }
            return me.DeckOn == a.Name && TrainCheck.FlatFrom(me, Vis, from, vestibule) < 0.2f;
        }, 25);
        me.WalkControls = () => (Vector3.Zero, false);
        Expect(aboard, $"B walked up the door's step into car {from + 1} of A's train (aboard '{me.DeckOn}', car {me.DeckSection})");
        if (!aboard) return;
        Say("aboard");

        // standing while A runs to 80 km/h, then through the gangway to the next car's first aisle seat
        var watch = new TrainCheck.WalkWatch(me, Vis, a.Name);
        if (!await UntilLate(() => { watch.Sample(); return _heard.Any(l => l.Contains("TN A running")); }, 120)) { Fail("A never ran"); return; }
        Expect(!watch.Left, "B stood aboard as A ran up to 80 km/h");
        var ride = Train.OfCode(a.TrailerCode);
        int seat = TrainCheck.SeatIn(ride, to);
        var stand = ride.StandSpot(seat) ?? Vector3.Zero;
        watch = new TrainCheck.WalkWatch(me, Vis, a.Name);
        float slowest = float.MaxValue;
        me.WalkControls = TrainCheck.WalkTo(me, Vis, to, stand, 0.05f);
        bool there = await UntilLate(() =>
        {
            watch.Sample();
            slowest = Mathf.Min(slowest, Mathf.Abs(a.Anim.Z) * 3.6f);
            return me.DeckSection == to && TrainCheck.FlatFrom(me, Vis, to, stand) < 0.12f;
        }, 40);
        me.WalkControls = () => (Vector3.Zero, false);
        Expect(there && !watch.Left && watch.Crossed >= 1,
            $"B walked from car {from + 1} into car {to + 1} through the gangway at {slowest:F0}+ km/h (car {me.DeckSection}, left {watch.Left}, crossed {watch.Crossed})");
        Expect(watch.MaxCross < 0.25f && watch.MaxStep < 0.5f, $"without a jump: {watch.MaxCross * 100f:F1} cm across the joint, {watch.MaxStep * 100f:F1} cm in a frame");
        Expect(slowest >= 75f, $"A's train ran at 80 km/h all along here ({slowest:F0} km/h at the slowest)");
        me.TryInteract();
        bool sat = await Until(() => me.Sitting, 5);
        float off = FootPlayer.SeatBodySpot(a, seat) is { } spot ? spot.DistanceTo(me.GlobalPosition) : 99f;
        Expect(sat && me.DeckOn == a.Name && me.DeckSection == to && off < 0.3f,
            $"B sits in seat {seat} of car {to + 1} (sitting {me.Sitting}, car {me.DeckSection}, {off * 100f:F0} cm off it)");
        await Seconds(0.5);
        var p = me.DeckPos;
        Say(string.Create(CultureInfo.InvariantCulture, $"seated {seat} {me.DeckSection} {p.X:R} {p.Y:R} {p.Z:R}"));
        if (!await Heard("A", "saw you seated", 30)) { Fail("A never saw B seated"); return; }

        // A parks: B stays in its seat, the parked train's now; A back in: the driven train's again
        if (!await Heard("A", "parked again", 120)) { Fail("A never parked again"); return; }
        bool parked = await Until(() => me.DeckOn.StartsWith("v:") && me.Sitting && !me.DeckMoving && Parked() is { } v && me.DeckOn == "v:" + v.Name, 15);
        off = Parked() is { } pv && FootPlayer.SeatBodySpot(pv, seat) is { } ps ? ps.DistanceTo(me.GlobalPosition) : 99f;
        Expect(parked && off < 0.3f, $"B stays seated in the parked train ('{me.DeckOn}', sitting {me.Sitting}, {off * 100f:F0} cm off the seat)");
        Say("seated in the parked train");
        if (!await Heard("A", "back in again", 40)) { Fail("A never got back in"); return; }
        bool driven = await Until(() => me.DeckOn == a.Name && me.Sitting && !me.DeckMoving, 15);
        Expect(driven, $"B is seated in A's driven train again ('{me.DeckOn}', sitting {me.Sitting})");
        Say("seated in the driven train");
    }
}
