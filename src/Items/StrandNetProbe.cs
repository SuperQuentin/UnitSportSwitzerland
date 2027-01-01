using Godot;
using UnitSport.Adventure;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.Items;

/// <summary>
/// <c>--strandnet A|B|back|again</c> with <c>--connect</c> (driven by <c>tools/strandnetcheck.sh</c>): likes on gadgets (#3291).
/// A strings a zipline and sets a trampoline and rides its own (no like). B rides A's zipline: A is told "+1" and both see the
/// count; B's thumbs-ups add up to five a day. A leaves, B bounces on A's trampoline and gives it a thumbs-up. After a server
/// restart A comes back (<c>back</c>): told once, the totals in its progress; and again (<c>again</c>): told nothing.
/// Windowed, it writes <c>test_output/strand_*.png</c>.
/// </summary>
public partial class StrandNetProbe : Node
{
    public static string? Role => CmdArgs.Value("--strandnet");

    private readonly ItemController _items;
    private readonly List<string> _heard = new();
    private string _role = "";
    private int _failures;

    public StrandNetProbe(ItemController items) => _items = items;
    public StrandNetProbe() : this(null!) { }

    private ChatManager? Chat => GetParent().GetNodeOrNull<ChatManager>(ChatManager.NodeName);
    private FootPlayer? Me => GetViewport().GetCamera3D()?.GetParent() as FootPlayer;
    private PlacedObjects Placed => PlacedObjects.Instance!;
    private static StrandProgress Mine => AdventureService.Instance!.Mine.Get(StrandProgress.Section);

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (!await Until(() => Chat != null && Permissions.Online && Me is { } m && m.IsOnFloor() && PlacedObjects.Instance != null
                && AdventureService.Instance != null, 150))
        {
            GD.Print($"[strandnet {_role}] RESULT: FAILED - no player on the ground");
            GetTree().Quit(1);
            return;
        }
        Chat!.LineReceived += (line, _) => _heard.Add(line);
        try
        {
            switch (_role)
            {
                case "A": await RunA(Me!); break;
                case "B": await RunB(Me!); break;
                case "back": await RunBack(); break;
                default: await RunAgain(); break;
            }
        }
        catch (Exception e) { Expect(false, $"threw: {e.Message}"); }
        GD.Print(_failures == 0 ? $"[strandnet {_role}] RESULT: ok" : $"[strandnet {_role}] RESULT: FAILED ({_failures})");
        await Seconds(1.0);
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }

    private async Task RunA(FootPlayer me)
    {
        var low = me.GlobalPosition;
        var high = low + new Vector3(-30f, 8f, 0);
        long zip = await Place(PlacedKind.Zipline, new Transform3D(Basis.Identity, low), Build.Gadgets.ZipPayload(Placed.Origin.ToGlobal(high)));
        long tramp = await Place(PlacedKind.Trampoline, new Transform3D(Basis.Identity, low + new Vector3(6f, 0, 6f)), "");
        Expect(zip > 0 && tramp > 0, "a zipline and a trampoline set down");

        // its own zipline: no like
        await Ride(me, high);
        await Seconds(1.0);
        Expect(Placed.LikesOn(zip) == 0 && Placed.LikeToasts == 0, $"riding its own gives nothing ({Placed.LikesOn(zip)})");
        me.GlobalPosition = low + new Vector3(10f, 0.2f, -6f);

        for (int i = 0; i < 60 && !_heard.Any(l => l.Contains("SN B ready")); i++)
        {
            Say($"placed {zip} {tramp}");
            await Heard("B", "ready", 2.5);
        }
        if (!await Heard("B", "rode", 60)) { Expect(false, "B never rode"); return; }
        Expect(await Until(() => Placed.LikeToasts > 0, 15), "told of the ride");
        Expect(Placed.LastLikeToast == "Bea used your zipline: +1", $"the toast: '{Placed.LastLikeToast}'");
        Expect(await Until(() => Placed.LikesOn(zip) == 1 && Mine.Received == 1, 5), $"the count is 1 here ({Placed.LikesOn(zip)}), 1 received ({Mine.Received})");
        await Shot("toast");
        Say("told");

        // B holds its thumbs-up: seen from near, and from where one would decide to walk over
        if (!await Heard("B", "holding", 90)) { Expect(false, "B never held its thumb up"); return; }
        if (Windowed)
        {
            var spot = Placed.All[zip].WorldTransform(Placed.Origin).Origin + new Vector3(0, 0.2f, 3.5f);   // where B stands
            await Seconds(10);   // its "holding" speech bubble lies over the head
            foreach (int far in new[] { 2, 10, 20 })
            {
                me.GlobalPosition = spot + new Vector3(0.7f, 0, -0.7f) * far;
                me.LookYaw = Mathf.Pi * 0.75f;
                await Seconds(1.5);
                await Shot($"thumb_{far}m{(CmdArgs.Value("--style") is { } style ? "_" + style : "")}");
            }
        }
        Say("seen");

        if (!await Heard("B", "thumbed", 90)) { Expect(false, "B never finished its thumbs"); return; }
        Expect(await Until(() => Placed.LikesOn(zip) == 6 && Mine.Received == 6, 10), $"five thumbs-ups more: 6 on the zipline ({Placed.LikesOn(zip)}), {Mine.Received} received");
        if (Windowed)
        {
            Ui.AdventureLog.Open("strand");
            await Seconds(1.0);
            await Shot("journal");
            GameShell.Instance?.Back();
        }
        Say("bye");
        await Seconds(0.5);
    }

    private async Task RunB(FootPlayer me)
    {
        if (!await Heard("A", "placed", 150)) { Expect(false, "A never placed"); return; }
        var ids = _heard.Last(l => l.Contains("SN A placed")).Split(' ').TakeLast(2).Select(long.Parse).ToArray();
        long zip = ids[0], tramp = ids[1];
        Expect(await Until(() => ids.All(Placed.All.ContainsKey), 10), "both in the join snapshot");
        Expect(Label(zip) == "Ann's zipline", $"the label names the owner: '{Label(zip)}'");
        Say("ready");

        var o = Placed.All[zip];
        await Ride(me, Placed.Origin.ToWorld(Build.Gadgets.ZipTop(o.Payload)!.Value));
        Expect(await Until(() => Placed.LikesOn(zip) == 1, 10), $"the ride counted: {Placed.LikesOn(zip)}");
        Say("rode");
        await Heard("A", "told", 30);

        // thumbs-ups: standing by the low post, looking at it
        var low = o.WorldTransform(Placed.Origin).Origin;
        me.GlobalPosition = low + new Vector3(0, 0.2f, 3.5f);
        me.LookYaw = 0f;   // towards -Z, the post
        await Seconds(1.5);
        for (int i = 0; i < 6; i++)
        {
            me.DanceId = FootPlayer.EmoteDanceBase + Avatar.HumanMeshBuilder.EmoteIndex(Avatar.HumanMeshBuilder.ThumbsUpEmote);
            Placed.ThumbsUp(me);
            await Seconds(1.0);
        }
        Expect(await Until(() => Placed.LikesOn(zip) == 6, 10), $"five thumbs-ups count, the sixth does not: {Placed.LikesOn(zip)}");
        Expect(await Until(() => Placed.LastLikeToast.Contains("last thumbs-up"), 5), $"told of the limit: '{Placed.LastLikeToast}'");
        Expect(await Until(() => Mine.Given == 6, 5), $"6 given ({Mine.Given})");
        Expect(await Until(() => Label(zip) == "Ann's zipline\n6 likes", 5), $"the label: '{Label(zip).Replace("\n", " | ")}'");
        if (Windowed)
        {
            me.LookYaw = 0f;
            await Seconds(1.0);
            await Shot("label");
        }
        _items.Inventory.SetHolstered(true);   // an empty hand, so the fist and thumb are drawn too
        Say("holding");
        await Heard("A", "seen", 60);
        me.DanceId = 0;
        Say("thumbed");

        if (!await Heard("A", "bye", 60)) { Expect(false, "A never left"); return; }
        await Seconds(4);
        // A is away: a bounce on its trampoline, and a thumbs-up for it
        var mat = Placed.All[tramp].WorldTransform(Placed.Origin).Origin;
        me.GlobalPosition = mat + Vector3.Up * 0.6f;
        Expect(await Until(() => Placed.LikesOn(tramp) == 1, 10), $"the bounce counted: {Placed.LikesOn(tramp)}");
        await Until(() => me.IsOnFloor(), 10);
        me.GlobalPosition = mat + new Vector3(0, 0.2f, 3f); me.Velocity = Vector3.Zero;   // the bounce may still be carrying it
        me.LookYaw = 0f;
        await Seconds(1.5);
        Placed.ThumbsUp(me);
        Expect(await Until(() => Placed.LikesOn(tramp) == 2, 10), $"and the thumbs-up: {Placed.LikesOn(tramp)}");
    }

    private async Task RunBack()
    {
        Expect(await Until(() => Placed.LikeToasts > 0, 20), "told at the join");
        Expect(Placed.LastLikeToast == "While you were away: 2 likes, most for your trampoline", $"the summary: '{Placed.LastLikeToast}'");
        await ToastShots();
        Expect(await Until(() => Mine.Received == 8 && Mine.Away.Length > 0, 10), $"8 received in all ({Mine.Received})");
        Expect(Mine.BestGadget == "zipline" && Mine.BestLikes == 6, $"the most liked: {Mine.BestGadget} {Mine.BestLikes}");
        await Seconds(4);
        Expect(Placed.LikeToasts == 1, $"told once ({Placed.LikeToasts})");
    }

    private async Task RunAgain()
    {
        await Seconds(6);
        Expect(Placed.LikeToasts == 0, $"nothing more to tell ({Placed.LikeToasts})");
        Expect(Mine.Received == 8, $"the total kept ({Mine.Received})");
    }

    private bool Windowed => DisplayServer.GetName() != "headless";

    /// <summary>The away summary at a small (4:3), a normal and a wide window, chat closed and open: it never lies across the chat (#3291).</summary>
    private async Task ToastShots()
    {
        string said = Placed.LastLikeToast;
        foreach (var (name, size) in new[] { ("small", new Vector2I(1024, 768)), ("normal", new Vector2I(1600, 900)), ("wide", new Vector2I(2100, 900)) })
            foreach (bool typing in new[] { false, true })
            {
                if (typing) ChatUi.Instance?.OpenInput();
                _items.Toast(said, 6f);
                await Shot($"away_{name}{(typing ? "_chat" : "")}", size);
                GD.Print($"[strandnet {_role}] toast {_items.Ui.ToastState}");
                Expect(_items.Ui.ToastClearOfChat, $"the toast is clear of the chat ({name}, chat {(typing ? "open" : "closed")})");
                if (typing) ChatUi.Instance?.CloseInput();
            }
    }

    private async Task Shot(string name, Vector2I? size = null)
    {
        if (!Windowed) return;
        GetWindow().Size = size ?? new Vector2I(1600, 900);   // a label is judged at a size people play at
        for (int i = 0; i < 20; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        string dir = ProjectSettings.GlobalizePath("res://test_output");
        System.IO.Directory.CreateDirectory(dir);
        GetViewport().GetTexture().GetImage().SavePng($"{dir}/strand_{name}.png");
        GD.Print($"[strandnet {_role}] shot {dir}/strand_{name}.png");
    }

    private string Label(long id) =>
        GetTree().Root.FindChild($"P{id}", true, false)?.GetChildren().OfType<Label3D>().FirstOrDefault()?.Text ?? "";

    /// <summary>Boards the zipline at its top and waits for the bottom.</summary>
    private async Task Ride(FootPlayer me, Vector3 high)
    {
        // held at the post's top (nothing to stand on up there): the server judges reach from the body it last heard of
        await Until(() => { me.GlobalPosition = high + Vector3.Up * 0.2f; me.Velocity = Vector3.Zero; return false; }, 1.0);
        me.GlobalPosition = high + Vector3.Up * 0.2f;
        _items.GadgetTool.Board(me, PlacedKind.Zipline);
        Expect(_items.GadgetTool.Riding, "on the zipline");
        await Until(() => !_items.GadgetTool.Riding, 20);
        await Seconds(0.5);
    }

    private async Task<long> Place(PlacedKind kind, Transform3D at, string payload)
    {
        PlacedResult? result = null;
        for (int attempt = 0; attempt < 10; attempt++)
        {
            result = null;
            Placed.RequestPlace(kind, at, payload, r => result = r);
            await Until(() => result != null, 5);
            if (result is { Ok: false, Refused: "Too far away." }) { await Seconds(1); continue; }
            break;
        }
        return result?.Object?.Id ?? 0;
    }

    private void Say(string what)
    {
        GD.Print($"[strandnet {_role}] say {what}");
        Chat?.Send($"SN {_role} {what}");
    }

    private Task<bool> Heard(string role, string what, double seconds) =>
        Until(() => _heard.Any(l => l.Contains($"SN {role} {what}")), seconds);

    private async Task<bool> Until(Func<bool> condition, double seconds)
    {
        double end = GameClock.Now + seconds;
        while (!condition())
        {
            if (GameClock.Now > end) return false;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        return true;
    }

    private async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    private void Expect(bool ok, string what)
    {
        GD.Print($"[strandnet {_role}] {(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) _failures++;
    }
}
