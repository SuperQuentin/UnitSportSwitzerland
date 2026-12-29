using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Items;

/// <summary>
/// <c>--balloonnet A|B|C</c> (#3293, <c>tools/balloonnetcheck.sh</c>). B is tied to, A ties, C joins mid-flight.
/// B first refuses balloons: A's is refused and kept. Then B allows them: A sees B's body rise under a balloon, C sees the same
/// on arriving. B cuts the line (the balloon floats off on A), ties one to itself and leaves mid-flight: nothing of it stays on A.
/// </summary>
public partial class BalloonNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--balloonnet");

    public BalloonNetProbe(ItemController items) : base(items, "balloonnet", "balloonnet") { _role = Role ?? ""; }
    public BalloonNetProbe() : this(null!) { }

    public override async void _Ready()
    {
        if (_role == "B") GameSettings.Current.BalloonOk = false;
        if (!await Joined(120)) return;
        Say("on");
        try
        {
            if (_role == "A") await Lifter();
            else if (_role == "B") await Tied();
            else await Late();
        }
        catch (Exception e) { Expect(false, $"threw: {e}"); }
        await Finish(_role == "B" ? 0 : 20);   // B has to be gone: A checks what is left of its balloon
    }

    /// <summary>B's body as this peer sees it.</summary>
    private FootPlayer? Other()
    {
        foreach (var node in GetTree().GetNodesInGroup(FootPlayer.Group))
            if (node is FootPlayer { Npc: false } p && p != Me && NameOf(p) == "Bea") return p;
        return null;
    }

    private string NameOf(FootPlayer p) => FootPlayer.NetId(p.Name) is { } id && Chat!.TagNames.TryGetValue(id, out var name) ? name : "";

    private static bool Rigged(FootPlayer p) => p.HasNode(BalloonRig.NodeName);

    private async Task Lifter()
    {
        if (!await Heard("B", "on", 90) || !await Until(() => Other() != null, 20)) { Fail("no B"); return; }
        var b = Other()!;
        _items.Inventory.Put(0, new ItemStack(ItemId.SkyBalloon, 1));
        _items.Inventory.Select(0);
        var balloons = Balloons.Instance!;
        long id = FootPlayer.NetId(b.Name)!.Value;

        if (!await Heard("B", "beside", 30)) { Fail("B did not come"); return; }
        Expect(await Until(() => b.BalloonConsent == BalloonRules.ConsentNo && b.GlobalPosition.DistanceTo(Me!.GlobalPosition) < 3f, 15), "B beside me, refusing balloons");
        // past every client check: the server alone refuses. B has only just moved beside me, and on a busy PC the
        // server's picture of the two can be a moment behind mine: asked again while it says too far
        for (int tries = 0; tries < 5; tries++)
        {
            balloons.Tie(Me!, _items, SlotOf(ItemId.SkyBalloon), id);
            await Until(() => !balloons.Asking, 10);
            if (balloons.LastAnswer != BalloonRefusal.TooFar) break;
            await Seconds(2);
        }
        Expect(balloons.LastAnswer == BalloonRefusal.NoConsent, $"refused by B's setting ({balloons.LastAnswer})");
        Expect(CountOf(ItemId.SkyBalloon) == 1 && b.BalloonState == 0, "the balloon kept, B on the ground");

        Say("allow");
        Expect(await Until(() => b.BalloonConsent == BalloonRules.ConsentYes, 10), "B allows it now");
        float ground = Me!.GlobalPosition.Y;
        // turn to B: where a player happens to face on arriving is not this check's business
        var to = b.GlobalPosition - Me!.GlobalPosition;
        Me!.LookYaw = Mathf.Atan2(-to.X, -to.Z);
        Expect(await Until(() => Balloons.Target(Me!).Body == b, 5), $"B is who it would go to ({to.Length():F1} m)");
        _items.UseSlot(Me!, SlotOf(ItemId.SkyBalloon));   // the real use: B is in front
        Expect(await Until(() => !balloons.Asking, 10) && balloons.LastAnswer == BalloonRefusal.None, $"tied to B ({balloons.LastAnswer})");
        Expect(CountOf(ItemId.SkyBalloon) == 0 && Me!.BalloonState == 0, "the item spent, I stay");
        Expect(await Until(() => b.BalloonState == FootPlayer.BalloonRising && Rigged(b), 10), "I see the balloon over B");
        Expect(await Until(() => b.GlobalPosition.Y - ground > 150, 20), $"I see B rise ({b.GlobalPosition.Y - ground:F0} m)");
        Expect(b.Visible && b.PoseKind == FootPlayer.PoseHang && Rigged(b), "hanging, in sight, at height");
        Say("up");
        Expect(await Heard("C", "seen", 120), "C saw it on joining");
        Say("cut");
        Expect(await Until(() => b.BalloonState == 0, 15), "B cut the line: no balloon on B");
        Expect(await Until(() => !Rigged(b), 10), "the loose balloon floated off");

        if (!await Heard("B", "again", BalloonRules.Cooldown + 60)) { Fail("B did not go up again"); return; }
        Expect(await Until(() => b.BalloonState != 0 && Rigged(b), 10), "B's second balloon");
        Say("leave");
        Expect(await Until(() => GetTree().GetNodesInGroup(BalloonRig.Group).Count == 0, 20), "B left: no balloon stays behind");
    }

    private async Task Tied()
    {
        if (!await Heard("A", "on", 90)) { Fail("no A"); return; }
        FootPlayer? a = null;
        await Until(() => (a = GetTree().GetNodesInGroup(FootPlayer.Group).OfType<FootPlayer>().FirstOrDefault(p => !p.Npc && NameOf(p) == "Ada")) != null, 20);
        if (a == null) { Fail("no A body"); return; }
        var me = Me!;
        // two metres in front of where A looks
        var ahead = (-a.GlobalTransform.Basis.Z with { Y = 0 }).Normalized();
        me.GlobalPosition = a.GlobalPosition + ahead * 2f;
        await Until(() => me.IsOnFloor(), 5);
        Say("beside");
        if (!await Heard("A", "allow", 60)) { Fail("A never asked"); return; }
        GameSettings.Current.BalloonOk = true;
        float ground = me.GlobalPosition.Y;
        Expect(await Until(() => me.BalloonState != 0, 20), "a balloon was tied to me");
        if (!await Heard("A", "cut", 150)) { Fail("never told to cut"); return; }
        Expect(me.BalloonState == FootPlayer.BalloonRising, $"still up ({me.GlobalPosition.Y - ground:F0} m)");
        me.CutBalloon();
        Expect(await Until(() => me.IsOnFloor() && me.Ride == RideKind.OnFoot, 90) && !me.KnockedOut, "down and alive");
        await Until(() => !Rigged(me), 10);

        _items.Inventory.Put(0, new ItemStack(ItemId.SkyBalloon, 1));
        Balloons.Instance!.Tie(me, _items, 0, 0);   // on myself: the cooldown A's started still runs
        if (!await Until(() => !Balloons.Instance.Asking, 10)) { Fail("no answer"); return; }
        if (Balloons.Instance.LastAnswer == BalloonRefusal.Cooldown)
        {
            await Seconds(BalloonRules.Cooldown);
            Balloons.Instance.Tie(me, _items, SlotOf(ItemId.SkyBalloon), 0);
        }
        Expect(await Until(() => me.BalloonState != 0, 15), "tied to myself");
        Say("again");
        Expect(await Heard("A", "leave", 30), "A saw it");
        GD.Print($"{Log} leaving in mid-air");
    }

    private async Task Late()
    {
        FootPlayer? b = null;
        Expect(await Until(() => (b = Other()) is { BalloonState: not 0 } p && Rigged(p), 30), "joining mid-flight I see B's balloon");
        if (b != null) Expect(b.BalloonState == FootPlayer.BalloonRising && b.PoseKind == FootPlayer.PoseHang && b.GlobalPosition.Y - Me!.GlobalPosition.Y > 100,
            $"B hanging high up ({b.GlobalPosition.Y - Me!.GlobalPosition.Y:F0} m)");
        Say("seen");
    }
}
