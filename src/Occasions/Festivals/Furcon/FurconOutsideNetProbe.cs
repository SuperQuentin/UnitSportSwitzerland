using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// <c>--furconoutnet A|B</c> with <c>--connect</c> (driven by <c>tools/furconoutnetcheck.sh</c>, #2342 phase 3): a server on the flat fixture with the
/// convention running on its pool day (<c>--festival test --date 2027-10-28 --festivalhour 15.5</c>). Client A, in a fursuit, drops into the terrace's pool
/// (the water is the client's own node: the swim is A's), the server reads A's replicated pose and position, soaks the suit and tells the owner, whose body
/// replicates <see cref="FootPlayer.Soaked"/>; A then dries by the lamp and holds a torch. Client B, joined after, must see A's soaked flag set and its fur drawn
/// wet on A's copy, then cleared, and A's torch light on A's hand: the remote end of both.
/// </summary>
public partial class FurconOutsideNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--furconoutnet");

    public FurconOutsideNetProbe(ItemController items) : base(items, "furconoutnet", "FO") { }
    public FurconOutsideNetProbe() : this(null!) { }

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (!await Joined(150, () => FurconService.Instance != null)) return;
        await Until(() => Me!.Down == 0 && !Me.KnockedOut, 30);
        try
        {
            if (_role == "A") await RunA();
            else await RunB();
        }
        catch (Exception e) { Expect(false, $"threw: {e.Message}"); }
        await Finish(1.5);
    }

    private FootPlayer? Other()
    {
        var own = Multiplayer.GetUniqueId().ToString();
        foreach (var child in GetParent().GetNodeOrNull("Players")?.GetChildren() ?? new Godot.Collections.Array<Node>())
            if (child is FootPlayer { Npc: false } p && p.Name != own) return p;
        return null;
    }

    private async Task RunA()
    {
        var svc = FurconService.Instance!;
        var me = Me!;
        Expect(await Until(() => svc.State.Now.Any(i => i.Activity == FurconActivity.Pool), 60), "the pool is open (the server's 15:30)");
        GameSettings.Current.FursuitCode = Avatar.Fursuits.Presets[0].Suit.Encode();
        Expect(await Until(() => me.FursuitCode != "", 10), "the suit is on");
        FurconTerrace? t = null;
        Expect(await Until(() => (t = FurconSite.Instance?.GetNodeOrNull<FurconTerrace>(FurconTerrace.NodeName)) is { Settled: true }, 60), "the terrace stands here");
        if (t == null) return;
        me.GlobalPosition = t.Basin.GlobalPosition + Vector3.Up * 1.0f;
        me.Velocity = Vector3.Zero;
        Expect(await Until(() => me.PoseKind == FootPlayer.PoseSwim, 10), "A swims in the pool");
        Expect(await Until(() => me.Soaked, 30), "the server soaked the suit and told A");
        for (int i = 0; i < 60 && !_heard.Any(l => l.Contains("FO B wet")); i++)
        {
            Say("wet");
            await Heard("B", "wet", 2.5);
        }
        Expect(_heard.Any(l => l.Contains("FO B wet")), "B saw A soaked");
        // out, to the heat lamp, holding a torch
        me.GlobalPosition = t.ToGlobal(FurconTerrace.P(TerraceLayout.LampX + 1.5, TerraceLayout.LampY, t.Top + 0.3));
        me.Velocity = Vector3.Zero;
        _items.Inventory.Add(ItemId.Torch, 1);
        for (int s = 0; s < Inventory.Size; s++)
            if (_items.Inventory[s].Id == ItemId.Torch) { _items.Inventory.Put(0, _items.Inventory[s]); break; }
        _items.Inventory.Select(0);
        Expect(_items.Inventory.HeldId == ItemId.Torch, "the torch in hand");
        Expect(await Until(() => !me.Soaked, 90), "the lamp dried the suit");
        for (int i = 0; i < 60 && !_heard.Any(l => l.Contains("FO B dry")); i++)
        {
            Say("dry");
            await Heard("B", "dry", 2.5);
        }
        Expect(_heard.Any(l => l.Contains("FO B dry")), "B saw it dry and A's torch");
    }

    private async Task RunB()
    {
        if (!await Heard("A", "wet", 200)) { Fail("A never swam"); return; }
        Expect(await Until(() => Other() is { Soaked: true }, 30), "A's copy here is soaked (replicated)");
        Expect(await Until(() => Other() is { SoakDrawn: true }, 10), "and its fur is drawn wet");
        Say("wet");
        await Seconds(0.5);
        Say("wet");
        Expect(await Until(() => Other() is { Soaked: false }, 120), "A's copy dried");
        Expect(await Until(() => Other()?.GetNodeOrNull<HeldItemVisual>("HeldItem")?.GetNodeOrNull<OmniLight3D>(HeldItemVisual.TorchLightName) is { Visible: true }, 20), "A's torch lights up on this side");
        Say("dry");
        await Seconds(0.5);
        Say("dry");
    }
}
