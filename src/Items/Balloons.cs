using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.Items;

/// <summary>
/// The sky balloon (#3293) at <c>World/Balloons</c> on the server and every client; offline the client plays the server's part
/// through the same methods. The server decides (<see cref="ServeTie"/>, a bot's way in too), the one tied moves its own body
/// (<c>FootPlayer.StartBalloon</c>): their machine first says whether there is open sky above, which only it knows. Docs:
/// <c>docs/notes/items/sky-balloon.md</c>.
/// </summary>
public partial class Balloons : Node
{
    public const string NodeName = "Balloons";

    /// <summary>Seconds the tied one's machine has to answer the order.</summary>
    private const double AnswerWait = 6;

    /// <summary>The client's copy (offline: the one copy).</summary>
    public static Balloons? Instance { get; private set; }
    /// <summary>The dedicated server's copy (bots).</summary>
    public static Balloons? Server { get; private set; }

    private bool _server, _networked;

    /// <summary>A body by its id, a bot's too.</summary>
    public Func<long, FootPlayer?> BodyOf { get; set; } = _ => null;
    /// <summary>Server: inside a building, which only the interiors know.</summary>
    public Func<long, bool>? IndoorsOf { get; set; }
    /// <summary>Server: in a race.</summary>
    public Func<long, bool>? RacingOf { get; set; }

    public static Balloons Create(Node world, bool server, bool networked)
    {
        var b = new Balloons { Name = NodeName, _server = server, _networked = networked };
        world.AddChild(b);
        return b;
    }

    /// <summary>This copy decides: the server, or an offline client.</summary>
    public bool Authority => _server || !_networked;

    public override void _EnterTree()
    {
        if (_server) Server = this;
        else Instance = this;
    }

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
        if (Server == this) Server = null;
    }

    private bool Connected(long peer) => peer > 0 && Multiplayer.MultiplayerPeer != null && Multiplayer.GetPeers().Contains((int)peer);
    private long Self => _networked ? Multiplayer.GetUniqueId() : 1;

    // ---- the server -------------------------------------------------------------------------------

    private readonly BalloonCooldowns _cooldowns = new();
    private readonly Dictionary<long, (long From, double Until)> _pending = new();
    private readonly List<long> _late = new();

    /// <summary>What the server knows of <paramref name="target"/>, for <see cref="BalloonRules.Check"/>.</summary>
    private BalloonFacts Facts(long requester, long target)
    {
        var from = BodyOf(requester);
        var to = BodyOf(target);
        if (from == null || to == null) return default;
        bool self = requester == target;
        return new BalloonFacts(true, self,
            self ? 0 : from.Global.DistanceTo(to.Global),
            to.Bot || !to.Npc,
            to.Bot ? BalloonRules.ConsentYes : to.BalloonConsent,
            to.Ride != RideKind.OnFoot,
            to.PoseKind is FootPlayer.PoseSit or FootPlayer.PoseProne,
            to.RidingWith != 0 || to.DeckOn != "" || to.CoasterSeat != 0,
            to.Indoors || IndoorsOf?.Invoke(target) == true,
            to.Down != 0 || to.KnockedOut || from.Down != 0 || from.KnockedOut,
            to.PoseKind == FootPlayer.PoseSwim,
            RacingOf?.Invoke(target) == true || RacingOf?.Invoke(requester) == true,
            Rounds.InRound(target) || Rounds.InRound(requester),
            to.FightPose != 0 || to.SchwingPose != 0 || to.AuraPose != 0 || to.PoseKind is FootPlayer.PoseHang or FootPlayer.PoseClimb or FootPlayer.PoseWallClimb && to.BalloonState == 0,
            to.BalloonState != 0 || _pending.ContainsKey(target),
            _cooldowns.Left(target, GameClock.Now),
            self ? 0f : to.GlobalVelocity.Length());
    }

    /// <summary>
    /// The authority: <paramref name="requester"/> (a peer or a bot) ties a balloon to <paramref name="target"/> (0: itself).
    /// Returns why not; on <see cref="BalloonRefusal.None"/> it is ordered, and the answer follows at once for a body run here.
    /// </summary>
    public BalloonRefusal ServeTie(long requester, long target)
    {
        if (!Authority) return BalloonRefusal.NoAnswer;
        if (target == 0) target = requester;
        var facts = Facts(requester, target);
        var why = BalloonRules.Check(facts);
        if (why != BalloonRefusal.None)
        {
            GD.Print($"[balloon] {requester} on {target}: refused, {why} ({facts.Distance:F1} m, {facts.Speed:F1} m/s)");
            Reply(requester, why, requester == target);
            return why;
        }
        var body = BodyOf(target)!;
        _pending[target] = (requester, GameClock.Now + AnswerWait);
        // a body run here (a bot's, and offline the player): its own physics knows the sky above it
        if (body.IsMultiplayerAuthority())
        {
            why = Begin(body);
            Done(target, why);
            return why;
        }
        if (Connected(target)) RpcId(target, MethodName.Order, requester);
        else Done(target, BalloonRefusal.NoTarget);
        return BalloonRefusal.None;
    }

    private void Done(long target, BalloonRefusal why)
    {
        if (!_pending.Remove(target, out var p)) return;
        if (why == BalloonRefusal.None) _cooldowns.Start(target, GameClock.Now);
        GD.Print($"[balloon] {p.From} on {target}: {(why == BalloonRefusal.None ? "up they go" : why.ToString())}");
        Reply(p.From, why, p.From == target);
    }

    private void Reply(long requester, BalloonRefusal why, bool self)
    {
        if (!_server)
        {
            if (requester == Self) Answered(why, self);
        }
        else if (Connected(requester)) RpcId(requester, MethodName.Answer, (int)why, self);
    }

    public override void _Process(double delta)
    {
        if (_pending.Count == 0) return;
        foreach (var (target, p) in _pending)
            if (GameClock.Now > p.Until || (_server && !Connected(target))) _late.Add(target);
        foreach (long target in _late) Done(target, BalloonRefusal.NoAnswer);
        _late.Clear();
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Ask(long target)
    {
        if (_server) ServeTie(Multiplayer.GetRemoteSenderId(), target);
    }

    /// <summary>The tied one's answer to the order: none, and it is under way.</summary>
    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Took(int why)
    {
        long sender = Multiplayer.GetRemoteSenderId();
        if (_server) Done(sender, Enum.IsDefined((BalloonRefusal)why) ? (BalloonRefusal)why : BalloonRefusal.NoAnswer);
    }

    /// <summary>The cooldown lifted (checks).</summary>
    public void ForgetCooldown(long who) => _cooldowns.Forget(who);

    // ---- the one tied ------------------------------------------------------------------------------

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Order(long requester)
    {
        var me = BodyOf(Self);
        // consent asked once more here: the setting may have changed since this body last published it
        var why = me == null ? BalloonRefusal.NoTarget
            : requester != Self && !GameSettings.Current.BalloonOk ? BalloonRefusal.NoConsent
            : Begin(me);
        if (why == BalloonRefusal.None && requester != Self) ItemController.Instance?.Toast(InputHints.Format("A balloon is tied to you! {jump} cuts the line."));
        RpcId(1, MethodName.Took, (int)why);
    }

    private static BalloonRefusal Begin(FootPlayer body)
    {
        var why = body.BalloonBlocked();
        if (why == BalloonRefusal.None) body.StartBalloon();
        return why;
    }

    // ---- the one who uses it ------------------------------------------------------------------------

    /// <summary>A balloon out of the pack and not yet answered for.</summary>
    public bool Asking { get; private set; }
    /// <summary>What the last use was answered (checks).</summary>
    public BalloonRefusal? LastAnswer { get; private set; }

    /// <summary>
    /// The person the balloon would go to: the nearest in front within <see cref="BalloonRules.Reach"/>, else nobody (it goes to
    /// the one holding it). Returns its id, 0 for oneself.
    /// </summary>
    public static (long Id, FootPlayer? Body) Target(FootPlayer me)
    {
        var ahead = me.CameraOrNull is { } cam ? -cam.GlobalTransform.Basis.Z : -me.GlobalTransform.Basis.Z;
        ahead = ahead with { Y = 0 };
        ahead = ahead.LengthSquared() > 1e-4f ? ahead.Normalized() : Vector3.Forward;
        (long, FootPlayer?) best = (0, null);
        float nearest = BalloonRules.Reach;
        foreach (var node in me.GetTree().GetNodesInGroup(FootPlayer.Group))
        {
            if (node is not FootPlayer p || p == me || !p.Visible || (p.Npc && !p.Bot) || FootPlayer.NetId(p.Name) is not { } id) continue;
            var to = p.GlobalPosition - me.GlobalPosition;
            float d = to.Length();
            if (d > nearest || (to with { Y = 0 }).Normalized().Dot(ahead) < 0.5f) continue;
            nearest = d;
            best = (id, p);
        }
        return best;
    }

    /// <summary>Use with a sky balloon in <paramref name="slot"/>: it leaves the pack now and comes back on a refusal.</summary>
    public void Use(FootPlayer me, ItemController items, int slot)
    {
        if (Asking) return;
        Tie(me, items, slot, Target(me).Id);
    }

    /// <summary>The same, to a chosen one (checks).</summary>
    public void Tie(FootPlayer me, ItemController items, int slot, long target)
    {
        if (items.Inventory[slot].Id != ItemId.SkyBalloon) return;
        items.Inventory.TakeOne(slot);
        Asking = true;
        LastAnswer = null;
        if (!_networked) ServeTie(Self, target);
        else RpcId(1, MethodName.Ask, target);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Answer(int why, bool self) => Answered((BalloonRefusal)why, self);

    private void Answered(BalloonRefusal why, bool self)
    {
        if (!Asking) return;
        Asking = false;
        LastAnswer = why;
        if (why == BalloonRefusal.None)
        {
            if (!self) ItemController.Instance?.Toast("Up they go!");
            return;
        }
        ItemController.Instance?.Give(new ItemStack(ItemId.SkyBalloon, 1));
        ItemController.Instance?.Toast(BalloonRules.Message(why, self));
    }

    // ---- the pop ------------------------------------------------------------------------------------

    /// <summary>The body's machine says its balloon burst at <paramref name="at"/>: everyone near hears and sees it.</summary>
    public static void SayPop(FootPlayer body, Vector3 at)
    {
        if (Server is { } server && body.Bot)
            server.GetNodeOrNull<ItemEvents>("../" + ItemEvents.NodeName)?
                .ServerSend(FootPlayer.NetId(body.Name) ?? 0, ItemEventKind.BalloonPop, at, Vector3.Zero, "", body.Origin);
        else ItemEvents.Instance?.Send(ItemEventKind.BalloonPop, at, Vector3.Zero);
    }

    /// <summary><see cref="ItemEventKind.BalloonPop"/>: the bang, the scraps, and the balloon it was is gone.</summary>
    public static void OnPop(ItemEvents node, ItemEvent e)
    {
        BalloonRig.Burst(node, e.Position);
        node.Sound3D(e.Position, Audio.SfxSynth.BalloonPop, 1f, 2f, unitSize: 40f, maxDistance: 2500f);
    }
}
