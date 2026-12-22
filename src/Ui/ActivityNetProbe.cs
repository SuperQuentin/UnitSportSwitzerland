using Godot;
using UnitSport.Adventure.Versteckis;
using UnitSport.BattleRoyale;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.PaintArena;
using UnitSport.Phone;
using UnitSport.Player;

namespace UnitSport.Ui;

/// <summary>
/// <c>--activitynet paint|br|versteckis|race:a|b|c</c> with <c>--connect</c> (<c>tools/activitycheck.sh</c>, #2562): the start flow of one
/// activity on three clients. A opens it from the phone's Activities, B has the chat or the map open, C takes the phone out in the lobby and
/// during the countdown. At the takeover each has the phone in the pocket, no page or modal, no keys held, the mouse back, and walks at once
/// where the activity lets it. A start the server refuses leaves the menu open with the reason. <c>--activitypics dir</c> (a windowed A)
/// takes pictures and measures the longest frame of the entry.
/// </summary>
public partial class ActivityNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--activitynet");
    private const string Password = "actpw";
    private string _act = "";
    private long _frameAt;
    private bool _measure;
    private double _worstMs;

    public ActivityNetProbe(ItemController items) : base(items, "activitynet", "AN", "activitynet_") { }
    public ActivityNetProbe() : this(null!) { }

    private static string? Pics => CmdArgs.Value("--activitypics");

    public override async void _Ready()
    {
        var parts = (Role ?? "PAINT:A").Split(':');
        _act = parts[0].ToLowerInvariant();
        _role = parts.Length > 1 ? parts[1] : "A";
        if (!await Joined(200, () => _act switch
            {
                "paint" => PaintManager.Instance != null,
                "br" => BrManager.Instance != null,
                "versteckis" => VersteckisManager.Instance != null,
                _ => true,
            })) return;
        await Until(() => Me!.Down == 0 && !Me.KnockedOut, 30);
        Say("ready");
        if (_role == "A")
        {
            Expect(await Heard("B", "ready", 150) && await Heard("C", "ready", 150), "B and C are on");
            await Opener();
        }
        else await Joiner();
        await Finish(8.0);
    }

    public override void _Process(double delta)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_measure && _frameAt != 0) _worstMs = Math.Max(_worstMs, (now - _frameAt) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
        _frameAt = now;
    }

    // ---- what the player sees -------------------------------------------------------------------

    private static ActivityHud? Hud(Node from) => from.GetParent().GetNodeOrNull<ActivityHud>("ActivityHud");

    private bool InPocket => Me is { PhoneState: FootPlayer.PhonePocketState };

    private bool Clean => InPocket && GameShell.Instance?.Top == null && Modal.Current == null && !UiFocus.TextEntryActive;

    private string State => $"phone {Me?.PhoneState}, page {GameShell.Instance?.Top?.Name ?? "none"}, keys held {UiFocus.TextEntryActive}, mouse {MouseCapture.Mode}";

    private bool Replied(string text) => _heard.Any(l => l.Contains(text));

    private static Button? FindButton(Node n, string text)
    {
        if (n is Button b && b.Text == text) return b;
        foreach (var c in n.GetChildren(true))
            if (FindButton(c, text) is { } found) return found;
        return null;
    }

    /// <summary>The phone out, open on its Activities page, and its "Host…" tile pressed: the Activities screen over it.</summary>
    private async Task<bool> OpenFromPhone()
    {
        var phone = PhoneController.Instance!;
        phone.Open(PhoneScreens.Page.Activities);
        Button? host = null;
        Expect(await Until(() => Me!.PhoneState == FootPlayer.PhoneOpenState && (host = FindButton(phone, "Host…")) != null, 20),
            "the phone is open on its Activities page");
        host?.EmitSignal(BaseButton.SignalName.Pressed);
        return await Until(() => GameShell.Instance?.Top is ActivitiesScreen, 10);
    }

    private async Task Picture(string name)
    {
        if (Pics is not { } dir) return;
        for (int i = 0; i < 4; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        string path = ProjectSettings.GlobalizePath("res://" + dir);
        System.IO.Directory.CreateDirectory(path);
        var err = GetViewport().GetTexture().GetImage().SavePng($"{path}/{_act}_{name}.png");
        GD.Print($"{Log} picture {path}/{_act}_{name}.png ({err})");
    }

    // ---- the opener -----------------------------------------------------------------------------

    private async Task Opener()
    {
        if (!await LogIn(Password)) return;
        Expect(await OpenFromPhone(), "the Activities screen opens from the phone");
        string? tab = _act switch { "paint" => "Paint", "versteckis" => "Versteckis", "race" => "Race", _ => null };
        if (tab != null) ActivitiesScreen.Open(Enum.Parse<ActivitiesScreen.Tab>(tab));
        var (open, start, refusal) = _act switch
        {
            "paint" => ("/paint open", "/paint start", "at least"),
            "versteckis" => ("/vs open nearest 2 bots off", "/vs start", "at least"),
            "br" => ("/br open here 5 short", "/br start", ""),
            _ => ("/race start 600 foot", "", ""),
        };
        if (_act == "br") Chat!.Send("/br bots off");
        Chat!.Send(open);
        // the admin who opens a match is not in it until he joins
        if (_act == "br") { await Seconds(1.0); Chat.Send("/br join"); }
        Say("open");
        if (refusal.Length > 0)
        {
            // alone, the start is refused: the menu stays, the reason is told, nothing moves
            Expect(await Until(() => Lobby, 60), "the lobby is open");
            Chat.Send(start);
            Expect(await Until(() => _heard.Any(l => l.Contains(refusal, StringComparison.OrdinalIgnoreCase)), 20), "the start alone is refused with a reason");
            await Seconds(1.0);
            Expect(GameShell.Instance?.Top is ActivitiesScreen && ActivityFlow.Current == null, $"and the menu stays open ({State})");
        }
        Say("may join");
        Expect(await Heard("B", "set", 90) && await Heard("C", "set", 90), "B and C are in the lobby with things open");
        if (Pics != null)
        {
            GameShell.Instance?.CloseAll();
            PhoneController.Instance?.PutAway();
            Expect(await Until(() => InPocket && Hud(this)?.Line?.Contains("lobby") == true, 20), $"the lobby line shows with the menu closed ({Hud(this)?.Line})");
            await Picture("1_lobby_line");
            Expect(await OpenFromPhone(), "and the phone opens the screen again");
            ActivitiesScreen.Open(ActivitiesScreen.Tab.Paint);
        }
        _measure = true;
        if (start.Length > 0) Chat.Send(start);
        await Taken();
        await Seconds(8.0);
        Say("checked");
        Expect(await Heard("B", "checked", 60) && await Heard("C", "checked", 60), "B and C have checked");
        Chat.Send(_act switch { "paint" => "/paint leave", "versteckis" => "/vs leave", "br" => "/br cancel", _ => "/race leave" });
        Expect(await Until(() => ActivityFlow.Current == null, 30), $"the activity ends here (still {ActivityFlow.Current?.Name})");
        await Seconds(2.0);
        Expect(GameShell.Instance?.Top == null, $"and no menu reopened ({State})");
    }

    private bool Lobby => _act switch
    {
        "paint" => PaintManager.Instance?.Mine != null,
        "versteckis" => VersteckisManager.Instance?.Mine is { Kinds.Count: > 0 },   // the village is read
        "br" => BrManager.Instance is { } br && br.State.Phase == BrPhase.Lobby,
        _ => true,
    };

    // ---- the joiners ----------------------------------------------------------------------------

    private async Task Joiner()
    {
        Expect(await Heard("A", "may join", 200), "A opened the lobby");
        string join = _act switch { "paint" => "/paint join", "versteckis" => "/vs join", "br" => "/br join", _ => "/race join" };
        await Seconds(_role == "C" ? 1.0 : 0.3);   // one command at a time through the server's flood gate
        Chat!.Send(join);
        if (_act != "race")
            Expect(await Until(() => Joined_, 30), "in the lobby");
        if (_role == "B")
        {
            if (_act is "paint" or "versteckis")
                Expect(await Until(() => Hud(this)?.Line?.Contains("lobby") == true, 15), $"the lobby line shows ({Hud(this)?.Line})");
            if (_act == "br") XR.XrPad.Tap(PlayerInput.Teleport);
            else
            {
                ChatUi.Instance!.OpenInput("half a line");
            }
            Expect(await Until(() => !Clean, 15), $"B has {(_act == "br" ? "the map" : "the chat")} open");
        }
        else
        {
            PhoneController.Instance!.TakeOut();
            Expect(await Until(() => !InPocket, 15), "C has the phone out in the lobby");
        }
        Say("set");
        if (_role == "C")
        {
            // and again once the countdown runs: refused where the activity blocks the phone, put away at the takeover otherwise
            await Until(() => Starting || ActivityFlow.Current != null, 90);
            bool out_ = PhoneController.Instance.TakeOut() || !InPocket;
            // a race counts down on the grid, after the first takeover: GO takes over again
            if (_act == "race") Expect(out_ && await Until(() => !InPocket, 5) && await Until(() => InPocket, 40), $"the phone taken out on the grid goes away at GO ({State})");
            else if (ActivityFlow.Allows(ActivityDoor.Phone)) GD.Print($"{Log} the phone in the countdown: {out_}");
            else Expect(!out_, "the phone stays in the pocket in here");
        }
        await Taken();
        if (_role == "B" && _act is "paint" or "versteckis")
        {
            ChatUi.Instance!.OpenInput();
            Expect(ChatUi.Instance.Typed == "half a line", $"the half-typed line is kept, not sent ({ChatUi.Instance.Typed})");
            ChatUi.Instance.CloseInput();
        }
        Say("checked");
        Expect(await Heard("A", "checked", 90), "A has checked");
        Chat.Send(_act switch { "paint" => "/paint leave", "versteckis" => "/vs leave", "br" => "/br leave", _ => "/race leave" });
        Expect(await Until(() => ActivityFlow.Current == null, 40), $"the activity ends here too (still {ActivityFlow.Current?.Name})");
    }

    private bool Joined_ => _act switch
    {
        "paint" => PaintManager.Instance?.Mine != null,
        "versteckis" => VersteckisManager.Instance?.Mine != null,
        "br" => BrManager.Instance is { } br && br.State.Find(br.Me) != null,
        _ => true,
    };

    private bool Starting => _act switch
    {
        "paint" => PaintManager.Instance?.Mine is { Phase: PaintPhase.Countdown or PaintPhase.Playing },
        "versteckis" => VersteckisManager.Instance?.Mine is { Phase: not VsPhase.Lobby },
        "br" => BrManager.Instance is { } br && br.State.Phase is BrPhase.Countdown or BrPhase.Playing,
        _ => false,
    };

    /// <summary>The takeover, and what a player finds right after it.</summary>
    private async Task Taken()
    {
        bool taken = await Until(() => ActivityFlow.Current?.Key == _act, 120);
        Expect(taken, $"{_act} takes the player over");
        if (!taken) return;
        if (_act == "paint") Expect(await Until(() => PaintManager.InArena && PaintManager.Instance!.Arena != null, 30), "in the arena");
        await Seconds(0.3);
        Expect(Clean && MouseCapture.Mode == Input.MouseModeEnum.Captured, $"at the takeover nothing holds the input ({State})");
        if (_role == "A")
        {
            await Seconds(2.0);
            _measure = false;
            GD.Print($"{Log} longest frame of the entry: {_worstMs:F0} ms");
            await Picture("2_countdown");
        }
        if (_act is "paint" or "versteckis")
        {
            await Seconds(_act == "paint" ? 1.0 : 2.0);
            var from = Me!.GlobalPosition;
            Input.ActionPress(PlayerInput.MoveForward);
            bool walked = await Until(() => Me!.GlobalPosition.DistanceTo(from) > 0.5f, 8);
            Input.ActionRelease(PlayerInput.MoveForward);
            Expect(walked, $"and walks at once ({Me!.GlobalPosition.DistanceTo(from):F2} m; {State})");
        }
        if (_role == "A")
        {
            await Picture("3_inside");
        }
    }
}
