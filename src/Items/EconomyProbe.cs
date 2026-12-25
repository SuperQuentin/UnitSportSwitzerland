using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Vehicles;

namespace UnitSport.Items;

/// <summary>
/// <c>--econcheck &lt;password&gt;</c> with <c>--connect</c>: the multiplayer half of issue #32, from
/// a real client against a real dedicated server started with <c>--admin-password</c>.
/// <list type="number">
/// <item>joined as a plain player, the server says not admin, and a vehicle this client conjures
/// is refused by the server (<c>VehicleManager.RequestPark</c>);</item>
/// <item><c>/login</c> flips the admin flag through <c>ChatManager.AdminStatus</c>, and the same
/// park is then spawned by the server;</item>
/// <item>cash deposited away from a bank is refused by the server and stays in the pocket (#213:
/// money moves only at a bank's counter; <c>tools/bankcheck.sh</c> checks the counter itself).</item>
/// <item>#2677: a vehicle it says it got out of but never drove, an item dropped a kilometre off and a vehicle taken from
/// 400 m are refused; the near bike and stone are still taken.</item>
/// <item>as an admin, <c>/despawn all</c> takes the bike and a dropped stone out of this client's world (#1200).</item>
/// </list>
/// Runs on a scratch inventory.
/// </summary>
public partial class EconomyProbe : ChatProbe
{
    public static string? Password => CmdArgs.Has("--econcheck") ? CmdArgs.Value("--econcheck") ?? "" : null;

    private readonly ChatManager _chat;
    private readonly Inventory _inventory;
    private string? _refused;

    public EconomyProbe(ChatManager chat, Inventory inventory) : base(null!, "econ")
    {
        _chat = chat;
        _inventory = inventory;
    }

    public EconomyProbe() : this(null!, null!) { }

    public override async void _Ready()
    {
        VehicleManager.Refused += m => _refused = m;

        // joined, named, and the balance for that name has arrived
        if (!await Until(() => Permissions.Online, 30)) { Fail("never connected"); return; }
        await Seconds(3);
        long before = Bank.Instance?.Balance ?? -1;
        Expect(!Permissions.IsAdmin && !Permissions.CanSpawnVehicles, "a plain player may not spawn vehicles");

        var vehicles = VehicleManager.Instance!;
        var at = GetViewport().GetCamera3D()?.GlobalPosition ?? Vector3.Zero;
        var bike = new VehicleState(RideKind.RoadBike, vehicles.Origin.ToGlobal(at + new Vector3(3, 0, 0)), 0, Vector3.Zero, 100, true, false, 0, 0);

        int count = Count(vehicles);
        vehicles.Park(bike);
        Expect(await Until(() => _refused != null, 5), $"server refused the spawned bike: \"{_refused}\"");
        await Seconds(1);
        Expect(Count(vehicles) == count, "and no vehicle appeared");

        // #2677: nor by saying it got out of one with passengers aboard, the other way a vehicle enters the world
        _refused = null;
        PassengerService.Instance!.HostLeaving(bike with { Wrecked = true });   // nor by calling it a wreck, which anybody may leave
        Expect(await Until(() => _refused != null, 5), $"server refused the bike it never drove: \"{_refused}\"");
        await Seconds(1);
        Expect(Count(vehicles) == count, "and no vehicle appeared that way either");

        // #2677: an item goes down where its dropper is, not a kilometre off
        ItemStack? back = null;
        void DropRefused(string why, ItemStack stack) => back = stack;
        DroppedItems.Refused += DropRefused;
        DroppedItems.Instance!.Drop(new ItemStack(ItemId.Stone, 1), at + new Vector3(1000, 0, 0), Vector3.Zero, Vector3.Zero, Vector3.Zero);
        Expect(await Until(() => back != null, 5) && back is { Id: ItemId.Stone, Count: 1 }, "a stone dropped 1 km away is refused, and given back");
        DroppedItems.Refused -= DropRefused;

        // #262: the admin item and money commands are refused to a plain player
        int cash0 = _inventory.Cash;
        _chat.Send("/money 100");
        _chat.Send("/give me bread 2");
        await Seconds(1.5);
        Expect(_inventory.Cash == cash0 && !_inventory.Contains(ItemId.Bread), "a plain player's /money and /give are refused");
        Expect(!_chat.CanUseCatalogue && !CatalogueUi.Allowed, "no catalogue for a plain player");

        _chat.Send($"/login {Password}");
        Expect(await Until(() => Permissions.IsAdmin, 5), "/login: the server says admin");
        Expect(Permissions.CanSpawnVehicles, "an admin may spawn vehicles");

        _refused = null;
        vehicles.Park(bike);
        Expect(await Until(() => Count(vehicles) > count, 5) && _refused == null, "the admin's bike is spawned by the server");

        // #2677: a vehicle is taken from beside it, by an admin too
        count = Count(vehicles);
        var away = bike with { Position = vehicles.Origin.ToGlobal(at + new Vector3(400, 0, 0)) };
        vehicles.Park(away);
        VehicleBody? Far() => vehicles.GetChildren().OfType<VehicleBody>().FirstOrDefault(v => v.GlobalPosition.DistanceTo(at) > 300f);
        Expect(await Until(() => Count(vehicles) > count && Far() != null, 5), "a second bike stands 400 m away");
        bool got = false;
        if (Far() is { } far) vehicles.Claim(far, _ => got = true);
        Expect(await Until(() => !vehicles.Claiming, 5) && !got && Far() != null, "taking it from here is refused, and it stays");
        // the near one: taken, and put back as the one it is
        var near = vehicles.GetChildren().OfType<VehicleBody>().First(v => v.GlobalPosition.DistanceTo(at) < 25f);
        VehicleState? mine = null;
        vehicles.Claim(near, state => mine = state);
        Expect(await Until(() => mine != null, 5), "the near bike is taken");
        if (mine is { } taken) vehicles.Park(taken);
        Expect(await Until(() => Near(vehicles.GetChildren().OfType<VehicleBody>(), at) == 1, 5), "and parked again");

        _inventory.Add(ItemId.Francs, 25);
        Bank.Instance!.ClaimAll();
        Expect(Bank.Instance.Pending && _inventory.Cash == 25, "cash stays in the pocket until the server answers");
        Expect(await Until(() => !Bank.Instance.Pending, 5), "the server answered the deposit");
        Expect(_inventory.Cash == 25 && Bank.Instance.Balance == before,
            $"refused outside a bank: account {before} -> {Bank.Instance.Balance}, pocket {_inventory.Cash}");

        // #262, as an admin: the server's commands reach this client
        Expect(_chat.CanUseCatalogue && CatalogueUi.Allowed, "an admin gets the catalogue");
        int cash = _inventory.Cash;
        _chat.Send("/money 500");
        Expect(await Until(() => _inventory.Cash == cash + 500, 5), $"/money: pocket {cash} -> {_inventory.Cash}");
        _chat.Send("/give me bread 2");
        Expect(await Until(() => _inventory.Contains(ItemId.Bread), 5), "/give me: bread arrives");
        _chat.Send("/bank set 777");
        Expect(await Until(() => Bank.Instance.Balance == 777, 5), $"/bank set: account {Bank.Instance.Balance}");
        // the server's accounts file is shared user data: put it back
        _chat.Send($"/bank set {Math.Max(before, 0)}");
        await Until(() => Bank.Instance.Balance == Math.Max(before, 0), 5);
        _chat.Send("/clear");
        Expect(await Until(() => !_inventory.Contains(ItemId.Bread), 5), "/clear: the pack is empty");

        // #1200: /despawn on the server takes the admin's bike and a dropped stone out of this client's world too
        var dropped = DroppedItems.Instance!;
        dropped.Drop(new ItemStack(ItemId.Stone, 1), at + new Vector3(-2, 1, 0), Vector3.Zero, Vector3.Zero, Vector3.Zero);
        Expect(await Until(() => Near(dropped.Items.Where(i => !i.Proxy), at) > 0, 5), "the dropped stone is spawned by the server");
        // #2677: one in reach is picked up as before
        bool picked = false;
        if (dropped.Items.FirstOrDefault(i => !i.Proxy && i.GlobalPosition.DistanceTo(at) < 25f) is { } stone) dropped.PickUp(stone, _ => picked = true);
        Expect(await Until(() => picked, 5), "the stone is picked up");
        dropped.Drop(new ItemStack(ItemId.Stone, 1), at + new Vector3(-2, 1, 0), Vector3.Zero, Vector3.Zero, Vector3.Zero);
        Expect(await Until(() => Near(dropped.Items.Where(i => !i.Proxy), at) > 0, 5), "and another dropped");
        Expect(Near(vehicles.GetChildren().OfType<VehicleBody>(), at) > 0, "the admin's bike stands near");
        _chat.Send("/despawn all");
        Expect(await Until(() => Near(vehicles.GetChildren().OfType<VehicleBody>(), at) == 0
            && Near(dropped.Items.Where(i => !i.Proxy), at) == 0, 5), "/despawn all: no vehicle nor item left within 30 m");

        await Finish(0);
    }

    private static int Count(Node vehicles) => vehicles.GetChildren().OfType<VehicleBody>().Count();

    private static int Near(IEnumerable<Node3D> nodes, Vector3 at) =>
        nodes.Count(n => !n.IsQueuedForDeletion() && n.GlobalPosition.DistanceTo(at) < 25f);
}
