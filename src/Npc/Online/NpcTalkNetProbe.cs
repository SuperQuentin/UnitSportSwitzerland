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
/// <c>--npctalknet lead|follow</c> with <c>--connect</c> (driven by <c>tools/npctalknetcheck.sh</c>, #2345): a dedicated server on the flat fixture
/// with no model of its own, Lea (<c>lead</c>, a model of her own, <see cref="FakeNpcModel"/>) and Tom (<c>follow</c>, none). What each reads is
/// what reached it from the other, the remote peer:
/// <list type="number">
/// <item>both open the postmaster's conversation: the same first line, written by Lea's model and sent on by the server (a client-made line is relayed);</item>
/// <item>both answer the same turn: the first answer counts, the other is refused, and both see the same choice made;</item>
/// <item>Lea's model turns bad (markup and a link): the server refuses it and a written line goes to both, with nothing of the markup;</item>
/// <item>Lea's model goes away: Tom talks to the senn on written lines alone, through to the end, and is shown no error.</item>
/// </list>
/// </summary>
public partial class NpcTalkNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--npctalknet");

    public NpcTalkNetProbe(ItemController items) : base(items, "npctalknet", "NT", "npctalknet_") { }
    public NpcTalkNetProbe() : this(null!) { }

    private readonly System.Collections.Generic.List<TalkView> _turns = new();
    private readonly System.Collections.Generic.List<string> _refusals = new();
    private static NpcTalk Talk => NpcTalk.Instance!;

    public override async void _Ready()
    {
        _role = Role ?? "LEAD";
        if (!await Joined(150, () => NpcTalk.Instance != null && GiverHost.Current.Count == 8)) return;
        await Until(() => Me!.Down == 0 && !Me.KnockedOut, 30);
        Talk.TurnShown += _turns.Add;
        Talk.Refused += _refusals.Add;
        if (_role == "LEAD") await Lead(); else await Follow();
        await Finish(6.0);
    }

    private static Giver Post => GiverHost.Current.All.First(g => g.Kind == GiverKind.Postmaster);
    private static Giver Senn => GiverHost.Current.All.First(g => g.Kind == GiverKind.Senn);
    private static string Hash(string s) => (ErrandHash.Of(s) & 0xFFFFFF).ToString("x");
    // a struct: LastOrDefault would be a default value that is not null
    private TalkView? Turn(int no) => _turns.Any(t => t.TurnNo == no && t.NpcId == Post.Id) ? _turns.Last(t => t.TurnNo == no && t.NpcId == Post.Id) : null;

    private async Task<TalkView?> TurnAt(int no, double seconds)
    {
        await Until(() => Turn(no) != null, seconds);
        return Turn(no);
    }

    private async Task Lead()
    {
        FakeNpcModel.HostileFrom = TalkPrompt.ExampleMessages + 5;   // turn 2's request: the model turns bad
        Expect(await Heard("FOLLOW", "ready", 150), "Tom is on");
        await Jump(Post.Pos.Moved(0, -2));
        // the server learns about Lea's model once a second, with the node's tick
        await Until(() => false, 2.5);
        Say("here");
        Expect(await Heard("FOLLOW", "here", 60), "Tom stands at the post office too");
        Talk.OpenChat(Post.Id);
        Say("opened");   // Tom opens after her: the one who opens first leads the talk, and the lead's model writes it
        var t0 = await TurnAt(0, 60);
        Expect(t0 != null, "the first line arrives");
        if (t0 == null) return;
        Expect(t0.Value.Turn.By == TalkBy.PlayerModel && t0.Value.Turn.Line.Contains("FAKE") && t0.Value.Writer == "Lea", $"it is Lea's model's, sent through the server ({t0.Value.Turn.By}, '{t0.Value.Turn.Line}', '{t0.Value.Writer}')");
        Say("line " + Hash(t0.Value.Turn.Line));
        Expect(await Heard("FOLLOW", "linesame", 60), "Tom reads the same line");

        // both answer: Lea's goes first (a chat line apart), Tom's is the late one
        Say("go");
        await WallSeconds(0.4);
        Talk.AnswerChat(0);
        var t1 = await TurnAt(1, 30);
        Expect(t1 != null && t1.Value.Chose == t0.Value.Turn.Options[0] && t1.Value.ChosenBy != 0, "Lea's answer counts");
        if (t1 == null) return;
        Say("chose " + Hash(t1.Value.Chose));
        Expect(await Heard("FOLLOW", "chosesame", 60), "Tom sees the same choice made");
        Expect(await Heard("FOLLOW", "refused", 60), "Tom's late answer was refused");
        Expect(t1.Value.Turn.By == TalkBy.PlayerModel, "turn 1 is Lea's model's too");

        // her model turns bad: the server refuses the text and a written line goes out
        await WallSeconds(0.4);
        Talk.AnswerChat(1);
        var t2 = await TurnAt(2, 30);
        Expect(t2 != null && t2.Value.Turn.By == TalkBy.Written, $"a bad text is not used: a written line ({t2?.Turn.By})");
        Expect(t2 != null && !t2.Value.Turn.Line.Contains('[') && !t2.Value.Turn.Line.Contains("evil"), "and none of its markup reached her screen");
        Say("t2");
        Expect(await Heard("FOLLOW", "t2ok", 60), "Tom saw a clean written line too");

        // no model
        FakeNpcModel.Up = false;
        Talk.LeaveChat();
        await Until(() => false, 2.5);
        Say("modeloff");
        Expect(await Heard("FOLLOW", "written", 120), "Tom talked to the senn on written lines alone");
    }

    private async Task Follow()
    {
        for (int i = 0; i < 40 && !await Heard("LEAD", "here", 3); i++) Say("ready");
        await Jump(Post.Pos.Moved(2, -2));
        await Seconds(0.5);
        Say("here");
        Expect(await Heard("LEAD", "opened", 120), "Lea opened first");
        Talk.OpenChat(Post.Id);
        var t0 = await TurnAt(0, 60);
        Expect(t0 != null, "the first line arrives");
        if (t0 == null) return;
        string theirs = (await HeardStarting("LEAD", "line ", 60)) ?? "";
        bool same = theirs.StartsWith("line ") && theirs["line ".Length..] == Hash(t0.Value.Turn.Line);
        Expect(same, $"the same line on the remote peer ('{t0.Value.Turn.Line}')");
        Expect(t0.Value.Turn.By == TalkBy.PlayerModel && t0.Value.Writer == "Lea", $"Lea's, relayed ({t0.Value.Turn.By}, '{t0.Value.Writer}')");
        Say(same ? "linesame" : "linediff");

        Expect(await Heard("LEAD", "go", 60), "Lea answers");
        await Until(() => Turn(1) != null, 30);
        Talk.AnswerChatAt(0, 2);   // the late one: that question is already answered
        var t1 = Turn(1);
        string chose = (await HeardStarting("LEAD", "chose ", 60)) ?? "";
        bool choseSame = t1 != null && chose.StartsWith("chose ") && chose["chose ".Length..] == Hash(t1.Value.Chose);
        Expect(choseSame, $"the same choice on the remote peer ('{t1?.Chose}')");
        Say(choseSame ? "chosesame" : "chosediff");
        Expect(await Until(() => _refusals.Count > 0, 15), $"the late answer is refused ('{string.Join("; ", _refusals)}')");
        Say("refused");

        var t2 = await TurnAt(2, 60);
        bool clean = t2 != null && t2.Value.Turn.By == TalkBy.Written && !t2.Value.Turn.Line.Contains('[') && !t2.Value.Turn.Line.Contains("evil");
        Expect(clean, $"a clean written line ({t2?.Turn.By}, '{t2?.Turn.Line}')");
        Say(clean ? "t2ok" : "t2bad");

        // Lea's model is gone: the senn, on written lines alone
        Expect(await Heard("LEAD", "modeloff", 120), "Lea's model is off");
        Talk.LeaveChat();
        await Jump(Senn.Pos.Moved(0, -2));
        await Seconds(0.5);
        _turns.Clear();
        _refusals.Clear();
        Talk.OpenChat(Senn.Id);
        bool allWritten = true;
        for (int t = 0; t < 4; t++)
        {
            bool got = await Until(() => _turns.Any(v => v.NpcId == Senn.Id && v.TurnNo == t), 60);
            Expect(got, $"written turn {t}");
            if (!got) { allWritten = false; break; }
            var v = _turns.Last(x => x.NpcId == Senn.Id && x.TurnNo == t);
            allWritten &= v.Turn.By == TalkBy.Written;
            await WallSeconds(0.4);   // nobody answers a quarter of a second after the line: the server's rate gap
            Talk.AnswerChat(t % 3);
        }
        Expect(allWritten, "all of them written");
        Expect(_refusals.Count == 0, $"no error shown ('{string.Join("; ", _refusals)}')");
        Say(allWritten && _refusals.Count == 0 ? "written" : "notwritten");
    }

    private async Task WallSeconds(double s)
    {
        double end = RealClock.Now + s;
        while (RealClock.Now < end) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Jump(GlobalPos target)
    {
        var me = Me!;
        var g = me.Global;
        var (toE, toN, _) = g.OffsetTo(target);
        me.GlobalPosition += me.Origin!.Frame.WorldOfEnu(g, new Vector3((float)toE, 0.2f, -(float)toN));
        me.Velocity = Vector3.Zero;
        await Seconds(0.5);
    }
}
