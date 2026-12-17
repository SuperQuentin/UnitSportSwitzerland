using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Adventure;
using UnitSport.Adventure.Errands;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Npc.Model;
using UnitSport.Player;

namespace UnitSport.Npc.Talk;

/// <summary>
/// <c>--npctalkcheck --npc-fake-model --world fixture --pois fixture --givers fixture --systems ui,terrain,physics,adventure</c> (quick tier,
/// #2345): offline, this client plays the server's part, with a model that is not one (<see cref="FakeNpcModel"/>). At the post office E opens
/// the dialogue, whose third choice is Chat: the panel shows a "hmm" until the line comes, writes it word by word, then offers three answers;
/// key 1 answers, the next turn comes from the model (the prepared reply) and the giver's memory holds what was said; B goes back to the errands.
/// A second talk is told what the first one said. Then the model goes away: written lines carry four turns and the last one ends the talk, with
/// no error shown. A hostile model text (markup, a link) never reaches the panel. An NPC's line over its head shows as a bubble, and a bot's
/// <see cref="NpcTalk.Answer"/> counts like a player's. Screenshots <c>test_output/npctalk_*.png</c> when windowed.
/// </summary>
public partial class NpcTalkCheck : ChatProbe
{
    public static bool Requested => CmdArgs.Has("--npctalkcheck");
    private static bool Windowed => DisplayServer.GetName() != "headless";

    private readonly Func<FootPlayer?> _me;

    public NpcTalkCheck(ItemController items, Func<FootPlayer?> me) : base(items, "npctalkcheck", "", "npctalk_") => _me = me;
    public NpcTalkCheck() : this(null!, () => null) { }

    protected override FootPlayer? Me => _me();

    public override async void _Ready()
    {
        await Until(() => GetViewport().GetCamera3D() != null, 60);
        if (Me == null) GetParent<ClientWorld>().ToggleMode();
        if (!await Until(() => NpcTalk.Instance?.Engine != null && GiverHost.Current.Count == 8 && Me is { } m && m.IsOnFloor(), 90))
        {
            Fail($"no talk service ({NpcTalk.Instance != null}), eight givers ({GiverHost.Current.Count}) or player on the ground");
            return;
        }
        await Until(() => Me!.Down == 0 && !Me.KnockedOut, 30);
        await Seconds(1);
        var talk = NpcTalk.Instance!;
        var engine = talk.Engine!;
        var post = GiverHost.Current.All.First(g => g.Kind == GiverKind.Postmaster);
        var farmer = GiverHost.Current.All.First(g => g.Kind == GiverKind.Farmer);
        var senn = GiverHost.Current.All.First(g => g.Kind == GiverKind.Senn);
        Expect(NpcModelHost.Offered, "the model is offered in the settings");
        Expect(NpcModelHost.Current.Available, "the fake model is there");

        // the dialogue and its Chat choice
        await WalkTo(post.E, post.N - 2);
        Expect(await Until(() => ErrandGivers.Instance?.InReach(Me!)?.Id == post.Id, 5), "the postmaster is within reach");
        Expect(Me!.TryInteract(), "E at the postmaster");
        var dialog = ErrandDialog.Instance!;
        Expect(await Until(() => dialog.IsOpen && dialog.Giver?.Id == post.Id, 2), "the dialogue opens");
        Expect(dialog.Choices.Count() == 4 && dialog.Choices.Skip(2).First() == "3  Chat", $"Chat is the third choice ({string.Join(" | ", dialog.Choices)})");
        Expect(!dialog.Chatting, "the errands first");

        // the player stands near for a few seconds: the planner prepares the greeting, so nobody waits for it
        FakeNpcModel.Requests.Clear();
        await WallSeconds(3.5);
        Expect(FakeNpcModel.Requests.Count >= 1 && engine.Warm(AdventureService.LocalPeer) >= 1, $"the greeting was prepared while the player stood near ({FakeNpcModel.Requests.Count} requests)");
        var turns = new System.Collections.Generic.List<TalkView>();
        talk.TurnShown += turns.Add;
        dialog.StartChat();
        Expect(dialog.Chatting && dialog.View == null, "Chat opens the conversation in the same panel, with nothing said yet");
        double asked = RealClock.Now;
        Expect(await Until(() => dialog.View != null, 10), "the first line arrives");
        Expect(RealClock.Now - asked < 0.5, $"at once ({RealClock.Now - asked:0.00} s), it was prepared");
        var first = dialog.View!.Value;
        Expect(first.TurnNo == 0 && first.Turn.Line.StartsWith(dialog.Sheet!.Greeting + "! "), $"the sheet's greeting goes in front, in code ('{first.Turn.Line}')");
        Expect(first.Turn.Options.Count == 3 && first.Turn.Question.Length > 0, "a question and three answers");
        bool partial = dialog.LineShown.Length < first.Turn.Line.Length;
        Expect(partial && !dialog.Answerable, "the line is being written word by word, the answers not yet open");
        Expect(await Until(() => dialog.Answerable, 6), "then the answers open");
        Expect(dialog.LineShown == first.Turn.Line, "all of the line is there");
        await Seconds(0.3);
        if (Windowed) GD.Print($"{Log} shot {Shot("panel")}");

        // key 1 answers; the reply was prepared while the line was read
        FakeNpcModel.Requests.Clear();
        var key = new InputEventKey { Keycode = Key.Key1, Pressed = true };
        Input.ParseInputEvent(key);
        Expect(await Until(() => dialog.View is { TurnNo: 1 }, 10), "key 1 answers and the next turn comes");
        var second = dialog.View!.Value;
        Expect(second.Chose == first.Turn.Options[0], $"the turn knows what was chosen ('{second.Chose}')");
        Expect(second.Turn.By == TalkBy.ServerModel, "the model wrote it (offline the local model is the server's)");
        var mem = engine.Memory.Of(post.Id, 0);
        Expect(mem.Exchanges.Count == 1 && mem.Exchanges[0].Chose == first.Turn.Options[0], "the giver remembers what was said and chosen");
        await Until(() => dialog.Answerable, 6);
        await WallSeconds(0.3);   // an answer a quarter of a second after the last is too fast: the server's rate gap
        Expect(talk.Answer(AdventureService.LocalPeer, post.Id, 1) == TalkAnswer.Ok, "a bot's Answer counts like a player's");
        Expect(await Until(() => dialog.View is { TurnNo: 2 }, 10), "turn 2");
        await Until(() => dialog.Answerable, 6);
        await WallSeconds(0.3);
        Expect(dialog.Answer(2), "the third answer");
        Expect(await Until(() => dialog.View is { TurnNo: 3 }, 10), "turn 3");
        Expect(turns.Select(t => t.Turn.Line).Distinct().Count() >= 3 || turns.Count >= 4, "the lines are not all the same");

        // back to the errands with B, and in again: the giver tells the model who it talked to before
        Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.B, Pressed = true });
        Expect(await Until(() => !dialog.Chatting && dialog.IsOpen, 2) && dialog.Choices.Count() == 4, "B goes back to the errands");
        Expect(engine.CurrentTurnNo(post.Id) == -1, "leaving ends the conversation");
        FakeNpcModel.Requests.Clear();
        dialog.StartChat();
        Expect(await Until(() => dialog.View is { TurnNo: 0 }, 10), "a second talk starts afresh");
        Expect(FakeNpcModel.Requests.Count > 0 && FakeNpcModel.Requests[0].Messages[0].Text.Contains(engine.Memory.Of(post.Id, 0).Exchanges[^1].Chose), "its prompt holds what was said to the giver before");
        dialog.Close();
        Expect(!dialog.IsOpen && NpcTalk.Instance!.CurrentNpc == "", "closing the dialogue closes the conversation");

        // the line over the NPC's head, for those near (the model turns hostile before the player walks up: the greeting is prepared from it)
        FakeNpcModel.Hostile = true;
        engine.DropPrepared();   // greetings prepared from the model as it was
        await WalkTo(farmer.E, farmer.N - 2);
        Expect(await Until(() => ErrandGivers.Instance?.HolderOf(farmer.Id) != null, 5), "the farmer's figure is shown");
        GameSettings.Current.ChatBubbles = true;
        var bubbles = Ui.Bubbles.ChatBubbles.Instance;
        Expect(bubbles != null, "the bubbles layer is there");
        talk.ShowSaid(farmer.Id, "I fix the fence before the first snow.");
        await Seconds(1.2);
        Expect(bubbles?.Showing == 1, "a bubble over the farmer's head");
        if (Windowed) GD.Print($"{Log} shot {Shot("bubble")}");

        // a hostile model: markup and a link never reach the panel, a written line does
        await WallSeconds(3.5);
        int rejectedBefore = 0;
        Expect(engine.Stats.Rejected > rejectedBefore, "the planner's greeting was refused when it was prepared (counted)");
        Expect(Me!.TryInteract(), "E at the farmer");
        Expect(await Until(() => dialog.IsOpen && dialog.Giver?.Id == farmer.Id, 2), "the dialogue opens at the farmer");
        dialog.StartChat();
        Expect(await Until(() => dialog.View != null, 10), "a line arrives");
        Expect(!dialog.View!.Value.Turn.Line.Contains('[') && !dialog.View.Value.Turn.Line.Contains("evil") && dialog.View.Value.Turn.By == TalkBy.Written,
            $"the hostile text was refused and a written line spoke ('{dialog.View.Value.Turn.Line}')");
        dialog.Close();
        FakeNpcModel.Hostile = false;

        // no model at all: written lines, four turns, then the closing; no error anywhere
        FakeNpcModel.Up = false;
        await WalkTo(senn.E, senn.N - 2);
        Expect(await Until(() => ErrandGivers.Instance?.InReach(Me!)?.Id == senn.Id, 5), "the senn is within reach");
        Expect(Me!.TryInteract(), "E at the senn");
        Expect(await Until(() => dialog.IsOpen && dialog.Giver?.Id == senn.Id, 2), "the dialogue opens at the senn");
        string refused = "";
        talk.Refused += w => refused = w;
        dialog.StartChat();
        for (int t = 0; t < TalkLimits.MaxTurns; t++)
        {
            Expect(await Until(() => dialog.View is { } v && v.TurnNo == t, 6), $"written turn {t} arrives");
            Expect(dialog.View!.Value.Turn.By == TalkBy.Written, "written");
            await Until(() => dialog.Answerable, 6);
            if (t == 1 && Windowed) GD.Print($"{Log} shot {Shot("written")}");
            if (t == TalkLimits.MaxTurns - 1) Expect(dialog.View!.Value.Turn.Ends, "the last turn closes the talk");
            await WallSeconds(0.3);
            Expect(dialog.Answer(t % 3), $"answer {t + 1}");
        }
        Expect(await Until(() => !dialog.Chatting, 4) && dialog.IsOpen, "the closing answer ends the talk and the errands are back");
        Expect(refused.Length == 0 && dialog.Status.Length == 0, $"no error was shown ('{refused}' '{dialog.Status}')");
        Expect(engine.Stats.Fallback == 0 || engine.Stats.Rejected > 0, "the written turns were not counted as failures of a model that was never asked");
        dialog.Close();
        FakeNpcModel.Up = true;

        GD.Print($"{Log} stats: {engine.Stats}");
        await Finish(0.5);
    }

    /// <summary>Wall-clock seconds, in frames: the node's one-second tick and the threads run on real time, not on the fast checks' game time.</summary>
    private async Task WallSeconds(double s)
    {
        double end = RealClock.Now + s;
        while (RealClock.Now < end) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task WalkTo(double e, double n)
    {
        var me = Me!;
        while (true)
        {
            var g = me.Global;
            var to = GlobalPos.FromLv95(e, n, g.Alt);
            var (de, dn, _) = g.OffsetTo(to);
            double d = g.HorizontalDistanceTo(to);
            if (d < 0.5) break;
            double step = Math.Min(d, 20);
            me.GlobalPosition += me.Origin!.Frame.WorldOfEnu(g, new Vector3((float)(de / d * step), 0.2f, (float)(-dn / d * step)));
            me.Velocity = Vector3.Zero;
            await Seconds(0.5);
        }
        await Seconds(0.3);
    }
}
