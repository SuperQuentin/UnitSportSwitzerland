using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Airports.Fleet;
using UnitSport.Avatar;
using UnitSport.Avatar.Fleet;
using UnitSport.Vehicles;

namespace UnitSport.Player;

/// <summary>
/// <c>--stairscheck fleet|fleetshots</c> (#2637): each of the airports' types one can walk into, parked with stairs at both left doors,
/// boarded in front, walked through to the back with a sit on the way, and left by the rear stairs. <c>--stairstypes A320,BCS3</c>: only these.
/// </summary>
public partial class AirstairsCheck
{
    private static bool Fleet => Core.CmdArgs.Value("--stairscheck") is "fleet" or "fleetshots";

    private async Task FleetRound(FootPlayer me, VehicleManager vehicles)
    {
        var start = me.GlobalPosition;
        string only = Core.CmdArgs.Value("--stairstypes") ?? "";
        foreach (var t in AircraftTypes.All.Where(t => only == "" || only.Split(',').Contains(t.Code)))
            if (Airliner.KindOf(t) is { } kind) await Board(me, vehicles, t, kind, start);
        if (only == "") await PastTheGalley(me, vehicles, start);
        Finish(null);
    }

    /// <summary>
    /// A wall slanted to the world's axes is slid along like any other (#2871): in an A320 parked at 40° and at 138°, pressed at a slant against
    /// the galleys beside the front door, from either side, one gets round them into the aisle. And at any heading one that walks nearly
    /// straight at the galley's edge, from a hand beside the aisle to a row far down it, is not stopped there.
    /// </summary>
    private async Task PastTheGalley(FootPlayer me, VehicleManager vehicles, Vector3 start)
    {
        var t = AircraftTypes.All.First(a => a.Code == "A320");
        var cabin = FleetCabin.Of(t);
        float z0 = cabin.K.Door(0).Z;
        foreach (float yaw in new[] { 0f, 0.7f, 2.4f })
        {
            string name = $"fleet_galley_{yaw * 10f:F0}";
            vehicles.Place(new VehicleState(Airliner.KindOf(t)!.Value, vehicles.Origin.ToGlobal(start + new Vector3(0, 0, -45f)), yaw, Vector3.Zero, 400f, true, false, 0f, VehicleState.Now,
                Flags: Airliner.For(Airliner.KindOf(t)!.Value)!.PackFlags()), name);
            if (!await Until(() => Body(name) is { Posed: true }, 10) || Body(name) is not { } plane) { Expect(false, $"A320 at {yaw:F1} rad: parked"); continue; }
            await Seconds(1.5);
            Vector3 Cabin(float x, float z) => (plane.Visual ?? (Node3D)plane).GlobalTransform.Orthonormalized() * AircraftMeshBuilder.Flip(new Vector3(x, cabin.Floor + 0.05f, z));
            foreach (float x in new[] { -0.89f, 0.89f, -0.6f })
            {
                me.WalkControls = () => (Vector3.Zero, false);
                me.StepAboardAt(Cabin(x, z0 - 0.2f));
                await Seconds(0.5);
                Vector3 Left() => (Cabin(0f, z0 - 1.6f) - me.GlobalPosition) with { Y = 0 };
                me.WalkControls = () => (Left().Normalized(), true);
                bool round = await Until(() => Left().Length() < 0.3f, 4);
                Expect(round && me.Aboard, $"A320 at {yaw:F1} rad: from {x:F1} m beside the aisle round the galley into it ({Left().Length():F2} m left)");
            }
            foreach (float x in new[] { 0.4f, -0.4f })
            {
                me.WalkControls = () => (Vector3.Zero, false);
                me.StepAboardAt(Cabin(x, z0));
                await Seconds(0.5);
                Vector3 Row() => (Cabin(0f, cabin.RowZ(cabin.Rows / 2)) - me.GlobalPosition) with { Y = 0 };
                me.WalkControls = () => (Row().Normalized(), false);
                bool there = await Until(() => Row().Length() < 0.4f, 15);
                Expect(there && me.Aboard, $"A320 at {yaw:F1} rad: from {x:F1} m beside the aisle straight to the middle row ({Row().Length():F2} m left)");
            }
            me.WalkControls = null;
            me.DebugLaunch(start, Vector3.Zero);
            await Seconds(1);
            plane.QueueFree();
            await Seconds(1);
        }
    }

    private async Task Board(FootPlayer me, VehicleManager vehicles, AircraftType t, RideKind kind, Vector3 start)
    {
        string name = "fleet_" + t.Code.ToLowerInvariant();
        var cabin = FleetCabin.Of(t);
        vehicles.Place(new VehicleState(kind, vehicles.Origin.ToGlobal(start + new Vector3(0, 0, -45f)), 0f, Vector3.Zero, 400f, true, false, 0f, VehicleState.Now,
            Flags: Airliner.For(kind)!.PackFlags()), name);
        bool posed = await Until(() => Body(name) is { Posed: true }, 10);
        Expect(posed, $"{t.Code}: parked and posed");
        if (Body(name) is not { } plane) return;
        await Seconds(2);
        plane.ToggleDoor(1 | 4);
        await Seconds(2);
        // looked up each time: sitting down and standing up again puts another body in its place
        VehicleBody? Now() => vehicles.GetChildren().OfType<VehicleBody>().FirstOrDefault(v => v.Kind == kind && !v.IsQueuedForDeletion() && v.Posed);
        var last = plane.GlobalTransform;
        Transform3D Frame() => last = Now() is { } p ? (p.Visual ?? (Node3D)p).GlobalTransform.Orthonormalized() : last;
        Vector3 Cabin(float x, float z, float up = 0.05f) => Frame() * AircraftMeshBuilder.Flip(new Vector3(x, cabin.Floor + up, z));
        Vector3 Here() => AircraftMeshBuilder.Flip(Frame().AffineInverse() * me.GlobalPosition);
        int placed = AirstairsDock.PlaceAt(vehicles, plane.Capture(), name + "_stairs", 0, 2);
        VehicleBody? Truck(int door) => Body($"{name}_stairs_{door}");
        bool docked = await Until(() => Truck(0) is { StairsDockedAt: not null } && Truck(2) is { StairsDockedAt: not null }, 10);
        Expect(placed == 2 && docked, $"{t.Code}: stairs docked at both left doors ({placed} placed)");
        if (Truck(0) is not { } front || Truck(2) is not { } rear) return;
        await Seconds(3);
        foreach (var (truck, door) in new[] { (front, 0), (rear, 2) })
        {
            float sill = (Frame() * AirstairsDock.LocalSill(plane.Ride.Decks[0], door)!.Value.Edge).Y - truck.GlobalPosition.Y;
            float up = (truck.Ride as Airstairs)?.Height ?? 0f;
            Expect(Mathf.Abs(up - sill - AirstairsLayout.DockAbove) < 0.05f, $"{t.Code}: door {door}, platform {up:F2} m at a sill of {sill:F2} m");
            // still where it was put, square to the door
            var local = Frame().AffineInverse() * truck.GlobalTransform;
            float off = Mathf.Abs(AircraftMeshBuilder.Flip(local.Origin).Z - cabin.K.Door(door).Z), askew = Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(local.Basis.Orthonormalized().Z.Z, -1f, 1f)));
            Expect(off < 0.1f && Mathf.Abs(local.Basis.Z.Z) < 0.05f, $"{t.Code}: door {door}, stairs {off * 100f:F0} cm off its middle, {askew:F0}° askew");
        }
        Transform3D f = front.GlobalTransform.Orthonormalized(), r = rear.GlobalTransform.Orthonormalized();
        await Shot(t.Code + "-stairs", Frame() * new Vector3(-24f, 7f, -t.Nose - 2f), Frame() * new Vector3(0, 2.5f, -t.Nose + 14f));

        me.DebugLaunch(f * new Vector3(0, 0.2f, 8f), Vector3.Zero);
        await Until(() => me.IsOnFloor(), 5);
        await Seconds(1);
        bool up1 = await WalkTo(me, () => f * new Vector3(0, 0, 5.4f), 15) && await WalkTo(me, () => f * new Vector3(0, 0, -3f), 20);
        float z0 = cabin.K.Door(0).Z, z2 = cabin.K.Door(2).Z;
        bool inside = up1 && await WalkTo(me, () => Cabin(0.9f, z0), 15) && await WalkTo(me, () => Cabin(0f, z0), 10);
        var at = Here();
        Expect(inside && me.Aboard && me.DeckOn == "v:" + name && Mathf.Abs(at.Y - cabin.Floor) < 0.3f, $"{t.Code}: up the stairs and in by the front door (at {at.X:F2}, {at.Y - cabin.Floor:F2} over the floor, {at.Z:F2})");
        // its crew flies it (#3344): beside the flight deck's door nothing offers a pilot's place, and E does not give it
        string? hint = me.DeckHint;
        bool pressed = me.TryInteract();
        await Seconds(0.5);
        Expect(hint == null && pressed && me.Aboard && me.Ride == RideKind.OnFoot && !me.Sitting, $"{t.Code}: at the front door no pilot's place (hint {hint ?? "none"}, {me.Ride})");
        await Shot(t.Code + "-cabin", Cabin(cabin.AisleX, cabin.FirstRow + 1.2f, 1.65f), Cabin(cabin.AisleX, cabin.RowZ(cabin.Rows - 1), 1.0f));

        bool aisle = await WalkTo(me, () => Cabin(cabin.AisleX, cabin.FirstRow + 0.6f), 10) && await WalkTo(me, () => Cabin(cabin.AisleX, cabin.RowZ(cabin.Rows / 2) - 0.1f), 30);
        await Shot(t.Code + "-row", Cabin(cabin.AisleX + 0.1f, cabin.RowZ(cabin.Rows / 2) + 1.3f, 1.6f), Cabin(-1.1f, cabin.RowZ(cabin.Rows / 2) - 0.6f, 1.3f));
        at = Here();
        Expect(aisle && Mathf.Abs(at.Y - cabin.Floor) < 0.3f, $"{t.Code}: down the aisle to row {cabin.Rows / 2 + 1} of {cabin.Rows} (at {at.Z:F2})");
        bool sat = me.TryInteract() && await Until(() => me.SeatIndex > 1, 5);
        Expect(sat, $"{t.Code}: E sat in a seat ({me.SeatIndex})");
        await Shot(t.Code + "-seat", Cabin(cabin.AisleX, cabin.RowZ(cabin.Rows / 2) + 1.6f, 1.6f), Cabin(0.4f, cabin.RowZ(cabin.Rows / 2) - 0.3f, 0.8f));
        await Seconds(1);
        Expect(sat && me.TryInteract() && await Until(() => me.Aboard && me.SeatIndex == 0 && me.Ride == RideKind.OnFoot, 5), $"{t.Code}: E stood up into the aisle");

        bool back = await WalkTo(me, () => Cabin(cabin.AisleX, cabin.RowZ(cabin.Rows - 1) - 0.8f), 40) && await WalkTo(me, () => Cabin(0f, z2), 10) && await WalkTo(me, () => Cabin(0.9f, z2), 10) && await WalkTo(me, () => r * new Vector3(0, 0, -3f), 15);
        bool down = back && await WalkTo(me, () => r * new Vector3(0, 0, 6.5f), 20);
        Expect(down && !me.Aboard && me.GlobalPosition.Y - rear.GlobalPosition.Y < 0.3f, $"{t.Code}: out by the rear door and down (last at {Here().X:F2}, {Here().Y:F2}, {Here().Z:F2})");
        me.WalkControls = null;
        foreach (var body in new[] { front, rear, Now() }) if (body != null && IsInstanceValid(body)) body.QueueFree();
        await Seconds(1);
    }
}
