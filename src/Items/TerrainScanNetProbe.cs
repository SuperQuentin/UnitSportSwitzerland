using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Items;

/// <summary>
/// <c>--scannet A|B</c> with <c>--connect</c> (<c>tools/scannetcheck.sh</c>, #3292): a server on the scan fixture and two
/// clients. A scans with the smart binoculars; B, the remote peer, must get a scan of A's with its own marks of each kind
/// of ground, worked out on its side; the server builds none (it has no scanner at all).
/// </summary>
public partial class TerrainScanNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--scannet");

    public TerrainScanNetProbe(ItemController items) : base(items, "scannet", "SN", "scannet_") { }
    public TerrainScanNetProbe() : this(null!) { }

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (!await Joined(150, () => ItemEvents.Instance != null)) return;
        await Until(() => Me!.Down == 0 && !Me.KnockedOut, 30);
        await Seconds(8);   // the course drawn at full detail
        if (_role == "A") await Scanner(); else await Watcher();
        await Finish(10);
    }

    private async Task Scanner()
    {
        _items.Inventory.Put(0, new ItemStack(ItemId.SmartBinoculars, 1));
        _items.Inventory.Select(0);
        Say("ready");
        if (!await Heard("B", "ready", 150)) { Fail("no watcher"); return; }
        _items.UseHeld(Me!);
        Expect(TerrainScanner.Live.Count == 1, "my own scan runs");
        Say("scanned");
    }

    private async Task Watcher()
    {
        Say("ready");
        TerrainScanner? seen = null;
        long mine = Multiplayer.GetUniqueId();
        await Until(() => (seen = TerrainScanner.Live.FirstOrDefault(s => s.Peer != mine)) != null, 150);
        Expect(seen != null, "A's pulse reached me");
        if (seen == null) return;
        Expect(await Until(() => seen.Built, 10), "its marks are built here");
        GD.Print(FormattableString.Invariant($"{Log} A's scan: {seen.Marks} marks (easy {seen.Counts[0]}, steep {seen.Counts[1]}, too steep {seen.Counts[2]}, water {seen.Counts[3]}, crevasse {seen.Counts[4]})"));
        Expect(seen.Counts[0] > 0 && seen.Counts[1] > 0 && seen.Counts[2] > 0 && seen.Counts[3] > 0, "each kind of ground is marked on my side");
        var a = PlayerSnapshot.Of(GetTree()).FirstOrDefault(s => s.Player != Me);
        Expect(a.Player != null && ((seen.GlobalPosition - a.Pos) with { Y = 0 }).Length() < 3f, "round A's body as I see it");
    }
}
