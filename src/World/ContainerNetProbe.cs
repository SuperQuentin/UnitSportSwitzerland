using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Vehicles;

namespace UnitSport.World;

/// <summary>
/// <c>--containernet A|B|C</c> on the <c>parking</c> fixture (<c>tools/containernetcheck.sh</c>, #689):
/// entity interest and object containers checked on the peers that did not do the thing.
/// <list type="bullet">
/// <item><b>A</b> wakes two dormant cars, gets into the first and parks it 8 m on (a client-owned
/// car, relayed by the server), drops an item, throws a radio, says where they stand, and waits for
/// the script's go. Then it stands 5 km away long enough for the server to put everything to sleep,
/// comes back, and wants the car, the item and the radio back exactly where they were, under their
/// oids, the first bay still awake, and the second car, never touched, scenery in its bay again.</item>
/// <item><b>B</b> sees A's car, item and radio at the lot, then from 5 km away has none of them (and
/// no vehicle at all), and back at the lot has them again where they were.</item>
/// <item><b>C</b> joins a server restarted on the same containers (killed, not stopped: the crash
/// path), and wants the same as A did on coming back.</item>
/// </list>
/// A player 5 km off the fixture stands over nothing: the probe holds it in the air there.
/// </summary>
public partial class ContainerNetProbe : Node
{
    public static string? Role => CmdArgs.Value("--containernet");

    private readonly string _role;
    private readonly ChunkManager _chunks;
    private readonly WorldOrigin _origin;
    private double _t;
    private int _phase;
    private VehicleSlot? _slot1, _slot2;
    /// <summary>Where the probe keeps its player; null = let it be.</summary>
    private GlobalPos? _hold;
    private long _carOid, _itemOid, _radioOid;
    private GlobalPos _carAt, _itemAt, _radioAt;
    private bool _claimed, _ok = true;

    /// <summary>How far the player goes to be out of everyone's interest and every container's reach, m.</summary>
    private const double Away = 5000;

    public ContainerNetProbe(string role, ChunkManager chunks, WorldOrigin origin)
    {
        Name = "ContainerNetProbe";
        _role = role.ToUpperInvariant();
        _chunks = chunks;
        _origin = origin;
        // after the player's own step: the hold has the last word on where it stands
        ProcessPhysicsPriority = 1000;
    }

    /// <summary>
    /// A place <paramref name="east"/> and <paramref name="north"/> true metres from a slot, <paramref name="up"/> over it. Never LV95
    /// arithmetic on the slot's E/N: on earth leaves a fixture's slots are named by stand-in records, and E + 5000 is another
    /// stand-in tile, put down wherever its leaf is (#1787: "5 km east" was 3 km north-east, inside a car's interest).
    /// </summary>
    private static GlobalPos Near(VehicleSlot s, double east, double north, double up) =>
        GlobalPos.FromLv95(s.E, s.N, s.Height + up).Moved(east, north);

    private static FootPlayer? Me(SceneTree tree) =>
        tree.GetNodesInGroup(FootPlayer.Group).OfType<FootPlayer>()
            .FirstOrDefault(p => p.IsMultiplayerAuthority() && FootPlayer.NetId(p.Name) is > 0);

    public override void _PhysicsProcess(double delta)
    {
        _t += delta;
        if (_t > 240) { Done($"FAILED (timeout in phase {_phase})"); return; }
        var me = Me(GetTree());
        if (me != null && _hold is { } h)
        {
            me.GlobalPosition = _origin.ToWorld(h);
            me.Velocity = Vector3.Zero;
        }
        if (me == null || DormantVehicles.Instance is not { } dormant || VehicleManager.Instance is not { } vehicles
            || DroppedItems.Instance is not { } items) return;

        if (_phase == 0)
        {
            if (_t < 4) return;
            var slots = dormant.Slots().OrderBy(s => s.NodeName, StringComparer.Ordinal).Take(2).ToList();
            if (slots.Count < 2) { if (_t > 60) Done("FAILED (no dormant cars in the lot)"); return; }
            (_slot1, _slot2) = (slots[0], slots[1]);
            Say($"slots {_slot1.Value.NodeName} and {_slot2.Value.NodeName}");
            _phase = 1;
            _t = 0;
            if (_role == "C") ExpectFromArgs();
            return;
        }
        switch (_role)
        {
            case "A": StepA(dormant, vehicles, items); break;
            case "B": StepB(dormant, vehicles, items); break;
            default: StepC(dormant, vehicles, items); break;
        }
    }

    private void StepA(DormantVehicles dormant, VehicleManager vehicles, DroppedItems items)
    {
        var s1 = _slot1!.Value;
        var s2 = _slot2!.Value;
        switch (_phase)
        {
            case 1:   // wake both
                // at the first car, as a player who takes it is, and who then drops things beside it: the server checks (#2677)
                _hold = Near(s1, -1, 3.5, 2);
                if (_t < 1.2) { dormant.Wake(s1); dormant.Wake(s2); return; }
                if (vehicles.GetNodeOrNull<VehicleBody>(s1.NodeName) is not { } car1 || vehicles.GetNodeOrNull(s2.NodeName) == null)
                {
                    if (_t > 30) Done("FAILED (the slots never woke)");
                    else if (_t % 2 < 1.0 / 60) { dormant.Wake(s1); dormant.Wake(s2); }
                    return;
                }
                // in, and parked 8 m on: a vehicle this client simulates, the server relays
                if (!_claimed)
                {
                    _claimed = true;
                    vehicles.Claim(car1, state => vehicles.Park(state with
                    {
                        Position = Near(s1, 8, 0, 0.3),
                        Velocity = Vector3.Zero, EngineOn = false,
                    }));
                }
                Next();
                return;
            case 2:   // the parked car, at rest
                if (Mine(vehicles) is not { } parked) { if (_t > 30) Done("FAILED (the parked car never came)"); return; }
                if (_t < 4) return;
                _carOid = parked.Oid;
                _carAt = parked.Global;
                items.Drop(new ItemStack(ItemId.WaterBottle, 1), _origin.ToWorld(Near(s1, 0, 6, 0.5)), Vector3.Zero, Vector3.Zero, Vector3.Zero);
                Next();
                return;
            case 3:   // the dropped item, at rest
                if (items.Items.FirstOrDefault(i => !i.Proxy && i.Owner == Multiplayer.GetUniqueId()) is not { Settled: true } dropped)
                {
                    if (_t > 30) Done("FAILED (the dropped item never settled)");
                    return;
                }
                if (_t < 3) return;
                _itemOid = dropped.Oid;
                _itemAt = dropped.Capture().Position;
                RadioManager.Instance?.Throw(new RadioState("", 0, Near(s1, 4, 6, 0.6), 0f, Vector3.Zero));
                Next();
                return;
            case 4:   // the radio, at rest
                if (Radio(mine: true) is not { Settled: true } radio)
                {
                    if (_t > 30) Done("FAILED (the thrown radio never settled)");
                    return;
                }
                if (_t < 3) return;
                _radioOid = radio.Oid;
                _radioAt = radio.Capture().Position;
                Say(FormattableString.Invariant($"PARKED car {_carOid} {_carAt.Lv95.E:F3} {_carAt.Lv95.N:F3} {_carAt.Alt:F3} item {_itemOid} {_itemAt.Lv95.E:F3} {_itemAt.Lv95.N:F3} {_itemAt.Alt:F3} radio {_radioOid} {_radioAt.Lv95.E:F3} {_radioAt.Lv95.N:F3} {_radioAt.Alt:F3}"));
                Say("ready: waiting for the go");
                Next();
                return;
            case 5:   // the script says B is done
                if (CmdArgs.Value("--containernet-go") is not { } go || !System.IO.File.Exists(go)) return;
                Say("go: standing 5 km away for the containers");
                _hold = Near(s1, Away, 0, 2);
                Next();
                return;
            case 6:   // away: nothing near, so everything sleeps on the server
                if (_t < 20) return;
                Say("back at the lot");
                _hold = Near(s1, 0, -20, 2);
                Next();
                return;
            case 7:
                if (_t < 8) return;
                CheckBack(dormant, vehicles, items, "woken from its container");
                Done(_ok ? "ok" : "FAILED");
                return;
        }
    }

    private void StepB(DormantVehicles dormant, VehicleManager vehicles, DroppedItems items)
    {
        var s1 = _slot1!.Value;
        switch (_phase)
        {
            case 1:   // A's car and item reach B, relayed by the server
                if (Theirs(vehicles) is not { } car || items.Items.FirstOrDefault(i => !i.Proxy && i.Owner != Multiplayer.GetUniqueId()) is not { Settled: true } item
                    || Radio(mine: false) is not { Settled: true } radio)
                {
                    if (_t > 90) Done("FAILED (A's car, item and radio never reached B)");
                    return;
                }
                if (_t < 3) return;
                _carOid = car.Oid;
                _carAt = car.Global;
                _itemOid = item.Oid;
                _itemAt = item.Capture().Position;
                _radioOid = radio.Oid;
                _radioAt = radio.Capture().Position;
                Expect(dormant.IsAwake($"{s1.Owner}|{s1.Ordinal}"), "the bay A's car left is empty here too");
                Say($"sees A's car {car.Name} and item {item.Name}; going 5 km away");
                _hold = Near(s1, Away, 0, 2);
                Next();
                return;
            case 2:   // out of everyone's range: none of it exists here
                if (_t < 6) return;
                int cars = vehicles.GetChildren().OfType<VehicleBody>().Count(), drops = items.Items.Count(i => !i.Proxy);
                int radios = RadioManager.Instance?.GetChildren().OfType<RadioBody>().Count() ?? 0;
                var here = Me(GetTree())!.Global;
                string far = string.Join(", ", vehicles.GetChildren().OfType<VehicleBody>()
                    .Select(v => FormattableString.Invariant($"{v.Name} {v.Global.HorizontalDistanceTo(here):F0} m, size {v.InterestSize:F1} m")));
                Expect(cars == 0 && drops == 0 && radios == 0,
                    FormattableString.Invariant($"5 km away ({here.HorizontalDistanceTo(Near(s1, 0, 0, 0)):F0} m from the lot): {cars} vehicles, {drops} items and {radios} radios here (want none) {far}"));
                _hold = Near(s1, 0, -30, 2);
                Next();
                return;
            case 3:   // back: they come again, where they were
                if (_t < 6) return;
                var again = vehicles.GetChildren().OfType<VehicleBody>().FirstOrDefault(v => v.Oid == _carOid);
                var back = items.Items.FirstOrDefault(i => i.Oid == _itemOid);
                Expect(again != null && again.Global.DistanceTo(_carAt) < 0.05, $"back at the lot: A's car {(again == null ? "missing" : FormattableString.Invariant($"{again.Global.DistanceTo(_carAt):F3} m off"))}");
                Expect(back != null && back.Capture().Position.DistanceTo(_itemAt) < 0.05, $"back at the lot: A's item {(back == null ? "missing" : "there")}");
                var music = RadioManager.Instance?.GetChildren().OfType<RadioBody>().FirstOrDefault(r => r.Oid == _radioOid);
                Expect(music != null && music.Capture().Position.DistanceTo(_radioAt) < 0.05, $"back at the lot: A's radio {(music == null ? "missing" : "there")}");
                Done(_ok ? "ok" : "FAILED");
                return;
        }
    }

    private void StepC(DormantVehicles dormant, VehicleManager vehicles, DroppedItems items)
    {
        // the server restarted: the containers woke as C arrived
        if (_t < 10) return;
        CheckBack(dormant, vehicles, items, "after the server restarted");
        Done(_ok ? "ok" : "FAILED");
    }

    private void CheckBack(DormantVehicles dormant, VehicleManager vehicles, DroppedItems items, string when)
    {
        var s1 = _slot1!.Value;
        var s2 = _slot2!.Value;
        var car = vehicles.GetChildren().OfType<VehicleBody>().FirstOrDefault(v => v.Oid == _carOid);
        var item = items.Items.FirstOrDefault(i => i.Oid == _itemOid);
        Expect(car != null && car.Global.DistanceTo(_carAt) < 0.05,
            $"{when}: car {_carOid} {(car == null ? "missing" : FormattableString.Invariant($"{car.Name}, {car.Global.DistanceTo(_carAt):F3} m from where it was parked"))}");
        Expect(item != null && item.Capture().Position.DistanceTo(_itemAt) < 0.05,
            $"{when}: item {_itemOid} {(item == null ? "missing" : FormattableString.Invariant($"{item.Name}, {item.Capture().Position.DistanceTo(_itemAt):F3} m from where it fell"))}");
        Expect(vehicles.GetChildren().OfType<VehicleBody>().Count(v => v.Oid == _carOid) == 1, $"{when}: the car exactly once");
        var radio = RadioManager.Instance?.GetChildren().OfType<RadioBody>().FirstOrDefault(r => r.Oid == _radioOid);
        Expect(radio != null && radio.Capture().Position.DistanceTo(_radioAt) < 0.05 && !radio.Playing,
            $"{when}: radio {_radioOid} {(radio == null ? "missing" : FormattableString.Invariant($"{radio.Name}, {radio.Capture().Position.DistanceTo(_radioAt):F3} m from where it landed, silent {!radio.Playing}"))}");
        // the first car was driven off: it is a real car in a container, its bay stays empty
        Expect(dormant.IsAwake($"{s1.Owner}|{s1.Ordinal}"), $"{when}: the first bay stays awake (no dormant copy, no second wake)");
        // the second was woken and never touched: back in its bay, it is the slot's scenery again
        Expect(vehicles.GetNodeOrNull(s2.NodeName) == null && !dormant.IsAwake($"{s2.Owner}|{s2.Ordinal}"),
            $"{when}: the untouched second car {s2.NodeName} is dormant scenery again (node {(vehicles.GetNodeOrNull(s2.NodeName) == null ? "gone" : "still there")})");
    }

    /// <summary>C knows what A left from the script: <c>--containernet-expect carOid,E,N,Alt,itemOid,E,N,Alt,radioOid,E,N,Alt</c>.</summary>
    private void ExpectFromArgs()
    {
        var p = (CmdArgs.Value("--containernet-expect") ?? "").Split(',');
        if (p.Length != 12) { Done("FAILED (no --containernet-expect)"); return; }
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        _carOid = long.Parse(p[0], inv);
        _carAt = GlobalPos.FromLv95(double.Parse(p[1], inv), double.Parse(p[2], inv), double.Parse(p[3], inv));
        _itemOid = long.Parse(p[4], inv);
        _itemAt = GlobalPos.FromLv95(double.Parse(p[5], inv), double.Parse(p[6], inv), double.Parse(p[7], inv));
        _radioOid = long.Parse(p[8], inv);
        _radioAt = GlobalPos.FromLv95(double.Parse(p[9], inv), double.Parse(p[10], inv), double.Parse(p[11], inv));
    }

    private RadioBody? Radio(bool mine) =>
        RadioManager.Instance?.GetChildren().OfType<RadioBody>()
            .FirstOrDefault(r => mine ? r.Owner == Multiplayer.GetUniqueId() : r.Owner > 0 && r.Owner != Multiplayer.GetUniqueId());

    private VehicleBody? Mine(VehicleManager vehicles) =>
        vehicles.GetChildren().OfType<VehicleBody>().FirstOrDefault(v => v.Owner == Multiplayer.GetUniqueId());

    private VehicleBody? Theirs(VehicleManager vehicles) =>
        vehicles.GetChildren().OfType<VehicleBody>().FirstOrDefault(v => v.Owner > 0 && v.Owner != Multiplayer.GetUniqueId());

    private void Next()
    {
        _phase++;
        _t = 0;
    }

    private void Expect(bool ok, string what)
    {
        Say($"{(ok ? "ok  " : "FAIL")} {what}");
        _ok &= ok;
    }

    private void Say(string what) => GD.Print($"[containernet {_role}] {what}");

    private void Done(string result)
    {
        Say($"RESULT: {result}");
        SetPhysicsProcess(false);
        GetTree().Quit(result == "ok" ? 0 : 1);
    }
}
