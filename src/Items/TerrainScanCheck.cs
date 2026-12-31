using System.Threading.Tasks;
using Godot;
using UnitSport.Adventure.Together;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Items;

/// <summary>
/// <c>--scancheck --chunks fixture:scan --systems ui,terrain,physics,adventure</c> (quick tier, #3292): offline, the smart
/// binoculars' Use on the scan fixture. Each class of ground must get its own mark where it is (steep slope, too steep
/// face, pond, glacier crevasses, flat), on the ground; a second Use inside the recharge does nothing; indoors it is
/// refused; with the crevasse setting off no strip lights up; the marks are gone after their 8 seconds.
/// <c>--scancheck shots</c> (windowed, any ground): pictures of one pulse in <c>test_output/scan_*.png</c>.
/// </summary>
public partial class TerrainScanCheck : ChatProbe
{
    public static bool Requested => CmdArgs.Has("--scancheck");

    private readonly Func<FootPlayer?> _me;
    private readonly ItemStack[] _kept = new ItemStack[Inventory.Size];

    public TerrainScanCheck(ItemController items, Func<FootPlayer?> me) : base(items, "scancheck", "", "scan_") => _me = me;
    public TerrainScanCheck() : this(null!, () => null) { }

    protected override FootPlayer? Me => _me();

    public override async void _Ready()
    {
        await Until(() => GetViewport().GetCamera3D() != null, 60);
        if (Me == null) GetParent<ClientWorld>().ToggleMode();
        if (!await Until(() => Me is { } m && m.IsOnFloor() && ItemEvents.Instance != null, 180))
        {
            Fail("no player on the ground");
            return;
        }
        await Until(() => Me!.Down != 0, 2);
        await Until(() => Me!.Down == 0 && !Me.KnockedOut, 30);
        var me = Me!;
        for (int i = 0; i < Inventory.Size; i++) _kept[i] = _items.Inventory[i];
        bool setting = GameSettings.Current.Crevasses;
        _items.Inventory.Put(0, new ItemStack(ItemId.SmartBinoculars, 1));
        _items.Inventory.Select(0);
        try
        {
            if (CmdArgs.Value("--scancheck") == "shots") await Shots(me);
            else await Run(me);
        }
        catch (Exception e) { Fail($"exception {e}"); return; }
        finally
        {
            GameSettings.Current.Crevasses = setting;
            for (int i = 0; i < Inventory.Size; i++) _items.Inventory.Put(i, _kept[i]);
        }
        await Finish(0.5);
    }

    private static TerrainScanner? Scan => TerrainScanner.Live.Count > 0 ? TerrainScanner.Live[^1] : null;

    private async Task Run(FootPlayer me)
    {
        GameSettings.Current.Crevasses = true;
        // the whole course drawn at full detail first: a coarser mesh gives other slopes
        await Seconds(8);
        _items.UseHeld(me);
        var scan = Scan;
        Expect(scan != null && TerrainScanner.Live.Count == 1, "Use with the smart binoculars sends one pulse");
        if (scan == null) return;
        Expect(_items.ScanWait > TerrainScan.Recharge - 1, FormattableString.Invariant($"recharging after it ({_items.ScanWait:F1} s)"));
        _items.UseHeld(me);
        Expect(TerrainScanner.Live.Count == 1 && Scan == scan, "a second Use inside the recharge does nothing");
        Expect(await Until(() => scan.Built, 10), "the marks are built");
        GD.Print(FormattableString.Invariant($"{Log} build: {scan.Marks} marks, {scan.BuildMs:F1} ms over {scan.Frames} frames, worst frame {scan.WorstMs:F2} ms"));
        Expect(scan.Age * TerrainScan.RingSpeed < TerrainScan.Radius, FormattableString.Invariant($"built before the ring is at its end ({scan.Age:F2} s)"));

        var origin = me.Origin!;
        var (e0, n0) = origin.ToLv95(scan.GlobalPosition);
        // by zone of the fixture (Fixture.Scan), metres east and north of the start
        var zones = new (string Name, ScanClass Kind, Func<double, double, bool> In)[]
        {
            ("the flat round the start", ScanClass.Easy, (x, y) => x > -8 && x < 6 && Math.Abs(y) < 25),
            ("the 45 degree slope", ScanClass.Steep, (x, y) => x > 13 && x < 30 && y > 7 && y < 25),
            ("the 62 degree face", ScanClass.TooSteep, (x, y) => x > 13 && x < 22 && y < -7 && y > -25),
            ("the pond", ScanClass.DeepWater, (x, y) => Math.Abs(x + 25) < 6 && Math.Abs(y) < 6),
        };
        var seen = new int[zones.Length];
        var right = new int[zones.Length];
        int offGround = 0, strips = 0, stripsOnGlacier = 0, onDeck = 0, deckRight = 0, under = 0;
        for (int i = 0; i < scan.Marks; i++)
        {
            var (at, kind) = scan.Mark(i);
            var (e, n) = origin.ToLv95(at);
            double x = e - e0, y = n - n0;
            float floor = me.Terrain!.TryGetWater(at, out float still, out _) && me.Terrain.TryGetHeight(at, out float bed) && still > bed
                ? still : me.Terrain.TryGetHeight(at, out float h) ? h : at.Y;
            // the fixture's bridge: its own marks on the deck, the ground's under it
            bool overBridge = x > Terrain.Fixture.Scan.BridgeFrom - 1 && x < Terrain.Fixture.Scan.BridgeTo + 1 && Math.Abs(y - Terrain.Fixture.Scan.BridgeNorth) < 4;
            if (overBridge && at.Y - floor > 1f)
            {
                onDeck++;
                if (overBridge && kind == ScanClass.Easy && Math.Abs(at.Y - floor - Terrain.Fixture.Scan.BridgeUp) < 0.6) deckRight++;
                continue;
            }
            if (overBridge && kind == ScanClass.Easy) under++;
            for (int z = 0; z < zones.Length; z++)
                if (zones[z].In(x, y)) { seen[z]++; if (kind == zones[z].Kind) right[z]++; }
            if (kind == ScanClass.Crevasse)
            {
                strips++;
                if (Math.Abs(y) > Terrain.Fixture.Scan.GlacierFrom - 2 && Crevasses.At(e, n)) stripsOnGlacier++;
            }
            // lifted along the normal: on a slope the height straight under it is off by the slope times the lift
            if (Mathf.Abs(at.Y - floor) > 0.2f) offGround++;
        }
        for (int z = 0; z < zones.Length; z++)
            Expect(seen[z] > 0 && right[z] == seen[z], $"{zones[z].Name}: marked {zones[z].Kind} ({right[z]}/{seen[z]})");
        Expect(strips > 0 && stripsOnGlacier == strips, $"hidden crevasse strips light up, on the glacier ({stripsOnGlacier}/{strips})");
        Expect(offGround <= scan.Marks / 100, $"the marks lie on the drawn ground ({offGround} of {scan.Marks} off it)");

        Expect(onDeck > 20 && deckRight == onDeck && scan.Decks == onDeck, $"the bridge's deck is marked easy ({deckRight}/{onDeck} on it, {scan.Decks} counted)");
        Expect(under > 20, $"and the ground under the bridge keeps its marks ({under})");

        // the recharge over: again, with the crevasses off
        Expect(await Until(() => _items.ScanWait <= 0, 10), "ready again after the recharge");
        GameSettings.Current.Crevasses = false;
        _items.UseHeld(me);
        var second = Scan;
        Expect(second != null && second != scan && TerrainScanner.Live.Count == 1, "the next pulse replaces the last one");
        if (second == null) return;
        await Until(() => second.Built, 10);
        // on the warm pulse, the worst frame left out: one-off JIT costs and a collection or a preempted frame on a busy
        // machine are in the log line's worst, the budget is what every other frame keeps
        double typical = (second.BuildMs - second.WorstMs) / Math.Max(1, second.Frames - 1);
        Expect(typical < 2, FormattableString.Invariant($"a frame of the build keeps its budget ({typical:F2} ms, worst {second.WorstMs:F2})"));
        Expect(second.Counts[(int)ScanClass.Crevasse] == 0 && second.Counts[(int)ScanClass.Easy] > 0, "Settings > Crevasses off: no strip lights up");

        await Until(() => _items.ScanWait <= 0, 10);
        me.EnterInterior("scancheck", me.GlobalPosition, 0f);
        _items.UseHeld(me);
        Expect(_items.ScanWait <= 0 && Scan == second, "indoors the scan is refused, the recharge not spent");
        me.LeaveInterior(null, 0f);

        double left = TerrainScan.MarkSeconds - second.Age;
        if (left > 0.6) Expect(GodotObject.IsInstanceValid(second) && TerrainScanner.Live.Count == 1, "the marks stay their seconds");
        Expect(await Until(() => TerrainScanner.Live.Count == 0, 10), "gone after 8 seconds");
    }

    private async Task Shots(FootPlayer me)
    {
        await Seconds(6);
        _items.UseHeld(me);
        var scan = Scan;
        if (scan == null) { Fail("no pulse"); return; }
        await Until(() => scan.Age >= 0.7, 5);
        GD.Print($"{Log} {Shot("ring")}");
        await Until(() => scan.Age >= 2.5, 8);
        GD.Print($"{Log} {Shot("marks")}");
        // from above and behind, to read the whole pulse
        var back = me.Camera.GlobalTransform.Basis.Z with { Y = 0 };
        back = back.LengthSquared() > 0.01f ? back.Normalized() : Vector3.Back;
        var over = new Camera3D { Fov = 65, Far = 20000 };
        GetParent().AddChild(over);
        over.GlobalPosition = me.GlobalPosition + back * 22f + Vector3.Up * 30f;
        over.LookAt(me.GlobalPosition - back * 18f);
        over.MakeCurrent();
        await Seconds(0.3);
        GD.Print($"{Log} {Shot("above")}");
        over.GlobalPosition = me.GlobalPosition + back * 6f + Vector3.Up * 7f;
        over.LookAt(me.GlobalPosition - back * 12f);
        await Seconds(0.3);
        GD.Print($"{Log} {Shot("close")}");
        if (scan.Decks > 0 && TerrainScanner.Live.Contains(scan))
        {
            // the highest mark is on a deck or a slope: the deck's marks are those well over the ground
            var sum = Vector3.Zero;
            int n = 0;
            for (int i = 0; i < scan.Marks; i++)
            {
                var (at, kind) = scan.Mark(i);
                if (kind != ScanClass.DeepWater && me.Terrain!.TryGetHeight(at, out float h) && at.Y - h > 1f) { sum += at; n++; }
            }
            var deck = sum / Math.Max(1, n);
            var away = (me.GlobalPosition - deck) with { Y = 0 };
            over.GlobalPosition = deck + away.Normalized() * 14f + away.Normalized().Cross(Vector3.Up) * 12f + Vector3.Up * 8f;
            over.LookAt(deck + Vector3.Down * 2f);
            await Seconds(0.3);
            GD.Print($"{Log} {Shot("bridge")}");
        }
        GD.Print(FormattableString.Invariant($"{Log} build: {scan.Marks} marks (easy {scan.Counts[0]}, steep {scan.Counts[1]}, too steep {scan.Counts[2]}, water {scan.Counts[3]}, crevasse {scan.Counts[4]}), {scan.BuildMs:F1} ms over {scan.Frames} frames, worst {scan.WorstMs:F2} ms"));
    }
}
